"""Download remaining official UK & US ground-truth tables:
- DfT TRA0203 (km by road class & region: London, South East, East of England)
- DfT NTS0403, NTS0409, NTS0413 (commuting trips, miles, minutes by region & mode)
- FHWA Highway Statistics 2019 Table HM-71 (Urbanized area DVMT by functional class)
"""
import re
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT_DIR = ROOT / ".godot" / "ground-truth"
OUT_DIR.mkdir(parents=True, exist_ok=True)

HEADERS = {
    "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36",
    "Accept": "*/*",
}


def fetch_text(url: str, timeout: int = 30) -> str:
    req = urllib.request.Request(url, headers=HEADERS)
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        return resp.read().decode("utf-8", errors="ignore")


def download(url: str, dest: Path, timeout: int = 45) -> bool:
    if dest.exists() and dest.stat().st_size > 1000:
        print(f"  [cached] {dest.name} ({dest.stat().st_size:,} B)")
        return True
    print(f"  [fetch]  {url} -> {dest.name}", flush=True)
    req = urllib.request.Request(url, headers=HEADERS)
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            data = resp.read()
        if len(data) < 1000 or data[:15].lower().startswith(b"<!doctype html"):
            print(f"  [skip]   not a spreadsheet ({len(data)} B)")
            return False
        dest.write_bytes(data)
        print(f"  [ok]     {dest.name} ({len(data):,} B)", flush=True)
        return True
    except Exception as e:
        print(f"  [FAIL]   {url}: {e}", flush=True)
        return False


def find_links(html: str, pattern: str, base: str = "") -> list[str]:
    out, seen = [], set()
    for m in re.findall(r'href=["\']([^"\']+)["\']', html, flags=re.I):
        if re.search(pattern, m, flags=re.I):
            u = m if m.startswith("http") else (base + m)
            if u not in seen:
                seen.add(u)
                out.append(u)
    return out


def main():
    # 1. DfT TRA0203 (traffic by road class & region)
    print("\n=== 1. DfT TRA0203 (Traffic by Road Class & Region) ===", flush=True)
    html = fetch_text("https://www.gov.uk/government/statistical-data-sets/road-traffic-statistics-tra")
    for u in find_links(html, r"tra(0103|0202|0203).*\.(ods|xls|xlsx)", "https://www.gov.uk"):
        fname = u.split("/")[-1].split("?")[0]
        download(u, OUT_DIR / fname)

    # 2. DfT National Travel Survey (discover dataset pages via GOV.UK search API!)
    print("\n=== 2. DfT National Travel Survey (NTS0403, NTS0409, NTS0413, NTS0318) ===", flush=True)
    import json
    api_url = "https://www.gov.uk/api/search.json?q=nts0403+nts0413+nts0409&count=10"
    res = json.loads(fetch_text(api_url))
    pages = set()
    for r in res.get("results", []):
        lk = r.get("link", "")
        if "nts" in lk.lower() or "travel-survey" in lk.lower():
            pages.add("https://www.gov.uk" + lk)
    api_url2 = "https://www.gov.uk/api/search.json?q=nts0318+nts0303&count=10"
    res2 = json.loads(fetch_text(api_url2))
    for r in res2.get("results", []):
        lk = r.get("link", "")
        if "nts" in lk.lower():
            pages.add("https://www.gov.uk" + lk)
    print("  Discovered GOV.UK NTS pages:", sorted(pages))
    for p in sorted(pages):
        try:
            ph = fetch_text(p)
            for u in find_links(ph, r"nts(0403|0409|0413|0414|0318|0303).*\.(ods|xls|xlsx)", "https://www.gov.uk"):
                fname = u.split("/")[-1].split("?")[0]
                download(u, OUT_DIR / fname)
        except Exception as e:
            print(f"  Error on {p}: {e}")

    # 3. FHWA Highway Statistics 2019 Table HM-71 (try direct + Wayback Machine)
    print("\n=== 3. FHWA Highway Statistics 2019 Table HM-71 ===", flush=True)
    hm71_dest = OUT_DIR / "fhwa_2019_hm71.xls"
    for u in [
        "https://www.fhwa.dot.gov/policyinformation/statistics/2019/xls/hm71.xls",
        "https://web.archive.org/web/20230601000000if_/https://www.fhwa.dot.gov/policyinformation/statistics/2019/xls/hm71.xls",
        "https://web.archive.org/web/20220601000000if_/https://www.fhwa.dot.gov/policyinformation/statistics/2019/xls/hm71.xls",
        "https://web.archive.org/web/20230601000000if_/https://www.fhwa.dot.gov/policyinformation/statistics/2020/xls/hm71.xls",
    ]:
        if download(u, hm71_dest, timeout=25):
            break


if __name__ == "__main__":
    main()
