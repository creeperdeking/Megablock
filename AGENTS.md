# Screenshots without opening a window

Use this to check a UI change. Do not launch the game on the desktop, and do not drive the user's screen.

Godot's `--headless` driver only has the dummy renderer, so it cannot draw the interface. The capture below still uses the Windows renderer, but the window is hidden, unfocusable, and parked off-screen. It never comes to the foreground.

## Build

Build with the .NET SDK. Do not use `godot --headless --build-solutions`.

```powershell
& "C:\Program Files\dotnet\dotnet.exe" build "c:\Users\alexi\MEGADocuments\Projets\Megablock\Megablock.csproj" --nologo -v q
```

The Godot binary is `C:\Program Files (x86)\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe`.

## Capture

`Main` reads a user argument, `--capture`, followed by a PNG path. Arguments after `--` are user arguments. While that path is set, the window is forced to 1440×900 at (-3200, -3200), the block editor tab is selected, and after a few frames the root viewport is saved. The process then quits and does not write `city.json`.

```powershell
$shot = Join-Path $env:TEMP "megablock-capture.png"
if (Test-Path $shot) { Remove-Item $shot -Force }
$godot = "C:\Program Files (x86)\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
$arg = "--path `"c:\Users\alexi\MEGADocuments\Projets\Megablock`" -w --resolution 1440x900 --position -3200,-3200 --audio-driver Dummy -- --capture `"$shot`""
$proc = Start-Process -FilePath $godot -ArgumentList $arg -PassThru -WindowStyle Hidden
if (-not $proc.WaitForExit(25000)) {
    Stop-Process -Id $proc.Id -Force
    throw "Capture timed out"
}
Get-Item $shot
```

`-w` asks for a normal window instead of the project's maximized mode. `--position -3200,-3200` places it off the desktop. `-WindowStyle Hidden` keeps the process from showing a taskbar window. `--audio-driver Dummy` stays silent.

The PNG is the result. Read that file to check the layout. A nonzero exit after the file exists can still be a finished capture, because the process is quitting. If the file is missing, the capture failed.

The current capture always opens the Block editor tab. To check the map, or another tab, change the tab selected in `Main._Process` before running it again.

## Panning and zooming

A performance problem while panning the map is also a zooming problem, and the reverse. When you investigate one, measure the other before you stop. Both move the camera, and both have to refresh anything whose position, width, or spacing is defined in screen pixels.

## Traffic simulation: design and acceptance policy

### Product objective
This is a strategic city-building game. The traffic model must produce believable aggregate travel times and congestion, credible bottlenecks, and credible consequences of player decisions. Prefer the simplest and fastest model that achieves this. Perfect reproduction of individual vehicle trajectories, turn queues, exact congestion episode timings, or historical solver output is not required. Performance and scalability are first-class design constraints. Do not sacrifice fundamental conservation or capacity rules for speed.

### Active engine and scope
Use the mixed multicommodity LTM as the sole active road propagation engine, with a nominal maximum step of 10 s, reduced for the shortest characteristic travel time and aligned to the 600 s reporting grid. Keep finer steps of the same implementation for testing. CTM is historical and archived in Git; do not restore it, add a CTM option, or require CTM parity. Do not implement strict FIFO, lane changes, explicit pocket geometry, agent simulation, or alternate physical engines without evidence of a material gameplay problem and an explicit design decision. Future infrastructure may require new node types and shared resource constraints; validate these as features, not as excuses to redesign propagation.

### Non-negotiable correctness
- Conserve fractional vehicles globally and by applicable destination/purpose/leg and activity ledger. Record numerical removals explicitly. Do not create trips from denied offers, rounding losses or scheduled return demand alone.
- Enforce actual road storage, sending, receiving and node service capacities and legal routing. No negative stocks or unphysical mass transfer beyond documented floating-point tolerance. Congestion and recovery propagate with physical travel and backward-wave delays. Preserve closed-road and closed-movement semantics.
- Freeze input/prior state, allocate once and commit simultaneously. A movement or lane group must not consume the same shared resource twice. Record actual grants, not repeated attempts, for admission and arrival accounting.
- Return journeys require actual activity arrival credits; do not manufacture return vehicles. Statistical origin attribution must be constrained and tested. Keep data and result semantics explicit.
- Use SI units in physics and explicit conversion at interfaces. Distinguish offered demand, admission, discharge, completed trips, occupancy, travel time and corrected external waiting. Never present unvalidated proxies as measured speed or real-world accuracy.

### Acceptance hierarchy
1. Hard physical, routing, accounting and analytical fixture checks must pass. Preserve deterministic same-configuration refactor regressions and physical invariants.
2. Gameplay: believable city-scale delays and congestion, identifiable demand/service/supply constraints, credible response to infrastructure or land-use interventions. Test bottlenecks, access competition and meaningful before/after changes. Congestion may move elsewhere; do not demand that every road improve.
3. Sensitivity: prefer stable aggregate outcomes under reasonable numerical settings. Use a finer LTM step as a diagnostic, not empirical truth. Assess local differences by their absolute size, affected demand and gameplay consequences; do not automatically reject a model for small absolute differences with large percentages. Investigate substantial, unexplained hotspot changes.
4. Performance: among candidates satisfying 1–3, choose the fastest and simplest. Profile representative workloads before optimizing. Prefer bounded indexed state, no routine heap allocation/sorting or repeated scans of traffic in transit; preserve measured behaviour during exact optimizations.

### Numerical targets and evidence
The gameplay validation registry specifies metrics, tolerance formulas, scenario-specific direction/range tests and performance targets. These are engineering targets, not professional calibration standards. Broad travel-time and delay calibration targets apply only when credible, comparable independent reference data exist. Mark unavailable empirical validation as not measured, never as passed. Do not substitute CTM or a finer step for real-world observations. Do not enforce old CTM comparison gates or attempt to match every individual link's inventory or exact queue duration. Do not silently relax hard tolerances, regenerate golden results or weaken a scenario after seeing its outcome; document and justify intentional changes.

### Workflow for every traffic feature
- Add or extend a deterministic gameplay scenario with a predeclared hypothesis, controlled baseline/intervention and measured metrics. Retain existing hard-physics tests. Separate fixed-routing physics tests from end-to-end rerouting/demand response tests.
- Test supported features now and register unavailable ones as NOT_IMPLEMENTED with a prerequisite and acceptance specification; no fake passing tests. When implementing a prerequisite, activate its scenarios in the same change.
- Run normal regressions and appropriate opt-in benchmarks; state revision, input hashes, actual step, run scope, repeats, timing boundaries, allocation and measurement limitations. Report pending/held/stranded stock and unserviceable demand; do not equate complete outbound simulation with full-day activity traffic.
- Prefer a bounded investigation with an explicit decision. Do not defer core gameplay features indefinitely to refine solver realism. Do not add a new model solely to resolve differences between numerical approximations.

### Strategic screening models (experimental)

Prefer the least computationally expensive traffic representation that produces credible aggregate delays, meaningful activity accessibility and actionable infrastructure constraints. The mixed multicommodity LTM remains the only production road engine. Static assignment, time-aligned free-flow profiles, independent point queues and the semi-dynamic point-queue loader are experiments. They are not a second production solver and they are not empirical ground truth.

- Distinguish unconstrained desired demand, capacity-constrained throughput and spatial congestion. An analytical virtual queue is not physical road occupancy. A predicted overload is not, by itself, a proven cause.
- Validate improvement decisions and the adverse effects on other traffic. Agreement between two congestion maps is not sufficient.
- Numerical conservation, legal connectivity, causal travel and arrival-backed returns are mandatory for an engine that claims to load journeys. A diagnostic that does not load journeys must say so. No statistical correction may create capacity, delete vehicles or credit an activity that has not arrived.
- A strategic model need not reproduce finite-storage spillback everywhere. The omission has to be explicit, measured in the validation library and reflected in the scope of the result. The LTM finite-storage invariants stay as they are.
- A fixed-input experiment is only a fixed-input experiment. Travel choice, infrastructure and signal-policy changes need their own controlled runs.
- Do not use the LTM as ground truth for empirical accuracy. Independent calibration remains GP-027 and is not measured.
- Keep these experiments deterministic and single-threaded, with immutable compiled inputs. Do not parallelize them in order to get a number.

Current next milestone: the LTM remains the production engine. Stage 6F.5A measured exogenous city loading and found full-scale point-queue loading performance limited (docs/traffic/stage6f5a-results.md). Full-day LTM results stay provisional while runtime, overnight carryover and statistical origin accuracy are open. Congestion-aware routing and highway infrastructure remain later work. See docs/traffic/validation/README.md and docs/traffic/validation/strategic/README.md.
