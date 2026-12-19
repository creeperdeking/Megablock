"""Download official UK & US ground-truth datasets to replace estimated/proxy references:
1. ONS / VOA Private Rental Market Summary Statistics in England (Oct 2018 - Sep 2019)
2. FHWA Highway Statistics 2019 Table HM-71 (DVMT by Urbanized Area & Functional System)
3. UK DfT Road Traffic Estimates (TRA8901 / TRA8902 / TRA8904 - Traffic by LA & Road Class)
4. UK DfT National Travel Survey (NTS0403 / NTS0409 / NTS0413 / NTS0318 - Commute time & dist)
"""
import re
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT_DIR = ROOT / ".godot" / "ground-truth"
OUT_DIR.mkdir(parents=True, exist_ok=True)

HEADERS = {"User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) MegablockResearch/1.0"}


def fetch_text(url: str) -> str:
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=45) as resp:
        return resp.read().decode("utf-8", errors="ignore")


def download(url: str, dest: Path) -> bool:
    if dest.exists() and dest.stat().st_size > 1000:
        print(f"  [cached] {dest.name} ({dest.stat().st_size:,} B)")
        return True
    print(f"  [fetch]  {url} -> {dest.name}", flush=True)
    req = urllib.request.Request(url, headers=HEADERS)
    try:
        with urllib.request.urlopen(req, timeout=60) as resp:
            data = resp.read()
        dest.write_bytes(data)
        print(f"  [ok]     {dest.name} ({len(data):,} B)", flush=True)
        return True
    except Exception as e:
        print(f"  [FAIL]   {url}: {e}", flush=True)
        return False


def find_links(html: str, pattern: str, base: str = "") -> list[str]:
    matches = re.findall(r'href=["\']([^"\']+)["\']', html, flags=re.I)
    out = []
    seen = set()
    for m in matches:
        if re.search(pattern, m, flags=re.I):
            u = m if m.startswith("http") else (base + m)
            if u not in seen:
                seen.add(u)
                out.append(u)
    return out


def main():
    # 1. ONS / VOA Private Rental Market Summary Statistics (Oct 2018 - Sep 2019)
    print("\n=== 1. ONS / VOA Private Rental Market Statistics (2018-2019) ===", flush=True)
    ons_page = "https://www.ons.gov.uk/peoplepopulationandcommunity/housing/datasets/privaterentalmarketsummarystatisticsinengland"
    try:
        html = fetch_text(ons_page)
        xls_links = find_links(html, r"october2018toseptember2019.*\.(xls|xlsx)|april2019tomarch2020.*\.(xls|xlsx)", "https://www.ons.gov.uk")
        print(f"  Found {len(xls_links)} 2018-2020 VOA rent links:")
        for u in xls_links[:6]:
            print("   ", u)
        if xls_links:
            ext = ".xlsx" if xls_links[0].lower().endswith(".xlsx") else ".xls"
            download(xls_links[0], OUT_DIR / f"voa_rents_2019{ext}")
    except Exception as e:
        print(f"  ONS scrape error: {e}")

    # 2. FHWA Highway Statistics 2019 Table HM-71
    print("\n=== 2. FHWA Highway Statistics 2019 Table HM-71 ===", flush=True)
    hm71_page = "https://www.fhwa.dot.gov/policyinformation/statistics/2019/hm71.cfm"
    try:
        html = fetch_text(hm71_page)
        xls_links = find_links(html, r"hm71.*\.(xls|xlsx)", "https://www.fhwa.dot.gov/policyinformation/statistics/2019/")
        print(f"  Found {len(xls_links)} HM-71 links:", xls_links)
        if xls_links:
            u = xls_links[0]
            if not u.startswith("http"):
                u = "https://www.fhwa.dot.gov" + u
            ext = ".xlsx" if u.lower().endswith(".xlsx") else ".xls"
            download(u, OUT_DIR / f"fhwa_2019_hm71{ext}")
        else:
            download("https://www.fhwa.dot.gov/policyinformation/statistics/2019/xls/hm71.xls", OUT_DIR / "fhwa_2019_hm71.xls")
    except Exception as e:
        print(f"  FHWA scrape error: {e}")

    # 3. UK DfT Road Traffic Estimates (TRA8901, TRA8902, TRA8904, TRA8905, TRA0204)
    print("\n=== 3. UK DfT Road Traffic Statistics (TRA) ===", flush=True)
    tra_page = "https://www.gov.uk/government/statistical-data-sets/road-traffic-statistics-tra"
    try:
        html = fetch_text(tra_page)
        tra_links = find_links(html, r"(tra890[1245]|tra0204|tra0104|tra030[12]).*\.(ods|xls|xlsx|csv)", "https://www.gov.uk")
        print(f"  Found {len(tra_links)} TRA links:")
        for u in tra_links:
            fname = u.split("/")[-1].split("?")[0]
            print("   ", fname, "->", u)
            if any(k in fname.lower() for k in ("tra8901", "tra8902", "tra8904", "tra8905", "tra0204")):
                download(u, OUT_DIR / fname)
    except Exception as e:
        print(f"  DfT TRA scrape error: {e}")

    # 4. UK DfT National Travel Survey (NTS0403, NTS0409, NTS0413, NTS0318)
    print("\n=== 4. UK DfT National Travel Survey (NTS) ===", flush=True)
    for slug in ("nts04-trip-purposes", "nts03-modal-breakdown"):
        url = f"https://www.gov.uk/government/statistical-data-sets/{slug}"
        try:
            html = fetch_text(url)
            nts_links = find_links(html, r"nts(0403|0409|0412|0413|0414|0318|0319|0303|9903|9904).*\.(ods|xls|xlsx)", "https://www.gov.uk")
            print(f"  [{slug}] Found {len(nts_links)} links:")
            for u in nts_links:
                fname = u.split("/")[-1].split("?")[0]
                print("   ", fname)
                if any(k in fname.lower() for k in ("nts0403", "nts0409", "nts0413", "nts0318", "nts0303", "nts9903", "nts9904")):
                    download(u, OUT_DIR / fname)
        except Exception as e:
            print(f"  DfT NTS {slug} scrape error: {e}")


if __name__ == "__main__":
    main()
