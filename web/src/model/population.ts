export interface AgeBand {
  range: string;
  years: number;
  male: number;
  female: number;
}

const BANDS = [
  { range: "0–7", start: 0, years: 8 },
  { range: "8–12", start: 8, years: 5 },
  { range: "13–22", start: 13, years: 10 },
  { range: "23–45", start: 23, years: 23 },
  { range: "46–65", start: 46, years: 20 },
  { range: "66–85", start: 66, years: 20 },
  { range: "86+", start: 86, years: 15 },
];

const MAX_AGE = 100;
const MALE_BIRTH = 0.512;
const FIRST_YEAR = 1860;

const CENSUS: [number, number, number, number][] = [
  [0, 4, 0.154, 0.512],
  [5, 19, 0.358, 0.511],
  [20, 44, 0.357, 0.518],
  [45, 64, 0.104, 0.508],
  [65, 100, 0.027, 0.48],
];

interface Schedules {
  fertility: number[][];
  qxMale: number[][];
  qxFemale: number[][];
}

let shares: { male: number[]; female: number[] }[] | null = null;

export async function loadSchedules(): Promise<void> {
  if (shares) return;
  const response = await fetch("/schedules/usSchedules.json");
  if (!response.ok) throw new Error("The age schedules could not be loaded.");
  const schedules = (await response.json()) as Schedules;
  shares = project(schedules);
}

export function structureFor(year: number, inhabitants: number): AgeBand[] | null {
  if (!shares) return null;
  const index = Math.min(shares.length - 1, Math.max(0, Math.round(year) - FIRST_YEAR));
  const male = shares[index].male;
  const female = shares[index].female;
  const people = Math.max(0, Math.round(inhabitants));
  const counts = new Array<number>(BANDS.length * 2).fill(0);
  const fraction = new Array<number>(BANDS.length * 2).fill(0);
  let assigned = 0;
  for (let band = 0; band < BANDS.length; band++) {
    const exactMale = male[band] * people;
    const exactFemale = female[band] * people;
    counts[band * 2] = Math.floor(exactMale);
    counts[band * 2 + 1] = Math.floor(exactFemale);
    fraction[band * 2] = exactMale - counts[band * 2];
    fraction[band * 2 + 1] = exactFemale - counts[band * 2 + 1];
    assigned += counts[band * 2] + counts[band * 2 + 1];
  }
  const order = counts.map((_, slot) => slot).sort((a, b) => fraction[b] - fraction[a]);
  for (let extra = 0; extra < people - assigned && extra < order.length; extra++) counts[order[extra]]++;
  return BANDS.map((band, index) => ({
    range: band.range,
    years: band.years,
    male: counts[index * 2],
    female: counts[index * 2 + 1],
  }));
}

function project(schedules: Schedules): { male: number[]; female: number[] }[] {
  const years = schedules.fertility.length;
  const frames: { male: number[]; female: number[] }[] = [];
  let population = census(schedules.qxFemale[0] ?? []);
  for (let index = 0; index < years; index++) {
    frames.push(frameOf(population));
    if (index + 1 < years) {
      population = step(
        population,
        schedules.fertility[index] ?? [],
        schedules.qxMale[index] ?? [],
        schedules.qxFemale[index] ?? [],
      );
    }
  }
  return frames;
}

function frameOf(population: { male: Float64Array; female: Float64Array }): { male: number[]; female: number[] } {
  const male = BANDS.map(() => 0);
  const female = BANDS.map(() => 0);
  let total = 0;
  BANDS.forEach((band, index) => {
    const last = Math.min(MAX_AGE, band.start + band.years - 1);
    for (let age = band.start; age <= last; age++) {
      male[index] += population.male[age];
      female[index] += population.female[age];
    }
    total += male[index] + female[index];
  });
  if (total > 0) {
    for (let index = 0; index < BANDS.length; index++) {
      male[index] /= total;
      female[index] /= total;
    }
  }
  return { male, female };
}

function census(qx: number[]): { male: Float64Array; female: Float64Array } {
  const male = new Float64Array(MAX_AGE + 1);
  const female = new Float64Array(MAX_AGE + 1);
  for (const [from, to, share, maleShare] of CENSUS) {
    const weights: number[] = [];
    let survival = 1;
    for (let age = from; age <= to; age++) {
      weights.push(survival);
      survival *= 1 - (qx[age] ?? 0);
    }
    const weightSum = weights.reduce((sum, weight) => sum + weight, 0);
    weights.forEach((weight, offset) => {
      const people = weightSum === 0 ? 0 : (share * weight) / weightSum;
      male[from + offset] = people * maleShare;
      female[from + offset] = people * (1 - maleShare);
    });
  }
  let total = 0;
  for (let age = 0; age <= MAX_AGE; age++) total += male[age] + female[age];
  male[0] += (1 - total) * MALE_BIRTH;
  female[0] += (1 - total) * (1 - MALE_BIRTH);
  return { male, female };
}

function step(
  population: { male: Float64Array; female: Float64Array },
  rates: number[],
  qxMale: number[],
  qxFemale: number[],
): { male: Float64Array; female: Float64Array } {
  let births = 0;
  for (let age = 15; age <= 49; age++) births += population.female[age] * (1 - (qxFemale[age] ?? 0) / 2) * (rates[age - 10] ?? 0);
  const male = new Float64Array(MAX_AGE + 1);
  const female = new Float64Array(MAX_AGE + 1);
  male[0] = births * MALE_BIRTH * (1 - (qxMale[0] ?? 0));
  female[0] = births * (1 - MALE_BIRTH) * (1 - (qxFemale[0] ?? 0));
  for (let age = 0; age < MAX_AGE - 1; age++) {
    male[age + 1] = population.male[age] * (1 - (qxMale[age] ?? 0));
    female[age + 1] = population.female[age] * (1 - (qxFemale[age] ?? 0));
  }
  male[MAX_AGE] =
    population.male[MAX_AGE - 1] * (1 - (qxMale[MAX_AGE - 1] ?? 0)) + population.male[MAX_AGE] * (1 - (qxMale[MAX_AGE] ?? 0));
  female[MAX_AGE] =
    population.female[MAX_AGE - 1] * (1 - (qxFemale[MAX_AGE - 1] ?? 0)) +
    population.female[MAX_AGE] * (1 - (qxFemale[MAX_AGE] ?? 0));
  return { male, female };
}
