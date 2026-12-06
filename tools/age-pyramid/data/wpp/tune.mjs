import data from "../../src/usSchedules.json" with { type: "json" };

const START = 1860;
const END = 2060;
const MAX_AGE = 100;
const CENSUS = {
  1900: [[0, 4, 12.1], [5, 19, 32.3], [20, 44, 37.7], [45, 64, 13.7], [65, 100, 4.1]],
  1940: [[0, 4, 8.0], [5, 19, 26.4], [20, 44, 38.9], [45, 64, 19.8], [65, 100, 6.8]],
  1950: [[0, 4, 10.7], [5, 19, 23.2], [20, 44, 37.6], [45, 64, 20.3], [65, 100, 8.1]],
  1960: [[0, 4, 11.3], [5, 19, 27.1], [20, 44, 32.2], [45, 64, 20.1], [65, 100, 9.2]],
  1980: [[0, 4, 7.2], [5, 19, 24.8], [20, 44, 37.1], [45, 64, 19.6], [65, 100, 11.3]],
  2000: [[0, 4, 6.8], [5, 19, 21.8], [20, 44, 37.0], [45, 64, 22.0], [65, 100, 12.4]],
  2020: [[0, 4, 5.6], [5, 17, 16.5], [18, 44, 35.7], [45, 64, 25.4], [65, 100, 16.8]],
};

function sample(knots, year) {
  if (year <= knots[0][0]) return knots[0][1];
  if (year >= knots.at(-1)[0]) return knots.at(-1)[1];
  for (let i = 1; i < knots.length; i += 1) {
    if (year > knots[i][0]) continue;
    const [x0, y0] = knots[i - 1];
    const [x1, y1] = knots[i];
    return y0 + ((y1 - y0) * (year - x0)) / (x1 - x0);
  }
  return knots.at(-1)[1];
}

function weightAt(age) {
  if (age < 15) return 0.8;
  if (age < 30) return 2.4;
  if (age < 40) return 1.2;
  return 0;
}

function expectancy(qx) {
  let survivors = 1;
  let years = 0;
  for (let age = 0; survivors > 1e-8 && age < 130; age += 1) {
    const q = age <= MAX_AGE ? qx[age] : qx[MAX_AGE];
    years += survivors * (1 - q / 2);
    survivors *= 1 - q;
  }
  return years;
}

function retunedQx(source, factor) {
  const base = Float64Array.from(source);
  const target = expectancy(base);
  for (let age = 10; age <= 49; age += 1) base[age] = Math.min(0.95, base[age] * factor);
  let low = 0.2;
  let high = 1.4;
  for (let attempt = 0; attempt < 24; attempt += 1) {
    const mid = (low + high) / 2;
    const trial = Float64Array.from(base);
    for (let age = 0; age <= 4; age += 1) trial[age] = Math.min(0.95, source[age] * mid);
    if (expectancy(trial) > target) low = mid;
    else high = mid;
  }
  const mid = (low + high) / 2;
  for (let age = 0; age <= 4; age += 1) base[age] = Math.min(0.95, source[age] * mid);
  return base;
}

function project(knots, adultFactor) {
  const male = new Float64Array(MAX_AGE + 1);
  const female = new Float64Array(MAX_AGE + 1);
  const groups = [
    [0, 4, 0.154, 0.512],
    [5, 19, 0.358, 0.511],
    [20, 44, 0.357, 0.518],
    [45, 64, 0.104, 0.508],
    [65, 100, 0.027, 0.48],
  ];
  const qx0 = data.qxFemale[0];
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
  let weight = 0;
  const ageWeight = new Float64Array(MAX_AGE + 1);
  for (let age = 0; age <= MAX_AGE; age += 1) {
    ageWeight[age] = weightAt(age);
    weight += ageWeight[age];
  }
  const snapshots = new Map();
  for (let year = START; year <= END; year += 1) {
    if (CENSUS[year]) snapshots.set(year, score(male, female, year));
    if (year === END) break;
    const rates = data.fertility[year - START];
    const factor = adultFactor && year < 1920 ? adultFactor : 1;
    const qxm = factor === 1 ? data.qxMale[year - START] : retunedQx(data.qxMale[year - START], factor);
    const qxf = factor === 1 ? data.qxFemale[year - START] : retunedQx(data.qxFemale[year - START], factor);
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
    if (knots) {
      let total = 0;
      for (let age = 0; age <= MAX_AGE; age += 1) total += nextM[age] + nextF[age];
      const crude = sample(knots, year);
      const maleShare = year < 1930 ? 0.56 : 0.5;
      for (let age = 0; age <= MAX_AGE; age += 1) {
        const migrants = (total * crude * ageWeight[age]) / weight;
        nextM[age] += migrants * maleShare;
        nextF[age] += migrants * (1 - maleShare);
      }
    }
    male.set(nextM);
    female.set(nextF);
  }
  return snapshots;
}

function score(male, female, year) {
  let total = 0;
  for (let age = 0; age <= MAX_AGE; age += 1) total += male[age] + female[age];
  let worst = 1;
  const parts = [];
  for (const [from, to, target] of CENSUS[year]) {
    let count = 0;
    for (let age = from; age <= to; age += 1) count += male[age] + female[age];
    const ratio = (100 * count) / total / target;
    worst = Math.min(worst, ratio, 1 / ratio);
    parts.push(ratio);
  }
  return { worst, parts, total };
}

{
  const snaps = project(null, 1);
  let worst = 1;
  console.log("\nbaked schedules");
  for (const [year, result] of snaps) {
    worst = Math.min(worst, result.worst);
    console.log(year, result.parts.map((value) => value.toFixed(2)).join(" "), "pop", Math.round(result.total));
  }
  console.log("worst", worst.toFixed(3));
}
