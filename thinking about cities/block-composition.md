# Zoning, street patterns and developer decisions

**Design direction · 15 December 2026**
The current game is a metropolitan map editor. This note describes the intended gameplay for the replacement simulation. The examples illustrate decisions we want the game to support. The numbers, preset names and economic rules remain open.

## The player's role

Imagine extending a railway through three neighbourhoods and allowing apartments around every new station. A developer builds flats on vacant land at the first stop. At the second, the existing workshops earn enough to make redevelopment unattractive. At the third, there are few prospective tenants. All three stations have the same zoning.

The player should be able to understand those outcomes and decide what to do next. That is central to the [game's aim](../game%20goals.md) of exploring housing costs, prosperity, decline and transport over two centuries of city building.

| Decision | Who makes it |
|---|---|
| Which uses are legal, how dense new development may be and where regional infrastructure goes | The player as metropolitan planner |
| What to build, where, how much and when to wait | Developers |
| Where to live, how much space to occupy and when to form a household | Households and individuals |
| Where to operate, how much space to take and whom to employ | Businesses |

## Four things a block needs to remember

| Layer | What it describes | How it changes |
|---|---|---|
| Zoning policy | Permitted uses and development limits | The player rezones land |
| Street pattern | Local connections, land devoted to streets and access to the wider network | Initial subdivision or a deliberate retrofit |
| Building stock | Existing dwellings and business space, including vacant buildings | Construction, conversion or demolition |
| Occupancy | Residents, households, businesses and jobs using that stock | People and businesses move, grow, contract or leave |

Keep these layers separate. **Rezoning changes what can happen next.** Existing buildings and occupants remain in place, even when a new limit is below the current density. Show that condition to the player. Demolition is a separate event.

A neighbourhood rezoned in 1950 may still contain housing built in 1890. Over the 1860–2060 game, the physical legacy of earlier decisions should be visible in both redevelopment costs and the choices available to later generations.

## Give the player familiar zoning choices

Let the player choose a recognisable zoning preset and, where useful, a compatible intensity level. They should be able to paint a whole corridor, preview the change in permitted capacity and inspect individual blocks without drawing lots or local streets. Changing a preset should affect existing blocks only when the player explicitly applies it.

| Possible preset | What it permits |
|---|---|
| Detached residential | Detached houses |
| General residential | Detached houses, townhouses and small apartment buildings |
| Urban residential | Apartments, neighbourhood shops and local services |
| Mixed use | Housing, shops, offices and compatible services |
| Metropolitan centre | A broad range of uses at high intensity |
| Commercial district | Retail, hospitality and services |
| Business district | Offices and compatible commercial activities |
| Light industrial | Workshops, warehouses and compatible businesses |
| Heavy industrial | Manufacturing and activities that need separation from sensitive neighbours |

**Presets define permissions. Neither players nor presets assign percentages to uses.** A mixed-use block could become a shopping street, an office cluster or a mostly residential neighbourhood. Local demand, costs and the existing buildings determine the mix. An industrial district can protect space for workshops by excluding competing uses without guaranteeing that anyone will build a workshop.

### Density limits

Express residential limits in **dwellings per hectare**. A dwelling is a physical unit. Its occupancy can change without construction. For offices, retail and industry, limits on floor space or building form may be more useful. The exact controls should follow from the development choices they influence.

Suppose a developer would prefer to build 30 dwellings per hectare on a particular site.

| Rule for new construction | Possible response |
|---|---|
| Maximum 15 dwellings/ha | Build 15 if the project still pays, or wait |
| Maximum 50 dwellings/ha | Build about 30 |
| Maximum 200 dwellings/ha | Still build about 30 |
| Minimum 60 dwellings/ha | Wait if no project at that density or above is viable |

Apply a minimum to the land being developed for that use. A developer can build on a small part of a block and leave the rest vacant. A minimum around a station can therefore delay construction. An increase in the maximum can also have little effect if the previous ceiling was already above what developers wanted to build.

## How developers should think

The guiding question is **whether changing the use of this land is worthwhile now**. Give developers the option to build, expand, convert, replace an existing building or leave things alone. We can represent these choices statistically across a block without simulating individual firms or plots.

### What would people pay for here?

Developers estimate demand for each permitted use. What can prospective occupants afford? How much suitable space already stands empty? Which amenities are within reach, and which amenities could the neighbourhood support?

A new station might make nearby homes more appealing. More residents could then support a grocer. A second grocer would face a different opportunity once the first had opened. The same change can affect several markets without guaranteeing a project in any of them.

### How much is the site worth to this project?

Think of land value from both sides of a transaction. What could a developer afford to pay for the site after allowing for construction costs and a worthwhile return? What would the owner give up by selling or redeveloping it?

On a vacant site, a modest project might be enough. Replacing occupied buildings also means giving up their current income and paying for acquisition, clearance or conversion. A valuable location can support ambitious proposals while its existing uses make redevelopment difficult.

This distinction matters for the eventual model. If we simply make high land prices trigger high density, we lose the possibility that **the prospect of profitable development is itself what makes land valuable**.

### What kind of project makes sense?

Start with a few plausible alternatives for each use. Each should have its own tradeoff between the amount of space, what occupants value and what it costs to provide.

| Use | Example decision |
|---|---|
| Residential | More compact flats or fewer larger homes? Would the extra homes in a taller building cover the extra construction cost? |
| Commercial | Would local spending and passing customers sustain a larger shop, given nearby competitors? |
| Office | Would firms pay enough for central access to justify more floors, or prefer cheaper space elsewhere? |
| Industrial | Is it worth using expensive land more intensively, or does the business need a broad site with loading space and freight access? |

For housing, distinguish **the cost of a dwelling to a household** from **the cost of constructing a square metre**. Smaller flats may be easier for households to afford even if they cost more per square metre to build. A developer could prefer many small flats, fewer large ones or no project at all.

Let developers compare permitted alternatives with keeping the site as it is. A project starts only when its expected return makes the change worthwhile. The most attractive project may leave some legal capacity unused.

### Let the mix emerge over time

A standard 768 m square covers about 59 hectares. Giving that entire area to whichever use looks most profitable on one turn would create implausibly uniform districts. Allow incremental development. As new space becomes available, later projects should face the remaining demand and competition from what has already been built.

One block might eventually contain the following aggregate inventory.

| Use | Land area | Constructed floor area |
|---|---:|---:|
| Detached housing | 18 ha | 75,000 m² |
| Apartments | 9 ha | 180,000 m² |
| Commercial | 4 ha | 28,000 m² |
| Offices | 2 ha | 35,000 m² |
| Internal streets and infrastructure | 10 ha | — |
| Undeveloped land | 16 ha | — |

These quantities describe an outcome. No one had to prescribe the shares or locate every building. Each use draws on the same limited supply of land. Count the space occupied by internal streets once.

## Housing pressure and living conditions

Two neighbourhoods can have identical zoning and housing stock yet accommodate very different populations.

| Measure | Neighbourhood A | Neighbourhood B |
|---|---:|---:|
| Permitted dwellings | 1,000 | 1,000 |
| Constructed dwellings | 800 | 800 |
| Occupied dwellings | 720 | 796 |
| Residents per occupied dwelling | 2.2 | 3.4 |
| Residents, approximately | 1,584 | 2,706 |

When housing becomes expensive relative to income, young adults may delay leaving home, households may share accommodation, families may accept less space or move farther from work, and prospective residents may decide against moving to the city.

Higher prices should leave room for all these responses. Automatically adding occupants whenever prices rise would reward housing shortages with population growth. Track **residential floor space per person** alongside affordability and access to work so the player can see the consequences. A larger household alone tells us little about crowding.

## Street patterns for the first traffic model

Use **six internal street patterns** for the LA prototype. Choose the pattern independently of zoning, building density and terrain. A low-rise neighbourhood and an office district can share a grid. Keep the existing map tools for surface roads, highways, ramps, junctions and other regional infrastructure.

The distinction that matters for traffic is **where a trip can enter or leave a block and whether it can cross the block on the way somewhere else**. These are working hypotheses to check against LA streets. The existing 17 drawings describe development types and cannot establish the actual connections at each location.

| Pattern | Internal streets | Traffic behaviour to test |
|---|---|---|
| Compact grid | Short blocks and frequent crossings in both directions | Many approaches distribute local trips. Several streets can carry through traffic. |
| Rectangular grid | Long parallel streets with less frequent cross streets | Travel is more direct along one axis. Rotating the grid changes which approaches carry traffic. |
| Large grid | Widely spaced streets that continue across the block | Fewer access points concentrate trips, but direct crossings remain possible in both directions. |
| Interrupted grid | Some streets continue, others end at T-junctions or jogs | Several edges can serve local destinations while only a few routes cross the block. |
| Loops and cul-de-sacs | Branches and loops feed a small number of collectors | Local trips funnel towards a few exits. Most branches offer no shortcut to another side. |
| Superblock | A large site such as a mall or campus has dedicated entrances and internal drives | Several entrances may serve the same destination without providing a public route between them. |

**Treat slope separately.** Use loops and cul-de-sacs as the initial approximation for disconnected hillside streets. A hillside with a connected grid can keep that grid. Later, steep terrain may reduce the fraction of land available for development. Leave the threshold and size of that reduction open. Slope alone should neither close a road nor apply a second penalty for poor connectivity.

Land with no internal streets is a separate state. An empty site can already have streets. If walking and cycling are modelled later, a block could allow paths across it while restricting motor traffic.

### How street patterns feed the circulation grid

Use the [offset four-face circulation grid](surface-flow.md) for the first surface traffic model. Each circulation cell is centred on a boulevard intersection. Each development block contributes a quarter to each of four neighbouring circulation cells. A face spans the full width of a circulation cell and combines the boulevard with the local streets on either side.

Keep local access separate from through movement. Consider a shopping centre with a west entrance and an east entrance. A shopper can arrive from either side. A driver heading to the next neighbourhood may have to go around. Change just the street pattern to a connected grid and check that a through route becomes available. The surrounding roads, residents and jobs should stay the same.

The [editor road graph](../src/Model/RoadGraph.cs) still uses parcel side midpoints for map preparation and connectivity checks. The experiment leaves that code alone. Use differences in actual access, crossing opportunities and travel time to distinguish layouts as evidence becomes available.

Changing the zoning of a developed neighbourhood can be quick. Opening a street through existing homes may require land acquisition, demolition and public expenditure. A network chosen in 1920 could still constrain transport policy in 2000.

### What the test map should show

**Prioritise quick inspection and comparison. Defer visual polish.** At metropolitan scale, the tester should be able to locate the different layouts and see where traffic concentrates. At block scale, selecting a block should reveal its pattern, orientation, usable entrances and permitted crossings. Distinguish observed connections from assumptions. Keep the same legend and scale when comparing two runs so a change in colour means a change in traffic.

## Make inaction understandable

When a player builds a station and waits fifteen years for apartments, the game should help them distinguish weak demand, a binding rule and expensive redevelopment. An illustrative block inspection might show the following.

| Indicator | Example |
|---|---|
| Housing demand | High |
| Permitted residential density | 80 dwellings/ha |
| Existing residential density | 24 dwellings/ha |
| Preferred density on a vacant site here | About 65 dwellings/ha |
| Undeveloped land | None |
| Main obstacle | Buying and clearing the existing buildings would cost more than the new project could support |

The useful conclusion for the player is that raising the limit again is unlikely to help. Estimates should be labelled as such, especially where demand or costs can change.

## What to explore first

Keep the first experiment small enough to run on the full Los Angeles map. The local LA 2019 source counts show that 6,246 of 12,726 placed blocks contain both over 100 homes and over 100 primary jobs. Even among the 3,724 blocks using the same Local Mix drawing, the middle 80% span roughly 151–693 homes and 49–333 jobs. These are imported estimates of activity. They do not establish zoning, permitted capacity or vacant business space.

1. Compare a few development choices on vacant land, on an occupied site and in a weak market. Check that the same zoning can produce different decisions, including waiting.
2. Try an undoable, in-place zoning change that preserves buildings, occupants, imported counts and road connections. Replacing a block with a different stamp currently removes its source counts.
3. Allow the same additional housing capacity near employment centres and on the fringe. Compare access, the amount that actually gets built, living conditions and the time needed to update the full map.

**Leave the detailed economics open.** We can later explore labour costs, transport of materials, financing and other changes in development costs. For now, the important test is whether the basic choices create credible differences between places and whether the player can understand and influence those differences.
