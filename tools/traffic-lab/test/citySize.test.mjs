import test from 'node:test'
import assert from 'node:assert/strict'
import { cityComparison, MAX_GAP } from '../src/citySize.ts'
import { defaults, jobPattern, prepareSettlement } from '../src/settlement.ts'

function near(actual, expected, tolerance = 1e-6) {
  assert.ok(Math.abs(actual - expected) < tolerance, actual + ' differs from ' + expected)
}

// Independent check by walking every home and job, including jobs far beyond
// the town. At 25 km/h the first omitted employers are over 24 decay lengths away.
function enumerate(n, gap, geometry) {
  let local = 0, regional = 0, outside = 0, localAccess = 0, regionalAccess = 0
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) {
    let a = 0, at = 0, b = 0, bt = 0
    for (let j = -198; j < n + 200; j += 4) for (let i = -198; i < n + 200; i += 4) {
      const t = (geometry === 'direct' ? Math.hypot(x - i, y - j) : Math.abs(x - i) + Math.abs(y - j)) * 1.8432
      const w = Math.exp(-t / 15)
      if (i >= 0 && j >= 0 && i < n && j < n) {
        a += w
        at += t * w
      } else if (i < -gap || j < -gap || i >= n + gap || j >= n + gap) {
        b += w
        bt += t * w
      }
    }
    local += at / a
    regional += (at + bt) / (a + b)
    outside += b / (a + b)
    localAccess += a
    regionalAccess += a + b
  }
  return { local, regional, outside, localAccess, regionalAccess }
}

for (const geometry of ['direct', 'grid']) {
  test(geometry + ' regional results agree with explicit home-by-job sums', () => {
    const compare = cityComparison(geometry, 25)
    for (const gap of [0, 16, MAX_GAP]) {
      const row = compare(gap).find(row => row.side === 14)
      const reference = enumerate(row.side, gap, geometry)
      for (const [key, total] of Object.entries(reference)) near(row[key], total / row.side ** 2)
      assert.ok(row.outsideMean > row.withinMean)
      near(row.withinMean * (1 - row.outside) + row.outsideMean * row.outside, row.regional)
    }
  })

  test(geometry + ' uses Settlement expected trips before hiring or moving', () => {
    const { expected } = prepareSettlement({ ...defaults, geometry, jobs: [...jobPattern(4).keys()] })
    const row = cityComparison(geometry, 25)(0).find(row => row.side === 70)
    assert.equal(row.employers, 289)
    near(row.local, expected.reduce((sum, v) => sum + v, 0) / expected.length)
  })
}

test('speed expands regional access, while the local boundary shortens trips', () => {
  const town = speed => cityComparison('direct', speed)(0).find(row => row.side === 70)
  const slow = town(25), fast = town(35)
  near(slow.regional, 30, .01)
  near(fast.regional, 30, .01)
  near(fast.regionalAccess / slow.regionalAccess, (35 / 25) ** 2, .003)
  assert.ok(fast.local < slow.local && slow.local < slow.regional)
  assert.ok(fast.outside > slow.outside)
})

test('increasing isolation can initially lengthen trips, then shorten them', () => {
  const compare = cityComparison('direct', 25)
  const [joined, separated, remote] = [0, 16, MAX_GAP].map(gap => compare(gap).find(r => r.side === 14))
  assert.ok(joined.outside > separated.outside && separated.outside > remote.outside)
  assert.ok(separated.regional > joined.regional && joined.regional > remote.regional)
  near(remote.regional, remote.local, .2)
  assert.equal(joined.local, remote.local)
})
