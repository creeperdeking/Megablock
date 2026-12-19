$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$bench = Join-Path $root 'tools\network-bench'
$exe = Join-Path $bench 'bin\Release\net8.0\NetworkBench.exe'
$dll = [IO.Path]::ChangeExtension($exe, '.dll')
$project = Join-Path $bench 'NetworkBench.csproj'
$inputs = @(
    Get-Item -LiteralPath $project
    Get-ChildItem -LiteralPath $bench -Filter '*.cs' -File
    foreach ($folder in 'Sim', 'Model', 'Io') {
        Get-ChildItem -LiteralPath (Join-Path $root "src\$folder") -Recurse -Filter '*.cs' -File
    }
)
if (!(Test-Path -LiteralPath $exe) -or !(Test-Path -LiteralPath $dll) -or
    ($inputs.LastWriteTimeUtc -gt (Get-Item -LiteralPath $dll).LastWriteTimeUtc)) {
    & dotnet build $project -c Release --no-restore --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'NetworkBench build failed.' }
}

Push-Location $PSScriptRoot
$server = $null
try {
    $server = Start-Process -FilePath $exe -ArgumentList '--serve', '--port', '5177' -WorkingDirectory $root -WindowStyle Hidden -PassThru
    for ($i = 0; $i -lt 50; $i++) {
        if ($server.HasExited) { throw 'NetworkBench failed to start. Check port 5177.' }
        try {
            $health = Invoke-RestMethod 'http://127.0.0.1:5177/api/health' -TimeoutSec 1
            if ($health.engineVersion -eq '4C') { break }
        } catch { }
        Start-Sleep -Milliseconds 100
    }
    if ($i -eq 50 -or $server.HasExited) { throw 'NetworkBench did not become ready.' }
    & npm.cmd run dev -- --configLoader runner
    if ($LASTEXITCODE -ne 0) { throw 'Vite exited with an error.' }
} finally {
    if ($server -and !$server.HasExited) { Stop-Process -InputObject $server }
    Pop-Location
}
