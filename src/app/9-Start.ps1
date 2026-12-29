# ---------------------------------------------------------------- start
$topAt = 1e9
$win.Add_SourceInitialized({ Update-Theme; if (-not $Test) { [Dm.Fit]::Start((Get-Handle), $cfg.win); if ($cfg.max) { $win.WindowState = 'Maximized' } } })
$a = [Windows.SystemParameters]::WorkArea; $win.MinWidth = [Math]::Min(860, $a.Width); $win.MinHeight = [Math]::Min(560, $a.Height)
# Always starts on top so it is not missed. It stays there until it has been used, at most 15 seconds. After that other windows may cover it as usual
if (-not $Test) { $win.Topmost = $true }
$win.Add_ContentRendered({ if ($win.WindowState -eq 'Minimized') { $win.WindowState = 'Normal' }; if (-not $Test) { Show-Front } })
# Stops what is running and closes when it has ended. The window answers all the time
function Stop-All {
    $script:closing = $true; $script:closeAt = [DateTime]::UtcNow.AddSeconds(90); foreach ($j in $script:job, $script:send) { if ($j) { $j.Stop = $true; $j.Paused = $false } }; if ($script:helper) { $script:helper.Stop = $true }; $script:askNext.Clear()
    Show-Ask 'Closing' @('Images that are on their way are finished first. The window closes by itself, at the latest in 90 seconds.') '' $null
}
$win.Add_Closing({
        if ($script:quit) { return }; if ($script:waiting -or $script:closing) { $_.Cancel = $true; return }; if ($script:askOn -and $ui.AskOk.Content -eq 'Stop and close') { $_.Cancel = $true; return }
        if ($script:send) { $_.Cancel = $true; Show-Ask 'Images are being sent' @('If you close the program now, sending stops. It continues where it was the next time you press Send.') 'Stop and close' { Stop-All } }
        elseif ($script:helper -and $script:helper.Me.Status -eq 'Working') { $_.Cancel = $true; Show-Ask 'This computer is helping' @('Images that are on their way are finished first. The other computers take over the rest. It helps again the next time the program is opened.') 'Stop and close' { Stop-All } }
        elseif ($script:job -and $script:job -isnot [Dm.LoadJob] -and $script:job -isnot [Dm.NameJob]) { $_.Cancel = $true; Show-Ask 'A job is running' @('Stop it and close the program?') 'Stop and close' { Stop-All } }
    })
$win.Dispatcher.add_UnhandledException({ $m = $_.Exception.Message; $_.Handled = $true; try { Write-AppLog 'error' ("$m " + $_.Exception.StackTrace); if ($_.Exception.ErrorRecord) { Write-AppLog 'error' $_.Exception.ErrorRecord.ScriptStackTrace }; Show-Fail 'That did not work' $m } catch { } })
$tickErr = ''; $timer = New-Object Windows.Threading.DispatcherTimer; $timer.Interval = [TimeSpan]::FromMilliseconds(200)
$timer.Add_Tick({ try { Invoke-Tick; if ($win.Topmost -and (($win.IsActive -and $script:tickN - $script:topAt -gt 5) -or $script:tickN - $script:topAt -gt 75)) { $win.Topmost = $false } } catch { $m = "$($_.Exception.Message) $($_.ScriptStackTrace)"; if ($m -ne $script:tickErr) { $script:tickErr = $m; Write-AppLog 'error' $m } } })
Write-AppLog 'info' "DICOM Migrator $AppVersion started. PowerShell $($PSVersionTable.PSVersion)$(if ($IsAdmin) { ', administrator' })"
Show-Page $(if ($cfg.mode -and $cfg.dicom) { 'Overview' } else { 'Scan' }); if (-not $cfg.mode -or -not $cfg.dicom) { Show-Guide 1 } else { Open-Data }; if ($logNote) { Write-AppLog 'warn' $logNote }; if ($cfgNote) { Write-AppLog 'warn' $cfgNote; Show-Ask 'The settings were damaged' @($cfgNote) 'OK' $null }
Start-Shared
if ($Test) { return }   # the tests drive the window themselves
$timer.Start(); [void]$win.ShowDialog(); $timer.Stop(); Close-Team; if ($sql) { $sql.Dispose(); $sql = $null }; if ($state) { $state.Dispose() }; if ($clone) { $clone.Dispose() }; Save-Config -Now; Write-AppLog 'info' 'Closed'; $book.Wait(3000); Unlock-Data; exit
