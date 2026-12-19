using System;
using System.Collections.Generic;
using System.Linq;

namespace Megablock.Sim;

public enum GatewayKind : byte
{
    Seaport = 0,
    Airport = 1,
    BorderPortal = 2,
}

public sealed record FreightGateway(
    string Name,
    GatewayKind Kind,
    int ZoneId,
    double CapacityWeight);

public sealed record FreightRailLink(
    int FromZone,
    int ToZone,
    double DistMeters,
    double SpeedKmh = 55.0);

public sealed record FreightParams(
    // Layer 1: Heavy freight (HGVs + Freight Rail) — calibrated to real DfT TRA0204 (~5% of veh-km, ~11-12% of PCE-km)
    double HeavyTrucksPerIndJobHr = 0.024,   // AM peak directional heavy truck-equivalents generated per industrial job
    double LandbridgeTrucksPerPortCapHr = 3200.0, // Direct Seaport <-> Border Portal transcontinental containers per 1.0 port weight
    double HeavyTauMin = 35.0,               // long regional hauls (ports/borders <-> warehouses/industry)
    double HeavyTruckTerminalMin = 10.0,     // truck gate / loading friction
    double HeavyTruckPce = 2.5,              // highway capacity equivalence per heavy truck
    // Freight rail diversion (only active when both origin & dest reach the freight rail network)
    double RailIntermodalTransferMin = 15.0, // crane + drayage transfer overhead (short <20 km trips stay on trucks!)
    double TruckCostPerKmMin = 0.75,         // road fuel/driver/wear generalized cost in equivalent minutes/km
    double RailCostPerKmMin = 0.16,          // rail economies of scale per km (~4.7x cheaper per km than trucking)
    double RailLogitBeta = 0.065,            // mode sensitivity between truck and intermodal freight rail
    double MaxDrayageKm = 18.0,              // realistic drayage catchment around intermodal rail yards
    // Layer 2: Light commercial vans & business/service vehicles — calibrated to DfT TRA0204 (~13-15% of veh-km)
    double LightVanPerCommResHr = 0.090,     // AM peak light commercial van trips per weighted commercial+resident unit
    double LightVanTauMin = 12.0,            // urban distribution & tradespeople (mostly arterials & local streets)
    double LightVanTerminalMin = 3.0,
    double LightVanPce = 1.2,
    // Layer 3: Airport passenger / business car trips
    double AirportTripsPerCapHr = 12000.0,   // AM peak directional car trips per 1.0 unit of major hub airport weight (e.g. LAX)
    double AirportTauMin = 26.0);

public sealed record FreightResult(
    double[] HeavyTruckVehOd,       // Z x Z raw heavy truck vehicles/hr (after rail diversion)
    double[] LightVanVehOd,         // Z x Z raw light commercial vans/hr
    double[] AirportCarVehOd,       // Z x Z airport passenger/business cars/hr
    double[] TotalFreightPceOd,     // Z x Z combined PCE/hr added to road UE solver
    double[] FreightAccess,         // per-zone normalized Industrial freight access index (median = 1.0)
    double[] AirportAccess,         // per-zone normalized Office/Business airport access index (median = 1.0)
    double TradeConnectivityScore,  // absolute regional freight+airport connectivity (for open-city wage/prosperity!)
    double HeavyTruckTrips,
    double HeavyRailTrips,
    double HeavyTruckVmtKm,
    double HeavyRailTkm,            // container-truck-equivalents km carried by freight rail
    double LightVanTrips,
    double LightVanVmtKm,
    double AirportCarTrips,
    double AirportCarVmtKm,
    double MeanHeavyRoadMin,
    double MeanVanMin)
{
    internal double[] MarketMinutes { get; init; } = [];
}

public static class FreightModel
{
    /// <summary>
    /// Computes all-pairs shortest freight-rail time & distance between zones with freight-rail terminals/yards.
    /// </summary>
    private static (double[] RailMin, double[] RailKm, int[] NearestYard, double[] DrayKm) BuildFreightRailMatrix(
        Zone[] zones,
        List<FreightRailLink> railLinks,
        double maxDrayageKm)
    {
        int z = zones.Length;
        var railMin = new double[z * z];
        var railKm = new double[z * z];
        Array.Fill(railMin, double.PositiveInfinity);
        Array.Fill(railKm, double.PositiveInfinity);

        var nearestYard = new int[z];
        var drayKm = new double[z];
        Array.Fill(nearestYard, -1);
        Array.Fill(drayKm, double.PositiveInfinity);

        if (railLinks.Count == 0)
            return (railMin, railKm, nearestYard, drayKm);

        var adj = new List<(int To, double Min, double Km)>[z];
        for (int i = 0; i < z; i++) adj[i] = new();
        var hasYard = new bool[z];
        foreach (var l in railLinks)
        {
            if (l.FromZone < 0 || l.FromZone >= z || l.ToZone < 0 || l.ToZone >= z || l.FromZone == l.ToZone) continue;
            double km = l.DistMeters / 1000.0;
            double min = km * 60.0 / Math.Max(10.0, l.SpeedKmh);
            adj[l.FromZone].Add((l.ToZone, min, km));
            adj[l.ToZone].Add((l.FromZone, min, km));
            hasYard[l.FromZone] = true;
            hasYard[l.ToZone] = true;
        }

        // Dijkstra from each rail yard zone
        var yards = Enumerable.Range(0, z).Where(i => hasYard[i]).ToArray();
        foreach (int src in yards)
        {
            var distT = new double[z];
            var distD = new double[z];
            Array.Fill(distT, double.PositiveInfinity);
            Array.Fill(distD, double.PositiveInfinity);
            distT[src] = 0;
            distD[src] = 0;
            var pq = new PriorityQueue<int, double>();
            pq.Enqueue(src, 0);
            while (pq.TryDequeue(out int u, out double d))
            {
                if (d > distT[u]) continue;
                foreach (var (v, dt, dk) in adj[u])
                {
                    double nt = d + dt;
                    if (nt < distT[v])
                    {
                        distT[v] = nt;
                        distD[v] = distD[u] + dk;
                        pq.Enqueue(v, nt);
                    }
                }
            }
            int row = src * z;
            for (int dst = 0; dst < z; dst++)
            {
                railMin[row + dst] = distT[dst];
                railKm[row + dst] = distD[dst];
            }
        }

        // Map every zone to its nearest intermodal rail yard within maxDrayageKm (Euclidean x 1.24)
        for (int i = 0; i < z; i++)
        {
            if (hasYard[i]) { nearestYard[i] = i; drayKm[i] = 0; continue; }
            double best = maxDrayageKm;
            int bestY = -1;
            double xi = zones[i].CenterXCells, yi = zones[i].CenterYCells;
            foreach (int y in yards)
            {
                double dx = (zones[y].CenterXCells - xi) * 3.0 / 1000.0;
                double dy = (zones[y].CenterYCells - yi) * 3.0 / 1000.0;
                double km = Math.Sqrt(dx * dx + dy * dy) * 1.24;
                if (km < best) { best = km; bestY = y; }
            }
            nearestYard[i] = bestY;
            drayKm[i] = best;
        }

        return (railMin, railKm, nearestYard, drayKm);
    }

    public static FreightResult Solve(
        UnifiedGraph graph,
        Zone[] zones,
        double[] rawRoadTimeSec,
        double[] rawRoadDistMeters,
        double surfaceSpeedKmh,
        List<FreightGateway> gateways,
        List<FreightRailLink> freightRailLinks,
        FreightParams fp)
    {
        int z = zones.Length;
        var ind = new double[z];
        var off = new double[z];
        var comm = new double[z];
        for (int i = 0; i < z; i++)
        {
            foreach (int bi in zones[i].MemberBlocks)
            {
                ind[i] += graph.Blocks[bi].Industrial;
                off[i] += graph.Blocks[bi].Office;
                comm[i] += graph.Blocks[bi].Commercial + 0.5 * graph.Blocks[bi].Services;
            }
        }
        return SolveDynamic(zones, ind, off, comm, rawRoadTimeSec, rawRoadDistMeters, surfaceSpeedKmh, gateways, freightRailLinks, fp);
    }

    public static FreightResult SolveDynamic(
        Zone[] zones,
        double[] ind,
        double[] off,
        double[] comm,
        double[] rawRoadTimeSec,
        double[] rawRoadDistMeters,
        double surfaceSpeedKmh,
        List<FreightGateway> gateways,
        List<FreightRailLink> freightRailLinks,
        FreightParams fp)
    {
        int z = zones.Length;

        var (railMin, railKm, nearestYard, drayKm) = BuildFreightRailMatrix(zones, freightRailLinks, fp.MaxDrayageKm);

        var heavyTruckOd = new double[z * z];
        var lightVanOd = new double[z * z];
        var airportCarOd = new double[z * z];
        var totalPceOd = new double[z * z];

        double heavyTruckTrips = 0, heavyRailTrips = 0, heavyTruckVmt = 0, heavyRailTkm = 0, heavyRoadTimeSum = 0;
        double lightVanTrips = 0, lightVanVmt = 0, lightVanTimeSum = 0;
        double airportTrips = 0, airportVmt = 0;

        // =========================================================================
        // LAYER 1: HEAVY FREIGHT (Gateways <-> Industrial + Inter-Industrial Supply)
        // =========================================================================
        // Build freight gateway attraction weights per zone (Seaports & Border Portals + 35% of Airports for air cargo)
        var gwWeight = new double[z];
        foreach (var gw in gateways)
        {
            if (gw.ZoneId < 0 || gw.ZoneId >= z || gw.CapacityWeight <= 0) continue;
            double w = gw.Kind switch
            {
                GatewayKind.Seaport => gw.CapacityWeight * 1.0,
                GatewayKind.BorderPortal => gw.CapacityWeight * 0.70,
                GatewayKind.Airport => gw.CapacityWeight * 0.25,
                _ => gw.CapacityWeight,
            };
            gwWeight[gw.ZoneId] += w;
        }
        double totGw = gwWeight.Sum();
        double totInd = Math.Max(1.0, ind.Sum());
        // Combine external gateways (70% of heavy freight) + regional industrial supply-chain hubs (30%)
        var heavyAttr = new double[z];
        for (int k = 0; k < z; k++)
            heavyAttr[k] = (totGw > 0 ? 0.70 * (gwWeight[k] / totGw) : 0.0) + 0.30 * (ind[k] / totInd);

        var freightAccessRaw = new double[z];
        double invHeavyTau = 1.0 / fp.HeavyTauMin;
        var activeHeavyDest = Enumerable.Range(0, z).Where(k => heavyAttr[k] > 0).ToArray();

        // Helper: compute truck cost, rail cost, rail share, and effective composite time between two zones
        (double TruckMin, double RoadKm, double RailShare, double EffMin, double RailDistKm) PairFreight(int o, int d)
        {
            double roadSec = o == d ? (zones[o].IntraDistanceMeters * 3.6 / surfaceSpeedKmh) : rawRoadTimeSec[o * z + d];
            bool railOnly = !double.IsFinite(roadSec);
            int yo = nearestYard[o], yd = nearestYard[d];
            // A rail-only crossing still needs a reachable truck leg at either end.
            if (railOnly && (yo < 0 || yd < 0 || yo == yd || !double.IsFinite(railMin[yo * z + yd]) ||
                (yo != o && !double.IsFinite(rawRoadTimeSec[o * z + yo])) ||
                (yd != d && !double.IsFinite(rawRoadTimeSec[yd * z + d]))))
                return (double.PositiveInfinity, 0, 0, double.PositiveInfinity, 0);
            double roadKm = (o == d ? zones[o].IntraDistanceMeters : rawRoadDistMeters[o * z + d]) / 1000.0;
            double truckMin = roadSec / 60.0 + fp.HeavyTruckTerminalMin;
            double cTruck = truckMin + fp.TruckCostPerKmMin * roadKm;

            double railShare = 0.0;
            double effCost = cTruck;
            double rDistKm = 0.0;

            if (yo >= 0 && yd >= 0 && yo != yd)
            {
                double rm = railMin[yo * z + yd];
                if (double.IsFinite(rm))
                {
                    rDistKm = railKm[yo * z + yd];
                    double drayTotalKm = drayKm[o] + drayKm[d];
                    double drayMin = drayTotalKm * 60.0 / 32.0;
                    double cRail = rm + fp.RailIntermodalTransferMin + drayMin
                                 + fp.RailCostPerKmMin * rDistKm + fp.TruckCostPerKmMin * drayTotalKm;
                    if (railOnly) return (0, 0, 1, cRail / (1 + fp.TruckCostPerKmMin * 0.65), rDistKm);
                    double diff = Math.Clamp(fp.RailLogitBeta * (cRail - cTruck), -20.0, 20.0);
                    railShare = 1.0 / (1.0 + Math.Exp(diff));
                    // Log-sum composite cost (rail lowers effective shipping cost for industries!)
                    effCost = Math.Min(cTruck, cRail) - Math.Log(1.0 + Math.Exp(-Math.Abs(diff))) / fp.RailLogitBeta;
                }
            }
            // Convert composite cost back to equivalent minutes scale for gravity decay
            double effMin = Math.Max(5.0, effCost / (1.0 + fp.TruckCostPerKmMin * 0.65));
            return (truckMin, roadKm, railShare, effMin, rDistKm);
        }

        // Parallelize per origin zone i into row-isolated asymmetric array, then symmetrize deterministically (zero locks!)
        var asymHeavy = new double[z * z];
        var drayAsym = new double[z * z];
        var rowTrkTrips = new double[z];
        var rowRailTrips = new double[z];
        var rowTrkVmt = new double[z];
        var rowRailTkm = new double[z];
        var rowTrkTime = new double[z];

        System.Threading.Tasks.Parallel.For(0, z, i =>
        {
            double gen = ind[i] * fp.HeavyTrucksPerIndJobHr;
            double phi = 0;
            foreach (int g in activeHeavyDest)
            {
                var (_, _, _, effMin, _) = PairFreight(i, g);
                if (!double.IsFinite(effMin)) continue;
                phi += heavyAttr[g] * Math.Exp(-effMin * invHeavyTau);
            }
            freightAccessRaw[i] = phi;
            if (gen <= 0 || phi <= 0) return;

            double rTrkT = 0, rRailT = 0, rTrkV = 0, rRailK = 0, rTime = 0;
            int row = i * z;
            int yi = nearestYard[i];
            foreach (int g in activeHeavyDest)
            {
                var (truckMin, roadKm, railShare, effMin, rDistKm) = PairFreight(i, g);
                if (!double.IsFinite(effMin)) continue;
                double w = heavyAttr[g] * Math.Exp(-effMin * invHeavyTau) / phi;
                double totalDir = gen * w;
                double railDir = totalDir * railShare;
                double truckDir = totalDir - railDir;

                asymHeavy[row + g] += truckDir;
                if (railDir > 0)
                {
                    if (yi >= 0 && yi != i)
                    {
                        drayAsym[row + yi] += railDir;
                        rTrkV += railDir * drayKm[i];
                    }
                    int yg = nearestYard[g];
                    if (yg >= 0 && yg != g)
                    {
                        drayAsym[row + g] += 0; // handled via dest dray below
                        rTrkV += railDir * drayKm[g];
                    }
                    rRailT += railDir;
                    rRailK += railDir * rDistKm;
                }

                rTrkT += truckDir;
                rTrkV += truckDir * roadKm;
                rTime += truckDir * truckMin;
            }
            rowTrkTrips[i] = rTrkT;
            rowRailTrips[i] = rRailT;
            rowTrkVmt[i] = rTrkV;
            rowRailTkm[i] = rRailK;
            rowTrkTime[i] = rTime;
        });

        for (int i = 0; i < z; i++)
        {
            heavyTruckTrips += rowTrkTrips[i];
            heavyRailTrips += rowRailTrips[i];
            heavyTruckVmt += rowTrkVmt[i];
            heavyRailTkm += rowRailTkm[i];
            heavyRoadTimeSum += rowTrkTime[i];
            int row = i * z;
            for (int g = 0; g < z; g++)
            {
                double v = asymHeavy[row + g] + drayAsym[row + g];
                if (v <= 0) continue;
                heavyTruckOd[row + g] += 0.5 * v;
                heavyTruckOd[g * z + i] += 0.5 * v;
            }
        }

        // Direct Seaport <-> External Border Portal "Landbridge" Container Freight (e.g. LA/LB Port -> Cajon/Banning -> US!)
        var seaports = gateways.Where(g => g.Kind == GatewayKind.Seaport && g.ZoneId >= 0 && g.ZoneId < z && g.CapacityWeight > 0).ToList();
        var portals = gateways.Where(g => g.Kind == GatewayKind.BorderPortal && g.ZoneId >= 0 && g.ZoneId < z && g.CapacityWeight > 0).ToList();
        if (seaports.Count > 0 && portals.Count > 0)
        {
            double totPortalW = portals.Sum(p => p.CapacityWeight);
            foreach (var spGw in seaports)
            {
                double lbTotal = spGw.CapacityWeight * fp.LandbridgeTrucksPerPortCapHr;
                foreach (var bp in portals)
                {
                    double dirFlow = lbTotal * (bp.CapacityWeight / totPortalW);
                    var (truckMin, roadKm, railShare, _, rDistKm) = PairFreight(spGw.ZoneId, bp.ZoneId);
                    if (!double.IsFinite(truckMin)) continue;
                    double railDir = dirFlow * railShare;
                    double truckDir = dirFlow - railDir;

                    heavyTruckOd[spGw.ZoneId * z + bp.ZoneId] += 0.5 * truckDir;
                    heavyTruckOd[bp.ZoneId * z + spGw.ZoneId] += 0.5 * truckDir;
                    heavyTruckTrips += truckDir;
                    heavyTruckVmt += truckDir * roadKm;
                    heavyRoadTimeSum += truckDir * truckMin;
                    if (railDir > 0)
                    {
                        heavyRailTrips += railDir;
                        heavyRailTkm += railDir * rDistKm;
                    }
                }
            }
        }

        // =========================================================================
        // LAYER 2: LIGHT COMMERCIAL VANS & URBAN DELIVERY (Ind/Comm -> Comm/Res)
        // =========================================================================
        var vanDest = new double[z];
        for (int i = 0; i < z; i++)
            vanDest[i] = comm[i] + 0.45 * off[i] + 0.25 * zones[i].Residents;
        var activeVanDest = Enumerable.Range(0, z).Where(d => vanDest[d] > 0).ToArray();
        double invVanTau = 1.0 / fp.LightVanTauMin;
        var rowVanTrips = new double[z];
        var rowVanVmt = new double[z];
        var rowVanTime = new double[z];

        System.Threading.Tasks.Parallel.For(0, z, o =>
        {
            double gen = (0.45 * comm[o] + 0.35 * ind[o] + 0.12 * zones[o].Residents) * fp.LightVanPerCommResHr;
            if (gen <= 0) return;
            double intraSec = zones[o].IntraDistanceMeters * 3.6 / surfaceSpeedKmh;
            double phi = 0;
            int row = o * z;
            foreach (int d in activeVanDest)
            {
                double rSec = o == d ? intraSec : rawRoadTimeSec[row + d];
                if (!double.IsFinite(rSec)) continue;
                double tMin = rSec / 60.0 + fp.LightVanTerminalMin;
                phi += vanDest[d] * Math.Exp(-tMin * invVanTau);
            }
            if (phi <= 0) return;
            double rT = 0, rV = 0, rM = 0;
            foreach (int d in activeVanDest)
            {
                double rSec = o == d ? intraSec : rawRoadTimeSec[row + d];
                if (!double.IsFinite(rSec)) continue;
                double tMin = rSec / 60.0 + fp.LightVanTerminalMin;
                double dKm = (o == d ? zones[o].IntraDistanceMeters : rawRoadDistMeters[row + d]) / 1000.0;
                double trips = gen * (vanDest[d] * Math.Exp(-tMin * invVanTau) / phi);
                lightVanOd[row + d] = trips;
                rT += trips;
                rV += trips * dKm;
                rM += trips * tMin;
            }
            rowVanTrips[o] = rT;
            rowVanVmt[o] = rV;
            rowVanTime[o] = rM;
        });
        for (int o = 0; o < z; o++)
        {
            lightVanTrips += rowVanTrips[o];
            lightVanVmt += rowVanVmt[o];
            lightVanTimeSum += rowVanTime[o];
        }

        // =========================================================================
        // LAYER 3: AIRPORT PASSENGER & BUSINESS CAR ACCESS
        // =========================================================================
        var airports = gateways.Where(g => g.Kind == GatewayKind.Airport && g.ZoneId >= 0 && g.ZoneId < z && g.CapacityWeight > 0).ToList();
        var airAccessRaw = new double[z];
        double invAirTau = 1.0 / fp.AirportTauMin;
        if (airports.Count > 0)
        {
            for (int i = 0; i < z; i++)
            {
                double acc = 0;
                foreach (var ap in airports)
                {
                    double rSec = i == ap.ZoneId ? (zones[i].IntraDistanceMeters * 3.6 / surfaceSpeedKmh) : rawRoadTimeSec[i * z + ap.ZoneId];
                    if (double.IsFinite(rSec)) acc += ap.CapacityWeight * Math.Exp(-(rSec / 60.0 + 5.0) * invAirTau);
                }
                airAccessRaw[i] = acc;
            }
            foreach (var ap in airports)
            {
                double totGen = ap.CapacityWeight * fp.AirportTripsPerCapHr;
                double phi = 0;
                for (int i = 0; i < z; i++)
                {
                    double popW = 0.55 * off[i] + 0.25 * comm[i] + 0.15 * zones[i].Residents;
                    if (popW <= 0) continue;
                    double rSec = i == ap.ZoneId ? (zones[i].IntraDistanceMeters * 3.6 / surfaceSpeedKmh) : rawRoadTimeSec[i * z + ap.ZoneId];
                    if (double.IsFinite(rSec)) phi += popW * Math.Exp(-(rSec / 60.0 + 5.0) * invAirTau);
                }
                if (phi <= 0) continue;
                for (int i = 0; i < z; i++)
                {
                    double popW = 0.55 * off[i] + 0.25 * comm[i] + 0.15 * zones[i].Residents;
                    if (popW <= 0) continue;
                    double rSec = i == ap.ZoneId ? (zones[i].IntraDistanceMeters * 3.6 / surfaceSpeedKmh) : rawRoadTimeSec[i * z + ap.ZoneId];
                    if (!double.IsFinite(rSec)) continue;
                    double trips = totGen * (popW * Math.Exp(-(rSec / 60.0 + 5.0) * invAirTau) / phi);
                    double dKm = (i == ap.ZoneId ? zones[i].IntraDistanceMeters : rawRoadDistMeters[i * z + ap.ZoneId]) / 1000.0;
                    airportCarOd[i * z + ap.ZoneId] += 0.5 * trips;
                    airportCarOd[ap.ZoneId * z + i] += 0.5 * trips;
                    airportTrips += trips;
                    airportVmt += trips * dKm;
                }
            }
        }

        // Combine all commercial + freight PCE onto road matrix
        for (int k = 0; k < z * z; k++)
            totalPceOd[k] = heavyTruckOd[k] * fp.HeavyTruckPce + lightVanOd[k] * fp.LightVanPce + airportCarOd[k];

        // Normalize FreightAccess & AirportAccess so median = 1.0
        static double[] NormalizeMedian(double[] raw)
        {
            var pos = raw.Where(v => v > 0).OrderBy(v => v).ToArray();
            double med = pos.Length > 0 ? pos[pos.Length / 2] : 1.0;
            var res = new double[raw.Length];
            for (int i = 0; i < raw.Length; i++) res[i] = med > 0 ? raw[i] / med : 1.0;
            return res;
        }

        // Absolute regional TradeConnectivityScore: responds directly to gateway capacity (Port + Airport + Portals) & rail speed!
        double gwScale = Math.Max(0.1, totGw);
        double indWeightSum = Math.Max(1.0, ind.Sum());
        double meanRawFreight = Enumerable.Range(0, z).Sum(i => freightAccessRaw[i] * ind[i]) / indWeightSum * gwScale;
        double offWeightSum = Math.Max(1.0, off.Sum());
        double meanRawAir = Enumerable.Range(0, z).Sum(i => airAccessRaw[i] * off[i]) / offWeightSum;
        double tradeConnectivity = Math.Max(0.05, meanRawFreight + 0.65 * meanRawAir);

        // Use the largest employment centre as the common market for collection costs.
        int market = z == 0 ? -1 : Enumerable.Range(0, z).MaxBy(i => zones[i].Jobs);
        var marketMinutes = new double[z];
        for (int i = 0; i < z; i++) marketMinutes[i] = PairFreight(i, market).EffMin;
        return new FreightResult(
            heavyTruckOd,
            lightVanOd,
            airportCarOd,
            totalPceOd,
            NormalizeMedian(freightAccessRaw),
            NormalizeMedian(airAccessRaw),
            tradeConnectivity,
            heavyTruckTrips,
            heavyRailTrips,
            heavyTruckVmt,
            heavyRailTkm,
            lightVanTrips,
            lightVanVmt,
            airportTrips,
            airportVmt,
            heavyTruckTrips > 0 ? heavyRoadTimeSum / heavyTruckTrips : 0,
            lightVanTrips > 0 ? lightVanTimeSum / lightVanTrips : 0) { MarketMinutes = marketMinutes };
    }
}
