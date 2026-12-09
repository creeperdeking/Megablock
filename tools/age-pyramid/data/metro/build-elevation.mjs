import { mkdirSync, readFileSync, writeFileSync, existsSync } from "node:fs";
import { PNG } from "pngjs";

const TILE_DIR = new URL("./tiles/", import.meta.url);
const OUT = new URL("../../src/metroGrid.json", import.meta.url);
const ZOOM = 9;
const METERS = 768;
// Southwest origin sits just past the named edges, so each place falls inside the rectangle.
// 256 cells on the −49° grid. The center is the old window center, then shifted
// +8 columns and +18 rows. Rows increase down the screen, so this is the same
// ground the mirrored frame reached with −18 rows.
const SOUTH = 33.34;
const NORTH = 35.18;
const WEST = -119.32;
const COLUMNS = 256;
const ROWS = 256;
const SHIFT_X = 8;
const SHIFT_Y = 18;
const ROTATION = -49;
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
const northLimit = SOUTH + (COLUMNS * METERS) / mPerDegLat(LAT0);
const eastLimit = WEST + (COLUMNS * METERS) / mPerDegLon(LAT0);
const latScale = mPerDegLat(LAT0);
const lonScale = mPerDegLon(LAT0);
let centerLat = (SOUTH + northLimit) / 2;
let centerLon = (WEST + eastLimit) / 2;
// phi undoes the −49° rotation. Columns point 41° east of north and rows point
// 41° east of south, so screen-right is 90° clockwise from screen-up.
const phi = (-ROTATION * Math.PI) / 180;
const cos = Math.cos(phi);
const sin = Math.sin(phi);
const colEast = METERS * cos;
const colNorth = METERS * sin;
const rowEast = METERS * sin;
const rowNorth = METERS * -cos;
centerLat += (SHIFT_X * colNorth + SHIFT_Y * rowNorth) / latScale;
centerLon += (SHIFT_X * colEast + SHIFT_Y * rowEast) / lonScale;

function cellMeters(col, row) {
  const cx = col + 0.5 - cols / 2;
  const ry = row + 0.5 - rows / 2;
  return {
    east: cx * colEast + ry * rowEast,
    north: cx * colNorth + ry * rowNorth,
  };
}

function cellLatLon(col, row) {
  const { east, north: northMeters } = cellMeters(col, row);
  return {
    lat: centerLat + northMeters / latScale,
    lon: centerLon + east / lonScale,
  };
}

const n = 2 ** ZOOM;
function globalPixel(lat, lon) {
  const gx = ((lon + 180) / 360) * n * 256;
  const radians = (lat * Math.PI) / 180;
  const gy = ((1 - Math.log(Math.tan(radians) + 1 / Math.cos(radians)) / Math.PI) / 2) * n * 256;
  return [gx, gy];
}

const corners = [cellLatLon(0, 0), cellLatLon(cols - 1, 0), cellLatLon(0, rows - 1), cellLatLon(cols - 1, rows - 1)];
const lats = corners.map((corner) => corner.lat);
const lons = corners.map((corner) => corner.lon);
const [gx0] = globalPixel(Math.min(...lats) - 0.05, Math.min(...lons) - 0.05);
const [gx1] = globalPixel(Math.min(...lats) - 0.05, Math.max(...lons) + 0.05);
const [, gyNorth] = globalPixel(Math.max(...lats) + 0.05, Math.min(...lons));
const [, gySouth] = globalPixel(Math.min(...lats) - 0.05, Math.min(...lons));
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
  for (let col = 0; col < cols; col += 1) {
    const { lat, lon } = cellLatLon(col, row);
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
  rotation: ROTATION,
  centerLat,
  centerLon,
  latScale,
  lonScale,
  colEast,
  colNorth,
  rowEast,
  rowNorth,
  elevations: Buffer.from(values.buffer).toString("base64"),
};
writeFileSync(OUT, JSON.stringify(payload));
console.log({ cols, rows, rotation: ROTATION, centerLat, centerLon, land, sea, highest, deepest, inlandBelowSea, bytes: Buffer.from(values.buffer).length });

const checks = [
  ["ventura", 34.28, -119.23],
  ["california-city", 35.126, -117.986],
  ["banning", 33.926, -116.877],
  ["san-onofre", 33.369, -117.556],
  ["downtown", 34.052, -118.244],
  ["ocean", 34.15, -119.25],
];
for (const [name, lat, lon] of checks) {
  const eastMeters = (lon - centerLon) * lonScale;
  const northMeters = (lat - centerLat) * latScale;
  const cx = (eastMeters * cos + northMeters * sin) / METERS;
  const ry = (-eastMeters * sin + northMeters * cos) / METERS;
  const col = Math.round(cx + cols / 2 - 0.5);
  const row = Math.round(ry + rows / 2 - 0.5);
  const inside = col >= 0 && row >= 0 && col < cols && row < rows;
  console.log(name, inside ? values[row * cols + col] : "outside", "raw", elevation(lat, lon).toFixed(1));
}
