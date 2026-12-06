import { mkdirSync, readFileSync, writeFileSync, existsSync } from "node:fs";
import { PNG } from "pngjs";

const TILE_DIR = new URL("./tiles/", import.meta.url);
const OUT = new URL("../../src/metroGrid.json", import.meta.url);
const ZOOM = 9;
const METERS = 768;
// Southwest origin sits just past the named edges, so each place falls inside the rectangle.
// South: San Onofre. West: Ventura harbor. The scale latitude stays fixed so
// roads and rail keep the same meters-per-degree as the elevation cells.
// Width and height are each 256 pixels. Extra rows are dropped from the north,
// which is the bottom of the flipped map.
const SOUTH = 33.34;
const NORTH = 35.18;
const WEST = -119.32;
const COLUMNS = 256;
const ROWS = 256;
const LAT0 = (SOUTH + NORTH) / 2;

function mPerDegLat(lat) {
  const phi = (lat * Math.PI) / 180;
  return 111132.92 - 559.82 * Math.cos(2 * phi) + 1.175 * Math.cos(4 * phi);
}

function mPerDegLon(lat) {
  const phi = (lat * Math.PI) / 180;
  return 111412.84 * Math.cos(phi) - 93.5 * Math.cos(3 * phi);
}

const rows = ROWS;
const cols = COLUMNS;
const north = SOUTH + (rows * METERS) / mPerDegLat(LAT0);
const east = WEST + (cols * METERS) / mPerDegLon(LAT0);

function cellLat(rowFromNorth) {
  const rowFromSouth = rows - 1 - rowFromNorth;
  return SOUTH + ((rowFromSouth + 0.5) * METERS) / mPerDegLat(LAT0);
}

function cellLon(col) {
  return WEST + ((col + 0.5) * METERS) / mPerDegLon(LAT0);
}

const n = 2 ** ZOOM;
function globalPixel(lat, lon) {
  const gx = ((lon + 180) / 360) * n * 256;
  const radians = (lat * Math.PI) / 180;
  const gy = ((1 - Math.log(Math.tan(radians) + 1 / Math.cos(radians)) / Math.PI) / 2) * n * 256;
  return [gx, gy];
}

const [gx0] = globalPixel(SOUTH, WEST);
const [gx1] = globalPixel(SOUTH, east);
const [, gyNorth] = globalPixel(north, WEST);
const [, gySouth] = globalPixel(SOUTH, WEST);
const tileX0 = Math.floor(gx0 / 256);
const tileX1 = Math.floor(gx1 / 256);
const tileY0 = Math.floor(gyNorth / 256);
const tileY1 = Math.floor(gySouth / 256);

mkdirSync(TILE_DIR, { recursive: true });
const tiles = new Map();
for (let tileY = tileY0; tileY <= tileY1; tileY += 1) {
  for (let tileX = tileX0; tileX <= tileX1; tileX += 1) {
    const file = new URL(`${ZOOM}-${tileX}-${tileY}.png`, TILE_DIR);
    if (!existsSync(file)) {
      const url = `https://s3.amazonaws.com/elevation-tiles-prod/terrarium/${ZOOM}/${tileX}/${tileY}.png`;
      const response = await fetch(url);
      if (!response.ok) throw new Error(`Tile ${tileX},${tileY} returned ${response.status}`);
      writeFileSync(file, Buffer.from(await response.arrayBuffer()));
    }
    tiles.set(`${tileX},${tileY}`, PNG.sync.read(readFileSync(file)));
  }
}

function elevationAtPixel(gx, gy) {
  const tileX = Math.floor(gx / 256);
  const tileY = Math.floor(gy / 256);
  const png = tiles.get(`${tileX},${tileY}`);
  if (!png) return 0;
  const px = Math.min(255, Math.max(0, Math.floor(gx - tileX * 256)));
  const py = Math.min(255, Math.max(0, Math.floor(gy - tileY * 256)));
  const index = (py * png.width + px) * 4;
  const red = png.data[index] ?? 0;
  const green = png.data[index + 1] ?? 0;
  const blue = png.data[index + 2] ?? 0;
  return red * 256 + green + blue / 256 - 32768;
}

function elevation(lat, lon) {
  const [gx, gy] = globalPixel(lat, lon);
  const x0 = Math.floor(gx);
  const y0 = Math.floor(gy);
  const tx = gx - x0;
  const ty = gy - y0;
  const e00 = elevationAtPixel(x0, y0);
  const e10 = elevationAtPixel(x0 + 1, y0);
  const e01 = elevationAtPixel(x0, y0 + 1);
  const e11 = elevationAtPixel(x0 + 1, y0 + 1);
  return e00 * (1 - tx) * (1 - ty) + e10 * tx * (1 - ty) + e01 * (1 - tx) * ty + e11 * tx * ty;
}

const values = new Int16Array(rows * cols);
let land = 0;
let sea = 0;
let highest = 0;
let deepest = 0;
for (let row = 0; row < rows; row += 1) {
  const lat = cellLat(row);
  for (let col = 0; col < cols; col += 1) {
    const lon = cellLon(col);
    const rounded = Math.round(elevation(lat, lon));
    if (rounded <= 0) {
      sea += 1;
      deepest = Math.min(deepest, rounded);
    } else {
      land += 1;
      highest = Math.max(highest, rounded);
    }
    values[row * cols + col] = rounded;
  }
}

// Only water connected to the map edge is the sea. An inland cell below sea level stays land.
const ocean = new Uint8Array(rows * cols);
const stack = [];
function flood(index) {
  if (ocean[index] || values[index] > 0) return;
  ocean[index] = 1;
  stack.push(index);
}
for (let col = 0; col < cols; col += 1) {
  flood(col);
  flood((rows - 1) * cols + col);
}
for (let row = 0; row < rows; row += 1) {
  flood(row * cols);
  flood(row * cols + cols - 1);
}
while (stack.length > 0) {
  const index = stack.pop();
  const row = Math.floor(index / cols);
  const col = index % cols;
  if (col > 0) flood(index - 1);
  if (col + 1 < cols) flood(index + 1);
  if (row > 0) flood(index - cols);
  if (row + 1 < rows) flood(index + cols);
}
let inlandBelowSea = 0;
for (let index = 0; index < values.length; index += 1) {
  if (values[index] < 0 && !ocean[index]) {
    inlandBelowSea += 1;
    values[index] = 1;
  }
}

const payload = {
  meters: METERS,
  columns: cols,
  rows,
  west: WEST,
  south: SOUTH,
  east,
  north,
  elevations: Buffer.from(values.buffer).toString("base64"),
};
writeFileSync(OUT, JSON.stringify(payload));
console.log({ cols, rows, west: WEST, south: SOUTH, east, north, land, sea, highest, deepest, inlandBelowSea, bytes: Buffer.from(values.buffer).length });

const checks = [
  ["ventura", 34.28, -119.23],
  ["california-city", 35.126, -117.986],
  ["banning", 33.926, -116.877],
  ["san-onofre", 33.369, -117.556],
  ["downtown", 34.052, -118.244],
  ["ocean", 34.15, -119.25],
];
for (const [name, lat, lon] of checks) {
  const row = Math.min(rows - 1, Math.max(0, Math.floor(((north - lat) * mPerDegLat(LAT0)) / METERS)));
  const col = Math.min(cols - 1, Math.max(0, Math.floor(((lon - WEST) * mPerDegLon(LAT0)) / METERS)));
  console.log(name, values[row * cols + col], "raw", elevation(lat, lon).toFixed(1));
}
