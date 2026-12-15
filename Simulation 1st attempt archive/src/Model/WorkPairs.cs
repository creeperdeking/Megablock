using System.Numerics;

namespace Megablock;

// Coordinates here are positions in the sorted active home and job arrays.
// Neither parking availability, bids nor current prices can remove a pair.
internal sealed class WorkPairs
{
    internal readonly Columns[] ByHome,ByJob;
    internal readonly int[] Jobs;
    internal readonly int[] HomeSlots,JobSlots;
    internal Columns ForHome(int home) => HomeSlots[home]<0 ? default : ByHome[HomeSlots[home]];
    internal int JobSlot(int home,int job) => ForHome(home).Slot(JobSlots[job]);
    internal readonly long Count;

    internal static int[] Slots(int sites,int[] active)
    {
        var slots=new int[sites];
        Array.Fill(slots,-1);
        for (int i=0;i<active.Length;i++) slots[active[i]]=i;
        return slots;
    }

    internal WorkPairs(int[] homes,int[] jobs,TurnAccessibility access,TravelTable outward,TravelTable homeward,
        CancellationToken token)
    {
        using var stage=SimulationProfile.Stage("work pair index");
        ByHome=new Columns[homes.Length];
        ByJob=new Columns[jobs.Length];
        Jobs=jobs;
        HomeSlots=Slots(outward.Length,homes);
        JobSlots=Slots(outward.Length,jobs);
        var reverse=new ulong[jobs.Length][];
        for (int j=0;j<jobs.Length;j++) reverse[j]=new ulong[(homes.Length+63)/64];
        long oneWay=0;
        for (int h=0;h<homes.Length;h++)
        {
            token.ThrowIfCancellationRequested();
            var bits=new ulong[(jobs.Length+63)/64];
            for (int j=0;j<jobs.Length;j++)
            {
                int a=homes[h],b=jobs[j];
                if (!access.WorkRoute(a,b))
                {
                    // A finite leg with no return keeps its damped route share
                    // for display. It can never enter the hiring catchment.
                    if (access.ShoppingCandidate(a,b) ||
                        double.IsFinite(outward[a][b])==double.IsFinite(homeward[a][b])) continue;
                    oneWay++;
                }
                bits[j>>6]|=1UL<<(j&63);
                reverse[j][h>>6]|=1UL<<(h&63);
            }
            ByHome[h]=new(bits,jobs.Length);
            Count+=ByHome[h].Count;
        }
        for (int j=0;j<jobs.Length;j++) ByJob[j]=new(reverse[j],homes.Length);
        SimulationProfile.Count("work index payload bytes",ByHome.Sum(r=>r.Bytes)+ByJob.Sum(r=>r.Bytes));
        SimulationProfile.Count("work reporting only pairs",oneWay);
    }

    // Store a prefix count per 64 columns for constant-time random bids.
    // Sequential sweeps visit set bits in original order without allocations.
    internal readonly struct Columns
    {
        private readonly ulong[]? _bits;
        private readonly int[]? _before;
        internal readonly int Count;
        internal long Bytes => (_bits?.LongLength ?? 0)*(sizeof(ulong)+sizeof(int));
        internal Columns(int width) => Count=width;
        internal Columns(ulong[] bits,int width)
        {
            int count=0;
            foreach (ulong word in bits) count+=BitOperations.PopCount(word);
            Count=count;
            if (count==width) return;
            _bits=bits;
            _before=new int[bits.Length];
            for (int i=1;i<bits.Length;i++)
                _before[i]=_before[i-1]+BitOperations.PopCount(bits[i-1]);
        }

        internal int Find(int column)
        {
            if (_bits==null) return (uint)column<Count ? column : -1;
            if ((uint)(column>>6)>=_bits.Length) return -1;
            ulong word=_bits[column>>6],bit=1UL<<(column&63);
            return (word&bit)==0 ? -1 : _before![column>>6]+BitOperations.PopCount(word&(bit-1));
        }

        internal int Slot(int column)
        {
            int i=Find(column);
            return i>=0 ? i : throw new InvalidOperationException("Work request outside the free-flow catchment.");
        }

        public Enumerator GetEnumerator() => new(_bits,Count);
        internal struct Enumerator(ulong[]? bits,int count)
        {
            private int _word=-1;
            private ulong _remaining;
            public int Current { get; private set; }=-1;
            public bool MoveNext()
            {
                if (bits==null) return ++Current<count;
                while (_remaining==0)
                {
                    if (++_word>=bits.Length) return false;
                    _remaining=bits[_word];
                }
                Current=(_word<<6)+BitOperations.TrailingZeroCount(_remaining);
                _remaining&=_remaining-1;
                return true;
            }
        }
    }
}
