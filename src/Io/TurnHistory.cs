using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>One map's immutable, linked turn archives. Only the active link goes
/// in city.json. A replay writes another file, even if the years are identical.</summary>
public sealed class TurnHistory
{
    private readonly string _root, _map, _directory;
    private readonly string? _savedDirectory;
    private const int Version = 1;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IncludeFields = true, // OD tuples and EdgeVolume
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    internal TurnHistory(string root, string map, string? savedRoot = null)
    {
        _root = root;
        _map = map;
        _directory = Path.Combine(root, "maps", map, "turns");
        if (savedRoot != null)
            _savedDirectory = Path.Combine(savedRoot, "maps", map, "turns");
    }

    private sealed record Header(int Version, string Map, int From, int To, DateTime SavedUtc);
    private sealed record Report(TrafficParcel[]? Input, TrafficParcel[] Parcels, BoulevardGraph Graph,
        SavedAssignment Free, SavedAssignment Priced,
        SavedCongestion Congestion, RetailPlan? Shops, RetailReach?[] Reach, double[]? ReservedShare,
        double[]? ReservedWait, GateDelay[]? HiringPrices, bool ReusedRoutes, double PreparationSeconds,
        double GrowthSeconds, PopulationProfile?[]? ProjectedPopulation, SimulationArea[]? Areas=null);

    private string FileName(TurnLink link)
    {
        if (link.Digest is not { Length: 64 } || !link.Digest.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid turn reference.");
        return Path.Combine(_directory, $"{link.Year}-{link.Digest}.zip");
    }

    // A manual session may span new turns and history from a previous save.
    private string ReadPath(TurnLink link)
    {
        var path = FileName(link);
        return _savedDirectory == null || File.Exists(path) ? path
            : Path.Combine(_savedDirectory, Path.GetFileName(path));
    }

    public bool Available(CityDocument city) =>
        city.PreviousTurn is { Digest.Length: 64 } link && link.Digest.All(char.IsAsciiHexDigit) &&
        link.Year == city.Year - 2 && File.Exists(ReadPath(link));

    public async Task<bool> AdvanceAsync(EditorSession session, TurnSnapshot input, EmploymentFeedback result,
        CancellationToken token = default, Action? waiting = null)
    {
        token.ThrowIfCancellationRequested();
        var outcome = input.Prepare(session, result);
        if (outcome == null) return false;
        // Never hand the worker a live editor collection.
        var city = session.City;
        var opening = ProjectStore.CityJson(city);
        var designs = ProjectStore.CaptureDesigns(city, session.Library);
        var header = new Header(Version, _map, city.Year, outcome.LastTurn.Year, DateTime.UtcNow);
        Directory.CreateDirectory(_directory);
        string temp = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            var link = await Task.Run(() =>
            {
                using var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
                {
                    Write(zip, "manifest.json", header);
                    Text(zip, "opening.json", opening);
                    Text(zip, "designs.json", designs);
                    Write(zip, "outcome.json", outcome);
                    token.ThrowIfCancellationRequested();
                    WriteReport(zip, result, token);
                }
                file.Flush(flushToDisk: true);
                file.Position = 0;
                return new TurnLink(header.From, Convert.ToHexString(SHA256.HashData(file)));
            }, token);
            token.ThrowIfCancellationRequested();
            if (!input.Current(session.City, session.Library) || opening != ProjectStore.CityJson(city))
                return false;
            var closing = ProjectStore.CityJson(city, outcome, link);
            File.Move(temp, FileName(link));
            // An interrupted save can leave an unreferenced archive. Never
            // publish a link to a partial file or advance past a failed write.
            await ProjectStore.WriteTurnCityAsync(_root, closing, () =>
            {
                if (!input.Current(session.City, session.Library) || opening != ProjectStore.CityJson(city))
                    throw new InvalidOperationException("The city changed while saving. The turn has not advanced.");
            }, waiting, token);
            outcome.Apply(session, link);
            return true;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static void WriteReport(ZipArchive zip, EmploymentFeedback result, CancellationToken token)
    {
        var a = result.Plan;
        var c = a.Congestion!;
        int n = a.Parcels.Length;
        var reach = new RetailReach?[n];
        for (int i = 0; i < n; i++)
        {
            token.ThrowIfCancellationRequested();
            reach[i] = a.ShoppingAccess(i);
        }
        Write(zip, "planning.json", new Report(result.OriginalSites, a.Parcels, c.Graph,
            SavedAssignment.From(c.Free), SavedAssignment.From(a),
            c.Save(), a.Shops, reach, result.ReservedShare, result.ReservedWait, result.HiringPrices,
            result.ReusedRoutes, result.PreparationSeconds, result.GrowthSeconds, result.Population, result.Areas));
        // Preserve binary64 costs including infinity and NaN. Free returns
        // are exactly the transpose of the directed free-flow matrix.
        using var stream = Entry(zip, "seconds.bin");
        using var writer = new BinaryWriter(stream);
        writer.Write(n);
        foreach (var matrix in new[] { c.Free.Outward, a.Outward, a.Homeward })
        foreach (var row in matrix)
        {
            token.ThrowIfCancellationRequested();
            WriteRow(writer, row);
        }
        var shopping = new double[n];
        for (int h = 0; h < n; h++)
        {
            token.ThrowIfCancellationRequested();
            for (int j = 0; j < n; j++) shopping[j] = a.ShopTime(h, j);
            WriteRow(writer, shopping);
        }
    }

    private static void WriteRow(BinaryWriter writer, double[] row)
    {
        if (BitConverter.IsLittleEndian) writer.Write(MemoryMarshal.AsBytes(row.AsSpan()));
        else foreach (double value in row) writer.Write(value);
    }

    public async Task<CityDocument> PreviousAsync(EditorSession session, CancellationToken token = default,
        Action? waiting = null)
    {
        var current = session.City;
        int year = current.Year;
        var link = current.PreviousTurn ?? throw new InvalidOperationException("No earlier turn is available.");
        var backup = ProjectStore.CityJson(current);
        var (city, designs) = await Task.Run(() =>
        {
            using var zip = Open(link, year);
            var city = Opening(zip, link);
            return (city, ReadText(zip, "designs.json"));
        }, token);
        token.ThrowIfCancellationRequested();
        void CheckCurrent()
        {
            if (session.City != current || ProjectStore.CityJson(current) != backup)
                throw new InvalidOperationException("The city changed while loading the previous turn.");
        }
        CheckCurrent();
        // Also keep changes made since the last Next turn, for recovery.
        Directory.CreateDirectory(_directory);
        await ProjectStore.WriteTurnCityAsync(_directory, backup, CheckCurrent, waiting, token);
        ProjectStore.RestoreDesigns(city, session.Library, designs, _root);
        await ProjectStore.WriteTurnCityAsync(_root, ProjectStore.CityJson(city), CheckCurrent, waiting, token);
        session.AdoptCity(city, refreshLibrary: true);
        return city;
    }

    // Archived reports are display-only and cannot act as previews, fund a
    // second commit or provide routing caches for a different solve.
    public EmploymentFeedback ReadReport(TurnLink link, CancellationToken token = default)
    {
        using var zip = Open(link, checked(link.Year + 2));
        var opening = Opening(zip, link);
        var outcome = Read<TurnOutcome>(zip, "outcome.json");
        var turn = outcome.LastTurn;
        int n = opening.Placements.Count;
        if (turn.Year != link.Year + 2 || outcome.Placements.Length != n || turn.Rounds.Length == 0)
            throw new InvalidDataException("Incomplete turn outcome.");
        token.ThrowIfCancellationRequested();
        var r = Read<Report>(zip, "planning.json");
        var stocks=outcome.Placements.Select(p=>p.Stock ??
            throw new InvalidDataException("Missing block stock.")).ToArray();
        if (r.Areas is { } areas)
        {
            // Validate the partition separately from the travel matrices.
            var mask=new int[n];
            foreach (var a in areas)
            {
                if (a.Quarter is < -1 or > 3 || a.Members.Length is <1 or >16 ||
                    (a.Quarter>=0 && a.Members.Length!=1))
                    throw new InvalidDataException("Invalid area geometry.");
                int bits=a.Quarter<0 ? 15 : 1<<a.Quarter;
                foreach (int i in a.Members)
                {
                    if ((uint)i>=n || (mask[i]&bits)!=0) throw new InvalidDataException("Invalid area membership.");
                    mask[i]|=bits;
                }
            }
            if (mask.Any(x=>x!=15)) throw new InvalidDataException("Incomplete area coverage.");
            n=areas.Length;
        }
        if (r.Parcels.Length != n || r.Reach.Length != n || r.Graph.Gates.Length != n)
            throw new InvalidDataException("Incomplete planning report.");
        var settings = opening.Traffic;
        var graph = r.Graph;
        using var stream = Required(zip, "seconds.bin").Open();
        using var reader = new BinaryReader(stream);
        if (reader.ReadInt32() != n) throw new InvalidDataException("Invalid travel table.");
        TravelTable Matrix()
        {
            var rows=TravelTable.Create(n);
            var buffer=new double[n];
            for (int h=0;h<n;h++)
            {
                token.ThrowIfCancellationRequested();
                if (BitConverter.IsLittleEndian) stream.ReadExactly(MemoryMarshal.AsBytes(buffer.AsSpan()));
                else for (int j=0;j<n;j++) buffer[j]=reader.ReadDouble();
                rows.SetRow(h,buffer);
            }
            return rows;
        }
        var outward=Matrix();
        var back=outward.Transpose();
        var free = new WorkAccess(r.Free, r.Parcels, settings, graph, outward, back);
        var congestion = new CongestionEstimate(free, r.Congestion);
        var blocks=new BlockEmployment[n];
        for (int i=0;i<n;i++)
        {
            var a=r.Areas?[i];
            var last=a==null ? stocks[i].Last :
                a.Quarter<0 && a.Members.Length==1 ? stocks[a.Members[0]].Last :
                turn.AreaHistory?.GetValueOrDefault(SimulationGrid.AreaId(a,stocks));
            blocks[i]=last ?? throw new InvalidDataException("Missing area results.");
        }
        var economy = blocks.All(b => b.Economy != null) ? blocks.Select(b => b.Economy!).ToArray() : null;
        var plan = new WorkAccess(r.Priced, r.Parcels, settings, graph, Matrix(), Matrix(), congestion,
            economy, r.Shops, r.Reach, Matrix());
        if (stream.ReadByte() != -1) throw new InvalidDataException("Unexpected travel data.");
        return new EmploymentFeedback(plan, outcome.Expectations, turn.Rounds, turn.Warm, r.ReusedRoutes,
            r.PreparationSeconds)
        {
            Areas = r.Areas, Parameters = turn.Parameters,
            ArchivedBlocks = outcome.Placements.Select(p => p.Stock!.Id).ToArray(),
            Census = blocks.Select(b => b.Census).ToArray(),
            Population = r.ProjectedPopulation,
            Departures = blocks.Select(b => b.Departures).ToArray(),
            Growth = turn.Growth == null ? null : new DevelopmentPlan(blocks.Select(b => b.Growth ??
                throw new InvalidDataException("Missing development results.")).ToArray(), turn.Growth),
            GrowthSeconds = r.GrowthSeconds,
            Review = turn.Review, Behaviour = turn.Behaviour, Fractional = turn.Fractional, ShadowPricing = turn.ShadowPricing,
            NetworkMode = turn.NetworkMode, ReservedShare = r.ReservedShare, ReservedWait = r.ReservedWait,
            HiringPrices = r.HiringPrices
        };
    }

    private ZipArchive Open(TurnLink link, int year)
    {
        var file = File.OpenRead(ReadPath(link));
        try
        {
            if (Convert.ToHexString(SHA256.HashData(file)) != link.Digest)
                throw new InvalidDataException("The saved turn is damaged. Its checksum does not match.");
            file.Position = 0;
            var zip = new ZipArchive(file, ZipArchiveMode.Read);
            var header = Read<Header>(zip, "manifest.json");
            if (header.Version != Version || header.Map != _map || header.From != link.Year ||
                header.To != year || header.From != year - 2)
                throw new InvalidDataException("The saved turn does not belong to this map and year.");
            return zip;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private static CityDocument Opening(ZipArchive zip, TurnLink link)
    {
        var warnings = new List<string>();
        var city = ProjectStore.ParseCity(ReadText(zip, "opening.json"), warnings);
        if (warnings.Count != 0 || city.Year != link.Year ||
            city.PreviousTurn is { } parent && parent.Year != city.Year - 2)
            throw new InvalidDataException("The opening city is incomplete. " + string.Join(" ", warnings));
        return city;
    }

    private static Stream Entry(ZipArchive zip, string name) =>
        zip.CreateEntry(name, CompressionLevel.Fastest).Open();

    private static void Write<T>(ZipArchive zip, string name, T value)
    {
        using var output = Entry(zip, name);
        JsonSerializer.Serialize(output, value, Options);
    }

    private static void Text(ZipArchive zip, string name, string json)
    {
        using var writer = new StreamWriter(Entry(zip, name), new UTF8Encoding(false));
        writer.Write(json);
    }

    private static ZipArchiveEntry Required(ZipArchive zip, string name) => zip.GetEntry(name)
        ?? throw new InvalidDataException($"Missing {name} in the turn archive.");

    private static T Read<T>(ZipArchive zip, string name)
    {
        using var stream = Required(zip, name).Open();
        return JsonSerializer.Deserialize<T>(stream, Options) ?? throw new InvalidDataException($"Empty {name}.");
    }

    private static string ReadText(ZipArchive zip, string name)
    {
        using var reader = new StreamReader(Required(zip, name).Open());
        return reader.ReadToEnd();
    }
}
