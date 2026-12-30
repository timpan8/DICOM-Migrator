# Starts the program the way a user does, from folders with difficult names. No window is shown: a copy of the program writes a file instead
param([string]$Work = (Join-Path $env:TEMP 'dm-start'), [switch]$Second)   # -Second: only the part where the program is started twice
. "$PSScriptRoot\Own.ps1" -OwnEmpty
$ErrorActionPreference = 'Stop'; $here = Split-Path -Parent $PSScriptRoot; if ([IO.Directory]::Exists($Work)) { [IO.Directory]::Delete($Work, $true) }; [void][IO.Directory]::CreateDirectory($Work)
$bad = 0; $good = 0; function Is($n, $g, $w) { if ("$g" -eq "$w") { $script:good++ } else { $script:bad++; Write-Host "FAIL $n`: got '$g', want '$w'" -ForegroundColor Red } }
$src = [IO.File]::ReadAllText("$here\DICOM-Migrator.ps1"); $show = '[void]$win.ShowDialog()'; if (-not $src.Contains($show)) { throw 'The program shows its window in another way now' }
$src = $src.Replace($show, 'if ([IO.File]::Exists("$DataDir\hold")) { $gw = [Diagnostics.Stopwatch]::StartNew(); while ([IO.File]::Exists("$DataDir\hold")) { $gm = 0; try { $gm = [int][IO.File]::ReadAllText("$DataDir\gap") } catch { }; if ($gw.ElapsedMilliseconds -gt $gm) { [IO.File]::WriteAllText("$DataDir\gap", "$($gw.ElapsedMilliseconds)") }; $gw.Restart(); [IO.File]::WriteAllText("$DataDir\here", ""); for ($q = 0; $q -lt 5; $q++) { Invoke-Tick }; Start-Sleep -Milliseconds 100 } }; Save-Config; [IO.File]::WriteAllText("$DataDir\started.txt", "$ScriptPath|$DataDir|$($cfg.mode)|$($PSVersionTable.PSVersion.Major)|$([Dm.Tags]::Show([uint32]0x00100010))|$cfgNote")')
$src = $src.Replace("[void][Windows.MessageBox]::Show(`$Text, 'DICOM Migrator', 'OK', 'Error'); exit 1", '[IO.File]::WriteAllText("$DataDir\message.txt", $Text); exit 1')
$ps = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
function Start-One([string]$Dir, [string]$Data, [string]$Cwd = $env:SystemRoot, [string]$Exe = $ps, [string]$More = '') {
    [void][IO.Directory]::CreateDirectory($Dir); $f = [IO.Path]::Combine($Dir, 'DICOM-Migrator.ps1'); [IO.File]::WriteAllText($f, $src); try { Set-Content -LiteralPath $f -Stream Zone.Identifier -Value "[ZoneTransfer]`r`nZoneId=3`r`n" } catch { }
    $i = New-Object Diagnostics.ProcessStartInfo $Exe, ('-NoProfile -ExecutionPolicy Bypass -File "{0}" -DataDir "{1}" {2}' -f $f, $Data, $More); $i.UseShellExecute = $false; $i.CreateNoWindow = $true; $i.WorkingDirectory = $Cwd; $p = [Diagnostics.Process]::Start($i); [void]$p.WaitForExit(30000); $f
}
function Wait-File([string]$f, [int]$Sec = 60) { for ($i = 0; $i -lt $Sec * 10; $i++) { if ([IO.File]::Exists($f)) { foreach ($try in 1..50) { Start-Sleep -Milliseconds 200; try { return [IO.File]::ReadAllText($f) } catch { } }; throw "$f stays locked" }; Start-Sleep -Milliseconds 100 }; '(nothing started)' }
$a = [string][char]0xE5; $jp = [string][char]0x65E5 + [char]0x672C
if (-not $Second) {
foreach ($n in 'plain', 'with space', "J${a}n $jp", "q'uote", 'br[1]ack', 'do$home & co;,(x) %TEMP% ^~`n', ('long ' + 'x' * 70)) {
    $d = [IO.Path]::Combine($Work, $n); $data = [IO.Path]::Combine($d, $(if ($n -like 'long*') { 'data' } else { "data $n" })); [void][IO.Directory]::CreateDirectory($data); [IO.File]::WriteAllText("$data\settings.json", '{"mode":"hybrid","theme":"wrong","conn":7}'); $f = Start-One $d $data
    Is "start in '$n'" (Wait-File ([IO.Path]::Combine($data, 'started.txt'))) "$f|$data|hybrid|5|0010,0010|"; Is "engine kept in '$n'" @([IO.Directory]::GetFiles([IO.Path]::Combine($data, 'engine'))).Count 1; for ($i = 0; $i -lt 50 -and (Wait-File "$data\settings.json").Contains('wrong'); $i++) { Start-Sleep -Milliseconds 100 }; $o = (Wait-File "$data\settings.json") | ConvertFrom-Json; Is "settings in '$n'" "$($o.conn) $($o.theme)" '7 0'
}
$net = '\\localhost\' + $Work.Substring(0, 1) + '$' + $Work.Substring(2); if ([IO.Directory]::Exists($net)) { $f = Start-One "$net\share" "$net\share\data"; Is 'start from a share' (Wait-File "$Work\share\data\started.txt").Split('|')[0] $f } else { Write-Host 'Skipped: no share to test with' }
# a relative data folder is relative to where the user is
$d = "$Work\rel"; [void][IO.Directory]::CreateDirectory($d); $f = Start-One $d 'data' $d; Is 'relative data folder' (Wait-File "$d\data\started.txt").Split('|')[1] "$d\data"
# settings that are damaged
$d = "$Work\dam"; [void][IO.Directory]::CreateDirectory("$d\data"); [IO.File]::WriteAllBytes("$d\data\settings.json", (New-Object byte[] 500)); [IO.File]::WriteAllText("$d\data\settings.json.bak", '{"mode":"read","dicom":""}'); $f = Start-One $d "$d\data"; $r = (Wait-File "$d\data\started.txt").Split('|'); Is 'copy used' $r[2] 'read'; Is 'told about it' ($r[5] -like '*damaged*') $true; Is 'kept aside' ([IO.File]::Exists("$d\data\settings.json.damaged")) $true
}
# a second start shows the first window, also when the program was killed before
$d = "$Work\two"; [void][IO.Directory]::CreateDirectory("$d\data"); [IO.File]::WriteAllText("$d\data\hold", ''); [IO.File]::WriteAllText("$d\data\open.lock", ''); [void](Start-One $d "$d\data"); for ($i = 0; $i -lt 300; $i++) { try { [IO.File]::Open("$d\data\open.lock", 'Open', 'ReadWrite', 'None').Dispose() } catch { break }; Start-Sleep -Milliseconds 100 }; [void](Wait-File "$d\data\here" 120)
# The second start gives the first window four seconds to answer. The first copy writes down the longest time it stood still. Only when Windows did not let it run for that long
# is the message right, and then it is tried again. A message to a first copy that was awake is a fault at once
$say = "$d\data\message.txt"; for ($try = 1; $try -le 5; $try++) {
    [IO.File]::Delete("$d\data\gap"); [IO.File]::Delete($say); [void](Start-One $d "$d\data"); Start-Sleep 1; if (-not [IO.File]::Exists($say)) { break }
    foreach ($x in 1, 2) { [IO.File]::Delete("$d\data\here"); [void](Wait-File "$d\data\here" 120) }; $gap = [int](Wait-File "$d\data\gap"); Write-Host "     try $try`: the first copy stood still for $gap ms, and the second said: $([IO.File]::ReadAllText($say))"; if ($gap -lt 3500) { break }
}
Is 'no message' $(if ([IO.File]::Exists($say)) { [IO.File]::ReadAllText($say) }) ''; Is 'the first window was asked to show' ([IO.File]::Exists("$d\data\show")) $false; [IO.File]::Delete("$d\data\hold"); Is 'one start' (Wait-File "$d\data\started.txt").Split('|')[1] "$d\data"
# locked down PowerShell
if (-not $Second) { $f = "$Work\plain\DICOM-Migrator.ps1"; $t = & $ps -NoProfile -ExecutionPolicy Bypass -Command "`$ExecutionContext.SessionState.LanguageMode = 'ConstrainedLanguage'; & '$f' -Test" 6>&1 | Out-String; Is 'locked down' ($t -replace '\s+', ' ' -like '*Constrained Language Mode*Ask IT*') $true }
Write-Host "$good passed, $bad failed"; if ($bad) { exit 1 }; exit 0
