import { prepareSettlement, settle } from './settlement'
import type { Scenario } from './settlement'

// Changing just the penalty reuses the initial job market and housing demand.
let previous: { key: string, base: ReturnType<typeof prepareSettlement> } | undefined
self.onmessage = ({ data }: MessageEvent<{ scenario: Scenario, id: number }>) => {
  const { scenario, id } = data
  const { jobs, speed, ratio, geometry } = scenario
  const key = JSON.stringify([jobs, speed, ratio, geometry])
  if (key !== previous?.key) previous = { key, base: prepareSettlement(scenario) }
  self.postMessage({ id, result: settle(previous.base, scenario) })
}
