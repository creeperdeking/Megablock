using Point = (int X, int Y);

namespace Megablock.Sim;

// Apply openings at the beginning of each two-year turn, as in --test-growth-historical.
internal sealed class HistoricalLosAngeles(CityDocument native)
{
    private const int Block = EditorConstants.BlockCells;
    private const int Half = Block / 2;
    private const double BlockKm = Block * EditorConstants.CellSizeMeters / 1000.0;

    internal static double Distance(double x, double y, double cx = 102, double cy = 128) =>
        BlockKm * Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));

    // Native half-block coordinates. Each consecutive pair bounds a section between
    // junctions. Follow the actual bends, including any degree-two subdivision nodes.
    private static Dictionary<InfrastructureLink, int> Corridors(IEnumerable<InfrastructureLink> links, RailMode? mode)
    {
        var years = new Dictionary<InfrastructureLink, int>();
        var graph = new Dictionary<Point, List<(Point To, InfrastructureLink Link)>>();
        foreach (var l in links)
        {
            Point a = (l.X0 / Half, l.Y0 / Half), b = (l.X1 / Half, l.Y1 / Half);
            if (!graph.ContainsKey(a)) graph[a] = [];
            if (!graph.ContainsKey(b)) graph[b] = [];
            graph[a].Add((b, l));
            graph[b].Add((a, l));
        }
        void Route(int year, params Point[] via)
        {
            for (int i = 1; i < via.Length; i++)
            {
                var start = via[i - 1];
                if (!graph.TryGetValue(start, out var exits)) continue;
                foreach (var (to, first) in exits)
                {
                    var path = new List<InfrastructureLink> { first };
                    var at = to;
                    while (at != via[i] && at != start && graph[at].Count == 2)
                    {
                        var arms = graph[at];
                        var next = arms[0].Link == path[^1] ? arms[1] : arms[0];
                        path.Add(next.Link);
                        at = next.To;
                    }
                    if (at == via[i])
                        foreach (var edge in path) years.Add(edge, year);
                }
            }
        }

        // Freight rail is routed explicitly along realistic valley/pass corridors in Schedule().
        if (mode == RailMode.CommuterRail)
        {
            Route(1868, (207, 257), (209, 257), (199, 271), (199, 273));
            Route(1876, (209, 257), (221, 205), (219, 199), (363, 153));
            Route(1876, (219, 199), (211, 191), (199, 179));
            Route(1882, (209, 257), (359, 413));
            Route(1886, (199, 273), (199, 275), (199, 279), (203, 283), (217, 351), (211, 373), (165, 511));
            Route(1886, (199, 271), (205, 279), (319, 431), (337, 427), (359, 413));
            Route(1888, (199, 273), (205, 279));
            Route(1898, (199, 179), (191, 171), (191, 167), (87, 21));
            Route(1902, (191, 167), (199, 175), (199, 179));
            Route(1902, (211, 191), (221, 205));
            Route(1904, (199, 275), (203, 279), (203, 283));
            Route(1906, (211, 373), (227, 365), (319, 431));
            Route(1906, (217, 351), (227, 365));
            Route(1908, (359, 413), (377, 451));
            Route(1910, (337, 427), (311, 477), (305, 483), (305, 485), (305, 501));
            Route(1912, (305, 485), (311, 479), (311, 477));
        }
        if (mode == RailMode.LightRail)
        {
            // Blue to Long Beach, Green across the south basin, Gold and Expo.
            Route(1990, (197, 255), (179, 277), (179, 285), (151, 319));
            Route(1994, (151, 263), (157, 255), (179, 277));
            Route(1994, (179, 285), (197, 307));
            Route(2004, (205, 257), (215, 275));
            Route(2004, (205, 257), (261, 287));
            Route(2016, (261, 287), (291, 337));
            Route(2012, (183, 245), (197, 255));
            Route(2016, (157, 219), (183, 245));
            Route(2016, (157, 255), (183, 245));
            Route(2004, (205, 257), (197, 255));
        }
        if (mode == null)
        {
            // Arroyo Seco and Harbor (110)
            Route(1940, (196, 252), (205, 252), (213, 253), (236, 259));
            Route(1952, (196, 252), (171, 271));
            Route(1956, (171, 271), (158, 281), (154, 284));
            Route(1962, (154, 284), (131, 303), (128, 303));
            // Hollywood and Ventura (101)
            Route(1950, (203, 263), (205, 257), (205, 252));
            Route(1950, (208, 260), (205, 257));
            Route(1954, (205, 252), (204, 211));
            Route(1960, (204, 211), (192, 193), (134, 120));
            Route(1968, (134, 120), (94, 35), (86, 19), (85, 0));
            // Santa Ana and Golden State (5)
            Route(1950, (203, 263), (208, 260), (213, 253));
            Route(1952, (203, 263), (207, 274), (202, 302));
            Route(1954, (202, 302), (202, 339), (202, 372));
            Route(1958, (202, 372), (200, 388), (197, 416), (194, 425), (181, 455));
            Route(1966, (163, 512), (181, 455));
            Route(1956, (213, 253), (213, 244), (219, 229));
            Route(1962, (219, 229), (217, 190), (219, 178), (220, 169), (222, 159), (223, 154));
            Route(1970, (223, 154), (271, 21), (268, 0));
            // San Bernardino and Santa Monica (10)
            Route(1952, (208, 260), (218, 267), (245, 296));
            Route(1956, (245, 296), (275, 331), (278, 333));
            Route(1960, (278, 333), (317, 378), (355, 424));
            Route(1968, (355, 424), (371, 441));
            Route(1988, (371, 441), (379, 512));
            Route(1964, (203, 263), (196, 252), (169, 224), (156, 217));
            // San Diego (405) and Long Beach (710)
            Route(1958, (154, 284), (157, 255), (165, 239), (169, 224));
            Route(1962, (169, 224), (192, 193), (214, 173), (220, 169));
            Route(1964, (154, 284), (160, 304), (169, 333), (168, 336), (174, 343), (178, 386), (182, 391), (192, 418), (194, 425));
            Route(1956, (138, 310), (140, 312), (160, 304), (173, 297), (183, 293));
            Route(1960, (183, 293), (207, 274), (211, 271), (218, 267), (222, 265));
            Route(1974, (236, 255), (240, 251));
            // San Gabriel River, Foothill, Ventura and Glendale
            Route(1966, (166, 334), (169, 333), (187, 313), (194, 307), (202, 302), (234, 297), (245, 296), (267, 291));
            Route(1972, (222, 159), (229, 180), (242, 231), (240, 251), (267, 291), (284, 318));
            Route(1986, (339, 374), (284, 318));
            Route(1992, (339, 374), (369, 404), (372, 408), (384, 429), (371, 441));
            Route(1970, (204, 211), (219, 229), (227, 240), (240, 251));
            Route(1974, (208, 246), (213, 244), (227, 240), (242, 231));
            Route(1964, (217, 190), (204, 211));
            Route(1976, (134, 120), (214, 173), (219, 178), (229, 180));
            Route(1970, (94, 35), (146, 52));
            Route(1966, (86, 19), (102, 4));
            // Antelope Valley, Mojave and Inland Empire
            Route(1972, (223, 154), (428, 84));
            Route(1976, (278, 22), (271, 21), (269, 22));
            Route(1970, (512, 318), (372, 369), (339, 374), (317, 378), (306, 386));
            Route(1976, (306, 386), (276, 413), (262, 512));
            Route(1968, (372, 369), (369, 404), (368, 411), (355, 424), (330, 426), (329, 445), (292, 512));
            Route(1974, (372, 408), (368, 411));
            Route(1974, (384, 429), (390, 428));
            // Riverside (91), Pomona (60), Orange County and port approaches
            Route(1966, (158, 281), (173, 297), (187, 313), (202, 339), (217, 359), (225, 370));
            Route(1970, (225, 370), (244, 382), (261, 395), (276, 413), (330, 426));
            Route(1968, (203, 263), (211, 271), (234, 297), (257, 338), (265, 338), (275, 350));
            Route(1974, (275, 350), (306, 386), (330, 426));
            Route(1986, (368, 496), (329, 445));
            Route(1972, (202, 372), (217, 359), (257, 338));
            Route(1972, (284, 318), (275, 331), (265, 338));
            Route(1976, (278, 333), (275, 350), (261, 395));
            Route(1966, (208, 381), (202, 372), (174, 343));
            Route(1966, (168, 336), (166, 334), (164, 332));
            Route(1968, (225, 370), (208, 381), (200, 388), (182, 391), (177, 391), (166, 391));
            Route(1970, (157, 232), (165, 239), (168, 241));
            Route(1968, (131, 303), (136, 309));
            Route(1974, (140, 312), (153, 306));
            // Late toll corridors and Century (105)
            Route(1990, (181, 455), (177, 391), (178, 386));
            Route(1988, (212, 414), (197, 416), (192, 418), (190, 419));
            Route(1992, (244, 382), (223, 395), (212, 414), (201, 459));
            Route(1992, (223, 395), (204, 401));
            Route(1992, (151, 248), (157, 255), (171, 271), (183, 293), (194, 307));
        }
        return years;
    }

    private static int Boulevard(double x, double y, int lanes)
    {
        // Compact streetcar core through 1900, expanding organically with the 1920s bungalow & 1950s postwar waves.
        double km = new[]
        {
            Distance(x, y), 6 + Distance(x, y, 69, 157) * 2.2,
            10 + Distance(x, y, 116, 130) * 1.8, 16 + Distance(x, y, 94, 103) * 2.0,
            16 + Distance(x, y, 76, 159) * 1.8, 18 + Distance(x, y, 78, 109) * 2.0,
            24 + Distance(x, y, 181, 207) * 2.2, 28 + Distance(x, y, 44, 29) * 2.2
        }.Min();
        int baseYear = km switch
        {
            < 3.5 => 1870, < 5.2 => 1882, < 7.2 => 1894, < 10.5 => 1906, < 14.5 => 1914,
            < 20 => 1922, < 27 => 1930, < 35 => 1938,
            < 44 => 1946, < 54 => 1954, < 65 => 1962,
            < 74 => 1968, < 84 => 1976, _ => 1986
        };
        if (lanes <= 2 && baseYear < 1976) baseYear = Math.Min(1986, baseYear + 8);
        return baseYear;
    }

    private static IEnumerable<(InfrastructureLink Link, int Year)> RealisticFreightCorridors()
    {
        var results = new List<(InfrastructureLink, int)>();
        void Corridor(int year, params Point[] waypoints)
        {
            for (int w = 1; w < waypoints.Length; w++)
            {
                var (x0, y0) = waypoints[w - 1];
                var (x1, y1) = waypoints[w];
                int dx = x1 - x0, dy = y1 - y0;
                int steps = Math.Max(1, Math.Max(Math.Abs(dx), Math.Abs(dy)) / 4);
                int px = x0, py = y0;
                for (int i = 1; i <= steps; i++)
                {
                    int nx = x0 + (int)Math.Round(dx * i / (double)steps);
                    int ny = y0 + (int)Math.Round(dy * i / (double)steps);
                    if (nx == px && ny == py) continue;
                    results.Add((new InfrastructureLink(InfrastructureKind.Railway,
                        px * Half, py * Half, nx * Half, ny * Half, null, new(RailMode.FreightRail)), year));
                    (px, py) = (nx, ny);
                }
            }
        }
        // 1868: Alameda Corridor (Port of LA -> Wilmington/Compton/Watts -> Hobart Yard -> Union Station LA River junction)
        Corridor(1868, (138, 314), (152, 312), (170, 294), (186, 280), (200, 272), (209, 257));
        // 1876: Southern Pacific Transcontinental North — shares Antelope Valley Line through Soledad Canyon to Lancaster (363,153),
        // then continues north across Antelope Valley / Mojave / Tehachapi Pass to the top map border (400, 0).
        Corridor(1876, (363, 153), (396, 118), (428, 84), (414, 42), (400, 0));
        // 1882: UP Alhambra / Southern Pacific Sunset Route East (Hobart -> SGV -> Industry -> Ontario -> San Bernardino -> Banning Pass -> East border)
        Corridor(1882, (200, 272), (220, 280), (252, 304), (284, 336), (305, 370), (342, 404), (362, 413), (364, 430), (374, 446), (390, 490), (392, 512));
        // 1886: Santa Fe / BNSF Cajon Pass NE (San Bernardino -> Devore/Cajon Canyon -> Cajon Summit / I-15 Portal -> Victorville/NE border)
        Corridor(1886, (362, 413), (372, 369), (392, 350), (413, 334), (462, 326), (512, 318));
        return results;
    }

    private static ILookup<int, InfrastructureLink> Schedule(CityDocument native)
    {
        // Replace native straight-line freight placeholders with realistic valley/pass freight corridors.
        var links = native.Infrastructure.Links()
            .Where(l => !(l.Kind == InfrastructureKind.Railway && l.Rail?.Mode == RailMode.FreightRail))
            .ToList();
        var dates = Corridors(links.Where(l => l.Kind == InfrastructureKind.Highway), null);
        foreach (var mode in new[] { RailMode.CommuterRail, RailMode.LightRail })
            foreach (var (edge, year) in Corridors(links.Where(l => l.Rail?.Mode == mode), mode))
                dates.Add(edge, year);
        foreach (var (edge, year) in RealisticFreightCorridors())
        {
            links.Add(edge);
            dates[edge] = year;
        }
        return links.ToLookup(l => l.Kind switch
        {
            InfrastructureKind.SurfaceRoad => Boulevard((l.X0 + l.X1) / (2.0 * Block), (l.Y0 + l.Y1) / (2.0 * Block), l.Lanes?.Forward ?? 3),
            InfrastructureKind.Railway when l.Rail?.Mode == RailMode.Subway => 1994,
            InfrastructureKind.Railway or InfrastructureKind.Highway => dates[l],
            _ => -1
        });
    }

    private readonly ILookup<int, InfrastructureLink> rollout = Schedule(native);

    internal IEnumerable<(InfrastructureLink Link, int Year)> ScheduledLinks() =>
        rollout.SelectMany(group => group.Select(link => (link, group.Key)));

    internal List<(InfrastructureLink Link, int Year)> RadialLinks()
    {
        var list = new List<(InfrastructureLink, int)>();
        foreach (int year in new[] { 1940, 1950 })
        {
            var scratch = new CityDocument(native.Width, native.Height);
            OpenRadials(scratch, year);
            foreach (var link in scratch.Infrastructure.Links())
                list.Add((link, year));
        }
        return list;
    }

    internal void Open(CityDocument city, bool full, Action<string>? log = null, bool transitFirst = false,
        bool railPortals = true)
    {
        int year = city.Year;
        int highways = 0;
        static bool Metro(InfrastructureLink l) => l.Rail?.Mode is RailMode.LightRail or RailMode.Subway;
        var openings = rollout[year];
        if (transitFirst && year == 1950)
            openings = openings.Concat(rollout.SelectMany(group => group).Where(Metro));
        foreach (var l in openings)
        {
            if (transitFirst && (l.Kind == InfrastructureKind.Highway || (year != 1950 && Metro(l)))) continue;
            if (city.Infrastructure.AddEdge(l.Kind, l.X0, l.Y0, l.X1, l.Y1, l.Lanes, l.Rail)
                && l.Kind == InfrastructureKind.Highway) highways++;
        }
        if (transitFirst && year is 1940 or 1950) OpenRadials(city, year);
        if (highways > 0)
        {
            city.HighwayJunctions.Clear();
            city.HighwayJunctions.AddRange(native.HighwayJunctions);
            city.PruneHighways();
            log?.Invoke($"{year} highways +{highways}, junctions {city.HighwayJunctions.Count}");
        }

        void Gateway(string name, double weight)
        {
            int index = city.Gateways.FindIndex(g => g.Name == name);
            if (index >= 0) city.Gateways[index] = city.Gateways[index] with { CapacityWeight = weight };
            else city.Gateways.Add(native.Gateways.Single(g => g.Name == name) with { CapacityWeight = weight });
        }
        void Trunks(double north, double east, double cajon, double south)
        {
            Gateway("I-5 North Portal", north);
            Gateway("I-10 East Portal", east);
            Gateway("I-15 NE Portal", cajon);
            Gateway("I-5 South Portal", south);
        }
        void Depot(string name, int bx, int by)
        {
            if (!CityGateway.TrySnapDepot(city, bx * Block, by * Block, out int x, out int y))
                throw new InvalidDataException($"Missing rail at {name}");
            city.Gateways.Add(new(name, CityGatewayKind.RailDepot, x, y));
        }
        const string port = "Port of LA/Long Beach";
        switch (year)
        {
            case 1876:
                if (railPortals) Gateway("I-5 North Portal", 0.45);
                Depot("Hobart/Vernon", 100, 136);
                Depot("Palmdale", 169, 88);
                break;
            case 1886:
                if (railPortals) Trunks(0.45, 0.40, 0.45, 0.25);
                Depot("City of Industry", 126, 152);
                Depot("San Bernardino", 181, 207);
                break;
            case 1898 when full:
                Depot("Oxnard", 44, 29);
                break;
            case 1900:
                Gateway(port, 0.55);
                if (railPortals) Trunks(0.50, 0.45, 0.50, 0.30);
                break;
            case 1914:
                Gateway(port, 1.1);
                if (railPortals) Trunks(0.55, 0.55, 0.60, 0.35);
                break;
            case 1930:
                Trunks(0.65, 0.70, 0.75, 0.45);
                break;
            case 1940:
                Gateway(port, 1.8);
                if (full) city.Gateways.Add(new("Port Hueneme", CityGatewayKind.Seaport, 37 * Block, 32 * Block, 0.6));
                city.Gateways.Add(new("US-101 North Portal", CityGatewayKind.BorderPortal, 42 * Block + Half, 8 * Block + Half, 0.6));
                break;
            case 1948:
                Gateway(port, 2.4);
                Gateway("LAX Airport", 0.5);
                Gateway("Ontario Airport", 0.3);
                Trunks(0.80, 1.0, 0.90, 0.55);
                break;
            case 1952 when full:
                city.Gateways.Add(new("Palmdale Air Force Plant 42 / Edwards Base", CityGatewayKind.Airport,
                    169 * Block, 88 * Block, 0.8));
                break;
            case 1958:
                Gateway("LAX Airport", 1);
                Gateway("Ontario Airport", 0.5);
                Trunks(0.9, 1.2, 1.1, 0.6);
                break;
            case 1970:
                Gateway(port, 3);
                break;
        }
    }

    private void OpenRadials(CityDocument city, int year)
    {
        var slope = NuisanceModel.BlockSlopes(native.HalfBlockAltitudes);
        var land = native.Placements.Select(p => (X: p.X / Block, Y: p.Y / Block))
            .Where(p => native.IsLand(p.X, p.Y) && slope[p.Y * NuisanceModel.Side + p.X] < 160)
            .ToHashSet();
        (int X, int Y) center = (102, 128);
        if (!land.Contains(center)) return;

        for (int i = 0; i < 8; i++)
        {
            double dx = Math.Cos(i * Math.PI / 4), dy = Math.Sin(i * Math.PI / 4);
            var terminus = Route(center, 24, RailMode.Subway, year == 1940);
            if (year == 1950) Route(terminus, 68, RailMode.CommuterRail, true);

            // Find the closest reachable terminus in this spoke's sector. Replaying
            // the inner search in 1950 gives the same transfer even after city growth.
            (int X, int Y) Route((int X, int Y) start, int radius, RailMode mode, bool build)
            {
                var previous = new Dictionary<(int X, int Y), (int X, int Y)> { [start] = start };
                var lengths = new Dictionary<(int X, int Y), double> { [start] = 0 };
                var queue = new PriorityQueue<(int X, int Y), double>();
                queue.Enqueue(start, 0);
                var best = start;
                double bestDistance = double.PositiveInfinity;
                while (queue.TryDequeue(out var p, out double length))
                {
                    if (length > lengths[p]) continue;
                    double distance = Math.Pow(p.X - center.X - radius * dx, 2) + Math.Pow(p.Y - center.Y - radius * dy, 2);
                    if (distance < bestDistance) (best, bestDistance) = (p, distance);
                    for (int x = p.X - 1; x <= p.X + 1; x++)
                    for (int y = p.Y - 1; y <= p.Y + 1; y++)
                    {
                        double u = x - center.X, v = y - center.Y;
                        double r = Math.Sqrt(u * u + v * v);
                        // Allow up to 30 degrees of diversion around the coast and hills.
                        if (r > radius + 0.5 || (mode == RailMode.CommuterRail && r < 23.5) ||
                            u * dx + v * dy < r * Math.Cos(Math.PI / 6) || !land.Contains((x, y))) continue;
                        double next = length + (x == p.X || y == p.Y ? 1 : Math.Sqrt(2));
                        if (next >= lengths.GetValueOrDefault((x, y), double.PositiveInfinity)) continue;
                        lengths[(x, y)] = next;
                        previous[(x, y)] = p;
                        queue.Enqueue((x, y), next);
                    }
                }
                if (build)
                    for (var p = best; p != start; p = previous[p])
                    {
                        var from = previous[p];
                        city.Infrastructure.AddEdge(InfrastructureKind.Railway,
                            from.X * Block + Half, from.Y * Block + Half, p.X * Block + Half, p.Y * Block + Half,
                            rail: new RailSpec(mode));
                    }
                return best;
            }
        }
    }
}
