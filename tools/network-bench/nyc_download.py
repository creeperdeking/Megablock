"""Download Greater NYC 2019 Census LODES8, ACS 2019 PUMS, TIGER PUMAs, and OSM road/rail data into .godot/nyc-inputs/."""
import json
import math
import time
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
IN_DIR = ROOT / ".godot" / "nyc-inputs"
OUT_DIR = Path(__file__).resolve().parent / "out" / "nyc"

# Locked NYC grid parameters (West Bronx center, 28.9 deg clockwise rotation -> Manhattan avenues vertical!)
NYC_GRID = {
    "centerLat": 40.865,
    "centerLon": -73.905,
    "rotationDeg": 28.9,
    "blockMeters": 768.0,
    "gridSize": 256,
}

STATES = [
    ("ny", "36"),
    ("nj", "34"),
    ("ct", "09"),
]


def compute_latlon_bbox():
    clat, clon = NYC_GRID["centerLat"], NYC_GRID["centerLon"]
    theta = math.radians(NYC_GRID["rotationDeg"])
    lat_scale = 111050.0
    lon_scale = 111320.0 * math.cos(math.radians(clat))
    cx_e, cx_n = math.cos(theta), -math.sin(theta)
    ry_e, ry_n = -math.sin(theta), -math.cos(theta)
    lats, lons = [], []
    for c in (0, 256):
        for r in (0, 256):
            dc = (c - 128) * 768.0
            dr = (r - 128) * 768.0
            e = dc * cx_e + dr * ry_e
            n = dc * cx_n + dr * ry_n
            lats.append(clat + n / lat_scale)
            lons.append(clon + e / lon_scale)
    return min(lats) - 0.03, min(lons) - 0.03, max(lats) + 0.03, max(lons) + 0.03


def download_file(url: str, dest: Path):
    if dest.exists() and dest.stat().st_size > 1000:
        print(f"  [cached] {dest.name} ({dest.stat().st_size / 1e6:.1f} MB)", flush=True)
        return
    print(f"  [fetch]  {dest.name} <- {url}", flush=True)
    req = urllib.request.Request(url, headers={"User-Agent": "MegablockSimValidation/1.0"})
    tmp = dest.with_suffix(dest.suffix + ".part")
    with urllib.request.urlopen(req, timeout=180) as resp, open(tmp, "wb") as f:
        while True:
            chunk = resp.read(1 << 18)
            if not chunk:
                break
            f.write(chunk)
    tmp.replace(dest)
    print(f"           saved {dest.stat().st_size / 1e6:.1f} MB", flush=True)


def fetch_overpass(query: str, dest: Path):
    if dest.exists() and dest.stat().st_size > 200_000:
        print(f"  [cached] {dest.name} ({dest.stat().st_size / 1e6:.1f} MB)", flush=True)
        return
    if dest.exists():
        dest.unlink()
    endpoints = [
        "https://overpass-api.de/api/interpreter",
        "https://overpass-api.de/api/interpreter",
        "https://overpass.private.coffee/api/interpreter",
        "https://overpass-api.de/api/interpreter",
    ]
    data = urllib.parse.urlencode({"data": query}).encode("utf-8")
    for idx, ep in enumerate(endpoints):
        try:
            print(f"  [overpass] {dest.name} (try {idx + 1}) <- {ep}", flush=True)
            req = urllib.request.Request(ep, data=data, headers={"User-Agent": "MegablockSimValidation/1.0"})
            tmp = dest.with_suffix(dest.suffix + ".part")
            with urllib.request.urlopen(req, timeout=240) as resp, open(tmp, "wb") as f:
                while True:
                    chunk = resp.read(1 << 18)
                    if not chunk:
                        break
                    f.write(chunk)
            if tmp.stat().st_size < 200_000:
                head = tmp.read_bytes()[:200]
                tmp.unlink(missing_ok=True)
                raise RuntimeError(f"Suspiciously small response: {head!r}")
            tmp.replace(dest)
            print(f"             saved {dest.stat().st_size / 1e6:.1f} MB", flush=True)
            return
        except Exception as e:
            print(f"             failed on {ep}: {e}", flush=True)
            time.sleep(10)
    raise RuntimeError(f"Overpass query failed for {dest.name}")


def main():
    IN_DIR.mkdir(parents=True, exist_ok=True)
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    with open(OUT_DIR / "nyc_grid.json", "w") as f:
        json.dump(NYC_GRID, f, indent=2)

    s_lat, w_lon, n_lat, e_lon = compute_latlon_bbox()
    print(f"NYC grid bbox: lat [{s_lat:.3f}, {n_lat:.3f}], lon [{w_lon:.3f}, {e_lon:.3f}]", flush=True)

    # 1. LODES8 2019 (NY, NJ, CT)
    print("\n=== 1. Census LODES8 2019 (NY, NJ, CT) ===", flush=True)
    for st, _ in STATES:
        base = f"https://lehd.ces.census.gov/data/lodes/LODES8/{st}"
        download_file(f"{base}/{st}_xwalk.csv.gz", IN_DIR / f"{st}_xwalk.csv.gz")
        download_file(f"{base}/wac/{st}_wac_S000_JT01_2019.csv.gz", IN_DIR / f"{st}_wac_S000_JT01_2019.csv.gz")
        download_file(f"{base}/rac/{st}_rac_S000_JT01_2019.csv.gz", IN_DIR / f"{st}_rac_S000_JT01_2019.csv.gz")
        download_file(f"{base}/od/{st}_od_main_JT01_2019.csv.gz", IN_DIR / f"{st}_od_main_JT01_2019.csv.gz")
        download_file(f"{base}/od/{st}_od_aux_JT01_2019.csv.gz", IN_DIR / f"{st}_od_aux_JT01_2019.csv.gz")

    # 2. ACS 2019 1-Year PUMS + 2019 TIGER PUMA polygons (NY, NJ, CT)
    print("\n=== 2. ACS 2019 1-Year PUMS & TIGER PUMAs ===", flush=True)
    for st, fips in STATES:
        download_file(
            f"https://www2.census.gov/programs-surveys/acs/data/pums/2019/1-Year/csv_h{st}.zip",
            IN_DIR / f"csv_h{st}.zip",
        )
        download_file(
            f"https://www2.census.gov/programs-surveys/acs/data/pums/2019/1-Year/csv_p{st}.zip",
            IN_DIR / f"csv_p{st}.zip",
        )
        download_file(
            f"https://www2.census.gov/geo/tiger/TIGER2019/PUMA/tl_2019_{fips}_puma10.zip",
            IN_DIR / f"tl_2019_{fips}_puma10.zip",
        )

    # 3. OpenStreetMap Highways, Major Arterials (including bridges/tunnels), and Passenger Rail
    print("\n=== 3. OpenStreetMap Highways, Arterials & Rail ===", flush=True)
    bbox = f"{s_lat:.4f},{w_lon:.4f},{n_lat:.4f},{e_lon:.4f}"
    fetch_overpass(
        f"[out:json][timeout:180];(way[\"highway\"~\"^(motorway|motorway_link)$\"]({bbox}););out body geom;",
        IN_DIR / "nyc_highways.json",
    )
    time.sleep(2)
    fetch_overpass(
        f"[out:json][timeout:180];(way[\"highway\"~\"^(trunk|trunk_link|primary)$\"]({bbox}););out body geom;",
        IN_DIR / "nyc_arterials.json",
    )
    time.sleep(2)
    fetch_overpass(
        f"[out:json][timeout:180];(way[\"railway\"~\"^(subway|light_rail|rail)$\"]({bbox}););out body geom;",
        IN_DIR / "nyc_rail.json",
    )
    print("\nAll NYC 2019 raw inputs downloaded!", flush=True)


if __name__ == "__main__":
    main()
