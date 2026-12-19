# Megablock

The active project is a city editor. See [game goals](game%20goals.md) for the design intent.

Follow the [simulation design principles](thinking%20about%20cities/simulation-principles.md) when designing, implementing or evaluating a model. Start with the simplest testable rule that preserves the consequences of player decisions. The four design questions in that document apply across the simulation.

The first simulation was retired on 15 December 2026. Its methods, numerical assumptions, acceptance criteria and save format are historical.

The local branch `codex/simulation-first-attempt` at `b4251c1` contains the original implementation. The ignored folder `Simulation 1st attempt archive/` contains the studies and local results. Keep historical results labelled with the method that produced them.

Preserve manual save and discard behaviour. Editing, switching maps and quitting must not silently save changes.

## Prototype priorities

For now, prioritise a clear, convenient map for testing the simulation. Make it easy to see what is where, inspect the assumptions behind a result and compare the effects of a change. Prefer legible symbols, layers, legends and values with units. Defer decorative detail and visual polish until much later. See the [block and street design note](thinking%20about%20cities/block-composition.md#street-patterns-for-the-first-traffic-model) and the [infrastructure visual standard](thinking%20about%20cities/infrastructure-visual-standard.md) (shared by Godot and the Sim Explorer web app).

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

`Main` reads a user argument, `--capture`, followed by a PNG path. Arguments after `--` are user arguments. While that path is set, the window is forced to 1440×900 at (-3200, -3200). The game opens the metropolitan map and saves the root viewport after a few frames. The process then quits and does not write `city.json`.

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

The map uses the saved camera and layers. Views from the shelved block, road and zone editors open on the map with their saved layers.

## Panning and zooming

A performance problem while panning the map is also a zooming problem, and the reverse. When you investigate one, measure the other before you stop. Both move the camera, and both have to refresh anything whose position, width, or spacing is defined in screen pixels.
