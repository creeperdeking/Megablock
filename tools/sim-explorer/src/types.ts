export interface ScenarioMetrics {
  name: string
  meanCommuteMin: number
  meanDistKm: number
  meanShopMin?: number
  meanShopDistKm?: number
  dailyTravelMin?: number
  under15Pct: number
  over45Pct: number
  over60Pct: number
  fwyVmtM: number
  fwyVmtSharePct: number
  artVmtSharePct?: number
  hwSpeedKmh: number
  artSpeedKmh?: number
  surfSpeedKmh: number
  metroRent: number
  coreRent: number
  ieRent: number
  crowding: number
  welfare: number
  relGapPct: number
}

export interface CorridorRow {
  name: string
  realRef: string
  lanes: number
  basePeak: number
  baseOpp: number
  baseVc: number
  baseSpd: number
  closedPeak: number
  closedSpd: number
}

export interface BuildingTypology {
  Name: string
  DwellingsPerHa: number
  RoomsPerDwelling: number
  BuildCostPerRoom: number
  AnnualOpExPerRoom: number
}

export interface ZoneRecord {
  nuisance?: number
  desirability?: number
  id: number
  cx: number
  cy: number
  basin: string
  puma: string
  pumaName: string
  coastKm: number
  blocks: number
  residents: number
  homes: number
  jobs: number
  realRentRm: number
  realValRm: number
  realMedRent: number
  realRmPerP: number
  rent: number
  rentNoCoast: number
  rentCore: number
  rentFringe: number
  wage: number
  occ: number
  crowd: number
  crowdCore: number
  crowdFringe: number
  commuteMin: number
  commuteClosedMin: number
  commuteCoreMin: number
  commuteFringeMin: number
  jobAccess: number
  commercial?: number
  shopMin?: number
  shopAccess?: number
  footfall?: number
}

export interface ExplorerData {
  meta: {
    engineVersion?: string
    windLabel?: string
    blocks: number
    nodes: number
    edges: number
    zones: number
    totalHomes: number
    totalJobs: number
    totalResidents: number
    paramsNet: {
      ArterialLaneCapacity?: number
      ArterialBprAlpha?: number
      SurfaceSpeedKmh: number
      SurfaceCapacityPerFace: number
      HighwaySpeedKmh: number
      HighwayLaneCapacity: number
      RampPenaltySeconds?: number
      BprAlpha: number
      HighwayBprAlpha?: number
      BprBeta: number
    }
    paramsHousing: {
      TauMinutes: number
      HousingShareAlpha: number
      TasteDispersionEps: number
      CrowdingElasticity: number
      RentFloor: number
      RefRent: number
      BaseWorkersPerHome: number
    }
    paramsShopping?: {
      TauShopMinutes: number
      ShopTerminalSeconds: number
      PeakTripsPerResident: number
      ShopUtilityWeight: number
    }
    acsTruth: {
      meanMin: number
      medianMin: number
      under15Pct: number
      over45Pct: number
      over60Pct: number
      carSharePct: number
      avgOcc: number
      peak1hSharePct: number
      rentP90P10: number
      medianRentRm: number
    }
    validation: {
      zoneCpcPct: number
      zoneR2: number
      basinCpcPct: number
      pumaHomeValR: number
      pumaRentLogR: number
      aonPassMs: number
      housingSolveMs: number
    }
  }
  scenarios: {
    baseline: ScenarioMetrics
    i405Closed: ScenarioMetrics
    core500k: ScenarioMetrics
    fringe500k: ScenarioMetrics
  }
  corridors: CorridorRow[]
  typologies: BuildingTypology[]
  terrain64: number[]
  // [bx, by, zoneId, baseSurfFlow, closedSurfFlow]
  blocks: [number, number, number, number, number][]
  // [x0, y0, x1, y1, lanes, baseFlow, baseVc, baseSpd, closedFlow, closedVc, closedSpd, coreFlow, fringeFlow, isSep]
  highways: number[][]
  // [x0, y0, x1, y1, baseFlow, baseVc, closedFlow]
  arterials?: number[][]
  // [x0, y0, x1, y1, lanes, isTrunk, baseFlow, baseVc, closedFlow]
  arterialRoads?: number[][]
  // [x0, y0, size]
  quadCells?: [number, number, number][]
  zones: ZoneRecord[]
  simOd: number[]
  realOd: number[]
}

export type MultiModeScenarioId = 'la2019' | 'highTransit' | 'era1925' | 'era1860'

export interface MultiModeRow {
  mode: string
  sharePct: number
  commuters: number
  meanMin: number
  medMin: number
  meanKm: number
}

export interface MultiModeScenario {
  id: MultiModeScenarioId
  name: string
  shortName: string
  eraNote: string
  hasHighways: boolean
  hasSyntheticRail: boolean
  carOwnPct: number
  carOwnMinPct: number
  carOwnMaxPct: number
  meanMin: number
  meanKm: number
  hwVmtM: number
  hwSpeedKmh: number
  fwyVmtSharePct?: number
  artVmtSharePct?: number
  localVmtSharePct?: number
  commutePceSharePct?: number
  heavyTruckVmtPct?: number
  lightVanVmtPct?: number
  freightRailDivPct?: number
  stationRent: number
  nonStationRent: number
  welfare: number
  modes: MultiModeRow[]
  carOwn: number[]
  carGain: number[]
  transitPct: number[]
  railPct: number[]
  walkBikePct: number[]
  carPct: number[]
  rent: number[]
  station: number[]
  freightAccess?: number[]
  airportAccess?: number[]
}

export interface FreightGatewayPoint {
  name: string
  kind: 'seaport' | 'airport' | 'borderportal'
  x: number
  y: number
  cap: number
}

export interface MultiModeData {
  engineVersion?: string
  zones: number
  acsModes: { mode: string; sharePct: number; meanMin: number; medMin: number }[]
  modeTaus: { mode: string; tauMin: number; note: string }[]
  pumaValidation: {
    count: number
    predPct: number
    realPct: number
    pearsonR: number
    spearmanRho: number
    maePp: number
  } | null
  realCarOwn: number[]
  // [x0, y0, x1, y1, kind] 0=subway, 1=light_rail, 2=commuter
  railLines: number[][]
  // [x0, y0, x1, y1, kind] 3=radial metro, 4=radial RER
  syntheticRail: number[][]
  gateways?: FreightGatewayPoint[]
  scenarios: Record<MultiModeScenarioId, MultiModeScenario>
}

export type GrowthPolicyId = 'historical' | 'transitFirst' | 'control'

export interface GrowthSeriesPoint {
  oxnardHomes?: number
  oxnardJobs?: number
  palmdaleHomes?: number
  palmdaleJobs?: number
  year: number
  popM: number
  homesM: number
  rmPerH?: number
  pPerH?: number
  jobsM: number
  rent: number
  coreRent: number
  outerRent: number
  commMin: number
  commKm: number
  carOwn: number
  carOwnMin: number
  carSh: number
  trSh: number
  wbSh: number
  hwVmt: number
  agglomWage: number
  welfare: number
}

export interface GrowthSnapshotData extends GrowthSeriesPoint {
  nuisanceZ?: number[]
  desirabilityZ?: number[]
  retailM: number
  officeM: number
  indM: number
  hwSpd: number
  homes: number[]
  jobs: number[]
  office: number[]
  ind: number[]
  rents: number[]
  carOwnZ: number[]
  transitZ: number[]
  stnZ: number[]
}

export interface GrowthRunData {
  name: string
  totalSeconds: number
  homesCorr2019: number
  jobsCorr2019: number
  officeCorr2019: number
  indCorr2019: number
  series: GrowthSeriesPoint[]
  snapshots: GrowthSnapshotData[]
}

export interface GrowthNetworkSchedule {
  // [x0, y0, x1, y1, openYear] in block coordinates
  highways: [number, number, number, number, number][]
  boulevards: [number, number, number, number, number][]
  // [x0, y0, x1, y1, modeCode(0=Subway,1=LightRail,2=CommuterRail,3=FreightRail), openYear]
  rail: [number, number, number, number, number, number][]
  transitRadials?: [number, number, number, number, number, number][]
}

export interface GrowthData {
  engineVersion?: string
  correlationMethod?: string
  network?: GrowthNetworkSchedule
  control?: GrowthRunData
  zones350: number
  zones1200: number
  z350Blocks: number[]
  map1200To350: number[]
  historical: GrowthRunData
  transitFirst: GrowthRunData
}

export type CompareCityId = 'dfw' | 'la' | 'london' | 'nyc'
export type CompareLayerId = 'cmp_car_own' | 'cmp_car_real' | 'cmp_car_resid' | 'cmp_transit' | 'cmp_rail' | 'cmp_rent' | 'cmp_rent_real'

export interface NycModeRow {
  mode: string
  tripPct: number
  pkmPct: number
  commuters: number
  meanMin: number
  medMin: number
  meanKm: number
}

export interface NycModelSummary {
  label: string
  relGapPct: number
  meanMin: number
  meanKm: number
  carOwnMetro: number
  carOwnNyc5: number
  carOwnManh: number
  carR: number
  carMaePp: number
  rentLogR: number
  valLogR: number
  zoneCpcPct: number
  regionCpcPct: number
  fwyVmtSharePct?: number
  artVmtSharePct?: number
  localVmtSharePct?: number
  commutePceSharePct?: number
  heavyTruckVmtPct?: number
  lightVanVmtPct?: number
  freightRailDivPct?: number
  modes: NycModeRow[]
  regions: { region: string; predCar: number; realCar: number }[]
}

export interface NycZoneRecord {
  nuisance?: number
  desirability?: number
  id: number
  cx: number
  cy: number
  region: string
  puma: string
  pumaName: string
  blocks: number
  homes: number
  jobs: number
  carOwnA: number
  carOwnB: number
  realCarOwn: number
  transitA: number
  transitB: number
  railA: number
  walkBikeA: number
  rent: number
  realRentRm: number
  freightAccess?: number
  airportAccess?: number
}

export interface NycCompareData {
  meta: {
    engineVersion?: string
    windLabel?: string
    zones: number
    blocks: number
    pumas: number
    pop: number
    homes: number
    jobs: number
    peoplePerHome: number
  }
  realAcs: {
    pumas: number
    occupiedHomes: number
    residents: number
    peoplePerUnit: number
    carOwnMetroPct: number
    carOwnNyc5Pct: number
    carOwnManhattanPct: number
    meanCommuteMin: number
    dailyKmTotNts?: number
    medianCommuteMin: number
    modes: Record<string, { sharePct: number; meanMin: number; medMin: number; dailyKm?: number; nyc5SharePct: number; manhSharePct: number }>
  }
  modelStrict: NycModelSummary
  modelTimetable: NycModelSummary
  blocks: [number, number, number, number?][]
  highways: number[][]
  arterials?: number[][]
  arterialRoads?: number[][]
  quadCells?: [number, number, number][]
  railLines: number[][]
  gateways?: FreightGatewayPoint[]
  zones: NycZoneRecord[]
}

export type MapLayer =
  | 'traffic_vc'
  | 'i405_diff'
  | 'commute_origins'
  | 'commute_dests'
  | 'rent_pred'
  | 'rent_real'
  | 'rent_residual'
  | 'rent_nocoast'
  | 'cf_core_diff'
  | 'cf_fringe_diff'
  | 'shop_time'
  | 'shop_footfall'
  | 'dev_rlv'
  | 'mm_car_own'
  | 'mm_car_real'
  | 'mm_car_resid'
  | 'mm_transit'
  | 'mm_rail'
  | 'mm_walkbike'
  | 'freight_access'
  | 'nuisance'
  | 'desirability'
  | 'gr_nuisance'
  | 'gr_desirability'
  | 'gr_homes'
  | 'gr_jobs'
  | 'gr_rent'
  | 'gr_car_own'

export type MainTab = 'overview' | 'transport' | 'housing' | 'developers' | 'multimode' | 'growth' | 'compare'
