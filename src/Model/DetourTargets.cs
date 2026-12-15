namespace Megablock;

// One reverse search has many origins. Index all their access nodes once
// per peak. Only the first settled access of each wanted origin counts.
internal sealed class DetourTargets
{
    private readonly Func<int,int,bool> _include;
    private readonly int[] _origins;
    private readonly bool _back;
    private readonly List<int>?[] _atNode;
    private readonly byte[] _state;
    private int _remaining;

    internal DetourTargets(BoulevardGraph graph,Func<int,int,bool> include,int[] origins,bool back)
    {
        _include=include;
        _origins=origins;
        _back=back;
        _state=new byte[graph.Gates.Length];
        _atNode=new List<int>?[graph.Nodes.Length];
        foreach (int origin in origins)
            foreach (int i in graph.Gates[origin].AccessNodes)
                (_atNode[i]??=new()).Add(origin);
    }

    internal void Begin(int destination)
    {
        _remaining=0;
        foreach (int origin in _origins)
        {
            bool needed=origin!=destination && (_back ? _include(destination,origin) : _include(origin,destination));
            _state[origin]=needed ? (byte)1 : (byte)0;
            if (needed) _remaining++;
        }
        SimulationProfile.Count("detour candidate legs",_remaining);
    }

    internal bool Includes(int origin) => _state[origin]!=0;
    internal bool Complete => _remaining==0;

    internal void Settle(int node)
    {
        if (_atNode[node] is not {} origins) return;
        foreach (int origin in origins)
        {
            if (_state[origin]!=1) continue;
            _state[origin]=2;
            _remaining--;
        }
    }
}
