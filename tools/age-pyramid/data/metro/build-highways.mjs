import { readFileSync, writeFileSync, existsSync } from "node:fs";

const GRID = new URL("../../src/metroGrid.json", import.meta.url);
const RAW = new URL("./tiger-roads.json", import.meta.url);
const OUT = new URL("../../src/highways.json", import.meta.url);
const METERS = 768;
const SOUTH = 33.34;
const NORTH = 35.18;
const LAT0 = (SOUTH + NORTH) / 2;
const SIMPLIFY_METERS = 40;
const CARRIAGEWAY_METERS = 100;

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

if (!existsSync(RAW) || !readFileSync(RAW, "utf8").includes('"limited"')) {
  const envelope = `${box.west},${box.south},${box.east},${box.north}`;
  const where = encodeURIComponent("RTTYP IN ('I','U','S')");
  const features = [];
  for (const layer of [2, 6]) {
    const url =
      "https://tigerweb.geo.census.gov/arcgis/rest/services/TIGERweb/Transportation/MapServer/" +
      `${layer}/query?where=${where}&geometry=${envelope}&geometryType=esriGeometryEnvelope` +
      "&inSR=4326&outSR=4326&spatialRel=esriSpatialRelIntersects&outFields=NAME,RTTYP&f=geojson";
    const response = await fetch(url, { headers: { "user-agent": "megablock-metro-map/1.0" } });
    if (!response.ok) throw new Error(`TIGER layer ${layer} returned ${response.status}`);
    const geojson = await response.json();
    if (!geojson.features) throw new Error(`TIGER layer ${layer} returned no features`);
    for (const feature of geojson.features) {
      feature.properties = { ...feature.properties, limited: layer === 2 };
      features.push(feature);
    }
  }
  writeFileSync(RAW, JSON.stringify({ features }));
}

const downloaded = JSON.parse(readFileSync(RAW, "utf8"));
const pieces = [];
for (const feature of downloaded.features ?? []) {
  const name = `${feature.properties?.RTTYP ?? ""} ${feature.properties?.NAME ?? ""}`.trim();
  const geometry = feature.geometry;
  if (!geometry) continue;
  const parts = geometry.type === "LineString" ? [geometry.coordinates] : geometry.coordinates;
  for (const part of parts ?? []) {
    const line = simplify(part.map(([lon, lat]) => project(lon, lat)), SIMPLIFY_METERS / METERS);
    if (line.length >= 2) pieces.push({ name, primary: feature.properties?.limited === true, line });
  }
}

const chains = collapseCarriageways(chainByName(pieces));
const primary = chains.filter((chain) => chain.primary).map((chain) => chain.line.flat());
const secondary = chains.filter((chain) => !chain.primary).map((chain) => chain.line.flat());
const dots = crossings(chains, 45 / METERS);
const payload = { primary, secondary, dots };
writeFileSync(OUT, JSON.stringify(payload));
console.log({
  segments: pieces.length,
  primary: primary.length,
  secondary: secondary.length,
  dots: dots.length,
  kilobytes: Math.round(Buffer.byteLength(JSON.stringify(payload)) / 1024),
});

function chainByName(segments) {
  const unused = new Set(segments.map((_, index) => index));
  const at = new Map();
  segments.forEach((segment, index) => {
    addEnd(at, segment.line[0], index);
    addEnd(at, segment.line[segment.line.length - 1], index);
  });
  const chains = [];
  for (const start of unused) {
    unused.delete(start);
    const segment = segments[start];
    const line = segment.line.map((point) => [...point]);
    extend(line, false, segment.name, segment.primary);
    extend(line, true, segment.name, segment.primary);
    chains.push({ name: segment.name, primary: segment.primary, line });
  }
  return chains;

  function extend(line, atEnd, name, primary) {
    for (;;) {
      const tip = atEnd ? line[line.length - 1] : line[0];
      const next = (at.get(keyOf(tip)) ?? []).find((index) => {
        if (!unused.has(index) || segments[index].name !== name || segments[index].primary !== primary) return false;
        const other = segments[index].line;
        return same(other[0], tip) || same(other[other.length - 1], tip);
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

function collapseCarriageways(chains) {
  const groups = new Map();
  for (const chain of chains) {
    const key = `${chain.primary}:${chain.name}`;
    const list = groups.get(key) ?? [];
    list.push(chain);
    groups.set(key, list);
  }
  const limit = CARRIAGEWAY_METERS / METERS;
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
  console.log({ mergedCarriageways: merged });
  return result;
}

function mostlyParallel(left, right, limit) {
  const shorter = left.length <= right.length ? left : right;
  const longer = shorter === left ? right : left;
  if (shorter.length < 2) return false;
  const step = Math.max(1, Math.floor(shorter.length / 30));
  let samples = 0;
  let near = 0;
  for (let index = 0; index < shorter.length; index += step) {
    samples += 1;
    if (closestOnPolyline(shorter[index], longer).distance <= limit) near += 1;
  }
  return samples > 0 && near / samples >= 0.55;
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

function crossings(chains, radius) {
  const hits = [];
  for (let left = 0; left < chains.length; left += 1) {
    for (let right = left + 1; right < chains.length; right += 1) {
      if (chains[left].name === chains[right].name) continue;
      const hit = crossingPoint(chains[left].line, chains[right].line, radius);
      if (hit) hits.push(hit);
    }
  }
  return clusterDots(hits, 100 / METERS);
}

function crossingPoint(left, right, radius) {
  let best = null;
  let bestDistance = radius;
  for (let i = 0; i < left.length - 1; i += 1) {
    for (let j = 0; j < right.length - 1; j += 1) {
      const hit = segmentHit(left[i], left[i + 1], right[j], right[j + 1]);
      if (!hit || hit.distance > bestDistance) continue;
      bestDistance = hit.distance;
      best = hit.point;
    }
  }
  return best;
}

function segmentHit(a, b, c, d) {
  const abx = b[0] - a[0];
  const aby = b[1] - a[1];
  const cdx = d[0] - c[0];
  const cdy = d[1] - c[1];
  const denom = abx * cdy - aby * cdx;
  if (Math.abs(denom) > 1e-9) {
    const t = ((c[0] - a[0]) * cdy - (c[1] - a[1]) * cdx) / denom;
    const u = ((c[0] - a[0]) * aby - (c[1] - a[1]) * abx) / denom;
    if (t >= 0 && t <= 1 && u >= 0 && u <= 1) return { distance: 0, point: [a[0] + abx * t, a[1] + aby * t] };
  }
  let best = null;
  for (const point of [a, b]) {
    const nearest = closestOnSegment(point, c, d);
    if (!best || nearest.distance < best.distance) best = nearest;
  }
  for (const point of [c, d]) {
    const nearest = closestOnSegment(point, a, b);
    if (!best || nearest.distance < best.distance) best = nearest;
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

function clusterDots(hits, radius) {
  const parent = hits.map((_, index) => index);
  for (let left = 0; left < hits.length; left += 1) {
    for (let right = left + 1; right < hits.length; right += 1) {
      if (Math.hypot(hits[left][0] - hits[right][0], hits[left][1] - hits[right][1]) <= radius) union(parent, left, right);
    }
  }
  const groups = new Map();
  hits.forEach((hit, index) => {
    const cluster = find(parent, index);
    const group = groups.get(cluster) ?? { col: 0, row: 0, count: 0 };
    group.col += hit[0];
    group.row += hit[1];
    group.count += 1;
    groups.set(cluster, group);
  });
  return [...groups.values()].map((group) => [round(group.col / group.count), round(group.row / group.count)]);
}

function union(parent, left, right) {
  const a = find(parent, left);
  const b = find(parent, right);
  if (a !== b) parent[b] = a;
}

function find(parent, index) {
  let cursor = index;
  while (parent[cursor] !== cursor) cursor = parent[cursor];
  return cursor;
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
