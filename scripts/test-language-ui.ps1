$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$smokeRoot = Join-Path $repoRoot ('artifacts/language-ui-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $smokeRoot -Force | Out-Null
$previousHome = $env:STARLIGHT_HOME
$previousCapture = $env:STARLIGHT_LANGUAGE_SMOKE_DIR
$dotnetExe = (Get-Command dotnet).Source
try {
    $env:STARLIGHT_HOME = Join-Path $smokeRoot 'home'
    $env:STARLIGHT_LANGUAGE_SMOKE_DIR = Join-Path $smokeRoot 'screens'
    $assembly = Join-Path $repoRoot 'src/Starlight.Desktop/bin/Release/net8.0-windows10.0.19041.0/Starlight.dll'
    $process = Start-Process -FilePath $dotnetExe -ArgumentList ('"' + $assembly + '"') -WorkingDirectory $repoRoot -WindowStyle Hidden -PassThru -RedirectStandardError (Join-Path $smokeRoot 'stderr.txt')
    if (-not $process.WaitForExit(45000)) { $process.Kill(); throw 'Language UI check timed out.' }
    if ($process.ExitCode -ne 0) { throw (Get-Content (Join-Path $smokeRoot 'stderr.txt') -Raw) }
    $result = Join-Path $smokeRoot 'screens/result.txt'
    if (-not (Test-Path -LiteralPath $result)) { throw 'Language UI check did not produce a result.' }
    Get-Content -LiteralPath $result
} finally {
    $env:STARLIGHT_HOME = $previousHome
    $env:STARLIGHT_LANGUAGE_SMOKE_DIR = $previousCapture
}
