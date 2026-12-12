namespace Megablock;

public readonly record struct RetailReach(double? NearestSeconds, double Capacity,
    double Disconnected, double Unknown);

/// <summary>Per-block planning outcomes. Pay, productivity, price and variety are
/// ratios to a fixed reference, never currency or physical activity credits.</summary>
public sealed record BlockEconomy(
    double EffectiveOffices, double Productivity, double OfficePay, double OfficeFilled,
    double ResidentPayTotal, double RetailFilled, double CustomerMarket, double BasketPrice,
    double Variety, double VisitCapacity, double Customers, double VisitsRequested,
    double VisitsServed, double Unmet, double Unresolved, double BasketTotal, double ShopSeconds);

internal sealed class Payroll(int n)
{
    internal readonly double[] OfficeFilled = new double[n];
    internal readonly double[] PremiumAtHome = new double[n];
}

internal sealed record RetailPlan((int Destination, double Visits)[][] ByOrigin, double[] Demand,
    double[] Capacity, double[] Customers, double[] Unmet, double[] Residual)
{
    internal double Unserved => Unmet.Sum() + Residual.Sum();

    internal double ChangedShare(RetailPlan other)
    {
        double demand = Demand.Sum();
        if (demand <= 0) return 0;
        var held = new double[Demand.Length];
        double common = 0;
        for (int h = 0; h < Demand.Length; h++)
        {
            foreach (var (j,v) in ByOrigin[h]) held[j] = v;
            foreach (var (j,v) in other.ByOrigin[h]) common += Math.Min(v, held[j]);
            common += Math.Min(Unmet[h], other.Unmet[h]) + Math.Min(Residual[h], other.Residual[h]);
            foreach (var (j,_) in ByOrigin[h]) held[j] = 0;
        }
        return Math.Max(0, 1 - common/demand);
    }
}

/// <summary>One set of frozen economic offers for a planning turn. Service
/// capacity follows current staffing. All demand is in persons or daily visits.</summary>
internal sealed class Market
{
    // Provisional game parameters. Convert a premium or saving to seconds
    // using the example 160/day, 80/basket and 20/hour valuation.
    private const double PaySeconds = 8*3600, BasketSeconds = 4*3600;
    private const double OfficeHalfLife = 600, DistrictHalfLife = 300;
    private const double OfficeScale = 10000, RetailScale = 10000;
    private const double VisitsPerEmployee = 20, VisitsPerSquareMetre = .5;
    private readonly JobSites[] _jobs;
    private readonly double[] _floor, _visits;
    private readonly double[][] _shopOut, _shopBack;
    private readonly double _tauShop;
    private readonly double[] _offices, _productivity, _market;
    internal double[] Wage { get; }
    internal double[] Price { get; }
    internal double[] Variety { get; }

    internal Market(WorkAccess start, BlockStock[] stocks, double[][] shopOut, double[][] shopBack,
        CancellationToken token)
    {
        int n = stocks.Length;
        _jobs = stocks.Select(b => b.ActiveJobs).ToArray();
        _floor = start.Parcels.Select(p => p.CommercialFloorM2).ToArray();
        _shopOut = shopOut;
        _shopBack = shopBack;
        var settings = start.Settings;
        _tauShop = settings.TauShopSeconds > 0 ? settings.TauShopSeconds : 480;
        _visits = start.Parcels.Select(p => p.Population * Math.Clamp(settings.ShoppingVisitsPercent,0,100)/100).ToArray();
        _offices = new double[n];
        _market = new double[n];
        _productivity = new double[n];
        Wage = new double[n];
        Price = new double[n];
        Variety = new double[n];

        // Bootstrap legacy cities once with neutral hiring and shopping at
        // starting costs. Never mix a new city's demand with prior sales.
        var office = new double[n];
        var retail = new double[n];
        var sales = new double[n];
        bool cold = stocks.All(s => s.Last?.Economy == null);
        for (int i = 0; i < n; i++)
        {
            var jobs = _jobs[i];
            Check(start.Jobs[i],jobs.Total);
            var prior = stocks[i].Last?.Economy;
            double fill = jobs.Total > 0 ? Math.Clamp(1 - start.Limited.Vacant[i]/jobs.Total,0,1) : 0;
            office[i] = cold ? jobs.Office * fill : Math.Clamp(prior?.OfficeFilled ?? 0,0,jobs.Office);
            retail[i] = cold ? jobs.Commercial * fill : Math.Clamp(prior?.RetailFilled ?? 0,0,jobs.Commercial);
            sales[i] = Math.Clamp(prior?.Customers ?? 0,0,Capacity(i, retail[i]));
        }
        if (cold) sales = Shop(retail, token, neutral:true).Customers;

        for (int i = 0; i < n; i++)
        {
            token.ThrowIfCancellationRequested();
            for (int j = 0; j < n; j++)
            {
                if (office[j] > 0)
                    _offices[i] += office[j] * Access(start.Outward[i][j], start.Homeward[i][j], OfficeHalfLife);
                if (sales[j] > 0)
                    _market[i] += sales[j] * Access(shopOut[i][j], shopBack[i][j], DistrictHalfLife);
            }
            // Same regularised employment base, different output and pay elasticities.
            double mass = 1 + _offices[i]/OfficeScale;
            _productivity[i] = Math.Pow(mass,.083);
            Wage[i] = Math.Pow(mass,.04);
            Variety[i] = Math.Pow(1 + _market[i]/RetailScale,.25);
            // One procurement pool per site. Nearby independent retailers can
            // expand the assortment but do not pool purchasing power.
            double q = sales[i]/RetailScale;
            Price[i] = 1 - .03 * (q-1)/(q+1);
        }
    }

    private static double Access(double a, double b, double halfLife) =>
        a >= 0 && b >= 0 && double.IsFinite(a+b) ? Math.Pow(.5, (a+b)/2/halfLife) : 0;

    // One office offer and one ordinary offer per mixed workplace. Split
    // each qualification tier in the same proportions. Collapse destinations
    // only AFTER the capacity check so new slots never become road nodes.
    internal TrafficDemand.Allocation Hire(WorkAccess a, double[] workers, double[] positions,
        Func<int,int,bool> eligible, bool repair, Payroll pay, CancellationToken token,
        FractionalHiring? hiring = null)
    {
        int n = positions.Length;
        var slots = new List<(int Site, bool Office, double Count)>();
        for (int j=0; j<n; j++)
        {
            if (positions[j] <= 0) continue;
            var jobs = _jobs[j];
            double office = positions[j] * (jobs.Office/jobs.Total);
            if (office > 0) slots.Add((j,true,office));
            if (positions[j] > office) slots.Add((j,false,positions[j]-office));
        }
        double tau = a.Settings.TauWorkSeconds > 0 ? a.Settings.TauWorkSeconds : 1200;
        var premium = slots.Select(s => s.Office ? (Wage[s.Site]-1)*PaySeconds : 0).ToArray();
        var capacities = slots.Select(s => s.Count).ToArray();
        bool Allowed(int h, int k) => eligible(h,slots[k].Site);
        var prices = hiring?.Prices?.ByHome;
        double Cost(int h, int k)
        {
            int j = slots[k].Site;
            return .5*(a.Cost(h,j).Total-premium[k]+(prices == null ? 0 : prices[h][j]));
        }
        var result = hiring == null
            ? TrafficDemand.AllocateCapacity(workers,capacities,Allowed,Cost,tau,token,repair)
            : hiring.Allocate(a,workers,capacities,k => slots[k].Site,Allowed,Cost,tau,token);
        var vacant = new double[n];
        for (int k=0; k<slots.Count; k++) vacant[slots[k].Site] += result.Vacant[k];
        var totals = new double[n];
        var active = new List<int>();
        for (int h=0; h<n; h++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (k,w) in result.ByOrigin[h])
            {
                var (j,office,_) = slots[k];
                if (totals[j] == 0) active.Add(j);
                totals[j] += w;
                if (!office) continue;
                pay.OfficeFilled[j] += w;
                pay.PremiumAtHome[h] += w * (Wage[j]-1);
            }
            result.ByOrigin[h] = active.Select(j => (j,totals[j])).ToArray();
            foreach (int j in active) totals[j] = 0;
            active.Clear();
        }
        // Planning consumes ByOrigin only. Never expose slot IDs as site IDs.
        return result with { Vacant = vacant };
    }

    private double Capacity(int i, double staff) =>
        Math.Min(_floor[i]*VisitsPerSquareMetre, staff*VisitsPerEmployee);

    // On selection only. Consider even unchosen and fully booked shops.
    // A customer's potential service is distinct from an allocated visit.
    internal RetailReach Reach(int home, RetailPlan plan)
    {
        double nearest=double.PositiveInfinity, capacity=0, disconnected=0, unknown=0;
        for (int j=0; j<plan.Capacity.Length; j++)
        {
            double slots = plan.Capacity[j];
            if (slots <= 0) continue;
            double a = _shopOut[home][j], b = _shopBack[home][j];
            if (double.IsPositiveInfinity(a) || double.IsPositiveInfinity(b)) disconnected += slots;
            else if (!double.IsFinite(a+b) || a < 0 || b < 0) unknown += slots;
            else
            {
                nearest = Math.Min(nearest, a+b);
                capacity += slots;
            }
        }
        return new(double.IsFinite(nearest) ? nearest : null, capacity, disconnected, unknown);
    }

    private RetailPlan Shop(double[] staff, CancellationToken token, bool neutral = false)
    {
        int n = staff.Length;
        var capacity = new double[n];
        var benefit = new double[n];
        for (int j=0; j<n; j++)
        {
            capacity[j] = Capacity(j, staff[j]);
            if (!neutral)
                benefit[j] = .5*BasketSeconds*(1-Price[j]) + _tauShop*Math.Log(Variety[j]);
        }
        bool Reach(int h, int j) => _shopOut[h][j] >= 0 && _shopBack[h][j] >= 0 &&
            double.IsFinite(_shopOut[h][j]+_shopBack[h][j]);
        var result = TrafficDemand.AllocateCapacity(_visits, capacity, Reach,
            (h,j) => .5*(_shopOut[h][j]+_shopBack[h][j])-benefit[j], _tauShop,token,repair:false);
        var customers = new double[n];
        for (int h=0; h<n; h++)
        {
            double served = 0;
            foreach (var (j,v) in result.ByOrigin[h])
            {
                if (v < 0 || !Reach(h,j)) throw new InvalidOperationException("Invalid shop visit.");
                customers[j] += v;
                served += v;
            }
            Check(_visits[h], served+result.Unmatched[h]+result.Residual[h]);
        }
        for (int j=0; j<n; j++) Check(capacity[j],customers[j]+result.Vacant[j]);
        return new(result.ByOrigin,_visits,capacity,customers,result.Unmatched,result.Residual);
    }

    private static void Check(double stock, double observed)
    {
        if (!double.IsFinite(observed) || Math.Abs(stock-observed) > Math.Max(1e-7,1e-10*stock))
            throw new InvalidOperationException("Market stocks do not balance.");
    }

    internal (BlockEconomy[] Blocks, RetailPlan Plan) Trade(Employment matches, Payroll pay, CancellationToken token)
    {
        int n = _jobs.Length;
        var staff = new double[n];
        var blocks = new BlockEconomy[n];
        double payroll = 0;
        for (int j=0; j<n; j++)
        {
            var jobs = _jobs[j];
            double other = jobs.Total - jobs.Office;
            double filled = jobs.Total - matches.Vacant[j] - pay.OfficeFilled[j];
            Check(pay.OfficeFilled[j],Math.Clamp(pay.OfficeFilled[j],0,jobs.Office));
            Check(filled, Math.Clamp(filled,0,other));
            // All non-office offers pay the base wage. The ordinary pool
            // fills commercial and other positions in proportion to supply.
            staff[j] = other > 0 ? jobs.Commercial * Math.Clamp(filled/other,0,1) : 0;
            payroll += pay.OfficeFilled[j]*(Wage[j]-1);
        }
        Check(payroll,pay.PremiumAtHome.Sum());
        var shops = Shop(staff, token);
        for (int i=0; i<n; i++)
        {
            double seconds=0, served=0, baskets=0;
            foreach (var (j,v) in shops.ByOrigin[i])
            {
                seconds += v*(_shopOut[i][j]+_shopBack[i][j]);
                baskets += v*Price[j];
                served += v;
            }
            blocks[i] = new(_offices[i],_productivity[i],Wage[i],pay.OfficeFilled[i],
                matches.Assigned[i]+pay.PremiumAtHome[i],staff[i],_market[i],Price[i],Variety[i],
                shops.Capacity[i],shops.Customers[i],shops.Demand[i],served,shops.Unmet[i],
                shops.Residual[i],baskets,seconds);
        }
        return (blocks, shops);
    }
}
