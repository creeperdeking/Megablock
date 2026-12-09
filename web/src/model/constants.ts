export const CELL_METERS = 3;
export const BLOCK_CELLS = 256;
export const INFRA_CELLS = 128;
export const CELL_PIXELS = 16;
export const BLOCK_PIXELS = BLOCK_CELLS * CELL_PIXELS;
export const CITY_CELLS = 65536;
export const MAX_FLOORS = 40;
export const SQUARE_METERS_PER_RESIDENT = 30;
export const SQUARE_METERS_PER_JOB = 20;
export const PARCEL_DEPTH_METERS = 48;
export const START_YEAR = 1866;

export const USES = ["Residential", "Office", "Commercial", "Industrial", "Services", "Mixed"] as const;
export type UseName = (typeof USES)[number];

export const USE_ID: Record<UseName, number> = {
  Residential: 1,
  Office: 2,
  Mixed: 3,
  Commercial: 4,
  Industrial: 5,
  Services: 6,
};

export const USE_COLOR: Record<number, string> = {
  1: "#56a860",
  2: "#966ec4",
  3: "#8e6cb0",
  4: "#4884cc",
  5: "#dcc448",
  6: "#eceef0",
};

export function useName(use: number): string {
  return USES.find((name) => USE_ID[name] === use) ?? "Residential";
}

export function isWorkplace(use: number): boolean {
  return use === 2 || use === 4 || use === 5 || use === 6;
}

export const INFRA_KINDS = ["Railway", "Highway", "Aqueduct", "Dam", "PowerGrid", "Conduit"] as const;
export type InfraKind = (typeof INFRA_KINDS)[number];

export const INFRA_COLOR: Record<InfraKind, number> = {
  Railway: 0x0a0a0a,
  Highway: 0xe68c2e,
  Aqueduct: 0x409ec7,
  Dam: 0xc7a36b,
  PowerGrid: 0xf2d638,
  Conduit: 0x59c7f2,
};

export const INFRA_WIDTH: Record<InfraKind, number> = {
  Railway: 1.6,
  Highway: 7,
  Aqueduct: 4,
  Dam: 6,
  PowerGrid: 4,
  Conduit: 5,
};

export const LANE_KINDS = [
  "Travel",
  "Shoulder",
  "Median",
  "Rail",
  "Walk",
  "Sidewalk",
  "Bike",
  "Transit",
  "Tram",
  "Parking",
  "Barrier",
  "Dirt",
  "Gravel",
  "Grass",
] as const;

export const SPEEDS = [
  { label: "30 km/h", width: 2.5, outer: 2.5 },
  { label: "50 km/h", width: 3, outer: 3 },
  { label: "70 km/h", width: 3.2, outer: 3.2 },
  { label: "90+ km/h", width: 3.25, outer: 3.5 },
];

export function formatCount(value: number): string {
  if (!Number.isFinite(value) || value === 0) return "0";
  const magnitude = Math.abs(value);
  const figures = Math.floor(Math.log10(magnitude)) + 1;
  const scale = 10 ** (figures - 3);
  const rounded = Math.round(value / scale) * scale;
  const shown = Math.abs(rounded);
  if (shown === 0) return "0";
  if (shown >= 100) return rounded.toLocaleString("en-US", { maximumFractionDigits: 0 });
  const decimals = Math.max(0, 3 - (Math.floor(Math.log10(shown)) + 1));
  return rounded.toLocaleString("en-US", { maximumFractionDigits: decimals, minimumFractionDigits: decimals });
}
