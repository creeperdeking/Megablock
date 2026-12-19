"""Download Greater London (200 km centered on City of London) UK ONS, Nomis 2011 Pre-COVID Census,
ONS 2019 HPSSA House Prices, MSOA/LSOA Centroids, and OSM roads & passenger rail into .godot/london-inputs/."""
import json
import math
import time
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
IN_DIR = ROOT / ".godot" / "london-inputs"
OUT_DIR = Path(__file__).resolve().parent / "out" / "london"

LONDON_GRID = {
    "centerLat": 51.513,
    "centerLon": -0.090,
    "rotationDeg": 0.0,
    "blockMeters": 768.0,
    "gridSize": 256,
}


def compute_latlon_bbox():
    clat, clon = LONDON_GRID["centerLat"], LONDON_GRID["centerLon"]
    lat_scale = 111260.0
    lon_scale = 111320.0 * math.cos(math.radians(clat))
    half_m = 128.0 * 768.0
    dlat = half_m / lat_scale + 0.03
    dlon = half_m / lon_scale + 0.04
    return clat - dlat, clon - dlon, clat + dlat, clon + dlon


def download_file(url: str, dest: Path, min_bytes=1000):
    if dest.exists() and dest.stat().st_size > min_bytes:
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


def fetch_arcgis_geojson(service_url: str, bbox: tuple[float, float, float, float], dest: Path):
    if dest.exists() and dest.stat().st_size > 10_000:
        print(f"  [cached] {dest.name} ({dest.stat().st_size / 1e6:.2f} MB)", flush=True)
        return
    s, w, n, e = bbox
    feats = []
    offset = 0
    page = 1000
    while True:
        params = {
            "where": "1=1",
            "geometry": f"{w},{s},{e},{n}",
            "geometryType": "esriGeometryEnvelope",
            "inSR": "4326",
            "spatialRel": "esriSpatialRelIntersects",
            "outFields": "*",
            "returnGeometry": "true",
            "outSR": "4326",
            "resultOffset": str(offset),
            "resultRecordCount": str(page),
            "f": "geojson",
        }
        url = f"{service_url}/0/query?{urllib.parse.urlencode(params)}"
        req = urllib.request.Request(url, headers={"User-Agent": "MegablockSimValidation/1.0"})
        with urllib.request.urlopen(req, timeout=90) as resp:
            chunk = json.loads(resp.read().decode("utf-8"))
        batch = chunk.get("features") or []
        if not batch:
            break
        feats.extend(batch)
        print(f"  [arcgis] {dest.name} offset={offset}: +{len(batch)} (total={len(feats)})", flush=True)
        if len(batch) < page and not (chunk.get("properties") or {}).get("exceededTransferLimit"):
            break
        offset += len(batch)
    with open(dest, "w", encoding="utf-8") as f:
        json.dump({"type": "FeatureCollection", "features": feats}, f)
    print(f"           saved {dest.name} ({dest.stat().st_size / 1e6:.2f} MB)", flush=True)


def fetch_overpass(query: str, dest: Path, min_bytes=50_000):
    if dest.exists() and dest.stat().st_size > min_bytes:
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
    with open(OUT_DIR / "london_grid.json", "w") as f:
        json.dump(LONDON_GRID, f, indent=2)

    s_lat, w_lon, n_lat, e_lon = compute_latlon_bbox()
    print(f"London grid bbox: lat [{s_lat:.3f}, {n_lat:.3f}], lon [{w_lon:.3f}, {e_lon:.3f}]", flush=True)

    print("\n=== 1. UK ONS 2011 MSOA & LSOA Population-Weighted Centroids ===", flush=True)
    fetch_arcgis_geojson(
        "https://services-eu1.arcgis.com/6BsumkdKnml1ntNV/arcgis/rest/services/2011_MSOA_Population_Weighted_Centroid/FeatureServer",
        (s_lat, w_lon, n_lat, e_lon),
        IN_DIR / "london_msoa_centroids.geojson",
    )
    fetch_arcgis_geojson(
        "https://services-eu1.arcgis.com/6BsumkdKnml1ntNV/arcgis/rest/services/2011_LSOA_Population_Weighted_Centroid/FeatureServer",
        (s_lat, w_lon, n_lat, e_lon),
        IN_DIR / "london_lsoa_centroids.geojson",
    )

    print("\n=== 2. UK Nomis 2011 Pre-COVID Census (Pop, Homes, Car Own, Modes, MSOA OD) & ONS HPSSA Prices ===", flush=True)
    nomis = "https://www.nomisweb.co.uk/output/census/2011"
    download_file(f"{nomis}/ks101ew_2011_oa.zip", IN_DIR / "ks101ew_2011_oa.zip")
    download_file(f"{nomis}/ks401ew_2011_oa.zip", IN_DIR / "ks401ew_2011_oa.zip")
    download_file(f"{nomis}/qs416ew_2011_oa.zip", IN_DIR / "qs416ew_2011_oa.zip")
    download_file(f"{nomis}/qs701ew_2011_oa.zip", IN_DIR / "qs701ew_2011_oa.zip")
    download_file(f"{nomis}/wu03ew_msoa.zip", IN_DIR / "wu03ew_msoa.zip", min_bytes=500_000)
    download_file(
        "https://www.ons.gov.uk/file?uri=/peoplepopulationandcommunity/housing/datasets/hpssadataset2medianhousepricebymsoaquarterlyrollingyear/current/hpssadataset2medianpricepaidbymsoa.zip",
        IN_DIR / "hpssa_msoa_prices.zip",
    )

    print("\n=== 3. OpenStreetMap Greater London Highways, Arterials & Passenger Rail ===", flush=True)
    bbox = f"{s_lat:.4f},{w_lon:.4f},{n_lat:.4f},{e_lon:.4f}"
    fetch_overpass(
        f"[out:json][timeout:180];(way[\"highway\"~\"^(motorway|motorway_link)$\"]({bbox}););out body geom;",
        IN_DIR / "london_highways.json",
    )
    time.sleep(2)
    fetch_overpass(
        f"[out:json][timeout:180];(way[\"highway\"~\"^(trunk|trunk_link|primary)$\"]({bbox}););out body geom;",
        IN_DIR / "london_arterials.json",
    )
    time.sleep(2)
    # Query ONLY passenger transit relations (Tube, DLR, Tramlink, Overground, National Rail commuter) + subway/light_rail/tram ways inside bbox!
    fetch_overpass(
        (
            f"[out:json][timeout:180];"
            f"relation[\"route\"~\"^(subway|light_rail|tram|train)$\"]({bbox})->.r;"
            f".r out body;"
            f"(way[\"railway\"~\"^(subway|light_rail|tram)$\"]({bbox});way(r.r)[\"railway\"]({bbox}););"
            f"out body geom;"
        ),
        IN_DIR / "london_rail.json",
        min_bytes=100_000,
    )
    print("\nAll Greater London raw inputs downloaded!", flush=True)


if __name__ == "__main__":
    main()
