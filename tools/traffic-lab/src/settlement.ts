import { attraction, WORKFORCE } from './allocation.ts'
import { BLOCKS, DEFAULT_ORIGIN, SIDE, SPEED_KMH, cellAt, travelTimes, xOf, yOf } from './model.ts'
import type { Centre, Centres, Geometry } from './model.ts'

export const defaults = { speed: SPEED_KMH, ratio: 1.2, penalty: true, threshold: 30, falloff: 15 }
export type Settings = typeof defaults
export type Scenario = Settings & { jobs: number[], geometry: Geometry }

export function jobPattern(spacing: number): Centres {
  const centres = new Map<number, Centre>()
  for (let dy = -8; dy <= 8; dy++) {
    for (let dx = -8; dx <= 8; dx++) {
      centres.set(cellAt(xOf(DEFAULT_ORIGIN) + spacing * dx, yOf(DEFAULT_ORIGIN) + spacing * dy), 'employment')
    }
  }
  return centres
}

export function retention(minutes: number, settings: Settings) {
  if (!settings.penalty || minutes <= settings.threshold) return 1
  return Math.exp(-(minutes - settings.threshold) / settings.falloff)
}

const blank = () => new Float64Array(BLOCKS)
const total = (a: Float64Array) => a.reduce((sum, v) => sum + v, 0)

// Each side has a capacity. Assign the smaller side in full. On the other side,
// reduce attraction only where the unconstrained allocation exceeds capacity.
// Redistribute excess proportionally until the remaining locations all fit.
function limitFactors(demand: Float64Array, factors: Float64Array, capacity: number, amount: number) {
  const sorted = demand.slice().sort()
  let sum = total(sorted)
  let scale = 1
  for (let i = sorted.length - 1; i >= 0; i--) {
    scale = amount / sum
    if (i === 0 || sorted[i] * scale <= capacity) break
    sum -= sorted[i]
    amount -= capacity
  }
  let change = 0
  for (let i = 0; i < demand.length; i++) {
    const next = Math.min(1, capacity / (scale * demand[i]))
    change = Math.max(change, Math.abs(next - factors[i]))
    factors[i] = next
  }
  return change
}

function match(weights: Float64Array[], population: Float64Array, capacity: number) {
  const count = weights.length
  const workers = total(population)
  const positions = count * capacity
  // Only the initial pass can have fewer jobs than workers. All homes in
  // that pass start with one unit of residents.
  const scarce = positions < workers - 1e-7
  const homes = blank().fill(1), jobs = new Float64Array(count).fill(1)
  function fromJobs() {
    homes.fill(0)
    for (let j = 0; j < count; j++) {
      const row = weights[j], b = jobs[j]
      for (let i = 0; i < BLOCKS; i++) homes[i] += b * row[i]
    }
  }
  function fromHomes() {
    for (let j = 0; j < count; j++) {
      let sum = 0
      const row = weights[j]
      for (let i = 0; i < BLOCKS; i++) sum += homes[i] * row[i]
      jobs[j] = sum
    }
  }
  const factors = scarce ? homes : jobs
  for (let pass = 0; pass < 300; pass++) {
    const previous = factors.slice()
    if (scarce) {
      fromHomes()
      for (let j = 0; j < count; j++) jobs[j] = capacity / jobs[j]
      fromJobs()
    } else {
      fromJobs()
      for (let i = 0; i < BLOCKS; i++) homes[i] = population[i] / homes[i]
      fromHomes()
    }
    const change = limitFactors(factors, previous, scarce ? 1 : capacity, scarce ? positions : workers)
    factors.set(previous)
    if (change < 1e-10) return { homes, jobs }
  }
  throw new Error('Job allocation did not converge.')
}

// One unit of housing per block. The ratio sets the capacity of the original
// 289 workplaces. Adding or removing a marker changes the supply of jobs.
export function prepareSettlement(scenario: Scenario) {
  const { jobs, speed, geometry, ratio } = scenario
  const capacity = ratio * BLOCKS / WORKFORCE
  const expected = blank(), access = blank(), demand = blank()
  // All blocks share the same speed. Look up time and weight by displacement.
  const times = travelTimes(0, geometry, speed)
  const kernel = times.map(attraction)
  const weights = jobs.map(cell => {
    const row = blank()
    const x = xOf(cell), y = yOf(cell)
    for (let i = 0; i < BLOCKS; i++) {
      const d = cellAt(Math.abs(xOf(i) - x), Math.abs(yOf(i) - y))
      row[i] = kernel[d]
      access[i] += row[i]
      expected[i] += row[i] * times[d]
    }
    return row
  })
  if (jobs.length) {
    for (let i = 0; i < BLOCKS; i++) expected[i] /= access[i]
    const initial = match(weights, blank().fill(1), capacity)
    // Each employer's initial hires choose homes with the original decay
    // function. Demand over the housing limit cannot move to another block.
    for (let j = 0; j < jobs.length; j++) {
      const row = weights[j]
      let hires = 0
      for (let i = 0; i < BLOCKS; i++) hires += initial.homes[i] * row[i]
      const factor = hires * initial.jobs[j] / total(row)
      for (let i = 0; i < BLOCKS; i++) demand[i] += factor * row[i]
    }
  }
  return { jobs, capacity, demand, expected, times, weights }
}

export function settle(base: ReturnType<typeof prepareSettlement>, settings: Settings) {
  const { jobs, demand, expected, capacity, weights, times } = base
  const occupancy = demand.map((v, i) => Math.min(1, v) * retention(expected[i], settings))
  const residents = total(occupancy)
  const filled = blank(), minutes = blank()
  let over45 = 0, outer = 0, tripMinutes = 0
  const market = { homes: blank(), vacancyWeight: 0 }
  if (residents > 0) {
    // Reassign only the remaining workers. This is a single settlement pass,
    // so departures never feed back into the penalty used to produce them.
    const final = match(weights, occupancy, capacity)
    market.homes = final.homes
    for (let j = 0; j < jobs.length; j++) {
      const cell = jobs[j], x = xOf(cell), y = yOf(cell)
      const row = weights[j], b = final.jobs[j]
      let hires = 0
      for (let i = 0; i < BLOCKS; i++) {
        const time = times[cellAt(Math.abs(xOf(i) - x), Math.abs(yOf(i) - y))]
        const trips = row[i] * b * final.homes[i]
        hires += trips
        minutes[i] += trips * time
        if (time > 45) over45 += trips
      }
      filled[cell] = hires / capacity
    }
    tripMinutes = total(minutes)
    for (let i = 0; i < BLOCKS; i++) {
      if (occupancy[i]) minutes[i] /= occupancy[i]
      if (Math.min(xOf(i), yOf(i), SIDE - 1 - xOf(i), SIDE - 1 - yOf(i)) < 10) outer += occupancy[i]
    }
  }
  return {
    occupancy, demand, expected, minutes, filled, market,
    population: residents / BLOCKS,
    mean: residents ? tripMinutes / residents : null,
    over45: residents ? over45 / residents : null,
    jobFill: jobs.length ? residents / (jobs.length * capacity) : null,
    outer: outer / (BLOCKS - (SIDE - 20) ** 2),
  }
}

export type SettlementResult = ReturnType<typeof settle>
