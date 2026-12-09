import { readFileSync, writeFileSync, existsSync, mkdirSync } from "node:fs";
import { PNG } from "pngjs";

// Half-block lattice for the 256×256 block map. Index (i, j) is the point
// (i/2, j/2) blocks from the north-west corner: block centers, side centers, and corners.
const TILE_DIR = new URL("./tiles/", import.meta.url);
const GRID = new URL("../../src/metroGrid.json", import.meta.url);
const COARSE = new URL("../../../../data/terrain/elevation.bin", import.meta.url);
const OUT = new URL("../../../../data/terrain/elevation-half.bin", import.meta.url);
const CITY = new URL("../../../../data/city.json", import.meta.url);
const ZOOM = 9;

const frame = JSON.parse(readFileSync(GRID, "utf8"));
const cols = frame.columns;
const rows = frame.rows;
const { centerLat, centerLon, latScale, lonScale, colEast, colNorth, rowEast, rowNorth } = frame;

function pointLatLon(fx, fy) {
  const cx = fx - cols / 2;
  const ry = fy - rows / 2;
  const east = cx * colEast + ry * rowEast;
  const north = cx * colNorth + ry * rowNorth;
  return {
    lat: centerLat + north / latScale,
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

const corners = [pointLatLon(0, 0), pointLatLon(cols, 0), pointLatLon(0, rows), pointLatLon(cols, rows)];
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
      console.log(`fetched ${tileX},${tileY}`);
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

const across = cols * 2 + 1;
const down = rows * 2 + 1;
const values = new Int16Array(across * down);
let highest = -32768;
let deepest = 32767;
for (let row = 0; row < down; row += 1) {
  for (let col = 0; col < across; col += 1) {
    const { lat, lon } = pointLatLon(col / 2, row / 2);
    const rounded = Math.round(elevation(lat, lon));
    values[row * across + col] = rounded;
    highest = Math.max(highest, rounded);
    deepest = Math.min(deepest, rounded);
  }
}

const ocean = new Uint8Array(values.length);
const stack = [];
function flood(index) {
  if (ocean[index] || values[index] > 0) return;
  ocean[index] = 1;
  stack.push(index);
}
for (let col = 0; col < across; col += 1) {
  flood(col);
  flood((down - 1) * across + col);
}
for (let row = 0; row < down; row += 1) {
  flood(row * across);
  flood(row * across + across - 1);
}
while (stack.length > 0) {
  const index = stack.pop();
  const row = Math.floor(index / across);
  const col = index % across;
  if (col > 0) flood(index - 1);
  if (col + 1 < across) flood(index + 1);
  if (row > 0) flood(index - across);
  if (row + 1 < down) flood(index + across);
}
let inlandBelowSea = 0;
for (let index = 0; index < values.length; index += 1) {
  if (values[index] < 0 && !ocean[index]) {
    inlandBelowSea += 1;
    values[index] = 1;
  }
}

writeFileSync(OUT, Buffer.from(values.buffer));

const coarseRaw = readFileSync(COARSE);
const coarse = new Int16Array(coarseRaw.buffer, coarseRaw.byteOffset, coarseRaw.byteLength / 2);
let compared = 0;
let drifted = 0;
let maxDrift = 0;
for (let row = 0; row < rows; row += 1) {
  for (let col = 0; col < cols; col += 1) {
    const sampled = values[(row * 2 + 1) * across + (col * 2 + 1)];
    const previous = coarse[row * cols + col];
    const drift = Math.abs(sampled - previous);
    compared += 1;
    if (drift > 1) drifted += 1;
    if (drift > maxDrift) maxDrift = drift;
  }
}

const meters = new Float32Array(values.length);
for (let index = 0; index < values.length; index += 1) meters[index] = values[index];
const encoded = Buffer.from(meters.buffer).toString("base64");
const city = readFileSync(CITY, "utf8");
const marker = city.indexOf('"halfBlockAltitudes"');
const metersKey = city.indexOf('"meters"', marker);
const quote0 = city.indexOf('"', city.indexOf(":", metersKey) + 1);
const quote1 = city.indexOf('"', quote0 + 1);
if (marker < 0 || quote0 < 0 || quote1 < 0) throw new Error("city.json has no half-block altitude grid");
writeFileSync(CITY, city.slice(0, quote0 + 1) + encoded + city.slice(quote1));

console.log({
  across,
  down,
  highest,
  deepest,
  inlandBelowSea,
  bytes: values.byteLength,
  blockCenters: compared,
  centersOffByMoreThanOneMeter: drifted,
  maxCenterDrift: maxDrift,
});
