"""Compile Greater NYC 2019 Census LODES8, ACS 2019 PUMS, TIGER PUMAs, and OSM roads/rail onto the locked 256x256 rotated grid."""
import csv
import gzip
import json
import math
import re
import struct
import zipfile
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
IN_DIR = ROOT / ".godot" / "nyc-inputs"
OUT_DIR = Path(__file__).resolve().parent / "out" / "nyc"

STATES = [("ny", "36"), ("nj", "34"), ("ct", "09")]


def load_grid():
    g = json.load(open(OUT_DIR / "nyc_grid.json"))
    clat, clon = g["centerLat"], g["centerLon"]
    theta = math.radians(g["rotationDeg"])
    lat_scale = 111050.0
    lon_scale = 111320.0 * math.cos(math.radians(clat))
    cx_e, cx_n = math.cos(theta), -math.sin(theta)
    ry_e, ry_n = -math.sin(theta), -math.cos(theta)
    bm = g["blockMeters"]

    def to_block(lat: float, lon: float) -> tuple[float, float]:
        e = (lon - clon) * lon_scale
        n = (lat - clat) * lat_scale
        col = 128.0 + (e * cx_e + n * cx_n) / bm
        row = 128.0 + (e * ry_e + n * ry_n) / bm
        return col, row

    return g, to_block


def read_dbf(data: bytes) -> list[dict]:
    num_rec, hdr_len, rec_len = struct.unpack_from("<IHH", data, 4)
    fields = []
    pos = 32
    while pos < hdr_len - 1 and data[pos] != 0x0D:
        name = data[pos : pos + 11].split(b"\x00", 1)[0].decode("latin1")
        flen = data[pos + 16]
        fields.append((name, flen))
        pos += 32
    recs = []
    pos = hdr_len
    for _ in range(num_rec):
        row = {}
        cur = pos + 1  # skip deletion flag
        for fname, flen in fields:
            row[fname] = data[cur : cur + flen].decode("latin1").strip()
            cur += flen
        recs.append(row)
        pos += rec_len
    return recs


def read_shp_polygons(shp_bytes: bytes) -> list[tuple[tuple[float, float, float, float], list[list[tuple[float, float]]]]]:
    shapes = []
    pos = 100
    nbytes = len(shp_bytes)
    while pos + 8 <= nbytes:
        _, content_words = struct.unpack_from(">II", shp_bytes, pos)
        pos += 8
        end = pos + content_words * 2
        stype = struct.unpack_from("<I", shp_bytes, pos)[0]
        if stype == 5:  # Polygon
            xmin, ymin, xmax, ymax = struct.unpack_from("<4d", shp_bytes, pos + 4)
            nparts, npts = struct.unpack_from("<II", shp_bytes, pos + 36)
            parts = list(struct.unpack_from(f"<{nparts}I", shp_bytes, pos + 44))
            parts.append(npts)
            pt_off = pos + 44 + 4 * nparts
            rings = []
            for p in range(nparts):
                ring = []
                for idx in range(parts[p], parts[p + 1]):
                    x, y = struct.unpack_from("<2d", shp_bytes, pt_off + idx * 16)
                    ring.append((x, y))
                rings.append(ring)
            shapes.append(((xmin, ymin, xmax, ymax), rings))
        else:
            shapes.append(((0, 0, 0, 0), []))
        pos = end
    return shapes


def point_in_ring(x: float, y: float, ring: list[tuple[float, float]]) -> bool:
    inside = False
    n = len(ring)
    j = n - 1
    for i in range(n):
        xi, yi = ring[i]
        xj, yj = ring[j]
        if ((yi > y) != (yj > y)) and (x < (xj - xi) * (y - yi) / (yj - yi + 1e-18) + xi):
            inside = not inside
        j = i
    return inside


def point_in_poly(x: float, y: float, rings: list[list[tuple[float, float]]]) -> bool:
    # Even-odd rule across outer rings & holes handles multipolygons and holes cleanly!
    inside = False
    for ring in rings:
        if point_in_ring(x, y, ring):
            inside = not inside
    return inside


def load_pumas(to_block):
    """Load all NY/NJ/CT 2019 PUMAs that intersect our 256x256 NYC grid."""
    pumas = []
    for st, fips in STATES:
        zpath = IN_DIR / f"tl_2019_{fips}_puma10.zip"
        with zipfile.ZipFile(zpath) as zf:
            shp_name = next(n for n in zf.namelist() if n.endswith(".shp"))
            dbf_name = next(n for n in zf.namelist() if n.endswith(".dbf"))
            shapes = read_shp_polygons(zf.read(shp_name))
            attrs = read_dbf(zf.read(dbf_name))
        for (bbox, rings), attr in zip(shapes, attrs):
            if not rings:
                continue
            xmin, ymin, xmax, ymax = bbox
            # Quick check if any bbox corner or centroid lies inside/near [0..256)
            test_pts = [(ymin, xmin), (ymin, xmax), (ymax, xmin), (ymax, xmax), (0.5 * (ymin + ymax), 0.5 * (xmin + xmax))]
            cs = [to_block(la, lo)[0] for la, lo in test_pts]
            rs = [to_block(la, lo)[1] for la, lo in test_pts]
            if max(cs) < -2 or min(cs) > 258 or max(rs) < -2 or min(rs) > 258:
                continue
            pid = f"{fips}_{attr['PUMACE10'].zfill(5)}"
            pname = attr.get("NAMELSAD10", pid)
            pumas.append((pid, pname, bbox, rings))
    print(f"Loaded {len(pumas)} NY/NJ/CT PUMAs overlapping the NYC grid.", flush=True)
    return pumas


def assign_region(pid: str, pname: str) -> str:
    n = pname.lower()
    if pid.startswith("36_"):
        if "manhattan" in n or "new york county" in n or "nyc-manhattan" in n:
            return "Manhattan"
        if "brooklyn" in n or "kings county" in n:
            return "Brooklyn"
        if "queens" in n:
            return "Queens"
        if "bronx" in n:
            return "Bronx"
        if "staten island" in n or "richmond" in n:
            return "Staten Island"
        if any(k in n for k in ("nassau", "suffolk", "hempstead", "oyster bay", "babylon", "islip", "huntington", "smithtown", "brookhaven", "riverhead")):
            return "Long Island"
        return "North Suburbs NY"
    if pid.startswith("34_"):
        if any(k in n for k in ("hudson", "essex", "bergen", "union", "passaic", "newark", "jersey city", "paterson", "elizabeth")):
            return "Inner NJ"
        return "Outer NJ"
    return "SW Connecticut"


def weighted_median(pairs: list[tuple[float, float]]) -> float:
    if not pairs:
        return 0.0
    pairs.sort(key=lambda x: x[0])
    half = sum(w for _, w in pairs) * 0.5
    acc = 0.0
    for v, w in pairs:
        acc += w
        if acc >= half:
            return v
    return pairs[-1][0]


def parse_acs_pums(active_pumas: dict[str, str]):
    """Extract real 2019 ACS PUMS housing, car ownership, rents, values, household size, and 6-mode commutes."""
    print("\n=== Extracting Real 2019 ACS PUMS Ground Truth (NY + NJ + CT) ===", flush=True)
    h_stats = {
        pid: {
            "occ": 0.0,
            "vac": 0.0,
            "people": 0.0,
            "rooms": 0.0,
            "car_hh": 0.0,
            "veh_sum": 0.0,
            "mf_hh": 0.0,
            "rent_rm": [],
            "val_rm": [],
            "inc": [],
        }
        for pid in active_pumas
    }

    for st, fips in STATES:
        zpath = IN_DIR / f"csv_h{st}.zip"
        with zipfile.ZipFile(zpath) as zf:
            csv_name = next(n for n in zf.namelist() if n.endswith(".csv"))
            with zf.open(csv_name) as f:
                reader = csv.DictReader(line.decode("utf-8", errors="ignore") for line in f)
                for r in reader:
                    pid = f"{fips}_{r['PUMA'].strip().zfill(5)}"
                    if pid not in h_stats:
                        continue
                    w = float(r["WGTP"] or 0)
                    if w <= 0:
                        continue
                    s = h_stats[pid]
                    vacs = r.get("VACS", "").strip()
                    np_val = float(r.get("NP", "0") or 0)
                    if vacs != "" or np_val <= 0:
                        s["vac"] += w
                        continue
                    # Occupied housing unit
                    s["occ"] += w
                    s["people"] += w * np_val
                    rmsp = float(r.get("RMSP", "0") or 0)
                    if rmsp > 0:
                        s["rooms"] += w * rmsp
                    veh = r.get("VEH", "").strip()
                    if veh != "":
                        vi = int(veh)
                        if vi > 0:
                            s["car_hh"] += w
                        s["veh_sum"] += w * vi
                    bld = r.get("BLD", "").strip()
                    if bld.isdigit() and int(bld) >= 4:  # 2+ unit multifamily
                        s["mf_hh"] += w
                    rntp = r.get("RNTP", "").strip()
                    if rntp != "" and float(rntp) > 0 and rmsp > 0:
                        s["rent_rm"].append((float(rntp) / rmsp, w))
                    valp = r.get("VALP", "").strip()
                    if valp != "" and float(valp) > 0 and rmsp > 0:
                        s["val_rm"].append((float(valp) / rmsp, w))
                    hincp = r.get("HINCP", "").strip()
                    if hincp != "" and float(hincp) > 0:
                        s["inc"].append((float(hincp), w))

    # Person file: real 2019 non-WFH commute mode shares & times!
    # JWTRNS 2019 codes: 1=Car, 2=Bus, 3=Subway/Elevated, 4=Long-distance/CommuterRail, 5=LightRail/Streetcar, 6=Ferry, 7=Taxi, 8=Motorcycle, 9=Bike, 10=Walk, 11=WFH, 12=Other
    mode_map = {
        1: "Car",
        8: "Car",
        2: "Bus",
        3: "UrbanRail",
        5: "UrbanRail",
        4: "CommuterRail",
        9: "Bike",
        10: "Walk",
    }
    mode_times = defaultdict(list)
    mode_wsum = defaultdict(float)
    mode_tsum = defaultdict(float)
    nyc5_mode_w = defaultdict(float)
    manh_mode_w = defaultdict(float)
    tot_workers = 0.0
    tot_wmin = 0.0
    all_times = []

    for st, fips in STATES:
        zpath = IN_DIR / f"csv_p{st}.zip"
        with zipfile.ZipFile(zpath) as zf:
            csv_name = next(n for n in zf.namelist() if n.endswith(".csv"))
            with zf.open(csv_name) as f:
                reader = csv.DictReader(line.decode("utf-8", errors="ignore") for line in f)
                for r in reader:
                    pid = f"{fips}_{r['PUMA'].strip().zfill(5)}"
                    if pid not in active_pumas:
                        continue
                    jw = r.get("JWTRNS", "").strip()
                    jm = r.get("JWMNP", "").strip()
                    if not jw.isdigit() or not jm.isdigit():
                        continue
                    code = int(jw)
                    if code == 11:
                        continue  # exclude WFH
                    mins = float(jm)
                    w = float(r["PWGTP"] or 0)
                    if w <= 0 or mins <= 0:
                        continue
                    tot_workers += w
                    tot_wmin += w * mins
                    all_times.append((mins, w))
                    mname = mode_map.get(code)
                    if mname:
                        mode_wsum[mname] += w
                        mode_tsum[mname] += w * mins
                        mode_times[mname].append((mins, w))
                        reg = assign_region(pid, active_pumas[pid])
                        if reg in ("Manhattan", "Brooklyn", "Queens", "Bronx", "Staten Island"):
                            nyc5_mode_w[mname] += w
                        if reg == "Manhattan":
                            manh_mode_w[mname] += w

    # Write PUMA truth CSV
    puma_csv = OUT_DIR / "nyc_puma_truth.csv"
    with open(puma_csv, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["puma", "region", "name", "occ_units", "residents", "car_own_share", "avg_veh", "med_rent_per_room", "med_val_per_room", "med_inc", "people_per_unit", "rooms_per_person", "mf_share"])
        for pid, pname in sorted(active_pumas.items()):
            s = h_stats[pid]
            if s["occ"] <= 0:
                continue
            ppu = s["people"] / s["occ"]
            rpp = s["rooms"] / max(1.0, s["people"])
            w.writerow([
                pid,
                assign_region(pid, pname),
                pname,
                round(s["occ"]),
                round(s["people"]),
                round(s["car_hh"] / s["occ"], 4),
                round(s["veh_sum"] / s["occ"], 2),
                round(weighted_median(s["rent_rm"]), 1),
                round(weighted_median(s["val_rm"]), 0),
                round(weighted_median(s["inc"]), 0),
                round(ppu, 2),
                round(rpp, 2),
                round(s["mf_hh"] / s["occ"], 3),
            ])

    # Summary JSON & console readout
    tot_occ = sum(s["occ"] for s in h_stats.values())
    tot_pop = sum(s["people"] for s in h_stats.values())
    tot_car_hh = sum(s["car_hh"] for s in h_stats.values())
    nyc5_occ = sum(h_stats[p]["occ"] for p in active_pumas if assign_region(p, active_pumas[p]) in ("Manhattan", "Brooklyn", "Queens", "Bronx", "Staten Island"))
    nyc5_car = sum(h_stats[p]["car_hh"] for p in active_pumas if assign_region(p, active_pumas[p]) in ("Manhattan", "Brooklyn", "Queens", "Bronx", "Staten Island"))
    manh_occ = sum(h_stats[p]["occ"] for p in active_pumas if assign_region(p, active_pumas[p]) == "Manhattan")
    manh_car = sum(h_stats[p]["car_hh"] for p in active_pumas if assign_region(p, active_pumas[p]) == "Manhattan")

    u15 = sum(w for t, w in all_times if t < 15) / max(1.0, tot_workers)
    o45 = sum(w for t, w in all_times if t > 45) / max(1.0, tot_workers)
    o60 = sum(w for t, w in all_times if t > 60) / max(1.0, tot_workers)
    m6_tot = sum(mode_wsum.values())

    acs_summary = {
        "pumas": len(active_pumas),
        "occupiedHomes": round(tot_occ),
        "residents": round(tot_pop),
        "peoplePerUnit": round(tot_pop / max(1.0, tot_occ), 2),
        "carOwnMetroPct": round(100.0 * tot_car_hh / max(1.0, tot_occ), 2),
        "carOwnNyc5Pct": round(100.0 * nyc5_car / max(1.0, nyc5_occ), 2),
        "carOwnManhattanPct": round(100.0 * manh_car / max(1.0, manh_occ), 2),
        "meanCommuteMin": round(tot_wmin / max(1.0, tot_workers), 2),
        "medianCommuteMin": round(weighted_median(all_times), 1),
        "under15Pct": round(100.0 * u15, 1),
        "over45Pct": round(100.0 * o45, 1),
        "over60Pct": round(100.0 * o60, 1),
        "modes": {
            m: {
                "sharePct": round(100.0 * mode_wsum[m] / max(1.0, m6_tot), 2),
                "meanMin": round(mode_tsum[m] / max(1.0, mode_wsum[m]), 1),
                "medMin": round(weighted_median(mode_times[m]), 1),
                "nyc5SharePct": round(100.0 * nyc5_mode_w[m] / max(1.0, sum(nyc5_mode_w.values())), 2),
                "manhSharePct": round(100.0 * manh_mode_w[m] / max(1.0, sum(manh_mode_w.values())), 2),
            }
            for m in ("Walk", "Bike", "Car", "Bus", "UrbanRail", "CommuterRail")
        },
    }
    with open(OUT_DIR / "nyc_acs_truth.json", "w") as f:
        json.dump(acs_summary, f, indent=2)

    print(f"Real Greater NYC 2019 ACS PUMS ({len(active_pumas)} PUMAs): {tot_pop/1e6:.2f}M pop, {tot_occ/1e6:.2f}M occ homes ({tot_pop/tot_occ:.2f} p/h)", flush=True)
    print(f"  Car Own: Metro={acs_summary['carOwnMetroPct']}% | NYC 5-Boro={acs_summary['carOwnNyc5Pct']}% | Manhattan={acs_summary['carOwnManhattanPct']}%", flush=True)
    print(f"  Commute: mean={acs_summary['meanCommuteMin']}m (med {acs_summary['medianCommuteMin']}m, <15m={acs_summary['under15Pct']}%, >60m={acs_summary['over60Pct']}%)", flush=True)
    for m, v in acs_summary["modes"].items():
        print(f"    {m:13s} Metro={v['sharePct']:5.2f}% ({v['meanMin']:4.1f}m / {v['medMin']:4.1f}m) | NYC5={v['nyc5SharePct']:5.2f}% | Manh={v['manhSharePct']:5.2f}%", flush=True)
    return h_stats


def build_blocks(pumas, to_block):
    """Map LODES8 NY+NJ+CT blocks into the 256x256 rotated NYC grid and distribute exact ACS PUMA homes/residents."""
    print("\n=== Compiling 256x256 NYC Blocks (LODES8 NY + NJ + CT) ===", flush=True)
    # 1. Load xwalk -> map tabblk2020 -> (bx, by, lat, lon) for blocks inside [0..256)
    blk_grid = {}
    cell_latlon = {}  # representative (lat, lon) per (bx, by) for fast PUMA assignment
    for st, _ in STATES:
        with gzip.open(IN_DIR / f"{st}_xwalk.csv.gz", "rt", encoding="utf-8", errors="ignore") as f:
            reader = csv.DictReader(f)
            for r in reader:
                try:
                    lat = float(r["blklatdd"])
                    lon = float(r["blklondd"])
                except (ValueError, KeyError):
                    continue
                c, rw = to_block(lat, lon)
                if 0.0 <= c < 256.0 and 0.0 <= rw < 256.0:
                    bx, by = int(c), int(rw)
                    blk_grid[r["tabblk2020"]] = (bx, by)
                    if (bx, by) not in cell_latlon:
                        cell_latlon[(bx, by)] = (lat, lon)
    print(f"  Mapped {len(blk_grid):,} Census blocks into {len(cell_latlon):,} grid cells.", flush=True)

    # 2. Aggregate RAC (workers living in cell) and WAC (jobs by sector in cell)
    cell_workers = defaultdict(float)
    cell_jobs = defaultdict(float)
    cell_comm = defaultdict(float)
    cell_serv = defaultdict(float)
    cell_off = defaultdict(float)
    cell_ind = defaultdict(float)

    for st, _ in STATES:
        with gzip.open(IN_DIR / f"{st}_rac_S000_JT01_2019.csv.gz", "rt") as f:
            reader = csv.DictReader(f)
            for r in reader:
                xy = blk_grid.get(r["h_geocode"])
                if xy is not None:
                    cell_workers[xy] += float(r["C000"])
        with gzip.open(IN_DIR / f"{st}_wac_S000_JT01_2019.csv.gz", "rt") as f:
            reader = csv.DictReader(f)
            for r in reader:
                xy = blk_grid.get(r["w_geocode"])
                if xy is None:
                    continue
                cell_jobs[xy] += float(r["C000"])
                cell_comm[xy] += float(r["CNS07"]) + float(r["CNS18"])
                cell_serv[xy] += float(r["CNS15"]) + float(r["CNS16"]) + float(r["CNS17"]) + float(r["CNS19"])
                cell_off[xy] += sum(float(r[f"CNS{k:02d}"]) for k in (9, 10, 11, 12, 13, 14, 20))
                cell_ind[xy] += sum(float(r[f"CNS{k:02d}"]) for k in (1, 2, 3, 4, 5, 6, 8))

    # Keep only active land cells (workers + jobs >= 1 -> cleanly excludes Hudson River, East River, NY Harbor, LI Sound, Atlantic!)
    active_cells = sorted(xy for xy in set(cell_workers.keys()) | set(cell_jobs.keys()) if cell_workers[xy] + cell_jobs[xy] >= 1.0)
    print(f"  Active land cells with workers/jobs: {len(active_cells):,} (Total RAC={sum(cell_workers.values())/1e6:.2f}M, WAC={sum(cell_jobs.values())/1e6:.2f}M)", flush=True)

    # 3. Assign each active cell to its exact 2019 PUMA via point-in-polygon
    cell_puma = {}
    active_pumas = {}
    puma_workers = defaultdict(float)
    for xy in active_cells:
        lat, lon = cell_latlon[xy]
        matched = None
        for pid, pname, (xmin, ymin, xmax, ymax), rings in pumas:
            if xmin <= lon <= xmax and ymin <= lat <= ymax and point_in_poly(lon, lat, rings):
                matched = (pid, pname)
                break
        if matched is None:
            # Fallback to nearest PUMA bbox center (handles tiny shoreline edge rounding)
            best_d = 1e9
            for pid, pname, (xmin, ymin, xmax, ymax), _ in pumas:
                d = (lon - 0.5 * (xmin + xmax)) ** 2 + (lat - 0.5 * (ymin + ymax)) ** 2
                if d < best_d:
                    best_d = d
                    matched = (pid, pname)
        pid, pname = matched
        cell_puma[xy] = pid
        active_pumas[pid] = pname
        puma_workers[pid] += cell_workers[xy]

    # 4. Extract ACS PUMS ground truth for the exact active PUMAs
    h_stats = parse_acs_pums(active_pumas)

    # 5. Distribute each PUMA's real ACS occupied homes & residents proportionally to LODES RAC workers
    out_blocks = OUT_DIR / "nyc_blocks.csv"
    with open(out_blocks, "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["bx", "by", "puma", "region", "residents", "homes", "workers", "jobs", "commercial", "services", "office", "industrial"])
        for bx, by in active_cells:
            xy = (bx, by)
            pid = cell_puma[xy]
            pw = puma_workers[pid]
            share = cell_workers[xy] / pw if pw > 0 else 0.0
            hs = h_stats[pid]
            homes = hs["occ"] * share
            res = hs["people"] * share
            w.writerow([
                bx, by, pid, assign_region(pid, active_pumas[pid]),
                round(res, 1), round(homes, 1), round(cell_workers[xy], 1), round(cell_jobs[xy], 1),
                round(cell_comm[xy], 1), round(cell_serv[xy], 1), round(cell_off[xy], 1), round(cell_ind[xy], 1),
            ])
    print(f"  Wrote {out_blocks} ({len(active_cells):,} land blocks).", flush=True)
    return set(active_cells), blk_grid


def parse_lanes(tags: dict, default_lanes: float) -> float:
    raw = tags.get("lanes", "")
    m = re.search(r"\d+", str(raw))
    oneway = tags.get("oneway", "").lower() in ("yes", "1", "true", "-1") or tags.get("highway") == "motorway"
    if m:
        n = int(m.group(0))
        return float(max(1, min(6, n))) if oneway else float(max(1, min(5, round(n / 2.0))))
    return default_lanes


def extract_osm_networks(land_cells: set[tuple[int, int]], to_block):
    """Extract NYC Highways (with bridges/tunnels over water!), Major Arterials (with bridges!), and Passenger Rail."""
    print("\n=== Extracting OSM Highways, Arterials & Passenger Rail (preserving bridges & tunnels!) ===", flush=True)

    def trace_way_blocks(geom, max_step=0.25):
        pts = [to_block(pt["lat"], pt["lon"]) for pt in geom]
        seq = []
        for i in range(len(pts) - 1):
            x0, y0 = pts[i]
            x1, y1 = pts[i + 1]
            steps = max(1, int(math.ceil(math.hypot(x1 - x0, y1 - y0) / max_step)))
            for s in range(steps + 1):
                t = s / steps
                bx = int(math.floor(x0 + (x1 - x0) * t))
                by = int(math.floor(y0 + (y1 - y0) * t))
                if 0 <= bx < 256 and 0 <= by < 256:
                    if not seq or seq[-1] != (bx, by):
                        seq.append((bx, by))
        return seq

    # 1. Highways (motorway + motorway_link)
    hw_data = json.load(open(IN_DIR / "nyc_highways.json", encoding="utf-8"))
    hw_edges = {}  # (x0, y0, x1, y1) -> (max_lanes, is_link, is_crossing)
    for el in hw_data["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        geom = el.get("geometry")
        if not geom or len(geom) < 2:
            continue
        is_link = tags.get("highway") == "motorway_link"
        lanes = parse_lanes(tags, 1.5 if is_link else 3.0)
        is_cross = 1 if (tags.get("bridge") not in (None, "no") or tags.get("tunnel") not in (None, "no")) else 0
        seq = trace_way_blocks(geom)
        for i in range(len(seq) - 1):
            a, b = seq[i], seq[i + 1]
            key = (a[0], a[1], b[0], b[1]) if a < b else (b[0], b[1], a[0], a[1])
            prev = hw_edges.get(key)
            if prev is None or lanes > prev[0]:
                hw_edges[key] = (lanes, 1 if is_link else 0, is_cross)

    with open(OUT_DIR / "nyc_highways.csv", "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["bx0", "by0", "bx1", "by1", "lanes", "is_link", "is_crossing"])
        for (x0, y0, x1, y1), (lanes, is_link, is_cross) in sorted(hw_edges.items()):
            w.writerow([x0, y0, x1, y1, lanes, is_link, is_cross])
    print(f"  Highways: {len(hw_edges):,} block segments.", flush=True)

    # 2. Major Arterials (trunk + primary, INCLUDING bridges/tunnels like Brooklyn/Manhattan/Williamsburg/Queensboro!)
    art_data = json.load(open(IN_DIR / "nyc_arterials.json", encoding="utf-8"))
    art_edges = {}  # (x0, y0, x1, y1) -> (max_lanes, is_trunk, is_crossing)
    for el in art_data["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        geom = el.get("geometry")
        if not geom or len(geom) < 2:
            continue
        is_trunk = 1 if tags.get("highway") in ("trunk", "trunk_link") else 0
        lanes = parse_lanes(tags, 2.5 if is_trunk else 2.0)
        is_cross = 1 if (tags.get("bridge") not in (None, "no") or tags.get("tunnel") not in (None, "no")) else 0
        seq = trace_way_blocks(geom)
        # Keep consecutive steps; also bridge directly across water blocks between land cells!
        for i in range(len(seq) - 1):
            a, b = seq[i], seq[i + 1]
            key = (a[0], a[1], b[0], b[1]) if a < b else (b[0], b[1], a[0], a[1])
            prev = art_edges.get(key)
            if prev is None or lanes > prev[0]:
                art_edges[key] = (lanes, is_trunk, is_cross)

    with open(OUT_DIR / "nyc_arterials.csv", "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["bx0", "by0", "bx1", "by1", "lanes", "is_trunk", "is_crossing"])
        for (x0, y0, x1, y1), (lanes, is_trunk, is_cross) in sorted(art_edges.items()):
            w.writerow([x0, y0, x1, y1, lanes, is_trunk, is_cross])
    print(f"  Major Arterials: {len(art_edges):,} block segments.", flush=True)

    # 3. Passenger Rail: NYC Subway + PATH + SIR -> subway; HBLR/Newark/AirTrain -> light_rail; LIRR/MNR/NJT/Amtrak -> commuter
    rail_data = json.load(open(IN_DIR / "nyc_rail.json", encoding="utf-8"))
    rail_edges = {}
    counts = defaultdict(int)
    for el in rail_data["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        rw = tags.get("railway", "")
        service = (tags.get("service") or "").lower()
        usage = (tags.get("usage") or "").lower()
        op = (tags.get("operator") or "").lower()
        name = (tags.get("name") or "").lower()
        net = (tags.get("network") or "").lower()
        if service in ("yard", "siding", "spur", "crossover"):
            continue
        if "yard" in name or "shop" in name or "freight" in name or usage == "freight":
            continue

        kind = None
        if rw == "subway":
            kind = "subway"
        elif rw == "light_rail":
            kind = "light_rail"
        elif rw == "rail":
            # Include all NYC passenger commuter rail (LIRR, Metro-North, NJ Transit, Amtrak NEC, SIR, PATH)
            if any(k in (op + " " + name + " " + net) for k in (
                "long island", "lirr", "metro-north", "metro north", "mnr", "nj transit", "new jersey transit",
                "njt", "amtrak", "northeast corridor", "path", "staten island", "mta", "shore line east", "connecticut"
            )) or usage in ("main", "branch"):
                # Exclude obvious freight-only operators
                if any(f in (op + " " + name) for f in ("csx", "norfolk southern", "conrail", "providence and worcester", "ny&a", "new york and atlantic", "morristown")):
                    if not any(p in (op + " " + name + " " + net) for p in ("nj transit", "lirr", "metro-north", "amtrak", "mta")):
                        continue
                kind = "subway" if ("staten island" in (op + " " + name) or "path" in (op + " " + net)) else "commuter"
        if kind is None:
            continue
        geom = el.get("geometry")
        if not geom or len(geom) < 2:
            continue
        counts[kind] += 1
        seq = trace_way_blocks(geom)
        for i in range(len(seq) - 1):
            a, b = seq[i], seq[i + 1]
            key = (kind, a[0], a[1], b[0], b[1]) if a < b else (kind, b[0], b[1], a[0], a[1])
            rail_edges[key] = name[:40] or kind

    with open(OUT_DIR / "nyc_rail.csv", "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["kind", "bx0", "by0", "bx1", "by1", "name"])
        for (kind, x0, y0, x1, y1), name in sorted(rail_edges.items()):
            w.writerow([kind, x0, y0, x1, y1, name])
    by_k = defaultdict(int)
    for k, *_ in rail_edges:
        by_k[k] += 1
    print(f"  Passenger Rail ways={dict(counts)} -> block edges={dict(by_k)}", flush=True)


def main():
    _, to_block = load_grid()
    pumas = load_pumas(to_block)
    land_cells, _ = build_blocks(pumas, to_block)
    extract_osm_networks(land_cells, to_block)
    print("\nNYC 2019 compiled inputs ready in tools/network-bench/out/nyc/!", flush=True)


if __name__ == "__main__":
    main()
