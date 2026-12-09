import { spawnSync } from "node:child_process";
import { readFileSync, writeFileSync, existsSync } from "node:fs";
import { fileURLToPath } from "node:url";

const GRID = new URL("../../src/metroGrid.json", import.meta.url);
const RAW = new URL("./water-raw.json", import.meta.url);
const OUT = new URL("../../src/rivers.json", import.meta.url);
const METERS = 768;
const SOUTH = 33.34;
const NORTH = 35.18;
const LAT0 = (SOUTH + NORTH) / 2;
const SIMPLIFY_METERS = 40;
const BRIDGE_METERS = 400;
const RIVER_BRIDGE_METERS = 3200;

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
way["waterway"~"^(river|stream)$"](${box.south},${box.west},${box.north},${box.east});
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
for (const way of osm.elements ?? []) {
  const tags = way.tags ?? {};
  if (!["river", "stream"].includes(tags.waterway) || !way.geometry || way.geometry.length < 2) continue;
  const projected = simplify(
    way.geometry.map((point) => project(point.lon, point.lat)),
    SIMPLIFY_METERS / METERS,
  );
  const name = tags.name || "";
  for (const line of runsInside(projected)) {
    pieces.push({ name: name || `#${way.id}`, named: Boolean(name), kind: tags.waterway, line });
  }
}

const bridges = bridgeNamed(pieces);
const chains = chainNamed(pieces);
const MIN_STREAM_METERS = METERS * 2;
const rivers = chains.filter((chain) => chain.kind === "river").map((chain) => chain.line.flat());
const streams = chains
  .filter((chain) => chain.kind === "stream" && polylineMeters(chain.line) >= MIN_STREAM_METERS)
  .map((chain) => chain.line.flat());
const payload = { rivers, streams };
writeFileSync(OUT, JSON.stringify(payload));
console.log({
  ways: osm.elements?.length ?? 0,
  segments: pieces.length,
  rivers: rivers.length,
  streams: streams.length,
  bridges,
  kilobytes: Math.round(Buffer.byteLength(JSON.stringify(payload)) / 1024),
});

const flowed = spawnSync(process.execPath, [fileURLToPath(new URL("./flow-rivers.mjs", import.meta.url))], { stdio: "inherit" });
if (flowed.status) process.exit(flowed.status ?? 1);

function polylineMeters(line) {
  let total = 0;
  for (let index = 1; index < line.length; index += 1) {
    total += Math.hypot(line[index][0] - line[index - 1][0], line[index][1] - line[index - 1][1]);
  }
  return total * METERS;
}

function runsInside(line) {
  const runs = [];
  let run = [];
  for (const point of line) {
    if (inside(point, 1.5)) {
      run.push(point);
      continue;
    }
    if (run.length >= 2) runs.push(run);
    run = [];
  }
  if (run.length >= 2) runs.push(run);
  return runs;
}

function inside(point, margin) {
  return point[0] >= -margin && point[1] >= -margin && point[0] <= grid.columns + margin && point[1] <= grid.rows + margin;
}

function bridgeNamed(segments) {
  const groups = new Map();
  segments.forEach((segment, index) => {
    if (!segment.named) return;
    const list = groups.get(segment.name) || [];
    list.push(index);
    groups.set(segment.name, list);
  });
  let added = 0;
  for (const indexes of groups.values()) {
    const parent = indexes.map((_, index) => index);
    const find = (index) => {
      let root = index;
      while (parent[root] !== root) root = parent[root];
      parent[index] = root;
      return root;
    };
    const unite = (left, right) => {
      const leftRoot = find(left);
      const rightRoot = find(right);
      if (leftRoot !== rightRoot) parent[leftRoot] = rightRoot;
    };
    const at = new Map();
    indexes.forEach((segmentIndex, local) => {
      const line = segments[segmentIndex].line;
      for (const point of [line[0], line[line.length - 1]]) {
        const key = keyOf(point);
        const list = at.get(key) || [];
        list.push(local);
        at.set(key, list);
      }
    });
    for (const locals of at.values()) {
      for (let index = 1; index < locals.length; index += 1) unite(locals[0], locals[index]);
    }
    const tips = [];
    indexes.forEach((segmentIndex, local) => {
      const segment = segments[segmentIndex];
      for (const point of [segment.line[0], segment.line[segment.line.length - 1]]) {
        if ((at.get(keyOf(point)) || []).length === 1) tips.push({ local, point, kind: segment.kind });
      }
    });
    const used = new Set();
    for (let index = 0; index < tips.length; index += 1) {
      if (used.has(index)) continue;
      let best = Infinity;
      let partner = -1;
      for (let other = 0; other < tips.length; other += 1) {
        if (other === index || find(tips[index].local) === find(tips[other].local)) continue;
        const distance = Math.hypot(tips[index].point[0] - tips[other].point[0], tips[index].point[1] - tips[other].point[1]) * METERS;
        if (distance < best) {
          best = distance;
          partner = other;
        }
      }
      if (partner < 0 || used.has(partner) || find(tips[index].local) === find(tips[partner].local)) continue;
      const bothRivers = tips[index].kind === "river" && tips[partner].kind === "river";
      const limit = bothRivers ? RIVER_BRIDGE_METERS : BRIDGE_METERS;
      if (best > limit) continue;
      let back = Infinity;
      for (let other = 0; other < tips.length; other += 1) {
        if (other === partner || find(tips[partner].local) === find(tips[other].local)) continue;
        back = Math.min(
          back,
          Math.hypot(tips[partner].point[0] - tips[other].point[0], tips[partner].point[1] - tips[other].point[1]) * METERS,
        );
      }
      if (back + 0.5 < best) continue;
      used.add(index);
      used.add(partner);
      const kind = bothRivers || tips[index].kind === "river" || tips[partner].kind === "river" ? "river" : "stream";
      segments.push({
        name: segments[indexes[tips[index].local]].name,
        named: true,
        kind,
        line: [tips[index].point, tips[partner].point],
      });
      unite(tips[index].local, tips[partner].local);
      added += 1;
    }
  }
  return added;
}

function chainNamed(segments) {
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
    let kind = segment.kind;
    if (segment.named) {
      kind = extend(line, false, segment, kind);
      kind = extend(line, true, segment, kind);
    }
    chains.push({ kind, line });
  }
  return chains;

  function extend(line, atEnd, segment, kind) {
    for (;;) {
      const tip = atEnd ? line[line.length - 1] : line[0];
      const next = (at.get(keyOf(tip)) ?? []).find((index) => {
        const other = segments[index];
        if (!unused.has(index) || !other.named || other.name !== segment.name) return false;
        return same(other.line[0], tip) || same(other.line[other.line.length - 1], tip);
      });
      if (next === undefined) return kind;
      unused.delete(next);
      const other = segments[next].line.map((point) => [...point]);
      if (segments[next].kind === "river") kind = "river";
      if (!same(atEnd ? other[0] : other[other.length - 1], tip)) other.reverse();
      if (atEnd) line.push(...other.slice(1));
      else line.unshift(...other.slice(0, -1));
    }
  }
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
