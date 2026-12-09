import { CELL_METERS, MAX_FLOORS, PARCEL_DEPTH_METERS, SQUARE_METERS_PER_JOB, isWorkplace } from "./constants";

export interface ZoneDesign {
  use: number;
  maxFloors: number;
  coverage: number;
  households: number;
  peoplePerHousehold: number;
  livingSpacePerPersonM2: number;
  squareMetersPerJob: number;
}

export interface ZoneBuilding {
  hasBuilding: boolean;
  x: number;
  y: number;
  width: number;
  depth: number;
  floors: number;
}

export interface SavedZone {
  id: string;
  name: string;
  design: ZoneDesign;
  raw: Record<string, unknown>;
}

const WALL = 0.3;
const UNINHABITABLE = 0.15;

export function residentialDesign(): ZoneDesign {
  return {
    use: 1,
    maxFloors: 5,
    coverage: 0.6,
    households: 8,
    peoplePerHousehold: 2.5,
    livingSpacePerPersonM2: 36,
    squareMetersPerJob: SQUARE_METERS_PER_JOB,
  };
}

export function designFor(use: number): ZoneDesign {
  const design = residentialDesign();
  design.use = use === 0 ? 1 : use;
  if (isWorkplace(design.use)) design.maxFloors = 4;
  return design;
}

export function requestedFloor(design: ZoneDesign): number {
  return Math.max(design.households, 0) * Math.max(design.peoplePerHousehold, 0) * Math.max(design.livingSpacePerPersonM2, 0);
}

export function buildingOf(design: ZoneDesign): ZoneBuilding {
  const coverage = Math.min(1, Math.max(0, design.coverage));
  const floors = Math.min(MAX_FLOORS, Math.max(1, design.maxFloors | 0));
  const buildingDepth = coverage * PARCEL_DEPTH_METERS;
  const clearDepth = buildingDepth - WALL * 2;
  if (coverage <= 0 || clearDepth <= 0.05 || requestedFloor(design) <= 0) {
    return { hasBuilding: false, x: 0, y: 0, width: 0, depth: 0, floors };
  }
  const livedIn = 1 - UNINHABITABLE;
  const interior = requestedFloor(design) / floors / (livedIn > 0 ? livedIn : 1);
  const width = interior / clearDepth + WALL * 2;
  return {
    hasBuilding: true,
    x: 0,
    y: (PARCEL_DEPTH_METERS - buildingDepth) * 0.5,
    width,
    depth: buildingDepth,
    floors,
  };
}

export function lotWidth(design: ZoneDesign): number {
  return buildingOf(design).width;
}

export function lotArea(design: ZoneDesign): number {
  return lotWidth(design) * PARCEL_DEPTH_METERS;
}

export function populationOf(design: ZoneDesign): number {
  return Math.max(design.households, 0) * Math.max(design.peoplePerHousehold, 0);
}

export function jobsOf(design: ZoneDesign): number {
  const building = buildingOf(design);
  if (!building.hasBuilding || design.squareMetersPerJob <= 0) return 0;
  return (building.width * building.depth * building.floors) / design.squareMetersPerJob;
}

export function houseOf(design: ZoneDesign): { footprint: number; free: number } {
  const building = buildingOf(design);
  const lot = lotArea(design);
  if (!building.hasBuilding) return { footprint: 0, free: lot };
  const footprint = building.width * building.depth;
  return { footprint, free: Math.max(0, lot - footprint) };
}

export function cellsFor(design: ZoneDesign): { wide: number; high: number } {
  const wide = Math.max(1, Math.round(lotWidth(design) / CELL_METERS));
  const high = Math.max(1, Math.round(PARCEL_DEPTH_METERS / CELL_METERS));
  return { wide, high };
}

export function readZone(raw: Record<string, unknown>): SavedZone {
  const use = numberOf(raw.use, 1);
  const perPerson = raw.perPerson ?? raw.living;
  const legacyWidth = numberOf(raw.lotWidth, 18);
  const legacyDepth = Math.min(PARCEL_DEPTH_METERS, Math.max(0, numberOf(raw.depth, PARCEL_DEPTH_METERS)) || PARCEL_DEPTH_METERS);
  const households = numberOf(raw.households, 8);
  const people = numberOf(raw.people, 2.5);
  let living = typeof perPerson === "number" ? perPerson : 36;
  if (typeof perPerson !== "number" && typeof raw.living === "number" && people > 0) living = raw.living / people;
  if (typeof perPerson !== "number" && typeof raw.living !== "number" && households > 0 && people > 0) {
    living = (numberOf(raw.coverage, 0.6) * legacyWidth * legacyDepth * numberOf(raw.floors, 1)) / (households * people);
  }
  const floors = Math.min(isWorkplace(use) ? 4 : MAX_FLOORS, Math.max(1, numberOf(raw.floors, isWorkplace(use) ? 4 : 5)));
  return {
    id: String(raw.id ?? ""),
    name: String(raw.name ?? "Zone"),
    design: {
      use,
      maxFloors: floors,
      coverage: numberOf(raw.coverage, 0.6),
      households,
      peoplePerHousehold: people,
      livingSpacePerPersonM2: living,
      squareMetersPerJob: numberOf(raw.perJob, SQUARE_METERS_PER_JOB),
    },
    raw,
  };
}

export function writeZone(zone: SavedZone): Record<string, unknown> {
  const design = zone.design;
  return {
    ...zone.raw,
    id: zone.id,
    name: zone.name,
    use: design.use,
    floors: design.maxFloors,
    coverage: design.coverage,
    households: design.households,
    people: design.peoplePerHousehold,
    perPerson: design.livingSpacePerPersonM2,
    perJob: design.squareMetersPerJob,
  };
}

function numberOf(value: unknown, fallback: number): number {
  return typeof value === "number" && Number.isFinite(value) ? value : fallback;
}
