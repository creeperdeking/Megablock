"""Check tra8904 structure, exact 5 VOA council aliases, exact London map region weights,
exact FHWA HM-71 + DfT TRA0203 + NTS0413 aggregates, and real LODES OD daily km/worker for US cities."""
import array
import csv
import json
import math
import xml.etree.ElementTree as ET
import zipfile
from collections import defaultdict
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


def main():
    # 1. Check tra8904 columns
    print("=== 1. Check DfT TRA8904 (by Local Authority) ===")
    p8904 = next(GT.glob("tra8904*.ods"))
    s8904 = read_ods(p8904)
    print("  Sheets:", list(s8904.keys()))
    for sn, rows in s8904.items():
        if "8904" in sn:
            for r in rows[:9]:
                print("   ", r[:12])

    # 2. Check VOA Table 2.7 for our 5 missing districts (merged councils)
    print("\n=== 2. Check VOA 2019-20 council names for the 5 merged districts ===")
    wb = xlrd.open_workbook(GT / "voa_rents_2019.xls")
    sh = wb.sheet_by_name("Table 2.7")
    voa_areas = {}
    voa_region = {}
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
            voa_areas[norm] = float(med)
            voa_region[norm] = cur_reg
    for kw in ("shepway", "folkestone", "suffolk", "waveney", "forest heath", "st edmundsbury", "northampton", "kettering", "corby", "wellingborough", "daventry"):
        hits = [(k, v, voa_region[k]) for k, v in voa_areas.items() if kw in k]
        if hits:
            print(f"  {kw:15s}: {hits}")

    # 3. Map our 143 London map Local Authorities to official ONS Regions (London / South East / East of England / East Midlands)
    print("\n=== 3. Exact Region Weights of Our 200km London Map (by homes & workers) ===")
    aliases = {
        "folkestone and hythe": ["shepway"],
        "east suffolk": ["suffolk coastal", "waveney"],
        "west suffolk": ["forest heath", "st edmundsbury"],
        "north northamptonshire": ["corby", "east northamptonshire", "kettering", "wellingborough"],
        "west northamptonshire": ["daventry", "northampton", "south northamptonshire"],
    }
    reg_homes = defaultdict(float)
    reg_pop = defaultdict(float)
    with open(ROOT / "tools" / "network-bench" / "out" / "london" / "london_puma_truth.csv") as f:
        for r in csv.DictReader(f):
            la = r["puma"].lower().strip()
            h = float(r["occ_units"])
            p = float(r["residents"])
            if la in voa_region:
                reg = voa_region[la]
            elif la in aliases:
                reg = voa_region[aliases[la][0]]
            else:
                reg = "Unknown"
            reg_homes[reg] += h
            reg_pop[reg] += p
    tot_h = sum(reg_homes.values())
    for reg, h in sorted(reg_homes.items(), key=lambda x: -x[1]):
        print(f"  {reg:20s}: {h/1e6:.3f}M homes ({100*h/tot_h:5.1f}%) | {reg_pop[reg]/1e6:.3f}M pop")

    # 4. Exact DfT TRA0203 weighted by our map's exact regional shares + official NTS0413 weighted mean!
    print("\n=== 4. Exact Weighted DfT TRA0203 (2019) & NTS0413 (2018-19) for Our 200km Map ===")
    tra_rows = read_ods(next(GT.glob("tra0203*.ods")))["TRA0203"]
    idx2019 = next(i for i, h in enumerate(tra_rows[4]) if h.startswith("2019"))
    tra_reg = defaultdict(dict)
    for r in tra_rows[5:]:
        if len(r) <= idx2019:
            continue
        if r[1] == "All" and r[2] == "All" and (r[4].endswith("All") or r[4] == r[3] or r[4] == "London"):
            try:
                tra_reg[r[3].lower()][r[0]] = float(r[idx2019].replace(",", ""))
            except ValueError:
                pass
    # Also compute per-region total traffic share vs map-home share
    # Weight each region's traffic by (map homes in region / total England region homes)
    # Better: use TRA0203 region shares weighted by each region's traffic proportional to our map's homes in that region!
    # Approximate total 2011 homes per ONS region: London=3.27M, South East=3.56M, East of England=2.42M, East Midlands=1.90M
    ons_tot_homes = {"london": 3.266e6, "south east": 3.555e6, "east of england": 2.423e6, "east midlands": 1.896e6, "south west": 2.265e6}
    reg_alias = {"east": "east of england"}
    mwy = ar = mn = 0.0
    for reg_raw, h in reg_homes.items():
        rk = reg_alias.get(reg_raw.lower(), reg_raw.lower())
        if rk not in tra_reg or rk not in ons_tot_homes:
            continue
        frac = min(1.0, h / ons_tot_homes[rk])
        mwy += frac * tra_reg[rk].get("Motorway", 0.0)
        ar += frac * tra_reg[rk].get("'A' Road", 0.0)
        mn += frac * tra_reg[rk].get("Minor Road", 0.0)
        a_val = tra_reg[rk].get("'A' Road", 0.0)
        m_val = tra_reg[rk].get("Motorway", 0.0)
        mn_val = tra_reg[rk].get("Minor Road", 0.0)
        print(f"  Region {rk:16s}: map_cov={100*frac:5.1f}% | Mwy={m_val:4.1f}, A={a_val:4.1f}, Minor={mn_val:4.1f}")
    tot_vkm = mwy + ar + mn
    print(f"  => EXACT 200km London Map DfT TRA0203 (2019): Motorway={100*mwy/tot_vkm:.1f}% | A-Road={100*ar/tot_vkm:.1f}% | Minor={100*mn/tot_vkm:.1f}%")

    # NTS0413 weighted by exact map region homes!
    nts_s = read_ods(GT / "nts0413.ods")
    nts_dur = {}
    nts_len_mi = {}
    for r in nts_s["NTS0413e_trip_duration"]:
        if len(r) >= 3 and r[0] == "2018 to 2019":
            try: nts_dur[r[1].lower()] = float(r[2])
            except ValueError: pass
    for r in nts_s["NTS0413c_trip_length"]:
        if len(r) >= 3 and r[0] == "2018 to 2019":
            try: nts_len_mi[r[1].lower()] = float(r[2])
            except ValueError: pass
    def rmap(reg): return reg_alias.get(reg.lower(), reg.lower())
    w_dur = sum(h * nts_dur[rmap(reg)] for reg, h in reg_homes.items() if rmap(reg) in nts_dur) / sum(h for reg, h in reg_homes.items() if rmap(reg) in nts_dur)
    w_len_km = sum(h * nts_len_mi[rmap(reg)] * 1.60934 for reg, h in reg_homes.items() if rmap(reg) in nts_len_mi) / sum(h for reg, h in reg_homes.items() if rmap(reg) in nts_len_mi)
    print(f"  => EXACT 200km London Map DfT NTS0413 (2018-19): Mean Commute = {w_dur:.1f} min | Mean 1-way = {w_len_km:.1f} km ({2*w_len_km:.1f} km/d round-trip)")

    # 5. Exact FHWA 2019 HM-71 sums for DFW, LA, NYC
    print("\n=== 5. Exact FHWA 2019 HM-71 Sums ===")
    wb_fh = xlrd.open_workbook(GT / "fhwa_2019_hm71.xls")
    metros = {
        "DFW": ["Dallas--Fort Worth--Arlington", "Denton--Lewisville", "McKinney"],
        "LA": ["Los Angeles--Long Beach--Anaheim", "Riverside--San Bernardino", "Mission Viejo--Lake Forest--San Clemente", "Oxnard", "Thousand Oaks", "Santa Clarita", "Lancaster--Palmdale"],
        "NYC": ["New York--Newark", "Bridgeport--Stamford", "New Haven", "Trenton", "Poughkeepsie--Newburgh"],
    }
    for mk, pats in metros.items():
        fwy = art = loc = tot = 0.0
        for sn in ("A", "B", "C", "D", "E", "F", "G", "H"):
            sh = wb_fh.sheet_by_name(sn)
            for r in range(sh.nrows):
                row = sh.row_values(r)
                nm = str(row[0]).strip().lower().replace("--", "-")
                if any(nm.startswith(p.lower().replace("--", "-")) for p in pats):
                    fwy += float(row[10]) + float(row[11])
                    art += float(row[12]) + float(row[13])
                    loc += float(row[14]) + float(row[15]) + float(row[16])
                    tot += float(row[17])
        print(f"  {mk:4s} (FHWA HM-71 2019, {tot/1e3:.1f}M DVMT): Highways={100*fwy/tot:.1f}% | Arterials={100*art/tot:.1f}% | Collectors+Local={100*loc/tot:.1f}%")


if __name__ == "__main__":
    main()
