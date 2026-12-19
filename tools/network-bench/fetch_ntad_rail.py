"""Fetch official US DOT BTS National Transit Map (NTAD) fixed-guideway rail routes (GTFS single-centerlines)
for Los Angeles, Greater New York, and Dallas-Fort Worth."""
import json
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
ENDPOINT = "https://services.arcgis.com/xOi1kZaI0eWDREZv/arcgis/rest/services/NTAD_National_Transit_Map_Routes/FeatureServer/0/query"

CITIES = {
    "la": {
        "bbox": (-119.35, 33.10, -116.80, 34.95),
        "dest": ROOT / ".godot" / "la-inputs" / "la_ntad_rail.geojson",
    },
    "nyc": {
        "bbox": (-75.35, 39.75, -72.45, 41.95),
        "dest": ROOT / ".godot" / "nyc-inputs" / "nyc_ntad_rail.geojson",
    },
    "dfw": {
        "bbox": (-98.15, 31.85, -95.85, 33.80),
        "dest": ROOT / ".godot" / "dfw-inputs" / "dfw_ntad_rail.geojson",
    },
}


def fetch_city(name: str, bbox: tuple[float, float, float, float], dest: Path):
    dest.parent.mkdir(parents=True, exist_ok=True)
    w, s, e, n = bbox
    all_features = []
    offset = 0
    page_size = 500
    while True:
        params = {
            "where": "route_type IN ('0','1','2')",
            "geometry": f"{w},{s},{e},{n}",
            "geometryType": "esriGeometryEnvelope",
            "inSR": "4326",
            "spatialRel": "esriSpatialRelIntersects",
            "outFields": "route_id,agency_id,route_short_name,route_long_name,route_type,route_type_text,ntd_id,feed_id",
            "returnGeometry": "true",
            "outSR": "4326",
            "resultOffset": str(offset),
            "resultRecordCount": str(page_size),
            "f": "geojson",
        }
        url = f"{ENDPOINT}?{urllib.parse.urlencode(params)}"
        req = urllib.request.Request(url, headers={"User-Agent": "MegablockSimValidation/1.0"})
        with urllib.request.urlopen(req, timeout=90) as resp:
            chunk = json.loads(resp.read().decode("utf-8"))
        feats = chunk.get("features") or []
        all_features.extend(feats)
        print(f"  [{name.upper()}] page offset={offset}: {len(feats)} routes (total={len(all_features)})", flush=True)
        if len(feats) < page_size:
            break
        offset += page_size

    out = {"type": "FeatureCollection", "features": all_features}
    with open(dest, "w", encoding="utf-8") as f:
        json.dump(out, f)
    print(f"[{name.upper()}] Saved {dest.name}: {len(all_features)} GTFS rail routes ({dest.stat().st_size / 1e6:.2f} MB)", flush=True)


def main():
    for name, cfg in CITIES.items():
        fetch_city(name, cfg["bbox"], cfg["dest"])


if __name__ == "__main__":
    main()
