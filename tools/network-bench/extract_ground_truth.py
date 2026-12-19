"""Extract exact 2019 official ground-truth numbers from downloaded government spreadsheets:
1. FHWA Highway Statistics 2019 Table HM-71 (DFW, LA, NYC road-tier VMT)
2. UK DfT TRA0203 (2019 London / South East / East of England road-tier VMT)
3. UK DfT NTS0413 & NTS0409 (2018-2019 commuting duration & distance by region and mode)
4. ONS / VOA Private Rental Market Statistics 2019-20 (check LA match rate across our 143 London districts)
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
                row.extend([val] * min(rep, 40))
            if any(row):
                rows.append(row)
        sheets[name] = rows
    return sheets


def parse_fhwa_hm71():
    print("\n================ 1. FHWA 2019 TABLE HM-71 (DVMT BY FUNCTIONAL CLASS) ================")
    wb = xlrd.open_workbook(GT / "fhwa_2019_hm71.xls")
    print("  Sheets:", wb.sheet_names())
    sh = wb.sheet_by_index(0)
    for r in range(min(14, sh.nrows)):
        vals = [str(v).strip() for v in sh.row_values(r)]
        if any(vals):
            print(f"  r{r:2d}: {vals[:18]}")
    targets = ("Dallas", "Los Angeles", "Riverside", "Mission Viejo", "Oxnard", "New York", "Bridgeport", "New Haven", "Trenton", "Denton", "McKinney")
    print("\n  --- Matching Urbanized Areas ---")
    for r in range(sh.nrows):
        row = sh.row_values(r)
        s0 = " ".join(str(x).strip() for x in row[:4])
        if any(t.lower() in s0.lower() for t in targets):
            print(f"  r{r:3d}: {[round(x,1) if isinstance(x,float) else str(x).strip() for x in row[:20]]}")


def parse_dft_tra0203():
    print("\n================ 2. UK DfT TRA0203 (2019 KM BY ROAD CLASS & REGION) ================")
    p = next(GT.glob("tra0203*.ods"))
    sheets = read_ods(p)
    for sname, rows in sheets.items():
        if any(k in sname.lower() for k in ("cover", "note", "content")):
            continue
        print(f"  Sheet: {sname} ({len(rows)} rows)")
        for r in rows[:9]:
            print("   ", r[:15])
        for r in rows:
            s = " ".join(r[:4])
            if "2019" in s and any(reg in s for reg in ("London", "South East", "East of England", "England")):
                print("   2019:", r[:15])


def parse_dft_nts0413():
    print("\n================ 3. UK DfT NTS0413 (COMMUTING BY REGION, 2018-2019) ================")
    sheets = read_ods(GT / "nts0413.ods")
    for sname, rows in sheets.items():
        if any(k in sname.lower() for k in ("cover", "note", "content")):
            continue
        print(f"\n  Sheet: {sname} ({len(rows)} rows)")
        for r in rows[:8]:
            print("   ", r[:12])
        for r in rows:
            s = " ".join(r[:3])
            if "2018 to 2019" in s and any(reg in s for reg in ("London", "South East", "East of England", "England")):
                print("   2018-19:", r[:12])


def parse_dft_nts0409():
    print("\n================ 4. UK DfT NTS0409 (COMMUTING BY MODE, 2019) ================")
    sheets = read_ods(GT / "nts0409.ods")
    for sname, rows in sheets.items():
        if any(k in sname.lower() for k in ("cover", "note", "content")):
            continue
        print(f"\n  Sheet: {sname} ({len(rows)} rows)")
        for r in rows[:8]:
            print("   ", r[:12])
        for r in rows:
            s = " ".join(r[:3])
            if "2019" in s and "Commut" in " ".join(r[:4]):
                print("   2019:", r[:14])


def check_voa_match():
    print("\n================ 5. ONS/VOA RENTS vs OUR 143 LONDON MAP DISTRICTS ================")
    wb = xlrd.open_workbook(GT / "voa_rents_2019.xls")
    # Load Table 2.7 (All) and Table 2.4 (2-bed) and Table 2.3 (1-bed)
    def load_sheet(name):
        sh = wb.sheet_by_name(name)
        d = {}
        for r in range(7, sh.nrows):
            row = sh.row_values(r)
            area = str(row[3]).strip()
            med = row[7]
            if area and isinstance(med, (int, float)) and med > 0:
                norm = area.replace(" UA", "").strip().lower()
                d[norm] = float(med)
        return d
    t_all = load_sheet("Table 2.7")
    t_1b = load_sheet("Table 2.3")
    t_2b = load_sheet("Table 2.4")
    t_3b = load_sheet("Table 2.5")

    lads = []
    with open(ROOT / "tools" / "network-bench" / "out" / "london" / "london_puma_truth.csv") as f:
        for r in csv.DictReader(f):
            lads.append(r["puma"])

    matched, missing = 0, []
    for la in lads:
        k = la.lower().strip()
        if k in t_all or k.replace(", city of", "") in t_all or k.replace(" and ", " & ") in t_all:
            matched += 1
        else:
            missing.append(la)
    print(f"  Matched {matched}/{len(lads)} London map Local Authorities in VOA 2019-20!")
    if missing:
        print("  Missing:", missing)
    for sample in ("westminster", "camden", "tower hamlets", "croydon", "guildford", "reading", "cambridge", "brighton and hove"):
        print(f"  {sample:20s}: All=£{t_all.get(sample,0):.0f} | 1b=£{t_1b.get(sample,0):.0f} | 2b=£{t_2b.get(sample,0):.0f} | 3b=£{t_3b.get(sample,0):.0f}")


if __name__ == "__main__":
    parse_fhwa_hm71()
    parse_dft_tra0203()
    parse_dft_nts0413()
    parse_dft_nts0409()
    check_voa_match()
