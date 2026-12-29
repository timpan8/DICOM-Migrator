
# ---------------------------------------------------------------- start with Windows. One icon in the Startup folder, which Windows shows in its own list of startup programs. $setup.start is empty in tests, and then nothing is ever written
$setup.start = if ($Test) { '' } else { [Environment]::GetFolderPath('Startup') }; $setup.seenOff = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder'; $startNote = ''
function Get-StartFile { if ($setup.start) { [IO.Path]::Combine($setup.start, 'DICOM Migrator.lnk') } else { '' } }
# The program file that the entry starts, '' when there is no entry of ours
function Get-StartTarget { $f = Get-StartFile; if (-not $f) { return '' }; if ((Get-LinkTarget $f) -match '-File "([^"]*DICOM-Migrator[^"]*\.ps1)"') { $Matches[1] } else { '' } }
function Test-StartWin { [bool](Get-StartTarget) }
# Is the entry about this copy: this program file and this settings folder? Data: only the settings folder, because the program file may have been moved
function Test-StartMine([switch]$Data) { $t = Get-StartTarget; if (-not $t) { return $false }; $d = if ((Get-LinkTarget (Get-StartFile)) -match '-DataDir "([^"]*)"') { $Matches[1] } else { [IO.Path]::Combine([Environment]::GetFolderPath('LocalApplicationData'), 'DICOM-Migrator') }; $d.TrimEnd('\') -eq $DataDir.TrimEnd('\') -and ($Data -or $t -eq (Get-ProgramFile)) }
# Turned off in the list of Windows itself. It is only read
function Test-StartOff { try { $v = (Get-ItemProperty -LiteralPath $setup.seenOff -Name 'DICOM Migrator.lnk' -ErrorAction Stop).'DICOM Migrator.lnk'; $v -and ($v[0] -band 1) -eq 1 } catch { $false } }
function Get-SharedArg { if ($SharedArg) { ' -Settings "{0}"' -f $(if ($SharedArg.EndsWith('\')) { "$SharedArg\" } else { $SharedArg }) } else { '' } }
function Get-StartArguments([string]$To) { $std = [IO.Path]::Combine([Environment]::GetFolderPath('LocalApplicationData'), 'DICOM-Migrator'); '-NoProfile -ExecutionPolicy Bypass -File "{0}" -FromWindows{1}' -f $To, $(if ($DataDir.TrimEnd('\') -ne $std) { " -DataDir `"$($DataDir.TrimEnd('\'))`"" }) + (Get-SharedArg) }
function Set-StartWin([bool]$On) {
    $f = Get-StartFile; if (-not $f) { return }; if (-not $On) { if (Test-StartWin) { [IO.File]::Delete($f); Write-AppLog 'info' 'Start with Windows: off. The entry is removed' }; return }
    if ($cfg.mode -eq 'read') { throw 'In Read-only nothing is written in Windows.' }; if ([IO.File]::Exists($f) -and -not (Test-StartWin)) { throw "There is something else with the same name: $f" }
    $to = Get-ProgramFile; $l = (New-Object -ComObject WScript.Shell).CreateShortcut($f); $l.TargetPath = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"; $l.Arguments = Get-StartArguments $to; $l.WindowStyle = 7; $l.Description = 'Starts DICOM Migrator when you sign in'; $l.IconLocation = "$env:SystemRoot\System32\imageres.dll,166"; $l.WorkingDirectory = [IO.Path]::GetDirectoryName($to); $l.Save(); Write-AppLog 'info' "Start with Windows: on. $to"
}
# When the program file has been moved the entry leads nowhere. It is corrected at the next start
function Repair-StartWin { $t = Get-StartTarget; if (-not $t -or [IO.File]::Exists($t) -or $cfg.mode -eq 'read' -or -not (Test-StartMine -Data)) { return }; try { Set-StartWin $true; $script:startNote = 'The program had been moved. The entry was corrected.'; Write-AppLog 'warn' "Start with Windows: the program was not in $t any more. The entry was corrected" } catch { Write-AppLog 'warn' "Start with Windows: $($_.Exception.Message)" } }

# ---------------------------------------------------------------- start again after a crash. A process without a window waits until this one ends (-Watch in 0-Start.ps1). It does nothing when the program was closed
$watcher = $null; $lifeAt = 0; $lifeKey = ''; $lifeOn = $false; $lifeTodo = $null
function Start-Watch { if ($Test -or ($script:watcher -and -not $script:watcher.HasExited)) { return }; try { $i = New-Start; $i.Arguments = '-NoProfile -Sta -ExecutionPolicy Bypass -File "{0}" -DataDir "{1}" -WatchFor {2}{3}' -f $ScriptPath, $(if ($DataDir.EndsWith('\')) { "$DataDir\" } else { $DataDir }), $PID, (Get-SharedArg); $i.UseShellExecute = $false; $i.CreateNoWindow = $true; $script:watcher = [Diagnostics.Process]::Start($i) } catch { Write-AppLog 'warn' "Start again after a crash does not work now. $($_.Exception.Message)" } }
function Stop-Watch { if ($script:watcher) { try { if (-not $script:watcher.HasExited) { $script:watcher.Kill() } } catch { }; $script:watcher = $null } }
# What goes on by itself after a crash, or when Windows starts the program again. now: what is running, or nothing. go: starts it from its saved state. Everything else that was running is only told, because it changes, moves or deletes files
# Where a sending goes and what is in it. After a crash it goes on only when all of this is the same, and only with the clinic names that were being sent
$sendAim = $null; $goAim = $null
function Get-SendAim($List) { @{ pacs = "$($cfg.target)"; to = (Get-PacsAt); dicom = "$($cfg.dicom)"; ae = $cfg.ae.Trim(); one = [bool]$cfg.one; names = @(foreach ($k in $List.Names) { "$k`t$($List.Ae[$k])" }) } }
# '' or what is not as it was
function Test-SendAim($x) {
    if ($null -eq (Get-Field $x 'pacs')) { return 'it is not known where it was sent' }; $n = Get-SendAim ($board.ToSend($cfg.one, $cfg.rae.Trim())); if ("$(Get-Field $x 'pacs')" -cne $n.pacs -or "$(Get-Field $x 'to')" -cne $n.to) { return 'another PACS or address is chosen now' }; if ("$(Get-Field $x 'dicom')" -ne $n.dicom) { return 'another DICOM folder is open now' }; if ("$(Get-Field $x 'ae')" -cne $n.ae) { return 'the AE title of this program is another now' }
    $h = New-Object 'Collections.Generic.HashSet[string]' (, [string[]]@($n.names)); if ([bool](Get-Field $x 'one') -ne $n.one -or @(@(Get-Field $x 'names') | Where-Object { $_ -and -not $h.Contains("$_") }).Count) { return 'the clinics or their AE titles are not the same now' }; ''
}
$goOn = [ordered]@{
    send  = @{
        name = 'Sending'; page = 'Send'
        now  = { if ($send -and -not $send.Stop) { $a = if ($sendAim) { $sendAim } else { @{} }; $a + @{ paused = [bool]($send.Paused -and -not ($clock -and $clock.Shut -and -not $clock.Held)); failed = [bool]$script:onlyFailed; many = [bool]$team; some = [bool]($script:sendOnly -and -not $script:sendOnly.life); at = "$(N $send.Done) of $(N $send.Total)" } } }
        go   = { param($x) if ($send) { return '' }; if (Get-Field $x 'many') { return 'several computers were sending together. Press Send on the main computer' }; if (Get-Field $x 'some') { return 'only some images were chosen, and that choice is not saved' }; if (-not $state -or -not $cat) { return 'the list of files could not be opened' }; $q = Test-SqlSend; if ($q -match 'in a moment') { return $null }; if ($q) { return $q.TrimEnd('.') }; if ($state.Hiding) { return 'Anonymise is on' }; if ($state.Problem) { return $state.Problem.TrimEnd('.') }; if (Test-PacsMoved) { return 'the PACS must be confirmed first' }; $w = Test-SendAim $x; if ($w) { return $w }; $script:goAim = $x; $names = [string[]]@(foreach ($q in @(Get-Field $x 'names')) { if ($q) { $q.Substring(0, $q.LastIndexOf("`t")) } }); $script:sendBytes = 0; $script:onlyFailed = [bool](Get-Field $x 'failed'); $script:sendOnly = if ($names.Count -ne $board.ToSend($cfg.one, $cfg.rae.Trim()).Names.Count) { @{ name = 'what was being sent before'; clinic = ''; names = $names; study = ''; life = $true } }; $script:goingOn = $true; Start-Check $true; '' }
    }
    clone = @{
        name = 'Back up PACS'; page = 'Clone'
        now  = { if ($job -is [Dm.CloneList] -and -not $job.Stop) { @{ paused = [bool]$job.Paused; list = $true; at = '' } } elseif ($job -is [Dm.CloneJob] -and -not $job.Stop -and -not $job.Release) { @{ paused = [bool]$job.Paused; fetch = [bool]$job.Fetch; again = [bool]$job.Again; at = "$(N $job.Done) of $(N $job.Total)" } } }
        go   = { param($x) if ($looks.clopen) { return $null }; if (-not $clone) { return 'its status could not be opened' }; $w = Get-CloneLack; if ($w) { return $w.TrimEnd('.') }; if (Get-Field $x 'list') { Start-CloneList; return '' }; if ($clone.Plan.To -eq 'pacs' -and -not (Confirm-Pacs { Update-Page })) { return 'the PACS must be confirmed first' }; $j = New-CloneJob; $j.Fetch = [bool](Get-Field $x 'fetch'); $j.Again = [bool](Get-Field $x 'again'); Start-Clone $j; '' }
    }
    relay = @{
        name = 'PACS to PACS'; page = 'Relay'
        now  = { if ($job -is [Dm.RelayRead] -and -not $job.Stop) { @{ paused = $false; list = $true; at = '' } } elseif ($job -is [Dm.RelayJob] -and -not $job.Stop) { @{ paused = [bool]$job.Paused; trial = $job.Trial; at = "$(N $job.StudiesDone) of $(Plural $job.Studies 'study')" } } }
        go   = { param($x) $w = Resume-Relay $x; if ($w) { $w.TrimEnd('.') } else { $w } }
    }
}
$goingOn = $false; $LifeFile = [IO.Path]::Combine($DataDir, 'running.json'); $EndedFile = [IO.Path]::Combine($DataDir, 'ended.json')
# Called every second. The file is written when something starts or stops, and every ten seconds while something runs
function Save-Life {
    if (-not $script:lifeOn) { return }; $o = [ordered]@{ pid = $PID; jobs = [ordered]@{}; auto = [bool](Test-AutoOn); other = ''; only = $false }; $seen = $false; foreach ($k in $goOn.Keys) { $x = & $goOn[$k].now; if ($x) { $o.jobs[$k] = $x; if ($k -ne 'send') { $seen = $true } } }
    if ($lifeTodo -and $lifeTodo.self) { foreach ($i in $lifeTodo.list) { if (-not $o.jobs.Contains($i.k)) { $o.jobs[$i.k] = $i.x } } }   # not started yet, for example because the PACS is away
    if ($job -and -not $seen -and $job -isnot [Dm.LoadJob] -and $job -isnot [Dm.NameJob] -and $job -isnot [Dm.PreCheck] -and $job -isnot [Dm.Prep]) { $o.other = "$($job.Title)$(if ($job.Total) { ", $(N $job.Done) of $(N $job.Total)" })"; $o.only = $job -is [Dm.Scanner] -or $job -is [Dm.VerifyJob] -or $job -is [Dm.Trial] -or $job -is [Dm.RelayLearn] }
    $key = "$(@(foreach ($k in $o.jobs.Keys) { $x = $o.jobs[$k]; $k; foreach ($q in @($x.Keys | Sort-Object)) { if ($q -ne 'at' -and $q -ne 'names') { "$q=$($x[$q])" } } })) $($o.auto) $($o.other -replace ',.*$')"; if ($key -ceq $script:lifeKey -and $script:tickN - $script:lifeAt -lt 50) { return }; $script:lifeKey = $key; $script:lifeAt = $script:tickN; $e = [Dm.Life]::Say(($o | ConvertTo-Json -Depth 5)); if ($e) { Write-AppLog 'warn' "What is running could not be written down. $e" }
}
function Start-Life { $script:lifeOn = $cfg.crash -or (Test-StartWin); if ($script:lifeOn) { [Dm.Life]::Begin($LifeFile, $EndedFile); $script:lifeKey = ''; Save-Life } else { [Dm.Life]::Clear() }; if ($cfg.crash) { Start-Watch } else { Stop-Watch } }
function Stop-Life { if ($script:lifeOn) { $script:lifeOn = $false; [Dm.Life]::Clear() }; Stop-Watch }
# When the program opens: what was it doing the last time?
function Read-Life {
    $f = if ([IO.File]::Exists($LifeFile)) { $LifeFile } elseif ([IO.File]::Exists($EndedFile)) { $EndedFile } else { return }; $crash = $f -eq $LifeFile; $at = [IO.File]::GetLastWriteTime($f); try { $o = [IO.File]::ReadAllText($f) | ConvertFrom-Json } catch { $o = $null }
    foreach ($x in $LifeFile, $EndedFile) { foreach ($e in '', '.bak', '.tmp') { try { [IO.File]::Delete("$x$e") } catch { } } }; if ($crash) { Write-AppLog 'warn' "The program ended without being closed. It was seen last $($at.ToString('yyyy-MM-dd HH:mm:ss', $inv))" }
    $l = @(foreach ($p in @((Get-Field $o 'jobs') | Where-Object { $_ } | ForEach-Object { $_.PSObject.Properties })) { if ($goOn.Contains($p.Name)) { @{ k = $p.Name; x = $p.Value } } }); $other = "$(Get-Field $o 'other')"; if (-not $crash -and -not $l.Count -and -not $other) { return }
    $script:lifeTodo = @{ crash = $crash; at = $at; auto = (Get-Field $o 'auto') -eq $true; other = $other; only = (Get-Field $o 'only') -eq $true; list = $l; self = $FromCrash -or $FromWindows; wait = 0; ran = @(); not = @(); shown = '' }
}
# Called every second until everything has been started or told. One thing at a time, after the list of files is open
function Update-Life {
    Save-Life; $t = $script:lifeTodo; if (-not $t -or $job -or $askOn -or $script:waiting -or $ui.Guide.IsVisible -or $script:tickN -lt $t.wait) { return }
    if ($t.list.Count) {
        $i = $t.list[0]; $g = $goOn[$i.k]; $where = Get-Field $i.x 'at'; $say = "$($g.name)$(if ($where) { ", $where" })"
        if (-not $t.self) { $t.not += "$say. Start it again on the page $($ui["Nav$($g.page)"].Content)."; $t.list = @($t.list | Select-Object -Skip 1); return }; if ((Get-Field $i.x 'paused') -eq $true) { $t.not += "$say. It was paused."; $t.list = @($t.list | Select-Object -Skip 1); return }
        if ($t.shown -ne $i.k) { $t.shown = $i.k; Show-Page $g.page; return }; $r = & $g.go $i.x | Select-Object -Last 1; if ($null -eq $r) { return }; $t.list = @($t.list | Select-Object -Skip 1); if ($r) { $t.not += "$say. It did not go on: $r." } else { $t.ran += $g.name; Write-AppLog 'info' "Goes on by itself: $($g.name)" }; return
    }
    $script:lifeTodo = $null; if ($t.auto) { $t.ran += 'Auto send' }; if ($t.other) { $t.not += "$($t.other). $(if (-not $t.only) { 'Work that can change files never goes on by itself. ' })Start it again on its page, and it continues where it was or begins again." }; foreach ($x in $t.not) { Write-AppLog 'warn' "Stopped: $x" }
    if ($t.crash -or $t.not.Count) { Show-Ask $(if (-not $t.crash) { 'Stopped when Windows closed' } elseif ($FromCrash) { 'The program was started again' } else { 'The program was not closed the last time' }) (@($(if ($t.crash) { "It ended without being closed, $($t.at.ToString('d MMMM HH:mm', $inv)). See the log." }), $(if ($t.ran.Count) { "Goes on by itself: $($t.ran -join ', ')." })) + @($t.not | ForEach-Object { "Stopped: $_" })) 'OK' $null }
}

# The PACS or the network is not there yet, for example just after Windows has started. It is tried again every minute, for two hours
$goTries = 0
function Set-GoLater([string]$Why) { if (++$script:goTries -gt 120) { return $false }; if ($script:goTries -eq 1) { Write-AppLog 'warn' "Sending does not go on yet: $Why. It is tried again every minute" }; $x = @{ failed = $script:onlyFailed }; foreach ($k in 'pacs', 'to', 'dicom', 'ae', 'one', 'names') { $x[$k] = Get-Field $script:goAim $k }; $script:lifeTodo = @{ crash = $false; at = [DateTime]::Now; auto = $false; other = ''; only = $false; list = @(@{ k = 'send'; x = $x }); self = $true; wait = $script:tickN + 300; ran = @(); not = @(); shown = 'send' }; $true }

# ---- the two choices under Settings, Program
function Update-Starting {
    $t = Get-StartTarget; $read = $cfg.mode -eq 'read'; $off = $t -and (Test-StartOff); $ui.StWin.IsChecked = [bool]$t; $ui.StWin.IsEnabled = [bool]$t -or -not $read; $ui.StCrash.IsChecked = $cfg.crash
    $ui.StWinD.Text = if ($off) { 'It is turned off in Windows, under Settings, Apps, Startup. Turn it on there.' } elseif ($startNote) { $startNote } elseif ($t -and $t -ne (Get-ProgramFile)) { "Another copy is started: $t. Untick and tick to use this one." } elseif ($read -and -not $t) { 'Not in Read-only, because nothing is written in Windows then.' } elseif ($t) { 'On. Windows shows it as DICOM Migrator in its list of startup programs.' } else { 'Opens minimised when you sign in. No administrator is needed.' }; Set-Ink $ui.StWinD $(if ($off) { 'Warn' } else { 'Mut' })
}
$ui.StWin.Add_Click({ $script:startNote = ''; try { Set-StartWin ([bool]$ui.StWin.IsChecked) } catch { Show-Error $_.Exception.GetBaseException().Message }; Start-Life; Update-Page })
$ui.StCrash.Add_Click({ $cfg.crash = [bool]$ui.StCrash.IsChecked; Save-Config; Write-AppLog 'info' "Start again after a crash: $(if ($cfg.crash) { 'on' } else { 'off' })"; Start-Life; Update-Page })
