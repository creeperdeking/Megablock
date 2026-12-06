export const COHORTS = [
  { id: "children", label: "Small children", range: "0–7", start: 0, years: 8 },
  { id: "kids", label: "Kids", range: "8–12", start: 8, years: 5 },
  { id: "adolescents", label: "Adolescents", range: "13–22", start: 13, years: 10 },
  { id: "young", label: "Young adults", range: "23–45", start: 23, years: 23 },
  { id: "older", label: "Older adults", range: "46–65", start: 46, years: 20 },
  { id: "seniors", label: "Seniors", range: "66–85", start: 66, years: 20 },
  { id: "elders", label: "Elders", range: "86+", start: 86, years: 15 },
] as const;

export type Cohort = (typeof COHORTS)[number];
export type CohortId = Cohort["id"];
export type Sex = "male" | "female";
export type BandCounts = { male: number; female: number };
export type Pyramid = Record<CohortId, BandCounts>;

export const STORAGE_KEY = "megablock.agePyramid.v1";
export const MAX_COUNT = 50_000_000;
export const OPEN_BAND_YEARS = 15;

const SEXES = ["male", "female"] as const;

export type Preset = {
  id: string;
  label: string;
  blurb: string;
  pyramid: Pyramid;
};

export const PRESETS: readonly Preset[] = [
  {
    id: "1860",
    label: "1860",
    blurb: "A young city: many children, and few people who reach old age.",
    pyramid: buildPyramid(
      [3200, 3000, 2400, 1700, 700, 160, 30],
      [0.515, 0.512, 0.508, 0.5, 0.48, 0.42, 0.32],
    ),
  },
  {
    id: "1960",
    label: "1960",
    blurb: "Postwar growth, with a broad working-age population.",
    pyramid: buildPyramid(
      [2200, 2100, 1900, 1700, 1300, 500, 90],
      [0.512, 0.51, 0.504, 0.498, 0.48, 0.43, 0.34],
    ),
  },
  {
    id: "2000",
    label: "2000",
    blurb: "A mature city, still growing, with more people in later life.",
    pyramid: buildPyramid(
      [1500, 1450, 1400, 1650, 1550, 800, 220],
      [0.512, 0.51, 0.504, 0.496, 0.478, 0.44, 0.35],
    ),
  },
  {
    id: "2060",
    label: "2060",
    blurb: "Longer lives and fewer births. The pyramid narrows at the base.",
    pyramid: buildPyramid(
      [900, 880, 1050, 1300, 1600, 1250, 520],
      [0.512, 0.51, 0.504, 0.494, 0.475, 0.45, 0.36],
    ),
  },
];

export function population(pyramid: Pyramid): number {
  return COHORTS.reduce((sum, cohort) => sum + bandTotal(pyramid[cohort.id]), 0);
}

export function bandTotal(band: BandCounts): number {
  return band.male + band.female;
}

export function sexTotals(pyramid: Pyramid): BandCounts {
  return COHORTS.reduce(
    (totals, cohort) => ({
      male: totals.male + pyramid[cohort.id].male,
      female: totals.female + pyramid[cohort.id].female,
    }),
    { male: 0, female: 0 },
  );
}

export function share(pyramid: Pyramid, ids: readonly CohortId[]): number {
  const total = population(pyramid);
  if (total === 0) return 0;
  const count = ids.reduce((sum, id) => sum + bandTotal(pyramid[id]), 0);
  return count / total;
}

export function malesPer100Females(pyramid: Pyramid): number | null {
  const totals = sexTotals(pyramid);
  if (totals.female === 0) return null;
  return (totals.male / totals.female) * 100;
}

/** Age at which half the selected people are younger, assuming an even spread inside each band. */
export function medianAge(pyramid: Pyramid, sex?: Sex): number | null {
  const total = sex
    ? COHORTS.reduce((sum, cohort) => sum + pyramid[cohort.id][sex], 0)
    : population(pyramid);
  if (total === 0) return null;
  const midpoint = total / 2;
  let seen = 0;
  for (const cohort of COHORTS) {
    const count = sex ? pyramid[cohort.id][sex] : bandTotal(pyramid[cohort.id]);
    if (seen + count >= midpoint) {
      const through = count === 0 ? 0 : (midpoint - seen) / count;
      return cohort.start + through * cohort.years;
    }
    seen += count;
  }
  const last = COHORTS[COHORTS.length - 1];
  return last.start + last.years;
}

export function withCount(pyramid: Pyramid, id: CohortId, sex: Sex, value: number): Pyramid {
  const count = clampCount(value);
  return {
    ...pyramid,
    [id]: { ...pyramid[id], [sex]: count },
  };
}

export function scaleTo(pyramid: Pyramid, target: number): Pyramid {
  const goal = clampCount(target);
  const current = population(pyramid);
  const next = emptyPyramid();
  if (current === 0) {
    const base = Math.floor(goal / COHORTS.length);
    let leftover = goal - base * COHORTS.length;
    for (const cohort of COHORTS) {
      const band = base + (leftover > 0 ? 1 : 0);
      if (leftover > 0) leftover -= 1;
      const male = Math.floor(band / 2);
      next[cohort.id] = { male, female: band - male };
    }
    return next;
  }

  const factor = goal / current;
  const pieces: { id: CohortId; sex: Sex; count: number; fraction: number }[] = [];
  for (const cohort of COHORTS) {
    for (const sex of SEXES) {
      const exact = pyramid[cohort.id][sex] * factor;
      const count = Math.floor(exact);
      pieces.push({ id: cohort.id, sex, count, fraction: exact - count });
    }
  }
  let leftover = goal - pieces.reduce((sum, piece) => sum + piece.count, 0);
  pieces.sort((a, b) => b.fraction - a.fraction);
  for (const piece of pieces) {
    if (leftover <= 0) break;
    piece.count += 1;
    leftover -= 1;
  }
  for (const piece of pieces) next[piece.id][piece.sex] = piece.count;
  return next;
}

export function matchSexes(pyramid: Pyramid): Pyramid {
  const next = emptyPyramid();
  for (const cohort of COHORTS) {
    const total = bandTotal(pyramid[cohort.id]);
    const male = Math.floor(total / 2);
    next[cohort.id] = { male, female: total - male };
  }
  return next;
}

export function samePyramid(a: Pyramid, b: Pyramid): boolean {
  return COHORTS.every(
    (cohort) =>
      a[cohort.id].male === b[cohort.id].male && a[cohort.id].female === b[cohort.id].female,
  );
}

export function clonePyramid(pyramid: Pyramid): Pyramid {
  const next = emptyPyramid();
  for (const cohort of COHORTS) next[cohort.id] = { ...pyramid[cohort.id] };
  return next;
}

export function loadPyramid(): Pyramid | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (!raw) return null;
    const parsed: unknown = JSON.parse(raw);
    if (!isPyramid(parsed)) return null;
    let next = emptyPyramid();
    for (const cohort of COHORTS) {
      next = withCount(next, cohort.id, "male", parsed[cohort.id].male);
      next = withCount(next, cohort.id, "female", parsed[cohort.id].female);
    }
    return next;
  } catch {
    return null;
  }
}

export function savePyramid(pyramid: Pyramid): void {
  localStorage.setItem(STORAGE_KEY, JSON.stringify(pyramid));
}

export function formatInt(value: number): string {
  return Math.round(value).toLocaleString("en-US");
}

export function formatPercent(fraction: number): string {
  return `${(fraction * 100).toFixed(1)}%`;
}

export function formatAge(age: number | null): string {
  if (age === null) return "—";
  return age.toFixed(1);
}

export function density(count: number, years: number): number {
  return years === 0 ? 0 : count / years;
}

function buildPyramid(peoplePerYear: readonly number[], maleShare: readonly number[]): Pyramid {
  const total = 100_000;
  const weights = COHORTS.map((cohort, index) => cohort.years * peoplePerYear[index]);
  const weightSum = weights.reduce((sum, weight) => sum + weight, 0);
  const totals = weights.map((weight) => Math.floor((weight / weightSum) * total));
  let leftover = total - totals.reduce((sum, count) => sum + count, 0);
  const fractions = totals.map((count, index) => ({
    index,
    fraction: (weights[index] / weightSum) * total - count,
  }));
  fractions.sort((a, b) => b.fraction - a.fraction);
  for (const item of fractions) {
    if (leftover <= 0) break;
    totals[item.index] += 1;
    leftover -= 1;
  }

  const pyramid = emptyPyramid();
  COHORTS.forEach((cohort, index) => {
    const band = totals[index];
    const male = Math.round(band * maleShare[index]);
    pyramid[cohort.id] = { male, female: band - male };
  });
  return pyramid;
}

function emptyPyramid(): Pyramid {
  const pyramid = {} as Pyramid;
  for (const cohort of COHORTS) pyramid[cohort.id] = { male: 0, female: 0 };
  return pyramid;
}

function clampCount(value: number): number {
  if (!Number.isFinite(value)) return 0;
  return Math.max(0, Math.min(MAX_COUNT, Math.round(value)));
}

function isPyramid(value: unknown): value is Pyramid {
  if (!value || typeof value !== "object") return false;
  const record = value as Record<string, unknown>;
  return COHORTS.every((cohort) => {
    const band: unknown = record[cohort.id];
    if (!band || typeof band !== "object") return false;
    const counts = band as Record<string, unknown>;
    return finite(counts.male) && finite(counts.female);
  });
}

function finite(value: unknown): value is number {
  return typeof value === "number" && Number.isFinite(value);
}
