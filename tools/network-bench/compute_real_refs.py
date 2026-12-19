"""Compute exact official 2019 ground-truth reference tables from:
1. FHWA Highway Statistics 2019 Table HM-71 (sheets A..H) -> DFW, LA, NYC road-tier VMT %
2. UK DfT TRA0203 (2019) -> London / South East / East of England road-tier VMT %
3. UK DfT NTS0413 (2018-2019) -> London / South East / East of England mean commuting time & distance
4. Real LODES 2019 OD matrices -> US metro total daily commute km/worker (Euclidean x 1.24 vs network)
"""
import csv
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path
import xlrd

ROOT = Path(__file__).resolve().parents[2]
GT = ROOT / ".godot" / "ground-truth"
NS = {
    "table": "urn:oasis:names:tc:opendocument:xmlns:table:1.0",
    "text": "urn:oasis:names:tc:opendocument:xmlns:text:1.0",
}


def read_ods(path: Path) -> dict[str, list[list[str]]]:
    with zipfile.ZipFile(path) as zf:
        root = ET.fromstring(zf.read("content.xml"))
    sheets = {}
    for tbl in root.findall(".//table:table", NS):
        name = tbl.attrib.get(f"{{{NS['table']}}}name", "")
        rows = []
        for tr in tbl.findall("table:table-row", NS):
            row = []
            for tc in tr.findall("table:table-cell", NS):
                rep = int(tc.attrib.get(f"{{{NS['table']}}}number-columns-repeated", "1"))
                ps = ["".join(p.itertext()).strip() for p in tc.findall("text:p", NS)]
                val = " ".join(x for x in ps if x)
                if rep > 50 and not val:
                    break
                row.extend([val] * min(rep, 45))
            if any(row):
                rows.append(row)
        sheets[name] = rows
    return sheets


def fhwa_hm71():
    print("\n================ 1. FHWA 2019 TABLE HM-71 ================")
    wb = xlrd.open_workbook(GT / "fhwa_2019_hm71.xls")
    # Inspect header on sheet 'A'
    shA = wb.sheet_by_name("A")
    for r in range(min(14, shA.nrows)):
        vals = [str(v).strip() for v in shA.row_values(r)]
        if any(vals):
            print(f"  A r{r:2d}: {vals[:22]}")

    metros = {
        "DFW": ["Dallas--Fort Worth--Arlington", "Denton--Lewisville", "McKinney"],
        "LA": ["Los Angeles--Long Beach--Anaheim", "Riverside--San Bernardino", "Mission Viejo--Lake Forest--San Clemente", "Oxnard", "Thousand Oaks", "Santa Clarita", "Lancaster--Palmdale"],
        "NYC": ["New York--Newark", "Bridgeport--Stamford", "New Haven", "Trenton", "Poughkeepsie--Newburgh"],
    }
    found = {k: [] for k in metros}
    for sname in ("A", "B", "C", "D", "E", "F", "G", "H"):
        sh = wb.sheet_by_name(sname)
        for r in range(sh.nrows):
            row = sh.row_values(r)
            name = str(row[0]).strip()
            if not name:
                continue
            for mk, patterns in metros.items():
                for pat in patterns:
                    # Match with flexible hyphens
                    n_norm = name.lower().replace("--", "-").replace("—", "-")
                    p_norm = pat.lower().replace("--", "-")
                    if n_norm.startswith(p_norm):
                        found[mk].append((sname, name, row))
    for mk, rows in found.items():
        print(f"\n  --- {mk} ({len(rows)} urbanized areas matched) ---")
        for sname, name, row in rows:
            nums = [round(x, 1) if isinstance(x, float) else str(x).strip() for x in row[:20]]
            print(f"    [{sname}] {nums}")


def dft_tra0203():
    print("\n================ 2. UK DfT TRA0203 (2019) ================")
    p = next(GT.glob("tra0203*.ods"))
    rows = read_ods(p)["TRA0203"]
    hdr = rows[4]
    idx2019 = next(i for i, h in enumerate(hdr) if h.startswith("2019"))
    print(f"  Header[0..7]={hdr[:8]}, col 2019={idx2019} ({hdr[idx2019]})")
    # Collect All-management, All-rural-urban rows by Region & Road Type
    by_reg = {}
    for r in rows[5:]:
        if len(r) <= idx2019:
            continue
        rt, mgmt, ru, reg, fmc = r[0], r[1], r[2], r[3], r[4]
        if mgmt == "All" and ru == "All" and (fmc.endswith("All") or fmc == reg or fmc == "London"):
            if reg in ("London", "South East", "East of England", "England"):
                val_s = r[idx2019].replace(",", "").strip()
                try:
                    val = float(val_s)
                except ValueError:
                    continue
                by_reg.setdefault(reg, {})[rt] = val
    for reg in ("London", "South East", "East of England", "England"):
        d = by_reg.get(reg, {})
        print(f"  {reg:18s}: {d}")

    # Weight London + South East + East of England by our London map's exact region homes!
    # Check our map's homes in London vs Outer South East/East
    gl_homes, outer_homes = 0.0, 0.0
    with open(ROOT / "tools" / "network-bench" / "out" / "london" / "london_puma_truth.csv") as f:
        for r in csv.DictReader(f):
            h = float(r["occ_units"])
            if "London" in r["region"]:
                gl_homes += h
            else:
                outer_homes += h
    print(f"  Our 200km London map homes: Greater London={gl_homes/1e6:.2f}M ({100*gl_homes/(gl_homes+outer_homes):.1f}%), Outer SE+East={outer_homes/1e6:.2f}M ({100*outer_homes/(gl_homes+outer_homes):.1f}%)")
    # In our 200km box, ~100% of Greater London, ~85% of South East, ~60% of East of England are inside the box
    # Compute combined VMT shares for London + 0.85*SE + 0.60*East
    for label, w_lon, w_se, w_ee in [("Greater London only", 1, 0, 0), ("200km Metro Box (Lon + 0.85 SE + 0.60 East)", 1.0, 0.85, 0.60), ("London + South East + East (100% each)", 1.0, 1.0, 1.0)]:
        mwy = w_lon * by_reg["London"].get("Motorway", 0) + w_se * by_reg["South East"].get("Motorway", 0) + w_ee * by_reg["East of England"].get("Motorway", 0)
        ar = w_lon * by_reg["London"].get("A road", 0) + w_se * by_reg["South East"].get("A road", 0) + w_ee * by_reg["East of England"].get("A road", 0)
        mn = w_lon * by_reg["London"].get("Minor road", 0) + w_se * by_reg["South East"].get("Minor road", 0) + w_ee * by_reg["East of England"].get("Minor road", 0)
        tot = mwy + ar + mn
        if tot > 0:
            print(f"  [{label}]: Motorway={100*mwy/tot:.1f}% | A-road={100*ar/tot:.1f}% | Minor={100*mn/tot:.1f}% (tot={tot:.1f}B vkm)")


def dft_nts0413():
    print("\n================ 3. UK DfT NTS0413 (2018-2019 COMMUTING BY REGION) ================")
    sheets = read_ods(GT / "nts0413.ods")
    for sname in ("NTS0413a_trips", "NTS0413b_distance", "NTS0413c_trip_length", "NTS0413d_time", "NTS0413e_trip_duration"):
        if sname not in sheets:
            continue
        rows = sheets[sname]
        print(f"  --- {sname}: {rows[0][0][:90]} ---")
        for r in rows:
            if len(r) >= 3 and r[0] == "2018 to 2019" and r[1] in ("London", "South East", "East of England", "England"):
                print(f"    {r[1]:18s}: Commuting = {r[2]}")

    # Check actual sheet names of nts0413.ods if different
    print("  All non-empty nts0413 sheets:", [k for k, v in sheets.items() if len(v) > 5])
    for sname, rows in sheets.items():
        if len(rows) <= 5 or any(x in sname.lower() for x in ("cover", "note", "content")):
            continue
        title = rows[0][0] if rows and rows[0] else ""
        if sname not in ("NTS0413a_trips", "NTS0413b_distance", "NTS0413c_trip_length", "NTS0413d_time", "NTS0413e_trip_duration"):
            print(f"  --- {sname}: {title[:95]} ---")
            for r in rows:
                if len(r) >= 3 and r[0] == "2018 to 2019" and r[1] in ("London", "South East", "East of England", "England"):
                    print(f"    {r[1]:18s}: Commuting = {r[2]}")


if __name__ == "__main__":
    fhwa_hm71()
    dft_tra0203()
    dft_nts0413()
