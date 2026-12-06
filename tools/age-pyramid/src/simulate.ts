import { COHORTS, type Pyramid } from "./model.ts";
import schedules from "./usSchedules.json" with { type: "json" };

export const START_YEAR = 1860;
export const END_YEAR = 2060;
export const YEAR_COUNT = END_YEAR - START_YEAR + 1;

const MAX_AGE = 100;
const MALE_BIRTH_SHARE = 0.512;
const RUN_KEY = "megablock.populationRun.v2";
const DEFAULT_SCALE = 100_000;

const FERTILITY = schedules.fertility;
const QX_MALE = schedules.qxMale;
const QX_FEMALE = schedules.qxFemale;

const CENSUS_1860: ReadonlyArray<readonly [number, number, number, number]> = [
  [0, 4, 0.154, 0.512],
  [5, 19, 0.358, 0.511],
  [20, 44, 0.357, 0.518],
  [45, 64, 0.104, 0.508],
  [65, 100, 0.027, 0.48],
];

export type Frame = {
  year: number;
  pyramid: Pyramid;
  tfr: number;
  births: number;
  deaths: number;
  maleE0: number;
  femaleE0: number;
};

export type SavedRun = {
  scale: number;
  year: number;
};

type Population = { male: Float64Array; female: Float64Array };

const expectancyCache = new Map<number, { male: Float64Array; female: Float64Array }>();

export function project(scale: number): Frame[] {
  const frames: Frame[] = [];
  let pop = census1860(scale);
  for (let year = START_YEAR; year <= END_YEAR; year += 1) {
    const rates = FERTILITY[year - START_YEAR] ?? [];
    const qxMale = QX_MALE[year - START_YEAR] ?? [];
    const qxFemale = QX_FEMALE[year - START_YEAR] ?? [];
    const vital = measure(pop, rates, qxMale, qxFemale);
    const expectancy = expectancyCurve(year);
    frames.push({
      year,
      pyramid: toPyramid(pop),
      tfr: rates.reduce((sum, rate) => sum + rate, 0),
      births: vital.births,
      deaths: vital.deaths,
      maleE0: expectancy.male[0] ?? 0,
      femaleE0: expectancy.female[0] ?? 0,
    });
    if (year < END_YEAR) pop = step(pop, rates, qxMale, qxFemale);
  }
  return frames;
}

export function fertilityCurve(year: number): readonly number[] {
  return FERTILITY[clampYear(year) - START_YEAR] ?? [];
}

export function mortalityCurve(year: number): { male: readonly number[]; female: readonly number[] } {
  const index = clampYear(year) - START_YEAR;
  return { male: QX_MALE[index] ?? [], female: QX_FEMALE[index] ?? [] };
}

export function expectancyCurve(year: number): { male: Float64Array; female: Float64Array } {
  const index = clampYear(year) - START_YEAR;
  const cached = expectancyCache.get(index);
  if (cached) return cached;
  const curve = {
    male: expectancyAtAges(QX_MALE[index] ?? []),
    female: expectancyAtAges(QX_FEMALE[index] ?? []),
  };
  expectancyCache.set(index, curve);
  return curve;
}

export function loadRun(): SavedRun {
  try {
    const raw = localStorage.getItem(RUN_KEY);
    if (!raw) return { scale: DEFAULT_SCALE, year: START_YEAR };
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== "object") return { scale: DEFAULT_SCALE, year: START_YEAR };
    const record = parsed as Record<string, unknown>;
    const scale = typeof record.scale === "number" && record.scale > 0 ? record.scale : DEFAULT_SCALE;
    const year = typeof record.year === "number" ? clampYear(record.year) : START_YEAR;
    return { scale, year };
  } catch {
    return { scale: DEFAULT_SCALE, year: START_YEAR };
  }
}

export function saveRun(run: SavedRun): void {
  localStorage.setItem(RUN_KEY, JSON.stringify({ scale: run.scale, year: clampYear(run.year) }));
}

function census1860(scale: number): Population {
  const male = new Float64Array(MAX_AGE + 1);
  const female = new Float64Array(MAX_AGE + 1);
  const qx = QX_FEMALE[0] ?? [];
  for (const [from, to, share, maleShare] of CENSUS_1860) {
    const weights: number[] = [];
    let survival = 1;
    for (let age = from; age <= to; age += 1) {
      weights.push(survival);
      survival *= 1 - (qx[age] ?? 0);
    }
    const weightSum = weights.reduce((sum, weight) => sum + weight, 0);
    weights.forEach((weight, offset) => {
      const people = (scale * share * weight) / weightSum;
      male[from + offset] = people * maleShare;
      female[from + offset] = people * (1 - maleShare);
    });
  }
  let total = 0;
  for (let age = 0; age <= MAX_AGE; age += 1) total += (male[age] ?? 0) + (female[age] ?? 0);
  male[0] = (male[0] ?? 0) + (scale - total) * MALE_BIRTH_SHARE;
  female[0] = (female[0] ?? 0) + (scale - total) * (1 - MALE_BIRTH_SHARE);
  return { male, female };
}

function toPyramid(pop: Population): Pyramid {
  const pyramid = {} as Pyramid;
  for (const cohort of COHORTS) {
    const last = Math.min(MAX_AGE, cohort.start + cohort.years - 1);
    let male = 0;
    let female = 0;
    for (let age = cohort.start; age <= last; age += 1) {
      male += pop.male[age] ?? 0;
      female += pop.female[age] ?? 0;
    }
    pyramid[cohort.id] = { male: Math.round(male), female: Math.round(female) };
  }
  return pyramid;
}

function measure(
  pop: Population,
  rates: readonly number[],
  qxMale: readonly number[],
  qxFemale: readonly number[],
): { births: number; deaths: number } {
  let births = 0;
  for (let age = 15; age <= 49; age += 1) {
    births += (pop.female[age] ?? 0) * (1 - (qxFemale[age] ?? 0) / 2) * (rates[age - 10] ?? 0);
  }
  let deaths = births * MALE_BIRTH_SHARE * (qxMale[0] ?? 0);
  deaths += births * (1 - MALE_BIRTH_SHARE) * (qxFemale[0] ?? 0);
  for (let age = 0; age <= MAX_AGE; age += 1) {
    deaths += (pop.male[age] ?? 0) * (qxMale[age] ?? 0);
    deaths += (pop.female[age] ?? 0) * (qxFemale[age] ?? 0);
  }
  return { births, deaths };
}

function step(
  pop: Population,
  rates: readonly number[],
  qxMale: readonly number[],
  qxFemale: readonly number[],
): Population {
  const { births } = measure(pop, rates, qxMale, qxFemale);
  const male = new Float64Array(MAX_AGE + 1);
  const female = new Float64Array(MAX_AGE + 1);
  male[0] = births * MALE_BIRTH_SHARE * (1 - (qxMale[0] ?? 0));
  female[0] = births * (1 - MALE_BIRTH_SHARE) * (1 - (qxFemale[0] ?? 0));
  for (let age = 0; age < MAX_AGE - 1; age += 1) {
    male[age + 1] = (pop.male[age] ?? 0) * (1 - (qxMale[age] ?? 0));
    female[age + 1] = (pop.female[age] ?? 0) * (1 - (qxFemale[age] ?? 0));
  }
  male[MAX_AGE] =
    (pop.male[MAX_AGE - 1] ?? 0) * (1 - (qxMale[MAX_AGE - 1] ?? 0)) +
    (pop.male[MAX_AGE] ?? 0) * (1 - (qxMale[MAX_AGE] ?? 0));
  female[MAX_AGE] =
    (pop.female[MAX_AGE - 1] ?? 0) * (1 - (qxFemale[MAX_AGE - 1] ?? 0)) +
    (pop.female[MAX_AGE] ?? 0) * (1 - (qxFemale[MAX_AGE] ?? 0));
  return { male, female };
}

function expectancyAtAges(qx: readonly number[]): Float64Array {
  const limit = 130;
  const lx = new Float64Array(limit + 1);
  const tx = new Float64Array(limit + 1);
  lx[0] = 1;
  for (let age = 0; age < limit; age += 1) lx[age + 1] = (lx[age] ?? 0) * (1 - hazard(qx, age));
  for (let age = limit - 1; age >= 0; age -= 1) {
    const q = hazard(qx, age);
    tx[age] = (lx[age] ?? 0) * (1 - q / 2) + (tx[age + 1] ?? 0);
  }
  const ex = new Float64Array(MAX_AGE + 1);
  for (let age = 0; age <= MAX_AGE; age += 1) {
    const living = lx[age] ?? 0;
    ex[age] = living === 0 ? 0 : (tx[age] ?? 0) / living;
  }
  return ex;
}

function hazard(qx: readonly number[], age: number): number {
  return qx[Math.min(age, MAX_AGE)] ?? 0;
}

function clampYear(year: number): number {
  return Math.min(END_YEAR, Math.max(START_YEAR, Math.round(year)));
}
