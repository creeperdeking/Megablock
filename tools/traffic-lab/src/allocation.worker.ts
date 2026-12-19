import { allocate } from './allocation'
import type { Geometry } from './model'

self.onmessage = ({ data }: MessageEvent<{ jobs: number[], geometry: Geometry }>) => {
  self.postMessage(allocate(data.jobs, data.geometry))
}
