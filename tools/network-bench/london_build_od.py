"""Aggregate real UK 2011 Pre-COVID WU03EW MSOA x MSOA commute OD matrix onto Greater London quadtree zones."""
import array
import csv
import io
import json
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
IN_DIR = ROOT / ".godot" / "london-inputs"
OUT_DIR = Path(__file__).resolve().parent / "out" / "london"


def main():
    cell_to_zone = {}
    max_z = -1
    with open(OUT_DIR / "london_block_zones.csv") as f:
        for r in csv.DictReader(f):
            z = int(r["zone"])
            cell_to_zone[(int(r["bx"]), int(r["by"]))] = z
            if z > max_z:
                max_z = z
    n_zones = max_z + 1

    msoa_cells = json.load(open(OUT_DIR / "london_msoa_cells.json"))
    msoa_to_zone = {}
    for mcode, (cx, cy) in msoa_cells.items():
        z = cell_to_zone.get((cx, cy))
        if z is not None:
            msoa_to_zone[mcode] = z
    print(f"Mapped {len(msoa_to_zone):,} UK MSOAs onto {n_zones} London quadtree zones.", flush=True)

    mat = array.array("d", [0.0]) * (n_zones * n_zones)
    tot = 0.0
    with zipfile.ZipFile(IN_DIR / "wu03ew_msoa.zip") as zf:
        cname = next(n for n in zf.namelist() if n.lower().endswith(".csv"))
        with zf.open(cname) as f:
            reader = csv.reader(io.TextIOWrapper(f, encoding="utf-8-sig"))
            next(reader)
            for row in reader:
                zo = msoa_to_zone.get(row[0])
                if zo is None:
                    continue
                zd = msoa_to_zone.get(row[1])
                if zd is None:
                    continue
                # Sum all non-WFH commuters (Tube + Train + Bus + Moto + CarDrive + CarPass + Bike + Walk)
                c = float(row[4]) + float(row[5]) + float(row[6]) + float(row[8]) + float(row[9]) + float(row[10]) + float(row[11]) + float(row[12])
                if c > 0:
                    mat[zo * n_zones + zd] += c
                    tot += c

    out_bin = OUT_DIR / "london_lodes_od.bin"
    with open(out_bin, "wb") as f:
        mat.tofile(f)
    print(f"Wrote {out_bin} ({n_zones}x{n_zones}, {tot/1e6:.2f}M total UK commuters).", flush=True)


if __name__ == "__main__":
    main()
