# ---------------------------------------------------------------- start
$topAt = 1e9
$win.Add_SourceInitialized({ Update-Theme; if (-not $Test) { [Dm.Fit]::Start((Get-Handle), $cfg.win); if ($FromWindows) { $win.WindowState = 'Minimized' } elseif ($cfg.max) { $win.WindowState = 'Maximized' }; [Dm.Life]::Follow((Get-Handle)) } })
# Opened minimised: it gets its size back the first time it is shown
if ($FromWindows -and $cfg.max) { $script:wasMax = $true; $win.Add_StateChanged({ if ($script:wasMax -and $win.WindowState -eq 'Normal') { $script:wasMax = $false; $win.WindowState = 'Maximized' } }) }
$a = [Windows.SystemParameters]::WorkArea; $win.MinWidth = [Math]::Min(860, $a.Width); $win.MinHeight = [Math]::Min(560, $a.Height)
# Always starts on top so it is not missed. It stays there until it has been used, at most 15 seconds. After that other windows may cover it as usual
# Not when Windows or a crash started it: then it does not take the place of what the user does
if ($FromWindows -or $FromCrash) { $win.ShowActivated = $false } elseif (-not $Test) { $win.Topmost = $true }
$win.Add_ContentRendered({ if ($FromWindows -or $FromCrash) { return }; if ($win.WindowState -eq 'Minimized') { $win.WindowState = 'Normal' }; if (-not $Test) { Show-Front } })
# Stops what is running and closes when it has ended. The window answers all the time
function Stop-All {
    $script:closing = $true; $script:closeAt = [DateTime]::UtcNow.AddSeconds(90); foreach ($j in $script:job, $script:send) { if ($j) { $j.Stop = $true; $j.Paused = $false } }; if ($script:helper) { $script:helper.Stop = $true }; foreach ($l in $lanes.Values) { $l.Stop() }; $script:askNext.Clear()
    Show-Ask 'Closing' @('Images that are on their way are finished first. The window closes by itself, at the latest in 90 seconds.') '' $null
}
$win.Add_Closing({
        if ($script:quit) { return }; if ($script:waiting -or $script:closing) { $_.Cancel = $true; return }; if ($script:askOn -and $ui.AskOk.Content -eq 'Stop and close') { $_.Cancel = $true; return }
        if ($script:send) { $_.Cancel = $true; Show-Ask 'Images are being sent' @('If you close the program now, sending stops. It continues where it was the next time you press Send.', $(if (Test-AutoOn) { 'Auto send stops too. Files in its folder wait there until the program is opened again.' })) 'Stop and close' { Stop-All } }
        elseif ($script:helper -and $script:helper.Me.Status -eq 'Working') { $_.Cancel = $true; Show-Ask 'This computer is helping' @('Images that are on their way are finished first. The other computers take over the rest. It helps again the next time the program is opened.') 'Stop and close' { Stop-All } }
        elseif ($script:job -and $script:job -isnot [Dm.LoadJob] -and $script:job -isnot [Dm.NameJob]) { $_.Cancel = $true; Show-Ask 'A job is running' @("$(if ($script:job -is [Dm.RelayJob] -or $script:job -is [Dm.RelayRead]) { 'PACS to PACS is running. What is done stays done, and the rest can go on later.' })", 'Stop it and close the program?', $(if (Test-AutoOn) { 'Auto send stops too. Files in its folder wait there until the program is opened again.' })) 'Stop and close' { Stop-All } }
        elseif (Test-AutoOn) { $_.Cancel = $true; Show-Ask 'Auto send is running' @('When the program is closed nothing is sent. Files that are put in the folder wait there, and are sent when the program is opened again.') 'Stop and close' { Stop-All } }
    })
$win.Dispatcher.add_UnhandledException({ $m = $_.Exception.Message; $_.Handled = $true; try { Write-AppLog 'error' ("$m " + $_.Exception.StackTrace); if ($_.Exception.ErrorRecord) { Write-AppLog 'error' $_.Exception.ErrorRecord.ScriptStackTrace }; Show-Fail 'That did not work' $m } catch { } })
$tickErr = ''; $timer = New-Object Windows.Threading.DispatcherTimer; $timer.Interval = [TimeSpan]::FromMilliseconds(200)
$timer.Add_Tick({ try { Invoke-Tick; if ($win.Topmost -and (($win.IsActive -and $script:tickN - $script:topAt -gt 5) -or $script:tickN - $script:topAt -gt 75)) { $win.Topmost = $false } } catch { $m = "$($_.Exception.Message) $($_.ScriptStackTrace)"; if ($m -ne $script:tickErr) { $script:tickErr = $m; Write-AppLog 'error' $m } } })
Write-AppLog 'info' "DICOM Migrator $AppVersion started. PowerShell $($PSVersionTable.PSVersion)$(if ($IsAdmin) { ', administrator' })"
Show-Page $(if ($cfg.mode -and $cfg.dicom) { 'Overview' } else { 'Scan' }); if (-not $cfg.mode -or -not $cfg.dicom) { Show-Guide 1 } else { Open-Data }; if ($logNote) { Write-AppLog 'warn' $logNote }; if ($cfgNote) { Write-AppLog 'warn' $cfgNote; Show-Ask 'The settings were damaged' @($cfgNote) 'OK' $null }
Start-Shared
if ($Test) { return }   # the tests drive the window themselves
# An error that ends the program is written in the log, so that nobody has to wonder why it ended
try { Repair-StartWin; Read-Life; Start-Life; $timer.Start(); [void]$win.ShowDialog(); $timer.Stop() } catch { try { Write-AppLog 'error' "The program ended because of an error: $($_.Exception.Message) $($_.ScriptStackTrace)"; $book.Wait(3000) } catch { }; throw }
Close-Auto; Close-Team; if ($sql) { $sql.Dispose(); $sql = $null }; if ($state) { $state.Dispose() }; if ($clone) { $clone.Dispose() }; if ($relay) { $relay.Dispose() }; Save-Config -Now; Write-AppLog 'info' 'Closed'; $book.Wait(3000); Stop-Life; Unlock-Data; exit
