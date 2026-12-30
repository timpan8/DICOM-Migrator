# No two tests may have the same port or folder, whoever starts them. First the test files are read: each one must go through Own.ps1. Then many processes ask for the same port and folder at once
param([string]$Work = (Join-Path $env:TEMP 'dm-own'), [int]$Port = 24900)
. "$PSScriptRoot\Own.ps1" -OwnEmpty
$ErrorActionPreference = 'Stop'; $good = 0; $bad = 0; $kids = @(); [void][IO.Directory]::CreateDirectory($Work)
function Is($Name, $Got, $Want) { if ("$Got" -ceq "$Want") { $script:good++ } else { $script:bad++; Write-Host "FAIL $Name`: got '$Got', want '$Want'" -ForegroundColor Red } }

# ---- the files
# These get their port and folder from the one who starts them, or are tools where the user chooses
$free = @{ 'Own.ps1' = 'the protection itself'; 'Own.Tests.ps1' = 'has the forbidden words in its rules'; 'Team.Child.ps1' = 'gets all from Team.Tests'; 'Team.Run.ps1' = 'a tool'; 'Start-TestServer.ps1' = 'a tool'; 'New-SqlTestFolder.ps1' = 'a tool' }
function Get-Fault([string]$Text) {
    $lines = @($Text -split "`r?`n" | ForEach-Object { if ($_ -match '^\s*#') { '' } else { $_ } })
    $p = -1; for ($i = 0; $i -lt [Math]::Min(30, $lines.Count); $i++) { if ($lines[$i] -match '^\s*param\(') { $p = $i; break } }
    $body = ($lines | Select-Object -Skip ($p + 1)) -join "`n"; $all = $lines -join "`n"
    if ($all -match '(127\.0\.0\.1|localhost)[''"]?\s*,\s*\d{4,5}\b' -or $all -match '(Dm\.\w*(Pacs|Web)|TcpListener|HttpListener)\b[^;\n]{0,60}?[\s(,]\d{4,5}\b') { return "a port that is written as a number: $($Matches[0])" }
    if ($all -match '\bsubst\b' -and $all -notmatch '\bGet-OwnDrive\b') { return 'takes a drive letter without Get-OwnDrive' }
    $uses = [regex]::Match($body, '\$Port\b|\$RelayPort\b|\$Work\b|TcpListener|HttpListener|Dm\.\w*(Pacs|Web)\b|SqlRelay|\$env:TEMP|GetTempPath', 'IgnoreCase')
    if (-not $uses.Success -and -not ($p -ge 0 -and $lines[$p] -match '\$(Work|Port)\b')) { return '' }
    $own = [regex]::Match($body, '(?m)(^|;)\s*\. "\$PSScriptRoot\\Own\.ps1"([^;\n]*)'); if (-not $own.Success) { return 'uses a port or a folder without Own.ps1' }
    $before = $body.Substring(0, $own.Index) -replace '(?m)(^|;)\s*\$(Work|Port) = [^;\n]*', ''; if ($before -match '\$Port\b|\$RelayPort\b|\$Work\b|Listener|Dm\.\w*(Pacs|Web)\b') { return "uses $($Matches[0]) before Own.ps1" }
    if ($body -match '\$PSCommandPath' -and $own.Groups[2].Value -notmatch '-OwnChild:') { return 'starts itself again, but does not tell Own.ps1 when it is the child (-OwnChild)' }
    ''
}
# The rules find what they shall find
Is 'rule: no Own' (Get-Fault "param([int]`$Port = 1)`n`$p = New-Object Dm.TestPacs `$Port") 'uses a port or a folder without Own.ps1'
Is 'rule: a listener without a parameter' (Get-Fault "`$l = New-Object Net.Sockets.TcpListener(`$a, `$b)") 'uses a port or a folder without Own.ps1'
Is 'rule: too late' (Get-Fault "param([int]`$Port = 1)`n`$x = `$Port`n. `"`$PSScriptRoot\Own.ps1`"") 'uses $Port before Own.ps1'
Is 'rule: only in a comment' (Get-Fault "param([int]`$Port = 1)`n# . `"`$PSScriptRoot\Own.ps1`"") 'uses a port or a folder without Own.ps1'
Is 'rule: a number' ((Get-Fault "[Dm.Pacs]::Test('127.0.0.1', 21999, 1)") -like 'a port that is written as a number*') True
Is 'rule: a child' ((Get-Fault "param([int]`$Port = 1)`n. `"`$PSScriptRoot\Own.ps1`"`n& `$exe -File `$PSCommandPath") -like 'starts itself again*') True
Is 'rule: a drive letter' (Get-Fault "subst `"Q:`" `$d") 'takes a drive letter without Get-OwnDrive'
Is 'rule: right' (Get-Fault "param([int]`$Port = 1)`n. `"`$PSScriptRoot\Own.ps1`"`n`$p = New-Object Dm.TestPacs `$Port") ''
$n = 0; foreach ($f in [IO.Directory]::GetFiles($PSScriptRoot, '*.ps1') | Sort-Object) {
    $name = [IO.Path]::GetFileName($f); if ($free.ContainsKey($name)) { continue }; $t = [IO.File]::ReadAllText($f)
    if ($name -notlike '*.Tests.ps1' -and $t -notmatch '(?m)^\s*param\([^\n]*\$(Work|Port)\b') { continue }   # read in by a test that has been through Own.ps1
    $n++; Is $name (Get-Fault $t) ''
}
Is 'the files are found' ($n -ge 55) True

# ---- which folders may be emptied. Only asked: nothing is emptied here
$root = Split-Path -Parent $PSScriptRoot
foreach ($x in $root, $PSScriptRoot, "$root\src", (Split-Path -Parent $root), 'C:\', $env:USERPROFILE, $env:SystemRoot, [IO.Path]::GetTempPath()) { Is "may not be emptied: $x" (Test-OwnFolder $x) False }
foreach ($x in "$root\work-1", $Work, "$([IO.Path]::GetTempPath())dm-x") { Is "may be emptied: $x" (Test-OwnFolder $x) True }

# ---- the race
$kid = @'
param([string]$Work, [int]$Port, [int]$RelayPort, [string]$Say, [switch]$Kid)
trap { [IO.File]::WriteAllText("$Say.err", "$_"); exit 1 }
. "@OWN@" -OwnEmpty -OwnChild:$Kid 6>$null
$d = if ($Kid -or $Say -notmatch 'say[01]$') { '' } else { Get-OwnDrive }
if (-not $Kid) { [void][IO.Directory]::CreateDirectory($Work); $l = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), $Port; $l.Start() }
[IO.File]::WriteAllText("$Say.new", "$Port|$RelayPort|$Work|$d"); for ($i = 1; ; $i++) { try { [IO.File]::Move("$Say.new", $Say); break } catch { if ($i -ge 50) { throw }; Start-Sleep -Milliseconds 100 } }   # something that looks at new files can have it open for a moment
if (-not $Kid) { while (-not [IO.File]::Exists("$Say.end") -and (Get-Process -Id @PID@ -ErrorAction SilentlyContinue)) { Start-Sleep -Milliseconds 200 } }
'@.Replace('@OWN@', "$PSScriptRoot\Own.ps1").Replace('@PID@', "$PID")
$file = "$Work\kid.ps1"; [IO.File]::WriteAllText($file, $kid); $shells = @("$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"); $s7 = @(Get-Command pwsh.exe -ErrorAction SilentlyContinue)[0]; if ($s7) { $shells += $s7.Source } else { Write-Host 'PowerShell 7 is not on this computer: only 5.1 is in the race' }
$script:nr = 0
function Start-Kid([int]$P, [int]$R, [string]$W, [string]$More = '') { $say = "$Work\say$($script:nr)"; $i = New-Object Diagnostics.ProcessStartInfo $shells[$script:nr % $shells.Count], "-NoProfile -ExecutionPolicy Bypass -File `"$file`" -Work `"$W`" -Port $P -RelayPort $R -Say `"$say`" $More"; $script:nr++; $i.UseShellExecute = $false; $i.CreateNoWindow = $true; if ($i.FileName -like '*WindowsPowerShell*') { $i.EnvironmentVariables.Remove('PSModulePath') }; $k = @{ p = [Diagnostics.Process]::Start($i); say = $say }; $script:kids += $k; $k }
function Read-Kid($k, [int]$Sec = 660) { $w = [Diagnostics.Stopwatch]::StartNew(); while (-not [IO.File]::Exists($k.say)) { if ($w.Elapsed.TotalSeconds -gt $Sec -or $k.p.HasExited) { Start-Sleep -Milliseconds 300; if ([IO.File]::Exists($k.say)) { break }; throw "A process of the race did not answer. Ended: $($k.p.HasExited). $(if ([IO.File]::Exists("$($k.say).err")) { [IO.File]::ReadAllText("$($k.say).err") })" }; Start-Sleep -Milliseconds 50 }; for ($i = 1; ; $i++) { try { $x = [IO.File]::ReadAllText($k.say); break } catch { if ($i -ge 50) { throw }; Start-Sleep -Milliseconds 100 } }; $x = $x.Split('|'); @{ port = [int]$x[0]; relay = [int]$x[1]; work = $x[2]; drive = $x[3] } }
try {
    $at = $Port + 100; $race = @(1..12 | ForEach-Object { Start-Kid ($at + 70) ($at + 210) "$Work\race" }); $got = @($race | ForEach-Object { Read-Kid $_ })
    # The two ports of one test may lie in the same hundred, but never in one that another test has
    $of = @{}; $twice = 0; for ($i = 0; $i -lt $got.Count; $i++) { foreach ($h in @([Math]::Floor($got[$i].port / 100), [Math]::Floor($got[$i].relay / 100)) | Select-Object -Unique) { if ($of.ContainsKey($h)) { $twice++ }; $of[$h] = $i } }
    Is 'twelve at once: nobody has the ports of another' $twice 0
    Is 'twelve at once: twelve folders' @($got | ForEach-Object { $_.work } | Sort-Object -Unique).Count 12; Is 'the place in the hundred is kept' @($got | Where-Object { $_.port % 100 -ne 70 -or $_.relay % 100 -ne 10 }).Count 0
    Is 'two of them: two drive letters' @($got | ForEach-Object { $_.drive } | Where-Object { $_ } | Sort-Object -Unique).Count 2
    # one that is killed leaves its port and folder to the next
    $k = $race[3]; for ($i = 1; $i -le 10; $i++) { $k.p.Kill(); $k.p.WaitForExit(); $k = Start-Kid $got[3].port $got[3].port $got[3].work; $x = Read-Kid $k; if ($x.port -eq $got[3].port) { break } }   # another test may take the port in the moment between, so it is tried again. A lock that stays is still there the tenth time
    Is 'free again after a kill' "$($x.port) $($x.work)" "$($got[3].port) $($got[3].work)"
    # a child of this test uses what this test has, also when it is started again. One that only says so does not
    foreach ($q in 1, 2) { $x = Read-Kid (Start-Kid $Port $Port "$Work\sub" '-Kid'); Is "a child keeps the port and folder $q" "$($x.port) $($x.work)" "$Port $Work\sub" }
    $x = Read-Kid (Start-Kid $got[5].port $got[5].port "$env:TEMP\dm-own-false" '-Kid'); Is 'a false child does not get the port of another' ($x.port -ne $got[5].port) True
    # a program that knows nothing about Own.ps1 listens in the middle of the hundred
    $l = $null; for ($q = $Port + 5033; -not $l; $q += 100) { try { $l = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback), $q; $l.Start(); $on = $q } catch { $l = $null } }
    $x = Read-Kid (Start-Kid ($on - 26) ($on - 26) "$Work\other"); Is 'a hundred where another program listens is not used' ([Math]::Floor($x.port / 100) -ne [Math]::Floor($on / 100)) True; $l.Stop()
    # a file that is still open in the folder, and is let go
    [void][IO.Directory]::CreateDirectory("$Work\busy"); $o = [IO.File]::Open("$Work\busy\x", 'Create', 'Write', 'None'); $k = Start-Kid $Port $Port "$Work\busy"; Start-Sleep -Milliseconds 1500; $o.Dispose(); Is 'a file that is let go: the same folder' (Read-Kid $k).work "$Work\busy"
} catch { $bad++; Write-Host "FAIL $_ $($_.ScriptStackTrace)" -ForegroundColor Red }
finally { foreach ($k in $kids) { [IO.File]::WriteAllText("$($k.say).end", '') }; foreach ($k in $kids) { if (-not $k.p.WaitForExit(15000)) { $k.p.Kill() } } }
Write-Host "$good passed, $bad failed (PowerShell $($PSVersionTable.PSVersion))"; if ($bad) { exit 1 }; exit 0
