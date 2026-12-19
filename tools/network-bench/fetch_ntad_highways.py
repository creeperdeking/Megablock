"""Fetch official US DOT FHWA National Highway System (NTAD) single-centerline Interstates & Freeways
(FCLASS IN (1, 2)) for NYC and DFW."""
import json
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
ENDPOINT = "https://services.arcgis.com/xOi1kZaI0eWDREZv/arcgis/rest/services/NTAD_National_Highway_System/FeatureServer/0/query"

CITIES = {
    "nyc": {
        "bbox": (-75.35, 39.75, -72.45, 41.95),
        "dest": ROOT / ".godot" / "nyc-inputs" / "nyc_ntad_freeways.geojson",
    },
    "dfw": {
        "bbox": (-98.15, 31.85, -95.85, 33.80),
        "dest": ROOT / ".godot" / "dfw-inputs" / "dfw_ntad_freeways.geojson",
    },
}


def fetch_city(name: str, bbox: tuple[float, float, float, float], dest: Path):
    dest.parent.mkdir(parents=True, exist_ok=True)
    w, s, e, n = bbox
    all_features = []
    offset = 0
    page_size = 1000
    while True:
        params = {
            "where": "FCLASS IN (1, 2)",
            "geometry": f"{w},{s},{e},{n}",
            "geometryType": "esriGeometryEnvelope",
            "inSR": "4326",
            "spatialRel": "esriSpatialRelIntersects",
            "outFields": "SIGN1,LNAME,FCLASS,THROUGH_LA,SPEED_LIMI,AADT",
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
        print(f"  [{name.upper()}] page offset={offset}: {len(feats)} segments (total={len(all_features)})", flush=True)
        if len(feats) < page_size:
            break
        offset += page_size

    out = {"type": "FeatureCollection", "features": all_features}
    with open(dest, "w", encoding="utf-8") as f:
        json.dump(out, f)
    print(f"[{name.upper()}] Saved {dest.name}: {len(all_features)} FHWA freeway segments ({dest.stat().st_size / 1e6:.2f} MB)", flush=True)


def main():
    for name, cfg in CITIES.items():
        fetch_city(name, cfg["bbox"], cfg["dest"])


if __name__ == "__main__":
    main()
