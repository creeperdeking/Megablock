const LAND: [number, [number, number, number]][] = [
  [1, [198, 176, 118]],
  [80, [126, 142, 74]],
  [400, [78, 108, 62]],
  [900, [142, 112, 72]],
  [1700, [154, 146, 136]],
  [3100, [214, 208, 198]],
  [3600, [244, 240, 232]],
];

const SEA: [number, [number, number, number]][] = [
  [0, [118, 186, 188]],
  [40, [52, 140, 162]],
  [150, [28, 96, 128]],
  [500, [14, 54, 88]],
  [1200, [6, 28, 52]],
];

export function shade(meters: number): [number, number, number] {
  if (meters <= 0) return ramp(SEA, -meters);
  return ramp(LAND, meters);
}

function ramp(stops: [number, [number, number, number]][], meters: number): [number, number, number] {
  if (meters <= stops[0][0]) return stops[0][1];
  const last = stops[stops.length - 1];
  if (meters >= last[0]) return last[1];
  for (let index = 1; index < stops.length; index++) {
    const right = stops[index];
    if (meters > right[0]) continue;
    const left = stops[index - 1];
    const span = right[0] - left[0];
    const mix = span === 0 ? 0 : (meters - left[0]) / span;
    return [
      left[1][0] + (right[1][0] - left[1][0]) * mix,
      left[1][1] + (right[1][1] - left[1][1]) * mix,
      left[1][2] + (right[1][2] - left[1][2]) * mix,
    ];
  }
  return last[1];
}

export function terrainImage(meters: Int16Array, columns: number, rows: number): ImageData {
  const image = new ImageData(columns, rows);
  const data = image.data;
  for (let index = 0; index < meters.length; index++) {
    const [r, g, b] = shade(meters[index]);
    const pixel = index * 4;
    data[pixel] = r;
    data[pixel + 1] = g;
    data[pixel + 2] = b;
    data[pixel + 3] = 255;
  }
  return image;
}

export interface ContourLine {
  level: number;
  ax: number;
  ay: number;
  bx: number;
  by: number;
}

/** Marching squares on the half-block grid. Coordinates are grid cells, not city cells. */
export function contours(meters: Int16Array, columns: number, rows: number, step: number): ContourLine[] {
  const lines: ContourLine[] = [];
  const min = meters.reduce((low, value) => Math.min(low, value), 0);
  const max = meters.reduce((high, value) => Math.max(high, value), 0);
  const first = Math.ceil(min / step) * step;
  for (let level = first; level <= max; level += step) {
    for (let row = 0; row < rows - 1; row++) {
      for (let column = 0; column < columns - 1; column++) {
        const tl = meters[row * columns + column];
        const tr = meters[row * columns + column + 1];
        const br = meters[(row + 1) * columns + column + 1];
        const bl = meters[(row + 1) * columns + column];
        let bits = 0;
        if (tl >= level) bits |= 8;
        if (tr >= level) bits |= 4;
        if (br >= level) bits |= 2;
        if (bl >= level) bits |= 1;
        if (bits === 0 || bits === 15) continue;
        const top = column + lerp(tl, tr, level);
        const right = row + lerp(tr, br, level);
        const bottom = column + lerp(bl, br, level);
        const left = row + lerp(tl, bl, level);
        const add = (ax: number, ay: number, bx: number, by: number) => lines.push({ level, ax, ay, bx, by });
        switch (bits) {
          case 1:
          case 14:
            add(column, left, bottom, row + 1);
            break;
          case 2:
          case 13:
            add(bottom, row + 1, column + 1, right);
            break;
          case 3:
          case 12:
            add(column, left, column + 1, right);
            break;
          case 4:
          case 11:
            add(top, row, column + 1, right);
            break;
          case 6:
          case 9:
            add(top, row, bottom, row + 1);
            break;
          case 7:
          case 8:
            add(column, left, top, row);
            break;
          case 5:
            add(column, left, top, row);
            add(bottom, row + 1, column + 1, right);
            break;
          case 10:
            add(column, left, bottom, row + 1);
            add(top, row, column + 1, right);
            break;
          default:
            break;
        }
      }
    }
  }
  return lines;
}

function lerp(a: number, b: number, level: number): number {
  const span = b - a;
  if (span === 0) return 0.5;
  return Math.min(1, Math.max(0, (level - a) / span));
}
