# Can the built-in database destroy the memory of the program? Such a fault ends the process, so each try is a process of its own, and how it ended is the result
param([int]$Seconds = 4, [int]$Seed = 1, [string[]]$Kinds = @('close', 'share', 'busy', 'full', 'torn', 'open', 'inside', 'keys', 'exit', 'follow'))
$ErrorActionPreference = 'Stop'; $Kinds = $Kinds -split ','; $Work = Join-Path ([IO.Path]::GetTempPath()) 'dm-heap'; . "$PSScriptRoot\Own.ps1" -OwnEmpty; $dir = $Work; $exe = (Get-Process -Id $PID).Path; $good = 0; $bad = 0
try {
    foreach ($k in $Kinds) {
        $i = New-Object Diagnostics.ProcessStartInfo $exe, "-NoProfile -ExecutionPolicy Bypass -File `"$PSScriptRoot\SqlHeap.ps1`" -Kind $k -Dir `"$dir\$k`" -Seconds $Seconds -Seed $Seed"; $i.UseShellExecute = $false; $i.CreateNoWindow = $true; $i.RedirectStandardOutput = $true; $i.RedirectStandardError = $true
        $p = [Diagnostics.Process]::Start($i); $e = $p.StandardError.ReadToEndAsync(); $o = $p.StandardOutput.ReadToEndAsync(); if (-not $p.WaitForExit(($Seconds + 180) * 1000)) { $p.Kill(); $p.WaitForExit() }
        if ($p.ExitCode -eq 0 -and $o.Result -match "(?m)^END $k ") { $good++; "ok   $k ($(($o.Result -split "`n")[0].Trim()))" } else { $bad++; "FAIL $k ended with 0x$('{0:X8}' -f $p.ExitCode)"; ("$($o.Result)$($e.Result)" -split "`n" | Where-Object { $_.Trim() } | Select-Object -First 5 | ForEach-Object { "  $($_.TrimEnd())" }) }
    }
} finally { try { [IO.Directory]::Delete($dir, $true) } catch { }; "$good right, $bad wrong. PowerShell $($PSVersionTable.PSVersion)" }
if ($bad) { exit 1 }; exit 0
