import test from 'node:test'
import assert from 'node:assert/strict'
import {
  BLOCKS, DEFAULT_BUDGET, DEFAULT_ORIGIN, MINUTES_PER_BLOCK, SIDE, SPEED_KMH, SPEED_PRIOR,
  cellAt, countCentres, coverage, edit, travelTimes, uniformEmployment,
} from '../src/model.ts'

test('uniform prior gives the same one-block time in every direction', () => {
  assert.equal(SIDE, 70)
  assert.equal(BLOCKS, 4900)
  assert.equal(SPEED_PRIOR, 0.50)
  assert.equal(SPEED_KMH, 25)
  for (const mode of ['direct', 'grid']) {
    const times = travelTimes(DEFAULT_ORIGIN, mode)
    assert.equal(times[DEFAULT_ORIGIN], 0)
    for (const step of [1, -1, SIDE, -SIDE]) assert.equal(times[DEFAULT_ORIGIN + step], 1.8432)
    assert.equal(coverage(times, 0).count, 1)
    assert.equal(coverage(times, MINUTES_PER_BLOCK).count, 5)
  }
})

test('the 45 minute catchment includes 24 whole cardinal steps and clips at the city edge', () => {
  const times = travelTimes(DEFAULT_ORIGIN, 'grid')
  assert.equal(coverage(times, DEFAULT_BUDGET).count, 1 + 2 * 24 * 25)
  for (const corner of [0, SIDE - 1, BLOCKS - SIDE, BLOCKS - 1]) {
    const clipped = coverage(travelTimes(corner, 'grid'), DEFAULT_BUDGET)
    assert.equal(clipped.count, 25 * 26 / 2)
    assert.equal(clipped.reachable[BLOCKS - 1 - corner], 0)
  }
})

test('a 3 by 4 displacement takes 5 direct steps or 7 street steps', () => {
  const target = cellAt(3, 4)
  assert.equal(travelTimes(0, 'direct')[target], 5 * MINUTES_PER_BLOCK)
  assert.equal(travelTimes(0, 'grid')[target], 7 * MINUTES_PER_BLOCK)
  const direct = coverage(travelTimes(DEFAULT_ORIGIN, 'direct'), DEFAULT_BUDGET)
  const grid = coverage(travelTimes(DEFAULT_ORIGIN, 'grid'), DEFAULT_BUDGET)
  assert.ok(direct.count > grid.count)
  assert.equal(coverage(travelTimes(0, 'direct'), 1000).count, BLOCKS)
})

test('markers can be placed, replaced and erased without modifying the calculation', () => {
  const { reachable } = coverage(travelTimes(0, 'direct'), 45)
  const a = edit(new Map(), 0, 'commercial')
  const b = edit(a, BLOCKS - 1, 'employment')
  assert.equal(edit(b, 0, 'commercial'), b)
  assert.deepEqual(countCentres(b, reachable), {
    commercial: { total: 1, inside: 1 }, employment: { total: 1, inside: 0 },
  })
  const c = edit(b, 0, 'employment')
  assert.equal(c.size, 2)
  assert.equal(countCentres(c, reachable).employment.inside, 1)
  assert.deepEqual(edit(c, 0, 'erase'), new Map([[BLOCKS - 1, 'employment']]))
  assert.equal(a.get(0), 'commercial')
})

test('uniform employment places one centre every four blocks on each axis', () => {
  const centres = uniformEmployment()
  assert.equal(centres.size, 17 * 17)
  for (let y = 0; y < SIDE; y++) {
    for (let x = 0; x < SIDE; x++) {
      const expected = x % 4 === 2 && y % 4 === 2 ? 'employment' : undefined
      assert.equal(centres.get(cellAt(x, y)), expected)
    }
  }
  const edited = edit(centres, DEFAULT_ORIGIN, 'erase')
  assert.equal(edited.size, 288)
  assert.equal(centres.get(DEFAULT_ORIGIN), 'employment')
})

test('the two movement geometries count the same employment pattern', () => {
  const centres = uniformEmployment()
  for (const [mode, inside] of [['direct', 121], ['grid', 85]]) {
    const { reachable } = coverage(travelTimes(DEFAULT_ORIGIN, mode), DEFAULT_BUDGET)
    assert.deepEqual(countCentres(centres, reachable), {
      commercial: { total: 0, inside: 0 }, employment: { total: 289, inside },
    })
  }
})
