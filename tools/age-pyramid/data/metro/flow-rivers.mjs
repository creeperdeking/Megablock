import { readFileSync, writeFileSync } from "node:fs";

// Nudges river courses onto the half-block elevation mesh.
// A stretch is redrawn only when it climbs. The new course stays within RADIUS
// blocks of the original line, prefers any downhill step, and climbs only when
// every route in that band goes up — the way out of a bowl.

const RIVERS = new URL("../../src/rivers.json", import.meta.url);
const GAME = new URL("../../../../data/terrain/rivers.json", import.meta.url);
const GRID = new URL("../../../../data/terrain/elevation-half.bin", import.meta.url);
const ACROSS = 513;
const BLOCKS = 256;
const METERS = 768;
const RADIUS = 1.5;
const CONNECT = 0.6;
const TOLERANCE = 0.25;
const CLIMB = 1e12;

const bytes = readFileSync(GRID);
const copy = Buffer.from(bytes);
const grid = new Int16Array(copy.buffer, copy.byteOffset, copy.byteLength / 2);
if (grid.length !== ACROSS * ACROSS) throw new Error(`Expected ${ACROSS * ACROSS} samples, found ${grid.length}`);

let spans = 0;
let maxDeviation = 0;

function main() {
const source = JSON.parse(readFileSync(RIVERS, "utf8"));
if (source.edges) {
  console.log("rivers.json is a flow graph; left unchanged");
  return;
}
let changed = 0;
let beforeTotal = 0;
let afterTotal = 0;
let stillClimbing = 0;
let worstClimb = 0;
const rivers = source.rivers.map((flat) => {
  const points = unpack(flat);
  if (points.length < 2) return flat;
  const forward = totalAscent(points);
  const backward = totalAscent([...points].reverse());
  let flipped = false;
  if (backward + 0.5 < forward) {
    points.reverse();
    flipped = true;
  }
  const before = flipped ? backward : forward;
  const adjusted = repair(points);
  const after = totalAscent(adjusted);
  beforeTotal += before;
  afterTotal += after;
  if (after > 0.5) {
    stillClimbing += 1;
    worstClimb = Math.max(worstClimb, after);
  }
  if (lineKey(adjusted) !== lineKey(points)) changed += 1;
  if (flipped) adjusted.reverse();
  return pack(adjusted);
});

const payload = JSON.stringify({ rivers, streams: source.streams });
writeFileSync(RIVERS, payload);
writeFileSync(GAME, payload);
console.log({
  rivers: rivers.length,
  riversMoved: changed,
  spans,
  ascentBeforeMeters: Math.round(beforeTotal),
  ascentAfterMeters: Math.round(afterTotal),
  riversThatStillClimb: stillClimbing,
  worstRemainingClimbMeters: Math.round(worstClimb),
  maxDeviationMeters: Math.round(maxDeviation * METERS),
  corridorMeters: RADIUS * METERS,
});
}

function repair(points) {
  // One course from the high end to the low end. Intermediate bends stay put
  // unless leaving them is what removes a climb; the ends stay where they are.
  return route(points);
}

function route(span) {
  const before = totalAscent(span);
  const lateral = corridor(span);
  const path = simplify(search(span, lateral), TOLERANCE);
  const after = totalAscent(path);
  if (!(after < before - 0.5)) return span;
  spans += 1;
  maxDeviation = Math.max(maxDeviation, deviation(span, path));
  return path;
}

function search(span, lateral) {
  const start = corner(span[0]);
  const end = corner(span[span.length - 1]);
  const count = ACROSS * ACROSS;
  const startNode = count;
  const endNode = count + 1;
  const best = new Float64Array(count + 2);
  const parent = new Int32Array(count + 2);
  best.fill(Infinity);
  parent.fill(-1);
  best[startNode] = 0;
  const heap = new Heap();
  heap.push(0, startNode);
  const startLinks = links(lateral, start);
  const endLinks = links(lateral, end);

  while (heap.size > 0) {
    const current = heap.pop();
    if (current.cost !== best[current.node]) continue;
    if (current.node === endNode) break;
    if (current.node === startNode) {
      for (const link of startLinks) {
        relax(current.node, link.index, edgeCost(elevation(start[0], start[1]), at(link.index), link.lateral, link.meters, climb(span[0], cellPoint(link.index))));
      }
      continue;
    }
    const column = current.node % ACROSS;
    const row = Math.floor(current.node / ACROSS);
    const fromElev = at(current.node);
    const neighbors = [
      [column - 1, row],
      [column + 1, row],
      [column, row - 1],
      [column, row + 1],
    ];
    for (const [nextColumn, nextRow] of neighbors) {
      if (nextColumn < 0 || nextRow < 0 || nextColumn >= ACROSS || nextRow >= ACROSS) continue;
      const next = nextRow * ACROSS + nextColumn;
      if (lateral[next] === Infinity) continue;
      const rise = Math.max(0, at(next) - fromElev);
      relax(current.node, next, edgeCost(fromElev, at(next), lateral[next], METERS / 2, rise));
    }
    for (const link of endLinks) {
      if (link.index !== current.node) continue;
      relax(current.node, endNode, edgeCost(fromElev, elevation(end[0], end[1]), 0, link.meters, climb(cellPoint(link.index), span[span.length - 1])));
    }
  }

  if (parent[endNode] < 0) return span;
  const nodes = [];
  for (let node = endNode; node >= 0; node = parent[node]) nodes.push(node);
  nodes.reverse();
  const path = [span[0]];
  for (const node of nodes) {
    if (node === startNode || node === endNode) continue;
    path.push(cellPoint(node));
  }
  path.push(span[span.length - 1]);
  return dedupe(path);

  function relax(from, to, cost) {
    const next = best[from] + cost;
    if (next >= best[to]) return;
    best[to] = next;
    parent[to] = from;
    heap.push(next, to);
  }
}

function links(lateral, point) {
  const found = [];
  let nearest = -1;
  let nearestDistance = Infinity;
  const column0 = clamp(Math.floor((point[0] - CONNECT) * 2), 0, ACROSS - 1);
  const column1 = clamp(Math.ceil((point[0] + CONNECT) * 2), 0, ACROSS - 1);
  const row0 = clamp(Math.floor((point[1] - CONNECT) * 2), 0, ACROSS - 1);
  const row1 = clamp(Math.ceil((point[1] + CONNECT) * 2), 0, ACROSS - 1);
  for (let row = row0; row <= row1; row += 1) {
    for (let column = column0; column <= column1; column += 1) {
      const index = row * ACROSS + column;
      const distance = Math.hypot(column / 2 - point[0], row / 2 - point[1]);
      if (lateral[index] !== Infinity && distance < nearestDistance) {
        nearest = index;
        nearestDistance = distance;
      }
      if (lateral[index] === Infinity || distance > CONNECT) continue;
      found.push({ index, lateral: lateral[index], meters: distance * METERS });
    }
  }
  if (found.length === 0 && nearest >= 0) {
    found.push({ index: nearest, lateral: lateral[nearest], meters: nearestDistance * METERS });
  }
  return found;
}

function corridor(span) {
  const lateral = new Float32Array(ACROSS * ACROSS);
  lateral.fill(Infinity);
  const corners = span.map(corner);
  let minX = Infinity;
  let minY = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;
  for (const [x, y] of corners) {
    minX = Math.min(minX, x);
    maxX = Math.max(maxX, x);
    minY = Math.min(minY, y);
    maxY = Math.max(maxY, y);
  }
  const pad = Math.max(RADIUS, CONNECT);
  const column0 = clamp(Math.floor((minX - pad) * 2), 0, ACROSS - 1);
  const column1 = clamp(Math.ceil((maxX + pad) * 2), 0, ACROSS - 1);
  const row0 = clamp(Math.floor((minY - pad) * 2), 0, ACROSS - 1);
  const row1 = clamp(Math.ceil((maxY + pad) * 2), 0, ACROSS - 1);
  for (let row = row0; row <= row1; row += 1) {
    for (let column = column0; column <= column1; column += 1) {
      const x = column / 2;
      const y = row / 2;
      let best = Infinity;
      for (let index = 1; index < corners.length; index += 1) {
        best = Math.min(best, distanceToSegment(x, y, corners[index - 1], corners[index]));
      }
      if (best <= RADIUS) lateral[row * ACROSS + column] = best;
    }
  }
  return lateral;
}

function edgeCost(_fromElev, _toElev, lateralBlocks, meters, rise) {
  return meters * (1 + lateralBlocks * METERS) + (rise > 0 ? rise * CLIMB : 0);
}

function simplify(points, tolerance) {
  const unique = dedupe(points);
  if (unique.length < 3) return unique;
  const keep = new Array(unique.length).fill(false);
  keep[0] = true;
  keep[unique.length - 1] = true;
  mark(0, unique.length - 1);
  return unique.filter((_, index) => keep[index]);

  function mark(start, end) {
    const rises = ascent(unique[start], unique[end]) > 0.05;
    let farthest = 0;
    let index = -1;
    for (let cursor = start + 1; cursor < end; cursor += 1) {
      const distance = perpendicular(unique[cursor], unique[start], unique[end]);
      if (distance > farthest) {
        farthest = distance;
        index = cursor;
      }
    }
    if (index !== -1 && (rises || farthest > tolerance)) {
      keep[index] = true;
      mark(start, index);
      mark(index, end);
    }
  }
}

function totalAscent(points) {
  let climbed = 0;
  for (let index = 1; index < points.length; index += 1) climbed += ascent(points[index - 1], points[index]);
  return climbed;
}

function ascent(from, to) {
  const start = corner(from);
  const end = corner(to);
  const length = Math.hypot(end[0] - start[0], end[1] - start[1]);
  const steps = Math.max(1, Math.ceil(length / 0.1));
  let climbed = 0;
  let previous = elevation(start[0], start[1]);
  for (let step = 1; step <= steps; step += 1) {
    const t = step / steps;
    const height = elevation(start[0] + (end[0] - start[0]) * t, start[1] + (end[1] - start[1]) * t);
    if (height > previous) climbed += height - previous;
    previous = height;
  }
  return climbed;
}

function climb(from, to) {
  return ascent(from, to);
}

function elevation(x, y) {
  const fx = clamp(x, 0, BLOCKS);
  const fy = clamp(y, 0, BLOCKS);
  const gx = fx * 2;
  const gy = fy * 2;
  const column = Math.min(ACROSS - 2, Math.floor(gx));
  const row = Math.min(ACROSS - 2, Math.floor(gy));
  const u = gx - column;
  const v = gy - row;
  const topLeft = at(row * ACROSS + column);
  const topRight = at(row * ACROSS + column + 1);
  const bottomRight = at((row + 1) * ACROSS + column + 1);
  const bottomLeft = at((row + 1) * ACROSS + column);
  if (u >= v) return topLeft * (1 - u) + topRight * (u - v) + bottomRight * v;
  return topLeft * (1 - v) + bottomRight * u + bottomLeft * (v - u);
}

function at(index) {
  return grid[index];
}

function cellPoint(index) {
  const column = index % ACROSS;
  const row = Math.floor(index / ACROSS);
  return [round(column / 2 - 0.5), round(row / 2 - 0.5)];
}

function corner(point) {
  return [point[0] + 0.5, point[1] + 0.5];
}

function deviation(span, path) {
  const corners = span.map(corner);
  let max = 0;
  for (const point of path) {
    const [x, y] = corner(point);
    let best = Infinity;
    for (let index = 1; index < corners.length; index += 1) {
      best = Math.min(best, distanceToSegment(x, y, corners[index - 1], corners[index]));
    }
    max = Math.max(max, best);
  }
  return max;
}

function distanceToSegment(x, y, start, end) {
  const dx = end[0] - start[0];
  const dy = end[1] - start[1];
  const length = dx * dx + dy * dy;
  const t = length === 0 ? 0 : clamp(((x - start[0]) * dx + (y - start[1]) * dy) / length, 0, 1);
  return Math.hypot(x - (start[0] + t * dx), y - (start[1] + t * dy));
}

function perpendicular(point, start, end) {
  const dx = end[0] - start[0];
  const dy = end[1] - start[1];
  const length = Math.hypot(dx, dy);
  if (length === 0) return Math.hypot(point[0] - start[0], point[1] - start[1]);
  return Math.abs(dx * (start[1] - point[1]) - dy * (start[0] - point[0])) / length;
}

function unpack(flat) {
  const points = [];
  for (let index = 0; index < flat.length; index += 2) points.push([flat[index], flat[index + 1]]);
  return points;
}

function pack(points) {
  const flat = [];
  for (const [x, y] of points) flat.push(x, y);
  return flat;
}

function dedupe(points) {
  const unique = [];
  for (const point of points) {
    const previous = unique[unique.length - 1];
    if (!previous || previous[0] !== point[0] || previous[1] !== point[1]) unique.push(point);
  }
  return unique;
}

function lineKey(points) {
  return points.map((point) => `${point[0]},${point[1]}`).join(";");
}

function round(value) {
  return Math.round(value * 100) / 100;
}

function clamp(value, min, max) {
  return Math.min(max, Math.max(min, value));
}

class Heap {
  constructor() {
    this.data = [];
  }

  get size() {
    return this.data.length;
  }

  push(cost, node) {
    const data = this.data;
    data.push({ cost, node });
    let index = data.length - 1;
    while (index > 0) {
      const parent = (index - 1) >> 1;
      if (data[parent].cost <= data[index].cost) break;
      [data[parent], data[index]] = [data[index], data[parent]];
      index = parent;
    }
  }

  pop() {
    const data = this.data;
    const top = data[0];
    const last = data.pop();
    if (data.length > 0 && last) {
      data[0] = last;
      let index = 0;
      for (;;) {
        let smallest = index;
        const left = index * 2 + 1;
        const right = left + 1;
        if (left < data.length && data[left].cost < data[smallest].cost) smallest = left;
        if (right < data.length && data[right].cost < data[smallest].cost) smallest = right;
        if (smallest === index) break;
        [data[smallest], data[index]] = [data[index], data[smallest]];
        index = smallest;
      }
    }
    return top;
  }
}

main();
