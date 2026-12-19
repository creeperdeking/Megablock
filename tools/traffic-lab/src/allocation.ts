import { BLOCKS, travelTimes, uniformEmployment } from './model.ts'
import type { Centres, Geometry } from './model.ts'

// One centre holds one job unit. Editing the map leaves the workforce fixed.
export const WORKFORCE = uniformEmployment().size
export const WORKERS_PER_BLOCK = WORKFORCE / BLOCKS

// A uniform plane has a mean commute of 2τ. Let edges and job supply change it.
export const ATTRACTION_MINUTES = 15
export const attraction = (minutes: number) => Math.exp(-minutes / ATTRACTION_MINUTES)

export function employmentCells(centres: Centres) {
  return Array.from(centres.keys()).filter(cell => centres.get(cell) === 'employment').sort((a,b) => a-b)
}

export type Market = {
  homes: Float64Array
  vacancyWeight: number
}

function commuteStats() {
  return { mean: 0, over45: 0, bins: new Float64Array(7) }
}

// For one workplace, the job multiplier cancels when computing staff shares.
// A vacancy contributes to the fill rate only, never to the commute statistics.
export function employeeOrigins(market: Market, times: Float64Array) {
  const { homes, vacancyWeight } = market
  const shares = new Float64Array(BLOCKS)
  let total = 0
  for (let i = 0; i < BLOCKS; i++) {
    shares[i] = homes[i] * attraction(times[i])
    total += shares[i]
  }
  const stats = commuteStats()
  for (let i = 0; i < BLOCKS; i++) {
    shares[i] /= total
    stats.mean += shares[i] * times[i]
    if (times[i] > 45) stats.over45 += shares[i]
    stats.bins[Math.min(6, Math.floor(times[i] / 10))] += shares[i]
  }
  return { shares, filled: total / (total + vacancyWeight), stats }
}

// Balance a positive home × employer matrix by iterative proportional fitting.
// If the totals differ, add exactly one neutral destination (unmatched workers)
// or one neutral origin (vacancies). All real pairs remain possible on this map.
export function allocate(jobs: number[], geometry: Geometry) {
  if (!jobs.length) return null
  const unmatched = Math.max(0, WORKFORCE - jobs.length)
  const vacancies = Math.max(0, jobs.length - WORKFORCE)
  const supply = new Float64Array(BLOCKS + Number(vacancies > 0)).fill(WORKERS_PER_BLOCK)
  if (vacancies) supply[BLOCKS] = vacancies
  const capacity = new Float64Array(jobs.length + Number(unmatched > 0)).fill(1)
  if (unmatched) capacity[jobs.length] = unmatched

  const weights = jobs.map(cell => {
    const times = travelTimes(cell, geometry)
    const row = new Float64Array(supply.length)
    for (let i = 0; i < BLOCKS; i++) row[i] = attraction(times[i])
    if (vacancies) row[BLOCKS] = 1
    return row
  })
  if (unmatched) weights.push(new Float64Array(BLOCKS).fill(1))

  const a = new Float64Array(supply.length)
  const b = capacity.slice()
  for (let pass = 0; ; pass++) {
    if (pass === 250) throw new Error('Employment allocation did not converge.')
    a.fill(0)
    for (let j = 0; j < weights.length; j++) {
      const row = weights[j], scale = b[j]
      for (let i = 0; i < a.length; i++) a[i] += row[i] * scale
    }
    for (let i = 0; i < a.length; i++) a[i] = supply[i] / a[i]
    let error = 0
    for (let j = 0; j < weights.length; j++) {
      const row = weights[j]
      let sum = 0
      for (let i = 0; i < a.length; i++) sum += row[i] * a[i]
      error = Math.max(error, Math.abs(sum * b[j] / capacity[j] - 1))
      b[j] = capacity[j] / sum
    }
    if (error < 1e-8) break
  }

  // Keep only the home factors. Inspecting another centre takes one pass over
  // the city, without repeating the solve or sending a large matrix to the UI.
  const market: Market = { homes: a.subarray(0, BLOCKS), vacancyWeight: a[BLOCKS] ?? 0 }
  const city = commuteStats()
  const employed = Math.min(jobs.length, WORKFORCE)
  for (const cell of jobs) {
    const { filled, stats } = employeeOrigins(market, travelTimes(cell, geometry))
    const weight = filled / employed
    city.mean += stats.mean * weight
    city.over45 += stats.over45 * weight
    for (let i = 0; i < city.bins.length; i++) city.bins[i] += stats.bins[i] * weight
  }
  return { market, city, employed, unmatched, vacancies }
}

export type Allocation = NonNullable<ReturnType<typeof allocate>>
export type Employer = ReturnType<typeof employeeOrigins>
