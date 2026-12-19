import test from 'node:test'
import assert from 'node:assert/strict'
import data from '../studies/city_forms.json' with { type: 'json' }
import inputs from '../studies/city_form_inputs.json' with { type: 'json' }
import { ATTRACTION_MINUTES } from '../src/allocation.ts'
import { BLOCK_METRES } from '../src/model.ts'
import { defaults } from '../src/settlement.ts'
import { benchmark } from '../src/cityForms.ts'

const layouts = ['linear', 'circular', 'polycentric', 'monocentric', 'uniform']
const rules = ['balanced', 'surplus', 'uncapped']
const modes = ['fixed', 'housing', 'penalty']

function calculate(side, speed, tau, rule, settlement) {
  return benchmark({ side, speed, tau, rule, settlement, km: inputs.km, layouts: inputs.layouts[side] })
}

test('live input file contains only the settings and geometry used by the reference', () => {
  const { km, tau, sizes, speeds, layouts } = data
  assert.deepEqual(inputs, { km, tau, sizes, speeds, layouts })
})

test('browser benchmarks reproduce the Python reference with full and reflected maps', () => {
  for (const [side, speed, rule, settlement] of [
    [64, 25, 'surplus', 'housing'], [128, 50, 'uncapped', 'fixed'], [256, 35, 'balanced', 'housing'],
  ]) {
    const row = data.runs.find(r => r.side === side && r.speed === speed)
    const result = calculate(side, speed, data.tau, rule, settlement)
    const mono = result.closed.monocentric
    const { bands, within30 } = mono.profile
    const sum = f => bands.reduce((total, b) => total + f(b), 0)
    assert.ok(Math.abs(sum(b => b.capacity) - 1) < 1e-10)
    assert.ok(Math.abs(sum(b => b.population) - mono.population) < 1e-10)
    assert.ok(Math.abs(sum(b => b.minutes * b.population) / mono.population - mono.minutes) < 1e-8)
    assert.ok(Math.abs(within30 - (1 - row.closed.monocentric.balanced.fixed.noAccess)) < 1e-7)
    if (settlement === 'housing') assert.ok(Math.abs(sum(b => b.demand) - 1) < 1e-7)
    for (const boundary of ['closed', 'repeated']) {
      for (const layout of layouts) {
        const reference = row[boundary][layout][rule][settlement]
        for (const field in reference) {
          const error = Math.abs(result[boundary][layout][field] - reference[field])
          assert.ok(error < (field === 'minutes' ? 1e-5 : 1e-7), [side, boundary, layout, field].join(' '))
        }
      }
    }
    for (const name of ['aligned', 'shifted']) assert.ok(Math.abs(result.continuous[name] - data.continuous[name]) < 1e-5)
  }
})

test('the 30-minute downtown case separates housing pressure from job reachability', () => {
  const mono = calculate(256, 35, 9.4, 'balanced', 'housing').closed.monocentric
  const { bands, within30 } = mono.profile
  assert.ok(Math.abs(mono.minutes - 29.9884) < 1e-4)
  assert.ok(Math.abs(mono.population - .312532) < 1e-6)
  assert.ok(Math.abs(within30 - .259765625) < 1e-8)
  assert.ok(Math.abs(bands[0].demand + bands[1].demand - .859507) < 1e-6)
  assert.ok(Math.abs(bands[0].capacity + bands[1].capacity - .173177) < 1e-6)
  assert.ok(bands[4].population / bands[4].capacity < .02)
})

test('custom τ changes attraction but preserves the physical 30-minute catchment', () => {
  const result = calculate(64, 35, 19.3, 'balanced', 'fixed')
  const reference = data.runs.find(r => r.side === 64 && r.speed === 35)
  for (const boundary of ['closed', 'repeated']) {
    for (const layout of layouts) {
      const current = result[boundary][layout]
      const baseline = reference[boundary][layout].balanced.fixed
      assert.ok(Math.abs(current.access - baseline.access) < 1e-7)
      assert.ok(Math.abs(current.noAccess - baseline.noAccess) < 1e-7)
    }
  }
  assert.ok(Math.abs(result.repeated.uniform.minutes - 38.6) < .01)
  assert.ok(Math.abs(result.closed.monocentric.minutes - 13.71943) < 1e-5)
  assert.ok(Math.abs(result.continuous.aligned - 37.05446) < 1e-5)
  assert.ok(Math.abs(result.continuous.shifted - 40.59699) < 1e-5)
})

test('custom speed and τ recompute both hiring passes with housing limits', () => {
  const result = calculate(64, 31.7, 19.3, 'surplus', 'housing')
  assert.ok(Math.abs(result.closed.monocentric.minutes - 14.47627) < 1e-5)
  assert.ok(Math.abs(result.closed.monocentric.population - .8808129) < 1e-7)
  assert.ok(Math.abs(result.repeated.monocentric.minutes - 21.14316) < 1e-5)
  assert.ok(Math.abs(result.repeated.monocentric.population - .8931871) < 1e-7)
  assert.ok(Math.abs(result.repeated.monocentric.over45 - .0860096) < 1e-7)
})

test('city forms cover the complete grid with the lab time and distance units', () => {
  assert.equal(data.tau, ATTRACTION_MINUTES)
  assert.equal(data.km * 1000, BLOCK_METRES)
  assert.deepEqual(data.penalty, { threshold: defaults.threshold, falloff: defaults.falloff })
  assert.deepEqual(data.sizes, [64, 128, 256])
  assert.deepEqual(data.speeds, [25, 35, 50])
  assert.equal(data.runs.length, data.sizes.length * data.speeds.length)
  for (const side of data.sizes) {
    assert.deepEqual(Object.keys(data.layouts[side]), layouts)
    for (const speed of data.speeds) {
      const row = data.runs.find(r => r.side === side && r.speed === speed)
      for (const layout of layouts) {
        for (const result of [row.closed[layout], row.repeated[layout]]) {
          for (const rule of rules) {
            const { fixed, housing, penalty } = result[rule]
            assert.equal(fixed.population, 1)
            assert.ok(1 >= housing.population && housing.population >= penalty.population && penalty.population > 0)
            for (const mode of modes) {
              const s = result[rule][mode]
              assert.ok(s.access >= 0)
              assert.ok(s.noAccess >= 0 && s.noAccess <= 1)
              assert.ok(s.minutes > 0 && s.minutes <= 75)
              assert.ok(s.over45 >= 0 && s.over45 <= 1)
            }
          }
        }
        const closed = row.closed[layout].balanced.fixed
        const repeated = row.repeated[layout].balanced.fixed
        assert.ok(repeated.access >= closed.access)
        assert.ok(repeated.noAccess <= closed.noAccess)
      }
    }
  }
})

test('the repeated uniform control preserves time at changing speed while access expands', () => {
  for (const side of data.sizes) {
    const rows = data.runs.filter(r => r.side === side).sort((a,b) => a.speed - b.speed)
    for (const { repeated } of rows) {
      for (const rule of rules) {
        for (const mode of modes) {
          const result = repeated.uniform[rule][mode]
          assert.ok(Math.abs(result.minutes - 30) < .01)
          assert.equal(result.population, 1)
        }
      }
    }
    const gain = rows.at(-1).repeated.uniform.balanced.fixed.access / rows[0].repeated.uniform.balanced.fixed.access
    assert.ok(Math.abs(gain - 4) < .05)
  }
})

test('the large reference layouts expose long journeys and uneven access', () => {
  const { closed } = data.runs.find(r => r.side === 256 && r.speed === 35)
  const mono = closed.monocentric.balanced
  const poly = closed.polycentric.balanced
  assert.ok(closed.linear.balanced.fixed.minutes < closed.circular.balanced.fixed.minutes)
  assert.ok(poly.fixed.over45 < mono.fixed.over45)
  assert.ok(poly.fixed.noAccess < mono.fixed.noAccess)
  assert.deepEqual(modes.map(m => mono[m].minutes), [52.99149, 39.14836, 29.7101])
  assert.deepEqual(modes.map(m => mono[m].population), [1, .4830996, .2846982])
  assert.ok(mono.penalty.noAccess < mono.housing.noAccess && mono.housing.noAccess < mono.fixed.noAccess)
  assert.ok(poly.penalty.population > 2 * mono.penalty.population)
  assert.ok(data.continuous.aligned < 30 && data.continuous.shifted > 30)
})
