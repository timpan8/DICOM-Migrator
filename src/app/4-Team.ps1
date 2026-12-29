# ---------------------------------------------------------------- several computers. $team = this is the main computer, $helper = this computer helps
$team = $null; $helper = $null; $teamSet = ''; $teamTry = ''; $teamAtFor = '-'; $helpFor = '-'; $teamRows = New-Object 'Collections.ObjectModel.ObservableCollection[object]'; $ui.TeamGrid.ItemsSource = $teamRows
# Programs that are built from different code never work together, also when somebody forgot to change the number
$TeamVersion = & { $sha = [Security.Cryptography.SHA256]::Create(); "$AppVersion ($(([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($EngineSource.Replace("`r", '')))) -replace '-').Substring(0, 6).ToLowerInvariant()))" }
$pages += 'Team'; $ui.NavTeam.Add_Checked({ if ($script:page -ne 'Team') { Show-Page 'Team' } })
$ui.PTeam.Add_SizeChanged({ $w = $ui.PTeam.ActualWidth; foreach ($k in 'TeamOff', 'TeamHelp') { $ui[$k].HorizontalAlignment = 'Left'; $ui[$k].Width = [Math]::Min(900, $w) }; $ui.TeamTwo.Columns = if ($w -ge 620) { 2 } else { 1 } })

# The folders with files that can be sent, and how the other computers reach them
function Get-TeamRoots { $l = @($cfg.dicom); foreach ($p in $cfg.work, $cfg.copies, $cfg.unpacked, $cfg.repaired) { if ($p -and -not @($l | Where-Object { [Dm.Win]::Inside($p, $_) }).Count) { $l += $p } }; @($l | Where-Object { $_ }) }
function Get-TeamAt([string]$p) { foreach ($x in $cfg.teamat) { if ("$($x.p)" -eq $p) { return "$($x.a)" } }; '' }
function New-TeamSetup($t, [string]$ae) { $r = @(Get-TeamRoots); New-Object Dm.TeamSetup($team, $cat.Files, $state, [string[]]$r, [string[]]@($r | ForEach-Object { Get-TeamAt $_ }), $t, $ae, $cfg.target, "$($cfg.dicom)|$([int]$cfg.teamjob)") }
# Used by Start-Sending. The numbers are the same as in Sender, for all computers together
# Again: the comparison has shown that images are not there. Results that were left in the shared folder before that are not used, so the job gets a new number
function New-Sending($t, $from, $l, [bool]$Again = $false) {
    $ae = $cfg.rae.Trim(); if (-not $team) { return New-Object Dm.Sender($t, $from, $l.Ae, $ae, $cfg.dicom, $state) }
    if ($Again) { $cfg.teamjob = [int]$cfg.teamjob + 1; Save-Config }; $s = New-Object Dm.TeamSend($team, $t, $from, $l.Ae, $ae, $cfg.dicom, $state); $s.Setup = New-TeamSetup $t "$(@(@($l.Used) + $ae)[0])"; $s.MainSends = $cfg.teamsend; $s.MaxConnections = $cfg.conn; $s
}
# As soon as files and PACS are chosen the others are told, so they can test them before anything is sent
function Update-TeamSetup {
    if (-not $team -or $send -or $job -or $looks.team -or -not $cat -or -not $state) { return }; $n = @($nodeRows | Where-Object { $_.Host -and $_.Port }); if (-not $n.Count -or -not $cfg.ae.Trim()) { return }
    $now = @($catV, $cfg.target, $cfg.ae, $cfg.rae, $cfg.tls, $cfg.thumb, $cfg.conn, $cfg.one) + @($n | ForEach-Object { "$($_.Host):$($_.Port)" }) + @(Get-TeamRoots | ForEach-Object { "$_ $(Get-TeamAt $_)" }) -join '|'
    if ($now -eq $script:teamSet) { return }; if ($now -ne $script:teamTry) { $script:teamTry = $now; return }   # it is being written: waits until it is the same twice
    $script:teamSet = $now; try { $t = Get-Target } catch { return }; $l = $board.ToSend($cfg.one, $cfg.rae.Trim()); $ae = @(@($l.Used) + $cfg.rae.Trim() | Where-Object { $_ }); if ($ae.Count) { Start-Look 'team' (New-TeamSetup $t $ae[0]) { } } else { $script:teamSet = '' }
}

function Start-Team([string]$Kind) {
    try {
        if ($Kind -eq 'main') { $script:team = [Dm.Team]::Create($cfg.teamdir, $TeamVersion, $env:COMPUTERNAME); $script:teamSet = ''; $teamRows.Clear() }
        else { $script:helper = New-Object Dm.Helper($cfg.teamdir, $DataDir, $TeamVersion, $env:COMPUTERNAME); $script:helpFor = '-'; [void]$helper.Start() }
    } catch { $script:team = $script:helper = $null; Show-Error $_.Exception.Message; return }
    if ($cfg.team -ne $Kind) { $cfg.team = $Kind; Save-Config }; Write-AppLog 'info' "$(if ($Kind -eq 'main') { 'Several computers: this is the main computer.' } else { 'Several computers: this computer helps.' }) Shared folder: $($cfg.teamdir)"; Update-Team; Update-Page
}
function Open-Team([string]$Kind) {
    if ($send -or ($Kind -eq 'help' -and $job)) { Show-Error 'Wait until the job is done, or stop it first.'; return }; if (-not $cfg.teamdir) { Select-Team; if (-not $cfg.teamdir) { return } }
    $e = Test-Target $cfg.teamdir; if ($e) { Show-Error $e; return }; Start-Team $Kind
}
function Select-Team { $p = Select-Folder 'Choose a shared folder where every computer may write' $cfg.teamdir; if (-not $p) { return }; $e = Test-Target $p; if ($e) { Show-Error $e; return }; $cfg.teamdir = $p; Save-Config; Update-Page }
$ui.TeamDir.Add_Click({ Select-Team }); $ui.TeamMain.Add_Click({ Open-Team 'main' }); $ui.TeamJoin.Add_Click({ Open-Team 'help' })
$ui.TeamSelf.Add_Click({ $cfg.teamsend = [bool]$ui.TeamSelf.IsChecked; Save-Config })
$ui.TeamEnd.Add_Click({
        if ($helper) { $helper.Stop = $true; $cfg.team = ''; Save-Config; Update-Page; return }; if ($send) { Show-Error 'Images are being sent. Stop the sending first.'; return }
        $cfg.team = ''; Save-Config; $script:team.Close(0); $script:team = $null; $teamRows.Clear(); Write-AppLog 'info' 'Several computers: ended. This computer sends alone'; Update-Team; Update-Page
    })
$ui.HelpYes.Add_Click({ if ($helper) { $helper.Approve(); Write-AppLog 'info' "Helps with: $($helper.Servers)"; Update-Page } })

# Twice a second or so: the line in the menu, the table and the log
function Update-Team {
    if ($team) { [void]$book.Drain($team.Log, 200) }; if ($helper) { [void]$book.Drain($helper.Log, 500) }
    if ($helper -and -not $helper.Running) { $e = $helper.Error; $script:helper = $null; if ($e) { $cfg.team = ''; Save-Config; Write-AppLog 'error' "Helping: $e"; if (-not $closing) { Show-Fail 'This computer does not help any more' $e } } else { Write-AppLog 'info' 'Several computers: this computer has left' }; if ($page -eq 'Team') { Update-Page } }
    $text = 'One computer'; $ink = ''; $tip = 'Several computers can send together'
    if ($helper) { $m = $helper.Me; $text = if ($helper.MainName) { "Helps $($helper.MainName)" } else { 'Helper' }; $ink = Get-TeamInk $m.Status; $tip = "$($m.Status). $($m.Problem)" }
    elseif ($team) {
        $l = $team.Computers; for ($i = 0; $i -lt $l.Count; $i++) { if ($i -ge $teamRows.Count) { $teamRows.Add($l[$i]) } elseif (-not [object]::ReferenceEquals($teamRows[$i], $l[$i])) { $teamRows[$i] = $l[$i] } }; while ($teamRows.Count -gt $l.Count) { $teamRows.RemoveAt($teamRows.Count - 1) }; foreach ($c in $l) { $c.Tell() }
        $k = @($l | Where-Object { (Get-TeamInk $_.Status) -eq 'Err' }); $w = @($l | Where-Object { $_.Status -eq 'Waits for an answer' }); $text = Plural $l.Count 'computer'; $ink = if ($team.Problem -or $k.Count) { 'Err' } elseif ($w.Count) { 'Warn' } else { 'Good' }
        $tip = if ($team.Problem) { $team.Problem } elseif ($k.Count + $w.Count) { (@($k + $w) | ForEach-Object { "$($_.Name): $($_.Status)" }) -join "`n" } else { ($l | ForEach-Object { "$($_.Name): $($_.Status)" }) -join "`n" }
    }
    if ("$($ui.NavTeam.Content)" -cne $text) { $ui.NavTeam.Content = $text }; if ("$($ui.NavTeam.ToolTip)" -cne $tip) { $ui.NavTeam.ToolTip = $tip }; Set-Vis $ui.TeamDot ([bool]$ink); if ($ink) { Set-Ink $ui.TeamDot $ink }
    Update-TeamSetup; if ($page -eq 'Team' -and -not $askOn) { Show-Team }
}
function Get-TeamInk([string]$s) { if ('No contact', 'Cannot read the files', 'Cannot reach the PACS', 'Another version' -contains $s) { 'Err' } elseif ($s -eq 'Waits for an answer') { 'Warn' } else { 'Good' } }
# A row with a text, a box and a button. The box is kept while somebody writes in it
function Set-PathLine($Row, [string]$Text) { if ($Row.team) { Set-TeamAt $Row.path $Text } elseif ($Text -and $Text -ne $Row.was -and $helper) { $helper.SetPath($Row.path, $Text) } }
function New-PathLine([string]$Label, [string]$Text, [string]$Note, $Row) {
    $g = New-Object Windows.Controls.StackPanel; $g.Margin = '0,12,0,0'; $t = New-Object Windows.Controls.TextBlock; $t.Text = $Label; $t.Margin = '0,0,0,4'; $d = New-Object Windows.Controls.DockPanel; $b = New-Object Windows.Controls.Button; $b.Content = 'Browse...'; $b.Margin = '8,0,0,0'; [Windows.Controls.DockPanel]::SetDock($b, 'Right'); $x = New-Object Windows.Controls.TextBox; $x.Text = $Text; $x.Tag = 'For example \\server\images'
    [Windows.Automation.AutomationProperties]::SetName($x, $Label); $x.DataContext = $Row; $b.Tag = $x; $x.Add_LostFocus({ Set-PathLine $this.DataContext $this.Text.Trim().Trim('"') }); $b.Add_Click({ $p = Select-Folder 'Choose the same folder as the other computers see it' $this.Tag.Text; if ($p) { $this.Tag.Text = $p; Set-PathLine $this.Tag.DataContext $p } }); [void]$d.Children.Add($b); [void]$d.Children.Add($x); [void]$g.Children.Add($t); [void]$g.Children.Add($d)
    if ($Note) { $n = New-Object Windows.Controls.TextBlock; $n.Text = $Note; $n.Margin = '0,4,0,0'; Set-Ink $n 'Err'; [void]$g.Children.Add($n) }; $g
}
function Set-TeamAt([string]$p, [string]$a) { if ((Get-TeamAt $p) -eq $a) { return }; $cfg.teamat = @(@($cfg.teamat | Where-Object { $_ -and "$($_.p)" -ne $p }) + @(if ($a) { @{ p = $p; a = $a } })); Save-Config }
function Show-Team {
    Set-Vis $ui.TeamOff (-not $team -and -not $helper); Set-Vis $ui.TeamOn ([bool]$team); Set-Vis $ui.TeamHelp ([bool]$helper); Set-Vis $ui.TeamEnd ([bool]($team -or $helper)); $ui.TeamMsg.Text = ''
    if ($team) {
        $ui.TeamEnd.Content = 'Stop working together'; $ui.TeamEnd.IsEnabled = -not $send; $ui.TeamSelf.IsEnabled = -not $send; $ui.TeamSelf.IsChecked = $cfg.teamsend; Set-Path $ui.TeamOnP $cfg.teamdir
        # Only folders on a disk in this computer need another address. The others are the same everywhere
        $here = @(Get-TeamRoots | Where-Object { $_ -notlike '\\*' }); $k = $here -join '|'; if ($k -ne $teamAtFor) { $script:teamAtFor = $k; $ui.TeamAt.Children.Clear(); foreach ($p in $here) { [void]$ui.TeamAt.Children.Add((New-PathLine "The other computers find $p at" (Get-TeamAt $p) '' @{ team = $true; path = $p })) } }
        $ui.TeamAt.IsEnabled = -not $send
        $ui.TeamMsg.Text = if ($team.Problem) { "$($team.Problem.TrimEnd('.')). Tried again all the time." } elseif ($teamRows.Count -lt 2) { 'Open the program on the other computers, choose the same shared folder and press Help the main computer.' } elseif (-not $cat) { Get-Need } elseif ($send) { '' } elseif (-not $teamSet) { 'Fill in the PACS under Send. Then the other computers can test it.' } else { 'Press Send as usual. The computers share the work.' }; Set-Ink $ui.TeamMsg $(if ($team.Problem) { 'Err' } else { 'Ink' })
    }
    elseif ($helper) {
        $m = $helper.Me; $leave = $helper.Stop; $ui.TeamEnd.Content = 'Leave'; $ui.TeamEnd.IsEnabled = -not $leave; $ui.HelpS.Text = if ($leave) { 'Leaving...' } elseif ($helper.Question) { 'Waits for an answer' } else { $m.Status }; $i = Get-TeamInk $ui.HelpS.Text; Set-Ink $ui.HelpS $(if ($i -eq 'Good') { 'Ink' } else { $i }); $ui.HelpP.Text = $m.Problem; Set-Vis $ui.HelpP ([bool]$m.Problem)
        $ui.HelpR.Text = "$(Plural $m.Done 'image') sent from here" + $(if ($m.Failed) { ", $(N $m.Failed) failed" }) + $(if ($m.Speed) { ". $($m.Speed)" }); $ui.HelpD.Text = "Main computer: $(if ($helper.MainName) { $helper.MainName } else { 'not found yet' })$(if ($helper.Servers) { "`nPACS: $($helper.Servers)" })`nShared folder: $($cfg.teamdir)"
        $q = $helper.Question; Set-Vis $ui.HelpAsk ([bool]$q -and -not $leave); if ($q) { $a = $q.Split("`n"); $ui.HelpQ.Text = "Images are sent to $($a[0]).`nThe files are read from:`n$(($a | Select-Object -Skip 1) -join "`n")" }
        $bad = @($helper.Paths | Where-Object { $_ -and -not $_.Ok -and $_.Problem }); $show = $m.Status -eq 'Cannot read the files' -and $bad.Count; Set-Vis $ui.HelpBad ([bool]$show); $k = @($bad | ForEach-Object { "$($_.Main)|$($_.Mine)|$($_.Problem)" }) -join '|'
        if ($show -and $k -ne $helpFor) { $script:helpFor = $k; $ui.HelpRows.Children.Clear(); foreach ($r in $bad) { [void]$ui.HelpRows.Children.Add((New-PathLine "On the main computer: $($r.Main)" $r.Mine $r.Problem @{ team = $false; path = $r.Main; was = $r.Mine })) } }
        $ui.TeamMsg.Text = 'You can close the window when you want. The other computers take over what is left.'; Set-Ink $ui.TeamMsg 'Ink'
    }
    else { Set-Path $ui.TeamPath $(if ($cfg.teamdir) { $cfg.teamdir } else { '(not chosen)' }); foreach ($k in 'TeamMain', 'TeamJoin') { $ui[$k].Style = $win.Resources[$(if ($cfg.teamdir) { 'Pri' } else { [Windows.Controls.Button] })] }; if ($cfg.teamdir -and $cfg.teamdir -notlike '\\*') { $ui.TeamMsg.Text = "$($cfg.teamdir) is a disk in this computer. The others must reach the same folder over the network." }; Set-Ink $ui.TeamMsg 'Ink' }
}
# When the program closes. The settings are kept, so it goes on by itself the next time
function Close-Team { if ($helper) { $helper.Stop = $true; [void]$helper.Join(40000) }; if ($team) { $team.Close(5000) } }
# After the last time: goes on by itself. Also when somebody has written team = help and teamdir in the settings
if ($cfg.team -and $cfg.teamdir -and -not $Test) { Start-Team $cfg.team }
