import { createReadStream, writeFileSync } from "node:fs";
import { createInterface } from "node:readline";
import { createGunzip } from "node:zlib";

const START = 1860;
const END = 2060;
const YEARS = END - START + 1;
const MAX_AGE = 100;
const HFC = process.argv[2];

const TFR_KNOTS = [
  [1860, 5.21],
  [1870, 4.55],
  [1880, 4.24],
  [1890, 3.87],
  [1900, 3.56],
  [1910, 3.42],
];

const MALE_E0 = [
  [1860, 39.0],
  [1880, 42.0],
  [1900, 46.3],
  [1910, 48.4],
  [1920, 53.6],
  [1930, 58.1],
  [1940, 60.8],
];

const FEMALE_E0 = [
  [1860, 41.0],
  [1880, 44.0],
  [1900, 48.3],
  [1910, 51.8],
  [1920, 54.6],
  [1930, 61.6],
  [1940, 65.2],
];

const CENSUS = {
  1900: [
    [0, 4, 12.1],
    [5, 19, 32.3],
    [20, 44, 37.7],
    [45, 64, 13.7],
    [65, 100, 4.1],
  ],
  1940: [
    [0, 4, 8.0],
    [5, 19, 26.4],
    [20, 44, 38.9],
    [45, 64, 19.8],
    [65, 100, 6.8],
  ],
  1950: [
    [0, 4, 10.7],
    [5, 19, 23.2],
    [20, 44, 37.6],
    [45, 64, 20.3],
    [65, 100, 8.1],
  ],
  1960: [
    [0, 4, 11.3],
    [5, 19, 27.1],
    [20, 44, 32.2],
    [45, 64, 20.1],
    [65, 100, 9.2],
  ],
  1980: [
    [0, 4, 7.2],
    [5, 19, 24.8],
    [20, 44, 37.1],
    [45, 64, 19.6],
    [65, 100, 11.3],
  ],
  2000: [
    [0, 4, 6.8],
    [5, 19, 21.8],
    [20, 44, 37.0],
    [45, 64, 22.0],
    [65, 100, 12.4],
  ],
  2020: [
    [0, 4, 5.6],
    [5, 17, 16.5],
    [18, 44, 35.7],
    [45, 64, 25.4],
    [65, 100, 16.8],
  ],
};

function sample(knots, year) {
  if (year <= knots[0][0]) return knots[0][1];
  if (year >= knots[knots.length - 1][0]) return knots[knots.length - 1][1];
  for (let i = 1; i < knots.length; i += 1) {
    if (year > knots[i][0]) continue;
    const [x0, y0] = knots[i - 1];
    const [x1, y1] = knots[i];
    return y0 + ((y1 - y0) * (year - x0)) / (x1 - x0);
  }
  return knots[knots.length - 1][1];
}

async function readUsa(file, onRow) {
  const lines = createInterface({ input: createReadStream(file).pipe(createGunzip()) });
  let header = null;
  for await (const line of lines) {
    if (!header) {
      header = line.replace(/^\uFEFF/, "").split(",");
      continue;
    }
    if (!line.includes(",840,")) continue;
    const cols = line.split(",");
    if (cols[1] !== "840") continue;
    const row = {};
    header.forEach((name, index) => {
      row[name] = cols[index];
    });
    onRow(row);
  }
}

function expandQx(nqx, openMx) {
  const starts = [0, 1, 5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 75, 80, 85, 90, 95];
  const qx = new Float64Array(MAX_AGE + 1);
  for (let group = 0; group < starts.length; group += 1) {
    const start = starts[group];
    const span = group === starts.length - 1 ? 5 : starts[group + 1] - start;
    const q = 1 - (1 - Math.min(0.999999, nqx[group])) ** (1 / span);
    for (let age = start; age < start + span && age <= MAX_AGE; age += 1) qx[age] = q;
  }
  qx[MAX_AGE] = 1 - Math.exp(-openMx);
  return qx;
}

function lxFromQx(qx) {
  const lx = new Float64Array(MAX_AGE + 1);
  lx[0] = 1;
  for (let age = 0; age < MAX_AGE; age += 1) lx[age + 1] = lx[age] * (1 - qx[age]);
  return lx;
}

function expectancy(qx) {
  let survivors = 1;
  let years = 0;
  let age = 0;
  while (survivors > 1e-8 && age < 130) {
    const q = age <= MAX_AGE ? qx[age] : qx[MAX_AGE];
    years += survivors * (1 - q / 2);
    survivors *= 1 - q;
    age += 1;
  }
  return years;
}

function logit(p) {
  const x = Math.min(1 - 1e-8, Math.max(1e-8, p));
  return Math.log(x / (1 - x));
}

function brassQx(standardLx, alpha, beta, openQ) {
  const lx = new Float64Array(MAX_AGE + 1);
  lx[0] = 1;
  for (let age = 1; age <= MAX_AGE; age += 1) {
    const y = alpha + beta * logit(standardLx[age]);
    lx[age] = 1 / (1 + Math.exp(-y));
    if (lx[age] > lx[age - 1]) lx[age] = lx[age - 1];
  }
  const qx = new Float64Array(MAX_AGE + 1);
  for (let age = 0; age < MAX_AGE; age += 1) {
    const base = lx[age] <= 0 ? 1 : 1 - lx[age + 1] / lx[age];
    qx[age] = Math.min(0.95, Math.max(0, base));
  }
  qx[MAX_AGE] = openQ;
  return qx;
}

function matchE0(standardLx, target, beta, openQ) {
  let low = -8;
  let high = 4;
  for (let attempt = 0; attempt < 40; attempt += 1) {
    const mid = (low + high) / 2;
    const e0 = expectancy(brassQx(standardLx, mid, beta, openQ));
    if (e0 > target) high = mid;
    else low = mid;
  }
  return brassQx(standardLx, (low + high) / 2, beta, openQ);
}

function shiftWorkingAges(qx, factor) {
  if (factor === 1) return qx;
  const source = Float64Array.from(qx);
  const target = expectancy(source);
  const shifted = Float64Array.from(source);
  for (let age = 10; age <= 49; age += 1) shifted[age] = Math.min(0.95, source[age] * factor);
  let low = 0.15;
  let high = 1.6;
  for (let attempt = 0; attempt < 28; attempt += 1) {
    const mid = (low + high) / 2;
    const trial = Float64Array.from(shifted);
    for (let age = 0; age <= 4; age += 1) trial[age] = Math.min(0.95, source[age] * mid);
    if (expectancy(trial) > target) low = mid;
    else high = mid;
  }
  const mid = (low + high) / 2;
  for (let age = 0; age <= 4; age += 1) shifted[age] = Math.min(0.95, source[age] * mid);
  return shifted;
}

function roundRates(qx) {
  return Array.from(qx, (value) => Math.round(value * 1e6) / 1e6);
}

function roundFertility(rates) {
  return Array.from(rates, (value) => Math.round(value * 1e5) / 1e5);
}

const fertilityByYear = new Map();
const maleQxByYear = new Map();
const femaleQxByYear = new Map();
const maleExByYear = new Map();
const femaleExByYear = new Map();

await readUsa("data/wpp/WPP2024_Fertility_by_Age5.csv.gz", (row) => {
  const year = Number(row.Time);
  if (year < 1950 || year > END) return;
  const start = Number(row.AgeGrpStart);
  if (start < 10 || start > 49) return;
  const rates = fertilityByYear.get(year) ?? new Float64Array(40);
  const index = start - 10;
  const rate = Number(row.ASFR) / 1000;
  for (let age = 0; age < 5; age += 1) rates[index + age] = rate;
  fertilityByYear.set(year, rates);
});

function takeLife(row) {
  const year = Number(row.Time);
  if (year < 1950 || year > END) return;
  const sex = row.Sex;
  if (sex !== "Male" && sex !== "Female") return;
  const map = sex === "Male" ? maleQxByYear : femaleQxByYear;
  const exMap = sex === "Male" ? maleExByYear : femaleExByYear;
  const packed = map.get(year) ?? { nqx: [], mx: 0, starts: [] };
  const start = Number(row.AgeGrpStart);
  if (start >= 100) packed.mx = Number(row.mx);
  else {
    packed.starts.push(start);
    packed.nqx.push(Number(row.qx));
  }
  map.set(year, packed);
  const ex = exMap.get(year) ?? [];
  ex.push([start, Number(row.ex)]);
  exMap.set(year, ex);
}

await readUsa("data/wpp/WPP2024_Life_Table_Abridged_Medium_1950-2023.csv.gz", takeLife);
await readUsa("data/wpp/WPP2024_Life_Table_Abridged_Medium_2024-2100.csv.gz", takeLife);

const hfc = new Map();
if (HFC) {
  const lines = createInterface({ input: createReadStream(HFC) });
  for await (const line of lines) {
    if (!line.startsWith(" USA")) continue;
    const cols = line.split(",").map((part) => part.trim());
    const year = Number(cols[4]);
    const age = Number(cols[6]);
    const rate = Number(cols[10]);
    if (year < 1917 || year > 1949 || age < 10 || age > 49 || !Number.isFinite(rate)) continue;
    const rates = hfc.get(year) ?? new Float64Array(40);
    rates[age - 10] = rate;
    hfc.set(year, rates);
  }
}

const shape1917 = hfc.get(1917);
if (!shape1917) throw new Error("Missing 1917 fertility schedule");
const tfr1917 = shape1917.reduce((sum, value) => sum + value, 0);

function scaledShape(tfr) {
  const rates = new Float64Array(40);
  for (let index = 0; index < 40; index += 1) rates[index] = (shape1917[index] * tfr) / tfr1917;
  return rates;
}

const qx1950m = expandQx(maleQxByYear.get(1950).nqx, maleQxByYear.get(1950).mx);
const qx1950f = expandQx(femaleQxByYear.get(1950).nqx, femaleQxByYear.get(1950).mx);
const lx1950m = lxFromQx(qx1950m);
const lx1950f = lxFromQx(qx1950f);

const fertility = [];
const qxMale = [];
const qxFemale = [];
for (let year = START; year <= END; year += 1) {
  let rates;
  if (year >= 1950) rates = fertilityByYear.get(year);
  else if (hfc.has(year)) rates = hfc.get(year);
  else if (year > 1910 && year < 1917) {
    const tfr = tfr1917 + ((sample(TFR_KNOTS, 1910) - tfr1917) * (1917 - year)) / 7;
    rates = scaledShape(tfr);
  } else rates = scaledShape(sample(TFR_KNOTS, year));
  if (!rates) throw new Error(`No fertility for ${year}`);
  fertility.push(roundFertility(rates));

  if (year >= 1950) {
    const male = maleQxByYear.get(year);
    const female = femaleQxByYear.get(year);
    qxMale.push(roundRates(expandQx(male.nqx, male.mx)));
    qxFemale.push(roundRates(expandQx(female.nqx, female.mx)));
  } else {
    const progress = (year - START) / (1950 - START);
    const beta = 0.85 + 0.15 * progress;
    const maleTarget = sample(MALE_E0, year);
    const femaleTarget = sample(FEMALE_E0, year);
    const openMale = qx1950m[MAX_AGE];
    const openFemale = qx1950f[MAX_AGE];
    const male = matchE0(lx1950m, maleTarget, beta, openMale);
    const female = matchE0(lx1950f, femaleTarget, beta, openFemale);
    const blend = year < 1940 ? 0 : (year - 1940) / 10;
    if (blend > 0) {
      for (let age = 0; age <= MAX_AGE; age += 1) {
        male[age] = male[age] * (1 - blend) + qx1950m[age] * blend;
        female[age] = female[age] * (1 - blend) + qx1950f[age] * blend;
      }
    }
    const factor = year <= 1920 ? 1.4 : 1.4 - (0.4 * (year - 1920)) / 30;
    qxMale.push(roundRates(shiftWorkingAges(male, factor)));
    qxFemale.push(roundRates(shiftWorkingAges(female, factor)));
  }
}

const wppShares = {};
function takePop(row) {
  const year = Number(row.Time);
  if (![1950, 1980, 2000, 2020, 2060].includes(year)) return;
  if (row.Sex !== "Total" && row.Sex !== "Both sexes") return;
  const start = Number(row.AgeGrpStart);
  const value = Number(row.PopPercent ?? row.Percentage ?? row.Pop);
  if (!wppShares[year]) wppShares[year] = [];
  wppShares[year].push([start, Number(row.AgeGrpSpan), value, row.AgeGrp]);
}
await readUsa("data/wpp/WPP2024_PopulationByAge5GroupSex_Percentage_Medium.csv.gz", (row) => {
  if (!wppShares.headerPrinted) {
    wppShares.headerPrinted = true;
    console.log("POP KEYS", Object.keys(row).join("|"));
    console.log("POP SAMPLE", JSON.stringify(row).slice(0, 500));
  }
  takePop(row);
});

const payload = { start: START, fertility, qxMale, qxFemale };
writeFileSync(new URL("../../src/usSchedules.json", import.meta.url), JSON.stringify(payload));

function project(migration) {
  const male = new Float64Array(MAX_AGE + 1);
  const female = new Float64Array(MAX_AGE + 1);
  const groups = [
    [0, 4, 0.154, 0.512],
    [5, 19, 0.358, 0.511],
    [20, 44, 0.357, 0.518],
    [45, 64, 0.104, 0.508],
    [65, 100, 0.027, 0.48],
  ];
  const qx0 = qxFemale[0];
  for (const [from, to, share, maleShare] of groups) {
    const weights = [];
    let survival = 1;
    for (let age = from; age <= to; age += 1) {
      weights.push(survival);
      survival *= 1 - qx0[Math.min(age, MAX_AGE)];
    }
    const weightSum = weights.reduce((sum, value) => sum + value, 0);
    weights.forEach((weight, offset) => {
      const people = (100000 * share * weight) / weightSum;
      male[from + offset] += people * maleShare;
      female[from + offset] += people * (1 - maleShare);
    });
  }
  const snapshots = new Map();
  for (let year = START; year <= END; year += 1) {
    if (CENSUS[year] || year === 2060 || year === 1860) snapshots.set(year, { male: Float64Array.from(male), female: Float64Array.from(female) });
    if (year === END) break;
    const rates = fertility[year - START];
    const qxm = qxMale[year - START];
    const qxf = qxFemale[year - START];
    let births = 0;
    for (let age = 15; age <= 49; age += 1) births += female[age] * (1 - qxf[age] / 2) * rates[age - 10];
    const nextM = new Float64Array(MAX_AGE + 1);
    const nextF = new Float64Array(MAX_AGE + 1);
    nextM[0] = births * 0.512 * (1 - qxm[0]);
    nextF[0] = births * 0.488 * (1 - qxf[0]);
    for (let age = 0; age < MAX_AGE - 1; age += 1) {
      nextM[age + 1] = male[age] * (1 - qxm[age]);
      nextF[age + 1] = female[age] * (1 - qxf[age]);
    }
    nextM[MAX_AGE] = male[MAX_AGE - 1] * (1 - qxm[MAX_AGE - 1]) + male[MAX_AGE] * (1 - qxm[MAX_AGE]);
    nextF[MAX_AGE] = female[MAX_AGE - 1] * (1 - qxf[MAX_AGE - 1]) + female[MAX_AGE] * (1 - qxf[MAX_AGE]);
    if (migration) {
      let total = 0;
      for (let age = 0; age <= MAX_AGE; age += 1) total += nextM[age] + nextF[age];
      const crude = migration(year);
      let weight = 0;
      const weights = new Float64Array(MAX_AGE + 1);
      for (let age = 0; age <= MAX_AGE; age += 1) {
        weights[age] = age < 15 ? 0.45 : age < 20 ? 1.3 : age < 30 ? 2.6 : age < 40 ? 1.6 : age < 50 ? 0.7 : age < 65 ? 0.25 : 0.05;
        weight += weights[age];
      }
      const maleShare = year < 1930 ? 0.55 : 0.5;
      for (let age = 0; age <= MAX_AGE; age += 1) {
        const migrants = (total * crude * weights[age]) / weight;
        nextM[age] += migrants * maleShare;
        nextF[age] += migrants * (1 - maleShare);
      }
    }
    male.set(nextM);
    female.set(nextF);
  }
  return snapshots;
}

function report(label, snapshots) {
  console.log(`\n${label}`);
  let worst = 1;
  for (const [year, bands] of Object.entries(CENSUS)) {
    const pop = snapshots.get(Number(year));
    let total = 0;
    for (let age = 0; age <= MAX_AGE; age += 1) total += pop.male[age] + pop.female[age];
    const parts = bands.map(([from, to, target]) => {
      let count = 0;
      for (let age = from; age <= to; age += 1) count += pop.male[age] + pop.female[age];
      const share = (100 * count) / total;
      const ratio = share / target;
      worst = Math.min(worst, ratio, 1 / ratio);
      return `${from}-${to === 100 ? "100+" : to} ${share.toFixed(1)}/${target} (${ratio.toFixed(2)})`;
    });
    console.log(year, parts.join(" | "));
  }
  console.log("worst ratio", worst.toFixed(3));
}

const crude = (year) => {
  const knots = [
    [1860, 0.007],
    [1880, 0.008],
    [1890, 0.005],
    [1905, 0.01],
    [1915, 0.003],
    [1925, 0.003],
    [1935, 0.0004],
    [1950, 0.0018],
    [1970, 0.0022],
    [1990, 0.0035],
    [2010, 0.0032],
    [2030, 0.0026],
    [2060, 0.0022],
  ];
  return sample(knots, year);
};

console.log("1860 male e0", expectancy(qxMale[0]).toFixed(2), "q0", qxMale[0][0].toFixed(3), "q50", qxMale[0][50].toFixed(3));
console.log("1917 TFR", tfr1917.toFixed(3), "2020 TFR", fertility[2020 - START].reduce((sum, value) => sum + value, 0).toFixed(3));
console.log("1950 male e0 model", expectancy(qxMale[1950 - START]).toFixed(2), "table", maleExByYear.get(1950)?.[0]);
console.log("2020 female e0 model", expectancy(qxFemale[2020 - START]).toFixed(2), "table", femaleExByYear.get(2020)?.[0]);
console.log("2060 fertility TFR", fertility[2060 - START].reduce((sum, value) => sum + value, 0).toFixed(3));
console.log("WPP share years", Object.keys(wppShares).filter((key) => key !== "headerPrinted"));
report("closed", project(null));
report("with migration", project(crude));
