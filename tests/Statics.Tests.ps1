# Runs the initialiser of every type in the engine. A table with the same key twice, or a value that is used before it is set, is found here and not when somebody opens a page
param([string]$Work = (Join-Path $env:TEMP 'dm-statics'))
. "$PSScriptRoot\Own.ps1" -OwnEmpty
$ErrorActionPreference = 'Stop'; $here = Split-Path -Parent $PSScriptRoot; if (Test-Path -LiteralPath $Work) { Remove-Item -LiteralPath $Work -Recurse -Force }; [void](New-Item -ItemType Directory "$Work\app" -Force)
. "$here\DICOM-Migrator.ps1" -Test -DataDir "$Work\app"; $bad = 0; $n = 0
foreach ($t in [Dm.Rec].Assembly.GetTypes()) {
    if ($t.ContainsGenericParameters -or -not $t.TypeInitializer) { continue }; $n++
    try { [Runtime.CompilerServices.RuntimeHelpers]::RunClassConstructor($t.TypeHandle) } catch { $e = $_.Exception.GetBaseException(); $bad++; Write-Host "FAIL $($t.FullName): $($e.GetType().Name) $($e.Message) $("$($e.StackTrace)".Split("`n")[-1].Trim())" }
}
if ($n -lt 50) { $bad++; Write-Host "FAIL only $n types have an initialiser" }
$script:quit = $true; $win.Close(); if ($state) { $state.Dispose() }; $book.Wait(1000); Unlock-Data; Write-Host "$n types, $($n - $bad) good, $bad bad (PowerShell $($PSVersionTable.PSVersion))"; if ($bad) { exit 1 }; exit 0
