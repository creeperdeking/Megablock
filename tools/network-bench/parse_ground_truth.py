"""Parse official UK ground-truth spreadsheets (ONS/VOA rents, DfT TRA0203, DfT NTS0413/0409/0318)
and inspect their exact 2019 pre-COVID numbers."""
import re
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path
import xlrd

ROOT = Path(__file__).resolve().parents[2]
GT = ROOT / ".godot" / "ground-truth"

NS = {
    "table": "urn:oasis:names:tc:opendocument:xmlns:table:1.0",
    "text": "urn:oasis:names:tc:opendocument:xmlns:text:1.0",
    "office": "urn:oasis:names:tc:opendocument:xmlns:office:1.0",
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
                row.extend([val] * min(rep, 30))
            if any(row):
                rows.append(row)
        sheets[name] = rows
    return sheets


def inspect_voa():
    print("\n================ 1. ONS/VOA PRIVATE RENTS (2019-20) ================")
    wb = xlrd.open_workbook(GT / "voa_rents_2019.xls")
    c = wb.sheet_by_name("Contents")
    for r in range(c.nrows):
        vals = [str(v).strip() for v in c.row_values(r) if str(v).strip()]
        if vals:
            print("  ", " | ".join(vals))
    # Print header & sample of Table 2.7 (All categories) and Table 2.3 (Two bedrooms)
    for tname in ("Table 2.7", "Table 2.3", "Table 2.4"):
        sh = wb.sheet_by_name(tname)
        print(f"\n  --- {tname} ---")
        for r in range(min(12, sh.nrows)):
            vals = [str(v).strip() for v in sh.row_values(r)]
            if any(vals):
                print(f"    r{r}: {vals[:10]}")
        for r in range(sh.nrows):
            row = [str(v).strip() for v in sh.row_values(r)]
            if any(x in ("Westminster", "Camden", "Croydon", "Reading", "Guildford") for x in row[:4]):
                print(f"    sample: {row[:10]}")


def inspect_tra0203():
    print("\n================ 2. UK DfT TRA0203 (2019 ROAD-CLASS VMT BY REGION) ================")
    p = next(GT.glob("tra0203*.ods"), None) or next(GT.glob("tra0103*.ods"), None)
    if not p:
        print("  Missing tra0203/tra0103!")
        return
    print("  File:", p.name)
    sheets = read_ods(p)
    print("  Sheets:", list(sheets.keys()))
    for sname, rows in sheets.items():
        if sname.lower() in ("cover_sheet", "notes", "contents"):
            continue
        print(f"\n  --- Sheet: {sname} ({len(rows)} rows) ---")
        for r in rows[:12]:
            print("   ", r[:12])
        # Find 2019 rows for London, South East, East of England
        for r in rows:
            s = " ".join(r[:5])
            if "2019" in s and any(reg in s for reg in ("London", "South East", "East of England", "Great Britain", "England")):
                print("    2019:", r[:12])


def inspect_nts():
    print("\n================ 3. UK DfT NTS (2019 COMMUTING DURATION & DISTANCE) ================")
    for fname in ("nts0413.ods", "nts0409.ods", "nts0403.ods", "nts0318.ods"):
        p = GT / fname
        if not p.exists():
            continue
        sheets = read_ods(p)
        print(f"\n  File: {fname} | Sheets: {list(sheets.keys())}")
        for sname, rows in sheets.items():
            if any(k in sname.lower() for k in ("cover", "note", "content")):
                continue
            print(f"    --- {sname} ({len(rows)} rows) ---")
            for r in rows[:8]:
                print("     ", r[:10])
            hits = 0
            for r in rows:
                s = " ".join(r[:5])
                if ("Commut" in s or "London" in s or "South East" in s) and ("2019" in s or "2018" in s or "2017" in s):
                    print("      HIT:", r[:12])
                    hits += 1
                    if hits >= 15:
                        break


if __name__ == "__main__":
    inspect_voa()
    inspect_tra0203()
    inspect_nts()
