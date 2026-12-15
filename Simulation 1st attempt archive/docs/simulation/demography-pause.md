# Temporary demographic pause

Introduced in version 1.7.0 for the Los Angeles 2019 investigation. The default applies to **Preview turn** and **Next turn** on every map. The source of truth is `TurnSnapshot.PauseDemography` in [BlockStock.cs](../../src/Model/BlockStock.cs).

## Why

Observe how the existing population responds to rents, housing supply, jobs, shopping and commuting. For example, an increase in occupied dwellings can result from people leaving shared accommodation. Pausing arrivals, births, deaths and aging removes four competing explanations for changes between turns.

## What to expect

- The calendar advances two years. Annual age and sex bins stay fixed until people move or leave. Ages alone no longer create new workers or retirees. Calendar-dependent economic and household assumptions can still change.
- Outside households and their workers cannot enter through vacancies, new jobs or homes released by local movers. Vacant units can remain empty. A completely empty city cannot seed itself through immigration during the pause.
- Local moves, rent-responsive household formation, construction, business decisions, hiring, shopping feedback and transport continue. So do departures of workers with proven access failures, accompanying children and retirees with persistent unmet needs.
- For an unedited city, closing residents equal opening residents minus worker and child departures minus retiree departures. Local transfers cancel citywide. Direct player edits can still change stocks.
- Existing saves require no migration. Each new developing turn records `Parameters.DemographyPaused`. Older reports without the flag keep their original interpretation. Check the recorded flag when comparing runs, since the numerical parameter digest alone does not distinguish this switch.

## How it works

1. [TurnSnapshot.ProjectAges](../../src/Model/BlockStock.cs) copies the opening age shares into a profile dated at the close using `AtYear`. It skips the two annual projections and leaves vital events at zero. The normal workforce age cap and parking calculations still run.
2. [EmploymentFeedback](../../src/Model/EmploymentFeedback.cs) carries the snapshot choice into development. [DevelopmentPlan.Project](../../src/Model/DevelopmentPlan.cs) sets the outside participation rate and admission budget to zero. This skips both outside passes and vacancy-chain refills, including misleading entry-barrier diagnostics. Local labour allocation still runs.
3. [Retirement](../../src/Model/Retirement.cs) and the age blend treat all residents already aged 65 or older as existing retirees. With normal aging the threshold at close is 67, because ages 65 and 66 would be new retirees. The two-turn waiting rule still applies.
4. [SimulationRecord](../../src/Model/SimulationRecord.cs) retains the choice in turn history. The separate historical `freezeNaturalChange` control changes several economic systems and must remain separate from this switch.

## Restore normal mechanics

1. Save any pending work you wish to keep, then close the game. Change the single line in [TurnSnapshot](../../src/Model/BlockStock.cs) from `internal const bool PauseDemography = true;` to `internal const bool PauseDemography = false;`.
2. From the repository root, rebuild with the .NET SDK and run the checks below. Restart the game using the project's Godot 4.7.2 .NET installation. This clears any cached preview.
3. Preview a turn. A new report should have `DemographyPaused` false (omitted in JSON). The next two calendar years use normal birth, death and aging schedules. Immigration resumes where housing and employment permit it. There is no catch-up for skipped years. To replay those years with normal demographics, return to a checkpoint from before the pause.
4. Update the status notes in the repository README and simulation handbook when changing the default. Keep the explicit paused and enabled tests.

## Verification

Run in PowerShell from the repository root.

```powershell
& "C:\Program Files\dotnet\dotnet.exe" build Megablock.csproj --nologo -v q
& "C:\Program Files\dotnet\dotnet.exe" test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~TurnHistoryTests.Paused|FullyQualifiedName~TurnHistoryTests.ParameterHistory|FullyQualifiedName~TurnHistoryTests.DevelopingSharingHistory|FullyQualifiedName~GrowthTests.Turns|FullyQualifiedName~DecisionStudy.DefaultTurn|FullyQualifiedName~VitalTests.|FullyQualifiedName~TrafficRegistryTests"
```

[GP-154](../traffic/validation/scenarios.json) covers two paused turns, saved profiles, rewind, resumption, admission controls and existing retirees. Both settings use the live developing fractional spillback method with adaptive routes and shopping feedback. The override used by tests changes only the demographic pause.
