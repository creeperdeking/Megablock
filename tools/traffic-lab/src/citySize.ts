import { ATTRACTION_MINUTES, attraction } from './allocation.ts'
import {
  EMPLOYMENT_OFFSET as first, EMPLOYMENT_SPACING as pitch, MINUTES_PER_BLOCK, SIDE, SPEED_KMH,
  travelMinutes,
} from './model.ts'
import type { Geometry } from './model.ts'

// All squares have the same alignment and edge margins as Uniform employment.
export const citySides = [6, 14, 22, 34, 46, SIDE, 98, 138, 202, 278]
export const MAX_GAP = 80

// The weight of a job depends only on its displacement from home. Sum every
// fourth entry along each axis, giving one summed-area table per grid offset.
// Each home can then query a whole square of jobs in four reads per quantity.
export function cityComparison(geometry: Geometry, speed: number) {
  const step = MINUTES_PER_BLOCK * (SPEED_KMH / speed)
  // Cover the largest square and at least 22 decay lengths in every direction.
  const radius = Math.max(Math.max(...citySides) + MAX_GAP, Math.ceil(22 * ATTRACTION_MINUTES / step)) + pitch
  const width = 2 * radius + 1
  const weights = new Float64Array(width * width)
  const minutes = new Float64Array(width * width)
  const up = pitch * width
  for (let y = 0; y < width; y++) {
    for (let x = 0; x < width; x++) {
      const i = x + y * width
      const time = travelMinutes(x - radius, y - radius, geometry, step)
      const w = attraction(time)
      weights[i] = w
      minutes[i] = time * w
      if (x >= pitch) {
        weights[i] += weights[i - pitch]
        minutes[i] += minutes[i - pitch]
      }
      if (y >= pitch) {
        weights[i] += weights[i - up]
        minutes[i] += minutes[i - up]
        if (x >= pitch) {
          weights[i] -= weights[i - up - pitch]
          minutes[i] -= minutes[i - up - pitch]
        }
      }
    }
  }

  // The regional total is the last prefix sum with the home's grid offset.
  const last = (p: number) => width - 1 - (width - 1 - p) % pitch
  function square(table: Float64Array, corner: number, span: number) {
    return table[corner] - table[corner - span] - table[corner - width * span]
      + table[corner - (width + 1) * span]
  }

  // Uniform residents, no job caps or relocation. Normalise at each home
  // before averaging so residents by the edge count as much as anyone else.
  return function compare(gap: number) {
    if (gap < 0 || gap > MAX_GAP || gap % pitch !== 0) throw new RangeError('Invalid gap in blocks')
    return citySides.map(side => {
      const span = Math.ceil((side - first) / pitch) * pitch
      let local = 0, regional = 0, outside = 0, outsideMinutes = 0
      let localAccess = 0, regionalAccess = 0
      for (let y = 0; y < side; y++) {
        const bottom = radius + y - first
        for (let x = 0; x < side; x++) {
          const right = radius + x - first
          const corner = right + width * bottom
          const all = last(right) + width * last(bottom)
          const w = square(weights, corner, span)
          const t = square(minutes, corner, span)
          // Remove jobs in a belt around the square, keeping all local jobs.
          const outer = corner + (width + 1) * gap
          const wide = span + 2 * gap
          const regionalW = gap ? weights[all] - square(weights, outer, wide) + w : weights[all]
          const regionalT = gap ? minutes[all] - square(minutes, outer, wide) + t : minutes[all]
          local += t / w
          regional += regionalT / regionalW
          outside += 1 - w / regionalW
          outsideMinutes += (regionalT - t) / regionalW
          localAccess += w
          regionalAccess += regionalW
        }
      }
      const homes = side * side
      return {
        side, employers: (span / pitch) ** 2,
        local: local / homes, regional: regional / homes, outside: outside / homes,
        // These are conditional means among the two groups in the open region.
        // The local group has a different mix of homes than the isolated town.
        withinMean: (regional - outsideMinutes) / (homes - outside),
        outsideMean: outside > 0 ? outsideMinutes / outside : null,
        localAccess: localAccess / homes, regionalAccess: regionalAccess / homes,
      }
    })
  }
}
