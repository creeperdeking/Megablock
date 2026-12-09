import { readFileSync, writeFileSync, readdirSync } from "node:fs";
import { join } from "node:path";

// NHDPlus HR network flowlines (National Map layer NetworkNHDFlowline) whose
// gage-adjusted mean annual flow, QEMA, is at least 300 liters per second.
// Pages are GeoJSON from
// https://hydro.nationalmap.gov/arcgis/rest/services/NHDPlus_HR/MapServer/3/query
// with where=qema>=3.53147, which still includes this higher cutoff.
// The file is a graph: nodes are confluences and ends, and each edge is one
// reach from upstream to downstream with its mean annual flow in liters per
// second. Coordinates use the elevation block frame. Pipelines and coastline
// are left out.

const GRID = new URL("../../src/metroGrid.json", import.meta.url);
const SOURCE = new URL("../../src/rivers.json", import.meta.url);
const GAME = new URL("../../../../data/terrain/rivers.json", import.meta.url);
const METERS = 768;
const SOUTH = 33.34;
const NORTH = 35.18;
const LAT0 = (SOUTH + NORTH) / 2;
const LITERS_PER_CFS = 28.316846592;
const MIN_CFS = 300 / LITERS_PER_CFS;
const SIMPLIFY_METERS = 40;
const MARGIN = 1.5;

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
const min = -MARGIN;
const maxX = grid.columns + MARGIN;
const maxY = grid.rows + MARGIN;

function project(lon, lat) {
  const east = (lon - grid.centerLon) * lonScale;
  const north = (lat - grid.centerLat) * latScale;
  const phi = (-grid.rotation * Math.PI) / 180;
  const cos = Math.cos(phi);
  const sin = Math.sin(phi);
  const col = (east * cos + north * sin) / METERS + grid.columns / 2 - 0.5;
  const row = (-east * sin + north * cos) / METERS + grid.rows / 2 - 0.5;
  return [col, row];
}

function round(value) {
  return Math.round(value * 100) / 100;
}

function same(left, right) {
  return left[0] === right[0] && left[1] === right[1];
}

function keyOf(point) {
  return `${point[0]},${point[1]}`;
}

const pages = readdirSync(process.argv[2]).filter((name) => name.endsWith(".geojson"));
const reaches = [];
let dropped = 0;
for (const name of pages) {
  const page = JSON.parse(readFileSync(join(process.argv[2], name), "utf8"));
  for (const feature of page.features ?? []) {
    const flow = feature.properties?.qema;
    const code = Math.floor((feature.properties?.fcode ?? 0) / 100);
    if (flow == null || flow < MIN_CFS || code === 428 || code === 566) {
      dropped += 1;
      continue;
    }
    const coordinates = feature.geometry?.coordinates;
    if (!coordinates || coordinates.length < 2) continue;
    const projected = coordinates.map(([lon, lat]) => project(lon, lat));
    const litersPerSecond = Math.round(flow * LITERS_PER_CFS);
    for (const run of clip(projected)) {
      const simplified = simplify(run.map(([x, y]) => [round(x), round(y)]), SIMPLIFY_METERS / METERS);
      if (simplified.length >= 2) reaches.push({ line: simplified, litersPerSecond });
    }
  }
}

const ids = new Map();
const nodes = [];
function idOf(point) {
  const key = keyOf(point);
  const existing = ids.get(key);
  if (existing !== undefined) return existing;
  const id = nodes.length;
  nodes.push(point);
  ids.set(key, id);
  return id;
}

const edges = [];
for (const reach of reaches) {
  const from = idOf(reach.line[0]);
  const to = idOf(reach.line[reach.line.length - 1]);
  if (from === to && reach.line.length === 2) continue;
  edges.push({ from, to, litersPerSecond: reach.litersPerSecond, points: reach.line });
}

const payload = JSON.stringify({ nodes, edges });
writeFileSync(SOURCE, payload);
writeFileSync(GAME, payload);
const flows = edges.map((edge) => edge.litersPerSecond);
console.log({
  pages: pages.length,
  excluded: dropped,
  nodes: nodes.length,
  edges: edges.length,
  minLitersPerSecond: Math.min(...flows),
  maxLitersPerSecond: Math.max(...flows),
});

function clip(points) {
  const runs = [];
  let run = [];
  for (let index = 1; index < points.length; index += 1) {
    const segment = clipSegment(points[index - 1], points[index]);
    if (!segment) {
      if (run.length >= 2) runs.push(run);
      run = [];
      continue;
    }
    const [start, end] = segment;
    if (run.length === 0 || !same(run[run.length - 1], start)) {
      if (run.length >= 2) runs.push(run);
      run = [start];
    }
    run.push(end);
  }
  if (run.length >= 2) runs.push(run);
  return runs;
}

function clipSegment(a, b) {
  let t0 = 0;
  let t1 = 1;
  const dx = b[0] - a[0];
  const dy = b[1] - a[1];
  const p = [-dx, dx, -dy, dy];
  const q = [a[0] - min, maxX - a[0], a[1] - min, maxY - a[1]];
  for (let index = 0; index < 4; index += 1) {
    if (p[index] === 0) {
      if (q[index] < 0) return null;
      continue;
    }
    const t = q[index] / p[index];
    if (p[index] < 0) t0 = Math.max(t0, t);
    else t1 = Math.min(t1, t);
    if (t0 > t1) return null;
  }
  return [
    [a[0] + t0 * dx, a[1] + t0 * dy],
    [a[0] + t1 * dx, a[1] + t1 * dy],
  ];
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
    if (farthest <= tolerance || index < 0) return;
    keep[index] = true;
    mark(start, index);
    mark(index, end);
  }
}

function perpendicular(point, start, end) {
  const dx = end[0] - start[0];
  const dy = end[1] - start[1];
  const length = Math.hypot(dx, dy);
  if (length === 0) return Math.hypot(point[0] - start[0], point[1] - start[1]);
  return Math.abs(dx * (start[1] - point[1]) - dy * (start[0] - point[0])) / length;
}

