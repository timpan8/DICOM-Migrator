
# ---------------------------------------------------------------- overview, search at the top, the clinic list on Send, and the clinics in the report
# Everything here comes from numbers that are in memory. No files are read
# ---- called at every tick, five times a second. Cheap when nothing has changed
function Update-HomeTick {
    if ($page -eq 'Scan' -and -not $cat -and $job -is [Dm.Scanner]) { Update-Tiles }; if ($script:findAt -and $script:tickN -ge $script:findAt) { $script:findAt = 0; Start-Find }; if ($tickN % 5) { return }
    if ($page -eq 'Overview' -or ($repKey -and -not $send -and -not $job)) { Read-Report }; if ($page -eq 'Overview' -and ($job -or $send)) { Update-Page }; Update-Badges
}
# Small numbers in the menu, only when there is something to do
$badge = @{}; $looseCount = @{ k = ''; n = 0 }
function Get-ToLink { if ($cfg.one -or -not $cat) { return 0 }; $k = "$catV $($board.Version) $($nameRows.Count)"; if ($k -ne $looseCount.k) { $looseCount.k = $k; $looseCount.n = [Dm.Home]::Loose($nameRows) }; $looseCount.n }
function Set-Badge([string]$Name, [string]$Text, [string]$Tip) { if ($badge[$Name] -cne "$Text|$Tip") { $badge[$Name] = "$Text|$Tip"; $b = $ui["Nav$Name"]; [Windows.Automation.AutomationProperties]::SetItemStatus($b, $Text); $b.ToolTip = $(if ($Tip) { $Tip }) } }
function Update-Badges {
    $n = Get-ToLink; Set-Badge 'Clinics' $(if ($n) { N $n }) $(if ($n) { "$(Plural $n 'clinic name') to link" }); $n = if ($cat) { $cat.Broken + $cat.Undecided } else { 0 }; Set-Badge 'Problem' $(if ($n) { N $n }) $(if ($n) { @($(if ($cat.Broken) { Plural $cat.Broken 'broken file' }), $(if ($cat.Undecided) { "$(Plural $cat.Undecided 'file') with the same ID to choose from" }) | Where-Object { $_ }) -join ', ' }); $n = if ($cat) { $cat.Held } else { 0 }; Set-Badge 'Repair' $(if ($n) { N $n }) $(if ($n) { "$(Plural $n 'image') not complete" })
    $t = if ($send -and $send.Total -gt 0) { "$([int][Math]::Floor(100 * $send.Done / $send.Total)) %" }; Set-Badge 'Send' $t $(if ($t) { 'Images are being sent' }); $n = if ($cat -and $rep.Last) { $rep.Last.All.Wrong } else { 0 }; Set-Badge 'Verify' $(if ($n) { N $n }) $(if ($n) { "$(Plural $n 'image') missing in the PACS" })
}

# ---- overview
$ovCard = @{}; $ovDo = $null; $ovAltDo = $null; $ovSkip = @{}; $oldNames = @{ k = ''; j = $null }; $ovRing = 2.0 * [Math]::PI * 19.5 / 5
foreach ($t in @('Scan', 'Scan'), @('Clinics', 'Clinics'), @('Change', 'Change tags'), @('Send', 'Send'), @('Verify', 'Verify')) {
    $b = New-Object Windows.Controls.Button; $b.Style = $win.Resources['Tile']; $b.Tag = $t[0]; $b.Height = 106; $b.Margin = '0,0,8,8'; $d = New-Object Windows.Controls.DockPanel; $g = New-Object Windows.Controls.Grid; $g.Width = 44; $g.Height = 44; $g.Margin = '0,0,10,0'
    $e = @(foreach ($k in 'Line', 'Good') { $x = New-Object Windows.Shapes.Ellipse; $x.StrokeThickness = 5; $x.SetResourceReference([Windows.Shapes.Shape]::StrokeProperty, $k); [void]$g.Children.Add($x); $x }); $e[1].RenderTransformOrigin = '0.5,0.5'; $e[1].RenderTransform = New-Object Windows.Media.RotateTransform -90
    $p = New-Object Windows.Controls.TextBlock; $p.HorizontalAlignment = 'Center'; $p.VerticalAlignment = 'Center'; $p.FontSize = 11.5; [void]$g.Children.Add($p)
    $s = New-Object Windows.Controls.StackPanel; $s.Height = 82; $n = New-Object Windows.Controls.TextBlock; $n.Text = $t[1]; $n.FontWeight = 'SemiBold'; $n.VerticalAlignment = 'Center'; [void]$d.Children.Add($g); [void]$d.Children.Add($n); $x = New-Object Windows.Controls.TextBlock; $x.FontSize = 12.5; $x.MaxHeight = 34; $x.Margin = '0,4,0,0'; $x.TextTrimming = 'CharacterEllipsis'; [void]$s.Children.Add($d); [void]$s.Children.Add($x)
    $b.Content = $s; $b.Add_Click({ Show-Page $this.Tag }); [void]$ui.OvSteps.Children.Add($b); $ovCard[$t[0]] = @{ b = $b; r = $e[1]; p = $p; t = $x; n = $t[1]; w = $n; g = $g }
}
# Part: 0-1, or below zero when it is not known. Ink: colour of the text
function Set-Step([string]$k, [double]$Part, [string]$Text, [string]$Ink = 'Mut') {
    $c = $ovCard[$k]; $p = if ($Part -lt 0) { '-' } elseif ($Part -ge 1) { [string][char]0x2713 } else { "$([int][Math]::Floor(100 * $Part)) %" }; $key = "$p|$Text|$Ink|$([int]($Part * 200))"; if ($c.key -ceq $key) { return }; $c.key = $key
    $c.p.Text = $p; Set-Ink $c.p $(if ($Part -ge 1) { 'Good' } else { 'Ink' }); $c.p.FontSize = if ($Part -ge 1) { 17 } else { 11.5 }; $c.t.Text = $Text; $c.b.ToolTip = $Text; Set-Ink $c.t $Ink; Set-Vis $c.r ($Part -gt 0); if ($Part -gt 0) { $a = New-Object Windows.Media.DoubleCollection; $a.Add($ovRing * [Math]::Min(1, $Part)); $a.Add(1000); $c.r.StrokeDashArray = $a }
    [Windows.Automation.AutomationProperties]::SetName($c.b, "$($c.n), $(if ($Part -lt 0) { 'not known yet' } else { "$([int][Math]::Floor(100 * [Math]::Min(1, $Part))) percent" }). $Text")
}
# Images that would be sent with the old clinic name. Counted in the background, once for every change
function Read-OldNames {
    if (-not $cat -or $cfg.one -or $send) { return }; $k = "$catV $($board.Version) $(if ($state) { $state.Rep.Changes })"; if ($k -eq $oldNames.k -or $looks.oldnames) { return }; $script:oldNames.k = $k
    Start-Look 'oldnames' (New-Object Dm.OldNames($cat, $board.Map)) { param($j) $script:oldNames.j = $j; if ('Overview', 'Send' -contains $page) { Update-Page } }
}
function Clear-Skips { $ovSkip.Clear(); $oldNames.k = ''; $oldNames.j = $null }
# The one thing to do now. t title, d text, go button, do what it does, alt and altDo another way
# Images that wait for the user and are not among those that can be sent. '' when there are none
function Get-WaitText { if (-not $cat) { return '' }; $u = $cat.Undecided; $p = $cat.Held; @($(if ($u) { "$(Plural $u 'file') with the same ID as another image $(if ($u -eq 1) { 'waits' } else { 'wait' }) for your choice." }), $(if ($p) { "$(Plural $p 'image') $(if ($p -eq 1) { 'is' } else { 'are' }) not complete and $(if ($p -eq 1) { 'waits' } else { 'wait' }) for your choice." }) | Where-Object { $_ }) -join ' ' }
function Show-Partial { Show-Page 'Repair'; $rp.other = $null; $rp.dir = ''; $rp.tab = 3; $rp.btn[3].IsChecked = $true; Update-Page }
function Get-WaitStep([bool]$Skip) {
    $u = $cat.Undecided; $p = $cat.Held
    if ($u -and -not ($Skip -and $ovSkip.twin)) { return @{ t = "$(Plural $u 'file') with the same ID $(if ($u -eq 1) { 'waits' } else { 'wait' }) for your choice"; d = 'Different images have the same image ID. They are not sent before you have chosen.'; go = 'Choose...'; do = { Show-Files 'twin' }; alt = $(if ($Skip) { 'Skip' }); altDo = { $ovSkip.twin = $true; Update-Page } } }
    if ($p -and -not ($Skip -and $ovSkip.part)) { return @{ t = "$(Plural $p 'image') $(if ($p -eq 1) { 'is' } else { 'are' }) not complete"; d = 'A part of the picture is missing after the repair. They are not sent before you have said yes.'; go = 'Look at them...'; do = { Show-Partial }; alt = $(if ($Skip) { 'Skip' }); altDo = { $ovSkip.part = $true; Update-Page } } }
}
function Get-NextStep {
    $v = $rep.Last; $a = if ($v) { $v.All }
    if (-not $cfg.mode -or -not $cfg.dicom) { return @{ t = 'Choose the DICOM folder'; d = 'The program asks what it may do with the files, and where they are.'; go = 'Start'; do = { Show-Guide 1 } } }
    if ($job -is [Dm.LoadJob]) { return @{ t = 'Opening the list of files...'; d = $cfg.dicom } }
    if (-not $cat) { if ($job -is [Dm.Scanner]) { return @{ t = 'The files are being scanned'; d = "$(N $job.Done) files read. The numbers are under Scan."; go = 'Show the scan'; do = { Show-Page 'Scan' } } }; return @{ t = 'Scan the files'; d = "Reads the files in $($cfg.dicom) and shows what is there. Nothing is changed."; go = 'Scan'; do = { Show-Page 'Scan'; Start-Scan } } }
    if (-not $cat.Images) { $w = Get-WaitStep $false; if ($w) { return $w }; return @{ t = 'No DICOM images here'; d = "Nothing in $($cfg.dicom) can be sent."; go = 'Change folder...'; do = { Show-Page 'Scan'; Invoke-Click $ui.ScanDir }; alt = $(if ($cat.Zips) { 'Unpack zipped studies' }); altDo = { Show-Files 'zip' } } }
    if ($send) { return @{ t = 'Images are being sent'; d = "$(N $send.Done) of $(N $send.Total) are done$(if ($send.Failed) { ", $(N $send.Failed) could not be sent" }). You can use the other pages meanwhile."; go = 'Show the sending'; do = { Show-Page 'Send' } } }
    if (-not $a) { return @{ t = 'Counting...'; d = '' } }
    if ($state -and $state.Hiding -eq 1) { $old = $fixes -and $fixes.Old; return @{ t = "Save the anonymised copies$(if ($old) { ' again' })"; d = $(if ($old) { $anonOld } else { 'Anonymise is on, and no image is sent before the copies are saved.' }); go = 'Open Change tags'; do = { Show-Anon } } }
    if ($a.Wrong) { return @{ t = "$(Plural $a.Wrong 'image') $(if ($a.Wrong -eq 1) { 'is' } else { 'are' }) missing in the PACS"; d = 'They were sent, but the PACS does not have them or has something else. Send them again. They are compared again after that.'; go = "Send $(Plural $a.Wrong 'image') again..."; do = { Start-Again }; alt = 'Show them'; altDo = { Show-Report 'missing' } } }
    if (-not $a.Sent) {
        if ($cat.Zips -and -not $ovSkip.zip) { return @{ t = "Unpack $(Plural $cat.Zips 'archive')"; d = 'Images inside archives are not sent before they are unpacked.'; go = 'Unpack zipped studies'; do = { Show-Files 'zip' }; alt = 'Skip'; altDo = { $ovSkip.zip = $true; Update-Page } } }
        $n = Get-ToLink; if ($n -and -not $ovSkip.names) { return @{ t = "Link $(Plural $n 'clinic name')"; d = "$(if ($board.Suggestions) { 'The program suggests which ones belong together.' } else { 'They were found in the files.' }) A name that is not linked counts as a clinic of its own."; go = 'Match names'; do = { Show-Page 'Clinics' }; alt = 'Skip'; altDo = { $ovSkip.names = $true; Update-Page } } }
        $o = $oldNames.j; if ($o -and $o.Old -and -not $ovSkip.old -and $cfg.mode -ne 'read' -and -not $a.Held) { return @{ t = "$(Plural $o.Old 'image') $(if ($o.Old -eq 1) { 'has' } else { 'have' }) an old clinic name"; d = 'The names can be corrected before the images are sent. The PACS then gets the name of the clinic.'; go = 'Correct in the files...'; do = { Open-Correct }; alt = 'Skip'; altDo = { $ovSkip.old = $true; Update-Page } } }
    }
    if (-not $a.Sent) { $w = Get-WaitStep $true; if ($w) { return $w } }
    if ($a.Held -and $a.NotSent -le $a.Held) { return @{ t = "$(Plural $a.Held 'image') $(if ($a.Held -eq 1) { 'waits' } else { 'wait' }) for a correction"; d = 'Images are never sent with values that should have been corrected.'; go = 'Finish corrections'; do = { Request-Finish }; alt = 'Show on Send'; altDo = { Show-Page 'Send' } } }
    if ($a.NotSent) {
        if (-not (Get-PacsAt)) { return @{ t = 'Fill in the PACS'; d = "$(Plural $a.NotSent 'image') $(if ($a.NotSent -eq 1) { 'is' } else { 'are' }) ready. The program needs the address of the PACS."; go = 'Fill in the PACS'; do = { Show-Settings 'Pacs' 'Overview' } } }
        $all, $sent, $err = $board.Sum($cfg.one); $left = $all - $sent; if ($left -gt 0) { return @{ t = "Send $(Plural $left 'image')"; d = "$(if ($err) { "$(Plural $err 'image') could not be sent the last time. " })The connection and the files are checked first. You see what will happen before anything is sent."; go = $(if ($sent) { 'Continue sending...' } else { 'Check and send...' }); do = { Show-Page 'Send'; Invoke-Click $ui.SendGo } } }
        if (-not $a.Unchecked) { return @{ t = 'All chosen clinics are sent'; d = "$(Plural $a.NotSent 'image') $(if ($a.NotSent -eq 1) { 'belongs' } else { 'belong' }) to clinics that are not ticked under Send."; go = 'Choose clinics'; do = { Show-Page 'Send' } } }
    }
    if ($a.Unchecked) { return @{ t = 'Compare with the PACS'; d = "$(Plural $a.Unchecked 'sent image') $(if ($a.Unchecked -eq 1) { 'has' } else { 'have' }) not been compared. The program asks the PACS for each study, and nothing is changed there."; go = 'Compare'; do = { Show-Page 'Verify'; $ui.VerTab.IsChecked = $true; Start-Compare $null } } }
    if ($a.Values) { return @{ t = "$(Plural $a.Values 'image') $(if ($a.Values -eq 1) { 'has' } else { 'have' }) other values in the PACS"; d = 'The images are there, but the patient ID, the name or a date is not the same as here. Correct them in the PACS, or delete them there and compare again.'; go = 'Show the studies'; do = { Show-Report 'missing' } } }
    $w = Get-WaitStep $false; if ($w) { return $w }
    if ($v.LeftOut) { return @{ t = 'All chosen clinics are sent'; d = "$(Plural $v.LeftOut 'image') $(if ($v.LeftOut -eq 1) { 'belongs' } else { 'belong' }) to clinics that are not ticked under Send."; go = 'Choose clinics'; do = { Show-Page 'Send' } } }
    @{ t = 'Everything is done'; d = "All images are sent and confirmed.$(if ($cat.Broken) { " $(Plural $cat.Broken 'broken file') cannot be sent." })$(if ($cat.Zips) { " $(Plural $cat.Zips 'archive') $(if ($cat.Zips -eq 1) { 'is' } else { 'are' }) not unpacked." })"; go = 'Show the report'; do = { Show-Report '' }; ok = $true }
}
# What runs beside the archive: PACS to PACS and Auto send. '' when nothing does
function Get-Beside {
    $bad = 0; $run = 0; $wait = 0; foreach ($l in $lanes.Values) { $bad += $l.Problems; if (-not $l.Paused) { if ($l.Mood -eq 'run') { $run++ } else { $wait++ } } }
    @($(if ($job -is [Dm.RelayJob]) { "PACS to PACS $(if ($job.Paused) { 'is paused' } else { 'is running' }): $(N $job.StudiesDone) of $(Plural $job.Studies 'study') done." } elseif ($job -is [Dm.RelayRead]) { 'PACS to PACS reads the list of studies.' }), $(if ($wait) { 'Auto send waits. The reason is on its page.' } elseif ($run) { 'Auto send is running.' }), $(if ($bad) { "Auto send has $(Plural $bad 'problem')." }) | Where-Object { $_ }) -join ' '
}
function Update-Overview {
    if (-not $ui.OvGrid.ItemsSource) { $ui.OvGrid.ItemsSource = $rep.Clinics }; Read-Report; Read-OldNames; $v = $rep.Last; $a = if ($v -and $cat) { $v.All }; $s = Get-NextStep; $script:ovDo = $s.do; $script:ovAltDo = $s.altDo; $ui.OvT.Text = $s.t; $ui.OvD.Text = "$($s.d) $(Get-Beside)".Trim(); Set-Ink $ui.OvT $(if ($s.ok) { 'Good' } else { 'Ink' }); Set-Vis $ui.OvD ([bool]$ui.OvD.Text); Set-Vis $ui.OvGo ([bool]$s.go); Set-Vis $ui.OvAlt ([bool]$s.alt); if ($s.go) { $ui.OvGo.Content = $s.go }; if ($s.alt) { $ui.OvAlt.Content = $s.alt }
    if ($cat) { Set-Step 'Scan' 1 $(if ($cat.Broken) { Plural $cat.Broken 'broken file' } else { Plural $cat.Images 'image' }) $(if ($cat.Broken) { 'Warn' } else { 'Mut' }) } elseif ($job -is [Dm.Scanner]) { Set-Step 'Scan' $(if ($job.Listed -and $job.Found) { [Math]::Min(0.99, $job.Done / $job.Found) } else { 0 }) "$(N $job.Done) files read" } else { Set-Step 'Scan' 0 'Not scanned yet' }
    if (-not $cat) { foreach ($k in 'Clinics', 'Change', 'Send', 'Verify') { Set-Step $k -1 'Not known yet' } } else {
        $n = Get-ToLink; if ($cfg.one) { Set-Step 'Clinics' 1 'Skipped, all in one group' } elseif (-not $nameRows.Count) { Set-Step 'Clinics' 1 'Nothing to link' } else { Set-Step 'Clinics' (($nameRows.Count - $n) / $nameRows.Count) $(if ($n) { "$(N $n) $(if ($n -eq 1) { 'name is' } else { 'names are' }) not linked" } else { "$(Plural $nameRows.Count 'name') linked" }) $(if ($n) { 'Warn' } else { 'Mut' }) }
        $o = $oldNames.j; $h = if ($state) { $state.NeedCount } else { 0 }; if ($h) { Set-Step 'Change' $(if ($a -and $a.Images) { [Math]::Max(0, [Math]::Min(0.99, 1 - $h / $a.Images)) } else { 0 }) "$(Plural $h 'image') $(if ($h -eq 1) { 'waits' } else { 'wait' })" 'Warn' } elseif ($cfg.one -or ($o -and -not $o.Old)) { Set-Step 'Change' 1 $(if ($o -and $o.Fixed) { "$(Plural $o.Fixed 'image') corrected" } else { 'Nothing to correct' }) } elseif ($o) { Set-Step 'Change' ($o.Fixed / ($o.Old + $o.Fixed)) "$(Plural $o.Old 'image') to correct" 'Warn' } else { Set-Step 'Change' -1 'Counting...' }
        if (-not $a) { foreach ($k in 'Send', 'Verify') { Set-Step $k -1 'Counting...' } } elseif (-not $a.Images) { foreach ($k in 'Send', 'Verify') { Set-Step $k -1 'No images' } } else {
            Set-Step 'Send' $(if ($a.Sent -ge $a.Images -and -not $a.Waits) { 1 } else { [Math]::Min(0.99, $a.Sent / $a.Images) }) $(if ($a.Errors) { "$(Plural $a.Errors 'image') could not be sent" } elseif (-not $a.Sent) { 'Nothing sent' } elseif ($a.NotSent) { "$(Plural $a.NotSent 'image') left" } elseif ($a.Waits) { "$(Plural $a.Waits 'image') $(if ($a.Waits -eq 1) { 'waits' } else { 'wait' })" } else { 'Everything is sent' }) $(if ($a.Errors) { 'Err' } else { 'Mut' })
            Set-Step 'Verify' $(if ($a.Right -ge $a.Images -and -not $a.Waits) { 1 } else { [Math]::Min(0.99, $a.Right / $a.Images) }) $(if ($a.Wrong) { "$(N $a.Wrong) missing in the PACS" } elseif (-not $a.Sent -and -not $a.Right) { 'Nothing to check yet' } elseif ($a.Unchecked) { "$(Plural $a.Unchecked 'image') not checked" } elseif ($a.Values) { "$(N $a.Values) with other values" } elseif ($a.Right -ge $a.Images -and -not $a.Waits) { 'Everything is in the PACS' } else { 'All that is sent is there' }) $(if ($a.Wrong -or $a.Values) { 'Err' } else { 'Mut' })
        }
    }
    Set-Vis $ui.OvClin ([bool]$cat -and $cat.Images -gt 0 -and $rep.Clinics.Count -gt 0)
}
$ui.OvGo.Add_Click({ if ($script:ovDo) { & $script:ovDo } }); $ui.OvAlt.Add_Click({ if ($script:ovAltDo) { & $script:ovAltDo } }); $ui.OvRep.Add_Click({ Show-Report '' })
function Show-Report([string]$What) { $ui.RepTab.IsChecked = $true; Show-Page 'Verify'; if ($What -eq 'missing') { $script:repClinic = ''; $ui.RepShow.SelectedIndex = 1 } else { $ui.RepShow.SelectedIndex = 0 }; Update-Page }
# Change tags with the clinic names ticked
function Open-Correct { if ($cfg.mode -eq 'read') { Show-Error 'Read-only does not save copies. Change the access to Edit copies only first, at the bottom of the menu.'; return }; if (-not $ui.ChClinic.IsChecked) { $ui.ChClinic.IsChecked = $true; $cfg.clinicTag = $true; $script:edit = $null; Save-Config }; Show-Page 'Change' }

# ---- the buttons of one clinic, in the overview and in the report
$sendOnly = $null   # only this clinic or this study is sent: @{ name; clinic; names; study }
function Get-SendList { if ($sendOnly) { [Dm.Home]::Part($board, $cat, $cfg.one, $cfg.rae.Trim(), "$($sendOnly.clinic)", $sendOnly.names, "$($sendOnly.study)") } else { $board.ToSend($cfg.one, $cfg.rae.Trim()) } }
function Get-ClinicNames([string]$Clinic) { , [string[]]@(foreach ($k in $board.Map.GetEnumerator()) { if ($k.Value -ceq $Clinic) { $k.Key } }) }
function Send-Only($What) { if ($send) { Show-Error 'Images are being sent already. Wait until that is done, or stop it first.'; return }; if ($job) { Show-Error 'Wait until the job is done, or stop it first.'; return }; $script:sendOnly = $What; $script:onlyFailed = $false; $script:sendBytes = 0; $ui.SendTab0.IsChecked = $true; Show-Page 'Send'; Start-Check $true }
function Invoke-ClinicButton([string]$Do, $Row) {
    $whole = $Row.Total -or $cfg.one
    switch ($Do) {
        'rest' { if ($whole) { Show-Page 'Send'; Invoke-Click $ui.SendGo } else { Send-Only @{ name = $Row.Name; clinic = $Row.Name; names = $null; study = '' } } }
        'verify' { Show-Page 'Verify'; $ui.VerTab.IsChecked = $true; if ($whole) { Start-Compare $null } else { $l = $cat.For((Get-ClinicNames $Row.Name)); Start-Compare $l } }
        'wrong' { $ui.RepTab.IsChecked = $true; Show-Page 'Verify'; $script:repClinic = if ($whole) { '' } else { $Row.Name }; $ui.RepShow.SelectedIndex = 1; Update-Page }
        'errors' { $ui.SendTab0.IsChecked = $true; Show-Page 'Send'; $script:errClinic = if ($whole) { '' } else { $Row.Name }; $script:sendFiles = $true; Update-Page }
    }
}
$errClinic = ''
foreach ($g in $ui.OvGrid, $ui.RepClin) { $g.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { param($s, $e) $b = $e.OriginalSource; if ($b -is [Windows.Controls.Button] -and $b.DataContext -is [Dm.ReportRow]) { $e.Handled = $true; Invoke-ClinicButton "$($b.Tag)" $b.DataContext } }) }
# A click on the row that is open closes it
foreach ($g in $ui.OvGrid, $ui.RepClin) { $g.Add_PreviewMouseLeftButtonDown({ $x = $_.OriginalSource; while ($x -and $x -isnot [Windows.Controls.DataGridRow]) { if ($x -is [Windows.Controls.Button] -or $x -isnot [Windows.Media.Visual]) { return }; $x = [Windows.Media.VisualTreeHelper]::GetParent($x) }; if ($x -and $x.IsSelected) { $_.Handled = $true; $this.SelectedItem = $null } }) }

# ---- the clinics on Send, in the common list
New-FileList 'clin' $ui.ClinPlace @(@{ h = 'Clinic'; b = 'Name'; w = '2*'; s = 'Path' }, @{ h = 'AE title'; b = 'Ae'; w = '1.2*'; s = 'Detail' }, @{ h = 'Images'; b = 'CountText'; w = 100; s = 'Count' }, @{ h = 'Status'; b = 'Extra'; w = '*'; s = 'Extra' }) @{ Kinds = 'All clinics'; Search = 'Search clinic or AE title'; Changed = { Sync-ClinicTicks }; Double = { param($Row) Show-ClinicAe $ui.SendGrid @($Row) }; None = 'No clinic matches the search.' }
$ui.SendGrid = $fileLists.clin.G; $clinSet = New-Object Windows.Controls.Button; $clinSet.Margin = '8,0,0,0'; [void]$fileLists.clin.More.Children.Add($clinSet); $fileLists.clin.K.Width = 190
[Windows.Automation.AutomationProperties]::SetName($ui.SendGrid, 'Clinics to send'); [Windows.Automation.AutomationProperties]::SetName($fileLists.clin.Q, 'Search clinics'); [Windows.Automation.AutomationProperties]::SetName($fileLists.clin.K, 'Clinics to show')
$clinKey = ''; $aeBusy = $false
function Update-ClinicList {
    $f = $fileLists.clin; $p = $f.list; $d = $cfg.rae.Trim(); $script:aeBusy = $true
    try {
        if (-not $clinicRows.Count) { if ($p) { Set-FileList 'clin' $null }; $f.None.Text = if ($cat) { 'No clinics were found.' } else { '' } }
        elseif (-not $p -or -not [Dm.ClinicText]::Same($p, $clinicRows, (Get-LooseParts))) { Set-FileList 'clin' ([Dm.ClinicText]::Make($clinicRows, $d, (Get-LooseParts))) }
        else { $p.Text.FromBoard($p); $p.Text.Def = $d; $p.Refresh(); $f.H.IsChecked = $p.AllOn }
    } finally { $script:aeBusy = $false }; $script:clinKey = ''; Update-ClinicButton
}
function Get-ClinicTicked { $f = $fileLists.clin; if ($f.list) { , $f.list.Text.Chosen($f.list) } else { , @() } }
function Update-ClinicButton { $n = (Get-ClinicTicked).Count; $clinSet.Content = "Set AE title for $(Plural $n 'clinic')..."; $clinSet.IsEnabled = $n -gt 0 -and -not $send; Set-Vis $clinSet ($clinicRows.Count -gt 1); Set-Vis $fileLists.clin.Bar ($clinicRows.Count -gt 1) }
function Sync-ClinicTicks { if ($script:aeBusy -or -not $fileLists.clin.list) { return }; if (-not $fileLists.clin.list.Text.ToBoard($fileLists.clin.list, $board)) { Update-ClinicButton } }
function Show-ClinicAe($Button, $Rows) { if ($send) { Show-Error 'Stop the sending before you change AE titles.'; return }; $script:aeRows = @(foreach ($r in $Rows) { if ($r -is [Dm.PickRow]) { $fileLists.clin.list.Text.Row($r.Rec) } else { $r } }); Show-Pick $Button { param($t) [Dm.ClinicText]::SetAe($board, [Dm.ClinicRow[]]$script:aeRows, $t); [void](Sync-Titles); Update-ClinicKinds } }
# The filter counts how many have a title of their own
function Update-ClinicKinds { $script:aeBusy = $true; try { Set-FileList 'clin' ([Dm.ClinicText]::Make($clinicRows, $cfg.rae.Trim(), (Get-LooseParts))) } finally { $script:aeBusy = $false }; Update-Page }
$clinSet.Add_Click({ Show-ClinicAe $clinSet (Get-ClinicTicked) })
$ui.SendGrid.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { param($s, $e) $b = $e.OriginalSource; if ($b -is [Windows.Controls.Button] -and $b.Tag -is [Dm.PickRow]) { $e.Handled = $true; Show-ClinicAe $b @($b.Tag) } })
function Set-ClinicMenu($l, $Row) {
    $m = $l.G.ContextMenu; $m.Items.Clear(); $rows = if ($Row.On -eq $true) { Get-ClinicTicked } else { , @($l.list.Text.Row($Row.Rec)) }; $n = @($rows).Count; $some = if ($n -gt 1) { " ($(N $n))" }; $one = $l.list.Text.Row($Row.Rec)
    Add-FileMenu $m "Set AE title$some..." { param($r) Show-ClinicAe $ui.SendGrid $r } $rows (-not $send); Add-FileMenu $m "Use the default AE title$some" { param($r) [Dm.ClinicText]::SetAe($board, [Dm.ClinicRow[]]$r, ''); Update-ClinicKinds } $rows (-not $send -and @($rows | Where-Object Ae).Count -gt 0); [void]$m.Items.Add((New-Object Windows.Controls.Separator))
    Add-FileMenu $m "Send only $($one.Name)..." { param($r) Send-Only @{ name = $r.Name; clinic = $r.Name; names = $null; study = '' } } $one (-not $send -and -not $job -and $one.Sent -lt $one.Files); if ($one.Errors) { Add-FileMenu $m 'Show errors' { param($r) $script:errClinic = $r.Name; $script:sendFiles = $true; Update-Page } $one }; Add-FileMenu $m 'Copy name' { param($r) try { [Windows.Clipboard]::SetText($r.Name) } catch { Show-Error 'Another program is using the clipboard. Try again.' } } $one
}
$fileLists.clin.opt.OwnMenu = { param($l, $Row) Set-ClinicMenu $l $Row }
# Parts of a split name that nobody has linked go to the default AE title, so it is said here
$looseParts = @{ k = ''; h = $null }
function Get-LooseParts { $k = "$($board.Version) $($board.Age) $($nameRows.Count)"; if ($k -ne $looseParts.k -or $null -eq $looseParts.h) { $looseParts.k = $k; $looseParts.h = $board.LooseParts() }; return , $looseParts.h }
function Update-Parts {
    $h = Get-LooseParts; $n = 0; if ($h.Count -and $cat -and -not $cfg.one -and -not $script:sendFiles -and -not $send) { foreach ($c in $clinicRows) { if ($c.On -and -not $c.Ae -and $h.Contains($c.Name)) { $n++ } } }; Set-Vis $ui.SendPart ($n -gt 0)
    if ($n) { $d = $cfg.rae.Trim(); $ui.PartT.Text = "$(if ($n -eq 1) { '1 part of a split name is' } else { "$(N $n) parts of split names are" }) not linked to a clinic. $(if ($d) { "$(if ($n -eq 1) { 'It goes' } else { 'They go' }) to $d, the default AE title." } else { "$(if ($n -eq 1) { 'It is' } else { 'They are' }) not sent without an AE title." })" }
}
$ui.PartGo.Add_Click({ Show-Page 'Clinics' })
function Update-Old { Update-Parts; Read-OldNames; $o = $oldNames.j; $n = if ($o -and $cat -and -not $cfg.one -and -not $script:sendFiles -and -not $send -and -not $state.NeedCount) { $o.Old } else { 0 }; Set-Vis $ui.SendOld ($n -gt 0); if ($n) { $ui.OldT.Text = "$(Plural $n 'image') $(if ($n -eq 1) { 'has' } else { 'have' }) an old clinic name in the file. $(if ($n -eq 1) { 'It is' } else { 'They are' }) sent with that name."; Set-Vis $ui.OldGo ($cfg.mode -ne 'read') } }
$ui.OldGo.Add_Click({ Open-Correct })

# ---- the check before sending: a way on for each line, and check again
$checkWays = @(
    @('^Archives$', 'Unpack', { Show-Files 'zip' }), @('^Files$', 'Show them', { Show-Files 'broken' }), @('^Clinic suggestions$', 'Go to Clinics', { Show-Page 'Clinics' }), @('^Clinic names in the files$', 'Go to Change tags', { Open-Correct }), @('^Corrections$', 'Finish corrections', { Request-Finish })
    @('^Same ID', 'Show them', { Show-Files 'twin' }), @('^Images that are not complete$', 'Show them', { Show-Partial }), @('^AE titles$', 'Show them', { $fileLists.clin.Q.Text = ''; $l = $fileLists.clin; foreach ($i in $l.K.Items) { if ($i.Tag -ceq [Dm.ClinicText]::NoOwn) { $l.K.SelectedItem = $i } }; Show-Page 'Send' }), @('^Encryption$', 'PACS settings', { Show-Settings 'Pacs' 'Send' }), @('^PACS', 'PACS settings', { Show-Settings 'Pacs' 'Send' }), @('^DICOM folder$', 'Go to Scan', { Show-Page 'Scan' })
)
function New-CheckWay($c) { foreach ($w in $checkWays) { if ($c.Text -match $w[0]) { $b = New-Object Windows.Controls.Button; $b.Content = $w[1]; $b.Tag = $w[2]; $b.Style = $win.Resources['Link']; $b.VerticalAlignment = 'Top'; $b.Margin = '10,0,0,0'; $b.Padding = '4,0'; $b.Height = 26; $b.Add_Click({ $x = $this.Tag; Close-Ask; & $x }); return $b } } }
function New-CheckSum([string]$Text) { $g = New-Object Windows.Controls.DockPanel; $g.Margin = '0,0,0,8'; $b = New-Object Windows.Controls.Button; $b.Content = 'Check again'; $b.Style = $win.Resources['Link']; $b.Height = 26; $b.Padding = '4,0'; $b.VerticalAlignment = 'Top'; $b.Add_Click({ Close-Ask; Start-Check $true }); [Windows.Controls.DockPanel]::SetDock($b, 'Right'); $t = New-Object Windows.Controls.TextBlock; $t.Text = $Text; $t.FontWeight = 'SemiBold'; $t.VerticalAlignment = 'Center'; [void]$g.Children.Add($b); [void]$g.Children.Add($t); $g }
# The clinic for the trial round can be another one than the program suggests
function New-TrialBox {
    if (@($trialFits).Count -lt 2) { return }; $p = New-Object Windows.Controls.DockPanel; $p.Margin = '0,2,0,6'; $t = New-Object Windows.Controls.TextBlock; $t.Text = 'Clinic to try with'; $t.VerticalAlignment = 'Center'; $t.Margin = '0,0,12,0'; [void]$p.Children.Add($t); $c = New-Object Windows.Controls.ComboBox; [Windows.Automation.AutomationProperties]::SetName($c, 'Clinic to try with'); $at = 0; $i = 0
    foreach ($f in $trialFits) { $x = New-Object Windows.Controls.ComboBoxItem; $x.Content = "$($f.Key), $(Plural $f.Value 'image')"; $x.Tag = $f.Key; [void]$c.Items.Add($x); if ($f.Key -ceq $trialPick.Clinic) { $at = $i }; $i++ }; $c.SelectedIndex = $at
    $c.Add_SelectionChanged({ $n = "$($this.SelectedItem.Tag)"; if (-not $n -or $n -ceq $trialPick.Clinic) { return }; $ui.AskAlt.IsEnabled = $false; $j = New-Object Dm.TrialFind($cat, $trialList, $board.Map, $nameRows, $cfg.one); $j.Want = $n; Start-Look 'trial' $j { param($j) $ui.AskAlt.IsEnabled = $true; if ($j.Pick) { $script:trialPick = $j.Pick; $trialText.Text = Get-TrialText; $ui.AskAlt.Content = Get-TrialName } } }); [void]$p.Children.Add($c); $p
}
function Get-TrialText { $p = $trialPick; "First time? Try with $(if ($p.Whole) { $p.Clinic } else { "a part of $($p.Clinic)" }): $(Plural $p.Images 'image') in $(Plural $p.Studies 'study'), $(Size $p.Bytes). They are sent now and compared with the PACS at once." }
function Get-TrialName { if ($trialPick.Whole) { 'Send one small clinic first' } else { 'Send a few studies first' } }

# ---- search at the top. The answer comes from the list in memory
$finding = $false; $findAt = 0; $findHint = 'Search by patient, patient ID, owner, clinic, study date (2024, 2024-03 or 2024-03-14), accession number or study UID. Several words narrow the search. Descriptions and file names cannot be searched here.'
function Close-Find([switch]$Keep) { $script:finding = $false; $script:findAt = 0; if ($looks.find) { $looks.find.j.Stop = $true; $looks.Remove('find') }; if ($looks.dbfind) { $looks.dbfind.j.Stop = $true; $looks.Remove('dbfind') }; if (-not $Keep) { $ui.TopQ.Text = '' }; Set-Vis $ui.Finds $false; $ui.FiGrid.ItemsSource = $null }
# First the folder that is open, from memory. With a database also the other folders in it, a moment later
$findDb = @{ q = ''; rows = $null; far = 0; e = '' }
function Test-FindDb { [bool]($cfg.sqlon -and -not $sqlKeyBad) }
function Start-Find {
    $q = $ui.TopQ.Text.Trim(); if (-not $q) { Close-Find -Keep; return }; $script:finding = $true; Set-Vis $ui.Finds $true; $db = Test-FindDb; $findDb.q = $q; $findDb.rows = $null; $findDb.far = 0; $findDb.e = ''; $script:found = $null
    if (-not $cat) { $ui.FiGrid.ItemsSource = $null; Set-Vis $ui.FiGrid $false; $ui.FiNone.Text = if ($db) { 'Searching...' } else { Get-Need }; Set-Vis $ui.FiNone $true; Update-Find; if ($db) { Start-FindDb $q }; return }
    if (-not $ui.FiGrid.ItemsSource) { $ui.FiNone.Text = 'Searching...'; Set-Vis $ui.FiNone $true; Set-Vis $ui.FiGrid $false }
    Start-Look 'find' (New-Object Dm.SearchJob($cat, $q, $(if (-not $cfg.one) { $board.Map }), 500)) { param($j) if (-not $finding -or $j.Query -cne $findDb.q) { return }; $script:found = $j; Show-Found }
    if ($db) { Start-FindDb $q }
}
function Start-FindDb([string]$q) { $findDb.busy = $q; Start-Look 'dbfind' (New-Object Dm.SqlFindJob((New-SqlAt), $q, 0, 200)) { param($j) if ($finding -and $findDb.busy -ceq $findDb.q) { $findDb.rows = $j.Rows; $findDb.e = "$($j.Error)"; if ($found -or -not $cat) { Show-Found } } } }
function Show-Found {
    $old = $ui.FiGrid.SelectedItem; $mine = $null; if ($found) { $mine = $found.Rows }; $l = [Dm.HitRow]::Join($mine, $findDb.rows, $(if ($cat) { $cfg.dicom } else { '' })); $findDb.far = $l.Count - $(if ($found) { $found.Rows.Count } else { 0 }); $ui.FiGrid.ItemsSource = $l; $n = $l.Count -gt 0; Set-Vis $ui.FiGrid $n; Set-Vis $ui.FiNone (-not $n); $ui.FiNone.Text = "No study matches `"$($findDb.q)`".`n`n$findHint$(if ($findDb.e) { "`n`nThe database could not be searched. $($findDb.e)" })"
    if ($n) { if ($old -and $l.Contains($old)) { $ui.FiGrid.SelectedItem = $old } else { $ui.FiGrid.SelectedIndex = 0; $ui.FiGrid.ScrollIntoView($l[0]) } }; Update-Find
}
function Update-Find {
    $r = $ui.FiGrid.SelectedItem; $on = $r -is [Dm.HitRow]; $far = $on -and $r.Far; foreach ($k in 'FiDir', 'FiTags', 'FiSend') { Set-Vis $ui[$k] ($on -and -not $far) }; Set-Vis $ui.FiOpen $far; $here = if ($found) { $found.Found } else { 0 }
    $ui.FiMsg.Text = if (-not $on) { '' } elseif ($far) { "Found in $($r.Archive)" } else { "$(Plural $here 'study')$(if ($findDb.far) { ", and $(N $findDb.far) in other folders" }).$(if ($found -and $here -gt $found.Rows.Count) { " The newest $(N $found.Rows.Count) are shown. Write more to narrow it down." })$(if ($findDb.e) { ' The database could not be searched.' })" }; $ui.FiMsg.ToolTip = if ($on -and $far) { $ui.FiMsg.Text } elseif ($findDb.e) { $findDb.e }
    if ($far) { $ui.FiOpen.IsEnabled = -not $send -and -not $job } elseif ($on) { $ui.FiSend.Content = if ($r.Left) { "Send $(Plural $r.Left 'image')..." } else { 'Sent' }; $ui.FiSend.IsEnabled = $r.Left -gt 0 -and -not $send -and -not $job; $ui.FiDir.IsEnabled = [bool]$r.First; $ui.FiTags.IsEnabled = -not $job -and [bool]$r.First }
}
function Open-FoundFolder { $r = $ui.FiGrid.SelectedItem; if (-not $r -or -not $r.Far -or $send -or $job) { return }; Close-Find; Request-Dicom $r.Archive }
$ui.FiOpen.Add_Click({ Open-FoundFolder })
$found = $null; $ui.TopQ.Add_TextChanged({ $t = $ui.TopQ.Text.Trim(); if (-not $t) { if ($finding) { Close-Find -Keep }; return }; $script:findAt = $script:tickN + 2 })
$ui.TopQ.Add_PreviewKeyDown({ if ($_.Key -eq 'Escape') { $_.Handled = $true; Close-Find } elseif ($_.Key -eq 'Return') { $_.Handled = $true; $script:findAt = 0; Start-Find } elseif ($_.Key -eq 'Down' -and $ui.FiGrid.Items.Count) { $_.Handled = $true; [void]$ui.FiGrid.Focus(); $c = $ui.FiGrid.ItemContainerGenerator.ContainerFromIndex([Math]::Max(0, $ui.FiGrid.SelectedIndex)); if ($c) { [void]$c.MoveFocus((New-Object Windows.Input.TraversalRequest ([Windows.Input.FocusNavigationDirection]::Next))) } } })
$ui.FiGrid.Add_SelectionChanged({ Update-Find })
function Open-FoundTags { $r = $ui.FiGrid.SelectedItem; if ($r -and $r.Far) { Open-FoundFolder; return }; if (-not $r -or $job) { return }; Start-Look 'foundtags' (New-Object Dm.StudyFiles($cat, $r.Study)) { param($j) if (-not $j.Recs.Count) { return }; Close-Find; Set-TagFiles $j.Recs $cfg.dicom $(if ($j.Recs.Count -eq 1) { $j.Recs[0].Path } else { $j.Recs[0].Dir }); Show-Page 'Tags' } }
function Send-Found { $r = $ui.FiGrid.SelectedItem; if (-not $r -or -not $r.Left) { return }; $w = @{ name = "$(if ($r.Patient) { $r.Patient } elseif ($r.PatientId) { $r.PatientId } else { 'one study' })$(if ($r.Date) { ", $($r.Date)" })"; clinic = ''; names = [string[]]$r.InFiles; study = $r.Study }; Close-Find; Send-Only $w }
$ui.FiTags.Add_Click({ Open-FoundTags }); $ui.FiDir.Add_Click({ $r = $ui.FiGrid.SelectedItem; if ($r -and $r.First) { Show-InFolder $r.First.Path } }); $ui.FiSend.Add_Click({ Send-Found })
$ui.FiGrid.Add_MouseDoubleClick({ $x = $_.OriginalSource; while ($x -is [Windows.Media.Visual] -and $x -isnot [Windows.Controls.DataGridRow]) { $x = [Windows.Media.VisualTreeHelper]::GetParent($x) }; if ($x -is [Windows.Controls.DataGridRow]) { Open-FoundTags } }); $ui.FiGrid.Add_PreviewKeyDown({ if ($_.Key -eq 'Return') { $_.Handled = $true; Open-FoundTags } elseif ($_.Key -eq 'Escape') { $_.Handled = $true; Close-Find; [void]$ui.TopQ.Focus() } })
$m = New-Object Windows.Controls.ContextMenu; $ui.FiGrid.ContextMenu = $m
$ui.FiGrid.Add_ContextMenuOpening({ $x = $_.OriginalSource; while ($x -is [Windows.Media.Visual] -and $x -isnot [Windows.Controls.DataGridRow]) { $x = [Windows.Media.VisualTreeHelper]::GetParent($x) }; if ($x -is [Windows.Controls.DataGridRow]) { $ui.FiGrid.SelectedItem = $x.Item } elseif ($_.CursorLeft -ge 0) { $_.Handled = $true; return }; $r = $ui.FiGrid.SelectedItem; if (-not $r) { $_.Handled = $true; return }
        $m = $ui.FiGrid.ContextMenu; $m.Items.Clear(); if ($r.Far) { Add-FileMenu $m 'Open this folder...' { Open-FoundFolder } $r $ui.FiOpen.IsEnabled; return }; Add-FileMenu $m 'DICOM tag editor' { Open-FoundTags } $r $ui.FiTags.IsEnabled; Add-FileMenu $m 'Show in folder' { Invoke-Click $ui.FiDir } $r $ui.FiDir.IsEnabled; Add-FileMenu $m "$($ui.FiSend.Content)" { Send-Found } $r $ui.FiSend.IsEnabled; [void]$m.Items.Add((New-Object Windows.Controls.Separator)); Add-FileMenu $m 'Copy patient ID' { param($r) try { [Windows.Clipboard]::SetText("$($r.PatientId)") } catch { } } $r ([bool]$r.PatientId); Add-FileMenu $m 'Copy study UID' { param($r) try { [Windows.Clipboard]::SetText("$($r.Study)") } catch { } } $r })
foreach ($p in $pages) { $ui["Nav$p"].Add_Click({ if ($finding) { Close-Find } }) }

# ---- keys: F5 reads the page again, and on Scan it scans. Ctrl+F goes to the search box of the page, and once more to the one at the top
$pageSearch = @{ Clinics = 'ClinQ'; Tags = 'TgQ'; Log = 'LogQ' }
function Invoke-PageKey($Key, $Mods) {
    if ($script:askOn -or $ui.Guide.IsVisible -or $script:waiting) { return $false }
    if ($Key -eq 'F5' -and "$Mods" -eq 'None') { if ($page -eq 'Scan') { Invoke-Click $ui.ScanGo } else { $script:repKey = ''; $script:repBadKey = ''; [Dm.Space]::Forget(); if ($page -eq 'Send') { Update-Progress }; if ($finding) { Start-Find }; Update-Page }; return $true }
    if ($Key -eq 'F' -and "$Mods" -eq 'Control') { $b = if ($pageSearch[$page]) { $ui[$pageSearch[$page]] } elseif ($page -eq 'Send') { $fileLists.clin.Q }; if (-not $b -or -not $b.IsVisible -or $b.IsKeyboardFocused -or $finding) { $b = $ui.TopQ }; [void]$b.Focus(); $b.SelectAll(); return $true }
    $false
}
$win.Add_PreviewKeyDown({ if (-not $_.Handled -and ($_.Key -eq 'F5' -or $_.Key -eq 'F')) { $_.Handled = Invoke-PageKey "$($_.Key)" ([Windows.Input.Keyboard]::Modifiers) } })
$ui.VerLink.Add_Click({ Show-Settings 'Program' })
