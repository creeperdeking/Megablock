"""Extract real 2019 Greater LA housing rents, home values, crowding, and wages by PUMA."""
import csv
import io
import json
import sys
import zipfile
from pathlib import Path
import numpy as np

ROOT = Path(__file__).resolve().parents[2]
INPUTS = ROOT / ".godot" / "la-inputs"
sys.path.insert(0, str(INPUTS / "lib"))
OUT = Path(__file__).resolve().parent / "out"

import shapely as shp
from pyogrio.raw import read as ogrio_read


def weighted_median(vals, weights):
    if len(vals) == 0:
        return 0.0
    order = np.argsort(vals)
    v = vals[order]
    w = weights[order]
    cdf = np.cumsum(w)
    idx = np.searchsorted(cdf, 0.5 * cdf[-1])
    return float(v[min(idx, len(v) - 1)])


def main():
    g = json.load(open(ROOT / "tools" / "age-pyramid" / "src" / "metroGrid.json"))
    center_lon, center_lat = g["centerLon"], g["centerLat"]
    lon_scale, lat_scale = g["lonScale"], g["latScale"]
    col_e, col_n = g["colEast"], g["colNorth"]
    row_e, row_n = g["rowEast"], g["rowNorth"]

    def xy(lon, lat):
        e = (lon - center_lon) * lon_scale
        n = (lat - center_lat) * lat_scale
        return (
            128.0 + (e * col_e + n * col_n) / (768.0 ** 2),
            128.0 + (e * row_e + n * row_n) / (768.0 ** 2),
        )

    # 1. Read 2019 California PUMA polygons directly from pumas.zip
    vsi = f"/vsizip/{(INPUTS / 'pumas.zip').as_posix()}/tl_2019_06_puma10.shp"
    meta, _, wkb, cols = ogrio_read(vsi, columns=["PUMACE10", "NAMELSAD10"])
    puma_codes = [str(c).zfill(5) for c in cols[0]]
    puma_names = [str(n) for n in cols[1]]
    geoms = shp.transform(shp.from_wkb(wkb), xy, interleaved=False)

    # 2. Load block -> zone mapping and compute zone centroids in block coordinates
    zone_coords = {}
    with open(OUT / "block_zones.csv", newline="") as f:
        for row in csv.DictReader(f):
            z = int(row["zone"])
            zone_coords.setdefault(z, []).append((int(row["bx"]) + 0.5, int(row["by"]) + 0.5))
    num_zones = max(zone_coords.keys()) + 1
    z_pts = np.zeros((num_zones, 2))
    for z, pts in zone_coords.items():
        arr = np.array(pts)
        z_pts[z] = arr.mean(axis=0)

    tree = shp.STRtree(geoms)
    pts_geom = shp.points(z_pts[:, 0], z_pts[:, 1])
    pi, gi = tree.query(pts_geom, predicate="intersects")
    zone_to_puma = {}
    for z_idx, g_idx in zip(pi, gi):
        zone_to_puma[int(z_idx)] = puma_codes[int(g_idx)]
    # Nearest fallback for any coastal centroid right on an edge
    for z in range(num_zones):
        if z not in zone_to_puma:
            nearest = int(tree.nearest(pts_geom[z]))
            zone_to_puma[z] = puma_codes[nearest]

    active_pumas = set(zone_to_puma.values())
    puma_name_map = dict(zip(puma_codes, puma_names))
    print(f"Mapped {num_zones} zones onto {len(active_pumas)} Greater LA PUMAs.", flush=True)

    # Write zone -> PUMA mapping
    with open(OUT / "zone_pumas.csv", "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["zone", "puma", "name"])
        for z in range(num_zones):
            p = zone_to_puma[z]
            w.writerow([z, p, puma_name_map.get(p, "")])

    # 3. Aggregate ACS 2019 Housing PUMS by PUMA
    h_data = {p: {
        "rent": [], "rent_w": [], "rent_rm": [], "rent_rm_w": [],
        "val": [], "val_w": [], "val_rm": [], "val_rm_w": [],
        "inc": [], "inc_w": [],
        "occ_units": 0.0, "vac_units": 0.0, "tot_people": 0.0, "tot_rooms": 0.0,
        "mf_units": 0.0, "renter_units": 0.0,
    } for p in active_pumas}

    with zipfile.ZipFile(INPUTS / "housing.zip") as zh:
        reader = csv.DictReader(io.TextIOWrapper(zh.open("psam_h06.csv")))
        for row in reader:
            p = row["PUMA"].zfill(5)
            if p not in h_data:
                continue
            wt = float(row["WGTP"] or 0)
            if wt <= 0:
                continue
            d = h_data[p]
            vacs = int(row["VACS"]) if row["VACS"] else 0
            if vacs > 0:
                d["vac_units"] += wt
                continue
            np_val = int(row["NP"]) if row["NP"] else 0
            if np_val <= 0:
                continue
            d["occ_units"] += wt
            d["tot_people"] += wt * np_val
            rmsp = int(row["RMSP"]) if row["RMSP"] else 0
            if rmsp > 0:
                d["tot_rooms"] += wt * rmsp
            bld = int(row["BLD"]) if row["BLD"] else 0
            if bld >= 4 and bld <= 9:  # 2+ unit apartments/condos
                d["mf_units"] += wt
            ten = int(row["TEN"]) if row["TEN"] else 0
            if ten == 3:
                d["renter_units"] += wt
            grntp = float(row["GRNTP"]) if row["GRNTP"] else 0.0
            if grntp > 0:
                d["rent"].append(grntp)
                d["rent_w"].append(wt)
                if rmsp > 0:
                    d["rent_rm"].append(grntp / rmsp)
                    d["rent_rm_w"].append(wt)
            valp = float(row["VALP"]) if row["VALP"] else 0.0
            if valp > 0:
                d["val"].append(valp)
                d["val_w"].append(wt)
                if rmsp > 0:
                    d["val_rm"].append(valp / rmsp)
                    d["val_rm_w"].append(wt)
            hincp = float(row["HINCP"]) if row["HINCP"] else 0.0
            if hincp > 0:
                d["inc"].append(hincp)
                d["inc_w"].append(wt)

    # 4. Aggregate ACS 2019 Person wages by PUMA (employed workers with positive wages)
    p_wages = {p: ([], []) for p in active_pumas}
    with zipfile.ZipFile(INPUTS / "person.zip") as zp:
        reader = csv.DictReader(io.TextIOWrapper(zp.open("psam_p06.csv")))
        for row in reader:
            p = row["PUMA"].zfill(5)
            if p not in p_wages:
                continue
            wt = float(row["PWGTP"] or 0)
            wagp = float(row["WAGP"]) if row["WAGP"] else 0.0
            esr = int(row["ESR"]) if row["ESR"] else 0
            if wt > 0 and wagp > 1000 and esr in (1, 2, 4, 5):
                p_wages[p][0].append(wagp)
                p_wages[p][1].append(wt)

    # 5. Compute summary per PUMA and save CSV
    rows = []
    for p in sorted(active_pumas):
        d = h_data[p]
        if d["occ_units"] <= 0:
            continue
        med_rent = weighted_median(np.array(d["rent"]), np.array(d["rent_w"]))
        med_rent_rm = weighted_median(np.array(d["rent_rm"]), np.array(d["rent_rm_w"]))
        med_val = weighted_median(np.array(d["val"]), np.array(d["val_w"]))
        med_val_rm = weighted_median(np.array(d["val_rm"]), np.array(d["val_rm_w"]))
        med_inc = weighted_median(np.array(d["inc"]), np.array(d["inc_w"]))
        med_wage = weighted_median(np.array(p_wages[p][0]), np.array(p_wages[p][1]))
        mean_wage = float(np.average(p_wages[p][0], weights=p_wages[p][1])) if p_wages[p][0] else 0.0
        ppd = d["tot_people"] / d["occ_units"]
        rm_per_person = d["tot_rooms"] / max(1.0, d["tot_people"])
        vac_rate = d["vac_units"] / max(1.0, d["occ_units"] + d["vac_units"])
        mf_share = d["mf_units"] / d["occ_units"]
        rows.append({
            "puma": p,
            "name": puma_name_map.get(p, ""),
            "occ_units": round(d["occ_units"]),
            "med_rent": round(med_rent, 1),
            "med_rent_per_room": round(med_rent_rm, 1),
            "med_val": round(med_val),
            "med_val_per_room": round(med_val_rm),
            "med_inc": round(med_inc),
            "med_wage": round(med_wage),
            "mean_wage": round(mean_wage),
            "people_per_unit": round(ppd, 2),
            "rooms_per_person": round(rm_per_person, 2),
            "vac_rate": round(vac_rate, 4),
            "mf_share": round(mf_share, 3),
        })

    out_csv = OUT / "la_puma_truth.csv"
    with open(out_csv, "w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0].keys()))
        w.writeheader()
        w.writerows(rows)

    rows_by_rm = sorted(rows, key=lambda r: r["med_rent_per_room"], reverse=True)
    print(f"\nWrote {len(rows)} PUMAs to {out_csv}")
    print("\nTop 10 PUMAs by Median Rent per Room ($/room/mo):")
    for r in rows_by_rm[:10]:
        print(f"  {r['puma']}  ${r['med_rent_per_room']:5.0f}/rm  rent=${r['med_rent']:5.0f}  val=${r['med_val']/1000:5.0f}k  rm/p={r['rooms_per_person']:.2f}  mf={r['mf_share']*100:4.0f}%  {r['name'][:52]}")
    print("\nBottom 10 PUMAs by Median Rent per Room ($/room/mo):")
    for r in rows_by_rm[-10:]:
        print(f"  {r['puma']}  ${r['med_rent_per_room']:5.0f}/rm  rent=${r['med_rent']:5.0f}  val=${r['med_val']/1000:5.0f}k  rm/p={r['rooms_per_person']:.2f}  mf={r['mf_share']*100:4.0f}%  {r['name'][:52]}")
    ratios = [r["med_rent_per_room"] for r in rows_by_rm if r["med_rent_per_room"] > 0]
    print(f"\nLA Rent/Room spread: p90=${np.percentile(ratios, 90):.0f}, median=${np.median(ratios):.0f}, p10=${np.percentile(ratios, 10):.0f} (p90/p10 = {np.percentile(ratios, 90)/np.percentile(ratios, 10):.2f}x)")


if __name__ == "__main__":
    main()
