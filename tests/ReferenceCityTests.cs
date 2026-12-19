using Xunit;

namespace Megablock.Tests;

public sealed class ReferenceCityTests
{
    private static readonly RailSpec Rail = new(RailMode.CommuterRail, 3);
    private static readonly BlockZoning Housing = new(ResidentialDensityTier.MidRise180, BlockUses.Residential);
    private static CityDocument Finished()
    {
        var city = new CityDocument(1536, 1536);
        city.Placements.Add(new(256, 256) { Zoning = Housing, Source = new(50, 25, 10, 0, 0, 0, 0) });
        city.Placements.Add(new(512, 512));
        city.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 384, 1024, 384, new(5, 2));
        city.Infrastructure.TryConnect(InfrastructureKind.Railway, 0, 512, 1024, 512, rail: Rail);
        city.Infrastructure.TryConnect(InfrastructureKind.SurfaceRoad, 0, 0, 1024, 1024, new(2, 2));
        city.PerimeterRoads.Add(new(false, 768, 0, 1024, 3));
        city.Gateways.Add(new("Docks", CityGatewayKind.Seaport, 640, 640, 3));
        return city;
    }

    private static CityDocument Broken(CityDocument saved)
    {
        var city = saved.Snapshot();
        city.Placements[0] = city.Placements[0] with { Zoning = null };
        city.Placements.RemoveAt(1);
        city.Placements.Add(new(256, 512));
        city.Placements.Add(new(768, 768));
        city.Infrastructure.CutRectangle(256, 256, 768, 768);
        city.Infrastructure.TryConnect(InfrastructureKind.Railway, 256, 512, 768, 512, rail: new(RailMode.Subway));
        city.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 896, 1024, 896);
        city.Infrastructure.TryConnect(InfrastructureKind.PowerGrid, 256, 640, 768, 640);
        city.PerimeterRoads.Clear();
        city.PerimeterRoads.Add(new(false, 768, 0, 1024, 4));
        city.Gateways.Clear();
        city.Gateways.Add(new("Other", CityGatewayKind.Airport, 384, 384));
        city.Gateways.Add(new("Outside", CityGatewayKind.BorderPortal, 896, 896));
        return city;
    }

    [Theory]
    [InlineData(RestoreScope.Blocks)]
    [InlineData(RestoreScope.Highways)]
    [InlineData(RestoreScope.Rail)]
    [InlineData(RestoreScope.Arterials)]
    [InlineData(RestoreScope.Gateways)]
    [InlineData(RestoreScope.All)]
    public void Restore_is_scoped_clipped_and_idempotent(RestoreScope scope)
    {
        var saved = Finished();
        var city = Broken(saved);
        bool Restore() => ReferenceCity.RestoreArea(city, saved, 768, 768, 256, 256, scope);
        Assert.True(Restore());
        var links = city.Infrastructure.Links();
        Assert.False(Restore());
        Assert.Equal(links, city.Infrastructure.Links());
        var diff = ReferenceCity.BuildDiff(city, saved);
        bool blocks = scope.HasFlag(RestoreScope.Blocks);
        Assert.Equal(blocks, diff.MissingBlocks.Length == 0);
        Assert.Equal(blocks, city.Placements.Contains(saved.Placements[0]));
        Assert.Equal(blocks, city.Placements.Contains(saved.Placements[1]));
        Assert.Equal(!blocks, city.Placements.Contains(new(256, 512)));
        Assert.Contains(new Placement(768, 768), city.Placements);
        Assert.Contains(city.Gateways, g => g.Name == "Outside");
        Assert.Equal(scope.HasFlag(RestoreScope.Gateways), city.Gateways.Contains(saved.Gateways[0]));
        Assert.Equal(!scope.HasFlag(RestoreScope.Gateways), city.Gateways.Any(g => g.Name == "Other"));
        Assert.Contains(links, l => l.Kind == InfrastructureKind.PowerGrid);
        Assert.Contains(links, l => l.Kind == InfrastructureKind.Highway && l.Y0 == 896);
        Assert.Equal(!scope.HasFlag(RestoreScope.Highways), diff.MissingEdges.Any(l => l.Kind == InfrastructureKind.Highway));
        Assert.Equal(!scope.HasFlag(RestoreScope.Rail), diff.MissingEdges.Any(l => l.Rail == Rail));
        bool arterial = scope.HasFlag(RestoreScope.Arterials);
        Assert.Equal(!arterial, diff.MissingEdges.Any(l => l.Kind == InfrastructureKind.SurfaceRoad && l.Y0 != l.Y1));
        if (arterial)
        {
            Assert.Equal(new PerimeterRoad(false, 768, 0, 256, 4), city.PerimeterRoads[0]);
            Assert.Equal(new PerimeterRoad(false, 768, 256, 768, 3), city.PerimeterRoads[1]);
            Assert.Equal(new PerimeterRoad(false, 768, 768, 1024, 4), city.PerimeterRoads[2]);
        }
        else Assert.Equal(4, Assert.Single(city.PerimeterRoads).Lanes);
        Assert.Equal(3, Assert.Single(saved.PerimeterRoads).Lanes);
    }

    [Fact]
    public void Restore_inserts_only_the_missing_span_and_preserves_outside_profiles()
    {
        var city = new CityDocument(1536, 1536);
        var saved = Finished();
        city.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 384, 1024, 384, new(2, 4));
        Assert.True(ReferenceCity.RestoreArea(city, saved, 256, 256, 768, 768, RestoreScope.All));
        var links = city.Infrastructure.Links();
        Assert.Contains(new InfrastructureLink(InfrastructureKind.Highway, 0, 384, 256, 384, new(2, 4)), links);
        Assert.Contains(new InfrastructureLink(InfrastructureKind.Highway, 256, 384, 768, 384, new(5, 2)), links);
        Assert.Contains(new InfrastructureLink(InfrastructureKind.Highway, 768, 384, 1024, 384, new(2, 4)), links);
        Assert.Contains(new InfrastructureLink(InfrastructureKind.Railway, 256, 512, 768, 512, Rail: Rail), links);
        Assert.Contains(new InfrastructureLink(InfrastructureKind.SurfaceRoad, 256, 256, 768, 768, new(2, 2)), links);
    }

    [Fact]
    public void Highway_restore_recovers_turns_and_regenerates_exits()
    {
        var city = new CityDocument(2048, 2048);
        city.Placements.Add(new(0, 0));
        city.Placements.Add(new(768, 0));
        city.Infrastructure.TryConnect(InfrastructureKind.Highway, 0, 128, 1024, 128);
        city.Infrastructure.TryConnect(InfrastructureKind.Highway, 512, 0, 512, 1024);
        city.HighwayJunctions.Add(new(512, 128, HighwayJunctionKind.Connected, [new(0, 2, 1)]));
        var saved = city.Snapshot();
        city.Infrastructure.CutRectangle(128, 0, 640, 384);
        city.HighwayJunctions.Clear();
        Assert.True(ReferenceCity.RestoreArea(city, saved, 128, 0, 640, 384, RestoreScope.Highways));
        Assert.Equal(saved.HighwayJunctions[0].Turns, Assert.Single(city.HighwayJunctions).Turns);
        var exits = new EditorSession(city).ExitPlan().Exits.OrderBy(e => e.X);
        Assert.Equal(new EditorSession(saved).ExitPlan().Exits.OrderBy(e => e.X), exits);
        Assert.False(ReferenceCity.RestoreArea(city, saved, 128, 0, 640, 384, RestoreScope.Highways));
    }

    [Fact]
    public void Pin_and_preview_are_transient_and_a_restore_is_one_edit()
    {
        var saved = Finished();
        var session = new EditorSession(Broken(saved));
        int edits = 0;
        session.Changed += n => edits += n.Persist ? 1 : 0;
        session.SetReference(new("Finished", saved));
        saved.Gateways.Clear();
        session.Reference!.City.Gateways.Clear();
        session.SetTool(PaintTool.RestoreArea);
        Assert.True(session.TryRestoreArea(256, 256));
        Assert.True(session.TryPreviewArea(768, 768, out _, out _, out _, out _));
        Assert.Equal(0, edits);
        Assert.True(session.TryRestoreArea(768, 768));
        Assert.Contains(session.City.Gateways, g => g.Name == "Docks");
        session.TryRestoreArea(256, 256);
        Assert.False(session.TryRestoreArea(768, 768));
        Assert.Equal(1, edits);
        Assert.True(session.TryUndo());
        Assert.Contains(session.City.Gateways, g => g.Name == "Other");
        Assert.Null(session.City.Placements[0].Zoning);
        Assert.True(session.TryRedo());
        Assert.Contains(session.City.Placements, p => p.Zoning == Housing);
        Assert.Contains(session.City.Gateways, g => g.Name == "Docks");
    }

    [Fact]
    public void Rail_gateway_zoning_and_policy_edits_round_trip_through_history()
    {
        var city = new CityDocument(1536, 1536);
        var s = new EditorSession(city) { DrawingRail = Rail };
        s.UseInfrastructure(InfrastructureKind.Railway);
        Assert.True(s.TryTraceInfrastructure(0, 128));
        Assert.True(s.TryTraceInfrastructure(768, 128));
        Assert.Equal(Rail, Assert.Single(s.OpenTrace).Rail);
        Assert.True(s.FinishTrace());
        s.DrawingRail = new(RailMode.FreightRail, 4);
        Assert.True(s.SetRail(Assert.Single(city.Infrastructure.Links())));
        Assert.True(s.TryUndo());
        Assert.Equal(Rail, Assert.Single(city.Infrastructure.Edges).Rail);
        Assert.True(s.TryRedo());
        Assert.Equal(s.DrawingRail, Assert.Single(city.Infrastructure.Edges).Rail);

        s.SetTool(PaintTool.Gateway);
        Assert.True(s.TryGateway(130, 249));
        Assert.Equal(128, Assert.Single(city.Gateways).X);
        s.DrawingGateway = CityGatewayKind.Airport;
        s.GatewayCapacity = 2;
        Assert.True(s.TryGateway(128, 256));
        Assert.True(s.TryGateway(128, 256, remove: true));
        Assert.Empty(city.Gateways);
        Assert.True(s.TryUndo());
        Assert.Equal(2, Assert.Single(city.Gateways).CapacityWeight);
        Assert.True(s.TryUndo());
        Assert.Equal(CityGatewayKind.Seaport, Assert.Single(city.Gateways).Kind);
        Assert.True(s.TryRedo());
        Assert.Equal(CityGatewayKind.Airport, Assert.Single(city.Gateways).Kind);

        city.Placements.AddRange([new(0, 0), new(256, 0), new(512, 0), new(512, 256)]);
        s.SetTool(PaintTool.Zoning);
        s.DrawingZoning = Housing;
        s.SetBrush(StampBrushShape.Circle, 3);
        s.BeginZoningStroke();
        Assert.True(s.TryPaintZoning(0, 0));
        Assert.Null(city.Placements[3].Zoning);
        Assert.True(s.TryPaintZoning(256, 0));
        s.EndZoningStroke();
        Assert.All(city.Placements, p => Assert.Equal(Housing, p.Zoning));
        Assert.True(s.TryUndo());
        Assert.All(city.Placements, p => Assert.Null(p.Zoning));
        Assert.True(s.TryRedo());
        Assert.True(s.TryPaintZoning(256, 0, clear: true));
        Assert.All(city.Placements, p => Assert.Null(p.Zoning));
        Assert.True(s.TryUndo());
        Assert.All(city.Placements, p => Assert.Equal(Housing, p.Zoning));

        var policy = new CityPolicy(.5, .65, .9, 3500, .55, .72);
        Assert.True(s.SetPolicy(policy));
        Assert.False(s.SetPolicy(policy));
        Assert.True(s.TryUndo());
        Assert.Equal(CityPolicy.Default, city.Policy);
        Assert.True(s.TryRedo());
        Assert.Equal(policy, city.Policy);
    }
}
