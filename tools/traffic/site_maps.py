"""Draw one-junction SVG schematics from a frozen Stage 7D topology export.

Usage:
  python tools/traffic/site_maps.py .godot/study-7d-investigation-ed77af7
"""

from __future__ import annotations

import html
import json
import math
import sys
from pathlib import Path


WIDTH, HEIGHT, MARGIN = 960, 620, 72
COLORS = {"road": "#718096", "focal": "#dc2626", "node": "#172554", "junction": "#7c3aed", "access": "#059669"}


def field(record: dict, pascal: str, camel: str):
    return record[pascal] if pascal in record else record[camel]


def main() -> None:
    if len(sys.argv) not in (2, 3):
        raise SystemExit(__doc__)
    root = Path(sys.argv[1])
    output = Path(sys.argv[2]) if len(sys.argv) == 3 else root / "site-maps"
    output.mkdir(parents=True, exist_ok=True)
    geometry = json.loads((root / "geometry.json").read_text(encoding="utf-8"))
    sites = json.loads((root / "sites.json").read_text(encoding="utf-8"))
    nodes = geometry.get("Nodes", geometry.get("nodes"))
    links = geometry.get("Links", geometry.get("links"))
    node_rows = {index: row for index, row in enumerate(nodes)}
    junction_nodes = {row["node"] for row in sites["junctions"]}
    written = []

    for site in sites["sites"]:
        focal = int(site["linkId"])
        selected = set(site["oneJunctionNeighborhoodLinks"])
        focal_edge = links[focal]
        local_node_ids = {field(links[index], "From", "from") for index in selected}
        local_node_ids |= {field(links[index], "To", "to") for index in selected}
        points = {node: (float(field(node_rows[node], "XCells", "x")),
                         float(field(node_rows[node], "YCells", "y"))) for node in local_node_ids}
        min_x, max_x = min(x for x, _ in points.values()), max(x for x, _ in points.values())
        min_y, max_y = min(y for _, y in points.values()), max(y for _, y in points.values())
        dx, dy = max(max_x - min_x, 1), max(max_y - min_y, 1)
        scale = min((WIDTH - 2 * MARGIN) / dx, (HEIGHT - 2 * MARGIN) / dy)
        origin_x = (WIDTH - dx * scale) / 2
        origin_y = (HEIGHT - dy * scale) / 2

        def xy(node: int) -> tuple[float, float]:
            x, y = points[node]
            return origin_x + (x - min_x) * scale, HEIGHT - origin_y - (y - min_y) * scale

        parts = [f'<svg xmlns="http://www.w3.org/2000/svg" width="{WIDTH}" height="{HEIGHT}" viewBox="0 0 {WIDTH} {HEIGHT}">',
                 '<defs><marker id="arrow" viewBox="0 0 10 10" refX="8" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M 0 0 L 10 5 L 0 10 z" fill="#52606d"/></marker><marker id="arrowFocal" viewBox="0 0 10 10" refX="8" refY="5" markerWidth="8" markerHeight="8" orient="auto-start-reverse"><path d="M 0 0 L 10 5 L 0 10 z" fill="#dc2626"/></marker></defs>',
                 '<rect width="100%" height="100%" fill="#ffffff"/>',
                 f'<text x="{MARGIN}" y="38" font-family="Segoe UI, sans-serif" font-size="24" font-weight="700">Link {focal} junction neighborhood</text>',
                 f'<text x="{MARGIN}" y="62" font-family="Segoe UI, sans-serif" font-size="14" fill="#475569">{field(focal_edge, "LengthMeters", "lengthMeters"):g} m · {field(focal_edge, "CapacityPerHour", "capacityPerHour") / 3600:g} veh/s · endpoints {field(focal_edge, "From", "from")} → {field(focal_edge, "To", "to")}</text>']

        for index in sorted(selected):
            edge = links[index]
            start = field(edge, "From", "from")
            end = field(edge, "To", "to")
            x1, y1 = xy(start)
            x2, y2 = xy(end)
            dx_line, dy_line = x2 - x1, y2 - y1
            length = max(math.hypot(dx_line, dy_line), 1)
            offset = 0 if index == focal else (2.5 if index % 2 else -2.5)
            ox, oy = -dy_line / length * offset, dx_line / length * offset
            x1, y1, x2, y2 = x1 + ox, y1 + oy, x2 + ox, y2 + oy
            color = COLORS["focal"] if index == focal else COLORS["road"]
            marker = "arrowFocal" if index == focal else "arrow"
            stroke = 6 if index == focal else 3
            parts.append(f'<line x1="{x1:.2f}" y1="{y1:.2f}" x2="{x2:.2f}" y2="{y2:.2f}" stroke="{color}" stroke-width="{stroke}" marker-end="url(#{marker})"/>')
            label_x, label_y = (x1 + x2) / 2, (y1 + y2) / 2 - 7
            parts.append(f'<text x="{label_x:.2f}" y="{label_y:.2f}" text-anchor="middle" font-family="Segoe UI, sans-serif" font-size="13" font-weight="600" fill="#1f2937">{index}</text>')

        access_nodes = set()
        for gate in site["sourceGates"]:
            access_nodes.update(gate["accessNodes"])
        for node, (x, y) in points.items():
            color = COLORS["junction"] if node in junction_nodes else COLORS["access"] if node in access_nodes else COLORS["node"]
            parts.append(f'<circle cx="{xy(node)[0]:.2f}" cy="{xy(node)[1]:.2f}" r="7" fill="{color}" stroke="white" stroke-width="2"/>')
            nx, ny = xy(node)
            parts.append(f'<text x="{nx + 9:.2f}" y="{ny - 9:.2f}" font-family="Segoe UI, sans-serif" font-size="12" fill="#334155">N{node}</text>')

        parts.extend([
            f'<circle cx="{MARGIN + 8}" cy="{HEIGHT - 46}" r="6" fill="{COLORS["focal"]}"/><text x="{MARGIN + 22}" y="{HEIGHT - 42}" font-family="Segoe UI, sans-serif" font-size="13">focal link</text>',
            f'<circle cx="{MARGIN + 135}" cy="{HEIGHT - 46}" r="6" fill="{COLORS["junction"]}"/><text x="{MARGIN + 149}" y="{HEIGHT - 42}" font-family="Segoe UI, sans-serif" font-size="13">signalized junction</text>',
            f'<circle cx="{MARGIN + 315}" cy="{HEIGHT - 46}" r="6" fill="{COLORS["access"]}"/><text x="{MARGIN + 329}" y="{HEIGHT - 42}" font-family="Segoe UI, sans-serif" font-size="13">block access node</text>',
            '<text x="72" y="594" font-family="Segoe UI, sans-serif" font-size="12" fill="#64748b">Directed links and endpoint coordinates are from the frozen city graph. IDs are not geographic coordinates; lane count is not inferred from drawing.</text>',
            '</svg>'])
        path = output / f"site-{focal}.svg"
        path.write_text("\n".join(parts), encoding="utf-8")
        written.append({"link": focal, "svg": path.name, "neighborLinkCount": len(selected),
                        "nodeCount": len(local_node_ids), "junctionNodes": sorted(local_node_ids & junction_nodes),
                        "accessNodes": sorted(local_node_ids & access_nodes)})

    (output / "index.json").write_text(json.dumps({"schema": "stage-7d-site-maps-v1", "sites": written}, indent=2), encoding="utf-8")
    print(json.dumps({"output": str(output), "sites": written}, indent=2))


if __name__ == "__main__":
    main()
