"""Compile Greater London (200 km centered on City of London) UK ONS MSOA coastline polygons,
LSOA centroids, Nomis 2011 Pre-COVID Census (Pop, Homes, Car Own, 6-Mode Shares, WU03EW OD),
ONS 2019 HPSSA Median House Prices, and OSM Motorways, A-Roads & Trunk-Locked Passenger Rail."""
import csv
import io
import json
import math
import re
import zipfile
from collections import defaultdict, deque
from pathlib import Path

import pandas as pd

ROOT = Path(__file__).resolve().parents[2]
IN_DIR = ROOT / ".godot" / "london-inputs"
OUT_DIR = Path(__file__).resolve().parent / "out" / "london"


def load_grid():
    g = json.load(open(OUT_DIR / "london_grid.json"))
    clat, clon = g["centerLat"], g["centerLon"]
    lat_scale = 111260.0
    lon_scale = 111320.0 * math.cos(math.radians(clat))
    bm = g["blockMeters"]

    def to_block(lat: float, lon: float) -> tuple[float, float]:
        e = (lon - clon) * lon_scale
        n = (lat - clat) * lat_scale
        return 128.0 + e / bm, 128.0 - n / bm

    def to_latlon(bx: float, by: float) -> tuple[float, float]:
        e = (bx - 128.0) * bm
        n = (128.0 - by) * bm
        return clat + n / lat_scale, clon + e / lon_scale

    return g, to_block, to_latlon


def point_in_ring(x: float, y: float, ring) -> bool:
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


def point_in_geom(lon: float, lat: float, geom: dict) -> bool:
    gt = geom.get("type")
    if gt == "Polygon":
        inside = False
        for ring in geom["coordinates"]:
            if point_in_ring(lon, lat, ring):
                inside = not inside
        return inside
    if gt == "MultiPolygon":
        for poly in geom["coordinates"]:
            inside = False
            for ring in poly:
                if point_in_ring(lon, lat, ring):
                    inside = not inside
            if inside:
                return True
    return False


CENTRAL_LONDON = {
    "city of london", "westminster", "camden", "islington", "kensington and chelsea",
    "hackney", "tower hamlets", "southwark", "lambeth",
}
INNER_LONDON = {
    "hammersmith and fulham", "wandsworth", "lewisham", "greenwich", "newham", "haringey",
}
OUTER_LONDON = {
    "barking and dagenham", "barnet", "bexley", "brent", "bromley", "croydon", "ealing",
    "enfield", "harrow", "havering", "hillingdon", "hounslow", "kingston upon thames",
    "merton", "redbridge", "richmond upon thames", "sutton", "waltham forest",
}
SURREY_SUSSEX = {
    "elmbridge", "epsom and ewell", "guildford", "mole valley", "reigate and banstead",
    "runnymede", "spelthorne", "surrey heath", "tandridge", "waverley", "woking",
    "brighton and hove", "eastbourne", "hastings", "lewes", "rother", "wealden",
    "adur", "arun", "chichester", "crawley", "horsham", "mid sussex", "worthing",
}
KENT_ESSEX = {
    "ashford", "canterbury", "dartford", "dover", "folkestone and hythe", "shepway",
    "gravesham", "maidstone", "medway", "sevenoaks", "swale", "thanet",
    "tonbridge and malling", "tunbridge wells",
    "basildon", "braintree", "brentwood", "castle point", "chelmsford", "colchester",
    "epping forest", "harlow", "maldon", "rochford", "southend-on-sea", "tendring",
    "thurrock", "uttlesford",
}
BERKS_BUCKS_HERTS = {
    "bracknell forest", "reading", "slough", "west berkshire", "windsor and maidenhead", "wokingham",
    "aylesbury vale", "buckinghamshire", "chiltern", "milton keynes", "south bucks", "wycombe",
    "broxbourne", "dacorum", "east hertfordshire", "hertsmere", "north hertfordshire",
    "st albans", "stevenage", "three rivers", "watford", "welwyn hatfield",
}


def assign_region(la_name: str) -> str:
    n = la_name.strip().lower()
    if n in CENTRAL_LONDON:
        return "Central London"
    if n in INNER_LONDON:
        return "Inner London"
    if n in OUTER_LONDON:
        return "Outer London"
    if n in SURREY_SUSSEX:
        return "Surrey & Sussex"
    if n in KENT_ESSEX:
        return "Kent & Essex"
    if n in BERKS_BUCKS_HERTS:
        return "Berks / Bucks / Herts"
    return "Outer SE England"


def load_nomis_table(zip_path: Path, cols: list[str], prefix_filter=("E01", "E02")) -> dict[str, list[float]]:
    out = {}
    with zipfile.ZipFile(zip_path) as zf:
        data_name = next(n for n in zf.namelist() if n.upper().endswith("DATA.CSV"))
        with zf.open(data_name) as f:
            reader = csv.DictReader(io.TextIOWrapper(f, encoding="utf-8-sig"))
            for r in reader:
                code = r["GeographyCode"].strip()
                if not code.startswith(prefix_filter):
                    continue
                out[code] = [float(r[c] or 0) for c in cols]
    return out


def load_hpssa_prices() -> tuple[dict[str, float], dict[str, str]]:
    """Load 2019 ONS HPSSA median house prices and Local Authority Name per MSOA."""
    z = zipfile.ZipFile(IN_DIR / "hpssa_msoa_prices.zip")
    df = pd.read_excel(io.BytesIO(z.read(z.namelist()[0])), sheet_name="1a", skiprows=5, engine="xlrd")
    price_col = "Year ending Dec 2019" if "Year ending Dec 2019" in df.columns else df.columns[-1]
    prices = {}
    la_names = {}
    for _, row in df.iterrows():
        code = str(row.get("MSOA code", "")).strip()
        if not code.startswith("E02"):
            continue
        la = str(row.get("Local authority name", "")).strip()
        if la and la != "nan":
            la_names[code] = la
        val = row.get(price_col)
        try:
            fv = float(val)
            if math.isfinite(fv) and fv > 0:
                prices[code] = fv
        except (ValueError, TypeError):
            pass
    print(f"Loaded ONS HPSSA ({price_col}): {len(prices):,} MSOA median house prices, {len(la_names):,} LA names.", flush=True)
    return prices, la_names


def simplify_rdp(pts: list[tuple[float, float]], eps: float) -> list[tuple[float, float]]:
    if len(pts) <= 2:
        return pts
    x0, y0 = pts[0]
    x1, y1 = pts[-1]
    dx, dy = x1 - x0, y1 - y0
    len2 = dx * dx + dy * dy
    max_d, max_i = -1.0, 0
    for i in range(1, len(pts) - 1):
        px, py = pts[i]
        if len2 < 1e-9:
            d = math.hypot(px - x0, py - y0)
        else:
            t = max(0.0, min(1.0, ((px - x0) * dx + (py - y0) * dy) / len2))
            d = math.hypot(px - (x0 + t * dx), py - (y0 + t * dy))
        if d > max_d:
            max_d, max_i = d, i
    if max_d > eps:
        return simplify_rdp(pts[: max_i + 1], eps)[:-1] + simplify_rdp(pts[max_i:], eps)
    return [pts[0], pts[-1]]


def trace_8dir(x0: int, y0: int, x1: int, y1: int):
    segs = []
    cx, cy = x0, y0
    dx, dy = x1 - x0, y1 - y0
    sx = 1 if dx > 0 else (-1 if dx < 0 else 0)
    sy = 1 if dy > 0 else (-1 if dy < 0 else 0)
    adx, ady = abs(dx), abs(dy)
    diag = min(adx, ady)
    straight = max(adx, ady) - diag
    s1 = straight // 2
    s2 = straight - s1
    stx, sty = (sx, 0) if adx >= ady else (0, sy)

    def step_run(count: int, ux: int, uy: int):
        nonlocal cx, cy
        for _ in range(count):
            nx, ny = cx + ux, cy + uy
            segs.append((cx, cy, nx, ny))
            cx, cy = nx, ny

    step_run(s1, stx, sty)
    step_run(diag, sx, sy)
    step_run(s2, stx, sty)
    return segs


def resample_polyline(pts: list[tuple[float, float]], step=0.30):
    if len(pts) < 2:
        return pts
    out = [pts[0]]
    for i in range(len(pts) - 1):
        x0, y0 = pts[i]
        x1, y1 = pts[i + 1]
        d = math.hypot(x1 - x0, y1 - y0)
        if d < 1e-6:
            continue
        n = max(1, int(math.ceil(d / step)))
        for k in range(1, n + 1):
            t = k / n
            out.append((x0 + (x1 - x0) * t, y0 + (y1 - y0) * t))
    return out


def poly_length(pts):
    return sum(math.hypot(pts[i + 1][0] - pts[i][0], pts[i + 1][1] - pts[i][1]) for i in range(len(pts) - 1))


def parse_lanes(tags: dict, default_lanes: float) -> float:
    raw = tags.get("lanes", "")
    m = re.search(r"\d+", str(raw))
    oneway = tags.get("oneway", "").lower() in ("yes", "1", "true", "-1") or tags.get("highway") == "motorway"
    if m:
        n = int(m.group(0))
        return float(max(1, min(6, n))) if oneway else float(max(1, min(5, round(n / 2.0))))
    return default_lanes


def build_blocks_and_truth(to_block, to_latlon):
    print("\n=== 1. Loading UK Census Tables (Pop, Homes, Car Own, Modes, HPSSA Prices) ===", flush=True)
    pop_tbl = load_nomis_table(IN_DIR / "ks101ew_2011_oa.zip", ["KS101EW0001"])
    home_tbl = load_nomis_table(IN_DIR / "ks401ew_2011_oa.zip", ["KS401EW0006", "KS401EW0011"])
    car_tbl = load_nomis_table(IN_DIR / "qs416ew_2011_oa.zip", ["QS416EW0001", "QS416EW0002", "QS416EW0007"])
    mode_tbl = load_nomis_table(
        IN_DIR / "qs701ew_2011_oa.zip",
        ["QS701EW0003", "QS701EW0004", "QS701EW0005", "QS701EW0007", "QS701EW0008", "QS701EW0009", "QS701EW0010", "QS701EW0011"],
    )
    hpssa_prices, msoa_la = load_hpssa_prices()

    # Load MSOA centroids for exact distance & job placement
    msoa_cent = {}
    msoa_nm = {}
    for f in json.load(open(IN_DIR / "london_msoa_centroids.geojson"))["features"]:
        p = f["properties"]
        code = p["CODE"].strip()
        lon, lat = f["geometry"]["coordinates"]
        bx, by = to_block(lat, lon)
        if 0.0 <= bx < 256.0 and 0.0 <= by < 256.0:
            msoa_cent[code] = (lat, lon, int(bx), int(by))
            msoa_nm[code] = p.get("NAME", code)
            if code not in msoa_la:
                # Fallback LA name by stripping trailing " 001"
                msoa_la[code] = re.sub(r"\s+\d+$", "", msoa_nm[code]).strip()
    print(f"Loaded {len(msoa_cent):,} MSOA centroids inside the 256x256 London grid.", flush=True)

    # Load MSOA clipped coastline polygons and rasterize onto 256x256 blocks!
    print("\n=== 2. Rasterizing ONS MSOA Clipped Coastline Polygons onto 256x256 Grid ===", flush=True)
    poly_feats = json.load(open(IN_DIR / "london_msoa_polys.geojson"))["features"]
    poly_list = []
    for f in poly_feats:
        code = f["properties"]["MSOA11CD"].strip()
        if code not in msoa_cent:
            continue
        geom = f["geometry"]
        # Compute lat/lon bbox in block coords
        coords_all = []
        if geom["type"] == "Polygon":
            for ring in geom["coordinates"]:
                coords_all.extend(ring)
        elif geom["type"] == "MultiPolygon":
            for poly in geom["coordinates"]:
                for ring in poly:
                    coords_all.extend(ring)
        if not coords_all:
            continue
        lons = [c[0] for c in coords_all]
        lats = [c[1] for c in coords_all]
        min_lon, max_lon, min_lat, max_lat = min(lons), max(lons), min(lats), max(lats)
        bx0, by1 = to_block(min_lat, min_lon)
        bx1, by0 = to_block(max_lat, max_lon)
        c0 = max(0, int(math.floor(min(bx0, bx1))))
        c1 = min(255, int(math.ceil(max(bx0, bx1))))
        r0 = max(0, int(math.floor(min(by0, by1))))
        r1 = min(255, int(math.ceil(max(by0, by1))))
        poly_list.append((code, geom, c0, c1, r0, r1))

    cell_msoa = {}
    msoa_cells = defaultdict(list)
    for code, geom, c0, c1, r0, r1 in poly_list:
        for by in range(r0, r1 + 1):
            for bx in range(c0, c1 + 1):
                if (bx, by) in cell_msoa:
                    continue
                lat, lon = to_latlon(bx + 0.5, by + 0.5)
                if point_in_geom(lon, lat, geom):
                    cell_msoa[(bx, by)] = code
                    msoa_cells[code].append((bx, by))
    # Guarantee every MSOA centroid cell is present (handles tiny dense Central London MSOAs < 768m)
    for code, (_, _, cx, cy) in msoa_cent.items():
        if (cx, cy) not in cell_msoa:
            cell_msoa[(cx, cy)] = code
            msoa_cells[code].append((cx, cy))
    print(f"  Rasterized {len(cell_msoa):,} English land blocks across {len(msoa_cells):,} MSOAs (Channel & Thames Estuary = water!).", flush=True)

    # Load LSOA centroids to distribute homes & residents crisply within multi-block MSOAs!
    cell_lsoa_pop = defaultdict(float)
    for f in json.load(open(IN_DIR / "london_lsoa_centroids.geojson"))["features"]:
        code = f["properties"]["CODE"].strip()
        lon, lat = f["geometry"]["coordinates"]
        bx, by = int(to_block(lat, lon)[0]), int(to_block(lat, lon)[1])
        if (bx, by) in cell_msoa:
            cell_lsoa_pop[(bx, by)] += pop_tbl.get(code, [1500.0])[0]

    # Parse WU03EW MSOA x MSOA pre-COVID commute matrix by mode -> exact workplace jobs, mode shares, AND exact daily km/worker!
    print("\n=== 3. Reading UK 2011 Pre-COVID WU03EW MSOA x MSOA OD-by-Mode Matrix ===", flush=True)
    msoa_jobs = defaultdict(float)
    msoa_workers_out = defaultdict(float)
    mode_comm = defaultdict(float)
    mode_dist_sum = defaultdict(float)
    core_mode_comm = defaultdict(float)
    cent_mode_comm = defaultdict(float)

    with zipfile.ZipFile(IN_DIR / "wu03ew_msoa.zip") as zf:
        cname = next(n for n in zf.namelist() if n.lower().endswith(".csv"))
        with zf.open(cname) as f:
            reader = csv.reader(io.TextIOWrapper(f, encoding="utf-8-sig"))
            next(reader)  # header
            # Cols: 0=orig, 1=dest, 2=all, 3=wfh, 4=tube/metro/lrt, 5=train, 6=bus, 7=taxi, 8=moto, 9=drive, 10=pass, 11=bike, 12=walk, 13=other
            for row in reader:
                orig, dest = row[0], row[1]
                if orig not in msoa_cent or dest not in msoa_cent:
                    continue
                c_urban = float(row[4])
                c_rail = float(row[5])
                c_bus = float(row[6])
                c_car = float(row[8]) + float(row[9]) + float(row[10])
                c_bike = float(row[11])
                c_walk = float(row[12])
                c_tot = c_urban + c_rail + c_bus + c_car + c_bike + c_walk
                if c_tot <= 0:
                    continue
                msoa_workers_out[orig] += c_tot
                msoa_jobs[dest] += c_tot

                o_lat, o_lon, obx, oby = msoa_cent[orig]
                d_lat, d_lon, dbx, dby = msoa_cent[dest]
                eucl_km = math.hypot((dbx - obx) * 0.768, (dby - oby) * 0.768)
                road_km = max(1.0, eucl_km * 1.24) if orig != dest else 1.4

                reg = assign_region(msoa_la.get(orig, ""))
                for mname, val in (("UrbanRail", c_urban), ("CommuterRail", c_rail), ("Bus", c_bus), ("Car", c_car), ("Bike", c_bike), ("Walk", c_walk)):
                    if val <= 0:
                        continue
                    mode_comm[mname] += val
                    mode_dist_sum[mname] += val * road_km
                    if reg in ("Central London", "Inner London", "Outer London"):
                        core_mode_comm[mname] += val
                    if reg == "Central London":
                        cent_mode_comm[mname] += val

    # Aggregate ground truth by Local Authority District (LAD ~140 districts — apples-to-apples with US PUMAs!)
    lad_stats = defaultdict(lambda: {"occ": 0.0, "pop": 0.0, "car_hh": 0.0, "veh": 0.0, "mf": 0.0, "prices": [], "reg": ""})
    for mcode in msoa_cells:
        la = msoa_la.get(mcode, "Unknown")
        reg = assign_region(la)
        pop = pop_tbl.get(mcode, [0.0])[0]
        occ, mf = home_tbl.get(mcode, [0.0, 0.0])
        hh_tot, hh_nocar, veh_tot = car_tbl.get(mcode, [0.0, 0.0, 0.0])
        s = lad_stats[la]
        s["reg"] = reg
        s["pop"] += pop
        s["occ"] += occ
        s["car_hh"] += max(0.0, hh_tot - hh_nocar)
        s["veh"] += veh_tot
        s["mf"] += mf
        if mcode in hpssa_prices and occ > 0:
            s["prices"].append((hpssa_prices[mcode], occ))

    def w_median(pairs):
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

    # Write london_puma_truth.csv (1 row per UK Local Authority District!)
    puma_csv = OUT_DIR / "london_puma_truth.csv"
    with open(puma_csv, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["puma", "region", "name", "occ_units", "residents", "car_own_share", "avg_veh", "med_rent_per_room", "med_val_per_room", "med_inc", "people_per_unit", "rooms_per_person", "mf_share"])
        for la, s in sorted(lad_stats.items()):
            if s["occ"] <= 0:
                continue
            med_p = w_median(s["prices"])
            val_rm = med_p / 5.0 if med_p > 0 else 0.0
            # Implied monthly rent/room (~4.4% gross yield in £ converted approx $1.25/£ -> comparable scale!)
            rent_rm = (med_p * 0.044 / 12.0 / 4.5 * 1.25) if med_p > 0 else 0.0
            w.writerow([
                la, s["reg"], la,
                round(s["occ"]), round(s["pop"]),
                round(s["car_hh"] / s["occ"], 4), round(s["veh"] / s["occ"], 2),
                round(rent_rm, 1), round(val_rm, 0), 0,
                round(s["pop"] / s["occ"], 2), 2.1, round(s["mf"] / s["occ"], 3),
            ])

    # Summary JSON (matching exact schema of nyc_acs_truth.json / dfw_acs_truth.json!)
    tot_occ = sum(s["occ"] for s in lad_stats.values())
    tot_pop = sum(s["pop"] for s in lad_stats.values())
    tot_car = sum(s["car_hh"] for s in lad_stats.values())
    gl_occ = sum(s["occ"] for s in lad_stats.values() if s["reg"] in ("Central London", "Inner London", "Outer London"))
    gl_car = sum(s["car_hh"] for s in lad_stats.values() if s["reg"] in ("Central London", "Inner London", "Outer London"))
    cl_occ = sum(s["occ"] for s in lad_stats.values() if s["reg"] == "Central London")
    cl_car = sum(s["car_hh"] for s in lad_stats.values() if s["reg"] == "Central London")
    m6_tot = max(1.0, sum(mode_comm.values()))
    # UK NTS 2019 mean commute durations by mode (min)
    nts_min = {"Walk": 14.0, "Bike": 21.0, "Car": 29.0, "Bus": 40.0, "UrbanRail": 44.0, "CommuterRail": 61.0}
    mean_comm_min = sum(mode_comm[m] * nts_min[m] for m in nts_min) / m6_tot

    acs_summary = {
        "pumas": len(lad_stats),
        "occupiedHomes": round(tot_occ),
        "residents": round(tot_pop),
        "peoplePerUnit": round(tot_pop / max(1.0, tot_occ), 2),
        "carOwnMetroPct": round(100.0 * tot_car / max(1.0, tot_occ), 2),
        "carOwnNyc5Pct": round(100.0 * gl_car / max(1.0, gl_occ), 2),
        "carOwnManhattanPct": round(100.0 * cl_car / max(1.0, cl_occ), 2),
        "meanCommuteMin": round(mean_comm_min, 1),
        "medianCommuteMin": 30.0,
        "dailyKmTot": round(2.0 * sum(mode_dist_sum.values()) / m6_tot, 1),
        "modes": {
            m: {
                "sharePct": round(100.0 * mode_comm[m] / m6_tot, 2),
                "meanMin": nts_min[m],
                "medMin": nts_min[m],
                "dailyKm": round(2.0 * mode_dist_sum[m] / m6_tot, 2),
                "nyc5SharePct": round(100.0 * core_mode_comm[m] / max(1.0, sum(core_mode_comm.values())), 2),
                "manhSharePct": round(100.0 * cent_mode_comm[m] / max(1.0, sum(cent_mode_comm.values())), 2),
            }
            for m in ("Walk", "Bike", "Car", "Bus", "UrbanRail", "CommuterRail")
        },
    }
    with open(OUT_DIR / "london_acs_truth.json", "w") as f:
        json.dump(acs_summary, f, indent=2)

    print(f"\nReal Greater London UK Census ({len(lad_stats)} Districts / {len(msoa_cells):,} MSOAs): {tot_pop/1e6:.2f}M pop, {tot_occ/1e6:.2f}M homes ({tot_pop/tot_occ:.2f} p/h), {sum(msoa_jobs.values())/1e6:.2f}M jobs", flush=True)
    print(f"  Car Own: Metro={acs_summary['carOwnMetroPct']}% | Greater London={acs_summary['carOwnNyc5Pct']}% | Central London={acs_summary['carOwnManhattanPct']}%", flush=True)
    print(f"  WU03EW Real Daily km/worker = {acs_summary['dailyKmTot']} km/d | Modes:", flush=True)
    for m, v in acs_summary["modes"].items():
        print(f"    {m:13s} Metro={v['sharePct']:5.2f}% ({v['dailyKm']:5.2f} km/d) | GL={v['nyc5SharePct']:5.2f}% | Central={v['manhSharePct']:5.2f}%", flush=True)

    # Distribute MSOA homes/residents across each MSOA's blocks (weighted by LSOA centroids + 15% rural land floor) and place jobs at MSOA centroid!
    cell_res = defaultdict(float)
    cell_homes = defaultdict(float)
    cell_wkr = defaultdict(float)
    cell_jobs = defaultdict(float)
    for mcode, cells in msoa_cells.items():
        pop = pop_tbl.get(mcode, [0.0])[0]
        occ = home_tbl.get(mcode, [0.0, 0.0])[0]
        wkr = msoa_workers_out.get(mcode, 0.0)
        jobs = msoa_jobs.get(mcode, 0.0)
        # Residential weights within MSOA
        n_c = len(cells)
        lsoa_w = [cell_lsoa_pop[c] for c in cells]
        sum_lw = sum(lsoa_w)
        for idx, xy in enumerate(cells):
            if sum_lw > 0:
                sh = 0.85 * (lsoa_w[idx] / sum_lw) + 0.15 / n_c
            else:
                sh = 1.0 / n_c
            cell_res[xy] += pop * sh
            cell_homes[xy] += occ * sh
            cell_wkr[xy] += wkr * sh
        # Workplace jobs concentrated at MSOA centroid block (exact City of London / Canary Wharf / West End peaks!)
        _, _, cx, cy = msoa_cent[mcode]
        job_xy = (cx, cy) if (cx, cy) in cell_msoa else cells[0]
        cell_jobs[job_xy] += jobs

    out_blocks = OUT_DIR / "london_blocks.csv"
    with open(out_blocks, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["bx", "by", "puma", "region", "residents", "homes", "workers", "jobs", "commercial", "services", "office", "industrial"])
        for bx, by in sorted(cell_msoa.keys()):
            xy = (bx, by)
            mcode = cell_msoa[xy]
            la = msoa_la.get(mcode, "Unknown")
            reg = assign_region(la)
            j = cell_jobs[xy]
            w.writerow([
                bx, by, la, reg,
                round(cell_res[xy], 1), round(cell_homes[xy], 1), round(cell_wkr[xy], 1), round(j, 1),
                round(j * 0.22, 1), round(j * 0.28, 1), round(j * 0.35, 1), round(j * 0.15, 1),
            ])
    print(f"  Wrote {out_blocks} ({len(cell_msoa):,} land blocks).", flush=True)
    # Save MSOA -> (bx, by) lookup for london_build_od.py!
    with open(OUT_DIR / "london_msoa_cells.json", "w") as f:
        json.dump({m: [cx, cy] for m, (_, _, cx, cy) in msoa_cent.items()}, f)


def extract_osm_networks(to_block):
    print("\n=== 4. Extracting OSM London Motorways, A-Roads & Trunk-Locked Passenger Rail ===", flush=True)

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

    # 1. Highways (M25, M1, M2, M3, M4, M11, M20, M23, M26, M40)
    hw_data = json.load(open(IN_DIR / "london_highways.json", encoding="utf-8"))
    hw_edges = {}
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
    with open(OUT_DIR / "london_highways.csv", "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["bx0", "by0", "bx1", "by1", "lanes", "is_link", "is_crossing"])
        for (x0, y0, x1, y1), (lanes, is_link, is_cross) in sorted(hw_edges.items()):
            w.writerow([x0, y0, x1, y1, lanes, is_link, is_cross])
    print(f"  Highways (Motorways): {len(hw_edges):,} block segments.", flush=True)

    # 2. Major Arterials (A-roads: trunk + primary, including Thames bridges & Blackwall/Rotherhithe tunnels!)
    art_data = json.load(open(IN_DIR / "london_arterials.json", encoding="utf-8"))
    art_edges = {}
    for el in art_data["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        geom = el.get("geometry")
        if not geom or len(geom) < 2:
            continue
        is_trunk = 1 if tags.get("highway") in ("trunk", "trunk_link") else 0
        lanes = parse_lanes(tags, 2.5 if is_trunk else 1.8)
        is_cross = 1 if (tags.get("bridge") not in (None, "no") or tags.get("tunnel") not in (None, "no")) else 0
        seq = trace_way_blocks(geom)
        for i in range(len(seq) - 1):
            a, b = seq[i], seq[i + 1]
            key = (a[0], a[1], b[0], b[1]) if a < b else (b[0], b[1], a[0], a[1])
            prev = art_edges.get(key)
            if prev is None or lanes > prev[0]:
                art_edges[key] = (lanes, is_trunk, is_cross)
    with open(OUT_DIR / "london_arterials.csv", "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["bx0", "by0", "bx1", "by1", "lanes", "is_trunk", "is_crossing"])
        for (x0, y0, x1, y1), (lanes, is_trunk, is_cross) in sorted(art_edges.items()):
            w.writerow([x0, y0, x1, y1, lanes, is_trunk, is_cross])
    print(f"  Major Arterials (A-roads): {len(art_edges):,} block segments.", flush=True)

    # 3. Trunk-Locked 8-dir Passenger Rail with exact lineCount!
    # Tube -> subway, DLR/Tramlink -> light_rail, Overground + National Rail -> commuter (matching UK Census WU03EW!)
    rail_raw = json.load(open(IN_DIR / "london_rail.json", encoding="utf-8"))
    way_geom = {}
    way_nodes = {}
    for el in rail_raw["elements"]:
        if el.get("type") == "way":
            tags = el.get("tags") or {}
            svc = (tags.get("service") or "").lower()
            if svc in ("yard", "siding", "spur", "crossover") or (tags.get("usage") or "").lower() == "freight":
                continue
            geom, nodes = el.get("geometry"), el.get("nodes")
            if geom and nodes and len(geom) >= 2:
                way_geom[el["id"]] = [to_block(p["lat"], p["lon"]) for p in geom]
                way_nodes[el["id"]] = (nodes[0], nodes[-1])

    # Assemble continuous route polylines per OSM passenger transit relation
    routes_by_kind = defaultdict(list)
    seen_route_keys = set()
    for el in rail_raw["elements"]:
        if el.get("type") != "relation":
            continue
        tags = el.get("tags") or {}
        rt = (tags.get("route") or "").lower()
        nm = (tags.get("name") or tags.get("ref") or "").strip()
        op = (tags.get("operator") or "").lower()
        comb = f"{nm} {op}".lower()
        if any(x in comb for x in ("eurostar", "heritage", "steam", "miniature", "freight", "rail replacement", "bus")):
            continue
        kind = None
        if rt == "subway" or "underground" in op:
            kind = "subway"
        elif rt in ("light_rail", "tram") or "docklands light" in comb or "dlr" in comb or "tramlink" in comb:
            kind = "light_rail"
        elif rt == "train":
            kind = "commuter"
        if not kind:
            continue
        # Chain member ways of this relation
        m_items = []
        for mem in el.get("members") or []:
            if mem.get("type") == "way" and mem["ref"] in way_geom:
                wid = mem["ref"]
                m_items.append((way_nodes[wid][0], way_nodes[wid][1], way_geom[wid]))
        if not m_items:
            continue
        adj = defaultdict(list)
        for idx, (n0, n1, _) in enumerate(m_items):
            adj[n0].append(idx)
            adj[n1].append(idx)
        used = [False] * len(m_items)
        order = [i for i, (n0, n1, _) in enumerate(m_items) if len(adj[n0]) == 1 or len(adj[n1]) == 1]
        order.extend(i for i in range(len(m_items)) if not (len(adj[m_items[i][0]]) == 1 or len(adj[m_items[i][1]]) == 1))
        for start in order:
            if used[start]:
                continue
            used[start] = True
            n0, n1, pts = m_items[start]
            chain = list(pts)
            head, tail = n0, n1
            while True:
                nxt = next((j for j in adj[tail] if not used[j]), None)
                if nxt is None:
                    break
                used[nxt] = True
                a, b, p2 = m_items[nxt]
                if a == tail:
                    chain.extend(p2[1:]); tail = b
                else:
                    chain.extend(reversed(p2[:-1])); tail = a
            while True:
                prv = next((j for j in adj[head] if not used[j]), None)
                if prv is None:
                    break
                used[prv] = True
                a, b, p2 = m_items[prv]
                if b == head:
                    chain = list(p2[:-1]) + chain; head = a
                else:
                    chain = list(reversed(p2[1:])) + chain; head = b
            L = poly_length(chain)
            if L < 1.5:
                continue
            p0 = (int(chain[0][0] // 3), int(chain[0][1] // 3))
            p1 = (int(chain[-1][0] // 3), int(chain[-1][1] // 3))
            ek = (p0, p1) if p0 <= p1 else (p1, p0)
            # Clean canonical route name (strip direction "=> ..." / "to ..." so inbound & outbound count as 1 line!)
            base_nm = re.split(r"\s*(?::|=>|->|–|—|\s+to\s+)\s*", nm, maxsplit=1)[0].strip() or kind
            rkey = (kind, base_nm, ek)
            if rkey not in seen_route_keys:
                seen_route_keys.add(rkey)
                routes_by_kind[kind].append((L, base_nm, chain))

    # Canonical trunk locking per rail kind (identical to build_ntad_rail.py!)
    segs_set = {}
    seg_routes = defaultdict(set)
    for kind, routes in routes_by_kind.items():
        routes.sort(key=lambda x: -x[0])
        trunk_nodes = set()
        trunk_adj = defaultdict(set)
        snap_r = 1.55 if kind == "commuter" else 1.15
        snap_r2 = snap_r * snap_r

        def nearest_trunk(x, y):
            ix, iy = int(round(x)), int(round(y))
            best, bd2 = None, snap_r2
            for dy in (-2, -1, 0, 1, 2):
                for dx in (-2, -1, 0, 1, 2):
                    c = (ix + dx, iy + dy)
                    if c in trunk_nodes:
                        d2 = (c[0] - x) ** 2 + (c[1] - y) ** 2
                        if d2 <= bd2:
                            bd2 = d2; best = c
            return best

        def mark_trunk_path(u, v, rname):
            if u == v:
                return
            if v in trunk_adj[u]:
                a, b = (u, v) if u < v else (v, u)
                seg_routes[(kind, a[0], a[1], b[0], b[1])].add(rname)
                return
            q = deque([(u, [u])])
            vis = {u}
            while q:
                cur, path = q.popleft()
                if len(path) > 6:
                    continue
                for nxt in trunk_adj[cur]:
                    if nxt in vis:
                        continue
                    np = path + [nxt]
                    if nxt == v:
                        for k in range(len(np) - 1):
                            a, b = (np[k], np[k + 1]) if np[k] < np[k + 1] else (np[k + 1], np[k])
                            seg_routes[(kind, a[0], a[1], b[0], b[1])].add(rname)
                        return
                    vis.add(nxt)
                    q.append((nxt, np))

        def emit(sub_pts, rname, sa=None, ea=None):
            simp = simplify_rdp(sub_pts, eps=0.65)
            snapped = []
            for idx, (x, y) in enumerate(simp):
                if idx == 0 and sa is not None: ix, iy = sa
                elif idx == len(simp) - 1 and ea is not None: ix, iy = ea
                else: ix, iy = max(0, min(255, int(round(x)))), max(0, min(255, int(round(y))))
                if not snapped or snapped[-1] != (ix, iy):
                    snapped.append((ix, iy))
            for i in range(len(snapped) - 1):
                for x0, y0, x1, y1 in trace_8dir(snapped[i][0], snapped[i][1], snapped[i + 1][0], snapped[i + 1][1]):
                    if 0 <= x0 < 256 and 0 <= y0 < 256 and 0 <= x1 < 256 and 0 <= y1 < 256:
                        a, b = ((x0, y0), (x1, y1)) if (x0, y0) < (x1, y1) else ((x1, y1), (x0, y0))
                        key = (kind, a[0], a[1], b[0], b[1])
                        segs_set[key] = rname
                        seg_routes[key].add(rname)
                        trunk_nodes.add(a); trunk_nodes.add(b)
                        trunk_adj[a].add(b); trunk_adj[b].add(a)

        for _, rname, pts in routes:
            # Clip in-bounds runs
            runs, cur = [], []
            for x, y in pts:
                if -1.0 <= x <= 256.0 and -1.0 <= y <= 256.0:
                    cur.append((max(0.0, min(255.0, x)), max(0.0, min(255.0, y))))
                else:
                    if len(cur) >= 2: runs.append(cur)
                    cur = []
            if len(cur) >= 2: runs.append(cur)
            for run in runs:
                if not trunk_nodes:
                    emit(run, rname)
                    continue
                dense = resample_polyline(run, step=0.30)
                locks = [nearest_trunk(x, y) for x, y in dense]
                prev_lk = None
                for lk in locks:
                    if lk is not None:
                        if prev_lk is not None and lk != prev_lk:
                            mark_trunk_path(prev_lk, lk, rname)
                        prev_lk = lk
                    else:
                        prev_lk = None
                i, n = 0, len(dense)
                while i < n:
                    if locks[i] is not None:
                        i += 1
                        continue
                    j = i
                    while j < n and locks[j] is None:
                        j += 1
                    sa = locks[i - 1] if i > 0 else None
                    ea = locks[j] if j < n else None
                    sub = dense[max(0, i - 1) : min(n, j + 1)]
                    if sa is not None and ea is not None and poly_length(sub) < 3.5 and math.hypot(ea[0] - sa[0], ea[1] - sa[1]) < 3.2:
                        mark_trunk_path(sa, ea, rname)
                        i = j
                        continue
                    if poly_length(sub) >= 1.2:
                        emit(sub, rname, sa, ea)
                    i = j

    with open(OUT_DIR / "london_rail.csv", "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["kind", "bx0", "by0", "bx1", "by1", "name", "lines"])
        for (kind, x0, y0, x1, y1), rname in sorted(segs_set.items()):
            w.writerow([kind, x0, y0, x1, y1, rname[:40], max(1, len(seg_routes[(kind, x0, y0, x1, y1)]))])
    by_k = defaultdict(int)
    max_l = defaultdict(int)
    for k, *_ in segs_set:
        by_k[k] += 1
    for key, s in seg_routes.items():
        if len(s) > max_l[key[0]]: max_l[key[0]] = len(s)
    print(f"  Trunk-Locked Passenger Rail: {dict(by_k)} | max trunk lines={dict(max_l)}", flush=True)


def main():
    _, to_block, to_latlon = load_grid()
    build_blocks_and_truth(to_block, to_latlon)
    if (ROOT / ".godot" / "ground-truth" / "voa_rents_2019.xls").exists():
        import update_london_truth
        update_london_truth.main()
    extract_osm_networks(to_block)
    print("\nGreater London compiled inputs ready in tools/network-bench/out/london/!", flush=True)


if __name__ == "__main__":
    main()
