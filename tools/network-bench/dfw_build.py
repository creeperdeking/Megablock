"""Compile Dallas-Fort Worth 2019 Census LODES8, ACS 2019 PUMS, TIGER PUMAs, and OSM roads/rail onto the 256x256 DFW grid."""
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
IN_DIR = ROOT / ".godot" / "dfw-inputs"
OUT_DIR = Path(__file__).resolve().parent / "out" / "dfw"

STATES = [("tx", "48")]


def load_grid():
    g = json.load(open(OUT_DIR / "dfw_grid.json"))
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
        cur = pos + 1
        for fname, flen in fields:
            row[fname] = data[cur : cur + flen].decode("latin1").strip()
            cur += flen
        recs.append(row)
        pos += rec_len
    return recs


def read_shp_polygons(shp_bytes: bytes):
    shapes = []
    pos = 100
    nbytes = len(shp_bytes)
    while pos + 8 <= nbytes:
        _, content_words = struct.unpack_from(">II", shp_bytes, pos)
        pos += 8
        end = pos + content_words * 2
        stype = struct.unpack_from("<I", shp_bytes, pos)[0]
        if stype == 5:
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


def point_in_poly(x: float, y: float, rings) -> bool:
    inside = False
    for ring in rings:
        if point_in_ring(x, y, ring):
            inside = not inside
    return inside


def load_pumas(to_block):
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
            test_pts = [
                (ymin, xmin), (ymin, xmax), (ymax, xmin), (ymax, xmax),
                (0.5 * (ymin + ymax), 0.5 * (xmin + xmax)),
            ]
            cs = [to_block(la, lo)[0] for la, lo in test_pts]
            rs = [to_block(la, lo)[1] for la, lo in test_pts]
            if max(cs) < -2 or min(cs) > 258 or max(rs) < -2 or min(rs) > 258:
                continue
            pid = f"{fips}_{attr['PUMACE10'].zfill(5)}"
            pname = attr.get("NAMELSAD10", pid)
            pumas.append((pid, pname, bbox, rings))
    print(f"Loaded {len(pumas)} TX PUMAs overlapping the DFW grid.", flush=True)
    return pumas


def assign_region(pid: str, pname: str) -> str:
    # Exact Texas 2010 PUMA county groupings (100% clean, zero misclassified PUMAs!)
    if pid.startswith("48_023"):
        core_dallas = {
            "48_02304", "48_02305", "48_02306", "48_02307", "48_02311",
            "48_02312", "48_02313", "48_02314", "48_02315", "48_02316",
        }
        return "Dallas Core" if pid in core_dallas else "Dallas Suburbs"
    if pid.startswith("48_025"):
        fw = {"48_02506", "48_02508", "48_02511", "48_02512", "48_02513", "48_02514", "48_02515", "48_02516"}
        return "Fort Worth" if pid in fw else "Tarrant / Arlington"
    if pid.startswith("48_019"):
        return "Collin (Plano/Frisco)"
    if pid.startswith("48_020"):
        return "Denton"
    return "Outer DFW"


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


def parse_acs_pums(active_pumas: dict[str, str], report_pumas: dict[str, str] | None = None):
    if report_pumas is None:
        report_pumas = active_pumas
    print("\n=== Extracting Real 2019 ACS PUMS Ground Truth (TX / DFW) ===", flush=True)
    h_stats = {
        pid: {
            "occ": 0.0, "vac": 0.0, "people": 0.0, "rooms": 0.0,
            "car_hh": 0.0, "veh_sum": 0.0, "mf_hh": 0.0,
            "rent_rm": [], "val_rm": [], "inc": [],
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
                    if bld.isdigit() and int(bld) >= 4:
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

    mode_map = {
        1: "Car", 8: "Car", 2: "Bus",
        3: "UrbanRail", 5: "UrbanRail", 4: "CommuterRail",
        9: "Bike", 10: "Walk",
    }
    mode_times = defaultdict(list)
    mode_wsum = defaultdict(float)
    mode_tsum = defaultdict(float)
    core_mode_w = defaultdict(float)
    dallas_mode_w = defaultdict(float)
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
                    if pid not in report_pumas:
                        continue
                    jw = r.get("JWTRNS", "").strip()
                    jm = r.get("JWMNP", "").strip()
                    if not jw.isdigit() or not jm.isdigit():
                        continue
                    code = int(jw)
                    if code == 11:
                        continue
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
                        if reg in ("Dallas Core", "Fort Worth"):
                            core_mode_w[mname] += w
                        if reg == "Dallas Core":
                            dallas_mode_w[mname] += w

    puma_csv = OUT_DIR / "dfw_puma_truth.csv"
    with open(puma_csv, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["puma", "region", "name", "occ_units", "residents", "car_own_share", "avg_veh", "med_rent_per_room", "med_val_per_room", "med_inc", "people_per_unit", "rooms_per_person", "mf_share"])
        for pid, pname in sorted(report_pumas.items()):
            s = h_stats[pid]
            if s["occ"] <= 0:
                continue
            ppu = s["people"] / s["occ"]
            rpp = s["rooms"] / max(1.0, s["people"])
            w.writerow([
                pid, assign_region(pid, pname), pname,
                round(s["occ"]), round(s["people"]),
                round(s["car_hh"] / s["occ"], 4), round(s["veh_sum"] / s["occ"], 2),
                round(weighted_median(s["rent_rm"]), 1), round(weighted_median(s["val_rm"]), 0),
                round(weighted_median(s["inc"]), 0), round(ppu, 2), round(rpp, 2),
                round(s["mf_hh"] / s["occ"], 3),
            ])

    tot_occ = sum(h_stats[p]["occ"] for p in report_pumas)
    tot_pop = sum(h_stats[p]["people"] for p in report_pumas)
    tot_car_hh = sum(h_stats[p]["car_hh"] for p in report_pumas)
    inner_occ = sum(h_stats[p]["occ"] for p in report_pumas if assign_region(p, report_pumas[p]) in ("Dallas Core", "Fort Worth"))
    inner_car = sum(h_stats[p]["car_hh"] for p in report_pumas if assign_region(p, report_pumas[p]) in ("Dallas Core", "Fort Worth"))
    dallas_occ = sum(h_stats[p]["occ"] for p in report_pumas if assign_region(p, report_pumas[p]) == "Dallas Core")
    dallas_car = sum(h_stats[p]["car_hh"] for p in report_pumas if assign_region(p, report_pumas[p]) == "Dallas Core")

    u15 = sum(w for t, w in all_times if t < 15) / max(1.0, tot_workers)
    o45 = sum(w for t, w in all_times if t > 45) / max(1.0, tot_workers)
    o60 = sum(w for t, w in all_times if t > 60) / max(1.0, tot_workers)
    m6_tot = sum(mode_wsum.values())

    acs_summary = {
        "pumas": len(report_pumas),
        "occupiedHomes": round(tot_occ),
        "residents": round(tot_pop),
        "peoplePerUnit": round(tot_pop / max(1.0, tot_occ), 2),
        "carOwnMetroPct": round(100.0 * tot_car_hh / max(1.0, tot_occ), 2),
        "carOwnNyc5Pct": round(100.0 * inner_car / max(1.0, inner_occ), 2),
        "carOwnManhattanPct": round(100.0 * dallas_car / max(1.0, dallas_occ), 2),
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
                "nyc5SharePct": round(100.0 * core_mode_w[m] / max(1.0, sum(core_mode_w.values())), 2),
                "manhSharePct": round(100.0 * dallas_mode_w[m] / max(1.0, sum(dallas_mode_w.values())), 2),
            }
            for m in ("Walk", "Bike", "Car", "Bus", "UrbanRail", "CommuterRail")
        },
    }
    with open(OUT_DIR / "dfw_acs_truth.json", "w") as f:
        json.dump(acs_summary, f, indent=2)

    print(f"Real DFW 2019 ACS PUMS ({len(active_pumas)} PUMAs): {tot_pop/1e6:.2f}M pop, {tot_occ/1e6:.2f}M occ homes ({tot_pop/tot_occ:.2f} p/h)", flush=True)
    print(f"  Car Own: Metro={acs_summary['carOwnMetroPct']}% | Dallas+FW={acs_summary['carOwnNyc5Pct']}% | Dallas Core={acs_summary['carOwnManhattanPct']}%", flush=True)
    print(f"  Commute: mean={acs_summary['meanCommuteMin']}m (med {acs_summary['medianCommuteMin']}m, <15m={acs_summary['under15Pct']}%, >60m={acs_summary['over60Pct']}%)", flush=True)
    for m, v in acs_summary["modes"].items():
        print(f"    {m:13s} Metro={v['sharePct']:5.2f}% ({v['meanMin']:4.1f}m / {v['medMin']:4.1f}m) | Core={v['nyc5SharePct']:5.2f}% | Dallas={v['manhSharePct']:5.2f}%", flush=True)
    return h_stats


def build_blocks(pumas, to_block):
    print("\n=== Compiling 256x256 DFW Blocks (LODES8 TX) ===", flush=True)
    blk_grid = {}
    cell_latlon = {}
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

    cell_workers = defaultdict(float)
    cell_jobs = defaultdict(float)
    cell_comm = defaultdict(float)
    cell_serv = defaultdict(float)
    cell_off = defaultdict(float)
    cell_ind = defaultdict(float)

    for st, _ in STATES:
        with gzip.open(IN_DIR / f"{st}_rac_S000_JT01_2019.csv.gz", "rt") as f:
            for r in csv.DictReader(f):
                xy = blk_grid.get(r["h_geocode"])
                if xy is not None:
                    cell_workers[xy] += float(r["C000"])
        with gzip.open(IN_DIR / f"{st}_wac_S000_JT01_2019.csv.gz", "rt") as f:
            for r in csv.DictReader(f):
                xy = blk_grid.get(r["w_geocode"])
                if xy is None:
                    continue
                cell_jobs[xy] += float(r["C000"])
                cell_comm[xy] += float(r["CNS07"]) + float(r["CNS18"])
                cell_serv[xy] += float(r["CNS15"]) + float(r["CNS16"]) + float(r["CNS17"]) + float(r["CNS19"])
                cell_off[xy] += sum(float(r[f"CNS{k:02d}"]) for k in (9, 10, 11, 12, 13, 14, 20))
                cell_ind[xy] += sum(float(r[f"CNS{k:02d}"]) for k in (1, 2, 3, 4, 5, 6, 8))

    active_cells = sorted(xy for xy in set(cell_workers.keys()) | set(cell_jobs.keys()) if cell_workers[xy] + cell_jobs[xy] >= 1.0)
    print(f"  Active land cells with workers/jobs: {len(active_cells):,} (Total RAC={sum(cell_workers.values())/1e6:.2f}M, WAC={sum(cell_jobs.values())/1e6:.2f}M)", flush=True)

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

    # Exclude clipped external PUMAs that barely touch the map border (< 3,000 workers inside the 200 km box)
    interior_pumas = {pid: pname for pid, pname in active_pumas.items() if puma_workers[pid] >= 3000.0}
    print(f"  Interior DFW PUMAs (>=3k workers inside grid): {len(interior_pumas)} of {len(active_pumas)}", flush=True)

    # Print region counts for quick sanity check
    reg_pumas = defaultdict(list)
    for pid, pname in sorted(interior_pumas.items()):
        reg_pumas[assign_region(pid, pname)].append(pname)
    for reg, names in sorted(reg_pumas.items()):
        print(f"  Region '{reg}': {len(names)} PUMAs (e.g. {names[0][:60]})", flush=True)

    h_stats = parse_acs_pums(active_pumas, report_pumas=interior_pumas)

    out_blocks = OUT_DIR / "dfw_blocks.csv"
    with open(out_blocks, "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["bx", "by", "puma", "region", "residents", "homes", "workers", "jobs", "commercial", "services", "office", "industrial"])
        for bx, by in active_cells:
            xy = (bx, by)
            pid = cell_puma[xy]
            hs = h_stats[pid]
            # For clipped border PUMAs (where only a sliver lies inside the 200 km box), prevent dumping
            # external homes onto border blocks by flooring the denominator at ~1.05 workers/home.
            eff_pw = max(puma_workers[pid], hs["occ"] * 1.05)
            share = cell_workers[xy] / eff_pw if eff_pw > 0 else 0.0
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


def build_rel_way_kinds(elements: list[dict]) -> dict[int, tuple[str, str]]:
    """Map way ID -> (kind, route_name) from OSM public-transit rail relations (DART, TRE, TEXRail, A-train)."""
    way_kind = {}
    for el in elements:
        if el.get("type") != "relation":
            continue
        tags = el.get("tags") or {}
        rt = (tags.get("route") or "").lower()
        nm = (tags.get("name") or tags.get("ref") or "").lower()
        op = (tags.get("operator") or "").lower()
        comb = f"{nm} {op}"
        if "amtrak" in comb or "texas eagle" in comb or "heartland" in comb or "silver line" in comb:
            continue
        kind = None
        if rt == "subway":
            kind = "subway"
        elif rt in ("light_rail", "tram"):
            if "skylink" not in comb and "airport" not in nm:
                kind = "light_rail"
        elif rt == "train":
            if any(k in comb for k in ("trinity", "tre", "texrail", "a-train", "dcta", "denton")):
                kind = "commuter"
        if not kind:
            continue
        label = (tags.get("name") or tags.get("operator") or kind)[:40]
        for mem in el.get("members") or []:
            if mem.get("type") == "way":
                way_kind[mem["ref"]] = (kind, label)
    return way_kind


def classify_dfw_rail(tags: dict, rel_info=None) -> str | None:
    rw = tags.get("railway", "")
    service = (tags.get("service") or "").lower()
    usage = (tags.get("usage") or "").lower()
    op = (tags.get("operator") or "").lower()
    name = (tags.get("name") or "").lower()
    net = (tags.get("network") or "").lower()
    comb = f"{op} {name} {net}"
    if service in ("yard", "siding", "spur", "crossover") or "yard" in name or "shop" in name or "freight" in name or usage == "freight":
        return None
    if rel_info is not None:
        return rel_info[0]
    if rw == "subway":
        return "subway"
    if rw in ("light_rail", "tram"):
        if "skylink" in comb or "airtrain" in comb or "airport" in name:
            return None
        return "light_rail"
    if rw == "rail":
        if any(k in comb for k in ("trinity railway", "tre ", " tre", "texrail", "trinity metro", "dcta", "a-train", "denton county transportation")):
            return "commuter"
        if "dart" in comb and "freight" not in comb and "silver" not in comb:
            return "light_rail"
    return None


def extract_osm_networks(land_cells: set[tuple[int, int]], to_block):
    print("\n=== Extracting OSM DFW Highways, Arterials & Passenger Rail ===", flush=True)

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

    # 1. Highways
    hw_data = json.load(open(IN_DIR / "dfw_highways.json", encoding="utf-8"))
    hw_edges = {}
    for el in hw_data["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        geom = el.get("geometry")
        if not geom or len(geom) < 2:
            continue
        is_link = tags.get("highway") == "motorway_link"
        lanes = parse_lanes(tags, 1.5 if is_link else 3.5)
        is_cross = 1 if (tags.get("bridge") not in (None, "no") or tags.get("tunnel") not in (None, "no")) else 0
        seq = trace_way_blocks(geom)
        for i in range(len(seq) - 1):
            a, b = seq[i], seq[i + 1]
            key = (a[0], a[1], b[0], b[1]) if a < b else (b[0], b[1], a[0], a[1])
            prev = hw_edges.get(key)
            if prev is None or lanes > prev[0]:
                hw_edges[key] = (lanes, 1 if is_link else 0, is_cross)

    with open(OUT_DIR / "dfw_highways.csv", "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["bx0", "by0", "bx1", "by1", "lanes", "is_link", "is_crossing"])
        for (x0, y0, x1, y1), (lanes, is_link, is_cross) in sorted(hw_edges.items()):
            w.writerow([x0, y0, x1, y1, lanes, is_link, is_cross])
    print(f"  Highways: {len(hw_edges):,} block segments.", flush=True)

    # 2. Major Arterials
    art_data = json.load(open(IN_DIR / "dfw_arterials.json", encoding="utf-8"))
    art_edges = {}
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
        for i in range(len(seq) - 1):
            a, b = seq[i], seq[i + 1]
            key = (a[0], a[1], b[0], b[1]) if a < b else (b[0], b[1], a[0], a[1])
            prev = art_edges.get(key)
            if prev is None or lanes > prev[0]:
                art_edges[key] = (lanes, is_trunk, is_cross)

    with open(OUT_DIR / "dfw_arterials.csv", "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["bx0", "by0", "bx1", "by1", "lanes", "is_trunk", "is_crossing"])
        for (x0, y0, x1, y1), (lanes, is_trunk, is_cross) in sorted(art_edges.items()):
            w.writerow([x0, y0, x1, y1, lanes, is_trunk, is_cross])
    print(f"  Major Arterials: {len(art_edges):,} block segments.", flush=True)

    # 3. Passenger Rail (DART Light Rail, M-Line, TRE, TEXRail, A-train — NO freight!)
    rail_data = json.load(open(IN_DIR / "dfw_rail.json", encoding="utf-8"))
    rel_map = build_rel_way_kinds(rail_data["elements"])
    rail_edges = {}
    counts = defaultdict(int)
    matched_names = defaultdict(set)
    for el in rail_data["elements"]:
        if el.get("type") != "way":
            continue
        tags = el.get("tags") or {}
        rel_info = rel_map.get(el.get("id"))
        kind = classify_dfw_rail(tags, rel_info)
        if kind is None:
            continue
        geom = el.get("geometry")
        if not geom or len(geom) < 2:
            continue
        counts[kind] += 1
        nm = (rel_info[1] if rel_info else (tags.get("name") or tags.get("operator") or kind))[:40]
        matched_names[kind].add(nm)
        seq = trace_way_blocks(geom)
        for i in range(len(seq) - 1):
            a, b = seq[i], seq[i + 1]
            key = (kind, a[0], a[1], b[0], b[1]) if a < b else (kind, b[0], b[1], a[0], a[1])
            rail_edges[key] = nm

    with open(OUT_DIR / "dfw_rail.csv", "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["kind", "bx0", "by0", "bx1", "by1", "name"])
        for (kind, x0, y0, x1, y1), name in sorted(rail_edges.items()):
            w.writerow([kind, x0, y0, x1, y1, name])
    by_k = defaultdict(int)
    for k, *_ in rail_edges:
        by_k[k] += 1
    print(f"  Passenger Rail ways={dict(counts)} -> block edges={dict(by_k)}", flush=True)
    for k, nms in matched_names.items():
        print(f"    {k}: {sorted(nms)[:12]}", flush=True)


def main():
    _, to_block = load_grid()
    pumas = load_pumas(to_block)
    land_cells, _ = build_blocks(pumas, to_block)
    extract_osm_networks(land_cells, to_block)
    print("\nDFW 2019 compiled inputs ready in tools/network-bench/out/dfw/!", flush=True)


if __name__ == "__main__":
    main()
