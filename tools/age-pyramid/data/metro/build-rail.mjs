import { readFileSync, writeFileSync, existsSync } from "node:fs";

const GRID = new URL("../../src/metroGrid.json", import.meta.url);
const RAW = new URL("./rail-raw.json", import.meta.url);
const OUT = new URL("../../src/railways.json", import.meta.url);
const METERS = 768;
const SOUTH = 33.34;
const NORTH = 35.18;
const LAT0 = (SOUTH + NORTH) / 2;
const SIMPLIFY_METERS = 40;
const TRACK_METERS = 45;

function mPerDegLat(lat) {
  const phi = (lat * Math.PI) / 180;
  return 111132.92 - 559.82 * Math.cos(2 * phi) + 1.175 * Math.cos(4 * phi);
}

function mPerDegLon(lat) {
  const phi = (lat * Math.PI) / 180;
  return 111412.84 * Math.cos(phi) - 93.5 * Math.cos(3 * phi);
}

const grid = JSON.parse(readFileSync(GRID, "utf8"));
const latScale = mPerDegLat(LAT0);
const lonScale = mPerDegLon(LAT0);

function project(lon, lat) {
  const east = (lon - grid.centerLon) * lonScale;
  const north = (lat - grid.centerLat) * latScale;
  const phi = (-grid.rotation * Math.PI) / 180;
  const cos = Math.cos(phi);
  const sin = Math.sin(phi);
  const col = (east * cos + north * sin) / METERS + grid.columns / 2 - 0.5;
  const row = (-east * sin + north * cos) / METERS + grid.rows / 2 - 0.5;
  return [round(col), round(row)];
}

function coverage() {
  let south = Infinity;
  let north = -Infinity;
  let west = Infinity;
  let east = -Infinity;
  for (const col of [0, grid.columns - 1]) {
    for (const row of [0, grid.rows - 1]) {
      const cx = col + 0.5 - grid.columns / 2;
      const ry = row + 0.5 - grid.rows / 2;
      const lat = grid.centerLat + (cx * grid.colNorth + ry * grid.rowNorth) / latScale;
      const lon = grid.centerLon + (cx * grid.colEast + ry * grid.rowEast) / lonScale;
      south = Math.min(south, lat);
      north = Math.max(north, lat);
      west = Math.min(west, lon);
      east = Math.max(east, lon);
    }
  }
  return { south, west, north, east };
}

const box = coverage();

if (!existsSync(RAW)) {
  const query = `
[out:json][timeout:180];
way["railway"~"^(rail|subway|light_rail)$"](${box.south},${box.west},${box.north},${box.east});
out geom;
`;
  const response = await fetch("https://overpass-api.de/api/interpreter", {
    method: "POST",
    headers: { "user-agent": "megablock-metro-map/1.0" },
    body: new URLSearchParams({ data: query }),
  });
  if (!response.ok) throw new Error(`Overpass returned ${response.status}`);
  writeFileSync(RAW, await response.text());
}

const osm = JSON.parse(readFileSync(RAW, "utf8"));
const pieces = [];
const skipped = { passenger: 0, other: 0 };
for (const way of osm.elements ?? []) {
  const tags = way.tags ?? {};
  const role = railRole(tags);
  if (!role || !way.geometry || way.geometry.length < 2) {
    if (tags.railway) skipped[role === null && isOtherPassenger(tags) ? "passenger" : "other"] += 1;
    continue;
  }
  const line = simplify(
    way.geometry.map((point) => project(point.lon, point.lat)),
    SIMPLIFY_METERS / METERS,
  );
  if (line.length < 2) continue;
  const name = tags.name || tags.ref || "";
  pieces.push({ name: name || `#${way.id}`, named: Boolean(name), role, line });
}

const chains = collapseTracks(chainRails(pieces));
const passenger = chains.filter((chain) => chain.role === "passenger").map((chain) => chain.line.flat());
const freight = chains.filter((chain) => chain.role === "freight").map((chain) => chain.line.flat());
const payload = { passenger, freight };
writeFileSync(OUT, JSON.stringify(payload));
console.log({
  ways: osm.elements?.length ?? 0,
  segments: pieces.length,
  passenger: passenger.length,
  freight: freight.length,
  skipped,
  kilobytes: Math.round(Buffer.byteLength(JSON.stringify(payload)) / 1024),
});

function railRole(tags) {
  const railway = tags.railway;
  if (!["rail", "subway", "light_rail"].includes(railway)) return null;
  if (tags.abandoned === "yes" || tags.razed === "yes" || tags.proposed === "yes") return null;
  if (/^(yard|siding|spur|crossover)$/.test(tags.service ?? "")) return null;
  const who = [tags.operator, tags.network, tags.owner, tags.name, tags.ref].filter(Boolean).join(" ");
  const metro = /metrolink|scrra|regional rail|metropolitan transportation|lacmta|metro rail/i.test(who);
  if (railway === "subway" || railway === "light_rail" || metro) return "passenger";
  if (tags.passenger === "yes" || tags.passenger === "designated") return null;
  if (tags.usage === "industrial" || tags.usage === "military" || tags.usage === "tourism") return null;
  return "freight";
}

function isOtherPassenger(tags) {
  return tags.passenger === "yes" || tags.passenger === "designated";
}

function chainRails(segments) {
  const unused = new Set(segments.map((_, index) => index));
  const at = new Map();
  segments.forEach((segment, index) => {
    if (!segment.named) return;
    addEnd(at, segment.line[0], index);
    addEnd(at, segment.line[segment.line.length - 1], index);
  });
  const chains = [];
  for (const start of unused) {
    unused.delete(start);
    const segment = segments[start];
    const line = segment.line.map((point) => [...point]);
    if (segment.named) {
      extend(line, false, segment);
      extend(line, true, segment);
    }
    chains.push({ role: segment.role, line });
  }
  return chains;

  function extend(line, atEnd, segment) {
    for (;;) {
      const tip = atEnd ? line[line.length - 1] : line[0];
      const next = (at.get(keyOf(tip)) ?? []).find((index) => {
        const other = segments[index];
        if (!unused.has(index) || !other.named || other.name !== segment.name || other.role !== segment.role) return false;
        return same(other.line[0], tip) || same(other.line[other.line.length - 1], tip);
      });
      if (next === undefined) return;
      unused.delete(next);
      const other = segments[next].line.map((point) => [...point]);
      if (!same(atEnd ? other[0] : other[other.length - 1], tip)) other.reverse();
      if (atEnd) line.push(...other.slice(1));
      else line.unshift(...other.slice(0, -1));
    }
  }
}

function collapseTracks(chains) {
  const groups = new Map();
  for (const chain of chains) {
    const list = groups.get(chain.role) ?? [];
    list.push(chain);
    groups.set(chain.role, list);
  }
  const limit = TRACK_METERS / METERS;
  const result = [];
  let merged = 0;
  for (const list of groups.values()) {
    const pool = list.map((chain) => ({ ...chain, line: chain.line.map((point) => [...point]) }));
    let changed = true;
    while (changed) {
      changed = false;
      for (let left = 0; left < pool.length && !changed; left += 1) {
        for (let right = left + 1; right < pool.length; right += 1) {
          if (!mostlyParallel(pool[left].line, pool[right].line, limit)) continue;
          pool[left] = { ...pool[left], line: centerline(pool[left].line, pool[right].line, limit) };
          pool.splice(right, 1);
          merged += 1;
          changed = true;
          break;
        }
      }
    }
    result.push(...pool);
  }
  console.log({ mergedTracks: merged });
  return result;
}

function mostlyParallel(left, right, limit) {
  const shorter = left.length <= right.length ? left : right;
  const longer = shorter === left ? right : left;
  if (shorter.length < 2) return false;
  const step = Math.max(1, Math.floor(shorter.length / 24));
  let samples = 0;
  let near = 0;
  for (let index = 0; index < shorter.length; index += step) {
    samples += 1;
    if (closestOnPolyline(shorter[index], longer).distance <= limit) near += 1;
  }
  return samples > 0 && near / samples >= 0.6;
}

function centerline(left, right, limit) {
  const spine = left.length >= right.length ? left : right;
  const other = spine === left ? right : left;
  const line = spine.map((point) => {
    const nearest = closestOnPolyline(point, other);
    if (nearest.distance > limit) return [point[0], point[1]];
    return [(point[0] + nearest.point[0]) / 2, (point[1] + nearest.point[1]) / 2];
  });
  return simplify(line, SIMPLIFY_METERS / METERS);
}

function closestOnPolyline(point, line) {
  let best = { distance: Infinity, point };
  for (let index = 0; index < line.length - 1; index += 1) {
    const nearest = closestOnSegment(point, line[index], line[index + 1]);
    if (nearest.distance < best.distance) best = nearest;
  }
  return best;
}

function closestOnSegment(point, start, end) {
  const dx = end[0] - start[0];
  const dy = end[1] - start[1];
  const length = dx * dx + dy * dy;
  const t = length === 0 ? 0 : Math.min(1, Math.max(0, ((point[0] - start[0]) * dx + (point[1] - start[1]) * dy) / length));
  const col = start[0] + dx * t;
  const row = start[1] + dy * t;
  return { distance: Math.hypot(point[0] - col, point[1] - row), point: [col, row] };
}

function addEnd(map, point, value) {
  const key = keyOf(point);
  const list = map.get(key);
  if (list) list.push(value);
  else map.set(key, [value]);
}

function keyOf(point) {
  return `${point[0]},${point[1]}`;
}

function same(left, right) {
  return left[0] === right[0] && left[1] === right[1];
}

function simplify(points, tolerance) {
  const unique = [];
  for (const point of points) {
    const previous = unique[unique.length - 1];
    if (!previous || !same(previous, point)) unique.push(point);
  }
  if (unique.length < 3) return unique;
  const keep = new Array(unique.length).fill(false);
  keep[0] = true;
  keep[unique.length - 1] = true;
  mark(0, unique.length - 1);
  return unique.filter((_, index) => keep[index]);

  function mark(start, end) {
    let farthest = 0;
    let index = -1;
    for (let cursor = start + 1; cursor < end; cursor += 1) {
      const distance = perpendicular(unique[cursor], unique[start], unique[end]);
      if (distance > farthest) {
        farthest = distance;
        index = cursor;
      }
    }
    if (index !== -1 && farthest > tolerance) {
      keep[index] = true;
      mark(start, index);
      mark(index, end);
    }
  }
}

function perpendicular(point, start, end) {
  const dx = end[0] - start[0];
  const dy = end[1] - start[1];
  const length = Math.hypot(dx, dy);
  if (length === 0) return Math.hypot(point[0] - start[0], point[1] - start[1]);
  return Math.abs(dx * (start[1] - point[1]) - dy * (start[0] - point[0])) / length;
}

function round(value) {
  return Math.round(value * 100) / 100;
}
