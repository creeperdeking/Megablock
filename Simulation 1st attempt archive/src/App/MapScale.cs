using Godot;

namespace Megablock;

/// <summary>One set of boundaries for the overlay, ticks and hover intervals.
/// Boundaries use the same units as the legend. Special states have their own key.</summary>
internal sealed class MapScale
{
    internal const int Count = 10;
    private static readonly Color[] Sequential =
    [
        new("443577"), new("414e99"), new("3769ac"), new("2885b3"), new("129eae"),
        new("23b69e"), new("57c987"), new("92d76f"), new("cce35e"), new("fff082")
    ];
    private static readonly Color[] Inverse = Sequential.Reverse().ToArray();
    private static readonly Color[] Diverging =
    [
        new("b73957"), new("dc5550"), new("f17c56"), new("f6a66f"), new("ffce9d"),
        new("acf0d9"), new("6edaba"), new("34bead"), new("1d99a6"), new("2570a0")
    ];
    private static readonly Color[] Load =
    [
        new("266595"), new("268ba6"), new("24aca0"), new("78c87f"), new("d1d86a"),
        new("ffcf61"), new("ffa052"), new("f6714f"), new("e34456"), new("b82060")
    ];
    internal static readonly Color Missing = new("434c5d"), Loss = new("ee795f"),
        Unknown = new("bc99e9"), AtRisk = new("efb94e"), NewHomes = new("48c3ac"),
        Neutral = new("848d9c");

    internal string Title { get; }
    internal string Units { get; }
    internal Color[] Colors { get; }
    internal (Color Color, string Label)[] Keys { get; }
    internal double[] Stops { get; }
    private readonly bool _upperInclusive;
    private readonly string _format = "N0";
    private readonly string _suffix;

    private MapScale(string title, string units, double[] stops, Color[] colors,
        (Color, string)[] keys, bool percent = false, bool upperInclusive = false, string? format = null)
    {
        Title = title;
        Units = units;
        Stops = stops;
        Colors = colors;
        Keys = keys;
        _suffix = percent ? "%" : "";
        _upperInclusive = upperInclusive;
        if (format != null) { _format = format; return; }
        if (stops.Length==0) return;
        if (stops.Length==1) _format="0.#####";
        else
            for (int d=0;d<=6;d++)
                if (stops.All(v=>!double.IsFinite(v) || Math.Abs(v-Math.Round(v,d))<1e-9))
                {
                    _format="N"+d;
                    break;
                }
    }

    private static double[] Even(double low, double high)
    {
        if (!double.IsFinite(low)) return [];
        if (high == low) return [low];
        // Round the breaks themselves, so the legend and the lookup agree
        // at displayed boundaries. Keep both extremes in the outer bands.
        int decimals=Math.Clamp(1-(int)Math.Floor(Math.Log10((high-low)/Count)),0,6);
        for (;;decimals++)
        {
            double units=Math.Pow(10,decimals);
            double start=Math.Floor(low*units+1e-8);
            double step=Math.Ceiling((high*units-start)/Count-1e-8);
            if (decimals<6 && start+step*(Count-1)>high*units) continue;
            var stops=new double[Count+1];
            for (int i=0;i<=Count;i++) stops[i]=(start+i*step)/units;
            return stops;
        }
    }

    internal Color ColorFor(double value)
    {
        if (double.IsNaN(value) || Stops.Length == 0) return Missing;
        if (Stops.Length == 1) return Colors[Colors.Length/2];
        for (int i=1; i<Count; i++)
            if (_upperInclusive ? value<=Stops[i] : value<Stops[i]) return Colors[i-1];
        return Colors[^1];
    }

    internal string Format(double value) => value.ToString(_format)+_suffix;

    internal string Tick(int i)
    {
        double v = Stops[i];
        if (double.IsNegativeInfinity(v)) return "−∞";
        if (double.IsPositiveInfinity(v)) return "+∞";
        return Format(v);
    }

    internal string Interval(int i)
    {
        if (double.IsNegativeInfinity(Stops[i])) return "< "+Tick(i+1);
        if (double.IsPositiveInfinity(Stops[i+1])) return (_upperInclusive ? "> " : "≥ ")+Tick(i);
        var left = i==0 || !_upperInclusive ? "" : "> ";
        var right = i==Count-1 || _upperInclusive ? "" : "< ";
        return $"{left}{Tick(i)}  –  {right}{Tick(i+1)}";
    }

    // The main map and the turn preview share the same fixed growth scales.
    private static readonly MapScale Built = new("Built share","Zoned capacity",Even(0,100),Sequential,[],true);
    private static readonly MapScale Homes = new("Homes","",[],[],
        [(Loss,"Removed"),(AtRisk,"At risk"),(NewHomes,"Built or split"),(Missing,"Unchanged")]);
    private static readonly MapScale Jobs = new("Net jobs","Positions",
        [double.NegativeInfinity,-1000,-500,-100,-25,0,25,100,500,1000,double.PositiveInfinity],Diverging,[(Missing,"Unchanged")]);
    private static readonly MapScale Residents = new("Net residents","People",
        [double.NegativeInfinity,-1000,-500,-100,-25,0,25,100,500,1000,double.PositiveInfinity],
        Diverging,[(Missing,"Unchanged")]);

    internal static MapScale Growth(AccessLayer layer) => layer switch
    {
        AccessLayer.Construction => Built,
        AccessLayer.HomeChanges => Homes,
        AccessLayer.JobOpenings => Jobs,
        AccessLayer.PopulationChange => Residents,
        _ => throw new ArgumentOutOfRangeException(nameof(layer))
    };

    internal static Color GrowthColor(AccessLayer layer, double built, BlockGrowth? change)
    {
        if (layer==AccessLayer.Construction) return Built.ColorFor(built*100);
        if (layer==AccessLayer.HomeChanges)
            return change?.HomesRemoved>1e-7 ? Loss : change?.HomesAtRisk>1e-7 ? AtRisk :
                change is { HomesBuilt: >1e-7 } or { HomesSplit: >1e-7 } ? NewHomes : Missing;
        double delta = (layer==AccessLayer.JobOpenings ? change?.NetJobs : change?.Net) ?? 0;
        return Math.Abs(delta)<=1e-7 ? Missing : Growth(layer).ColorFor(delta);
    }

    internal static MapScale Create(AccessLayer layer, (double Min,double Max) bounds, bool spillback = false)
    {
        if (layer>=AccessLayer.Construction) return Growth(layer);
        if (layer is AccessLayer.Jobs or AccessLayer.Workers)
        {
            bool jobs = layer == AccessLayer.Jobs;
            string title = jobs ? "Jobs in reach" : "Worker pool";
            string units = jobs ? "Jobs within 90 min round trip" : "Workers within 90 min round trip";
            double max = bounds.Max;
            if (max == 0) return new(title, units, [0], [Sequential[0]], []);
            // Keep the true maximum even for fractional qualification-weighted counts.
            var stops = new double[Count+1];
            for (int i=1; i<=Count; i++) stops[i] = max * (i/(double)Count);
            int decimals = Math.Clamp(1 - (int)Math.Floor(Math.Log10(max)), 0, 6);
            return new(title, units, stops, Sequential, [], format: "N"+decimals);
        }
        if (layer>=AccessLayer.Cluster)
        {
            const string rentUnits="Daily wages per job space";
            if (layer is AccessLayer.OfficeMargin or AccessLayer.RetailMargin)
                return new(layer==AccessLayer.OfficeMargin ? "Office margin" : "Retail margin",rentUnits,
                    [double.NegativeInfinity,-.40,-.20,-.10,-.05,0,.05,.10,.20,.40,double.PositiveInfinity],
                    Diverging,[(Missing,"No active positions or estimate")],format:"N2");
            if (layer is AccessLayer.OfficeRent or AccessLayer.RetailRent)
                return new(layer==AccessLayer.OfficeRent ? "Office rent" : "Retail rent",rentUnits,
                    Even(bounds.Min,bounds.Max),Inverse,[(Missing,"Incomplete estimate")]);
            var (title, units) = layer switch
            {
                AccessLayer.Labour => ("Labour access","Time-weighted workers"),
                AccessLayer.Customers => ("Customer access","Time-weighted visits per day"),
                AccessLayer.Businesses => ("Business access","Time-weighted filled positions"),
                AccessLayer.RetailUse => ("Retail use","Share of daily capacity"),
                AccessLayer.Viability => ("Viability","Supported positions"),
                AccessLayer.Idle => ("Idle space","Vacant workplace spaces"),
                AccessLayer.Cluster => ("Office density","Effective workers"),
                AccessLayer.Productivity => ("Productivity","Output index"),
                AccessLayer.Pay => ("Office pay","Wage index"),
                AccessLayer.Prices => ("Basket price","Price index"),
                AccessLayer.Variety => ("Product variety","Variety index"),
                AccessLayer.HomeBudget => ("Housing budget","Daily wage index"),
                AccessLayer.LandValue => ("Land value","Rent per m² × 1,000"),
                AccessLayer.AskingRent => ("Asking rent","Daily wage index"),
                AccessLayer.Served => ("Visits served","Share of visits"),
                AccessLayer.Vacancy => ("Vacancy","Share of built homes"),
                AccessLayer.HomeNeed => ("Unit and size gap","Share of demand"),
                AccessLayer.PricedOut => ("Priced out","Share of housing groups"),
                _ => ("Affordable fit","Share of demand")
            };
            bool invert = layer is AccessLayer.Idle or AccessLayer.Prices or AccessLayer.HomeNeed or AccessLayer.AskingRent or AccessLayer.PricedOut;
            bool percent = layer is AccessLayer.RetailUse or AccessLayer.Viability
                or AccessLayer.Served or AccessLayer.Vacancy or AccessLayer.HomeNeed
                or AccessLayer.PricedOut or AccessLayer.AffordableFit;
            var stops = percent && double.IsFinite(bounds.Min) ? Even(0,100) : Even(bounds.Min,bounds.Max);
            var missing=layer switch
            {
                AccessLayer.Viability => "No positions or incomplete data",
                AccessLayer.Idle => "No built workplaces",
                AccessLayer.RetailUse or AccessLayer.Prices or AccessLayer.Variety => "No staffed shop",
                AccessLayer.Served => "No visits requested",
                AccessLayer.LandValue => "No housing or unknown stock",
                AccessLayer.Vacancy => "No built homes or unknown stock",
                AccessLayer.PricedOut => "No comparable groups",
                AccessLayer.HomeNeed or AccessLayer.AffordableFit => "No demand or no estimate",
                _ => "No estimate"
            };
            return new(title,units,stops,invert ? Inverse : Sequential,
                [(Missing, stops.Length==0 ? "No applicable blocks" : missing)],percent);
        }
        return layer switch
        {
            AccessLayer.ParkingDay or AccessLayer.ParkingHome => new("Parking","Spaces reserved",
                Even(0,100),Load,[(Missing,"No spaces"),(AtRisk,"All off-site"),(Unknown,"Unmet")],true,true),
            AccessLayer.Pressure when spillback => new("Road pressure","Peak service use",
                Even(0,100),Load,[(Missing,"No flow")],true,true),
            AccessLayer.Pressure => new("Road pressure","Peak demand / service",
                [0,20,40,60,80,90,100,125,150,200,double.PositiveInfinity],Load,[(Missing,"Idle")],true,true),
            AccessLayer.Reservations => new("Work capacity","Peak share reserved",
                Even(0,100),Load,[(Missing,"Unused"),(Unknown,"Full")],true),
            AccessLayer.FromHome or AccessLayer.ToWork => new("Round trip","Minutes",Even(0,90),Inverse,
                [(Loss,"Over 90 min"),(Missing,"No route"),(Unknown,"Unknown")],upperInclusive:true),
            AccessLayer.Change => new("Job change","Reachable jobs",
                [double.NegativeInfinity,-100000,-10000,-1000,-100,0,100,1000,10000,100000,double.PositiveInfinity],
                Diverging,[(Missing,"Unchanged")]),
            AccessLayer.TimeChange => new("Time change","Minutes per day",
                [double.NegativeInfinity,-30,-15,-5,-1,0,1,5,15,30,double.PositiveInfinity],
                Diverging.Reverse().ToArray(),[(Neutral,"Within 1 s"),(Missing,"No comparison")]),
            _ => throw new ArgumentOutOfRangeException(nameof(layer))
        };
    }
}
