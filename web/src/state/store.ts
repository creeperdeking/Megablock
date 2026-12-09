import { create } from "zustand";
import { listJson, readBytes, readJson, readText, removeFile, writeJson, writeText } from "../data/api";
import {
  BLOCK_CELLS,
  CELL_METERS,
  CELL_PIXELS,
  CITY_CELLS,
  INFRA_CELLS,
  INFRA_KINDS,
  SQUARE_METERS_PER_JOB,
  SQUARE_METERS_PER_RESIDENT,
  START_YEAR,
  type InfraKind,
} from "../model/constants";
import { loadSchedules } from "../model/population";
import { type BlockRoad, type BlockZone } from "../model/blocks";
import { blockHasRiver, infraLabel, infraPrompt, projectCorner, snapCorner } from "../model/trace";
import { designFor, readZone, residentialDesign, writeZone, type SavedZone, type ZoneDesign } from "../model/zones";

export type Tab = "map" | "block" | "road" | "zone";
export type Tool = "select" | "infrastructure" | "block" | "erase" | "measure";

export interface Placement {
  templateId: string;
  x: number;
  y: number;
}

export interface InfraNode {
  id: number;
  x: number;
  y: number;
}

export interface InfraEdge {
  from: number;
  to: number;
  kind: InfraKind;
  extra: Record<string, unknown>;
}

export interface Junction {
  x: number;
  y: number;
  kind: "Separated" | "Connected";
}

export interface HydroPlant {
  x: number;
  y: number;
  power: number;
}

export interface TemplateStats {
  floorAreaM2: number;
  populationCapacity: number;
  jobs: number;
  roadCapacityPerHour: number;
}

export interface Template {
  id: string;
  name: string;
  width: number;
  height: number;
  mirror: number;
  cells: number[];
  zones: BlockZone[];
  roads: BlockRoad[];
  stats: TemplateStats;
  raw: Record<string, unknown>;
}

export interface RoadLane {
  kind: number;
  paved: number;
  grass: number;
}

export interface RoadDesign {
  id: string;
  name: string;
  speed: number;
  divider: number;
  lanes: RoadLane[];
}

export interface RiverEdge {
  litersPerSecond: number;
  points: [number, number][];
}

export interface Layers {
  altitude: boolean;
  rivers: boolean;
  contours: boolean;
  elevations: boolean;
  blocks: boolean;
  infrastructure: boolean;
}

export interface GameState {
  ready: boolean;
  error: string | null;
  tab: Tab;
  year: number;
  width: number;
  height: number;
  placements: Placement[];
  nodes: InfraNode[];
  edges: InfraEdge[];
  junctions: Junction[];
  hydroPlants: HydroPlant[];
  templates: Template[];
  zones: SavedZone[];
  roads: RoadDesign[];
  elevation: Int16Array | null;
  elevationColumns: number;
  rivers: RiverEdge[];
  layers: Layers;
  cameraX: number;
  cameraY: number;
  zoom: number;
  tool: Tool;
  infraKind: InfraKind;
  waterOpen: boolean;
  powerOpen: boolean;
  traceTip: { x: number; y: number } | null;
  traceSegments: { x0: number; y0: number; x1: number; y1: number }[];
  measure: { x: number; y: number } | null;
  measureNote: string;
  selectedTemplateId: string | null;
  editingTemplateId: string | null;
  brush: number;
  selectedZoneId: string | null;
  selectedRoadId: string | null;
  status: string;
  load: () => Promise<void>;
  setTab: (tab: Tab) => void;
  setCamera: (x: number, y: number, zoom: number) => void;
  setTool: (tool: Tool) => void;
  setInfraKind: (kind: InfraKind) => void;
  setWaterOpen: (open: boolean) => void;
  setPowerOpen: (open: boolean) => void;
  toggleLayer: (layer: keyof Layers) => void;
  advanceYear: () => void;
  clickMap: (cellX: number, cellY: number) => void;
  undoTrace: () => void;
  finishTrace: () => void;
  selectTemplate: (id: string) => void;
  setBrush: (packed: number) => void;
  paintCell: (x: number, y: number) => void;
  commitTemplate: () => void;
  selectZone: (id: string) => void;
  updateZone: (design: ZoneDesign) => void;
  renameZone: (name: string) => void;
  createZone: (name: string, use: number) => Promise<void>;
  deleteZone: () => Promise<void>;
  selectRoad: (id: string) => void;
  updateRoad: (road: RoadDesign) => void;
  createRoad: () => Promise<void>;
  deleteRoad: () => Promise<void>;
  saveEdits: () => Promise<void>;
}

let cityRaw: Record<string, unknown> = {};
let viewTimer = 0;
let dataTimer = 0;

const defaultLayers = (): Layers => ({
  altitude: true,
  rivers: true,
  contours: true,
  elevations: true,
  blocks: true,
  infrastructure: true,
});

export const useGame = create<GameState>((set, get) => ({
  ready: false,
  error: null,
  tab: "map",
  year: START_YEAR,
  width: CITY_CELLS,
  height: CITY_CELLS,
  placements: [],
  nodes: [],
  edges: [],
  junctions: [],
  hydroPlants: [],
  templates: [],
  zones: [],
  roads: [],
  elevation: null,
  elevationColumns: 513,
  rivers: [],
  layers: defaultLayers(),
  cameraX: 480000,
  cameraY: 520000,
  zoom: 0.002,
  tool: "select",
  infraKind: "Highway",
  waterOpen: false,
  powerOpen: false,
  traceTip: null,
  traceSegments: [],
  measure: null,
  measureNote: "",
  selectedTemplateId: null,
  editingTemplateId: null,
  brush: packCell(3, 1, 1),
  selectedZoneId: null,
  selectedRoadId: null,
  status: "",

  load: async () => {
    try {
      const [city, view, zoneNames, templateNames, roadNames, elevation, rivers, lastZone] = await Promise.all([
        readJson<Record<string, unknown>>("/data/city.json"),
        readJson<Record<string, unknown>>("/data/view.json").catch(() => ({}) as Record<string, unknown>),
        listJson("zones"),
        listJson("templates"),
        listJson("roads"),
        readBytes("/data/terrain/elevation-half.bin"),
        readJson<{ edges: { litersPerSecond: number; points: [number, number][] }[] }>("/data/terrain/rivers.json"),
        readText("/data/zones/last.txt").catch(() => ""),
      ]);
      cityRaw = city;
      const zones = await Promise.all(
        zoneNames.map(async (name) => readZone(await readJson<Record<string, unknown>>(`/data/zones/${name}`))),
      );
      const templates = await Promise.all(
        templateNames.map(async (name) => readTemplate(await readJson<Record<string, unknown>>(`/data/templates/${name}`))),
      );
      const roads = await Promise.all(
        roadNames.map(async (name) => readRoad(await readJson<Record<string, unknown>>(`/data/roads/${name}`))),
      );
      await loadSchedules().catch(() => undefined);
      const mask = typeof view.layers === "number" ? view.layers : 63;
      const infrastructure = (city.infrastructure ?? {}) as Record<string, unknown>;
      set({
        ready: true,
        error: null,
        year: numberOf(city.year, START_YEAR),
        width: numberOf(city.width, CITY_CELLS),
        height: numberOf(city.height, CITY_CELLS),
        placements: Array.isArray(city.placements) ? (city.placements as Placement[]) : [],
        nodes: arrayOf<InfraNode>(infrastructure.nodes),
        edges: arrayOf<Record<string, unknown>>(infrastructure.edges).map(readEdge),
        junctions: arrayOf<{ x: number; y: number; kind?: string }>(infrastructure.junctions).map((junction) => ({
          x: junction.x,
          y: junction.y,
          kind: junctionKind(junction.kind),
        })),
        hydroPlants: arrayOf<{ x: number; y: number; power?: number; Power?: number }>(city.hydroPlants).map((plant) => ({
          x: plant.x,
          y: plant.y,
          power: plant.power ?? plant.Power ?? 0,
        })),
        templates,
        zones,
        roads,
        elevation: new Int16Array(elevation),
        rivers: rivers.edges.map((edge) => ({ litersPerSecond: edge.litersPerSecond, points: edge.points })),
        tab: view.tab === 1 ? "block" : view.tab === 2 ? "road" : view.tab === 3 ? "zone" : "map",
        cameraX: numberOf(view.mapX, 480000),
        cameraY: numberOf(view.mapY, 520000),
        zoom: numberOf(view.mapZoom, 0.002),
        layers: {
          altitude: (mask & 1) !== 0,
          rivers: (mask & 2) !== 0,
          contours: (mask & 4) !== 0,
          elevations: (mask & 8) !== 0,
          blocks: (mask & 16) !== 0,
          infrastructure: (mask & 32) !== 0,
        },
        selectedTemplateId: templates[0]?.id ?? null,
        editingTemplateId: templates[0]?.id ?? null,
        selectedZoneId: zones.some((zone) => zone.id === lastZone.trim()) ? lastZone.trim() : zones[0]?.id ?? null,
        selectedRoadId: roads[0]?.id ?? null,
      });
    } catch (error) {
      set({ error: error instanceof Error ? error.message : "The city could not be loaded." });
    }
  },

  setTab: (tab) => set({ tab }),

  setCamera: (cameraX, cameraY, zoom) => {
    const state = get();
    const margin = CELL_PIXELS * 8;
    const maxX = Math.max(-margin, state.width * CELL_PIXELS + margin);
    const maxY = Math.max(-margin, state.height * CELL_PIXELS + margin);
    set({
      cameraX: Math.min(maxX, Math.max(-margin, cameraX)),
      cameraY: Math.min(maxY, Math.max(-margin, cameraY)),
      zoom,
    });
  },

  setTool: (tool) => set({ tool, traceTip: null, traceSegments: [], measure: null, measureNote: "", waterOpen: false, powerOpen: false, status: "" }),
  setInfraKind: (infraKind) =>
    set({
      tool: "infrastructure",
      infraKind,
      traceTip: null,
      traceSegments: [],
      waterOpen: infraKind === "Aqueduct" || infraKind === "Dam" ? get().waterOpen : false,
      powerOpen: infraKind === "PowerGrid" || infraKind === "Conduit" ? get().powerOpen : false,
      status: infraPrompt(infraKind),
    }),
  setWaterOpen: (waterOpen) => set({ waterOpen, powerOpen: false }),
  setPowerOpen: (powerOpen) => set({ powerOpen, waterOpen: false }),
  toggleLayer: (layer) => set((state) => ({ layers: { ...state.layers, [layer]: !state.layers[layer] } })),

  advanceYear: () => {
    set((state) => ({ year: state.year + 2 }));
    scheduleCity();
  },

  clickMap: (cellX, cellY) => {
    const state = get();
    if (state.tool === "measure") {
      if (!state.measure) {
        set({ measure: { x: cellX, y: cellY }, measureNote: "Choose the other end." });
        return;
      }
      const dx = cellX - state.measure.x;
      const dy = cellY - state.measure.y;
      const meters = Math.hypot(dx, dy) * CELL_METERS;
      set({
        measure: null,
        measureNote: meters >= 1000 ? `${(meters / 1000).toFixed(2)} km` : `${Math.round(meters)} m`,
      });
      return;
    }
    if (state.tool === "block" && state.selectedTemplateId) {
      const template = state.templates.find((item) => item.id === state.selectedTemplateId);
      if (!template) return;
      const x = snap(cellX, BLOCK_CELLS);
      const y = snap(cellY, BLOCK_CELLS);
      set({
        placements: [...state.placements, { templateId: template.id, x, y }],
        status: `Placed ${template.name}.`,
      });
      scheduleCity();
      return;
    }
    if (state.tool === "erase") {
      const hit = [...state.placements].reverse().find((placement) => {
        const template = state.templates.find((item) => item.id === placement.templateId);
        const wide = template?.width ?? BLOCK_CELLS;
        const high = template?.height ?? BLOCK_CELLS;
        return cellX >= placement.x && cellY >= placement.y && cellX < placement.x + wide && cellY < placement.y + high;
      });
      if (!hit) return;
      set({ placements: state.placements.filter((placement) => placement !== hit), status: "Removed a block." });
      scheduleCity();
      return;
    }
    if (state.tool === "infrastructure") traceAt(set, get, cellX, cellY);
  },

  undoTrace: () => {
    const state = get();
    if (state.traceSegments.length > 0) {
      const last = state.traceSegments[state.traceSegments.length - 1];
      set({
        traceSegments: state.traceSegments.slice(0, -1),
        traceTip: { x: last.x0, y: last.y0 },
        status: "Removed the last corner.",
      });
      return;
    }
    if (state.traceTip) set({ traceTip: null, status: infraPrompt(state.infraKind) });
  },

  finishTrace: () => {
    const state = get();
    if (state.traceSegments.length === 0) {
      set({ traceTip: null, traceSegments: [], status: infraPrompt(state.infraKind) });
      return;
    }
    const built = commitSegments(state.nodes, state.edges, state.traceSegments, state.infraKind);
    set({
      nodes: built.nodes,
      edges: built.edges,
      traceTip: null,
      traceSegments: [],
      status: `Finished the ${infraLabel(state.infraKind).toLowerCase()}.`,
    });
    scheduleCity();
  },

  selectTemplate: (selectedTemplateId) =>
    set({ selectedTemplateId, editingTemplateId: selectedTemplateId, tool: "block", traceTip: null, traceSegments: [] }),
  setBrush: (brush) => set({ brush }),

  paintCell: (x, y) => {
    const state = get();
    const template = state.templates.find((item) => item.id === state.editingTemplateId);
    if (!template) return;
    const next = template.cells.slice();
    for (const point of mirrored(x, y, template.width, template.height, template.mirror)) {
      const index = point.y * template.width + point.x;
      if (index >= 0 && index < next.length) next[index] = state.brush;
    }
    const stats = statsOf(next);
    stats.roadCapacityPerHour = template.stats.roadCapacityPerHour;
    set({
      templates: state.templates.map((item) => (item.id === template.id ? { ...item, cells: next, stats } : item)),
    });
  },

  commitTemplate: () => scheduleTemplate(get().editingTemplateId),

  selectZone: (selectedZoneId) => {
    set({ selectedZoneId });
    void writeText("/data/zones/last.txt", selectedZoneId);
  },
  updateZone: (design) => {
    const id = get().selectedZoneId;
    set({
      zones: get().zones.map((zone) => (zone.id === id ? { ...zone, design } : zone)),
    });
    scheduleZone(id);
  },
  renameZone: (name) => {
    const id = get().selectedZoneId;
    set({ zones: get().zones.map((zone) => (zone.id === id ? { ...zone, name } : zone)) });
    scheduleZone(id);
  },
  createZone: async (name, use) => {
    const id = crypto.randomUUID().replace(/-/g, "");
    const zone: SavedZone = { id, name, design: designFor(use), raw: {} };
    set({ zones: [...get().zones, zone], selectedZoneId: id, status: "Created." });
    await writeJson(`/data/zones/${id}.json`, writeZone(zone));
    await writeText("/data/zones/last.txt", id);
  },
  deleteZone: async () => {
    const id = get().selectedZoneId;
    if (!id) return;
    const zones = get().zones.filter((zone) => zone.id !== id);
    set({ zones, selectedZoneId: zones[0]?.id ?? null, status: "Deleted." });
    await removeFile(`/data/zones/${id}.json`);
  },

  selectRoad: (selectedRoadId) => set({ selectedRoadId }),
  updateRoad: (road) => {
    set({ roads: get().roads.map((item) => (item.id === road.id ? road : item)) });
    scheduleRoad(road.id);
  },
  createRoad: async () => {
    const id = crypto.randomUUID().replace(/-/g, "");
    const road: RoadDesign = {
      id,
      name: "New road",
      speed: 1,
      divider: 1,
      lanes: [
        { kind: 5, paved: 1.5, grass: 0 },
        { kind: 0, paved: 3, grass: 0 },
        { kind: 0, paved: 3, grass: 0 },
        { kind: 5, paved: 1.5, grass: 0 },
      ],
    };
    road.divider = 2;
    set({ roads: [...get().roads, road], selectedRoadId: id });
    await writeJson(`/data/roads/${id}.json`, road);
  },
  deleteRoad: async () => {
    const id = get().selectedRoadId;
    if (!id) return;
    const roads = get().roads.filter((road) => road.id !== id);
    set({ roads, selectedRoadId: roads[0]?.id ?? null });
    await removeFile(`/data/roads/${id}.json`);
  },

  saveEdits: async () => {
    window.clearTimeout(viewTimer);
    window.clearTimeout(dataTimer);
    const state = get();
    await writeView(state);
    await writeCity(state);
    await Promise.all([
      ...state.zones.map((zone) => writeJson(`/data/zones/${zone.id}.json`, writeZone(zone))),
      ...state.roads.map((road) => writeJson(`/data/roads/${road.id}.json`, road)),
      ...state.templates.map((template) => writeTemplate(template)),
    ]);
    set({ status: "Saved." });
  },
}));

const dirtyZones = new Set<string>();
const dirtyRoads = new Set<string>();
const dirtyTemplates = new Set<string>();
let cityDirty = false;

function scheduleCity(): void {
  cityDirty = true;
  scheduleData();
}

function scheduleZone(id: string | null): void {
  if (id) dirtyZones.add(id);
  scheduleData();
}

function scheduleRoad(id: string): void {
  dirtyRoads.add(id);
  scheduleData();
}

function scheduleTemplate(id: string | null): void {
  if (id) dirtyTemplates.add(id);
  scheduleData();
}

function scheduleData(): void {
  window.clearTimeout(dataTimer);
  dataTimer = window.setTimeout(() => {
    void flushData();
  }, 400);
}

async function flushData(): Promise<void> {
  const state = useGame.getState();
  const zones = [...dirtyZones];
  const roads = [...dirtyRoads];
  const templates = [...dirtyTemplates];
  const writeCityNow = cityDirty;
  dirtyZones.clear();
  dirtyRoads.clear();
  dirtyTemplates.clear();
  cityDirty = false;
  if (writeCityNow) await writeCity(state);
  await Promise.all([
    ...zones.map((id) => {
      const zone = state.zones.find((item) => item.id === id);
      return zone ? writeJson(`/data/zones/${id}.json`, writeZone(zone)) : Promise.resolve();
    }),
    ...roads.map((id) => {
      const road = state.roads.find((item) => item.id === id);
      return road ? writeJson(`/data/roads/${id}.json`, road) : Promise.resolve();
    }),
    ...templates.map((id) => {
      const template = state.templates.find((item) => item.id === id);
      return template ? writeTemplate(template) : Promise.resolve();
    }),
  ]);
}

async function writeView(state: GameState): Promise<void> {
  const mask =
    (state.layers.altitude ? 1 : 0) |
    (state.layers.rivers ? 2 : 0) |
    (state.layers.contours ? 4 : 0) |
    (state.layers.elevations ? 8 : 0) |
    (state.layers.blocks ? 16 : 0) |
    (state.layers.infrastructure ? 32 : 0);
  const tab = state.tab === "block" ? 1 : state.tab === "road" ? 2 : state.tab === "zone" ? 3 : 0;
  await writeJson("/data/view.json", {
    tab,
    mapX: state.cameraX,
    mapY: state.cameraY,
    mapZoom: state.zoom,
    layers: mask,
  });
}

async function writeCity(state: GameState): Promise<void> {
  const next = {
    ...cityRaw,
    year: state.year,
    width: state.width,
    height: state.height,
    placements: state.placements,
    hydroPlants: state.hydroPlants.map((plant) => ({ x: plant.x, y: plant.y, power: plant.power })),
    infrastructure: {
      ...((cityRaw.infrastructure as Record<string, unknown> | undefined) ?? {}),
      nodes: state.nodes,
      edges: state.edges.map((edge) => ({ ...edge.extra, from: edge.from, to: edge.to, kind: edge.extra.kind ?? edge.kind })),
      junctions: state.junctions.map((junction) => ({
        x: junction.x,
        y: junction.y,
        kind: junction.kind === "Connected" ? "Connected" : "GradeSeparated",
      })),
    },
  };
  await writeJson("/data/city.json", next);
  cityRaw = next;
}

function writeTemplate(template: Template): Promise<void> {
  return writeJson(`/data/templates/${template.id}.json`, {
    ...template.raw,
    name: template.name,
    width: template.width,
    height: template.height,
    mirror: template.mirror,
    cells: template.cells,
    stats: template.stats,
  });
}

function readEdge(raw: Record<string, unknown>): InfraEdge {
  const kind = String(raw.kind ?? "Highway");
  return {
    from: numberOf(raw.from, 0),
    to: numberOf(raw.to, 0),
    kind: (INFRA_KINDS as readonly string[]).includes(kind) ? (kind as InfraKind) : "Highway",
    extra: raw,
  };
}

function junctionKind(kind: string | undefined): "Separated" | "Connected" {
  return kind === "Connected" || kind === "Stack" || kind === "Cloverleaf" || kind === "Trumpet" ? "Connected" : "Separated";
}

function traceAt(
  set: (partial: Partial<GameState>) => void,
  get: () => GameState,
  cellX: number,
  cellY: number,
): void {
  const state = get();
  const corner = snapCorner(cellX, cellY, state.width, state.height);
  if (!corner) return;
  let plants = state.hydroPlants;
  let placedPlant = false;
  if (state.infraKind === "Conduit") {
    const originX = Math.floor(cellX / INFRA_CELLS) * INFRA_CELLS;
    const originY = Math.floor(cellY / INFRA_CELLS) * INFRA_CELLS;
    const exists = plants.some((plant) => plant.x === originX && plant.y === originY);
    if (!exists && originX >= 0 && originY >= 0 && blockHasRiver(state.rivers, originX, originY)) {
      plants = [...plants, { x: originX, y: originY, power: 0 }];
      placedPlant = true;
    }
  }
  if (!state.traceTip) {
    set({
      hydroPlants: plants,
      traceTip: corner,
      status:
        state.infraKind === "Dam"
          ? "Click the other end of the dam."
          : `Click the next point for the ${infraLabel(state.infraKind).toLowerCase()}.`,
    });
    if (placedPlant) scheduleCity();
    return;
  }
  const end = state.infraKind === "Dam" ? corner : projectCorner(state.traceTip, corner);
  if (end.x === state.traceTip.x && end.y === state.traceTip.y) {
    set({ hydroPlants: plants, status: "Click a different point." });
    if (placedPlant) scheduleCity();
    return;
  }
  if (stretchTaken(state, state.traceTip.x, state.traceTip.y, end.x, end.y)) {
    set({ hydroPlants: plants, status: "That stretch is already there." });
    if (placedPlant) scheduleCity();
    return;
  }
  const segment = { x0: state.traceTip.x, y0: state.traceTip.y, x1: end.x, y1: end.y };
  if (state.infraKind === "Dam") {
    const built = commitSegments(state.nodes, state.edges, [segment], "Dam");
    set({
      hydroPlants: plants,
      nodes: built.nodes,
      edges: built.edges,
      traceTip: null,
      traceSegments: [],
      status: "Placed a dam.",
    });
    scheduleCity();
    return;
  }
  set({
    hydroPlants: plants,
    traceSegments: [...state.traceSegments, segment],
    traceTip: end,
    status: `Traced ${infraLabel(state.infraKind).toLowerCase()}. Double-click to finish.`,
  });
  if (placedPlant) scheduleCity();
}

function stretchTaken(state: GameState, x0: number, y0: number, x1: number, y1: number): boolean {
  const at = new Map(state.nodes.map((node) => [node.id, node]));
  for (const edge of state.edges) {
    if (edge.kind !== state.infraKind) continue;
    const from = at.get(edge.from);
    const to = at.get(edge.to);
    if (!from || !to) continue;
    if ((samePoint(from, x0, y0) && samePoint(to, x1, y1)) || (samePoint(from, x1, y1) && samePoint(to, x0, y0))) return true;
  }
  return state.traceSegments.some(
    (segment) =>
      (segment.x0 === x0 && segment.y0 === y0 && segment.x1 === x1 && segment.y1 === y1) ||
      (segment.x0 === x1 && segment.y0 === y1 && segment.x1 === x0 && segment.y1 === y0),
  );
}

function samePoint(node: InfraNode, x: number, y: number): boolean {
  return Math.abs(node.x - x) < 0.5 && Math.abs(node.y - y) < 0.5;
}

function commitSegments(
  nodes: InfraNode[],
  edges: InfraEdge[],
  segments: { x0: number; y0: number; x1: number; y1: number }[],
  kind: InfraKind,
): { nodes: InfraNode[]; edges: InfraEdge[] } {
  let nextNodes = nodes;
  const nextEdges = [...edges];
  for (const segment of segments) {
    const from = takeNode(nextNodes, segment.x0, segment.y0);
    nextNodes = from.nodes;
    const to = takeNode(nextNodes, segment.x1, segment.y1);
    nextNodes = to.nodes;
    nextEdges.push({ from: from.id, to: to.id, kind, extra: { from: from.id, to: to.id, kind } });
  }
  return { nodes: nextNodes, edges: nextEdges };
}

function takeNode(nodes: InfraNode[], x: number, y: number): { nodes: InfraNode[]; id: number } {
  const found = nodes.find((node) => samePoint(node, x, y));
  if (found) return { nodes, id: found.id };
  const id = nodes.reduce((max, node) => Math.max(max, node.id), -1) + 1;
  return { nodes: [...nodes, { id, x, y }], id };
}

function snap(value: number, step: number): number {
  return Math.round(value / step) * step;
}

function numberOf(value: unknown, fallback: number): number {
  return typeof value === "number" && Number.isFinite(value) ? value : fallback;
}

function arrayOf<T>(value: unknown): T[] {
  return Array.isArray(value) ? (value as T[]) : [];
}

function readTemplate(raw: Record<string, unknown>): Template {
  const stats = (raw.stats ?? {}) as Partial<TemplateStats>;
  return {
    id: String(raw.id ?? ""),
    name: String(raw.name ?? "Block"),
    width: numberOf(raw.width, BLOCK_CELLS),
    height: numberOf(raw.height, BLOCK_CELLS),
    mirror: numberOf(raw.mirror, 1),
    cells: Array.isArray(raw.cells) ? (raw.cells as number[]) : [],
    zones: readBlockZones(raw.zones),
    roads: readBlockRoads(raw.network),
    stats: {
      floorAreaM2: stats.floorAreaM2 ?? 0,
      populationCapacity: stats.populationCapacity ?? 0,
      jobs: stats.jobs ?? 0,
      roadCapacityPerHour: stats.roadCapacityPerHour ?? 0,
    },
    raw,
  };
}

function readBlockZones(value: unknown): BlockZone[] {
  if (!Array.isArray(value)) return [];
  return value.map((item) => {
    const zone = item as Record<string, unknown>;
    return {
      x: numberOf(zone.x, 0),
      y: numberOf(zone.y, 0),
      use: numberOf(zone.use, 1),
      area: numberOf(zone.area, 0),
    };
  });
}

function readBlockRoads(value: unknown): BlockRoad[] {
  const network = (value ?? {}) as Record<string, unknown>;
  const nodes = new Map<number, { x: number; y: number }>();
  for (const item of arrayOf<Record<string, unknown>>(network.nodes)) {
    nodes.set(numberOf(item.id, 0), { x: numberOf(item.x, 0), y: numberOf(item.y, 0) });
  }
  const roads: BlockRoad[] = [];
  for (const item of arrayOf<Record<string, unknown>>(network.edges)) {
    const from = nodes.get(numberOf(item.from, -1));
    const to = nodes.get(numberOf(item.to, -1));
    if (!from || !to) continue;
    roads.push({ x0: from.x, y0: from.y, x1: to.x, y1: to.y, thickness: numberOf(item.thickness, 6) });
  }
  return roads;
}

function readRoad(raw: Record<string, unknown>): RoadDesign {
  const lanes = Array.isArray(raw.lanes) ? (raw.lanes as RoadLane[]) : [];
  return {
    id: String(raw.id ?? ""),
    name: String(raw.name ?? "Road"),
    speed: numberOf(raw.speed, 1),
    divider: numberOf(raw.divider, Math.ceil(lanes.length / 2)),
    lanes: lanes.map((lane) => ({ kind: lane.kind ?? 0, paved: lane.paved ?? 0, grass: lane.grass ?? 0 })),
  };
}

export function packCell(kind: number, floors: number, use: number): number {
  return (kind & 255) | ((floors & 255) << 8) | ((use & 255) << 16);
}

export function unpackCell(packed: number): { kind: number; floors: number; use: number } {
  return { kind: packed & 255, floors: (packed >> 8) & 255, use: (packed >> 16) & 255 };
}

function mirrored(x: number, y: number, width: number, height: number, mirror: number): { x: number; y: number }[] {
  const points = [
    { x, y },
    { x: width - 1 - x, y },
    { x, y: height - 1 - y },
    { x: width - 1 - x, y: height - 1 - y },
  ];
  if (mirror >= 2) {
    points.push(
      { x: y, y: x },
      { x: width - 1 - y, y: x },
      { x: y, y: height - 1 - x },
      { x: width - 1 - y, y: height - 1 - x },
    );
  }
  const seen = new Set<string>();
  return points.filter((point) => {
    if (point.x < 0 || point.y < 0 || point.x >= width || point.y >= height) return false;
    const key = `${point.x},${point.y}`;
    if (seen.has(key)) return false;
    seen.add(key);
    return true;
  });
}

function statsOf(cells: number[]): TemplateStats {
  let floor = 0;
  let population = 0;
  let jobs = 0;
  const area = CELL_METERS * CELL_METERS;
  for (const packed of cells) {
    const cell = unpackCell(packed);
    if (cell.kind !== 3) continue;
    const floors = Math.max(1, cell.floors);
    const gross = area * floors;
    floor += gross;
    if (cell.use === 2 || cell.use === 4 || cell.use === 5 || cell.use === 6) jobs += gross / SQUARE_METERS_PER_JOB;
    else if (cell.use === 3) {
      population += gross / (SQUARE_METERS_PER_RESIDENT * 2);
      jobs += gross / (SQUARE_METERS_PER_JOB * 2);
    } else population += gross / SQUARE_METERS_PER_RESIDENT;
  }
  return { floorAreaM2: floor, populationCapacity: population, jobs, roadCapacityPerHour: 0 };
}

export function cityTotals(state: Pick<GameState, "placements" | "templates">): { people: number; jobs: number } {
  let people = 0;
  let jobs = 0;
  for (const placement of state.placements) {
    const template = state.templates.find((item) => item.id === placement.templateId);
    if (!template) continue;
    people += template.stats.populationCapacity;
    jobs += template.stats.jobs;
  }
  return { people, jobs };
}

export function blankDesign(): ZoneDesign {
  return residentialDesign();
}
