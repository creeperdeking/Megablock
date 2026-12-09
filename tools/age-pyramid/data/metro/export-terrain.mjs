import { deflateSync } from "node:zlib";
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";

const grid = JSON.parse(readFileSync(new URL("../../src/metroGrid.json", import.meta.url), "utf8"));
const rivers = JSON.parse(readFileSync(new URL("../../src/rivers.json", import.meta.url), "utf8"));
const outDir = new URL("../../../../data/terrain/", import.meta.url);

const LAND = [
  [1, 198, 176, 118],
  [80, 126, 142, 74],
  [400, 78, 108, 62],
  [900, 142, 112, 72],
  [1700, 154, 146, 136],
  [3100, 214, 208, 198],
  [3600, 244, 240, 232],
];
const SEA = [
  [0, 118, 186, 188],
  [40, 52, 140, 162],
  [150, 28, 96, 128],
  [500, 14, 54, 88],
  [1200, 6, 28, 52],
];

mkdirSync(outDir, { recursive: true });

const elevations = decode(grid.elevations);
const rgba = Buffer.alloc(grid.columns * grid.rows * 3);
for (let index = 0; index < elevations.length; index += 1) {
  const elevation = elevations[index];
  const [red, green, blue] = elevation <= 0 ? seaColor(-elevation) : landColor(elevation);
  rgba[index * 3] = red;
  rgba[index * 3 + 1] = green;
  rgba[index * 3 + 2] = blue;
}

writeFileSync(new URL("elevation.png", outDir), png(grid.columns, grid.rows, rgba));
writeFileSync(new URL("rivers.json", outDir), JSON.stringify({ nodes: rivers.nodes, edges: rivers.edges }));
console.log({ columns: grid.columns, rows: grid.rows, nodes: rivers.nodes.length, edges: rivers.edges.length });

function landColor(meters) {
  return shade(LAND, meters);
}

function seaColor(depth) {
  return shade(SEA, depth);
}

function shade(stops, meters) {
  const first = stops[0];
  const last = stops[stops.length - 1];
  if (meters <= first[0]) return [first[1], first[2], first[3]];
  if (meters >= last[0]) return [last[1], last[2], last[3]];
  for (let index = 1; index < stops.length; index += 1) {
    const right = stops[index];
    const left = stops[index - 1];
    if (meters > right[0]) continue;
    const span = right[0] - left[0];
    const mix = span === 0 ? 0 : (meters - left[0]) / span;
    return [
      Math.round(left[1] + (right[1] - left[1]) * mix),
      Math.round(left[2] + (right[2] - left[2]) * mix),
      Math.round(left[3] + (right[3] - left[3]) * mix),
    ];
  }
  return [last[1], last[2], last[3]];
}

function decode(encoded) {
  const binary = Buffer.from(encoded, "base64");
  const values = new Int16Array(binary.buffer, binary.byteOffset, binary.length / 2);
  return values;
}

function png(width, height, rgb) {
  const raw = Buffer.alloc((width * 3 + 1) * height);
  for (let row = 0; row < height; row += 1) {
    const start = row * (width * 3 + 1);
    raw[start] = 0;
    rgb.copy(raw, start + 1, row * width * 3, (row + 1) * width * 3);
  }
  const signature = Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]);
  const header = Buffer.alloc(13);
  header.writeUInt32BE(width, 0);
  header.writeUInt32BE(height, 4);
  header[8] = 8;
  header[9] = 2;
  return Buffer.concat([
    signature,
    chunk("IHDR", header),
    chunk("IDAT", deflateSync(raw)),
    chunk("IEND", Buffer.alloc(0)),
  ]);
}

function chunk(type, data) {
  const name = Buffer.from(type);
  const length = Buffer.alloc(4);
  length.writeUInt32BE(data.length, 0);
  const checksum = Buffer.alloc(4);
  checksum.writeUInt32BE(crc32(Buffer.concat([name, data])), 0);
  return Buffer.concat([length, name, data, checksum]);
}

function crc32(buffer) {
  let crc = 0xffffffff;
  for (const byte of buffer) {
    crc ^= byte;
    for (let bit = 0; bit < 8; bit += 1) crc = (crc >>> 1) ^ (0xedb88320 & -(crc & 1));
  }
  return (crc ^ 0xffffffff) >>> 0;
}
