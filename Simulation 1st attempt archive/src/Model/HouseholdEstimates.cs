namespace Megablock;

// Frozen after the family departure screen. Income, sharing responses and
// rent bids must still be recomputed from each assignment's wages and sales.
internal readonly record struct HouseholdBasis(PopulationProfile Profile,HouseholdMix Potential)
{
    internal static HouseholdBasis?[] Prepare(WorkAccess plan,BlockStock[] stocks,int year,
        PopulationProfile?[]? ages,WorkerDeparture[] exits,bool sharedLiving,CancellationToken token)
    {
        using var phase=SimulationProfile.Stage("household composition");
        var basis=new HouseholdBasis?[stocks.Length];
        for (int i=0;i<stocks.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            double people=plan.Parcels[i].Population;
            var start = stocks[i].Population ?? PopulationStructure.Seed(year-2);
            if (start==null) continue;
            var next = people<=0 ? PopulationStructure.Seed(year)! :
                ages?[i] is { } aged ? aged.AfterFamilyExits(people+exits[i].People,exits[i]) :
                PopulationStructure.Advance(start.AfterExits(stocks[i].Residents,exits[i].Total),year);
            var homes = HouseholdMix.Estimate(next,people,sharedLiving:sharedLiving);
            basis[i]=new(next,homes);
        }
        return basis;
    }
}

internal readonly record struct HouseholdEstimate(HouseholdMix Homes,HouseholdIncome Income,
    HousingReport Housing,ResidentialValue? Value=null)
{
    // Common calculations end at budgets, occupied homes and residential
    // values. No census, relocation or independent demand is produced here.
    internal static HouseholdEstimate?[] Calculate(WorkAccess plan,BlockStock[] stocks,int year,
        HouseholdBasis?[] basis,VitalChange[]? events,HomeMix?[]? usableFloor,RentMarket?[] markets,
        CancellationToken token,bool price,bool sharedLiving,bool responsive,HousingPolicy policy,
        BehaviourSample? sample=null)
    {
        using var phase=SimulationProfile.Stage("household budgets");
        var reports = new HouseholdEstimate?[stocks.Length];
        var jobsByBand = sample==null ? null : new double[Levels.Count,5];
        for (int i=0; i<stocks.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var stock = stocks[i];
            var people = plan.Parcels[i].Population;
            if (basis[i] is not { } initial) continue;
            var (next,homes)=initial;
            if (!price && sharedLiving && responsive) homes=homes.WithResponse(next,stock.Sharing);
            var skills = plan.Limited.BySkill![i];
            // An empty and subsequently repopulated site has no incumbents.
            var history = stock.Population==null ? null : stock.Last?.Census?.Income.Memory;
            var terms = BudgetTerms.For(plan.Economy![i],plan.Settings.WorkplaceAttendancePercent);
            var market = stock.BuiltBySize is { Total: >0 } ? markets[i] ?? new RentMarket() : null;
            market?.ClearBids();
            if (jobsByBand!=null) Array.Clear(jobsByBand);
            var income = HouseholdIncome.Estimate(ref homes,skills,year,history,terms,market,jobsByBand,
                next,price && sharedLiving && responsive ? stock : null,policy==HousingPolicy.Equity);
            var housing = HousingReport.Estimate(stock,people,homes,events?[i].Net ?? 0);
            sample?.Observe(i,skills,jobsByBand!,income.Budget!=null);
            markets[i]=income.Budget!=null ? market : null;
            if (Math.Abs(homes.Residents-people)>1e-7 ||
                Math.Abs(income.Labour-plan.Economy![i].ResidentPayTotal)>1e-7)
                throw new InvalidOperationException("Census does not balance with the employment plan.");
            reports[i] = new(homes,income,housing);
        }
        phase.Next("residential value");
        if (price) ResidentialValue.Price(plan,stocks,reports,usableFloor,token);
        return reports;
    }

    internal LandRent? ObserveLand(TrafficParcel site,RentMarket? market,CensusReport? previous,HousingPolicy policy)
    {
        if (Value==null || Income.Budget==null || Housing.OccupiedBySize is not { } occupied) return null;
        var asks=market?.ObserveAsks(Housing,previous,Value,policy) ?? Value.Asks(null);
        return LandRent.Measure(site,occupied,occupied,asks);
    }
}
