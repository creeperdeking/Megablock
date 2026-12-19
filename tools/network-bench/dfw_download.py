"""Download Dallas-Fort Worth 2019 Census LODES8 (TX), ACS 2019 PUMS (TX), TIGER PUMAs, and OSM road/rail data into .godot/dfw-inputs/."""
import json
import math
import time
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
IN_DIR = ROOT / ".godot" / "dfw-inputs"
OUT_DIR = Path(__file__).resolve().parent / "out" / "dfw"

DFW_GRID = {
    "centerLat": 32.820,
    "centerLon": -97.000,
    "rotationDeg": 0.0,
    "blockMeters": 768.0,
    "gridSize": 256,
}


def compute_latlon_bbox():
    clat, clon = DFW_GRID["centerLat"], DFW_GRID["centerLon"]
    lat_scale = 110900.0
    lon_scale = 111320.0 * math.cos(math.radians(clat))
    half_m = 128.0 * 768.0
    dlat = half_m / lat_scale + 0.03
    dlon = half_m / lon_scale + 0.03
    return clat - dlat, clon - dlon, clat + dlat, clon + dlon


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


def fetch_overpass(query: str, dest: Path, min_bytes=50_000):
    if dest.exists() and dest.stat().st_size > min_bytes:
        print(f"  [cached] {dest.name} ({dest.stat().st_size / 1e6:.1f} MB)", flush=True)
        return
    if dest.exists():
        dest.unlink()
    endpoints = [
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
            if tmp.stat().st_size < min_bytes:
                head = tmp.read_bytes()[:200]
                tmp.unlink(missing_ok=True)
                raise RuntimeError(f"Small response: {head!r}")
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
    with open(OUT_DIR / "dfw_grid.json", "w") as f:
        json.dump(DFW_GRID, f, indent=2)

    s_lat, w_lon, n_lat, e_lon = compute_latlon_bbox()
    print(f"DFW grid bbox: lat [{s_lat:.3f}, {n_lat:.3f}], lon [{w_lon:.3f}, {e_lon:.3f}]", flush=True)

    print("\n=== 1. Census LODES8 2019 (TX) ===", flush=True)
    base = "https://lehd.ces.census.gov/data/lodes/LODES8/tx"
    download_file(f"{base}/tx_xwalk.csv.gz", IN_DIR / "tx_xwalk.csv.gz")
    download_file(f"{base}/wac/tx_wac_S000_JT01_2019.csv.gz", IN_DIR / "tx_wac_S000_JT01_2019.csv.gz")
    download_file(f"{base}/rac/tx_rac_S000_JT01_2019.csv.gz", IN_DIR / "tx_rac_S000_JT01_2019.csv.gz")
    download_file(f"{base}/od/tx_od_main_JT01_2019.csv.gz", IN_DIR / "tx_od_main_JT01_2019.csv.gz")

    print("\n=== 2. ACS 2019 1-Year PUMS & TIGER PUMAs (TX) ===", flush=True)
    download_file("https://www2.census.gov/programs-surveys/acs/data/pums/2019/1-Year/csv_htx.zip", IN_DIR / "csv_htx.zip")
    download_file("https://www2.census.gov/programs-surveys/acs/data/pums/2019/1-Year/csv_ptx.zip", IN_DIR / "csv_ptx.zip")
    download_file("https://www2.census.gov/geo/tiger/TIGER2019/PUMA/tl_2019_48_puma10.zip", IN_DIR / "tl_2019_48_puma10.zip")

    print("\n=== 3. OpenStreetMap Highways, Arterials & Rail (DFW) ===", flush=True)
    bbox = f"{s_lat:.4f},{w_lon:.4f},{n_lat:.4f},{e_lon:.4f}"
    fetch_overpass(
        f"[out:json][timeout:180];(way[\"highway\"~\"^(motorway|motorway_link)$\"]({bbox}););out body geom;",
        IN_DIR / "dfw_highways.json",
    )
    time.sleep(2)
    fetch_overpass(
        f"[out:json][timeout:180];(way[\"highway\"~\"^(trunk|trunk_link|primary)$\"]({bbox}););out body geom;",
        IN_DIR / "dfw_arterials.json",
    )
    time.sleep(2)
    fetch_overpass(
        (
            f"[out:json][timeout:60];("
            f"way[\"railway\"~\"^(subway|light_rail|tram)$\"]({bbox});"
            f"relation[\"route\"~\"^(train|light_rail|tram|subway)$\"][\"operator\"!~\"Amtrak\",i]({bbox});"
            f");(._;way(r)[\"railway\"]({bbox}););out body geom;"
        ),
        IN_DIR / "dfw_rail.json",
        min_bytes=20_000,
    )
    print("\nAll DFW 2019 raw inputs downloaded!", flush=True)


if __name__ == "__main__":
    main()
