namespace Megablock;

internal sealed partial class FractionalHiring
{
    // Delay-only control (10E). It limits increases from the preceding
    // assignment. Coordinated corridor clearing never uses this history.
    private sealed class ComparisonGrowth(WorkNetwork network,int homes,int slots)
    {
        private readonly double[][] _amounts=new double[homes][];
        private readonly double[] _prior=new double[slots];

        internal void Capture(int home,Flow[] row)
        {
            var amounts=_amounts[home]=new double[row.Length];
            for (int i=0;i<row.Length;i++) amounts[i]=row[i].Amount;
        }

        internal void Index(int home,Flow[] row)
        {
            for (int i=0;i<row.Length;i++) _prior[row[i].Slot]=_amounts[home][i];
        }

        internal void Clear(Flow[] row)
        {
            foreach (var p in row) _prior[p.Slot]=0;
        }

        internal double Limit(int home,int slot,int site,double proposed,TrafficDemand.Allocation fill,
            FractionalHiring hiring)
        {
            if (proposed<=_prior[slot]) return proposed;
            double increase=proposed-_prior[slot];
            double held=increase*(1-network.HiringStep(home,site));
            fill.Vacant[slot]+=held;
            fill.Residual[home]+=held;
            hiring.Deferred+=held;
            Hold(home,site,increase,held);
            return proposed-held;
        }
    }
}
