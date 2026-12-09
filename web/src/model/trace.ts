import { BLOCK_CELLS, INFRA_CELLS, type InfraKind } from "./constants";

export interface GridPoint {
  x: number;
  y: number;
}

export function snapCorner(x: number, y: number, width: number, height: number): GridPoint | null {
  if (width < INFRA_CELLS || height < INFRA_CELLS) return null;
  const blockX = Math.min(width / INFRA_CELLS, Math.max(0, Math.round(x / INFRA_CELLS)));
  const blockY = Math.min(height / INFRA_CELLS, Math.max(0, Math.round(y / INFRA_CELLS)));
  return { x: blockX * INFRA_CELLS, y: blockY * INFRA_CELLS };
}

/** Snaps the second corner onto the nearer horizontal, vertical, or 45° line. */
export function projectCorner(origin: GridPoint, target: GridPoint): GridPoint {
  const ox = origin.x / INFRA_CELLS;
  const oy = origin.y / INFRA_CELLS;
  const dx = target.x / INFRA_CELLS - ox;
  const dy = target.y / INFRA_CELLS - oy;
  const adx = Math.abs(dx);
  const ady = Math.abs(dy);
  if (adx === 0 && ady === 0) return { x: origin.x, y: origin.y };
  if (nearer(adx, ady)) return { x: target.x, y: origin.y };
  if (nearer(ady, adx)) return { x: origin.x, y: target.y };
  const steps = Math.floor((adx + ady + 1) / 2);
  return {
    x: (ox + Math.sign(dx) * steps) * INFRA_CELLS,
    y: (oy + Math.sign(dy) * steps) * INFRA_CELLS,
  };
}

export function infraLabel(kind: InfraKind): string {
  if (kind === "PowerGrid") return "Power grid";
  if (kind === "Conduit") return "Hydro plant";
  return kind;
}

export function infraPrompt(kind: InfraKind): string {
  if (kind === "Dam") return "Dam. Click a point on the terrain.";
  if (kind === "Aqueduct") return "Aqueduct. Click a point on the half-block grid. Double-click to finish.";
  if (kind === "Conduit") return "Hydro powerplant. Click a block a river runs through. Click a point to run a conduit.";
  return `Trace ${infraLabel(kind).toLowerCase()}. Click a point on the half-block grid.`;
}

export function blockHasRiver(rivers: { points: [number, number][] }[], originX: number, originY: number): boolean {
  const bx = Math.floor(originX / BLOCK_CELLS);
  const by = Math.floor(originY / BLOCK_CELLS);
  for (const edge of rivers) {
    for (let index = 0; index < edge.points.length; index++) {
      const [x, y] = edge.points[index];
      if (x >= bx && x < bx + 1 && y >= by && y < by + 1) return true;
      if (index === 0) continue;
      const [px, py] = edge.points[index - 1];
      if (crossesBlock(px, py, x, y, bx, by)) return true;
    }
  }
  return false;
}

function nearer(major: number, minor: number): boolean {
  const sum = major + minor;
  return sum * sum <= 2 * major * major;
}

function crossesBlock(x0: number, y0: number, x1: number, y1: number, bx: number, by: number): boolean {
  const left = bx;
  const right = bx + 1;
  const top = by;
  const bottom = by + 1;
  if (Math.max(x0, x1) < left || Math.min(x0, x1) > right || Math.max(y0, y1) < top || Math.min(y0, y1) > bottom) return false;
  const inside = (x: number, y: number) => x >= left && x <= right && y >= top && y <= bottom;
  if (inside(x0, y0) || inside(x1, y1)) return true;
  return (
    crosses(x0, y0, x1, y1, left, top, right, top) ||
    crosses(x0, y0, x1, y1, right, top, right, bottom) ||
    crosses(x0, y0, x1, y1, right, bottom, left, bottom) ||
    crosses(x0, y0, x1, y1, left, bottom, left, top)
  );
}

function crosses(ax: number, ay: number, bx: number, by: number, cx: number, cy: number, dx: number, dy: number): boolean {
  const abx = bx - ax;
  const aby = by - ay;
  const cdx = dx - cx;
  const cdy = dy - cy;
  const denom = abx * cdy - aby * cdx;
  if (Math.abs(denom) < 1e-8) return false;
  const acx = cx - ax;
  const acy = cy - ay;
  const t = (acx * cdy - acy * cdx) / denom;
  const u = (acx * aby - acy * abx) / denom;
  return t >= 0 && t <= 1 && u >= 0 && u <= 1;
}
