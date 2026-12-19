export const SIDE = 70
export const BLOCKS = SIDE * SIDE
export const BLOCK_METRES = 768
export const FREE_FLOW_KMH = 50
export const SPEED_PRIOR = 0.5
export const SPEED_KMH = FREE_FLOW_KMH * SPEED_PRIOR
export const MINUTES_PER_BLOCK = BLOCK_METRES * 60 / (1000 * SPEED_KMH)
export const DEFAULT_BUDGET = 45

export type Geometry = 'direct' | 'grid'
export type Centre = 'commercial' | 'employment'
export type Tool = 'inspect' | Centre | 'erase'
export type Centres = ReadonlyMap<number, Centre>

// Coordinates in the UI start at 1. Within the model a cell is its row-major index.
export const xOf = (cell: number) => cell % SIDE
export const yOf = (cell: number) => Math.floor(cell / SIDE)
export const cellAt = (x: number, y: number) => y * SIDE + x
export const DEFAULT_ORIGIN = cellAt(SIDE / 2 - 1, SIDE / 2 - 1)

// Each employment marker has unit weight. Keep the pattern centred on the
// initial origin, with the same four-block pitch in both directions.
export const EMPLOYMENT_SPACING = 4
export const EMPLOYMENT_OFFSET = xOf(DEFAULT_ORIGIN) % EMPLOYMENT_SPACING
export function uniformEmployment(): Centres {
  const centres = new Map<number, Centre>()
  const start = EMPLOYMENT_OFFSET
  for (let y = start; y < SIDE; y += EMPLOYMENT_SPACING) {
    for (let x = start; x < SIDE; x += EMPLOYMENT_SPACING) {
      centres.set(cellAt(x, y), 'employment')
    }
  }
  return centres
}

// The same speed prior applies to every movement at every location.
// With no barriers or turn costs these distances are exact for the two
// geometries. Centre markers and population play no role in this first pass.
export function travelMinutes(dx: number, dy: number, geometry: Geometry, minutesPerBlock: number) {
  const distance = geometry === 'direct' ? Math.hypot(dx, dy) : Math.abs(dx) + Math.abs(dy)
  return distance * minutesPerBlock
}

export function travelTimes(origin: number, geometry: Geometry, speed = SPEED_KMH) {
  const times = new Float64Array(BLOCKS)
  const minutes = MINUTES_PER_BLOCK * (SPEED_KMH / speed)
  for (let cell = 0; cell < BLOCKS; cell++) {
    times[cell] = travelMinutes(xOf(cell) - xOf(origin), yOf(cell) - yOf(origin), geometry, minutes)
  }
  return times
}

export function coverage(times: Float64Array, budget: number) {
  const reachable = new Uint8Array(times.length)
  let count = 0
  for (let cell = 0; cell < times.length; cell++) {
    if (times[cell] <= budget) {
      reachable[cell] = 1
      count++
    }
  }
  return { reachable, count }
}

export function edit(centres: Centres, cell: number, tool: Exclude<Tool, 'inspect'>): Centres {
  const previous = centres.get(cell)
  if (previous === tool || (!previous && tool === 'erase')) return centres
  const next = new Map(centres)
  if (tool === 'erase') next.delete(cell)
  else next.set(cell, tool)
  return next
}

export function countCentres(centres: Centres, reachable: Uint8Array) {
  const counts = { commercial: { total: 0, inside: 0 }, employment: { total: 0, inside: 0 } }
  for (const [cell, type] of centres) {
    counts[type].total++
    counts[type].inside += reachable[cell]
  }
  return counts
}
