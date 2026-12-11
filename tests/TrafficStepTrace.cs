using System.Text.Json;
using System.IO.Compression;

namespace Megablock.Tests;

/// <summary>Scoped, out-of-loop snapshot writer for matched city traces.</summary>
internal sealed class TrafficStepTrace : IDisposable
{
    private const double WindowStart = 4 * 3600d;
    private const double WindowEnd = 12 * 3600d;
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    private static readonly HashSet<int> PrimaryLinks = [1771, 1516, 636];
    private readonly PhysicalRunInput _input;
    private readonly HashSet<int> _links = [];
    private readonly HashSet<int> _queues = [];
    private readonly HashSet<int> _directBlocks = [];
    private readonly StreamWriter _writer;
    private readonly double[] _priorStock, _priorQueue, _cumulativeIn, _cumulativeOut;
    private readonly double[] _entered, _exited, _toRequest, _toGrant;
    private int _step;
    private bool _initialized;

    public TrafficStepTrace(PhysicalRunInput input, string folder, string name, string id)
    {
        _input = input;
        _priorStock = new double[input.LinkCount];
        _priorQueue = new double[input.Queues.Length];
        _cumulativeIn = new double[input.LinkCount];
        _cumulativeOut = new double[input.LinkCount];
        _entered = new double[input.LinkCount];
        _exited = new double[input.LinkCount];
        _toRequest = new double[input.LinkCount];
        _toGrant = new double[input.LinkCount];
        AddNeighborhood([1771, 1516, 636, 1776]);
        foreach (var (queue, index) in input.Queues.Select((value, index) => (value, index)))
            if (_links.Contains(queue.Link)) _queues.Add(index);
        var localNodes = _links.SelectMany(link => new[] {
            input.Demand.Graph.Links[link].From, input.Demand.Graph.Links[link].To }).ToHashSet();
        foreach (var (gate, block) in input.Demand.Graph.Gates.Select((value, index) => (value, index)))
            if (gate.AccessNodes.Any(localNodes.Contains)) _directBlocks.Add(block);
        var file = new FileStream(Path.Combine(folder, $"{name}-{id}-steps.jsonl.gz"), FileMode.Create, FileAccess.Write, FileShare.Read);
        _writer = new StreamWriter(new GZipStream(file, CompressionLevel.Fastest), new System.Text.UTF8Encoding(false));
        Write(new { kind = "traceManifest", name, id, firstHour = 4, lastHour = 12,
            primaryLinks = new[] { 1771, 1516, 636 }, control = 1776,
            summaryAuditLinks = new[] { 573, 174, 74, 110 },
            neighborhoodLinks = _links.Order().ToArray(),
            localDirectDestinationBlocks = _directBlocks.Order().ToArray(),
            note = "Deep traces cover the three primary sites and one fixed control, including both endpoint junctions. Audit sites are summarized from the frozen city series. Offers and grants are vehicles per integration step." });
    }

    internal IReadOnlySet<int> Links => _links;

    public void Record(IOutboundRun run)
    {
        double h = run is MulticommodityLtmRun stepRun ? stepRun.Grid.StepSeconds : _input.StepSeconds;
        double t0 = _step * h;
        double t1 = (_step + 1) * h;
        if (t1 <= WindowStart)
        {
            _step++;
            return;
        }
        int bin = Math.Min(TrafficSettings.Steps - 1, (int)(t0 / RoadFlow.BinSeconds));
        Array.Clear(_entered);
        Array.Clear(_exited);
        Array.Clear(_toRequest);
        Array.Clear(_toGrant);
        var requests = new List<PhysicalStepRequest>();
        if (run is MulticommodityLtmRun multi)
        {
            multi.TraceRequests(requests.Add);
            foreach (int i in _links)
            {
                _entered[i] = multi.Boundaries.Enter[i];
                _exited[i] = multi.Boundaries.Leave[i];
            }
        }
        else
        {
            ((AggregateRun)run).TraceRequests(requests.Add);
            foreach (var request in requests)
            {
                if (request.Source)
                {
                    if (request.ToLink >= 0) _entered[request.ToLink] += request.Actual;
                }
                else
                {
                    _exited[request.FromLink] += request.Actual;
                    if (request.ToLink >= 0) _entered[request.ToLink] += request.Actual;
                }
            }
        }
        foreach (var request in requests)
        {
            if (request.ToLink >= 0)
            {
                _toRequest[request.ToLink] += request.BeforeReceiver;
                _toGrant[request.ToLink] += request.Actual;
            }
        }

        if (!_initialized)
        {
            foreach (int link in _links)
            {
                double endStock;
                if (run is MulticommodityLtmRun ltm)
                {
                    _cumulativeIn[link] = ltm.Boundaries.A[link] - _entered[link];
                    _cumulativeOut[link] = ltm.Boundaries.B[link] - _exited[link];
                    endStock = ltm.Boundaries.A[link] - ltm.Boundaries.B[link];
                }
                else
                {
                    var ctm = (AggregateRun)run;
                    var cumulative = ctm.TraceCumulative(link);
                    _cumulativeIn[link] = cumulative.Admitted - _entered[link];
                    _cumulativeOut[link] = cumulative.Discharged - _exited[link];
                    endStock = Enumerable.Range(0, _input.LinkCells[link])
                        .Sum(cell => ctm.Cell(_input.LinkFirst[link] + cell));
                }
                _priorStock[link] = endStock - _entered[link] + _exited[link];
            }
            foreach (int queueIndex in _queues)
            {
                double offer = _input.QueueRates[bin].Where(r => r.Queue == queueIndex).Sum(r => r.PerSecond) * h;
                double available = run is MulticommodityLtmRun ltm
                    ? ltm.TraceAvailableQueue(queueIndex)
                    : ((AggregateRun)run).TraceAvailable(queueIndex);
                _priorQueue[queueIndex] = available - offer;
            }
            _initialized = true;
        }

        foreach (int link in _links)
        {
            _cumulativeIn[link] += _entered[link];
            _cumulativeOut[link] += _exited[link];
        }

        var inWindow = t1 > WindowStart && t0 < WindowEnd;
        if (inWindow)
        {
            foreach (int link in _links.Order())
                if (run is MulticommodityLtmRun ltm) WriteLtmLink(ltm, link, bin, h, t0, t1);
                else WriteCtmLink((AggregateRun)run, link, bin, h, t0, t1);

            foreach (int queueIndex in _queues.Order())
                WriteQueue(run, queueIndex, bin, h, t0, t1, requests);

            foreach (var request in requests)
            {
                if (!_links.Contains(request.FromLink) && !_links.Contains(request.ToLink)) continue;
                if (request.Source || PrimaryLinks.Contains(request.FromLink))
                    WriteMovement(request, run, _step, t0, t1);
            }
            foreach (var group in requests.Where(r => !r.Source && !PrimaryLinks.Contains(r.FromLink) &&
                         (_links.Contains(r.FromLink) || _links.Contains(r.ToLink)))
                     .GroupBy(r => (r.FromLink, r.ToLink, r.Group)))
            {
                var rows = group.ToArray();
                Write(new { kind = "movementGroup", model = run is MulticommodityLtmRun ? "L5" : "Matched",
                    stepIndex = _step, t0, t1, unit = "vehicles per step", group.Key.FromLink,
                    group.Key.ToLink, group = group.Key.Group, count = rows.Length,
                    available = rows.Sum(r => r.Available), beforeSignal = rows.Sum(r => r.BeforeSignal),
                    afterSignal = rows.Sum(r => r.AfterSignal), afterService = rows.Sum(r => r.AfterService),
                    beforeReceiver = rows.Sum(r => r.BeforeReceiver), actual = rows.Sum(r => r.Actual),
                    rejectedSignal = rows.Sum(r => Math.Max(0, r.BeforeSignal - r.AfterSignal)),
                    rejectedService = rows.Sum(r => Math.Max(0, r.AfterSignal - r.AfterService)),
                    rejectedReceiver = rows.Sum(r => Math.Max(0, r.AfterService - r.Actual)) });
            }

            if (Math.Abs(t0 - bin * RoadFlow.BinSeconds) < 1e-8)
                foreach (var (destination, purpose, leg, rate) in _input.DirectRates[bin])
                    if (rate > 0 && _directBlocks.Contains(destination))
                        Write(new { kind = "directOffer", model = run is MulticommodityLtmRun ? "L5" : "Matched",
                            stepIndex = _step, t0, t1, destination, purpose, leg,
                            intervalSeconds = RoadFlow.BinSeconds, vehicles = rate * RoadFlow.BinSeconds });
        }

        foreach (int link in _links)
        {
            double stock = run is MulticommodityLtmRun linkRun
                ? linkRun.Boundaries.A[link] - linkRun.Boundaries.B[link]
                : Enumerable.Range(0, _input.LinkCells[link])
                    .Sum(cell => ((AggregateRun)run).Cell(_input.LinkFirst[link] + cell));
            _priorStock[link] = stock;
        }
        _step++;
    }

    private void WriteCtmLink(AggregateRun run, int link, int bin, double h, double t0, double t1)
    {
        var startStock = _priorStock[link];
        var endStock = 0d;
        var cells = new List<object>(_input.LinkCells[link]);
        for (int offset = 0; offset < _input.LinkCells[link]; offset++)
        {
            int cell = _input.LinkFirst[link] + offset;
            var model = _input.Cells[cell];
            var byGroup = new double[3];
            var byMovement = new Dictionary<(int Group, int Next, int Destination, byte Purpose, byte Leg), double>();
            for (int local = 0; local < model.SlotCount; local++)
            {
                double mass = run.TraceSlot(cell, local);
                if (mass <= 0) continue;
                var c = _input.Commodities[_input.LinkCommodityStart[link] + local];
                byGroup[c.SignalGroup] += mass;
                if (model.Stop && PrimaryLinks.Contains(link))
                {
                    var key = (c.SignalGroup, c.Next, c.Destination, c.Purpose, c.Leg);
                    byMovement[key] = byMovement.GetValueOrDefault(key) + mass;
                }
            }
            endStock += byGroup.Sum();
            var budget = run.TraceCellBudget(cell);
            cells.Add(new { cell = offset, lengthM = model.Geometry.Length, storage = model.Geometry.Storage,
                stockByGroup = byGroup, movementStocks = byMovement.Select(x => new { group = x.Key.Group,
                    nextLink = x.Key.Next, destination = x.Key.Destination, purpose = x.Key.Purpose,
                    leg = x.Key.Leg, vehicles = x.Value }),
                preGrantStock = budget.Stock,
                rawSending = model.A * budget.Stock, cappedSending = budget.Sending,
                rawReceiving = model.B * Math.Max(0, model.Geometry.Storage - budget.Stock),
                cappedReceiving = budget.Receiving, internalTransfersByGroup = new[] {
                    run.TraceInternalFlow(cell, 0), run.TraceInternalFlow(cell, 1), run.TraceInternalFlow(cell, 2) },
                stopLine = model.Stop });
        }
        var last = _input.LinkFirst[link] + _input.LinkCells[link] - 1;
        var first = _input.LinkFirst[link];
        var send = run.TraceCellBudget(last).Sending;
        var receive = run.TraceCellBudget(first).Receiving;
        var linkMeta = _input.Demand.Graph.Links[link];
        var lastModel = _input.Cells[last];
        var firstModel = _input.Cells[first];
        var storage = _input.Storage[link];
        var cumulative = _cumulativeIn[link] - _cumulativeOut[link];
        var signal = new[] { run.TraceSignal(link, 1, bin), run.TraceSignal(link, 2, bin) };
        Write(new { kind = "link", model = "Matched", stepIndex = _step, t0, t1, h, link,
            state = "postCommit", unit = "vehicles or vehicle-seconds",
            lengthM = linkMeta.LengthMeters, freeFlowSeconds = linkMeta.TimeSeconds,
            capacityVehiclesPerSecond = linkMeta.CapacityPerHour / 3600d,
            startStock, admitted = _entered[link], discharged = _exited[link], endStock,
            cumulativeA = _cumulativeIn[link], cumulativeB = _cumulativeOut[link],
            balanceResidual = endStock - (startStock + _entered[link] - _exited[link]),
            cumulativeDifference = cumulative - endStock, storage,
            rawSending = lastModel.A * run.TraceCellBudget(last).Stock, cappedSending = send,
            rawReceiving = firstModel.B * Math.Max(0, firstModel.Geometry.Storage - run.TraceCellBudget(first).Stock),
            cappedReceiving = receive,
            receivingProvisional = _toRequest[link], receivingActual = _toGrant[link],
            receiverFactor = _toRequest[link] > 0 ? _toGrant[link] / _toRequest[link] : (double?)null,
            signals = signal.Select((x, i) => new { group = i + 1, greenFraction = x.Green,
                serviceVehicles = x.Budget, fallback = x.Fallback }), cells,
            roundoffCumulative = run.TraceRoundoff });
    }

    private void WriteLtmLink(MulticommodityLtmRun run, int link, int bin, double h, double t0, double t1)
    {
        double start = _priorStock[link];
        double end = run.Boundaries.A[link] - run.Boundaries.B[link];
        var groupPending = new double[3];
        var groupMatured = new double[3];
        var groupEligible = new double[3];
        var byMovement = new Dictionary<(int Group, int Next, int Destination, byte Purpose, byte Leg), (double Pending, double Matured, double Eligible)>();
        var first = _input.LinkCommodityStart[link];
        int count = _input.LinkCommodityCount[link];
        for (int local = 0; local < count; local++)
        {
            int slot = first + local;
            ref readonly var c = ref _input.Commodities[slot];
            double pending = run.PendingForSlot(slot);
            double matured = run.Matured[slot];
            double eligible = run.Eligible[slot];
            groupPending[c.SignalGroup] += pending;
            groupMatured[c.SignalGroup] += matured;
            groupEligible[c.SignalGroup] += eligible;
            if (!PrimaryLinks.Contains(link) || (pending == 0 && matured == 0 && eligible == 0)) continue;
            var key = (c.SignalGroup, c.Next, c.Destination, c.Purpose, c.Leg);
            var previous = byMovement.GetValueOrDefault(key);
            byMovement[key] = (previous.Pending + pending, previous.Matured + matured, previous.Eligible + eligible);
        }
        var budget = run.TraceBudgets(link);
        var signal = new[] { run.TraceSignal(link, 1, bin), run.TraceSignal(link, 2, bin) };
        var meta = run.Boundaries.Links[link];
        long guardCount = run.Boundaries.GuardCounts[link];
        var cumulative = run.Boundaries.A[link] - run.Boundaries.B[link];
        Write(new { kind = "link", model = "L5", stepIndex = _step, t0, t1, h,
            link, state = "postCommit", unit = "vehicles or vehicle-seconds", startStock = start,
            lengthM = meta.Length, freeSpeedMPerS = meta.FreeSpeed, backwardWaveMPerS = meta.WaveSpeed,
            capacityVehiclesPerSecond = meta.Capacity,
            admitted = _entered[link], discharged = _exited[link], endStock = end,
            cumulativeA = run.Boundaries.A[link], cumulativeB = run.Boundaries.B[link],
            balanceResidual = end - (start + _entered[link] - _exited[link]),
            cumulativeDifference = cumulative - end, storage = meta.Storage,
            delayedAdmitted = budget.DelayedAdmitted, delayedDischarged = budget.DelayedDischarged,
            rawSending = budget.RawSending, rawReceiving = budget.RawReceiving,
            cappedSending = budget.Sending, cappedReceiving = budget.Receiving,
            receivingProvisional = _toRequest[link], receivingActual = _toGrant[link],
            receiverFactor = _toRequest[link] > 0 ? _toGrant[link] / _toRequest[link] : (double?)null,
            groupPending, groupMatured, groupEligible,
            movementStocks = byMovement.Select(x => new { group = x.Key.Group, nextLink = x.Key.Next,
                destination = x.Key.Destination, purpose = x.Key.Purpose, leg = x.Key.Leg,
                pending = x.Value.Pending, matured = x.Value.Matured, eligible = x.Value.Eligible }),
            signals = signal.Select((x, i) => new { group = i + 1, greenFraction = x.Green,
                serviceVehicles = x.Budget, fallback = x.Fallback }),
            guardCumulative = guardCount, guardThisStep = run.Boundaries.StepGuards[link],
            maximumBudgetExcess = run.Boundaries.StepExcess[link] });
    }

    private void WriteQueue(IOutboundRun run, int queueIndex, int bin, double h, double t0, double t1,
        List<PhysicalStepRequest> requests)
    {
        var queue = _input.Queues[queueIndex];
        double offer = _input.QueueRates[bin].Where(r => r.Queue == queueIndex).Sum(r => r.PerSecond) * h;
        double end;
        double available;
        double admitted = 0;
        if (run is MulticommodityLtmRun multi)
        {
            available = multi.TraceAvailableQueue(queueIndex);
            end = multi.Queues[queueIndex];
        }
        else
        {
            var ctm = (AggregateRun)run;
            available = ctm.TraceAvailable(queueIndex);
            end = ctm.TraceQueue(queueIndex);
        }
        admitted = requests.Where(r => r.Source && r.QueueIndex == queueIndex).Sum(r => r.Actual);
        double before = _priorQueue[queueIndex];
        Write(new { kind = "sourceQueue", model = run is MulticommodityLtmRun ? "L5" : "Matched",
            stepIndex = _step, t0, t1, h, queueIndex, link = queue.Link,
            destination = queue.Destination, purpose = queue.Purpose, leg = queue.Leg,
            offer, before, available, admitted, end,
            trapezoidWaitVehicleSeconds = h * 0.5 * (before + end) });
        _priorQueue[queueIndex] = end;
    }

    private void WriteMovement(PhysicalStepRequest request, IOutboundRun run, int step, double t0, double t1) =>
        Write(new { kind = "movement", model = run is MulticommodityLtmRun ? "L5" : "Matched",
            stepIndex = step, t0, t1, unit = "vehicles per step", request.Source,
            request.QueueIndex, request.Slot, request.Destination, request.Purpose, request.Leg,
            request.FromLink, request.ToLink, group = request.Group, available = request.Available,
            beforeSignal = request.BeforeSignal, afterSignal = request.AfterSignal,
            afterService = request.AfterService, beforeReceiver = request.BeforeReceiver,
            actual = request.Actual,
            rejectedSignal = Math.Max(0, request.BeforeSignal - request.AfterSignal),
            rejectedService = Math.Max(0, request.AfterSignal - request.AfterService),
            rejectedReceiver = Math.Max(0, request.AfterService - request.Actual),
            rejected = Math.Max(0, request.BeforeSignal - request.Actual) });

    private void AddNeighborhood(int[] sites)
    {
        var graph = _input.Demand.Graph;
        foreach (int site in sites)
        {
            var edge = graph.Links[site];
            _links.Add(site);
            foreach (int node in new[] { edge.From, edge.To })
            {
                foreach (int link in graph.Incoming[node]) _links.Add(link);
                foreach (int link in graph.Outgoing[node]) _links.Add(link);
            }
        }
    }

    private void Write(object value) => _writer.WriteLine(JsonSerializer.Serialize(value, Json));

    public void Dispose() => _writer.Dispose();
}
