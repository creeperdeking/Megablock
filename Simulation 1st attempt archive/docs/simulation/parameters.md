# Turn parameters · 1.9.0

See the [assumptions guide](assumptions.md) for units, confidence and evidence. Skill vectors run from unskilled to very high. Traffic defaults can be overridden by the city.

## Businesses

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| CustomerScale | 20000 | visits/day | Estimate | Rent pressure from accessible customers |
| LabourScale | 100000 | workers | Estimate | Rent pressure from accessible labour |
| LossCutRate | 0.5 | fraction | Rule | Withdrawal cap for repeated operating losses |
| OfficeOutput | 1.09 | multiplier | Estimate | Base office output relative to payroll |
| OfficeScale | 40000 | staff | Estimate | Rent pressure from nearby offices |
| ReferenceAsk | 0.15 | wages | Estimate | Reference daily job space rent |
| ReferenceRetailPay | 0.85 | wages | Estimate | Reference payroll per retail worker |

## Convergence

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| OverBudgetShare | 0.01 | fraction | Numerical | Maximum share of hires above the daily budget after repricing |
| PredictionError | 120 | s | Numerical | Exclusive upper bound on mean combined absolute leg error |

## Development

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| BuildRate | 0.2 | fraction | Estimate | Zoning release per turn |
| EntryRate | 0.04 | fraction | Estimate | Outside worker allowance per turn |
| MinimumEntrants | 100 | workers | Estimate | Minimum size of entry allowance |
| MoveRate | 0.1 | fraction | Estimate | Resident move allowance per turn |
| NormalVacancy | 0.1 | fraction | Estimate | Turnover allowance and rent pressure scale |

## Employment

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| Budget | 5400 | s | Rule | Inclusive expected work round trip per day |
| IndustryEarly | 56, 29, 11, 3, 1 | weights | Estimate | Early industry requirements |
| IndustryLate | 12, 32, 36, 16, 4 | weights | Estimate | Modern industry requirements |
| OfficeEarly | 12, 30, 36, 17, 5 | weights | Estimate | Early office requirements |
| OfficeLate | 2, 9, 29, 42, 18 | weights | Estimate | Modern office requirements |
| OtherEarly | 50, 30, 14, 5, 1 | weights | Estimate | Early miscellaneous requirements |
| OtherLate | 12, 24, 34, 22, 8 | weights | Estimate | Modern miscellaneous requirements |
| Pay | 0.65, 0.8, 1, 1.35, 1.9 | wages | Estimate | Base pay by required skill |
| RetailEarly | 58, 30, 10, 2, 0 | weights | Estimate | Early retail requirements |
| RetailLate | 27, 39, 25, 8, 1 | weights | Estimate | Modern retail requirements |
| ServicesEarly | 40, 26, 20, 10, 4 | weights | Estimate | Early service requirements |
| ServicesLate | 13, 20, 30, 25, 12 | weights | Estimate | Modern service requirements |
| WorkerEarly | 48, 32, 14, 5, 1 | weights | Estimate | Early worker skills |
| WorkerLate | 8, 19, 37, 26, 10 | weights | Estimate | Modern worker skills |

## Households

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| BasicGoods | 0.15 | wages | Estimate | Essential goods per person at reference prices |
| CapitalPerWorker | 0.005, 0.01, 0.025, 0.08, 0.42 | wages | Estimate | Nonlabour income by worker skill |
| CurrentWeight | 0.4 | fraction | Estimate | Current income in permanent income update |
| DailyTravel | 0.05 | wages | Estimate | Commute cost per attended job |
| HousingShare | 0.3 | fraction | Estimate | Permanent income ceiling before housing equity |
| NearbySeconds | 1200 | s | Estimate | First-pass relocation radius in round-trip time |
| NeighbourhoodSeconds | 600 | s | Estimate | Round-trip band for proximity to previous home |
| OwnerCredit | 0.18 | wages | Estimate | Portable housing allowance per owner household |
| OwnerShare | 0.58 | fraction | Proxy | LA-inspired owner share among retiree households |
| PensionBase | 0.04 | wages | Estimate | Initial pension |
| PensionIncrease | 0.42 | wages | Estimate | Increase in pension by modern era |
| Reference | 0.8 | wages | Estimate | Equivalised income reference |
| RetailBudgetSeconds | 1800 | s | Rule | Inclusive shopping round trip for retirees |
| RetiredCapital | 0.12 | wages | Estimate | Non-pension income per retiree |
| SupportBase | 0.02 | wages | Estimate | Initial income support |
| SupportIncrease | 0.1 | wages | Estimate | Increase in support by modern era |

## Housing

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| Adjustment | 0.35 | fraction | Estimate | Rent adjustment per commit |
| AnchorShare | 0.8 | fraction | Estimate | Citywide mean housing limit used in anchor |
| CompactArea | 40 | m² | Estimate | Compact area fallback |
| CompactBelow | 50 | m² | Rule | Upper boundary of compact dwellings |
| CompactReserve | 0.08 | wages | Estimate | Compact rent floor |
| ComparableWeight | 0.65 | fraction | Estimate | Maximum weight of outside bids |
| Dispersion | 0.045 | wages | Estimate | Work opportunity dispersion |
| FamilyArea | 100 | m² | Estimate | Family area fallback |
| FamilyFrom | 80 | m² | Rule | Lower boundary of family dwellings |
| FamilyReserve | 0.16 | wages | Estimate | Family rent floor |
| JobScale | 1000 | positions | Estimate | Workplace accessibility scale |
| MarginalShare | 0.2 | fraction | Estimate | Marginal slice of supply used in rent target |
| MaxChange | 0.5 | fraction | Estimate | Bound on sharing adjustment around age rates |
| MoveResistance | 0.15 | fraction | Estimate | Fitted households responding to an improvement |
| MovingMonths | 24 | months | Rule | Spread one month of destination rent over a turn |
| SharingAdjustment | 0.5 | fraction | Estimate | Step toward target sharing rate |
| SharingSensitivity | 1 | fraction | Estimate | Extra sharing response near the solo rent limit |
| ShopScale | 1000 | visits/day | Estimate | Shopping accessibility scale |
| ShoppingBenefit | 0.12 | wages | Estimate | Maximum local shopping premium per daily visit |
| SpaceWeight | 0.8 | fraction | Estimate | Relative value of additional living space |
| SplitMinimum | 30 | m² | Rule | Minimum living area after subdivision |
| StandardM2 | 65 | m² | Estimate | Reference area and standard fallback |
| StandardReserve | 0.12 | wages | Estimate | Standard rent floor |
| TimeShare | 0.35 | fraction | Rule | Value of commuting time relative to wages |
| WorkdaySeconds | 28800 | s | Rule | Convert daily pay to time value |

## Labour

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| BidSpreadSeconds | 300 | s | Numerical | Maximum daily commute spread within a pooled bid |
| ContractTarget | 64 | offers | Numerical | Gravity sample target per home and skill before reopening remaining vacancies |
| DistrictTarget | 1500 | districts | Numerical | Target workplace districts for pooled completion bids |
| FullResponseSeconds | 60 | s | Numerical | Full route and hiring response up to this directional delay error |
| MinimumResponse | 0.005 | fraction | Numerical | Minimum response to a shared delay shock |
| ReservationFloor | 0.85 | share | Rule | Lower end of uniform reservation pay up to the local skill wage |

## Markets

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| BasketSeconds | 14400 | s | Estimate | Shopping price conversion |
| BasketSpread | 0.03 | fraction | Estimate | Maximum basket price deviation |
| DistrictHalfLife | 300 | s | Estimate | Mean one-way retail spillover half-life |
| LegacyVisits | 20 | visits/day | Legacy | Fixed comparison capacity |
| OfficeHalfLife | 600 | s | Estimate | Mean one-way meeting half-life |
| OfficeScale | 10000 | staff | Estimate | Office concentration scale |
| PaySeconds | 28800 | s | Estimate | Wage premium conversion for job ranking |
| ProductivityElasticity | 0.083 | exponent | Estimate | Office output response |
| RetailScale | 10000 | visits/day | Estimate | Retail concentration scale |
| SustainableVisits | 1.5 | visits/day | Rule | Sales support per active retail position |
| VarietyElasticity | 0.25 | exponent | Estimate | Retail variety response |
| VisitsPerEmployee | 2 | visits/day | Rule | Staffed retail capacity |
| VisitsPerSquareMetre | 0.5 | visits/day/m² | Estimate | Retail floor limit |
| WageElasticity | 0.04 | exponent | Estimate | Office pay response |

## Parking

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| CirculationSeconds | 50 | s | Rule | Internal circulation per end |
| OverflowSpeed | 30 | km/h | Estimate | Extra driving for off-block parking |
| SearchExtra | 165 | s | Estimate | Additional search at full occupancy |
| SearchMinimum | 15 | s | Estimate | Search at zero occupancy |
| SearchPower | 4 | exponent | Estimate | Search response to occupancy |
| StallMeters | 5 | m | Rule | Curb length per parking space |
| WalkExtra | 275 | m | Estimate | Additional walk at full occupancy |
| WalkMinimum | 25 | m | Estimate | Walk at zero occupancy |
| WalkPower | 3 | exponent | Estimate | Walking response to occupancy |
| WalkingSpeed | 1.4 | m/s | Estimate | Walking between parking and destination |

## Population

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| ChildrenBase | 3.2 | children/family | Estimate | Early child count |
| ChildrenDecrease | 1.45 | children/family | Estimate | Decline by modern cohort |
| CoupleBase | 0.68 | fraction | Estimate | Early partnered adults outside families |
| CoupleDecrease | 0.24 | fraction | Estimate | Decline by modern cohort |
| EraDuration | 160 | years | Estimate | Duration to modern economic parameters |
| EraStart | 1860 | year | Estimate | Start of economic interpolation |
| Family18 | 0.66 | fraction | Proxy | Adults aged 18–24 seeking a family home |
| Family25 | 0.395 | fraction | Proxy | Adults aged 25–29 seeking a family home |
| Family30 | 0.224 | fraction | Proxy | Adults aged 30–34 seeking a family home |
| Family35 | 0.066 | fraction | Proxy | Adults aged 35–64 seeking a parental home |
| MaleBirthShare | 0.512 | fraction | Proxy | Male fraction of births in reference projection |
| OlderRelativeShare | 0.14 | fraction | Proxy | Older relatives before host limits |
| OtherKin | 0.25 | fraction | Estimate | Remaining single adults joining extended family |
| PairedGuests | 0.4 | fraction | Estimate | Working-age family guests sharing a host with another guest |
| RetiredPartnerShare | 0.55 | fraction | Estimate | Retirees in couples |
| Roommates18 | 0.7 | fraction | Estimate | Roommate candidates aged 18–24 |
| Roommates25 | 0.6 | fraction | Estimate | Roommate candidates aged 25–29 |
| Roommates30 | 0.45 | fraction | Estimate | Roommate candidates aged 30–34 |
| Roommates35 | 0.22 | fraction | Estimate | Roommate candidates aged 35–64 |
| SeparationBase | 0.04 | fraction | Estimate | Initial separated parent rate |
| SeparationIncrease | 0.19 | fraction | Estimate | Increase by modern era |
| SingleWeight25 | 0.8 | ratio | Estimate | Single weight relative to ages 18–24, ages 25–29 |
| SingleWeight30 | 0.6 | ratio | Estimate | Single weight relative to ages 18–24, ages 30–34 |
| SingleWeight35 | 0.3 | ratio | Estimate | Single weight relative to ages 18–24, ages 35–64 |
| TripleShare | 0.3 | fraction | Estimate | Roommate participants in groups of three |

## Review

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| BelowBudgetShare | 0.9 | fraction | Diagnostic | Review coverage strictly below work budget |
| MaximumCommute | 4500 | s | Diagnostic | Upper mean round-trip review bound |
| MaximumHousehold | 3.5 | people/home | Diagnostic | Upper occupancy review bound |
| MinimumCommute | 2400 | s | Diagnostic | Lower mean round-trip review bound |
| MinimumHousehold | 2.5 | people/home | Diagnostic | Lower occupancy review bound |

## Roads

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| Lanes | 3 | lanes/direction | Default | Highway through lanes before section overrides |
| LeftTurnLanes | 1 | lanes | Rule | Boulevard left turn |
| LostSecondsPerPhase | 4 | s | Estimate | Junction changeover |
| MaximumCycleSeconds | 150 | s | Rule | Upper signal cycle bound |
| MinimumCycleSeconds | 60 | s | Rule | Lower signal cycle bound |
| MinimumSpacingMeters | 800 | m | Rule | Minimum exit separation |
| OppositeTolerance | 0.6 | radians | Estimate | Pair opposing approaches |
| RampMeters | 250 | m | Estimate | Ramp length |
| RampSpeedKmh | 50 | km/h | Estimate | Ramp speed |
| SaturationFlowPerLane | 1800 | vehicles/h/lane | Estimate | Capacity before signal time |
| SpeedKmh | 110 | km/h | Rule | Free highway speed |
| ThroughLanes | 2 | lanes/direction | Default | Boulevard through lanes before perimeter edits |
| WebsterStartupSeconds | 5 | s | Estimate | Signal timing formula offset |

## Solver

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| Candidates | 8 | options | Numerical | Development shortlist and bounded retries |
| CostResidual | 30 | s | Numerical | Price and time consistency threshold |
| CoverageSpread | 0.02 | fraction | Numerical | Change in share strictly below budget |
| DelaySpread | 0.05 | fraction | Numerical | Relative delay spread |
| EmploymentSpread | 0.01 | fraction | Numerical | Relative city employment spread |
| FixedRounds | 3 | rounds | Numerical | Fixed-route comparison |
| FlowResidual | 0.01 | units | Numerical | Maximum residual in the relevant flow units |
| FractionalRounds | 14 | rounds | Numerical | Fixed-route fractional comparison |
| InitialWeight | 0.25 | fraction | Numerical | First fixed fractional update |
| IterationLimit | 48 | passes | Numerical | Capacity allocation limit |
| LocalEmployment | 0.03 | fraction | Numerical | Local employment rate spread |
| LocalValue | 0.05 | fraction | Numerical | Relative local land value spread |
| MaxSweeps | 384 | passes | Numerical | Spillback estimation limit |
| MeanSpread | 120 | s | Numerical | Mean commute spread |
| Minutes | 10 | min | Numerical | Service interval |
| NetworkRounds | 5 | rounds | Numerical | Adaptive and reservation methods |
| NetworkWeight | 0.25 | fraction | Numerical | Adaptive travel update |
| OrdinaryWeight | 0.5 | fraction | Numerical | Stable fractional or ordinary fixed update |
| PriceCeiling | 1800 | s | Numerical | Optional hiring penalty limit |
| PriceGain | 1200 | s | Numerical | Optional hiring penalty gain |
| ReservedWeight | 0.65 | fraction | Numerical | Reserved travel update after initial forecast |
| ServiceResidual | 1E-07 | vehicles | Numerical | Analytical service tolerance |
| ShareResidual | 0.01 | fraction | Numerical | Maximum assignment or route change in comparison methods |
| SlowWeight | 0.125 | fraction | Numerical | Unstable fixed fractional update |
| SpillbackLimit | 30 | rounds | Numerical | Fractional adaptive spillback |
| StableShare | 0.95 | fraction | Numerical | Minimum stable workers and dwellings |
| Sweeps | 192 | passes | Numerical | Delay estimation limit |
| TailSpread | 180 | s | Numerical | P90 commute spread |
| TieSeconds | 0.0001 | s | Numerical | Route tie tolerance |
| Tolerance | 0.0001 | flow units | Numerical | Capacity allocation tolerance |
| Waves | 3 | waves | Numerical | Reservation passes |
| Window | 5 | rounds | Numerical | Observations for macro stability |

## Traffic

| Parameter | Value | Unit | Class | Role |
| --- | ---: | --- | --- | --- |
| AccessSeconds | 45 | s | Default | Legacy block access time per end |
| BoulevardSpeedKmh | 50 | km/h | Default | Free boulevard speed and fallback |
| EmployedResidentPercent | 50 | % | Default | Workforce participation before age and local limits |
| IntrablockSeconds | 120 | s | Default | Legacy travel within one block |
| ShoppingCarModePercent | 70 | % | Default | Shoppers travelling by car |
| ShoppingOccupantsPerVehicle | 1.5 | people/car | Default | Shopping vehicle conversion |
| ShoppingReturnDelayHours | 1 | h | Default | Offset of shopping return curve |
| ShoppingVisitsPercent | 30 | % | Default | Visits per resident per weekday |
| TauShopSeconds | 480 | s | Default | Shopping attractiveness decay and fallback |
| TauWorkSeconds | 1200 | s | Default | Work attractiveness decay and fallback |
| WorkCarModePercent | 80 | % | Default | Commuters travelling by car |
| WorkOccupantsPerVehicle | 1.2 | people/car | Default | Work vehicle conversion |
| WorkplaceAttendancePercent | 80 | % | Default | Employed workers travelling on a weekday |
