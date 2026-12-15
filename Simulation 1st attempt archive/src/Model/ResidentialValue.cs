using P = Megablock.SimulationParameters;
using System.Text.Json.Serialization;

namespace Megablock;

// Keep the matched GP-105 and price-only controls available to experiments.
internal enum HousingPolicy { Legacy, Smooth, Subdivide, VacancyChains, Equity }

/// <summary>Occupied residential rental flow at this turn's quotes. All money
/// is in medium base wages per weekday. Area includes roads and other uses.</summary>
public sealed record LandRent(double LandM2, double Before, double After, double Occupied)
{
    // A site first built during development has no pre-growth RentReport.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public HomeMix? FirstAsks { get; init; }
    [JsonIgnore] public double PerM2 => After/LandM2;
    [JsonIgnore] public double BeforePerM2 => Before/LandM2;

    internal static LandRent? Measure(TrafficParcel parcel, HomeMix? before, HomeMix? after, HomeMix asks)
    {
        if (before is not { } a || after is not { } b || parcel.Width<=0 || parcel.Height<=0) return null;
        double Rent(HomeMix mix) => mix.Compact*asks.Compact + mix.Standard*asks.Standard + mix.Family*asks.Family;
        double area = (parcel.Footprint==null ? (double)parcel.Width*parcel.Height : parcel.Footprint.Length*SimConstants.BlockCells*SimConstants.BlockCells)*SimConstants.CellSizeMeters*SimConstants.CellSizeMeters;
        return new(area,Rent(a),Rent(b),b.Total);
    }
}

/// <summary>Potential access affects bids. It grants no job, visit or income.</summary>
public sealed record ResidentialValue(HomeMix AreaM2, double ShopValue, double ReferenceRent)
{
    internal const double StandardM2 = P.Housing.StandardM2;
    // Daily earnings use an eight-hour workday. Time affects preferences, not cash.
    internal const double TimeShare = P.Housing.TimeShare;
    private const double WorkdaySeconds = P.Housing.WorkdaySeconds;
    internal static double TimeCost(double seconds,double earnings,double attendance) =>
        seconds / WorkdaySeconds * earnings * attendance * TimeShare;

    internal double Area(int size) => size switch { 0=>AreaM2.Compact, 1=>AreaM2.Standard, _=>AreaM2.Family };

    // The local slice clears at the marginal bids. The transferable slice
    // prices comparable homes across the city, even on newly released land.
    internal double Target(int size,double marginal,double demandPerUnit,HousingPolicy policy=HousingPolicy.Subdivide)
    {
        // Outside bids matter most where there is competition. If available
        // units greatly outnumber likely movers, let the local bids clear.
        double slack=Math.Max(0,1-demandPerUnit);
        // Flatten the response at full occupancy. A small vacancy now
        // changes comparable weight quadratically, over a turnover band.
        double x=slack/DevelopmentPlan.NormalVacancy;
        double pressure=DevelopmentPlan.MoveRate/(DevelopmentPlan.MoveRate+slack);
        double weight=policy==HousingPolicy.Legacy ? P.Housing.ComparableWeight*pressure*pressure
            : P.Housing.ComparableWeight/(1+x*x);
        double comparable=ReferenceRent*Math.Sqrt(Area(size)/StandardM2);
        return Math.Max(RentMarket.Reserve[size],marginal+weight*(comparable-marginal));
    }

    internal HomeMix Asks(RentReport? rents,HousingPolicy policy=HousingPolicy.Subdivide) =>
        Asks(rents?.Compact?.Ask,rents?.Standard?.Ask,rents?.Family?.Ask,policy);

    internal HomeMix Asks(double? compact,double? standard,double? family,HousingPolicy policy=HousingPolicy.Subdivide) => new(
        compact ?? Target(0,RentMarket.Reserve[0],0,policy),
        standard ?? Target(1,RentMarket.Reserve[1],0,policy),
        family ?? Target(2,RentMarket.Reserve[2],0,policy));

    private static HomeMix Areas(HomeMix? floor, HomeMix units)
    {
        // Older fixtures can have a size group without an exact design.
        static double Mean(double? area,double n,double fallback) =>
            n>0 && area is >0 ? area.Value/n : fallback;
        return new(Mean(floor?.Compact,units.Compact,P.Housing.CompactArea),Mean(floor?.Standard,units.Standard,StandardM2),
            Mean(floor?.Family,units.Family,P.Housing.FamilyArea));
    }

    internal static void Price(WorkAccess plan, BlockStock[] stocks, HouseholdEstimate?[] reports,
        HomeMix?[]? floor, CancellationToken token)
    {
        int n=reports.Length;
        var economy=plan.Economy!;
        double attendance=Math.Clamp(plan.Settings.WorkplaceAttendancePercent/100,0,1);
        double visits=Math.Clamp(plan.Settings.ShoppingVisitsPercent/100,0,1);
        double tau=Math.Max(1,2*plan.Settings.TauShopSeconds);
        var opportunities=new double[n];
        double limits=0, households=0;
        for (int j=0;j<n;j++)
        {
            if (reports[j]?.Income.Budget?.Total is { } b)
            {
                limits+=b.HousingLimit;
                households+=b.Count;
            }
            var jobs=stocks[j].ActiveJobs;
            opportunities[j]=(jobs.Total+jobs.Office*(economy[j].OfficePay-1))*(plan.Parcels[j].Parking?.JobShare ?? 1);
        }

        // A log sum over reachable positions values both variety and shorter
        // travel. One reference worker, with the same time price as movers.
        const double dispersion=P.Housing.Dispersion;
        var access=new (double Jobs,double Shops)[n];
        double sum=0;
        int count=0;
        for (int h=0;h<n;h++)
        {
            token.ThrowIfCancellationRequested();
            if (reports[h]==null || stocks[h].ZonedBySize is not { Total: >0 }) continue;
            double work=0, shops=0;
            var parking=plan.Parcels[h].Parking;
            for (int j=0;j<n;j++)
            {
                if (opportunities[j]>0 && plan.Cost(h,j) is { Eligibility: WorkEligibility.Feasible } commute)
                    work+=opportunities[j]*Math.Exp(-TimeCost(commute.Total,1,attendance)/dispersion);
                var e=economy[j];
                if (e.VisitCapacity<=0 || visits<=0) continue;
                double seconds=plan.ShopTime(h,j);
                if (seconds>=0 && double.IsFinite(seconds))
                    shops+=e.VisitCapacity*e.Variety/e.BasketPrice*Math.Exp(-seconds/tau);
            }
            work*=parking?.WorkerShare ?? 1;
            shops*=parking?.CustomerShare ?? 1;
            double retail=P.Housing.ShoppingBenefit*visits*shops/(shops+P.Housing.ShopScale);
            access[h]=(dispersion*Math.Log(1+work/P.Housing.JobScale),retail);
            sum+=access[h].Jobs+retail;
            count++;
        }

        if (count==0) return;
        double anchor=households>0 ? P.Housing.AnchorShare*limits/households : RentMarket.Reserve[1];
        for (int h=0;h<n;h++)
        {
            var stock=stocks[h];
            if (reports[h] is not { } report || stock.EffectiveDesign is not { Total: >0 } units) continue;
            var (jobs,shops)=access[h];
            double reference=Math.Max(0,anchor+jobs+shops-sum/count);
            var areas=Areas(stock.FloorAt(floor?[h],1),units);
            // An unbuilt tranche cannot dilute the area of today's rentals.
            if (stock.Division.Count>0 && stock.BuiltBySize is { } built)
            {
                var current=Areas(stock.FloorAt(floor?[h],stock.BuiltResidents/stock.ZonedResidents),built);
                areas=areas with { Compact=built.Compact>0 ? current.Compact : areas.Compact,
                    Standard=built.Standard>0 ? current.Standard : areas.Standard };
            }
            reports[h]=report with { Value=new(areas,shops,reference) };
        }
    }
}
