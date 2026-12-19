using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Megablock.Sim;

namespace NetworkBench;

internal static class SimApiServer
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    internal static void Export(string dataDir)
    {
        var engine = new SimApiEngine(dataDir);
        var la = engine.ListMaps().FirstOrDefault(m => m.Name == "Los Angeles 2019" && m.Year == 2019)
            ?? throw new InvalidDataException("Los Angeles 2019 is missing.");
        var result = engine.Solve(new(la.Id, TargetZones: 400));
        string dir = Path.GetFullPath(Path.Combine(dataDir, "..", "tools", "sim-explorer", "public"));
        Directory.CreateDirectory(dir);
        void Write(string name, object value)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value, Json);
            File.WriteAllBytes(Path.Combine(dir, name), bytes);
            Console.WriteLine($"{name} {bytes.Length:N0} bytes");
        }
        Write("live-la2019.json", result);
        Write("live-era-curves.json", engine.GetEraCurves());
        Console.WriteLine($"{result.Year} / {result.Zones.Length} zones / {result.SolveMs:F0} ms");
        Console.WriteLine(JsonSerializer.Serialize(result.PumaValidation, Json));
    }

    internal static async Task Run(string dataDir, int port)
    {
        var engine = new SimApiEngine(dataDir);
        using var listener = new HttpListener();
        string url = $"http://127.0.0.1:{port}/";
        listener.Prefixes.Add(url);
        listener.Start();
        Console.WriteLine($"Megablock 4C listening at {url}api/health (Ctrl+C to stop)");
        using var stop = new CancellationTokenSource();
        using var simulation = new SemaphoreSlim(1);
        var active = new List<Task>();
        void Cancel(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            stop.Cancel();
        }
        Console.CancelKeyPress += Cancel;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var context = await listener.GetContextAsync().WaitAsync(stop.Token);
                active.RemoveAll(t => t.IsCompleted);
                active.Add(Handle(context, engine, simulation, stop.Token));
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            stop.Cancel();
            await Task.WhenAll(active);
            listener.Stop();
            Console.CancelKeyPress -= Cancel;
        }
    }

    private static async Task Handle(HttpListenerContext context, SimApiEngine engine, SemaphoreSlim simulation, CancellationToken ct)
    {
        var req = context.Request;
        using var res = context.Response;
        res.Headers["Access-Control-Allow-Origin"] = "*";
        res.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
        res.Headers["Access-Control-Allow-Headers"] = "Content-Type";
        res.Headers["Cache-Control"] = "no-store";
        if (req.HttpMethod == "OPTIONS") { res.StatusCode = 204; return; }
        res.ContentType = "application/json; charset=utf-8";
        byte[] body;
        try
        {
            var path = req.Url!.AbsolutePath;
            string method = path switch
            {
                "/api/health" or "/api/maps" or "/api/era-curves" or "/api/growth/snapshot" => "GET",
                "/api/solve" or "/api/growth/start" or "/api/growth/step" => "POST",
                _ => throw new KeyNotFoundException("Unknown API route.")
            };
            if (method != req.HttpMethod)
            {
                res.Headers["Allow"] = method + ", OPTIONS";
                res.StatusCode = 405;
                body = JsonSerializer.SerializeToUtf8Bytes(new { error = "Method not allowed." });
            }
            else
            {
                async Task<T> Read<T>() where T : class
                {
                    if (req.ContentLength64 > 65536) throw new ArgumentException("Request too large.");
                    return await JsonSerializer.DeserializeAsync<T>(req.InputStream, Json, ct)
                        ?? throw new ArgumentException("JSON object required.");
                }
                // The solver already parallelizes internally. Keep health/maps responsive during long runs.
                async Task<object> Simulate(Func<object> run)
                {
                    await simulation.WaitAsync(ct);
                    try { return await Task.Run(run, ct); }
                    finally { simulation.Release(); }
                }
                object result;
                switch (path)
                {
                    case "/api/health": result = engine.Health(); break;
                    case "/api/maps": result = await Task.Run(engine.ListMaps, ct); break;
                    case "/api/era-curves": result = engine.GetEraCurves(); break;
                    case "/api/solve":
                        var solve = await Read<ApiSolveRequest>();
                        result = await Simulate(() => engine.Solve(solve, ct));
                        break;
                    case "/api/growth/start":
                        var start = await Read<ApiGrowthStartRequest>();
                        result = await Simulate(() => engine.StartGrowth(start, ct));
                        break;
                    case "/api/growth/step":
                        var step = await Read<ApiGrowthStepRequest>();
                        result = await Simulate(() => engine.StepGrowth(step, ct));
                        break;
                    default:
                        if (!int.TryParse(req.QueryString["year"], out int year)) throw new ArgumentException("year is required.");
                        result = await Task.Run(() => engine.GetGrowthSnapshot(req.QueryString["sessionId"] ?? "", year), ct);
                        break;
                }
                body = JsonSerializer.SerializeToUtf8Bytes(result, Json);
            }
        }
        catch (Exception ex)
        {
            res.StatusCode = ex switch
            {
                ArgumentException or JsonException or InvalidDataException => 400,
                KeyNotFoundException or FileNotFoundException or DirectoryNotFoundException => 404,
                OperationCanceledException => 499,
                _ => 500
            };
            if (res.StatusCode == 500) Console.Error.WriteLine(ex);
            body = JsonSerializer.SerializeToUtf8Bytes(new { error = ex.Message });
        }
        try
        {
            res.ContentLength64 = body.Length;
            await res.OutputStream.WriteAsync(body);
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException)
        {
            // The browser closed the request before the response was ready.
        }
    }
}
