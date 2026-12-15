using System.Text.Json.Serialization;

namespace Megablock;

/// <summary>A one-turn hiring preference, never a contract or a paid job.
/// Workplace IDs survive map edits. Qualification and sector identify the slot.</summary>
public readonly record struct JobChoice(Guid Workplace,int Level,bool Office,double Workers);

public sealed class JobChoices(JobChoice[] offers) : IEquatable<JobChoices>
{
    public JobChoice[] Offers { get; } = offers;
    [JsonIgnore] public double Workers => Offers.Sum(o=>o.Workers);
    public bool Equals(JobChoices? other) => other!=null && Offers.AsSpan().SequenceEqual(other.Offers);
    public override bool Equals(object? other) => other is JobChoices choices && Equals(choices);
    public override int GetHashCode()
    {
        var hash=new HashCode();
        foreach (var o in Offers) hash.Add(o);
        return hash.ToHashCode();
    }
}

internal readonly record struct PriorityBid(int Home,int Slot,double Workers);

internal sealed class HiringPreferences
{
    private readonly List<(int Home,int Site,bool Office,double Workers)>?[] _rows=new List<(int,int,bool,double)>?[Levels.Count];

    internal HiringPreferences(BlockStock[] stocks)
    {
        var index=new Dictionary<Guid,int>();
        for (int i=0;i<stocks.Length;i++) index[stocks[i].Id]=i;
        for (int h=0;h<stocks.Length;h++)
        {
            if (stocks[h].Last?.Growth?.Choices is not { } choices) continue;
            foreach (var o in choices.Offers)
                if (o.Level is >=0 and <Levels.Count && o.Workers>0 && double.IsFinite(o.Workers) &&
                    index.TryGetValue(o.Workplace,out int j))
                    (_rows[o.Level]??=new()).Add((h,j,o.Office,o.Workers));
        }
    }

    internal List<PriorityBid>? For(int level,List<(int Site,bool Office,double Count)> slots)
    {
        if (level<0 || _rows[level] is not { } rows) return null;
        var index=new Dictionary<(int,bool),int>(slots.Count);
        for (int k=0;k<slots.Count;k++) index[(slots[k].Site,slots[k].Office)]=k;
        var result=new List<PriorityBid>(rows.Count);
        foreach (var r in rows)
            if (index.TryGetValue((r.Site,r.Office),out int slot))
                result.Add(new(r.Home,slot,r.Workers));
        return result;
    }
}

internal readonly record struct JobSlot(int Site,int Level,bool Office);

/// <summary>Extract only the largest actual assignment per worker skill and
/// the spare jobs per sector and tier. Keep no additional OD matrices.</summary>
internal sealed class ChoiceLedger(int count)
{
    internal readonly record struct Contract(JobSlot Job,double Workers);
    internal readonly Contract[,] Current=new Contract[count,Levels.Count];
    internal readonly Contract[] Tier=new Contract[count];
    internal readonly Dictionary<JobSlot,double> Vacant=new();
    internal readonly double[] Matched=new double[count];

    internal void Record(int h,int level,ReadOnlySpan<double> shares)
    {
        var top=Tier[h];
        for (int t=level;t<Levels.Count;t++)
        {
            double workers=top.Workers*shares[t];
            if (workers>Current[h,t].Workers) Current[h,t]=new(top.Job,workers);
        }
    }
}
