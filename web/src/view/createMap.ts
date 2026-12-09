import { Application, Container, Graphics, Sprite, Text, Texture } from "pixi.js";
import { paintBlock } from "../model/blocks";
import { BLOCK_CELLS, BLOCK_PIXELS, CELL_PIXELS, INFRA_CELLS, INFRA_COLOR, INFRA_WIDTH, type InfraKind } from "../model/constants";
import { contours, terrainImage, type ContourLine } from "../model/terrain";
import { projectCorner, snapCorner } from "../model/trace";
import { useGame, type GameState, type Template } from "../state/store";

const MIN_ZOOM = 0.0004;
const MAX_ZOOM = 8;

export interface MapHandle {
  sync: (state: GameState) => void;
  destroy: () => void;
}

export async function createMap(host: HTMLElement): Promise<MapHandle> {
  const app = new Application();
  await app.init({
    resizeTo: host,
    background: 0x1c1e24,
    antialias: true,
    autoDensity: true,
    resolution: Math.min(window.devicePixelRatio || 1, 2),
  });
  host.appendChild(app.canvas);

  const world = new Container();
  app.stage.addChild(world);
  const terrain = new Sprite();
  const grid = new Graphics();
  const contourSprite = new Sprite();
  const rivers = new Graphics();
  const network = new Graphics();
  const blocks = new Container();
  const labels = new Container();
  const guide = new Graphics();
  world.addChild(terrain, grid, contourSprite, rivers, network, blocks, labels, guide);

  let dragging = false;
  let lastX = 0;
  let lastY = 0;
  let lastPressAt = 0;
  let lastPressX = 0;
  let lastPressY = 0;
  let pointerCell: { x: number; y: number } | null = null;
  let gridStamp = "";
  let guideStamp = "";
  let elevationStamp = 0;
  let riverStamp = "";
  let edgeStamp = "";
  let blockStamp = "";
  let labelStamp = "";

  const applyCamera = (state: GameState) => {
    const view = app.screen;
    world.position.set(view.width / 2 - state.cameraX * state.zoom, view.height / 2 - state.cameraY * state.zoom);
    world.scale.set(state.zoom);
  };

  app.stage.eventMode = "static";
  app.stage.hitArea = app.screen;
  app.stage.on("pointerdown", (event) => {
    const state = useGame.getState();
    if (event.button === 2 && state.tool === "infrastructure") {
      state.undoTrace();
      return;
    }
    dragging = event.button === 1 || event.button === 2 || state.tool === "select";
    lastX = event.global.x;
    lastY = event.global.y;
    if (dragging) return;
    const cellX = (event.global.x - world.x) / state.zoom / CELL_PIXELS;
    const cellY = (event.global.y - world.y) / state.zoom / CELL_PIXELS;
    const now = performance.now();
    const doubleClick = now - lastPressAt < 500 && Math.hypot(event.global.x - lastPressX, event.global.y - lastPressY) < 8;
    lastPressAt = now;
    lastPressX = event.global.x;
    lastPressY = event.global.y;
    if (doubleClick && state.tool === "infrastructure" && state.infraKind !== "Dam") {
      state.finishTrace();
      return;
    }
    if (state.waterOpen && !(state.tool === "infrastructure" && (state.infraKind === "Aqueduct" || state.infraKind === "Dam")))
      state.setWaterOpen(false);
    if (state.powerOpen && !(state.tool === "infrastructure" && (state.infraKind === "PowerGrid" || state.infraKind === "Conduit")))
      state.setPowerOpen(false);
    state.clickMap(cellX, cellY);
  });
  app.stage.on("pointerup", () => {
    dragging = false;
  });
  app.stage.on("pointerupoutside", () => {
    dragging = false;
  });
  const trackPointer = (event: { global: { x: number; y: number } }) => {
    const state = useGame.getState();
    pointerCell = {
      x: (event.global.x - world.x) / state.zoom / CELL_PIXELS,
      y: (event.global.y - world.y) / state.zoom / CELL_PIXELS,
    };
    drawGuide(guide, state, pointerCell);
  };
  app.stage.on("pointermove", (event) => {
    if (dragging) {
      const state = useGame.getState();
      const dx = event.global.x - lastX;
      const dy = event.global.y - lastY;
      lastX = event.global.x;
      lastY = event.global.y;
      state.setCamera(state.cameraX - dx / state.zoom, state.cameraY - dy / state.zoom, state.zoom);
    }
    trackPointer(event);
  });
  host.addEventListener("wheel", (event) => {
    event.preventDefault();
    const state = useGame.getState();
    const next = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, state.zoom * (event.deltaY < 0 ? 1.12 : 1 / 1.12)));
    const rect = host.getBoundingClientRect();
    const cursorX = event.clientX - rect.left;
    const cursorY = event.clientY - rect.top;
    const worldX = (cursorX - app.screen.width / 2) / state.zoom + state.cameraX;
    const worldY = (cursorY - app.screen.height / 2) / state.zoom + state.cameraY;
    state.setCamera(worldX - (cursorX - app.screen.width / 2) / next, worldY - (cursorY - app.screen.height / 2) / next, next);
  }, { passive: false });
  host.addEventListener("contextmenu", (event) => event.preventDefault());

  const held = new Set<string>();
  const onKeyDown = (event: KeyboardEvent) => {
    if (event.ctrlKey || event.altKey || event.metaKey) return;
    const target = event.target;
    if (target instanceof HTMLElement && (target.closest("input, textarea, select") || target.isContentEditable)) return;
    const key = event.key.toLowerCase();
    if (key !== "w" && key !== "a" && key !== "s" && key !== "d") return;
    event.preventDefault();
    held.add(key);
  };
  const onKeyUp = (event: KeyboardEvent) => held.delete(event.key.toLowerCase());
  const onBlur = () => held.clear();
  window.addEventListener("keydown", onKeyDown);
  window.addEventListener("keyup", onKeyUp);
  window.addEventListener("blur", onBlur);
  const panKeys = () => {
    let x = (held.has("d") ? 1 : 0) - (held.has("a") ? 1 : 0);
    let y = (held.has("s") ? 1 : 0) - (held.has("w") ? 1 : 0);
    if (x === 0 && y === 0) return;
    const length = Math.hypot(x, y);
    x /= length;
    y /= length;
    const state = useGame.getState();
    const speed = (1350 * app.ticker.deltaMS) / 1000 / state.zoom;
    state.setCamera(state.cameraX + x * speed, state.cameraY + y * speed, state.zoom);
  };
  app.ticker.add(panKeys);

  const sync = (state: GameState) => {
    applyCamera(state);
    terrain.visible = state.layers.altitude;
    contourSprite.visible = state.layers.contours;
    labels.visible = state.layers.contours && state.layers.elevations;
    rivers.visible = state.layers.rivers;
    blocks.visible = state.layers.blocks;
    network.visible = state.layers.infrastructure;

    if (state.elevation && elevationStamp !== state.elevation.length) {
      elevationStamp = state.elevation.length;
      const columns = state.elevationColumns;
      const rows = state.elevation.length / columns;
      const image = terrainImage(state.elevation, columns, rows);
      const canvas = document.createElement("canvas");
      canvas.width = columns;
      canvas.height = rows;
      canvas.getContext("2d")?.putImageData(image, 0, 0);
      terrain.texture?.destroy(true);
      terrain.texture = Texture.from(canvas);
      const span = (columns - 1) * 128 * CELL_PIXELS;
      terrain.width = span;
      terrain.height = (rows - 1) * 128 * CELL_PIXELS;
      paintContours(contourSprite, labels, state.elevation, columns, rows);
    }

    const widen = state.waterOpen || (state.tool === "infrastructure" && (state.infraKind === "Aqueduct" || state.infraKind === "Dam"));
    const riverKey = `${state.rivers.length}:${widen}:${state.zoom.toFixed(4)}`;
    if (riverKey !== riverStamp) {
      riverStamp = riverKey;
      drawRivers(rivers, state, widen);
    }

    const edgeKey = `${state.edges.length}:${state.junctions.length}:${state.hydroPlants.length}:${state.nodes.length}:${state.zoom.toFixed(4)}`;
    if (edgeKey !== edgeStamp) {
      edgeStamp = edgeKey;
      drawNetwork(network, state);
    }

    const blockKey = `${state.placements.map((placement) => `${placement.templateId}@${placement.x},${placement.y}`).join("|")}:${state.templates.map((template) => template.stats.floorAreaM2).join(",")}`;
    if (blockKey !== blockStamp) {
      blockStamp = blockKey;
      drawBlocks(blocks, state);
    }

    const gridKey = `${state.zoom.toFixed(4)}:${state.width}:${state.height}:${state.tool === "infrastructure"}`;
    if (gridKey !== gridStamp) {
      gridStamp = gridKey;
      drawCityGrid(grid, state);
    }
    const guideKey = `${state.tool}:${state.infraKind}:${state.zoom.toFixed(4)}:${state.traceTip?.x ?? ""},${state.traceTip?.y ?? ""}:${state.traceSegments.map((segment) => `${segment.x0},${segment.y0},${segment.x1},${segment.y1}`).join(";")}:${state.edges.length}`;
    if (guideKey !== guideStamp) {
      guideStamp = guideKey;
      drawGuide(guide, state, pointerCell);
    }

    const labelScale = 0.9 / Math.max(state.zoom, 0.0001);
    for (const child of labels.children) child.scale.set(labelScale);
    const shown = `${state.layers.elevations}:${elevationStamp}`;
    if (shown !== labelStamp) labelStamp = shown;
  };

  return {
    sync,
    destroy: () => {
      app.ticker.remove(panKeys);
      window.removeEventListener("keydown", onKeyDown);
      window.removeEventListener("keyup", onKeyUp);
      window.removeEventListener("blur", onBlur);
      app.destroy(true);
    },
  };
}

function paintContours(sprite: Sprite, labels: Container, meters: Int16Array, columns: number, rows: number): void {
  const canvas = document.createElement("canvas");
  canvas.width = 2048;
  canvas.height = 2048;
  const context = canvas.getContext("2d");
  if (!context) return;
  context.clearRect(0, 0, canvas.width, canvas.height);
  context.lineWidth = 1;
  const scaleX = canvas.width / (columns - 1);
  const scaleY = canvas.height / (rows - 1);
  const lines = contours(meters, columns, rows, 50);
  for (const line of lines) {
    context.strokeStyle = line.level === 0 ? "rgba(40, 110, 170, 0.95)" : line.level % 100 === 0 ? "rgba(40, 28, 18, 0.85)" : "rgba(70, 55, 36, 0.45)";
    context.beginPath();
    context.moveTo(line.ax * scaleX, line.ay * scaleY);
    context.lineTo(line.bx * scaleX, line.by * scaleY);
    context.stroke();
  }
  sprite.texture?.destroy(true);
  sprite.texture = Texture.from(canvas);
  const spanX = (columns - 1) * 128 * CELL_PIXELS;
  const spanY = (rows - 1) * 128 * CELL_PIXELS;
  sprite.width = spanX;
  sprite.height = spanY;
  placeLabels(labels, lines.filter((line) => line.level > 0 && line.level % 100 === 0));
}

function placeLabels(labels: Container, lines: ContourLine[]): void {
  labels.removeChildren().forEach((child) => child.destroy());
  const seen = new Set<string>();
  const ordered = [...lines].sort((left, right) => right.level - left.level);
  for (const line of ordered) {
    const gx = (line.ax + line.bx) / 2;
    const gy = (line.ay + line.by) / 2;
    const key = `${line.level}:${Math.round(gx / 28)}:${Math.round(gy / 28)}`;
    if (seen.has(key)) continue;
    seen.add(key);
    const text = new Text({
      text: String(line.level),
      style: { fill: 0x2a1c12, fontSize: 18, fontWeight: "600" },
    });
    text.anchor.set(0.5);
    text.position.set(gx * 128 * CELL_PIXELS, gy * 128 * CELL_PIXELS);
    labels.addChild(text);
    if (labels.children.length > 70) break;
  }
}

function drawRivers(graphics: Graphics, state: GameState, widen: boolean): void {
  graphics.clear();
  const edges = widen ? [...state.rivers].sort((a, b) => a.litersPerSecond - b.litersPerSecond) : state.rivers;
  for (const edge of edges) {
    if (edge.points.length < 2) continue;
    const scale = widen ? Math.sqrt(Math.max(edge.litersPerSecond, 0) / 1000) : 1;
    graphics.moveTo(edge.points[0][0] * BLOCK_PIXELS, edge.points[0][1] * BLOCK_PIXELS);
    for (let index = 1; index < edge.points.length; index++) {
      graphics.lineTo(edge.points[index][0] * BLOCK_PIXELS, edge.points[index][1] * BLOCK_PIXELS);
    }
    graphics.stroke({ width: worldWidth(Math.max(1.2, 2.6 * scale), state.zoom), color: 0x1d6f8f, alpha: 0.95, cap: "round", join: "round" });
  }
}

function worldWidth(screenPixels: number, zoom: number): number {
  return screenPixels / Math.max(zoom, 0.0001);
}

function drawNetwork(graphics: Graphics, state: GameState): void {
  graphics.clear();
  const at = new Map(state.nodes.map((node) => [node.id, node]));
  for (const edge of state.edges) {
    const from = at.get(edge.from);
    const to = at.get(edge.to);
    if (!from || !to) continue;
    const kind = edge.kind as InfraKind;
    graphics
      .moveTo(from.x * CELL_PIXELS, from.y * CELL_PIXELS)
      .lineTo(to.x * CELL_PIXELS, to.y * CELL_PIXELS)
      .stroke({
        width: worldWidth(INFRA_WIDTH[kind] ?? 4, state.zoom),
        color: INFRA_COLOR[kind] ?? 0xb8bcc7,
        alpha: 0.95,
        cap: "round",
      });
  }
  for (const junction of state.junctions) {
    const side = (junction.kind === "Connected" ? 256 : 64) * CELL_PIXELS;
    const color = junction.kind === "Connected" ? 0xe6b847 : 0xd1ccb8;
    graphics.rect(junction.x * CELL_PIXELS - side / 2, junction.y * CELL_PIXELS - side / 2, side, side).fill({ color, alpha: 0.28 });
  }
  for (const plant of state.hydroPlants) {
    const size = INFRA_CELLS * CELL_PIXELS;
    graphics.rect(plant.x * CELL_PIXELS, plant.y * CELL_PIXELS, size, size).fill({ color: 0x1a526b, alpha: 0.9 });
    graphics.rect(plant.x * CELL_PIXELS, plant.y * CELL_PIXELS, size, size).stroke({ width: worldWidth(2, state.zoom), color: 0x73dcf2 });
  }
}

function drawCityGrid(graphics: Graphics, state: GameState): void {
  graphics.clear();
  strokeGrid(graphics, state.width, state.height, BLOCK_CELLS, state.zoom, 1);
  if (state.tool === "infrastructure") strokeGrid(graphics, state.width, state.height, INFRA_CELLS, state.zoom, 0.45);
}

function strokeGrid(graphics: Graphics, cellsWide: number, cellsHigh: number, step: number, zoom: number, strength: number): void {
  const gap = step * CELL_PIXELS * zoom;
  const alpha = Math.min(1, Math.max(0, (gap - 4) / 18)) * 0.82 * strength;
  if (alpha < 0.03) return;
  for (let cell = 0; cell <= cellsWide; cell += step) {
    graphics.moveTo(cell * CELL_PIXELS, 0).lineTo(cell * CELL_PIXELS, cellsHigh * CELL_PIXELS);
  }
  for (let cell = 0; cell <= cellsHigh; cell += step) {
    graphics.moveTo(0, cell * CELL_PIXELS).lineTo(cellsWide * CELL_PIXELS, cell * CELL_PIXELS);
  }
  graphics.stroke({ width: 1.15, color: 0x464c5a, alpha, pixelLine: true });
}

function drawGuide(graphics: Graphics, state: GameState, pointer: { x: number; y: number } | null): void {
  graphics.clear();
  if (state.tool !== "infrastructure") return;
  const color = INFRA_COLOR[state.infraKind] ?? 0xb8bcc7;
  const width = worldWidth(INFRA_WIDTH[state.infraKind] ?? 4, state.zoom);
  for (const segment of state.traceSegments) {
    graphics
      .moveTo(segment.x0 * CELL_PIXELS, segment.y0 * CELL_PIXELS)
      .lineTo(segment.x1 * CELL_PIXELS, segment.y1 * CELL_PIXELS)
      .stroke({ width, color, alpha: 0.95, cap: "round" });
  }
  const hover = pointer ? snapCorner(pointer.x, pointer.y, state.width, state.height) : null;
  if (state.traceTip && hover) {
    const end = state.infraKind === "Dam" ? hover : projectCorner(state.traceTip, hover);
    if (end.x !== state.traceTip.x || end.y !== state.traceTip.y) {
      graphics
        .moveTo(state.traceTip.x * CELL_PIXELS, state.traceTip.y * CELL_PIXELS)
        .lineTo(end.x * CELL_PIXELS, end.y * CELL_PIXELS)
        .stroke({ width, color, alpha: 0.55, cap: "round" });
    }
  }
  const points = kindNodes(state);
  if (state.traceTip) points.push(state.traceTip);
  for (const segment of state.traceSegments) {
    points.push({ x: segment.x0, y: segment.y0 }, { x: segment.x1, y: segment.y1 });
  }
  if (hover) points.push(hover);
  const radius = 5.5 / Math.max(state.zoom, 0.0001);
  const ring = radius + 1.6 / Math.max(state.zoom, 0.0001);
  const seen = new Set<string>();
  for (const point of points) {
    const key = `${point.x},${point.y}`;
    if (seen.has(key)) continue;
    seen.add(key);
    graphics.circle(point.x * CELL_PIXELS, point.y * CELL_PIXELS, ring).fill({ color: 0x261f0d, alpha: 0.95 });
    graphics.circle(point.x * CELL_PIXELS, point.y * CELL_PIXELS, radius).fill({ color: 0xffdb2e });
  }
}

function kindNodes(state: GameState): { x: number; y: number }[] {
  const at = new Map(state.nodes.map((node) => [node.id, node]));
  const points: { x: number; y: number }[] = [];
  for (const edge of state.edges) {
    if (edge.kind !== state.infraKind) continue;
    const from = at.get(edge.from);
    const to = at.get(edge.to);
    if (from) points.push(from);
    if (to) points.push(to);
  }
  if (state.infraKind === "Conduit") {
    for (const plant of state.hydroPlants) points.push(plant);
  }
  return points;
}

const blockTextures = new Map<string, Texture>();

function drawBlocks(layer: Container, state: GameState): void {
  for (const child of layer.removeChildren()) child.destroy();
  for (const placement of state.placements) {
    const template = state.templates.find((item) => item.id === placement.templateId);
    const wide = (template?.width ?? 256) * CELL_PIXELS;
    const high = (template?.height ?? 256) * CELL_PIXELS;
    const sprite = new Sprite(template ? blockTexture(template) : Texture.WHITE);
    sprite.position.set(placement.x * CELL_PIXELS, placement.y * CELL_PIXELS);
    sprite.width = wide;
    sprite.height = high;
    layer.addChild(sprite);
  }
}

function blockTexture(template: Template): Texture {
  const stamp = `${template.id}:${template.stats.floorAreaM2}:${template.cells.length}`;
  const cached = blockTextures.get(stamp);
  if (cached) return cached;
  const canvas = document.createElement("canvas");
  canvas.width = Math.max(1, template.width);
  canvas.height = Math.max(1, template.height);
  const context = canvas.getContext("2d");
  if (context) paintBlock(context, canvas.width, canvas.height, template.cells, template.zones, template.roads);
  const texture = Texture.from(canvas);
  texture.source.scaleMode = "nearest";
  blockTextures.set(stamp, texture);
  return texture;
}

