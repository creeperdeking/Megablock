namespace Megablock;

internal static class LandText
{
    internal const double Scale=1000;

    internal static string Describe(int i,LandRent? land) => land==null ? $"Block {i}   ·   No residential estimate" :
        $"Block {i}   ·   {land.PerM2*Scale:N3} per m²   ·   {land.Occupied:N1} occupied homes";

    internal static HomeTrades Trades(DevelopmentPlan growth) =>
        growth.Changes.Aggregate(default(HomeTrades),(sum,c)=>sum+c.Trades);

    internal static string City(EmploymentFeedback turn)
    {
        double area=0, rent=0;
        int blocks=0;
        foreach (var r in turn.Census!)
            if (r?.Land is { } l)
            {
                area+=l.LandM2;
                rent+=l.After;
                blocks++;
            }
        if (area==0) return "No residential land estimate";
        string text=$"Land average   ·   {Scale*rent/area:N3} per m²   ·   {blocks:N0} blocks";
        if (turn.Growth is { } growth)
        {
            var trades=Trades(growth);
            text+=$"\n{trades.Moved:N1} voluntary moves   ·   {trades.Longer:N1} longer commutes";
            if (trades.Longer>0)
                text+=$"\nLonger trips   ·   +{trades.TimeChange/trades.Longer/60:N1} min   ·   {trades.AreaChange/trades.Longer:+0.0;-0.0;0} m²" +
                    $"\nMean rent change   ·   {100*trades.RentChange/trades.Longer:+0.0;-0.0;0}% of a daily wage";
        }
        return text;
    }

    internal static string Block(int i,EmploymentFeedback turn)
    {
        if (turn.Census![i]?.Land is not { } l) return Describe(i,null);
        string text=Describe(i,l)+
            $"\nBefore growth   {Scale*l.BeforePerM2:N3}   →   {Scale*l.PerM2:N3} per m²"+
            $"\n{l.After:N2} daily wages in rent   ·   {l.LandM2:N0} m² of land";
        if (turn.Growth?.Changes[i].Trades is { Moved: >0 } t)
            text+=$"\n{t.Moved:N1} households chose to move out   ·   {t.Longer:N1} traded for a longer commute";
        return text;
    }
}
