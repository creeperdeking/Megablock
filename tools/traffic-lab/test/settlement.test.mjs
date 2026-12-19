import test from 'node:test'
import assert from 'node:assert/strict'
import { BLOCKS, DEFAULT_ORIGIN, travelTimes, uniformEmployment } from '../src/model.ts'
import { employeeOrigins, WORKFORCE } from '../src/allocation.ts'
import { defaults, jobPattern, prepareSettlement, retention, settle } from '../src/settlement.ts'

function near(actual, expected, tolerance = 1e-6) {
  assert.ok(Math.abs(actual - expected) < tolerance, actual + ' differs from ' + expected)
}

function scenario(pitch, changes = {}) {
  return { ...defaults, geometry: 'direct', jobs: [...jobPattern(pitch).keys()], ...changes }
}

test('all four patterns hold job supply constant and include the same centre', () => {
  for (const pitch of [1, 2, 3, 4]) {
    const jobs = jobPattern(pitch)
    assert.equal(jobs.size, 289)
    assert.ok(jobs.has(DEFAULT_ORIGIN))
    assert.ok([...jobs.keys()].every(i => i >= 0 && i < BLOCKS))
  }
  assert.deepEqual(jobPattern(4), uniformEmployment())
})

test('the commute penalty acts on expected block means above its threshold', () => {
  near(retention(15, defaults), 1)
  near(retention(30, defaults), 1)
  near(retention(45, defaults), Math.exp(-1))
  near(retention(60, defaults), Math.exp(-2))
  near(retention(45, { ...defaults, threshold: 40, falloff: 5 }), Math.exp(-1))
  near(retention(80, { ...defaults, penalty: false }), 1)
})

test('the downtown job market is identical with the residential penalty on and off', () => {
  const settings = scenario(1)
  const base = prepareSettlement(settings)
  const before = settle(base, { ...settings, penalty: false })
  const after = settle(base, settings)
  near(before.mean, 34.6473, .001)
  near(before.population, .54851, .0001)
  near(after.outer, .05187, .0001)
  for (let i=0; i<BLOCKS; i++) {
    near(before.occupancy[i], Math.min(1, before.demand[i]))
    near(after.occupancy[i], before.occupancy[i] * retention(before.expected[i], settings))
  }
})

test('one attraction time scale across four layouts, speeds and street grid', () => {
  for (const [pitch, changes, mean, population] of [
    [1, {}, 28.1203, .37487], [2, {}, 26.5614, .53022],
    [3, {}, 25.4859, .75014], [4, {}, 24.8415, .91916],
    [1, { speed: 20 }, 29.4572, .28509], [1, { speed: 30 }, 26.6693, .46499],
    [1, { geometry: 'grid' }, 29.4235, .28927],
  ]) {
    const inputs = scenario(pitch, changes)
    const result = settle(prepareSettlement(inputs), inputs)
    near(result.mean, mean, .001)
    near(result.population, population, .0001)
    near(result.jobFill, population / inputs.ratio, .0001)
  }
})

test('all workplace catchments together account for exactly the occupied homes', () => {
  for (const inputs of [
    scenario(1), scenario(4, { ratio: 1 }), scenario(4, { ratio: .8 }),
    scenario(1, { jobs: [0, DEFAULT_ORIGIN], geometry: 'grid', speed: 20 }),
  ]) {
    const base = prepareSettlement(inputs)
    const result = settle(base, inputs)
    const matched = new Float64Array(BLOCKS)
    let workerMinutes = 0, workers = 0
    for (const cell of inputs.jobs) {
      const { shares, stats } = employeeOrigins(result.market, travelTimes(cell, inputs.geometry, inputs.speed))
      const fill = result.filled[cell]
      assert.ok(fill > 0 && fill <= 1+1e-7)
      const staff = fill * base.capacity
      workers += staff
      workerMinutes += staff * stats.mean
      for (let i=0; i<BLOCKS; i++) matched[i] += shares[i] * staff
    }
    near(workerMinutes/workers, result.mean)
    near(workers/BLOCKS, result.population)
    near(result.demand.reduce((a,b)=>a+b)/BLOCKS, Math.min(1, inputs.ratio * inputs.jobs.length / WORKFORCE))
    for (let i=0; i<BLOCKS; i++) {
      assert.ok(result.occupancy[i] >= 0 && result.occupancy[i] <= 1)
      near(matched[i], result.occupancy[i])
    }
  }
})

test('an empty job map has no residents and no commute statistic', () => {
  const inputs = scenario(1, { jobs: [] })
  const result = settle(prepareSettlement(inputs), inputs)
  assert.equal(result.mean, null)
  assert.equal(result.population, 0)
  assert.equal(result.jobFill, null)
  assert.equal(result.over45, null)
})
