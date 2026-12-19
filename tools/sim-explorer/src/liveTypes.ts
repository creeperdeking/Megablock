export type ApiHealthDto = { engineVersion: string; dataDir: string; mapCount: number; riverEdgeCount: number }
export type ApiMapSlotDto = {
  id: string; name: string; isCurrent: boolean; year: number
  residents: number; homes: number; jobs: number; blocks: number
  windDx: number; windDy: number; windLabel: string
}
export type ApiEraSeries = {
  name: string; hexColor: string; valueFormat: string; unlockYear: number | null; values: (number | null)[]
}
export type ApiEraChart = {
  title: string; unit: string; minY: number; maxY: number; milestones: number[]; series: ApiEraSeries[]
}
export type ApiEraCurvesDto = { years: number[]; charts: ApiEraChart[] }

export const tiers = ['None', 'Detached15', 'Duplex26', 'Townhouse42', 'LowRise90', 'MidRise180', 'HighRise360'] as const
export type CityPolicy = {
  bikeAccessShare: number; walkBonus: number; downtownParkingPenalty: number
  destParkingCapPerKm2: number; carCostOffset: number; busSpeedFactor: number
  defaultResidentialTier: typeof tiers[number]; transitStationUpzoning: boolean; separateHeavyIndustry: boolean
}
export type ApiSolveRequest = {
  mapId?: string; targetZones?: 400 | 1200; useLiveCityJson?: boolean; yearOverride?: number | null; policy?: CityPolicy
}
type Link = { x0: number; y0: number; x1: number; y1: number }
export type ApiRoad = Link & { peakFlow: number; capacityPerHour: number; vc: number; speedKmh: number }
export type RailMode = 'LightRail' | 'Subway' | 'CommuterRail' | 'FreightRail'
export type ApiRail = Link & { mode: RailMode; lineCount: number }
export type CityGateway = {
  name: string; kind: 'Seaport' | 'Airport' | 'BorderPortal' | 'RailDepot'
  x: number; y: number; capacityWeight: number
}
export type ApiNetworkDto = {
  highways: ApiRoad[]; arterials: ApiRoad[]; rail: ApiRail[]
  autoExits: { x: number; y: number; dx: number; dy: number; ramps?: { entry: number; exit: number } | null }[]
  stations: { xCells: number; yCells: number; mode: RailMode; isHub: boolean; zoneId?: number }[]
  gateways: CityGateway[]
}
export type ApiZoneDto = {
  id: number; centerXCells: number; centerYCells: number; blockCount: number
  residents: number; homes: number; workers: number; jobs: number
  commercial: number; services: number; office: number; industrial: number
  rent: number; wage: number; occupancy: number; workersPerHome: number; workersHoused: number
  jobsFilled: number; jobAccess: number; carOwnership: number; carAccessGain: number
  commuteMin: number; modeShares: number[]; shopMin: number; shopAccess: number; footfall: number
  freightAccess: number; airportAccess: number; desirability: number; coastBonus: number
  hillBonus: number; greeneryBonus: number; indPenalty: number; hwyPenalty: number
  devDecision: {
    action: string; chosenTypology: string | null; netLandValuePerHa: number
    existingValuePerHa: number; preferredDuPerHa: number; reason: string
  }
}
export type ApiBlockGridsDto = {
  zoneIndexBase64: string; pollutionPctBase64: string; desirabilityBase64: string
  farmlandBase64: string; zoningTierBase64: string; elevationBase64: string
}
export type ApiSolveResponse = {
  mapId: string | null; mapName: string; year: number; policy: CityPolicy
  population: number; homes: number; jobs: number; builtBlocks: number
  meanCommuteMin: number; meanCommuteKm: number; metroCarOwnership: number; meanRent: number; meanWelfare: number
  modeShares: number[]; highwayVmtShare: number; arterialVmtShare: number; localVmtShare: number; solveMs: number
  exitCounts: { total: number; cap1800: number; cap3600: number }
  stationCounts: { commuter: number; light: number; subway: number; freight: number; depots: number }
  network: ApiNetworkDto; zones: ApiZoneDto[]; blockGrids: ApiBlockGridsDto
  pumaValidation: { rentLogR: number; valLogR: number; carR: number | null; carMae: number | null; matchedPumas?: number } | null
}
export type GrowthPreset = 'sandbox' | 'historical_la' | 'historical_control' | 'transit_first'
export type ApiGrowthStartRequest = { mapId?: string; preset: GrowthPreset; policy?: CityPolicy; targetZones?: number }
export type ApiGrowthStepRequest = { sessionId: string; turns: number; policy?: CityPolicy }
export type ApiGrowthTurn = {
  year: number; population: number; homes: number; jobs: number; builtBlocks: number
  meanRent: number; welfare: number; carOwnership: number; meanCommuteMin: number; modeShares: number[]
  oxnardHomes: number; oxnardJobs: number; palmdaleHomes: number; palmdaleJobs: number; turnMs: number
}
export type ApiGrowthResponse = { sessionId: string; preset: GrowthPreset; timeline: ApiGrowthTurn[]; latest: ApiSolveResponse }
export type LiveLayerId = 'rent' | 'pollution' | 'desirability' | 'traffic_vc' | 'car_own' | 'transit' |
  'rail' | 'walk_bike' | 'commute' | 'homes_density' | 'jobs_density' | 'freight' | 'farmland' |
  'zoning' | 'rent_diff' | 'car_diff' | 'pollution_diff'
export type VectorLayerToggles = {
  highways: boolean; autoExits: boolean; arterials: boolean; rail: boolean
  stations: boolean; gateways: boolean; farmland: boolean
}
export const transitShare = (m: number[]) => m[3] + m[4] + m[5]
