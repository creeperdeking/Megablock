import { CELL_METERS, USE_COLOR } from "./constants";

export interface BlockZone {
  x: number;
  y: number;
  use: number;
  area: number;
}

export interface BlockRoad {
  x0: number;
  y0: number;
  x1: number;
  y1: number;
  thickness: number;
}

/** One pixel per cell. Zones sit on the parcel, then the roads cover their edges. */
export function paintBlock(
  context: CanvasRenderingContext2D,
  width: number,
  height: number,
  cells: number[],
  zones: BlockZone[],
  roads: BlockRoad[],
): void {
  context.fillStyle = "#2a2d34";
  context.fillRect(0, 0, width, height);
  if (cells.length > 0) {
    const image = context.getImageData(0, 0, width, height);
    for (let index = 0; index < cells.length && index < width * height; index++) {
      const packed = cells[index];
      if (!packed) continue;
      const use = (packed >> 16) & 255;
      const kind = packed & 255;
      const color = kind === 1 || kind === 2 ? [90, 98, 112] : kind === 3 ? hex(USE_COLOR[use] ?? USE_COLOR[1]) : null;
      if (!color) continue;
      image.data[index * 4] = color[0];
      image.data[index * 4 + 1] = color[1];
      image.data[index * 4 + 2] = color[2];
      image.data[index * 4 + 3] = 255;
    }
    context.putImageData(image, 0, 0);
  }
  for (const zone of zones) {
    const radius = Math.sqrt(Math.max(zone.area, 0) / Math.PI) / CELL_METERS;
    if (radius < 0.5) continue;
    context.beginPath();
    context.fillStyle = USE_COLOR[zone.use] ?? USE_COLOR[1];
    context.arc(zone.x, zone.y, radius, 0, Math.PI * 2);
    context.fill();
  }
  context.lineCap = "round";
  context.strokeStyle = "#5a6270";
  for (const road of roads) {
    context.lineWidth = Math.max(road.thickness / CELL_METERS, 1);
    context.beginPath();
    context.moveTo(road.x0, road.y0);
    context.lineTo(road.x1, road.y1);
    context.stroke();
  }
}

function hex(value: string): [number, number, number] {
  const parsed = Number.parseInt(value.slice(1), 16);
  return [(parsed >> 16) & 255, (parsed >> 8) & 255, parsed & 255];
}
