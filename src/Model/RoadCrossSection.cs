namespace Megablock;

public enum LaneKind
{
    Travel,
    Shoulder,
    Median,
    Rail,
    Walk,
    Sidewalk,
    Bike,
    Transit,
    Tram,
    Parking,
    Barrier,
    Dirt,
    Gravel,
    Grass,
}

/// <summary>One strip across the road. A shoulder is pavement plus grass. A median is grass, and wider than a lane.</summary>
public readonly record struct RoadLane(LaneKind Kind, float PavedMeters, float GrassMeters, bool Tram = false, bool Forested = false)
{
    public float WidthMeters => PavedMeters + GrassMeters;

    public bool SharesWithTram => Tram && Kind is LaneKind.Travel or LaneKind.Transit;

    public static RoadLane Travel(float widthMeters) => new(LaneKind.Travel, widthMeters, 0f);

    public static RoadLane Shoulder { get; } = new(LaneKind.Shoulder, 2f, 1f);

    public static RoadLane Median { get; } = new(LaneKind.Median, 0f, 6f);

    public static RoadLane Railroad { get; } = new(LaneKind.Rail, 4f, 0f);

    public static RoadLane Walkway { get; } = new(LaneKind.Walk, 2.5f, 0f);

    public static RoadLane Sidewalk { get; } = new(LaneKind.Sidewalk, 1.5f, 0f);

    public static RoadLane Bike { get; } = new(LaneKind.Bike, 1.75f, 0f);

    public static RoadLane Transit { get; } = new(LaneKind.Transit, 3.5f, 0f);

    public static RoadLane Tramway { get; } = new(LaneKind.Tram, 3.5f, 0f);

    public static RoadLane Parking { get; } = new(LaneKind.Parking, 2.5f, 0f);

    public static RoadLane Barrier { get; } = new(LaneKind.Barrier, 0.5f, 0f);

    /// <summary>An earth lane. Wider than asphalt because the edges are soft.</summary>
    public static RoadLane Dirt { get; } = new(LaneKind.Dirt, 4f, 0f);

    /// <summary>A compacted stone lane.</summary>
    public static RoadLane Gravel { get; } = new(LaneKind.Gravel, 3.5f, 0f);

    /// <summary>A strip of grass on the side of the road.</summary>
    public static RoadLane GrassPatch { get; } = new(LaneKind.Grass, 0f, 3f);

    public static bool RunsInside(LaneKind kind) =>
        kind is LaneKind.Travel or LaneKind.Dirt or LaneKind.Gravel;
}

/// <summary>Which way traffic on a lane travels, as seen in the top-down road editor.</summary>
public enum LaneWay
{
    /// <summary>Left of the median. Arrows point toward the bottom of the view.</summary>
    Toward,

    /// <summary>Right of the median. Arrows point toward the top of the view.</summary>
    Forward,
}

/// <summary>Where a lane sits across the road editor. Travel lanes are inner. The median is the center.</summary>
public enum LaneSection
{
    TowardOuter,
    TowardInner,
    Median,
    ForwardInner,
    ForwardOuter,
}

/// <summary>
/// Lanes across a road, ordered from left to right.
/// The divider is the first forward lane: everything before it comes toward the viewer.
/// </summary>
public sealed class RoadCrossSection
{
    private readonly List<RoadLane> _lanes = new();
    private int _medianStart;
    private int _divider;

    public IReadOnlyList<RoadLane> Lanes => _lanes;
    public IReadOnlyList<float> Widths => _lanes.Select(lane => lane.WidthMeters).ToArray();

    /// <summary>First median lane. Toward lanes are everything before it.</summary>
    public int MedianStart => _medianStart;

    /// <summary>First forward lane. Median lanes sit between <see cref="MedianStart"/> and this.</summary>
    public int Divider => _divider;
    public int Count => _lanes.Count;
    public float TotalMeters => _lanes.Sum(lane => lane.WidthMeters);

    public LaneWay Way(int index) => index < _medianStart ? LaneWay.Toward : LaneWay.Forward;

    public LaneSection SectionOf(int index)
    {
        if (index < _medianStart)
            return index < Band(LaneSection.TowardInner).Start ? LaneSection.TowardOuter : LaneSection.TowardInner;
        if (index < _divider)
            return LaneSection.Median;
        return index < Band(LaneSection.ForwardOuter).Start ? LaneSection.ForwardInner : LaneSection.ForwardOuter;
    }

    public (int Start, int Count) Band(LaneSection section)
    {
        switch (section)
        {
            case LaneSection.TowardOuter:
                var towardInner = FirstInner(0, _medianStart);
                return (0, towardInner);
            case LaneSection.TowardInner:
                var innerStart = FirstInner(0, _medianStart);
                return (innerStart, _medianStart - innerStart);
            case LaneSection.Median:
                return (_medianStart, _divider - _medianStart);
            case LaneSection.ForwardInner:
                var forwardOuter = FirstOuter(_divider, _lanes.Count);
                return (_divider, forwardOuter - _divider);
            default:
                var outerStart = FirstOuter(_divider, _lanes.Count);
                return (outerStart, _lanes.Count - outerStart);
        }
    }

    /// <summary>The outer edge of a side, farthest from the divider.</summary>
    public int FarthestSlot(LaneWay way) => way == LaneWay.Toward ? 0 : Count - Divider;

    /// <summary>True when every travel lane runs the same way. A road with both directions is not one-way.</summary>
    public bool IsOneWay
    {
        get
        {
            var toward = false;
            var forward = false;
            for (var i = 0; i < _lanes.Count; i++)
            {
                if (_lanes[i].Kind != LaneKind.Travel)
                    continue;
                if (i < _divider)
                    toward = true;
                else
                    forward = true;
            }

            return toward != forward;
        }
    }

    /// <summary>Inserts a travel lane of this width on one side of the divider.</summary>
    public bool Insert(LaneWay way, int indexOnSide, float widthMeters) =>
        Insert(way, indexOnSide, RoadLane.Travel(widthMeters));

    /// <summary>
    /// Inserts a lane. Travel lanes go in the inner section, other types in the outer section,
    /// and a median goes in the center. The index is counted inside that section.
    /// </summary>
    public bool Insert(LaneWay way, int indexOnSide, RoadLane lane) =>
        InsertIn(SectionFor(way, lane), indexOnSide, lane);

    public bool InsertIn(LaneSection section, int indexInSection, RoadLane lane)
    {
        if (lane.WidthMeters <= 0f || !Accepts(section, lane))
            return false;
        if (lane.Kind == LaneKind.Barrier)
        {
            var way = section is LaneSection.TowardOuter or LaneSection.TowardInner ? LaneWay.Toward : LaneWay.Forward;
            if (HasBarrier(way))
                return false;
            section = way == LaneWay.Toward ? LaneSection.TowardOuter : LaneSection.ForwardOuter;
            indexInSection = way == LaneWay.Toward ? 0 : Band(section).Count;
        }

        var (start, count) = Band(section);
        if (section == LaneSection.TowardOuter && count > 0 && _lanes[0].Kind == LaneKind.Barrier && lane.Kind != LaneKind.Barrier)
            indexInSection = Math.Clamp(indexInSection, 1, count);
        else
            indexInSection = Math.Clamp(indexInSection, 0, count);

        var at = start + indexInSection;
        _lanes.Insert(at, lane);
        if (section is LaneSection.TowardOuter or LaneSection.TowardInner)
        {
            _medianStart++;
            _divider++;
        }
        else if (section == LaneSection.Median)
            _divider++;
        return true;
    }

    private static bool Accepts(LaneSection section, RoadLane lane) => section switch
    {
        LaneSection.Median => lane.Kind == LaneKind.Median,
        LaneSection.TowardInner or LaneSection.ForwardInner => RoadLane.RunsInside(lane.Kind),
        _ => !RoadLane.RunsInside(lane.Kind) && lane.Kind != LaneKind.Median,
    };

    private static LaneSection SectionFor(LaneWay way, RoadLane lane)
    {
        if (lane.Kind == LaneKind.Median)
            return LaneSection.Median;
        if (RoadLane.RunsInside(lane.Kind))
            return way == LaneWay.Toward ? LaneSection.TowardInner : LaneSection.ForwardInner;
        return way == LaneWay.Toward ? LaneSection.TowardOuter : LaneSection.ForwardOuter;
    }

    private bool HasBarrier(LaneWay way)
    {
        if (way == LaneWay.Toward)
            return _medianStart > 0 && _lanes[0].Kind == LaneKind.Barrier;
        return _lanes.Count > _divider && _lanes[^1].Kind == LaneKind.Barrier;
    }

    private int FirstInner(int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            if (RoadLane.RunsInside(_lanes[i].Kind))
                return i;
        }

        return end;
    }

    private int FirstOuter(int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            if (!RoadLane.RunsInside(_lanes[i].Kind))
                return i;
        }

        return end;
    }

    /// <summary>Gives every travel lane this width. Shoulders and the median stay as they are.</summary>
    public void SetTravelWidth(float widthMeters) => ApplyTravelWidths(widthMeters, widthMeters);

    /// <summary>
    /// Sets travel-lane widths. On each side, the lane farthest from the divider uses the outer width.
    /// Shoulders and the median stay as they are.
    /// </summary>
    public void ApplyTravelWidths(float innerMeters, float outerMeters)
    {
        if (innerMeters <= 0f || outerMeters <= 0f)
            return;
        ApplySide(0, _medianStart, innerMeters, outerMeters, outerFirst: true);
        ApplySide(_divider, _lanes.Count, innerMeters, outerMeters, outerFirst: false);
    }

    private void ApplySide(int start, int end, float innerMeters, float outerMeters, bool outerFirst)
    {
        var travel = new List<int>();
        for (var i = start; i < end; i++)
        {
            if (_lanes[i].Kind == LaneKind.Travel)
                travel.Add(i);
        }

        if (travel.Count == 0)
            return;
        var outerIndex = outerFirst ? travel[0] : travel[^1];
        foreach (var index in travel)
        {
            var lane = _lanes[index];
            _lanes[index] = lane with { PavedMeters = index == outerIndex ? outerMeters : innerMeters, GrassMeters = 0f };
        }
    }

    /// <summary>
    /// Lays tram tracks on a road lane or a public-transport lane. The lane keeps its width.
    /// </summary>
    public bool TryMixTram(int index)
    {
        if (index < 0 || index >= _lanes.Count)
            return false;
        var lane = _lanes[index];
        if (lane.Tram || lane.Kind is not (LaneKind.Travel or LaneKind.Transit))
            return false;
        _lanes[index] = lane with { Tram = true };
        return true;
    }

    /// <summary>Plants or clears trees on a grass patch. Other lanes are left alone.</summary>
    public bool SetForested(int index, bool forested)
    {
        if (index < 0 || index >= _lanes.Count)
            return false;
        var lane = _lanes[index];
        if (lane.Kind != LaneKind.Grass || lane.Forested == forested)
            return false;
        _lanes[index] = lane with { Forested = forested };
        return true;
    }

    /// <summary>Sets a sidewalk width. Values land on a half metre between 1 m and 3 m.</summary>
    public bool SetSidewalkWidth(int index, float meters)
    {
        if (index < 0 || index >= _lanes.Count)
            return false;
        var lane = _lanes[index];
        if (lane.Kind != LaneKind.Sidewalk)
            return false;
        var width = Math.Clamp(MathF.Round(meters * 2f) / 2f, 1f, 3f);
        if (Math.Abs(lane.PavedMeters - width) < 0.001f && lane.GrassMeters == 0f)
            return false;
        _lanes[index] = lane with { PavedMeters = width, GrassMeters = 0f };
        return true;
    }

    /// <summary>
    /// Moves a placed lane to a side of the divider. The index is counted on that side before the move.
    /// </summary>
    public bool Move(int fromIndex, LaneWay way, int indexOnSide)
    {
        if (fromIndex < 0 || fromIndex >= _lanes.Count)
            return false;
        return MoveTo(fromIndex, SectionFor(way, _lanes[fromIndex]), indexOnSide);
    }

    public bool MoveTo(int fromIndex, LaneSection section, int indexInSection)
    {
        if (fromIndex < 0 || fromIndex >= _lanes.Count)
            return false;
        var lane = _lanes[fromIndex];
        if (lane.Kind == LaneKind.Barrier && section != LaneSection.Median)
        {
            var destWay = section is LaneSection.TowardOuter or LaneSection.TowardInner ? LaneWay.Toward : LaneWay.Forward;
            var fromWay = fromIndex < _medianStart ? LaneWay.Toward : LaneWay.Forward;
            if (fromWay != destWay && HasBarrier(destWay))
                return false;
        }

        if (!Accepts(section, lane))
            return false;

        var current = SectionOf(fromIndex);
        var local = fromIndex - Band(current).Start;
        if (current == section && (indexInSection == local || indexInSection == local + 1))
            return false;

        RemoveAt(fromIndex);
        if (current == section && indexInSection > local)
            indexInSection--;
        return InsertIn(section, indexInSection, lane);
    }

    public bool Remove(int index)
    {
        if (index < 0 || index >= _lanes.Count)
            return false;
        RemoveAt(index);
        return true;
    }

    private void RemoveAt(int index)
    {
        var section = SectionOf(index);
        _lanes.RemoveAt(index);
        if (section is LaneSection.TowardOuter or LaneSection.TowardInner)
        {
            _medianStart--;
            _divider--;
        }
        else if (section == LaneSection.Median)
            _divider--;
    }

    /// <summary>Replaces the whole cross-section. Used when a saved road is loaded.</summary>
    public void Replace(int divider, IReadOnlyList<RoadLane> lanes)
    {
        var toward = new List<RoadLane>();
        var medians = new List<RoadLane>();
        var forward = new List<RoadLane>();
        for (var i = 0; i < lanes.Count; i++)
        {
            var lane = lanes[i];
            if (lane.WidthMeters <= 0f)
                continue;
            if (lane.Kind == LaneKind.Median)
                medians.Add(lane);
            else if (i < divider)
                toward.Add(lane);
            else
                forward.Add(lane);
        }

        _lanes.Clear();
        _lanes.AddRange(OrderToward(toward));
        _medianStart = _lanes.Count;
        _lanes.AddRange(medians);
        _divider = _lanes.Count;
        _lanes.AddRange(OrderForward(forward));
    }

    private static IEnumerable<RoadLane> OrderToward(List<RoadLane> lanes)
    {
        var barrier = lanes.Where(lane => lane.Kind == LaneKind.Barrier).Take(1);
        var outer = lanes.Where(lane => lane.Kind != LaneKind.Barrier && lane.Kind != LaneKind.Median && !RoadLane.RunsInside(lane.Kind));
        var inner = lanes.Where(lane => RoadLane.RunsInside(lane.Kind));
        return barrier.Concat(outer).Concat(inner);
    }

    private static IEnumerable<RoadLane> OrderForward(List<RoadLane> lanes)
    {
        var inner = lanes.Where(lane => RoadLane.RunsInside(lane.Kind));
        var outer = lanes.Where(lane => lane.Kind != LaneKind.Barrier && lane.Kind != LaneKind.Median && !RoadLane.RunsInside(lane.Kind));
        var barrier = lanes.Where(lane => lane.Kind == LaneKind.Barrier).Take(1);
        return inner.Concat(outer).Concat(barrier);
    }

    /// <summary>
    /// Metres of sidewalk on the outside of one side, from the outer edge inward.
    /// The positive side is the toward lanes, which the road picture paints on the left of its direction.
    /// </summary>
    public float OuterSidewalkMeters(bool positivePerp)
    {
        var (start, count) = Band(positivePerp ? LaneSection.TowardOuter : LaneSection.ForwardOuter);
        var meters = 0f;
        if (positivePerp)
        {
            for (var i = 0; i < count; i++)
                if (!TakeSidewalk(_lanes[start + i], ref meters))
                    break;
        }
        else
        {
            for (var i = count - 1; i >= 0; i--)
                if (!TakeSidewalk(_lanes[start + i], ref meters))
                    break;
        }

        return meters;
    }

    private static bool TakeSidewalk(RoadLane lane, ref float meters)
    {
        if (lane.Kind == LaneKind.Barrier)
            return true;
        if (lane.Kind != LaneKind.Sidewalk)
            return false;
        meters += lane.WidthMeters;
        return true;
    }

    public static RoadCrossSection TwoWay()
    {
        var road = new RoadCrossSection();
        road.Insert(LaneWay.Toward, 0, EditorConstants.LaneThicknessMeters);
        road.Insert(LaneWay.Forward, 0, EditorConstants.LaneThicknessMeters);
        return road;
    }
}
