import test from 'node:test'
import assert from 'node:assert/strict'
import { allocate, attraction, employeeOrigins, employmentCells, WORKFORCE, WORKERS_PER_BLOCK } from '../src/allocation.ts'
import { BLOCKS, DEFAULT_ORIGIN, edit, travelTimes, uniformEmployment } from '../src/model.ts'

const uniform = employmentCells(uniformEmployment())
const sum = values => values.reduce((a,b) => a+b, 0)
function close(value, target, epsilon = 1e-8) {
  assert.ok(Math.abs(value - target) < epsilon, value + ' differs from ' + target)
}

test('every extra 15 minutes multiplies attraction by 1/e with no cutoff', () => {
  close(attraction(0), 1)
  for (const t of [0, 27, 45, 120]) close(attraction(t + 15) / attraction(t), Math.exp(-1))
})

for (const [geometry, mean, over45] of [['direct', 24.79558, .12303], ['grid', 25.84231, .13791]]) {
  test(geometry + ' allows a shorter mean on the finite map with different employer commutes', () => {
    const { market, city, employed, unmatched, vacancies } = allocate(uniform, geometry)
    assert.equal(employed, 289)
    assert.equal(unmatched + vacancies, 0)
    close(city.mean, mean, .0001)
    close(sum(city.bins), 1)
    const centre = employeeOrigins(market, travelTimes(DEFAULT_ORIGIN, geometry))
    const corner = employeeOrigins(market, travelTimes(uniform[0], geometry))
    assert.ok(centre.stats.mean > city.mean)
    assert.ok(corner.stats.mean < city.mean)
    assert.ok(centre.shares[DEFAULT_ORIGIN] > centre.shares[uniform[0]])
    assert.ok(centre.shares[0] > 0)
    close(sum(centre.shares), 1)
    close(sum(centre.stats.bins), 1)
    close(city.over45, over45, .0001)
    assert.ok(city.bins[6] > 0.04)
  })
}

test('commercial markers are excluded, including when they replace a workplace', () => {
  const single = edit(new Map(), DEFAULT_ORIGIN, 'employment')
  const mixed = edit(single, 1, 'commercial')
  assert.deepEqual(employmentCells(mixed), [DEFAULT_ORIGIN])
  assert.equal(allocate(employmentCells(edit(mixed, DEFAULT_ORIGIN, 'commercial')), 'direct'), null)
})

test('one employer hires one unit and leaves the rest unmatched', () => {
  const { city, market, employed, unmatched, vacancies } = allocate([DEFAULT_ORIGIN], 'direct')
  const employer = employeeOrigins(market, travelTimes(DEFAULT_ORIGIN, 'direct'))
  assert.equal(employed, 1)
  assert.equal(unmatched, WORKFORCE - 1)
  assert.equal(vacancies, 0)
  assert.equal(employer.filled, 1)
  assert.ok(employer.shares.every(s => s >= 0 && s <= WORKERS_PER_BLOCK))
  assert.deepEqual(city, employer.stats)
  close(city.mean, 27.087, .001)
})

test('a nearby competitor draws more staff away from local homes than a distant one', () => {
  const times = travelTimes(DEFAULT_ORIGIN, 'direct')
  const share = rival => {
    const { market } = allocate([DEFAULT_ORIGIN, rival], 'direct')
    return employeeOrigins(market, times).shares[DEFAULT_ORIGIN]
  }
  assert.ok(share(DEFAULT_ORIGIN + 1) < share(0))
})

for (const jobs of [uniform.slice(1), uniform, [0, ...uniform]]) {
  test(jobs.length + ' centres respect each home and job capacity, including city totals', () => {
    const { market, city, employed, unmatched, vacancies } = allocate(jobs, 'direct')
    const hired = new Float64Array(BLOCKS)
    let minutes = 0, filledJobs = 0
    for (const cell of jobs) {
      const times = travelTimes(cell, 'direct')
      const { shares, filled } = employeeOrigins(market, times)
      assert.ok(filled > 0 && filled <= 1)
      filledJobs += filled
      close(sum(shares), 1)
      for (let i = 0; i < BLOCKS; i++) {
        hired[i] += shares[i] * filled
        minutes += times[i] * shares[i] * filled
      }
    }
    close(filledJobs, employed, 1e-6)
    close(sum(hired) + unmatched, WORKFORCE, 1e-6)
    close(filledJobs + vacancies, jobs.length, 1e-6)
    close(minutes / filledJobs, city.mean, 1e-6)
    assert.ok(hired.every(amount => amount <= WORKERS_PER_BLOCK + 1e-8))
    if (!unmatched) assert.ok(hired.every(amount => Math.abs(amount - WORKERS_PER_BLOCK) < 1e-8))
  })
}
