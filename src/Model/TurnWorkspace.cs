namespace Megablock;

/// <summary>Owned by one synchronous solve after departures and parking.
/// Only share fixed inputs and temporary buffers. Never cache prices,
/// eligibility, grants, assignment rows or any returned result here.</summary>
internal sealed class TurnWorkspace
{
    internal readonly TurnAccessibility? Access;
    internal readonly double[] Workforce, Jobs, Available;
    internal readonly double[][] Positions;
    internal readonly ProposalScratch Proposals=new();
    private readonly Market.SlotPlan?[] _slots=new Market.SlotPlan?[Levels.Count];
    private TierScratch? _tiers;

    internal TurnWorkspace(TrafficParcel[] sites,TrafficSettings settings,TurnAccessibility? access=null)
    {
        Access=access;
        int n=sites.Length;
        var share=Math.Clamp(settings.EmployedResidentPercent,0,100)/100;
        Workforce=sites.Select(p=>p.Workers(share)).ToArray();
        Jobs=sites.Select(p=>Math.Max(0,p.Jobs)).ToArray();
        Available=Workforce.Select((w,i)=>w*(sites[i].Parking?.WorkerShare ?? 1)).ToArray();
        Positions=new double[Levels.Count][];
        if (n==0 || sites[0].Qualifications==null) return;
        for (int q=0;q<Levels.Count;q++)
        {
            var row=Positions[q]=new double[n];
            for (int i=0;i<n;i++) row[i]=Jobs[i]*sites[i].Qualifications!.Required[q];
        }
        SimulationProfile.Count("qualification tables built");
    }

    // The economic offers and parking shares are frozen across all rounds.
    internal Market.SlotPlan Slots(Market market,int level)
    {
        if (_slots[level] is { } cached)
        {
            SimulationProfile.Count("slot plans reused");
            return cached;
        }
        return _slots[level]=market.BuildSlots(Positions[level],level);
    }

    internal TierScratch BeginMatching()
    {
        if (_tiers==null) _tiers=new(Workforce.Length);
        else
        {
            _tiers.Reset();
            SimulationProfile.Count("matching buffers reused");
        }
        return _tiers;
    }

    internal sealed class TierScratch(int n)
    {
        internal readonly double[,] Hired=new double[n,Levels.Count], Wages=new double[n,Levels.Count],
            Filled=new double[n,Levels.Count], Pending=new double[n,Levels.Count];
        internal readonly double[] Supply=new double[n], Sums=new double[n];
        internal readonly List<int> Active=new(n);
        internal void Reset()
        {
            Array.Clear(Hired);
            Array.Clear(Wages);
            Array.Clear(Filled);
            Array.Clear(Pending);
            Array.Clear(Sums);
            Active.Clear();
            // Supply is completely overwritten before each use.
        }
    }

    internal sealed class ProposalScratch
    {
        internal double[] Demand=[], Factors=[], Decay=[];
        internal int[] Open=[];
        internal bool[] Proposed=[];
        internal readonly List<(int Destination,double Weight)> Weights=new();

        internal void Prepare(int homes,int slots,bool priced)
        {
            if (Demand.Length<slots)
            {
                Demand=new double[slots];
                Factors=new double[slots];
                Open=new int[slots];
                Weights.EnsureCapacity(slots);
                SimulationProfile.Count("proposal buffer expansions");
            }
            else SimulationProfile.Count("proposal buffers reused");
            if (!priced) return;
            if (Decay.Length<slots) Decay=new double[slots];
            if (Proposed.Length<homes) Proposed=new bool[homes];
            else Array.Clear(Proposed);
        }
    }
}
