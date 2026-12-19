import type { GrowthData, GrowthPolicyId } from './types'

export const policies = {
  historical: { label: 'Historical LA', color: '#c2410c' },
  transitFirst: { label: 'Transit-First LA', color: '#087f68' },
  control: { label: 'Historical Control', color: '#5246b8' },
}

export function growthRuns(growth: GrowthData) {
  return (Object.keys(policies) as GrowthPolicyId[]).flatMap(id => {
    const run = growth[id]
    return run ? [{ id, ...policies[id], run }] : []
  })
}

export function growthFrame(growth: GrowthData | null, policy: GrowthPolicyId, index: number) {
  const id = growth?.[policy] ? policy : 'historical'
  const run = growth?.[id]
  const snap = run?.snapshots[Math.min(index, run.snapshots.length - 1)]
  return { id, label: policies[id].label, run, snap }
}

/**
 * Official U.S. Decennial Census population (millions) for the 5-county Greater Los Angeles CSA
 * (Los Angeles, Orange, Riverside, San Bernardino, and Ventura counties — matching the 200 km Megablock footprint).
 * Pre-formation totals (Orange 1889, Ventura 1873, Riverside 1893) reflect parent-county counts within the 5-county area.
 */
export const REAL_LA_CENSUS_POP_M: readonly { year: number; popM: number }[] = [
  { year: 1860, popM: 0.018 },
  { year: 1870, popM: 0.022 },
  { year: 1880, popM: 0.046 },
  { year: 1890, popM: 0.151 },
  { year: 1900, popM: 0.250 },
  { year: 1910, popM: 0.648 },
  { year: 1920, popM: 1.150 },
  { year: 1930, popM: 2.597 },
  { year: 1940, popM: 3.253 },
  { year: 1950, popM: 4.934 },
  { year: 1960, popM: 7.753 },
  { year: 1970, popM: 9.982 },
  { year: 1980, popM: 11.497 },
  { year: 1990, popM: 14.531 },
  { year: 2000, popM: 16.374 },
  { year: 2010, popM: 17.877 },
  { year: 2020, popM: 18.645 },
]

export function realLaPopAt(year: number): number | undefined {
  const exact = REAL_LA_CENSUS_POP_M.find(d => d.year === year)
  if (exact) return exact.popM
  if (year < REAL_LA_CENSUS_POP_M[0].year || year > REAL_LA_CENSUS_POP_M[REAL_LA_CENSUS_POP_M.length - 1].year) return undefined
  for (let i = 1; i < REAL_LA_CENSUS_POP_M.length; i++) {
    const a = REAL_LA_CENSUS_POP_M[i - 1], b = REAL_LA_CENSUS_POP_M[i]
    if (year >= a.year && year <= b.year) {
      const t = (year - a.year) / (b.year - a.year)
      return a.popM + (b.popM - a.popM) * t
    }
  }
  return undefined
}
