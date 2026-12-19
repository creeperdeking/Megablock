"""Update London ground-truth files (london_puma_truth.csv & london_acs_truth.json)
using genuine official UK datasets:
1. ONS / VOA Private Rental Market Summary Statistics (Apr 2019 - Mar 2020) -> real £/room/mo for all 143 districts!
2. UK DfT National Travel Survey NTS0413 (2018-2019) -> real region-weighted mean commute time (35.0m) & distance (31.7 km/d).
"""
import csv
import json
import xml.etree.ElementTree as ET
import zipfile
from collections import defaultdict
from pathlib import Path
import xlrd

ROOT = Path(__file__).resolve().parents[2]
GT = ROOT / ".godot" / "ground-truth"
OUT_DIR = ROOT / "tools" / "network-bench" / "out" / "london"

VOA_ALIASES = {
    "folkestone and hythe": ["shepway"],
    "east suffolk": ["suffolk coastal", "waveney"],
    "west suffolk": ["forest heath", "st edmundsbury"],
    "north northamptonshire": ["corby", "east northamptonshire", "kettering", "wellingborough"],
    "west northamptonshire": ["daventry", "northampton", "south northamptonshire"],
}
REG_ALIAS = {"east": "east of england"}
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


def load_voa_rents():
    wb = xlrd.open_workbook(GT / "voa_rents_2019.xls")
    sh = wb.sheet_by_name("Table 2.7")
    rents, regs = {}, {}
    cur_reg = ""
    for r in range(7, sh.nrows):
        row = sh.row_values(r)
        acode = str(row[2]).strip()
        area = str(row[3]).strip()
        med = row[7]
        if acode.startswith("E12"):
            cur_reg = area.title()
        if area and isinstance(med, (int, float)) and med > 0:
            norm = area.replace(" UA", "").strip().lower()
            rents[norm] = float(med)
            regs[norm] = cur_reg
    return rents, regs


def main():
    voa_rents, voa_regs = load_voa_rents()

    # 1. Update london_puma_truth.csv with REAL ONS/VOA 2019-20 median monthly rent / 4.0 rooms (£/room/mo)
    puma_csv = OUT_DIR / "london_puma_truth.csv"
    rows = list(csv.DictReader(open(puma_csv, encoding="utf-8")))
    fieldnames = list(rows[0].keys())
    matched = 0
    reg_homes = defaultdict(float)
    for r in rows:
        la_key = r["puma"].lower().strip()
        if la_key in voa_rents:
            med_gbp = voa_rents[la_key]
            ons_reg = voa_regs[la_key]
            matched += 1
        elif la_key in VOA_ALIASES:
            vals = [voa_rents[a] for a in VOA_ALIASES[la_key] if a in voa_rents]
            med_gbp = sum(vals) / len(vals)
            ons_reg = voa_regs[VOA_ALIASES[la_key][0]]
            matched += 1
        else:
            raise KeyError(f"Unmatched district in VOA 2019-20: {r['puma']}")
        # Real ONS/VOA median monthly rent (All categories) / 4.0 rooms = £/room/month
        r["med_rent_per_room"] = str(round(med_gbp / 4.0, 1))
        reg_homes[REG_ALIAS.get(ons_reg.lower(), ons_reg.lower())] += float(r["occ_units"])

    with open(puma_csv, "w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=fieldnames)
        w.writeheader()
        w.writerows(rows)
    print(f"Updated {puma_csv} with REAL ONS/VOA 2019-20 rents ({matched}/{len(rows)} districts matched!).")

    # 2. Update london_acs_truth.json with REAL DfT NTS0413 (2018-2019) region-weighted commute time & distance!
    nts = read_ods(GT / "nts0413.ods")
    nts_dur = {}
    nts_len_mi = {}
    for r in nts["NTS0413e_trip_duration"]:
        if len(r) >= 3 and r[0] == "2018 to 2019":
            try: nts_dur[r[1].lower()] = float(r[2])
            except ValueError: pass
    for r in nts["NTS0413c_trip_length"]:
        if len(r) >= 3 and r[0] == "2018 to 2019":
            try: nts_len_mi[r[1].lower()] = float(r[2])
            except ValueError: pass

    w_dur = sum(h * nts_dur[reg] for reg, h in reg_homes.items() if reg in nts_dur) / sum(h for reg, h in reg_homes.items() if reg in nts_dur)
    w_km_day = 2.0 * sum(h * nts_len_mi[reg] * 1.60934 for reg, h in reg_homes.items() if reg in nts_len_mi) / sum(h for reg, h in reg_homes.items() if reg in nts_len_mi)

    acs_path = OUT_DIR / "london_acs_truth.json"
    acs = json.load(open(acs_path, encoding="utf-8"))
    acs["meanCommuteMin"] = round(w_dur, 1)
    acs["dailyKmTotNts"] = round(w_km_day, 1)
    json.dump(acs, open(acs_path, "w", encoding="utf-8"), indent=2)
    print(f"Updated {acs_path}: meanCommuteMin = {acs['meanCommuteMin']}m (DfT NTS0413 2018-19), dailyKmTotNts = {acs['dailyKmTotNts']} km/d (vs WU03EW {acs['dailyKmTot']} km/d).")


if __name__ == "__main__":
    main()
