"""Refresh the coarse (GP-185) or refined (GP-186) layer in the offline LA map."""
import argparse
from pathlib import Path
import base64
import hashlib
import json
import math
import sys

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from basemap import places


def publish(split):
    root = Path(__file__).resolve().parents[3]
    target = root / "docs/simulation/transport-optimization/09-la-markets.html"
    source = root / "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
    stem = "gp185-map" if split is None else f"gp186-map-{split}"
    data = json.loads((root / f"tools/la-preview/out/{stem}.json").read_bytes())
    city = json.loads(source.read_bytes())
    assert hashlib.sha256(source.read_bytes()).hexdigest().upper() in data["input"]
    areas = data["areas"]
    if split is None:
        assert (data["blocks"], data["rounds"], data["sweeps"], data["settled"]) == (16, 4, 128, False)
        assert len(areas) == 140 and sum(a["side"] == 16 for a in areas) == 136
    else:
        assert data["blocks"] == 8 and data["splitAbove"] == split and data["sweeps"] == 16
        assert data["rounds"] == 30 or data["settled"]
        assert all(a["side"] in (1, 4, 8) for a in areas)
        assert all(a["residents"] + a["jobs"] <= split for a in areas if a["side"] == 8 and split)
    blocks, ordinary = set(), set()
    for a in areas:
        assert 0 <= a["local"] <= a["assigned"] + 1e-7
        for x, y, fine in a["cells"]:
            assert (x, y) not in blocks and fine
            assert a["x"] <= x < a["x"] + a["side"] and a["y"] <= y < a["y"] + a["side"]
            blocks.add((x, y))
            ordinary.update([fine] if fine > 0 else range(-fine, -fine + 4))
    assert len(blocks) == 12726 and blocks == {(p["x"]/256, p["y"]/256) for p in city["placements"]}
    assert ordinary == set(range(1, data["ordinary"]+1)) and data["ordinary"] == 5638
    html = target.read_text(encoding="utf-8")
    start = '<script id="data" type="application/json">'
    if split is None:
        for key, expected in (("local", 1050573.3024921229), ("assigned", 6252954.1679502055)):
            assert math.isclose(sum(a[key] for a in areas), expected, rel_tol=1e-10)
        data["places"] = [[name, round(x, 3), round(y, 3)] for name, x, y, _ in places]
        height = city["halfBlockAltitudes"]
        assert (height["columns"], height["rows"], height["step"]) == (513, 513, 128)
        metres = np.frombuffer(base64.b64decode(height["meters"]), "<f4")
        assert len(metres) == 513**2 and np.isfinite(metres).all()
        data["terrain"] = base64.b64encode(metres.round().astype("<i2").tobytes()).decode()
    else:
        base = json.loads(html.split(start)[1].split("</script>", 1)[0])
        highways = data.pop("highways")
        assert data["input"] == base["input"] and highways == base["highways"]
        assert sorted(c for a in areas for c in a["cells"]) == sorted(c for a in base["areas"] for c in a["cells"])
        for key in ("residents", "workers", "jobs"):
            assert math.isclose(sum(a[key] for a in areas), sum(a[key] for a in base["areas"]), rel_tol=1e-10)
        layer = "intermediate" if split == 200000 else "refined"
        start = f'<script id="{layer}" type="application/json">'
    before, rest = html.split(start)
    _, after = rest.split("</script>", 1)
    payload = json.dumps(data, separators=(",", ":"), allow_nan=False).replace("<", r"\u003c")
    target.write_text(before + start + payload + "</script>" + after, encoding="utf-8")
    print(f"{len(blocks)} blocks, {len(ordinary)} ordinary areas, {len(areas)} markets")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--split", type=int, help="GP-186 split threshold (0 for uniform eight-block roots)")
    publish(parser.parse_args().split)
