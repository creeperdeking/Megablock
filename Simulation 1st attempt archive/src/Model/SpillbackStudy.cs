using P = Megablock.SimulationParameters;
﻿using System.Diagnostics;

namespace Megablock;

/// <summary>
/// One fixed-demand pricing pass for studies or adaptive feedback. Aligned movement requests mix statistically within
/// each purpose and direction. No travel waves, vehicle identities or trip credits.
/// </summary>
internal sealed partial class SpillbackStudy
{
    // Test and benchmark hooks. Calls are omitted from game builds.
    static partial void SupplySwitch(ref int sweeps);
    static partial void SupplyScratch(ref List<int>? touched);
    partial void CompileSections(AccessRoutes routes, CancellationToken token);
    partial void ProjectSections();
    partial void ExpandSections();
    partial void TraceSupplySearch();
    partial void TraceReconciliation(bool start);
    static partial void Checkpoint(string stage);
    static partial void Frontier(bool storage,int count,int sweep);
    partial void CheckSkipped(int road,int mask);
    partial void SampleCuts(bool storage,int sweep,bool finished);
    partial void TraceStart(AccessRoutes routes, AccessRoutes.Demand demand);
    partial void TraceEnd(Pressure[] resources);
    partial void TraceBin(int bin);
    partial void TraceLimit(int road,double total);
    partial void TraceShortage(int road,int kind,double amount);
    partial void TraceForward(ref Flow flow,double cut);
    partial void TraceReschedule(int road);
    partial void TraceBlock(int slot,double cut);
    partial void TracePath(int road,bool storage);
    partial void TraceCommit(int bin);

    private const int Classes = 4;
    private const int PerHour = TrafficSettings.StepsPerHour;
    private const double Epsilon = 1e-10;
    // A sub-threshold deficit becomes recorded rounding in every bin.
    // Keep its aggregate below the daily ledger tolerance at metro scale.
    private const double SupplyEpsilon = 1e-12;
    private const int MaxSweeps = P.Solver.MaxSweeps;

    internal sealed class Road
    {
        public double PeakQueue, PeakHeld, PeakDischarge, BlockedAttempts;
        public int FullBins;
        internal readonly List<int> Incoming = new(), Outgoing = new();
        internal double Storage, Capacity;
    }

    internal sealed class Ledger
    {
        public double Requested, Finished, Held, Queued, QueueHours;
        private double _requestError, _finishError;

        // Sum millions of small flows without losing them in city totals.
        private static void Accumulate(ref double total, ref double error, double amount)
        {
            double increment = amount - error;
            double sum = total + increment;
            error = (sum - total) - increment;
            total = sum;
        }
        public void Request(double amount) => Accumulate(ref Requested, ref _requestError, amount);
        public void Finish(double amount) => Accumulate(ref Finished, ref _finishError, amount);
        public double Balance => Requested - Finished - Held - Queued;
    }

    // One directed movement, external entry or trip end. Pending includes
    // unserved requests still upstream, so never sum it as a vehicle stock.
    private struct Movement(int from, int to, int gate, int kind, double daily)
    {
        public readonly int From = from, To = to, Gate = gate, Kind = kind;
        public readonly double Daily = daily;
        public double Pending;
        public int Slot;
    }

    // One authoritative grant per movement. Keep the two fields needed
    // by repeated supply sweeps contiguous, in the original order within
    // each road and class. All other loops keep the original arc order.
    private struct Flow(int to)
    {
        public readonly int To=to;
        public double Grant;
    }

    private struct State
    {
        public double In, Out, Queue, Held, DelaySeconds, RunningSeconds;
    }

    public Road[] Roads { get; }
    public Ledger[] Journeys { get; } = [new(), new(), new(), new()];
    public GateDelay[] Delays { get; }
    public double MaxServiceExcess { get; private set; }
    public double MaxStorageExcess { get; private set; }
    public double Rounding { get; private set; }
    public int Periods { get; private set; }
    public int SupplySweeps { get; private set; }
    public int StorageSweeps { get; private set; }
    public double StorageMs { get; private set; }
    private readonly SignalTiming? _timing;
    private readonly bool _finite;
    private readonly Movement[] _moves;
    private readonly int[] _firstByClass;
    private readonly Flow[] _flows;
    private readonly bool[] _pending;
    private readonly byte[] _changed;
    private readonly State[] _state;
    private readonly int[] _active;
    private readonly double[] _service, _requests, _served;
    private int[] _next, _front;
    private int _count;

    private static double Volume(EdgeVolume v, int k) => k switch
    {
        0 => v.WorkOut, 1 => v.WorkBack, 2 => v.ShopOut, _ => v.ShopBack
    };

    private SpillbackStudy(AccessRoutes routes, AccessRoutes.Demand demand, bool finite, SignalTiming? timing)
    {
        _finite = finite;
        _timing = timing;
        Roads = routes.Graph.Links.Select(l => new Road {
            Storage = finite ? l.LengthMeters * l.Lanes * RoadFlow.JamDensityPerLane : double.PositiveInfinity,
            Capacity = l.CapacityPerHour / PerHour
        }).ToArray();
        _active = Enumerable.Range(0, Roads.Length).Where(l => demand.Desired[l].Daily > 0).ToArray();
        _state = new State[Classes * Roads.Length];
        _next = new int[_active.Length];
        _front = new int[_active.Length];
        _service = new double[routes.Gates];
        _requests = new double[routes.Gates];
        _served = new double[routes.Gates];
        Delays = new GateDelay[routes.Gates];
        var moves = new List<Movement>();
        void Add(int from, int to, int gate, int k, double daily)
        {
            if (daily < -1e-7) throw new InvalidOperationException("Inconsistent turn totals.");
            if (daily <= Epsilon) return;
            if (from >= 0) Roads[from].Outgoing.Add(moves.Count);
            if (to >= 0) Roads[to].Incoming.Add(moves.Count);
            moves.Add(new(from, to, gate, k, daily));
        }
        // Only arcs entering a road are movements. Counting the road -> phase
        // arcs as well would duplicate both the request and its waiting time.
        foreach (var arc in demand.Arcs)
        {
            if (arc.To >= Roads.Length) continue;
            bool signal = arc.From >= Roads.Length;
            int from = signal ? (arc.From - Roads.Length) / 2 : arc.From;
            for (int k = 0; k < Classes; k++)
                Add(from, arc.To, signal ? arc.From : -1, k, Volume(arc.Demand, k));
        }
        foreach (int l in _active)
        for (int k = 0; k < Classes; k++)
        {
            double entry = Volume(demand.Desired[l], k), exit = entry;
            foreach (int i in Roads[l].Incoming) if (moves[i].Kind == k) entry -= moves[i].Daily;
            foreach (int i in Roads[l].Outgoing) if (moves[i].Kind == k) exit -= moves[i].Daily;
            Add(-1, l, -1, k, entry);
            Add(l, -1, -1, k, exit);
        }
        _moves = moves.ToArray();
        // Supply sweeps revisit the same movements millions of times.
        // Index by road and demand class once, preserving insertion order
        // within each class and leaving the joint storage calculation intact.
        _firstByClass=new int[_state.Length+1];
        _pending=new bool[Roads.Length];
        _changed=new byte[Roads.Length];
        _flows=new Flow[_moves.Length];
        int offset=0;
        for (int l=0;l<Roads.Length;l++)
        for (int k=0;k<Classes;k++)
        {
            _firstByClass[l*Classes+k]=offset;
            foreach (int i in Roads[l].Outgoing)
                if (_moves[i].Kind==k)
                {
                    _moves[i].Slot=offset;
                    _flows[offset++]=new(_moves[i].To);
                }
        }
        _firstByClass[^1]=offset;
        foreach (ref var m in _moves.AsSpan())
            if (m.From<0)
            {
                m.Slot=offset;
                _flows[offset++]=new(m.To);
            }
    }

    internal static SpillbackStudy Run(AccessRoutes routes, AccessRoutes.Demand demand, TrafficSettings settings,
        bool finite, CancellationToken token, Pressure[] resources, SignalTiming? timing)
    {
        Checkpoint("aggregate and signals");
        var result = new SpillbackStudy(routes, demand, finite, timing);
        result.CompileSections(routes,token);
        result.TraceStart(routes,demand);
        Checkpoint("spillback setup");
        double[] previous = new double[Classes], weights = new double[Classes];
        for (int bin = 0; bin < TrafficSettings.Steps; bin++)
        {
            token.ThrowIfCancellationRequested();
            weights[0] = TrafficSettings.Fraction(settings.ToWork, bin);
            weights[1] = TrafficSettings.Fraction(settings.FromWork, bin);
            weights[2] = TrafficSettings.Fraction(settings.Shopping, bin);
            weights[3] = settings.ShoppingReturnFraction(bin);
            if (weights[0] + weights[1] + weights[2] + weights[3] == 0 &&
                !result._moves.Any(m => m.Pending > Epsilon)) continue;
            result.Step(routes, weights, bin, bin == 0 || !weights.AsSpan().SequenceEqual(previous), token, resources);
            (previous, weights) = (weights, previous);
        }
        Checkpoint("commit bin");
        foreach (int l in result._active)
        {
            for (int k = 0; k < Classes; k++)
            {
                ref var state = ref result._state[l * Classes + k];
                result.Journeys[k].Queued += state.Queue;
                result.Journeys[k].Held += state.Held;
            }
            double Price(int k)
            {
                ref var state = ref result._state[l * Classes + k];
                double daily = Volume(demand.Desired[l], k);
                return daily > 0 ? Math.Max(state.RunningSeconds, state.DelaySeconds / daily) : state.RunningSeconds;
            }
            result.Delays[l] = new(Price(0), Price(1));
            var r = resources[l];
            r.Delay = result.Delays[l];
            r.ShoppingDelay = new(Price(2), Price(3));
            r.BlockedEntry = result.Roads[l].BlockedAttempts > 1e-6;
            r.MaxBacklog = result.Roads[l].PeakQueue;
            for (int k = 0; k < Classes; k++)
            {
                r.EndBacklog += result._state[l * Classes + k].Queue;
                r.ExposureHours += Price(k) * Volume(demand.Desired[l], k) / 3600;
            }
        }
        if (timing != null)
        {
            // The road penalty also includes slower running. Only actual
            // queue exposure can overlap a wait at the downstream light.
            double Wait(int l, int k)
            {
                double daily = Volume(demand.Desired[l], k);
                return daily > 0 ? result._state[l * Classes + k].DelaySeconds / daily : 0;
            }
            timing.Apply(resources, l => new EdgeVolume {
                WorkOut = Wait(l,0), WorkBack = Wait(l,1), ShopOut = Wait(l,2), ShopBack = Wait(l,3)
            });
            for (int g = routes.Links; g < routes.Gates; g++) result.Delays[g] = resources[g].Delay;
        }
        result.TraceEnd(resources);
        return result;
    }

    private void Signals(AccessRoutes routes)
    {
        double Rate(int g) => _requests[g] > Epsilon ? Math.Max(.001, _requests[g] * PerHour) : 0;
        (double, double) Demand(int l) => (Rate(routes.Left(l)), Rate(routes.Through(l)));
        _timing?.ResetPlan();
        Array.Clear(_service);
        foreach (var junction in routes.Junctions)
        {
            bool needed = false;
            foreach (var a in junction.Approaches)
                if (Demand(a.IncomingLink) != (0d, 0d)) { needed = true; break; }
            if (!needed) continue;
            foreach (var a in IntersectionModel.SignalService(junction, Demand))
            {
                if (a.Infeasible) throw new InvalidOperationException("Infeasible signal plan.");
                _timing?.Plan(a);
                const double lane = IntersectionModel.SaturationFlowPerLane / PerHour;
                _service[routes.Left(a.IncomingLink)] = a.LeftGreen * lane * IntersectionModel.LeftTurnLanes;
                _service[routes.Through(a.IncomingLink)] = a.ThroughCapacity(lane);
            }
        }
    }

    private void Schedule(int l)
    {
        if (l < 0 || _pending[l]) return;
        _pending[l] = true;
        _next[_count++] = l;
    }

    private void Reduce(ref Movement m, double fraction)
    {
        double cut = _flows[m.Slot].Grant * fraction;
        if (cut <= 0) return;
        _flows[m.Slot].Grant -= cut;
        if (m.From >= 0) _state[m.From * Classes + m.Kind].Out -= cut;
        if (m.To >= 0) _state[m.To * Classes + m.Kind].In -= cut;
    }

    // A grant belongs to both ends of a movement. Reducing it therefore
    // propagates either a supply shortage forward or blocked space backward.
    private void LimitSupply(int l)
    {
        // Keep the road frontier and its order, including roads touched
        // earlier in this sweep. Only a change to this class's grants
        // can invalidate its supply check. Storage still checks all four.
        int mask=_changed[l];
        CheckSkipped(l,mask);
        _changed[l]=0;
        while (mask!=0)
        {
            int k=System.Numerics.BitOperations.TrailingZeroCount((uint)mask);
            mask&=mask-1;
            int index=l*Classes+k;
            ref var s=ref _state[index];
            if (s.Out<=s.Queue+s.In+SupplyEpsilon) continue;
            var outgoing=_flows.AsSpan(_firstByClass[index],_firstByClass[index+1]-_firstByClass[index]);
            double shortage=s.Out-s.Queue-s.In;
            TraceShortage(l,k,shortage);
            // Spend downstream slack first, then the local exit (always
            // appended last). Preserve the original ratio and rounding.
            foreach (ref var m in outgoing)
            {
                if (m.Grant==0) continue;
                // The original local-exit step applied its own epsilon
                // after subtracting the queue and inflow separately.
                if (m.To<0 && shortage<=SupplyEpsilon) break;
                double amount=Math.Min(shortage,m.Grant);
                if (m.To>=0)
                {
                    ref var target=ref _state[m.To*Classes+k];
                    double available=target.Queue+target.In-target.Out;
                    if (available<=0) continue;
                    amount=Math.Min(amount,available);
                }
                CutSupply(ref m,ref s,k,amount/m.Grant);
                shortage-=amount;
                if (shortage<=SupplyEpsilon) break;
            }
            if (shortage>SupplyEpsilon)
            {
                double fraction=Math.Min(1,shortage/s.Out);
                foreach (ref var m in outgoing)
                {
                    if (m.Grant==0) continue;
                    CutSupply(ref m,ref s,k,fraction);
                    TraceReschedule(m.To);
                    Schedule(m.To);
                }
            }
            // Retain a possible floating-point remainder on a revisit.
            if (s.Out>s.Queue+s.In+SupplyEpsilon) _changed[l]|=(byte)(1<<k);
        }
    }

    private void CutSupply(ref Flow m,ref State source,int k,double fraction)
    {
        double cut=m.Grant*fraction;
        if (cut<=0) return;
        TraceForward(ref m,cut);
        m.Grant-=cut;
        source.Out-=cut;
        if (m.To<0) return;
        _state[m.To*Classes+k].In-=cut;
        _changed[m.To]|=(byte)(1<<k);
    }

    private void LimitStorage(int l)
    {
        var road = Roads[l];
        double end = 0;
        for (int k = 0; k < Classes; k++)
        {
            ref var s = ref _state[l * Classes + k];
            end += s.Queue + s.In - s.Out;
        }
        if (end <= road.Storage + Epsilon) return;
        Span<double> extra = stackalloc double[Classes];
        double growth = 0;
        for (int k = 0; k < Classes; k++)
        {
            ref var s = ref _state[l * Classes + k];
            double increase = Math.Max(0, s.In - s.Out);
            growth += increase;
            extra[k] = increase > 0 ? Math.Min(1, increase / s.In) : 0;
        }
        if (growth <= Epsilon) return;
        // Allow vacancies created during this bin. A full road with 100
        // departures can receive 100, even when it started with no free space.
        // Reduce the classes adding to the queue. Cutting a class that
        // is already draining would invalidate its simultaneous discharge.
        double share = Math.Min(1, (end - road.Storage) / growth);
        foreach (int i in road.Incoming)
        {
            ref var m = ref _moves[i];
            double denied = share * extra[m.Kind];
            if (_flows[m.Slot].Grant == 0 || denied == 0) continue;
            TraceBlock(m.Slot,_flows[m.Slot].Grant*denied);
            if (m.From >= 0) road.BlockedAttempts += _flows[m.Slot].Grant * denied;
            Reduce(ref m, denied);
            Schedule(m.From);
        }
    }

    // A proportional cut can circulate around a loop for hundreds of
    // sweeps. Remove the remaining excess along a simple path to a trip
    // end or a downstream queue. Intermediate roads lose exactly the
    // same incoming and outgoing grant. Unserved requests remain pending.
    private void FinishSupply(CancellationToken token)
    {
        var parent = new int[Roads.Length];
        List<int>? touched = null;
        SupplyScratch(ref touched);
        if (touched!=null) Array.Fill(parent,-1);
        var search = new Queue<int>();
        foreach (int start in _active)
        for (int k = 0; k < Classes; k++)
        {
            ref var source = ref _state[start * Classes + k];
            for (int pass = 0; source.Out > source.Queue + source.In + SupplyEpsilon; pass++)
            {
                token.ThrowIfCancellationRequested();
                if (pass == MaxSweeps) throw new InvalidOperationException("Supply path limit reached.");
                TraceSupplySearch();
                if (touched==null) Array.Fill(parent, -1);
                else
                {
                    // Reset every discovery, even the spare endpoint and
                    // nodes still in the queue when the search stopped.
                    foreach (int road in touched) parent[road]=-1;
                    touched.Clear();
                    touched.Add(start);
                }
                parent[start] = -2;
                search.Clear();
                search.Enqueue(start);
                int tail = -1;
                double amount = source.Out - source.Queue - source.In;
                while (tail < 0 && search.TryDequeue(out int l))
                {
                    TracePath(l,false);
                    foreach (int i in Roads[l].Outgoing)
                    {
                        ref var m = ref _moves[i];
                        if (m.Kind != k || _flows[m.Slot].Grant <= 0) continue;
                        if (m.To < 0) { tail = i; break; }
                        if (parent[m.To] != -1) continue;
                        parent[m.To] = i;
                        touched?.Add(m.To);
                        ref var target = ref _state[m.To * Classes + k];
                        double spare = target.Queue + target.In - target.Out;
                        if (spare > 0)
                        {
                            amount = Math.Min(amount, spare);
                            tail = i;
                            break;
                        }
                        search.Enqueue(m.To);
                    }
                }
                if (tail < 0) throw new InvalidOperationException($"No supply path from {start}, gap {amount}.");
                for (int i = tail; i >= 0; i = parent[_moves[i].From])
                    amount = Math.Min(amount, _flows[_moves[i].Slot].Grant);
                for (int i = tail; i >= 0; i = parent[_moves[i].From])
                    Reduce(ref _moves[i], amount / _flows[_moves[i].Slot].Grant);
            }
        }
        foreach (int l in _active) _pending[l] = false;
        _count = 0;
    }

    private double Excess(int l)
    {
        double end=0;
        for (int k=0;k<Classes;k++)
        {
            ref var s=ref _state[l*Classes+k];
            end+=s.Queue+s.In-s.Out;
        }
        return end-Roads[l].Storage;
    }

    // Mirror FinishSupply for the other direction of propagation. A full
    // cycle can return almost the entire denied entry on every sweep.
    // Walk back to a road with space or an external start. Each intermediate
    // road loses equal inflow and outflow, so its total storage is unchanged.
    private void FinishStorage(CancellationToken token)
    {
        var next=new int[Roads.Length];
        var search=new Queue<int>();
        double Available(int i)
        {
            ref var m=ref _moves[i];
            ref var s=ref _state[m.To*Classes+m.Kind];
            int outgoing=next[m.To];
            // A simultaneous cut of this same class releases the supply
            // we need. Otherwise the class must still cover its discharge
            // from its opening queue and the reduced incoming grant.
            return outgoing>=0 && _moves[outgoing].Kind==m.Kind
                ? _flows[m.Slot].Grant : Math.Min(_flows[m.Slot].Grant,s.Queue+s.In-s.Out);
        }
        foreach (int start in _active)
        {
            for (int pass=0;Excess(start)>Epsilon;pass++)
            {
                token.ThrowIfCancellationRequested();
                if (pass==MaxSweeps) throw new InvalidOperationException($"Storage path limit on road {start}, excess {Excess(start)}.");
                Array.Fill(next,-1);
                next[start]=-2;
                search.Clear();
                search.Enqueue(start);
                int first=-1;
                double amount=Excess(start);
                while (first<0 && search.TryDequeue(out int l))
                {
                    TracePath(l,true);
                    foreach (int i in Roads[l].Incoming)
                    {
                        if (Available(i)<=SupplyEpsilon) continue;
                        int from=_moves[i].From;
                        if (from<0) { first=i; break; }
                        if (next[from]!=-1) continue;
                        next[from]=i;
                        double spare=-Excess(from);
                        if (spare>Epsilon)
                        {
                            amount=Math.Min(amount,spare);
                            first=i;
                            break;
                        }
                        search.Enqueue(from);
                    }
                }
                if (first<0) throw new InvalidOperationException($"No storage path to {start}, excess {amount}, " +
                    $"reached {next.Count(i=>i!=-1)}, total excess {Enumerable.Range(0,next.Length).Where(l=>next[l]!=-1).Sum(Excess)}.");
                for (int i=first;i>=0;i=next[_moves[i].To])
                    amount=Math.Min(amount,Available(i));
                for (int i=first;i>=0;i=next[_moves[i].To])
                {
                    ref var m=ref _moves[i];
                    if (m.From>=0) Roads[m.To].BlockedAttempts+=amount;
                    Reduce(ref m,amount/_flows[m.Slot].Grant);
                }
            }
        }
        if (_active.Any(l=>Excess(l)>Epsilon))
            throw new InvalidOperationException("Residual storage path exceeded road storage.");
        foreach (int l in _active) _pending[l]=false;
        _count=0;
    }

    // A later path can cross a previously balanced road. Subtracting its
    // grant from both ends can round differently if the two totals differ.
    // Revisit the actual grants before commit, keeping both original limits.
    private void RecheckPaths(bool storage,CancellationToken token)
    {
        for (int pass=0;_state.Any(s=>s.Out>s.Queue+s.In+SupplyEpsilon);pass++)
        {
            token.ThrowIfCancellationRequested();
            if (pass==MaxSweeps)
                throw new InvalidOperationException($"Supply reconciliation incomplete. Gap {_state.Max(s=>s.Out-(s.Queue+s.In))}.");
            SimulationProfile.Count("supply path rechecks");
            FinishSupply(token);
            if (storage && _active.Any(l=>Excess(l)>Epsilon)) FinishStorage(token);
        }
    }

    private int Solve(bool storage, CancellationToken token)
    {
        int limit = MaxSweeps;
        // Only the forward proportional sweeps can hand off earlier.
        // Storage, path search and rounding rechecks keep their full limits.
        if (!storage) SupplySwitch(ref limit);
        if (!storage) ProjectSections();
        int sweep = 0;
        for (; _count > 0; sweep++)
        {
            SampleCuts(storage,sweep,false);
            token.ThrowIfCancellationRequested();
            if (sweep == limit)
            {
                if (!storage) ExpandSections();
                Checkpoint(storage ? "storage" : "supply");
                if (!storage) TraceReconciliation(true);
                if (storage) FinishStorage(token);
                else FinishSupply(token);
                Checkpoint(storage ? "storage paths" : "supply paths");
                RecheckPaths(storage,token);
                if (!storage) TraceReconciliation(false);
                break;
            }
            (_front, _next) = (_next, _front);
            int count = _count;
            Frontier(storage,count,sweep);
            _count = 0;
            for (int i = 0; i < count; i++) _pending[_front[i]] = false;
            for (int i = 0; i < count; i++)
            {
                if (storage) LimitStorage(_front[i]);
                else LimitSupply(_front[i]);
            }
        }
        if (!storage) ExpandSections();
        SampleCuts(storage,sweep,true);
        return sweep;
    }

    // With spillback, unmet movement requests can still be several roads
    // upstream. Report peak service use from reconciled grants only.
    private static void Peak(Pressure r, int bin, double passed, double limit)
    {
        if (limit <= 0 || passed <= Epsilon || passed <= r.PeakRatio * limit) return;
        r.PeakBin = bin;
        r.PeakRatio = Math.Min(1, passed / limit);
        r.MeteredPerHour = passed * PerHour;
        r.ServicePerHour = limit * PerHour;
    }

    private void Step(AccessRoutes routes, double[] weights, int bin, bool replan, CancellationToken token,
        Pressure[] resources)
    {
        using var stage=SimulationProfile.Stage("prepare spillback bin");
        TraceBin(bin);
        Checkpoint("commit bin");
        Array.Clear(_requests);
        foreach (ref var m in _moves.AsSpan())
        {
            double added = m.Daily * weights[m.Kind];
            if (m.From < 0) Journeys[m.Kind].Request(added);
            m.Pending += added;
            if (m.Gate >= 0) _requests[m.Gate] += m.Pending;
        }
        if (replan)
        {
            Periods++;
            Signals(routes);
        }
        foreach (ref var m in _moves.AsSpan())
        {
            _flows[m.Slot].Grant = m.Pending;
            if (m.Gate >= 0 && _requests[m.Gate] > _service[m.Gate])
                _flows[m.Slot].Grant *= _service[m.Gate] / _requests[m.Gate];
            if (m.From >= 0) _state[m.From * Classes + m.Kind].Out += _flows[m.Slot].Grant;
            if (m.To >= 0) _state[m.To * Classes + m.Kind].In += _flows[m.Slot].Grant;
        }
        foreach (int l in _active)
        {
            double total = 0;
            for (int k = 0; k < Classes; k++) total += _state[l * Classes + k].Out;
            TraceLimit(l,total);
            if (total > Roads[l].Capacity)
                foreach (int i in Roads[l].Outgoing) Reduce(ref _moves[i], 1 - Roads[l].Capacity / total);
            _changed[l]=(1<<Classes)-1;
            Schedule(l);
        }
        Checkpoint("prepare bin");
        stage.Next("spillback supply");
        SupplySweeps = Math.Max(SupplySweeps, Solve(false, token));
        Checkpoint("supply");
        stage.Next("spillback storage");
        if (_finite)
        {
            // Complete the forward pass before restricting entry. Otherwise
            // an upstream shortage could make an apparent blockage disappear.
            long start = Stopwatch.GetTimestamp();
            foreach (int l in _active) LimitStorage(l);
            StorageSweeps = Math.Max(StorageSweeps, 1 + Solve(true, token));
            StorageMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        Checkpoint("storage");
        stage.Next("commit spillback bin");
        TraceCommit(bin);
        // Commit once, after all bounds hold. Only held entries and road
        // queues contribute exposure. Unpaid downstream requests do not.
        Array.Clear(_served);
        foreach (ref var m in _moves.AsSpan())
        {
            m.Pending -= _flows[m.Slot].Grant;
            if (m.Gate >= 0) _served[m.Gate] += _flows[m.Slot].Grant;
            if (m.To < 0) Journeys[m.Kind].Finish(_flows[m.Slot].Grant);
            if (m.From >= 0) continue;
            ref var s = ref _state[m.To * Classes + m.Kind];
            Charge(ref s, m.Kind, (s.Held + m.Pending) / 2);
            s.Held = m.Pending;
        }
        foreach (int l in _active)
        {
            var road = Roads[l];
            double queued = 0, held = 0, passed = 0, prior = 0;
            for (int k = 0; k < Classes; k++)
            {
                ref var s = ref _state[l * Classes + k];
                prior += s.Queue;
                double end = s.Queue + s.In - s.Out;
                Rounding += Math.Max(0, -end);
                Charge(ref s, k, (s.Queue + Math.Max(0, end)) / 2);
                queued += s.Queue = Math.Max(0, end);
                held += s.Held;
                passed += s.Out;
                s.In = s.Out = 0;
            }
            var run = VolumeDelay.Estimate(routes.Graph.Links[l], Math.Max(0, passed) * PerHour);
            for (int k = 0; k < Classes; k++)
                _state[l * Classes + k].RunningSeconds += weights[k] * run.ExtraDelaySeconds;
            _timing?.Road(l, prior + queued > 1e-8 ? 1 : 0, road.Capacity > 0 ? passed/road.Capacity : 1);
            road.PeakDischarge = Math.Max(road.PeakDischarge, passed);
            road.PeakQueue = Math.Max(road.PeakQueue, queued);
            road.PeakHeld = Math.Max(road.PeakHeld, held);
            if (queued >= road.Storage - 1e-7) road.FullBins++;
            MaxStorageExcess = Math.Max(MaxStorageExcess, queued - road.Storage);
            MaxServiceExcess = Math.Max(MaxServiceExcess, passed - road.Capacity);
            Peak(resources[l], bin, passed, road.Capacity);
            for (int g = routes.Left(l); g <= routes.Through(l); g++)
            {
                MaxServiceExcess = Math.Max(MaxServiceExcess, _served[g] - _service[g]);
                Peak(resources[g], bin, _served[g], _service[g]);
            }
        }
        _timing?.Accumulate(new EdgeVolume { WorkOut = weights[0], WorkBack = weights[1],
            ShopOut = weights[2], ShopBack = weights[3] }, _requests, _service);
    }

    private void Charge(ref State state, int kind, double mean)
    {
        Journeys[kind].QueueHours += mean / PerHour;
        state.DelaySeconds += mean * TrafficSettings.Minutes * 60;
    }
}
