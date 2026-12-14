# What a successful city simulation should explain

People and businesses benefit from proximity to jobs, customers and services. Competition for homes, workplace rents and congestion can consume those gains. The player changes the balance by choosing where to allow development and which places to connect.

**A useful intervention should change the opportunities residents can actually use.** Examine who benefits, who loses and how long it takes. There is no implemented single welfare score or agreed exchange rate between all outcomes.

## How to judge a result

| Priority | Ask | Evidence and response |
| --- | --- | --- |
| Correctness | Can this outcome occur under the implemented rules? | Check legal paths, worker and service limits, stock balances and rewind. Treat a violation as a defect. |
| Gameplay | Did the player's choice cause a plausible response? | Compare matched cities. Measure affected districts, access before competition, realised employment, unmet needs and development. Explain side effects. |
| Realism | Does the scale look plausible? | Review commute distribution, occupancy, rents and migration together. Establish coverage and relevant population before comparing with external data. |
| Numerical reliability and cost | Would a different solve change the player's conclusion? | Check stability, final travel review, unresolved demand, runtime and allocation. Measure decision changes before buying more precision. |

## Guard against misleading improvements

| An attractive number | What could cause it | Companion evidence |
| --- | --- | --- |
| Lower mean commute | Remote workers lost their jobs or left | Matched workers, unmatched workers, departures and jobs within budget |
| Lower road pressure | A district became disconnected | Reachable opportunities, unmet shopping and blocked demand |
| More openings | Relocations counted at the destination | Closures at origins, net active jobs and next-turn hiring |
| Fewer unaffordable households | More relatives sharing, or poorer residents leaving | Potential households, occupancy, exits and housing limits by income |
| Higher rent per m² of land | More occupied floor space | Occupancy, density, rent per dwelling and affordability |
| Fewer retiree exits | More people waiting or unassessed | Waiting stock, deferred moves and access to staffed shops |

The mean commute review band is **40–75 minutes**. The below-budget share is measured strictly below 90 minutes. Eligibility includes exactly 90 minutes. A 2.5–3.5 household size review uses residents per occupied dwelling. None of these review ranges instruct the city to change rents, add trips or create households.

Before adding a mechanism, write down the player decision, predicted effect, simplest explanation, controlled comparison and an existing behaviour that could regress. Put enforceable checks in the [existing registry](../traffic/validation/scenarios.json).
