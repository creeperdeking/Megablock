using System.Diagnostics;

namespace Megablock;

public static partial class DynamicDay
{
    /// <summary>
    /// Per-tour cell transmission using the shared destination policy and no return release.
    /// The production <see cref="Run"/> path does not call this.
    /// </summary>
    public sealed class MatchedReference
    {
        private readonly PhysicalRunInput _input;
        private readonly Simulator _sim;
        private readonly int _limit;
        private readonly double _timeLimit;
        private readonly Stopwatch _clock = new();
        private readonly int[] _packetsAtBin;
        private int _step;
        private int _completed;
        private bool _cancelled;

        private MatchedReference(PhysicalRunInput input, Simulator sim, int maxBins, double timeLimitSeconds)
        {
            _input = input;
            _sim = sim;
            var bins = maxBins > 0 ? Math.Min(maxBins, TrafficSettings.Steps) : TrafficSettings.Steps;
            _limit = bins * Math.Max(1, input.StepsPerBin);
            _timeLimit = timeLimitSeconds;
            _packetsAtBin = new int[TrafficSettings.Steps];
            _clock.Start();
        }

        public int Step => _step;
        public int CompletedBins => _completed;
        public bool Cancelled => _cancelled;
        public int[] PacketsAtBin => _packetsAtBin;

        public static MatchedReference Start(PhysicalRunInput input, int maxBins = 0, double timeLimitSeconds = 0d, bool recordDetail = false)
        {
            if (input.Failure != null)
                throw new InvalidOperationException(input.Failure);
            if (input.LinkOnly || !input.Resolution.IsStandard)
                throw new InvalidOperationException("The matched reference stays on the standard cell length and 5 s cap.");
            var plan = new RoutePlan { Tours = BuildTours(input) };
            var bindings = new MatchedBindings
            {
                OutboundOnly = true,
                RecordGrants = recordDetail,
                OutSplits = Splits(input, returning: false),
                BackSplits = Splits(input, returning: true),
            };
            var sim = StartSimulator(input.Demand, input.Settings, plan, input.LeftGreen, input.ThroughGreen, bindings);
            ApplySeeds(input, sim);
            SortOccupied(sim);
            return new MatchedReference(input, sim, maxBins, timeLimitSeconds);
        }

        public bool GeometryMatches()
        {
            var totals = Totals(_sim);
            return totals.Cells == _input.CellCount
                && totals.Links == _input.LinkCount
                && Math.Abs(totals.Dt - _input.StepSeconds) < 1e-9
                && totals.StepsPerBin == _input.StepsPerBin;
        }

        public bool Advance()
        {
            if (_cancelled || _step >= _limit)
                return false;
            var steps = Math.Max(1, _input.StepsPerBin);
            if (_timeLimit > 0d && _step % steps == 0 && _step > 0 && _clock.Elapsed.TotalSeconds > _timeLimit)
            {
                _cancelled = true;
                return false;
            }

            var bin = _step / steps;
            var clock = bin % TrafficSettings.Steps;
            var dt = Totals(_sim).Dt;
            foreach (var injection in _input.Injections[clock])
            {
                var add = injection.PerSecond * dt;
                if (add <= 0d)
                    continue;
                if (injection.Link < 0)
                    InjectArrived(_sim, injection.Tour, injection.Leg, add, _step);
                else
                    InjectQueued(_sim, injection.Link, injection.Tour, injection.Leg, add);
            }

            _sim.Advance(_step);
            _step++;
            if (_step % steps == 0)
            {
                _completed = _step / steps;
                if (bin >= 0 && bin < _packetsAtBin.Length)
                    _packetsAtBin[bin] = Totals(_sim).RoadPackets;
            }

            return true;
        }

        public double Cell(int cell) => StockAt(_sim, cell);

        public double Receive(int cell) => ReceiveAt(_sim, cell);

        public SimView View()
        {
            var totals = Totals(_sim);
            return new SimView(
                totals.Scheduled,
                totals.Activity,
                totals.Home,
                totals.Road,
                totals.Queued,
                totals.Roundoff,
                totals.Fallback,
                totals.RoadPackets,
                totals.Dt,
                totals.StepsPerBin,
                totals.Cells);
        }

        public void CopyRoad(List<CommodityView> into)
        {
            into.Clear();
            CopyPackets(_sim, false, into);
        }

        public void CopyQueues(List<CommodityView> into)
        {
            into.Clear();
            CopyPackets(_sim, true, into);
        }

        public void CopyGrants(List<GrantView> into)
        {
            into.Clear();
            CopyGrantNotes(_sim, into);
        }

        public void CopyArrivals(List<ArrivalView> into)
        {
            into.Clear();
            CopyArrivalNotes(_sim, into);
        }

        public DynamicReport Finish()
        {
            _clock.Stop();
            return FinishSimulator(_sim, _input.Demand.Stamp, _clock.Elapsed.TotalSeconds, _input.SetupSeconds);
        }

        private static void ApplySeeds(PhysicalRunInput input, Simulator sim)
        {
            foreach (var seed in input.Seeds)
            {
                var cell = FirstCell(sim, seed.Link);
                if (cell < 0)
                    continue;
                cell += seed.CellOnLink;
                var tour = TourFor(input, seed);
                SeedCell(sim, cell, tour, seed.Returning ? 1 : 0, seed.Next, seed.Amount);
            }
        }

        private static int TourFor(PhysicalRunInput input, StockSeed seed)
        {
            for (var index = 0; index < input.Tours.Length; index++)
            {
                var tour = input.Tours[index];
                if (tour.Work != seed.Work || tour.Destination != seed.Destination)
                    continue;
                if (seed.Returning && tour.Home != seed.Destination)
                    continue;
                return index;
            }

            return 0;
        }

        private static TourRoute[] BuildTours(PhysicalRunInput input)
        {
            var tours = new TourRoute[input.Tours.Length];
            for (var index = 0; index < tours.Length; index++)
            {
                var tour = input.Tours[index];
                tours[index] = new TourRoute
                {
                    Home = tour.Home,
                    Activity = tour.Destination,
                    Work = tour.Work,
                    Daily = 0d,
                };
            }

            return tours;
        }

        private static Dictionary<int, (int Link, double Fraction)[]>[] Splits(PhysicalRunInput input, bool returning)
        {
            var tables = new Dictionary<int, (int Link, double Fraction)[]>[input.Demand.Graph.Gates.Length];
            var seen = new bool[tables.Length];
            foreach (var tour in input.Tours)
            {
                var block = returning ? tour.Home : tour.Destination;
                if ((uint)block >= (uint)tables.Length || seen[block])
                    continue;
                seen[block] = true;
                var map = new Dictionary<int, (int Link, double Fraction)[]>();
                for (var node = 0; node < input.Demand.Graph.Nodes.Length; node++)
                {
                    var choices = input.Routing.Choices(block, node);
                    if (choices.IsEmpty)
                        continue;
                    var copy = new (int Link, double Fraction)[choices.Length];
                    for (var index = 0; index < choices.Length; index++)
                        copy[index] = (choices[index].Link, choices[index].Probability);
                    map[node] = copy;
                }

                tables[block] = map;
            }

            return tables;
        }
    }
}

public readonly record struct SimView(
    double Scheduled,
    double Activity,
    double Home,
    double Road,
    double Queued,
    double Roundoff,
    int Fallback,
    int RoadPackets,
    double Dt,
    int StepsPerBin,
    int Cells);
