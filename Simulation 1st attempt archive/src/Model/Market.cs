using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;
namespace Megablock;

public readonly record struct RetailReach(double? NearestSeconds, double Capacity,
    double Disconnected, double Unknown);

/// <summary>Per-block planning outcomes. Pay, productivity, price and variety are
/// ratios to a fixed reference, never currency or physical activity credits.</summary>
public sealed record BlockEconomy(
    double EffectiveOffices, double Productivity, double OfficePay, double OfficeFilled,
    double ResidentPayTotal, double RetailFilled, double CustomerMarket, double BasketPrice,
    double Variety, double VisitCapacity, double Customers, double VisitsRequested,
    double VisitsServed, double Unmet, double Unresolved, double BasketTotal, double ShopSeconds)
{
    // Subset of Unmet. Preserve older archived ledgers when unmeasured.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public double? RoadDenied { get; init; }
}

internal sealed class Payroll(int n)
{
    // Workplace totals by sector, separate from earnings at home.
    internal readonly SectorPay[] Workplace = new SectorPay[n];
    internal readonly double[] OfficeFilled = new double[n];
    internal readonly double[] RetailFilled = new double[n];
    internal readonly double[] Wages = new double[n];
    internal readonly double[] TierWages = new double[n];
    internal double Paid;
    internal ReservationWages.Pool? Applicants;
    internal ChoiceLedger? Choices;
}

internal sealed record RetailPlan((int Destination, double Visits)[][] ByOrigin, double[] Demand,
    double[] Capacity, double[] Customers, double[] Unmet, double[] Residual)
{
    // Route these visit-equivalents with the existing citywide car factor.
    // ByOrigin includes the non-driving customers who still visited.
    [JsonInclude,JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    internal (int Destination,double Visits)[][]? RoadTrips { get; init; }
    [JsonInclude,JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    internal double[]? RoadDenied { get; init; }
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
internal sealed partial class Market
{
    // Test-only observers. Calls are omitted from game builds.
    static partial void Checkpoint(string stage);
    partial void StudyShopping(RetailPlan plan,double[] eligible,double[] benefit,TurnAccessibility? access,CancellationToken token);
    static partial void Offers(int level,TrafficDemand.Allocation result,bool accepted);

    internal BehaviourSample? Sample { get; set; }
    private readonly HiringPreferences? _preferences;
    // Provisional game parameters. Convert a premium or saving to seconds
    // using the example 160/day, 80/basket and 20/hour valuation.
    private const double PaySeconds = P.Markets.PaySeconds, BasketSeconds = P.Markets.BasketSeconds;
    private const double BasketSpread = P.Markets.BasketSpread;
    internal const double MaximumBasketPrice = 1+BasketSpread;
    private const double OfficeHalfLife = P.Markets.OfficeHalfLife, DistrictHalfLife = P.Markets.DistrictHalfLife;
    private const double OfficeScale = P.Markets.OfficeScale, RetailScale = P.Markets.RetailScale;
    internal const double VisitsPerEmployee = P.Markets.VisitsPerEmployee;
    internal const double SustainableVisits = P.Markets.SustainableVisits;
    // Keep the earlier fixed-stock market experiments comparable.
    internal const double LegacyVisits = P.Markets.LegacyVisits;
    internal bool BusinessDynamics { get; }
    internal double ServiceRate => BusinessDynamics ? VisitsPerEmployee : LegacyVisits;
    internal const double VisitsPerSquareMetre = P.Markets.VisitsPerSquareMetre;
    internal double ShopTime(int h,int j) =>
        _shopOut[h][j]<0 || _shopBack[h][j]<0 ? double.NaN : _shopOut[h][j]+_shopBack[h][j];
    private readonly JobSites[] _jobs;
    private readonly TrafficParcel[] _sites;
    private readonly double[] _floor, _visits;
    private TravelTable _shopOut, _shopBack;
    internal ShoppingRoads? Roads { get; init; }
    internal void UpdateShopping((TravelTable Out,TravelTable Back) times) =>
        (_shopOut,_shopBack)=times;
    private readonly double _tauShop;
    private readonly double[] _offices, _productivity, _market;
    internal ReservationWages? Reservations { get; private set; }
    internal double[] Wage { get; }
    internal double[] Price { get; }
    internal double[] Variety { get; }

    internal static bool Cold(BlockStock[] stocks) => stocks.All(s=>s.Last?.Economy==null);

    internal static Market Open(WorkAccess start,BlockStock[] stocks,TravelTable shopOut,TravelTable shopBack,
        CancellationToken token,bool developing,bool businessDynamics,bool reservations,
        WorkAccess.MarketOpening? opening,ShoppingRoads? roads,TurnAccessibility? access=null)
    {
        var market=new Market(start,stocks,shopOut,shopBack,developing,businessDynamics) { Roads=roads };
        market.SetOffers(start,stocks,opening,reservations,token,access);
        return market;
    }

    private Market(WorkAccess start,BlockStock[] stocks,TravelTable shopOut,TravelTable shopBack,
        bool developing,bool businessDynamics)
    {
        BusinessDynamics=businessDynamics;
        int n = stocks.Length;
        if (developing && stocks.Any(s=>s.Last?.Growth?.Choices!=null))
            _preferences=new HiringPreferences(stocks);
        _sites=start.Parcels;
        _jobs = stocks.Select(b => b.ActiveJobs).ToArray();
        _floor = start.Parcels.Select(p => p.CommercialFloorM2).ToArray();
        _shopOut = shopOut;
        _shopBack = shopBack;
        var settings = start.Settings;
        _tauShop = settings.TauShopSeconds > 0 ? settings.TauShopSeconds : P.Traffic.TauShopSeconds;
        _visits = start.Parcels.Select(p => p.Population * Math.Clamp(settings.ShoppingVisitsPercent,0,100)/100).ToArray();
        _offices = new double[n];
        _market = new double[n];
        _productivity = new double[n];
        Wage = new double[n];
        Price = new double[n];
        Variety = new double[n];
    }

    private void SetOffers(WorkAccess start,BlockStock[] stocks,WorkAccess.MarketOpening? opening,
        bool reservations,CancellationToken token,TurnAccessibility? access=null)
    {
        using var stage=SimulationProfile.Stage("market offers");
        int n=stocks.Length;

        // Bootstrap legacy cities once with neutral hiring and shopping at
        // starting costs. Never mix a new city's demand with prior sales.
        var office = new double[n];
        var retail = new double[n];
        var sales = new double[n];
        bool cold = Cold(stocks);
        var skills=opening==null ? start.Limited.BySkill : opening.Skills;
        if (cold && opening!=null && skills==null)
            throw new InvalidOperationException("Missing opening employment totals.");
        for (int i = 0; i < n; i++)
        {
            var jobs = _jobs[i];
            Check(start.Jobs[i],jobs.Total);
            var prior = stocks[i].Last?.Economy;
            if (cold && skills is { } levels)
            {
                var profile = start.Parcels[i].Qualifications!;
                for (int q=0; q<Levels.Count; q++)
                {
                    if (levels[i].Jobs[q]<=0) continue;
                    double rate = Math.Clamp(levels[i].Filled[q]/levels[i].Jobs[q],0,1);
                    office[i] += jobs.Office*profile.Office[q]*rate;
                    retail[i] += jobs.Commercial*profile.Retail[q]*rate;
                }
            }
            else
            {
                double fill = cold && jobs.Total>0 ? Math.Clamp(1-start.Limited.Vacant[i]/jobs.Total,0,1) : 0;
                office[i] = cold ? jobs.Office * fill : Math.Clamp(prior?.OfficeFilled ?? 0,0,jobs.Office);
                retail[i] = cold ? jobs.Commercial * fill : Math.Clamp(prior?.RetailFilled ?? 0,0,jobs.Commercial);
            }
            sales[i] = Math.Clamp(prior?.Customers ?? 0,0,Capacity(i, retail[i]));
        }
        if (cold)
        {
            Checkpoint("opening shopping costs");
            using (SimulationProfile.Stage("opening shopping"))
                sales = Shop(retail, token, neutral:true,access:access).Customers;
            Checkpoint("opening shop allocation");
        }
        var workOut=(opening?.Out ?? start.Outward).RowReader();
        var workBack=(opening?.Back ?? start.Homeward).RowReader();
        var shoppingOut=_shopOut.RowReader();
        var shoppingBack=_shopBack.RowReader();

        for (int i = 0; i < n; i++)
        {
            token.ThrowIfCancellationRequested();
            var am=workOut(i);
            var pm=workBack(i);
            var there=shoppingOut(i);
            var back=shoppingBack(i);
            for (int j = 0; j < n; j++)
            {
                if (office[j] > 0)
                    _offices[i] += office[j] * Access(am[j], pm[j], OfficeHalfLife);
                if (sales[j] > 0)
                    _market[i] += sales[j] * Access(there[j], back[j], DistrictHalfLife);
            }
            // Same regularised employment base, different output and pay elasticities.
            double mass = 1 + _offices[i]/OfficeScale;
            _productivity[i] = Math.Pow(mass,P.Markets.ProductivityElasticity);
            Wage[i] = Math.Pow(mass,P.Markets.WageElasticity);
            Variety[i] = Math.Pow(1 + _market[i]/RetailScale,P.Markets.VarietyElasticity);
            // One procurement pool per site. Nearby independent retailers can
            // expand the assortment but do not pool purchasing power.
            double q = sales[i]/RetailScale;
            Price[i] = 1 - BasketSpread * (q-1)/(q+1);
        }
        if (reservations) Reservations=new(start,_jobs,Wage,token,opening);
    }

    internal static double BusinessWeight(Commute cost) => Access(cost.Out,cost.Back,OfficeHalfLife);

    internal static double ShopBenefit(double price,double variety,double tau) =>
        .5*BasketSeconds*(1-price) + tau*Math.Log(variety);

    private static double Access(double a, double b, double halfLife) =>
        a >= 0 && b >= 0 && double.IsFinite(a+b) ? Math.Pow(.5, (a+b)/2/halfLife) : 0;

    // One office offer and one ordinary offer per mixed workplace. Split
    // each qualification tier by sector supply. Collapse destinations
    // only AFTER the capacity check so new slots never become road nodes.
    internal sealed record SlotPlan(List<(int Site,bool Office,double Count)> Slots,
        double Rate,double[] RetailShare,double[] Premium,double[] Capacities);

    internal SlotPlan BuildSlots(double[] positions,int level)
    {
        SimulationProfile.Count("slot plans built");
        int n=positions.Length;
        var slots = new List<(int Site, bool Office, double Count)>();
        double rate = level < 0 ? 1 : QualificationPlan.Pay[level];
        var retailShare = new double[n];
        for (int j=0; j<n; j++)
        {
            if (positions[j] <= 0) continue;
            var jobs = _jobs[j];
            var profile = _sites[j].Qualifications;
            double office = jobs.Office==jobs.Total ? positions[j] : level<0 ? positions[j] * (jobs.Office/jobs.Total)
                : Math.Min(positions[j],jobs.Office*profile!.Office[level]);
            double retail = level<0 ? positions[j] * (jobs.Commercial/jobs.Total)
                : jobs.Commercial*profile!.Retail[level];
            if (positions[j]>office) retailShare[j] = Math.Clamp(retail/(positions[j]-office),0,1);
            if (office > 0) slots.Add((j,true,office));
            if (positions[j] > office) slots.Add((j,false,positions[j]-office));
        }
        var premium = slots.Select(s => s.Office ? (Wage[s.Site]-1)*rate*PaySeconds : 0).ToArray();
        var capacities = slots.Select(s => s.Count*(_sites[s.Site].Parking?.JobShare ?? 1)).ToArray();
        return new(slots,rate,retailShare,premium,capacities);
    }

    internal TrafficDemand.Allocation Hire(WorkAccess a, double[] workers, double[] positions,
        bool limit, Payroll pay, CancellationToken token,
        FractionalHiring? hiring = null, WorkNetwork? network = null, int level = -1,TurnWorkspace? workspace=null,
        EmploymentCandidates? candidates=null)
    {
        int n = positions.Length;
        using var stage=SimulationProfile.Stage("applicants");
        var (slots,rate,retailShare,premium,capacities)=workspace!=null && level>=0
            ? workspace.Slots(this,level) : BuildSlots(positions,level);
        double tau = a.Settings.TauWorkSeconds > 0 ? a.Settings.TauWorkSeconds : P.Traffic.TauWorkSeconds;
        Array.Clear(pay.TierWages);
        var commute=a.CostReader();
        var access=limit ? workspace?.Access : null;
        bool Reach(int h,int k)
        {
            int j=slots[k].Site;
            if (candidates!=null) return candidates.Reach(h,j,level);
            return (access==null || access.WorkCandidate(h,j,level)) && commute(h,j).CanHire(limit);
        }
        double Gross(int k) => rate*(slots[k].Office ? Wage[slots[k].Site] : 1);
        double Net(int h,int k) => Reservations!.Net(Gross(k),commute(h,slots[k].Site).Total);
        var pool=pay.Applicants;
        if (pool!=null) workers=pool.Applicants(level,workers,capacities,Reach,Net,Gross,token);
        bool Accepts(int h,int k) => pool==null || pool.CanApply(h,Net(h,k));
        if (candidates!=null)
        {
            // At a fixed positive wage the time deduction increases with the
            // daily commute. Bound each sector separately using its actual pay.
            double worst=double.PositiveInfinity;
            for (int k=0;k<slots.Count;k++)
                worst=Math.Min(worst,Reservations!.Net(Gross(k),Commute.HiringLimit));
            candidates.BeginTier(level,slots,workers,Accepts,token,h=>pool!.CanApply(h,worst),
                hiring?.Prices==null ? premium : null);
        }
        bool Allowed(int h,int k) => candidates!=null ? candidates.Allows(h,k) : Reach(h,k) && Accepts(h,k);
        var bids=pool==null ? null : new PayBids(n,slots.Count,(h,k)=>pool.WillingCount(h,level,Net(h,k)));
        var prices = hiring?.Prices?.ByHome;
        double Cost(int h, int k)
        {
            int j = slots[k].Site;
            return .5*(commute(h,j).Total-premium[k]+(prices == null ? 0 : prices[h][j]));
        }
        var priority=limit ? _preferences?.For(level,slots) : null;
        Checkpoint("applicants");
        stage.Next("hiring");
        var result = hiring != null
            ? hiring.Allocate(a,workers,capacities,k => slots[k].Site,Allowed,Cost,tau,token,network,priority,bids,workspace?.Proposals,candidates)
            : network?.Reservations is { } reservations
            ? reservations.Allocate(workers,capacities,k => slots[k].Site,Allowed,Cost,tau,token,priority)
            : TrafficDemand.AllocateCapacity(workers,capacities,Allowed,Cost,tau,token,network!=null || limit,priority);
        Checkpoint("hiring");
        stage.Next("reservation pay");
        Offers(level,result,false);
        var choices=pay.Choices;
        pool?.Accept(level,result,Net,Gross,k=>new(slots[k].Site,level,slots[k].Office),choices,hiring!,token);
        hiring?.FinishTier(n,token);
        Offers(level,result,true);
        Checkpoint("reservation pay");
        stage.Next("payroll");
        if (choices!=null)
        {
            Array.Clear(choices.Tier);
            if (priority!=null)
                foreach (var p in priority)
                {
                    double matched=0;
                    foreach (var (k,w) in result.ByOrigin[p.Home])
                        if (k==p.Slot) matched+=w;
                    choices.Matched[p.Home]+=Math.Min(matched,p.Workers);
                }
        }
        var vacant = new double[n];
        for (int k=0; k<slots.Count; k++)
        {
            var slot = slots[k];
            vacant[slot.Site] += result.Vacant[k]+(slot.Count-capacities[k]);
            if (choices!=null && result.Vacant[k]>1e-8)
                choices.Vacant.Add(new(slot.Site,level,slot.Office),result.Vacant[k]);
            double paid = (capacities[k]-result.Vacant[k])*rate*(slot.Office ? Wage[slot.Site] : 1);
            pay.Paid += paid;
            if (slot.Office) pay.Workplace[slot.Site].Office += paid;
            else pay.Workplace[slot.Site].Retail += paid*retailShare[slot.Site];
        }
        var totals = new double[n];
        var active = new List<int>();
        for (int h=0; h<n; h++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (k,w) in result.ByOrigin[h])
            {
                var (j,office,_) = slots[k];
                if (choices!=null && w>choices.Tier[h].Workers)
                    choices.Tier[h]=new(new(j,level,office),w);
                if (totals[j] == 0) active.Add(j);
                totals[j] += w;
                pay.TierWages[h] += w*rate*(office ? Wage[j] : 1);
                if (office) pay.OfficeFilled[j] += w;
                else pay.RetailFilled[j] += w*retailShare[j];
            }
            pay.Wages[h] += pay.TierWages[h];
            result.ByOrigin[h] = active.Select(j => (j,totals[j])).ToArray();
            foreach (int j in active) totals[j] = 0;
            active.Clear();
        }
        Checkpoint("payroll");
        // Planning consumes ByOrigin only. Never expose slot IDs as site IDs.
        return result with { Vacant = vacant };
    }

    private double Capacity(int i, double staff) =>
        Math.Min(_floor[i]*VisitsPerSquareMetre, staff*ServiceRate);

    // Selection and retirement planning consider even unchosen and fully booked shops.
    // A customer's potential service is distinct from an allocated visit.
    internal RetailReach Reach(int home, RetailPlan plan)
    {
        if (_sites[home].Parking?.CustomerShare==0) return default;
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

    private (double[] Customers,RetailPlan? Plan) Shop(double[] staff, CancellationToken token, bool neutral = false,
        TurnAccessibility? access=null)
    {
        int n = staff.Length;
        var capacity = new double[n];
        var benefit = new double[n];
        for (int j=0; j<n; j++)
        {
            capacity[j] = Math.Min(Capacity(j,staff[j]),_sites[j].Parking?.VisitLimit ?? double.PositiveInfinity);
            if (!neutral)
                benefit[j] = ShopBenefit(Price[j],Variety[j],_tauShop);
        }
        var eligible=_visits.Select((v,i)=>v*(_sites[i].Parking?.CustomerShare ?? 1)).ToArray();
        var result=TrafficDemand.AllocateVisits(eligible,capacity,_shopOut,_shopBack,benefit,
            _tauShop,neutral,token,access);
        for (int h=0;h<n;h++)
        {
            result.Unmatched[h]+=_visits[h]-eligible[h];
            Check(_visits[h],result.Served[h]+result.Unmatched[h]+result.Residual[h]);
        }
        for (int j=0;j<n;j++) Check(capacity[j],result.Customers[j]+result.Vacant[j]);
        var plan=result.Rows==null ? null : new RetailPlan(result.Rows,_visits,capacity,
            result.Customers,result.Unmatched,result.Residual);
        if (plan!=null) StudyShopping(plan,eligible,benefit,access,token);
        return (result.Customers,plan);
    }

    private static void Check(double stock, double observed)
    {
        if (!double.IsFinite(observed) || Math.Abs(stock-observed) > Math.Max(1e-7,1e-10*stock))
            throw new InvalidOperationException("Market stocks do not balance.");
    }

    internal (BlockEconomy[] Blocks, RetailPlan Plan) Trade(Employment matches, Payroll pay, CancellationToken token,
        TurnAccessibility? access=null)
    {
        int n = _jobs.Length;
        var staff = new double[n];
        var blocks = new BlockEconomy[n];
        for (int j=0; j<n; j++)
        {
            var jobs = _jobs[j];
            double other = jobs.Total - jobs.Office;
            double filled = jobs.Total - matches.Vacant[j] - pay.OfficeFilled[j];
            Check(pay.OfficeFilled[j],Math.Clamp(pay.OfficeFilled[j],0,jobs.Office));
            Check(filled, Math.Clamp(filled,0,other));
            staff[j] = Math.Clamp(pay.RetailFilled[j],0,jobs.Commercial);
            Check(pay.RetailFilled[j],staff[j]);
        }
        Check(pay.Paid,pay.Wages.Sum());
        Checkpoint("merge and finish work");
        using var stage=SimulationProfile.Stage("retail visit allocation");
        var shops = Shop(staff, token,access:access).Plan!;
        Checkpoint("shop allocation");
        stage.Next("shopping road checks");
        if (Roads!=null) shops=Roads.Admit(shops,matches,token);
        Checkpoint("shopping road admission");
        stage.Next("retail accounts");
        var outward=_shopOut.RowReader();
        var homeward=_shopBack.RowReader();
        for (int i=0; i<n; i++)
        {
            token.ThrowIfCancellationRequested();
            double seconds=0, served=0, baskets=0;
            var row=shops.ByOrigin[i];
            if (row.Length>0)
            {
                var a=outward(i);
                var b=homeward(i);
                foreach (var (j,v) in row)
                {
                    seconds += v*(a[j]+b[j]);
                    baskets += v*Price[j];
                    served += v;
                }
            }
            blocks[i] = new(_offices[i],_productivity[i],Wage[i],pay.OfficeFilled[i],
                pay.Wages[i],staff[i],_market[i],Price[i],Variety[i],
                shops.Capacity[i],shops.Customers[i],shops.Demand[i],served,shops.Unmet[i],
                shops.Residual[i],baskets,seconds) { RoadDenied=shops.RoadDenied?[i] };
        }
        return (blocks, shops);
    }
}
