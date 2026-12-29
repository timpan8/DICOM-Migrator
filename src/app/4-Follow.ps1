# ---------------------------------------------------------------- send hours. The settings are hours, hourFrom, hourTo and hourWeek
$clock = $null
function Get-Hours { if (-not $cfg.hours) { return $null }; try { New-Object Dm.Hours($cfg.hourFrom, $cfg.hourTo, $cfg.hourWeek) } catch { $cfg.hourFrom = '18:00'; $cfg.hourTo = '06:00'; New-Object Dm.Hours('18:00', '06:00', $cfg.hourWeek) } }
function Get-Opening($h) { $n = [DateTime]::UtcNow; if (-not $h -or $h.Open($n)) { '' } else { $h.Say($h.Next($n), $n) } }
function Update-Hours {
    $h = Get-Hours; $ui.SetWhen.SelectedIndex = [int][bool]$h; Set-Vis $ui.SetWhenP ([bool]$h); $ui.SetWeek.IsChecked = $cfg.hourWeek; if (-not $h) { $ui.SetWhenD.Text = 'Choose hours if the PACS is busy during the day.'; return }
    $o = Get-Opening $h; $ui.SetWhenD.Text = if ($h.Always) { 'The same time twice means the whole day.' } else { "Sending pauses and continues by itself. $(if ($o) { "Closed now, opens $o." } else { 'Open now.' })" }
    if (-not $ui.SetFrom.IsKeyboardFocused) { $ui.SetFrom.Text = $cfg.hourFrom }; if (-not $ui.SetTo.IsKeyboardFocused) { $ui.SetTo.Text = $cfg.hourTo }
}
function Save-Hours { Save-Config; if ($clock) { $clock.Change((Get-Hours)) }; Update-Page; Update-Bar }
function Save-Time($Box, [string]$Key) { $m = [Dm.Hours]::Minute($Box.Text); if ($m -lt 0) { $Box.Text = $cfg[$Key]; Show-Error 'Write the time like 18:00.'; return }; $t = [Dm.Hours]::Clock($m); $Box.Text = $t; if ($cfg[$Key] -ne $t) { $cfg[$Key] = $t; Save-Hours } }
$ui.SetWhen.Add_SelectionChanged({ if ($busyUi) { return }; $cfg.hours = [bool]$ui.SetWhen.SelectedIndex; Save-Hours }); $ui.SetWeek.Add_Click({ $cfg.hourWeek = [bool]$ui.SetWeek.IsChecked; Save-Hours })
$ui.SetFrom.Add_LostFocus({ Save-Time $ui.SetFrom 'hourFrom' }); $ui.SetTo.Add_LostFocus({ Save-Time $ui.SetTo 'hourTo' }); foreach ($k in 'SetFrom', 'SetTo') { $ui[$k].Add_KeyDown({ if ($_.Key -eq 'Return') { $_.Handled = $true; Save-Time $this $(if ($this.Name -eq 'SetFrom') { 'hourFrom' } else { 'hourTo' }) } }) }
$ui.HourGo.Add_Click({ Show-Settings 'Speed' 'Send'; $ui.SetWhen.BringIntoView(); [void]$ui.SetWhen.Focus() })

# ---------------------------------------------------------------- statistics. One look at the sender every second, also at the one inside a trial round
$fol = @{ s = $null; last = $null; st = $null; run = $null; at = 0; bytes = 0.0; trial = $false }; $runs = $null; $runsFor = ''; $statSeen = ''; $statX = -1.0
function Get-Runs { $h = Get-Home; if ($cfg.dicom -and $script:runsFor -ne $h) { if ($script:runs) { [void]$script:runs.Wait(2000) }; $script:runs = New-Object Dm.RunBook([IO.Path]::Combine($h, 'runs.txt')); $script:runsFor = $h; if ($runs.Note) { Write-AppLog 'warn' $runs.Note } }; $script:runs }
function Set-Followed($s, [double]$Bytes, [bool]$Trial) { $fol.s = $fol.last = $s; $fol.st = New-Object Dm.Stats([DateTime]::UtcNow); $fol.st.Target = $s.Target; if (-not $Trial) { $fol.st.Clock = $clock }; $fol.at = 0; $fol.bytes = $Bytes; $fol.trial = $Trial; $fol.run = (Get-Runs).Begin($fol.st.Began, (($s.Target.Nodes | ForEach-Object Address) -join ', ')) }
# Before the sender starts: the send hours count from the first image
function Start-Follow($s) { $script:clock = New-Object Dm.SendClock($s, (Get-Hours)); Set-Followed $s $script:sendBytes $false }
function Get-Extra($s, [string]$Name) { $p = $s.PSObject.Properties[$Name]; if ($p) { [long]$p.Value } else { [long]-1 } }
# Several computers: one row for each. What failed is counted for all together, in the row of the main computer, because an image that failed on one computer can be sent by another. It never goes down, because the statistics take a lower number as a restart
function Add-TeamStat($s) {
    if (-not $team) { return }; $rests = $s.Paused -or [bool]$s.Wait; $l = New-Object 'Collections.Generic.List[Dm.PcNow]'
    foreach ($c in $team.Computers) {
        $p = New-Object Dm.PcNow; $p.Name = $c.Name; $p.State = if ($c.Status -eq 'Working') { 'Sending' } else { $c.Status }; $p.Sent = $c.Done; $p.Bytes = $c.DoneBytes; $p.Connections = $c.Connections; $p.Rests = $c.Status -ne 'Working'
        if ($c.IsMain) { if (-not [object]::ReferenceEquals($s, $fol.of)) { $fol.of = $s; $fol.bad = $fol.kept = [long]0 }; $fol.kept = [Math]::Max($fol.kept, [long]$s.Kept); $fol.bad = [Math]::Max($fol.bad, [long]$s.Failed - [long]$s.Kept); $p.Kept = $fol.kept; $p.Failed = $fol.bad }; $l.Add($p)
    }
    $fol.st.Add($rests, $s.Total, $fol.bytes, $l)
}
function Update-Follow {
    $s = if ($script:send) { $script:send } elseif ($script:job -is [Dm.Trial]) { $script:job.Sending }; if ($s -and -not [object]::ReferenceEquals($s, $fol.last)) { if ($script:send) { Set-Followed $s $script:sendBytes $false } else { Set-Followed $s $script:job.Pick.Bytes $true } }
    $s = $fol.s; if (-not $s) { return }; $end = -not $s.Running -and $s.Began.Year -gt 1; if (-not $end -and $script:tickN - $fol.at -lt 5) { return }; $fol.at = $script:tickN; if ($s -is [Dm.TeamSend]) { Add-TeamStat $s } else { $fol.st.Add($s, $fol.bytes, (Get-Extra $s 'Retried'), [Math]::Max(0, (Get-Extra $s 'Clinics'))) }
    if ($end) { $r = if ($s.Error) { 'Stopped by an error' } elseif ($fol.trial) { 'Trial round' } elseif ($s.Stop) { 'Stopped' } else { 'Done' }; if ($s.Failed) { $r += ", $(N $s.Failed) not sent" }; if ($s.Kept) { $r += ", $(N $s.Kept) not replaced" }; $fol.s = $null; $runs.End($fol.run, $fol.st, $r); if ($script:closing) { [void]$runs.Wait(3000) } } else { $runs.Update($fol.run, $fol.st) }
    if ($page -eq 'Send' -and $ui.SendTab1.IsChecked) { Update-Stat }
}
# The bar shows the same speed as the statistics
function Get-SendSpeed { if ($fol.st) { @{ Files = $fol.st.Rate; Mb = $fol.st.Mb } } }
function Get-End { if ($fol.st -and $fol.s) { $fol.st.Ends } else { [DateTime]::MinValue } }
# Seconds until everything is sent, on the clock on the wall. The same everywhere in the program. -1 = not known yet
function Get-SendLeft { $e = Get-End; if ($e.Year -lt 2) { -1 } else { [Math]::Min(7e7, ($e - [DateTime]::UtcNow).TotalSeconds) } }
function Speed([double]$v) { $v.ToString($(if ($v -gt 0 -and $v -lt 10) { '0.0' } else { 'N0' }), $inv) }
# The lists get the height of their rows and the curve the rest. When it is tight the computers come before the runs
function Set-StatRows {
    $h = $ui.StatP.ActualHeight - $ui.StatTiles.ActualHeight; if ($h -lt 50) { return }; $t = $fol.st; $n = if ($runs) { $runs.Rows.Count } else { 0 }; $free = if ($t) { $h - 170 } else { $h - 50 }
    $pc = if ($t -and $t.Rows.Count -gt 1) { [Math]::Min($free, 50 + 37 * $t.Rows.Count) } else { 0 }; $r = if ($n) { [Math]::Min($free - $pc, 74 + 37 * $n) } else { 0 }; if ($r -lt 140 -and $pc) { $r = 0 }; if ($t) { $r = [Math]::Min($r, [Math]::Max(140, $h * 0.52)) }; $r = [Math]::Max(0, $r)
    foreach ($x in @($ui.StatR2, $pc), @($ui.StatR3, $r)) { if ([Math]::Abs($x[0].Height.Value - $x[1]) -gt 0.5) { $x[0].Height = New-Object Windows.GridLength $x[1] } }; Set-Vis $ui.StatOld ($r -gt 0)
    $f = if ($ui.StatP.ActualWidth -lt 860) { 18 } else { 22 }; if ($ui.StatA1.FontSize -ne $f) { foreach ($k in 'StatA1', 'StatB1', 'StatC1', 'StatD1') { $ui[$k].FontSize = $f } }
    $k = "$n $($pc -gt 0)"; if ($k -ne $statSeen) { $script:statSeen = $k; $ui.StatRuns.Columns[5].Visibility = if ($pc -or ($n -and @($runs.Rows | Where-Object { [int]$_.Computers -gt 1 }).Count)) { 'Visible' } else { 'Collapsed' } }
}
$ui.StatP.Add_SizeChanged({ Set-StatRows })
function Update-Stat {
    $t = $fol.st; $on = [bool]$fol.s; [void](Get-Runs); Set-Vis $ui.StatNone (-not $t); foreach ($k in 'StatTiles', 'StatCurve') { Set-Vis $ui[$k] ([bool]$t) }; if ($runs -and -not [object]::ReferenceEquals($ui.StatRuns.ItemsSource, $runs.Rows)) { $ui.StatRuns.ItemsSource = $runs.Rows }
    $many = $t -and $t.Rows.Count -gt 1; Set-Vis $ui.StatPcs $many; if ($many -and -not [object]::ReferenceEquals($ui.StatPcs.ItemsSource, $t.Rows)) { $ui.StatPcs.ItemsSource = $t.Rows }
    Set-StatRows; if (-not $t) { return }
    if ($on) { $ui.StatA0.Text = 'Now'; $ui.StatA1.Text = "$(Speed $t.Rate) images/s"; $ui.StatA2.Text = "$(Speed $t.Mb) MB/s" } else { $ui.StatA0.Text = 'Last run'; $ui.StatA1.Text = $fol.run.Result; $ui.StatA2.Text = $fol.run.StartText }
    $ui.StatB1.Text = "$(Speed $t.Average) images/s"; $ui.StatB2.Text = "$(Speed $t.AverageMb) MB/s"; $c = if ($on -and -not $fol.trial -and $clock) { $clock.Text } else { '' }
    if ($on) { $e = Get-End; $ui.StatC0.Text = 'Time left'; $ui.StatC1.Text = if ($e.Year -lt 2) { 'Not known yet' } else { Span (Get-SendLeft) }; $ui.StatC2.Text = if ($c -and $clock.Held) { 'Paused' } elseif ($c) { "Continues $(Get-Opening $clock.Hours)" } elseif ($e.Year -lt 2) { '' } elseif ($e -eq [DateTime]::MaxValue) { '' } else { "Done $([Dm.Hours]::Say($e, [DateTime]::UtcNow, $null))" } }
    else { $ui.StatC0.Text = 'Time'; $ui.StatC1.Text = $fol.run.Time; $ui.StatC2.Text = '' }
    $ui.StatD1.Text = N $t.Sent; $ui.StatD2.Text = "of $(N $t.Total)$(if ($t.Failed) { ", $(N $t.Failed) not sent" })$(if ($t.Kept) { ", $(N $t.Kept) not replaced" })" + $(if ($on -and -not $c) { ". $(if ($t.Names -gt 1) { "$(Plural $t.Computers 'computer'), " })$(Plural $t.Connections 'connection')$(if ($t.Clinics) { ", $(Plural $t.Clinics 'clinic')" })" })
    Update-Curve
}
function Update-Curve {
    $t = $fol.st; $w = $ui.StatPlot.ActualWidth; $h = $ui.StatPlot.ActualHeight; if (-not $t -or $w -lt 20 -or $h -lt 10) { return }; $ui.StatLine.Data = [Windows.Media.Geometry]::Parse($t.Line($w, $h)); $y = $t.AverageY($h); $ui.StatAvg.X2 = $w; $ui.StatAvg.Y1 = $y; $ui.StatAvg.Y2 = $y
    $top = $t.Top; $ui.StatTop.Text = N $top; $ui.StatMid.Text = Speed ($top / 2); $ui.StatFrom.Text = $t.FromText; $ui.StatTo.Text = $t.ToText; Update-Tip
}
function Update-Tip {
    $p = if ($statX -ge 0 -and $fol.st) { $fol.st.At($statX) }; $w = $ui.StatPlot.ActualWidth; $h = $ui.StatPlot.ActualHeight; Set-Vis $ui.StatAt ([bool]$p); Set-Vis $ui.StatDot ($p -and $p.Y -ge 0); if (-not $p) { $ui.StatTip.Text = 'The dashed line is the average'; return }
    $x = $p.X * $w; $ui.StatAt.X1 = $x; $ui.StatAt.X2 = $x; $ui.StatAt.Y2 = $h; [Windows.Controls.Canvas]::SetLeft($ui.StatDot, $x - 4.5); [Windows.Controls.Canvas]::SetTop($ui.StatDot, $p.Y * $h - 4.5); $ui.StatTip.Text = $p.Text
}
$ui.StatPlot.Add_MouseMove({ $script:statX = $_.GetPosition($ui.StatPlot).X / [Math]::Max(1, $ui.StatPlot.ActualWidth); Update-Tip }); $ui.StatPlot.Add_MouseLeave({ $script:statX = -1.0; Update-Tip }); $ui.StatPlot.Add_SizeChanged({ Update-Curve })
# Called by Update-Send
function Update-SendTab { $on = [bool]$ui.SendTab1.IsChecked; Set-Vis $ui.SendMain (-not $on); Set-Vis $ui.StatP $on; Set-Vis $ui.SendMsg (-not ($on -and $send)); if ($on) { Update-Stat }; $h = Get-Hours; Set-Vis $ui.HourLine ($h -and -not $h.Always); if ($h) { $o = Get-Opening $h; $ui.HourT.Text = "Sends $($h.Text).$(if ($o) { " Closed now, opens $o." })" } }
foreach ($k in 'SendTab0', 'SendTab1') { $ui[$k].Add_Checked({ Update-Page }) }

# ---------------------------------------------------------------- trial round. A second button in "Check before start", only before the first image is sent
$trialPick = $null; $checkT = 'Check before start'
function Find-Trial([bool]$Then, $List) { $script:trialPick = $null; $script:trialFits = $null; $script:trialList = $List; if (-not $Then -or -not $List -or $List.Sent -or $script:onlyFailed -or $sendOnly -or -not $cat) { return }; Start-Look 'trial' (New-Object Dm.TrialFind($cat, $List, $board.Map, $nameRows, $cfg.one)) { param($j) $script:trialPick = $j.Pick; $script:trialFits = @($j.Fits); Show-TrialButton } }
# When the check is on the screen. The clinic may be found before or after it
function Show-TrialButton {
    if (-not $script:askOn -or $ui.AskT.Text -ne $checkT -or -not $ui.AskOk.IsEnabled) { return }; $p = $script:trialPick
    if ($ui.AskB.Tag -ne $script:askNr) { $ui.AskB.Tag = $script:askNr; $o = Get-Opening (Get-Hours); if ($o) { Add-AskLine "Outside the send hours. Sending begins $o." } }
    if ($p -and "$($ui.AskAlt.Visibility)" -ne 'Visible') { $script:askAlt = { Start-Trial $script:trialPick }; $ui.AskAlt.IsEnabled = $true; $ui.AskAlt.Content = Get-TrialName; Add-AskLine (Get-TrialText); $script:trialText = $ui.AskB.Children[$ui.AskB.Children.Count - 1]; $x = New-TrialBox; if ($x) { [void]$ui.AskB.Children.Add($x) }; Set-Vis $ui.AskAlt $true }
}
function Add-AskLine([string]$Text) { $t = New-Object Windows.Controls.TextBlock; $t.Text = $Text; $t.Margin = '0,6,0,4'; [void]$ui.AskB.Children.Add($t) }
function Start-Trial($Pick) {
    $q = Test-SqlSend; if ($q) { Show-Error $q; return }
    $t = Get-Target; $l = $board.ToSend($cfg.one, $cfg.rae.Trim()); Write-AppLog 'info' "Trial round: $(N $Pick.Images) images from $($Pick.Clinic) to $(($t.Nodes | ForEach-Object Address) -join ', ')"
    if ($script:job) { Show-Error 'Another job is running. Wait until it is done, or stop it first.'; return }; $j = New-Object Dm.Trial($t, $Pick, $l.Ae, $cfg.rae.Trim(), $cfg.dicom, $state, $board.Map); [void]$state.Rep.Begin($j, '', (Get-PacsText))
    Start-Work $j -Bytes $Pick.Bytes -Done {
        param($j) if ($j.Sending -and -not [object]::ReferenceEquals($j.Sending, $fol.last)) { Set-Followed $j.Sending $j.Pick.Bytes $true }; Update-Follow; Update-Progress; $r = $j.Result; if (-not $r) { return }; $script:sendBytes = [Math]::Max(0, $script:sendBytes - $j.Bytes); $script:onlyFailed = $false
        if ($r.Level -eq 'ok') { Show-Ask 'Trial round' @(New-CheckLines @($r)) 'Send the rest' { Start-Sending } } else { Show-Ask 'Trial round' @(New-CheckLines @($r)) 'OK' $null }
    }
}
