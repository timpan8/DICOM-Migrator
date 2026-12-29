
# ---------------------------------------------------------------- auto send: a folder in, a PACS out. Every folder has its own lane in the engine (9-Auto.cs). $cfg.auto has the choices
$lanes = @{}; $laneKey = @{}; $laneEnd = @(); $autoNow = ''; $autoEdit = $null; $autoRead = $false; $autoShut = $false; $autoSeen = ''; $autoDrops = @(); $autoLook = ''; $autoNum = @{}; $autoBusy = ''; $autoRows = $null; $autoNews = ''
foreach ($t in @('wait', 'Waiting'), @('send', 'Sending now'), @('done', 'Handled today'), @('bad', 'Problems')) { $s = New-Object Windows.Controls.StackPanel; $s.Margin = '0,0,12,0'; foreach ($i in 0..2) { $x = New-Object Windows.Controls.TextBlock; [void]$s.Children.Add($x) }; $s.Children[0].Text = $t[1]; $s.Children[0].Style = $win.Resources['D']; $s.Children[1].FontSize = 20; $s.Children[1].FontWeight = 'SemiBold'; $s.Children[2].Style = $win.Resources['D']; [void]$ui.AuNums.Children.Add($s); $autoNum[$t[0]] = $s }
# Whatever is in the settings file becomes whole choices
function Read-Auto {
    $script:autoRead = $true; $seen = @{}; $cfg.auto = @(foreach ($o in $cfg.auto) {
            if (-not $o) { continue }; $a = @{}; foreach ($k in 'id', 'dir', 'handled', 'problems', 'pacs', 'ae', 'rae', 'at', 'key') { $a[$k] = "$(Get-Field $o $k)" }; foreach ($k in 'on', 'pause', 'fix') { $a[$k] = (Get-Field $o $k) -eq $true }; $n = 0; [void][int]::TryParse("$(Get-Field $o 'keep')", [ref]$n); $a.keep = [Math]::Max(0, [Math]::Min(9999, $n))
            if ($a.id -cnotmatch '^[0-9a-f]{8}$' -or $seen[$a.id]) { $a.id = New-AutoId }; $seen[$a.id] = $true; if (-not $a.at) { $a.at = Get-AutoAt $a }; if (-not $a.key) { $a.key = $a.at }; if ($a.dir -and $a.handled -and $a.problems) { $a } })
}
function New-AutoId { [Guid]::NewGuid().ToString('N').Substring(0, 8) }
function Get-Auto([string]$Id = $autoNow) { foreach ($a in $cfg.auto) { if ($a.id -ceq $Id) { return $a } }; if (@($cfg.auto).Count) { $cfg.auto[0] } }
function Get-AutoHome([string]$Id) { [IO.Path]::Combine($DataDir, 'auto', $Id) }
function Get-AutoName($a) { [IO.Path]::GetFileName($a.dir.TrimEnd('\')) }
# Where the PACS was when the user chose it. Another address is asked about, like under Send
function Get-AutoAt($a) { $p = Get-Pacs $a.pacs; if ($p) { @($p.nodes | Where-Object { $_.host } | ForEach-Object { "$($_.host):$($_.port)".Trim().ToLowerInvariant() }) -join ', ' } else { '' } }
# Why Send would not start now either, @(text, goes away by itself). Nothing when it may
function Get-AutoHold {
    if ($helper) { return @("This computer helps $($helper.MainName) now, so the files wait.", $true) }; if (-not $cfg.dicom) { return }
    if (-not $state) { return $(if ($job -is [Dm.LoadJob] -or $job -is [Dm.NameJob]) { @('The list of files is being opened. The files wait.', $true) } else { @('The list of files is not open, so nobody knows what is held. The files wait. See the page Scan.', $false) }) }
    if ($state.Hiding -or ($fixes -and $fixes.Kinds.Count)) { return @('Anonymise is on under Change tags. Images in this folder are not anonymised, so they wait.', $false) }
    $n = $sqlStops; $q = Test-SqlSend; $script:sqlStops = $n; if ($q) { return @("$($q.TrimEnd('.')). The files wait.", ($q -match 'in a moment')) }
}
# Everything the lane needs. Block says why nothing may be sent now
function Get-AutoSet($a) {
    $s = New-Object Dm.AutoSet; $s.Id = $a.id; $s.Folder = $a.dir; $s.Handled = $a.handled; $s.Problems = $a.problems; $s.Work = $(if ($cfg.work) { $cfg.work } else { $DataDir }); $s.Home = Get-AutoHome $a.id; $s.PacsId = "$($a.pacs)|$($a.key)"; $s.Homes = [IO.Path]::Combine($DataDir, 'data'); if ($cfg.dicom) { $s.Open = Get-Home }; $s.Called = $a.rae; $s.KeepDays = $a.keep; $s.Hours = Get-Hours
    $t = New-Object Dm.Target; $t.Calling = $a.ae; $t.Timeout = [Math]::Max(5, $cfg.timeout); $t.Retries = $cfg.retries; $t.Connections = $cfg.conn; $s.Target = $t; $p = Get-Pacs $a.pacs
    if (-not $p) { $s.Block = 'The PACS is not in the list any more. Choose another one under Settings.' }
    else {
        $t.Tls = $p.tls; $t.Thumb = $p.thumb; $t.Share = @('auto', 'even', 'weight', 'reserve')[$p.share]
        foreach ($n in $p.nodes) { $port = 0; if (-not $n.host -or -not [int]::TryParse($n.port, [ref]$port) -or $port -lt 1 -or $port -gt 65535) { continue }; $used = [long]0; if ($n.day -eq (Get-Day)) { [void][long]::TryParse("$($n.used)", [ref]$used) }; $t.Nodes.Add([Dm.Node]::Make($n.host, $port, [Dm.NodeRow]::Num($n.share), [Dm.NodeRow]::Num($n.ps), [Dm.NodeRow]::Num($n.gb), $used)) }
        if (-not $t.Nodes.Count) { $s.Block = "$($p.name) has no address. Fill it in under Settings, PACS." }
    }
    if ($s.Block -eq '' -and (Get-AutoAt $a) -cne $a.at) { $s.Block = "The address of $($p.name) is now $(Get-AutoAt $a). Is it the same PACS? Choose Settings and Save to answer." }
    $h = Get-AutoHold; if ($h) { $s.Block = $h[0]; $s.Soon = $h[1] }
    if ($state) {
        $s.Main = $state; $s.List = $cat; if (-not $a.fix) { $s.Saved = $fixes }; if ($splits) { $s.Split = New-Object 'Collections.Generic.HashSet[string]' (, [string[]]@($splits.By.Keys)) }
        if (-not $cfg.one -and $board.Off.Count) { $o = New-Object 'Collections.Generic.HashSet[string]' (, [string[]]@($board.Off)); foreach ($k in $board.Links.Keys) { if ($board.Off.Contains($board.Links[$k])) { [void]$o.Add($k) } else { [void]$o.Remove($k) } }; $s.Off = $o }
    }
    if ($a.fix) { $s.Fix = $true; if ($state) { $f = [Dm.AutoSet]::Mix($fixes, $board.Links); $s.Fixes = $f } else { $s.Block = 'The corrections are not open yet. The files wait.'; $s.Soon = $true } }
    if (-not $t.Calling -or -not $s.Called) { $s.Block = 'An AE title is missing. Fill it in under Settings.' }; $s
}
# When this text is the same nothing has changed that the lane must know. The amount sent today is not a change
function Get-AutoKey($s) { $t = $s.Target; "$($s.Folder)|$($s.Handled)|$($s.Problems)|$($s.Work)|$($s.PacsId)|$($s.Open)|$($s.Called)|$($s.KeepDays)|$($s.Block)|$($s.Fix)|$([Runtime.CompilerServices.RuntimeHelpers]::GetHashCode($s.Main))|$([Runtime.CompilerServices.RuntimeHelpers]::GetHashCode($s.List))|$(if ($s.Main) { "$($s.Main.NeedCount) $($s.Main.EditedCount)" })|$(if ($s.List) { "$($s.List.Undecided) $($s.List.Held)" })|$(if ($s.Saved) { [Dm.AutoSet]::Print($s.Saved) })|$(if ($s.Split) { @($s.Split | Sort-Object) -join ',' })|$(if ($s.Off) { @($s.Off | Sort-Object) -join ',' })|$(if ($s.Fixes) { [Dm.AutoSet]::Print($s.Fixes) })|$(if ($s.Hours) { "$($s.Hours.From) $($s.Hours.To) $($s.Hours.Weekend)" })|$($t.Calling)|$($t.Tls)|$($t.Thumb)|$($t.Timeout)|$($t.Retries)|$($t.Connections)|$($t.Share)|" + (@($t.Nodes | ForEach-Object { "$($_.Host):$($_.Port):$($_.Weight):$($_.MaxPerSecond):$($_.MaxGbDay)" }) -join ',') }
# What auto send has sent counts in the limit per day of the PACS
function Save-AutoUsed($a, $l) {
    $u = $l.TakeUsed(); if (-not @($u | Where-Object { $_ }).Count) { return }; Add-PacsUsed $a.pacs $u; foreach ($b in $cfg.auto) { if ($b.id -cne $a.id -and $b.pacs -ceq $a.pacs -and $lanes[$b.id]) { $lanes[$b.id].Others($u) } }
    if ($rlPacs -ceq $a.pacs -and $job -is [Dm.RelayJob]) { $n = [long]0; foreach ($x in $u) { $n += $x }; $job.Pace.Add($n); $script:rlDayAt += $n }
}
# Bytes that were sent to each server of a PACS now
function Add-PacsUsed([string]$Id, [long[]]$u) {
    $p = Get-Pacs $Id; if (-not $p) { return }; $d = Get-Day
    for ($i = 0; $i -lt $u.Count -and $i -lt @($p.nodes).Count; $i++) { if (-not $u[$i]) { continue }; if ($Id -ceq $cfg.target -and $i -lt $nodeRows.Count) { $r = $nodeRows[$i]; $r.DayBytes = $(if ($r.DayOf -eq $d) { $r.DayBytes } else { 0 }) + $u[$i]; $r.DayOf = $d; if ($send -and $i -lt $send.Target.Nodes.Count) { $send.Target.Nodes[$i].DayBytes += $u[$i] } } else { $n = $p.nodes[$i]; $h = [long]0; if ($n.day -eq $d) { [void][long]::TryParse("$($n.used)", [ref]$h) }; $n.used = "$($h + $u[$i])"; $n.day = $d } }
    if ($Id -ceq $cfg.target) { Save-Nodes } else { Save-Config }
}
# How many connections each server may get. The engine counts the places and shares them between PACS to PACS and Auto send. Called every second, so a change is used at once
function Update-Share { [Dm.Seats]::Most = [Math]::Max(0, [int]$cfg.conn) }
# Called every second. Starts and stops the lanes so that they are as the choices say
function Sync-Auto([switch]$Now) {
    if ($script:gone -or $script:autoShut) { return }; if (-not $autoRead) { Read-Auto }
    if ($script:autoDrops.Count) { Update-AutoDrops }; $script:laneEnd = @($laneEnd | Where-Object { [void]$book.Drain($_.Log, 500); $_.Alive })
    if (-not @($cfg.auto).Count -and -not $lanes.Count) { return }; if (-not $busyUi) { Save-Pacs }; $news = "$(if ($sql) { $sql.Stops }) $($cfg.one) $(@($board.Off) -join "`t") $(Get-AutoHold) $(foreach ($a in $cfg.auto) { Get-AutoAt $a })"; $check = $Now -or $script:tickN % 25 -eq 0 -or $news -cne $script:autoNews; $script:autoNews = $news; $bad = 0
    foreach ($id in @($lanes.Keys)) { $a = @($cfg.auto | Where-Object { $_.id -ceq $id })[0]; if (-not $a -or -not $a.on -or $cfg.mode -eq 'read' -or -not $cfg.mode) { $l = $lanes[$id]; $l.Stop(); $lanes.Remove($id); $laneKey.Remove($id); $script:laneEnd += $l } }
    foreach ($a in $cfg.auto) {
        $l = $lanes[$a.id]
        if (-not $l) { if (-not $a.on -or $cfg.mode -eq 'read' -or -not $cfg.mode -or @($laneEnd | Where-Object { $_.Set.Id -ceq $a.id }).Count) { continue }; $s = Get-AutoSet $a; $l = New-Object Dm.AutoLane $s; $l.Paused = $a.pause; $lanes[$a.id] = $l; $laneKey[$a.id] = Get-AutoKey $s; [void]$l.Start(); Write-AppLog 'info' "Auto send: started. $($a.dir) to $((Get-Pacs $a.pacs).name)" }
        [void]$book.Drain($l.Log, 500); $bad += $l.Problems; if ($check) { Save-AutoUsed $a $l; $s = Get-AutoSet $a; $k = Get-AutoKey $s; if ($k -cne $laneKey[$a.id]) { $laneKey[$a.id] = $k; $l.Change($s) } }
    }
    $t = if ($bad) { "Auto send ($(N $bad))" } else { 'Auto send' }; if ("$($ui.NavAuto.Content)" -cne $t) { $ui.NavAuto.Content = $t }; if ($page -eq 'Auto') { Update-Page }
}
# Stops everything and waits until it has ended. The window answers meanwhile
function Close-Auto([int]$Seconds = 60) {
    $script:autoShut = $true; foreach ($j in $script:autoDrops) { $j.Stop = $true }; foreach ($l in @($lanes.Values)) { $l.Stop() }; $all = @($lanes.Values) + @($laneEnd); $w = [Diagnostics.Stopwatch]::StartNew()
    while (@($all | Where-Object { $_.Alive }).Count + @($script:autoDrops | Where-Object { $_.Running }).Count -and $w.Elapsed.TotalSeconds -lt $Seconds) { $f = New-Object Windows.Threading.DispatcherFrame; [void]$win.Dispatcher.BeginInvoke([Windows.Threading.DispatcherPriority]::Background, [Action] { $f.Continue = $false }.GetNewClosure()); [Windows.Threading.Dispatcher]::PushFrame($f); Start-Sleep -Milliseconds 20 }
    foreach ($id in @($lanes.Keys)) { $a = @($cfg.auto | Where-Object { $_.id -ceq $id })[0]; if ($a) { Save-AutoUsed $a $lanes[$id] } }; foreach ($l in $all) { while ($book.Drain($l.Log, 500) -ge 500) { } }; $lanes.Clear(); $laneKey.Clear(); $script:laneEnd = @(); $script:autoDrops = @()
}
function Open-Auto { $script:autoShut = $false }   # they start again by themselves
function Test-AutoOn { @($lanes.Values | Where-Object { -not $_.Paused }).Count + $script:autoDrops.Count -gt 0 }

# ---- the choices
function Edit-Auto($a) {
    if ($a) { $script:autoEdit = $a.Clone() } else { $p = Get-Pacs; $script:autoEdit = @{ id = ''; dir = ''; handled = ''; problems = ''; pacs = $cfg.target; ae = $p.ae; rae = $p.rae; on = $true; pause = $false; fix = $false; keep = 0 } }
    $e = $autoEdit; $had = $script:busyUi; $script:busyUi = $true; try { $ui.AuPacs.ItemsSource = @($cfg.servers | ForEach-Object { $_.name }); $ui.AuPacs.SelectedIndex = [Array]::IndexOf(@($cfg.servers | ForEach-Object { $_.id }), $e.pacs); $ui.AuAe.Text = $e.ae; $ui.AuRae.Text = $e.rae; $ui.AuFix.IsChecked = $e.fix; $ui.AuKeep.IsChecked = $e.keep -gt 0; $ui.AuKeepN.Text = $(if ($e.keep) { "$($e.keep)" } else { '30' }); $ui.AuMore.IsExpanded = $e.fix -or $e.keep -gt 0 } finally { $script:busyUi = $had }; $script:autoBusy = ''; Update-Page
}
function Get-AutoLack {
    $e = $autoEdit; if ($cfg.mode -eq 'read') { return 'Auto send moves files. Choose Edit copies only or Full access at the bottom left first.' }; if (-not $e.dir) { return 'Choose the folder.' }; $p = Get-Pacs $e.pacs; if (-not $p) { return 'Choose the PACS.' }; if (-not @($p.nodes | Where-Object { $_.host -and $_.port }).Count) { return "Fill in the address of $($p.name) under PACS settings." }
    foreach ($x in @($e.ae, 'Send as'), @($e.rae, 'AE title of the PACS')) { if (-not $x[0]) { return "Fill in: $($x[1])." }; $w = [Dm.TitleRow]::Wrong($x[0]); if ($w) { return "$($x[1]): $w" } }; if ($ui.AuKeep.IsChecked -and $e.keep -lt 1) { return 'Write how many days, 1 or more.' }; ''
}
function Update-AutoSetup {
    $e = $autoEdit; $p = Get-Pacs $e.pacs; Set-Path $ui.AuDirP $(if ($e.dir) { $e.dir } else { '(not chosen)' }); $ui.AuDirD.Text = if ($e.dir) { "$([IO.Path]::GetFileName($e.handled)) and $([IO.Path]::GetFileName($e.problems)) are made beside it, in the same place." } else { 'A folder that is only for this, on this computer or on a share. Sub-folders are included.' }
    $ui.AuPacsD.Text = if ($p) { (@($p.nodes | Where-Object { $_.host } | ForEach-Object { "$($_.host):$($_.port)" }) -join ', ') } else { '' }; if (-not $ui.AuPacsD.Text) { $ui.AuPacsD.Text = 'No address yet' }; Set-Vis $ui.AuBack ([bool]@($cfg.auto).Count)
    if ($ui.AuMore.IsExpanded) { $f = [Dm.AutoSet]::Mix($fixes, $board.Links); $n = @($(if ($f.Rules.Count) { Plural $f.Rules.Count 'tag correction' }), $(if ($f.Clinic.Count) { Plural $f.Clinic.Count 'clinic name' }) | Where-Object { $_ }) -join ' and '; $ui.AuFixD.Text = "$(if ($n) { "Uses what you have saved under Change tags and Clinics, now $n." } else { 'Nothing is saved yet under Change tags or Clinics.' }) The files that are moved to Handled are the originals."; $ui.AuWinT.Text = "Start with Windows: $(if ((Get-Command Test-StartWin -ErrorAction SilentlyContinue) -and (Test-StartWin)) { 'on' } else { 'off' })" }
    $lack = Get-AutoLack; $ui.AuGo.Content = if ($e.id) { 'Save' } else { 'Start' }; $ui.AuGo.IsEnabled = -not $lack -and -not $autoBusy; $ui.AuSetMsg.Text = if ($autoBusy) { $autoBusy } else { $lack }; Set-Ink $ui.AuSetMsg 'Ink'
}
$ui.AuDirGo.Add_Click({ $p = Select-Folder 'Which folder should be sent from?' $autoEdit.dir; if ($p) { Set-AutoFolder $p } })
function Set-AutoFolder([string]$p) {
    $p = $p.TrimEnd('\'); $a = Get-Auto $autoEdit.id; if ($a -and $autoEdit.id -and $a.dir -eq $p) { $autoEdit.dir = $a.dir; $autoEdit.handled = $a.handled; $autoEdit.problems = $a.problems; Update-Page; return }
    $script:autoBusy = 'Looking at the folder...'; $keep = @($cfg.dicom, $cfg.work, $cfg.copies, $cfg.sorted, $cfg.unpacked, $cfg.moved, $cfg.repaired, $cfg.pictures, $cfg.originals, $(if ($cfg.sqlfile) { [IO.Path]::GetDirectoryName($cfg.sqlfile) }), $DataDir, [IO.Path]::GetDirectoryName((Get-ProgramFile)), $clPlan.Folder, $clPlan.ToFolder, $clPlan.Space | Where-Object { $_ }); $others = @(foreach ($x in $cfg.auto) { if ($x.id -cne $autoEdit.id) { $x.dir; $x.handled; $x.problems } })
    $j = New-Object Dm.AutoCheck($p, [string[]]$keep, [string[]]$others); Start-Look 'autodir' $j { param($j) $script:autoBusy = ''; if (-not $autoEdit) { return }; if ($j.Problem) { Show-Ask 'Choose another folder' @("$($j.Problem.TrimEnd('.')).") 'OK' $null; Update-Page; return }; $script:autoFound = $j; if ($j.Many) { Show-Ask "The folder has $(if ($j.Files -ge 100000) { 'more than ' })$(N $j.Files) files" @($j.Folder, 'When you start, all of them are sent and moved out of the folder.') 'Use this folder' { Use-AutoFolder $script:autoFound.Folder } } else { Use-AutoFolder $j.Folder } }; Update-Page
}
function Use-AutoFolder([string]$p) { if (-not $autoEdit) { return }; $b = [Dm.AutoSet]::Beside($p, [string[]]@(foreach ($x in $cfg.auto) { if ($x.id -cne $autoEdit.id) { $x.handled; $x.problems } })); $autoEdit.dir = $p; $autoEdit.handled = $b[0]; $autoEdit.problems = $b[1]; Update-Page }
$ui.AuPacs.Add_SelectionChanged({ if ($busyUi -or -not $autoEdit -or $this.SelectedIndex -lt 0) { return }; $o = Get-Pacs $autoEdit.pacs; $p = $cfg.servers[$this.SelectedIndex]; if (-not $o -or $autoEdit.ae -ceq $o.ae) { $ui.AuAe.Text = $p.ae }; if (-not $o -or $autoEdit.rae -ceq $o.rae) { $ui.AuRae.Text = $p.rae }; $autoEdit.pacs = $p.id; Update-Page })
foreach ($k in 'AuAe', 'AuRae') { $ui[$k].Add_TextChanged({ if ($busyUi -or -not $autoEdit) { return }; $autoEdit[$(if ($this.Name -eq 'AuAe') { 'ae' } else { 'rae' })] = $this.Text.Trim(); Update-Page }) }; $ui.AuAeGo.Add_Click({ Show-Pick $ui.AuAeGo $ui.AuAe }); $ui.AuRaeGo.Add_Click({ Show-Pick $ui.AuRaeGo $ui.AuRae })
function Read-AutoMore { if ($busyUi -or -not $autoEdit) { return }; $autoEdit.fix = [bool]$ui.AuFix.IsChecked; $n = 0; [void][int]::TryParse($ui.AuKeepN.Text.Trim(), [ref]$n); $autoEdit.keep = $(if ($ui.AuKeep.IsChecked) { [Math]::Max(0, $n) } else { 0 }); Update-Page }
$ui.AuFix.Add_Click({ Read-AutoMore }); $ui.AuKeep.Add_Click({ Read-AutoMore }); $ui.AuKeepN.Add_TextChanged({ Read-AutoMore }); $ui.AuMore.Add_Expanded({ if ($autoEdit) { Update-Page } }); $ui.AuPacsGo.Add_Click({ Show-Settings 'Pacs' 'Auto' }); $ui.AuWinGo.Add_Click({ Show-Settings 'Program' 'Auto' })
$ui.AuBack.Add_Click({ $script:autoEdit = $null; Update-Page })
$ui.AuGo.Add_Click({
        $e = $autoEdit; $old = if ($e.id) { Get-Auto $e.id }
        if ($e.keep -and (-not $old -or -not $old.keep -or $old.keep -gt $e.keep)) { Show-Ask "Delete files in Handled after $(Plural $e.keep 'day')?" @("Files in $($e.handled) that are older are deleted for good, today and every day. They are not in the recycle bin.", 'The PACS has confirmed each image in them, or it had the same image already. The files as they came are gone.') 'Delete old files' { Confirm-Auto } } else { $r = Confirm-Auto | Select-Object -Last 1; if ($r -is [string] -and $r.StartsWith('!')) { Show-Error $r.Substring(1) } }
    })
# What has been sent belongs to one PACS. A new address is asked about, like under Send
function Confirm-Auto {
    $e = $autoEdit; $old = if ($e.id) { Get-Auto $e.id }; $a = Get-AutoAt $e; if (-not $old -or $old.pacs -cne $e.pacs) { $e.key = $a; return Save-Auto }; if ($a -ceq $old.at) { return Save-Auto }
    Show-Ask 'Is this the same PACS?' @("Before: $($old.at)", "Now: $a", 'Same PACS: what has been sent is remembered.', 'Another PACS: a new list is started, so nothing counts as sent there.') 'Same PACS' { Save-Auto } -Other 'Another PACS' -OtherAct { $script:autoEdit.key = Get-AutoAt $autoEdit; $r = Save-Auto; if ($r -is [string] -and $r) { Show-Error $r.TrimStart('!') } }
}
function Save-Auto {
    $e = $autoEdit; foreach ($d in $e.handled, $e.problems) { $w = Wait-For ([Dm.Away]::Target($d)); if ($w) { return "!$($w.TrimEnd('.')): $d" } }; if (-not $e.id) { $e.id = New-AutoId; $cfg.auto = @($cfg.auto | Where-Object { $_ }) + $e } else { $old = Get-Auto $e.id; foreach ($k in 'on', 'pause') { $e[$k] = $old[$k] }; $cfg.auto = @($cfg.auto | ForEach-Object { if ($_.id -ceq $e.id) { $e } else { $_ } }) }
    $e.at = Get-AutoAt $e; $script:autoNow = $e.id; $script:autoEdit = $null; $script:autoSeen = ''; $ui.AuMsg.Text = ''; Save-Config; [void](Sync-Titles); Sync-Auto -Now; Update-Page
}

# ---- the page
function Update-Auto {
    if (-not $autoRead) { Read-Auto }; if (-not $autoEdit -and -not @($cfg.auto).Count) { $script:busyUi = $false; Edit-Auto $null; return }
    $set = [bool]$autoEdit; Set-Vis $ui.AuSet $set; Set-Vis $ui.AuRun (-not $set); if ($set) { Update-AutoSetup; return }
    $a = Get-Auto; $script:autoNow = $a.id; $l = $lanes[$a.id]; $many = @($cfg.auto).Count -gt 1; Set-Vis $ui.AuWhich $many; if ($many) { $names = @($cfg.auto | ForEach-Object { "$(Get-AutoName $_), $((Get-Pacs $_.pacs).name)" }); if ((@($ui.AuWhich.ItemsSource) -join '|') -cne ($names -join '|')) { $ui.AuWhich.ItemsSource = $names }; $ui.AuWhich.SelectedIndex = [Array]::IndexOf(@($cfg.auto | ForEach-Object { $_.id }), $a.id) }
    $read = $cfg.mode -eq 'read'; $mood = if ($read -or -not $l) { 'pause' } else { $l.Mood }; $ui.AuT.Text = if ($read) { 'Off in Read-only. Auto send moves files. Choose Edit copies only or Full access at the bottom left.' } elseif (-not $l) { 'Stopped' } else { $l.Status }; $ink = @{ run = 'Good'; wait = 'Warn'; bad = 'Err'; pause = 'Mut' }[$mood]; if ($ui.AuDot.Tag -ne $ink) { $ui.AuDot.Tag = $ink; Set-Ink $ui.AuDot $ink }
    Set-Path $ui.AuFrom $a.dir; $p = Get-Pacs $a.pacs; $ui.AuTo.Text = "To $($p.name) ($($a.rae)). Sent as $($a.ae)$(if ($a.fix) { ', corrected on the way' })."; $ui.AuPause.Content = if ($a.pause) { 'Continue' } else { 'Pause' }; $ui.AuPause.IsEnabled = [bool]$l
    $w = if ($l) { [Math]::Max(0, $l.Waiting - $(if ($l.Doing) { 0 } else { $l.Sending })) } else { 0 }; $x = if ($l) { @(@('wait', (N $w), $(if ($w) { "$(if ($w -eq 1) { 'file' } else { 'files' }), $(Size $l.WaitingBytes)" } else { 'nothing' })), @('send', $(if ($l.Doing) { N $l.Sending } else { '0' }), $(if ($l.Doing) { $(if ($l.Doing -eq 'Sending' -and $l.Rate -gt 0) { "$(N $l.SentNow) sent, $(N $l.Rate) images/s" } else { $l.Doing }) } else { 'nothing' })), @('done', (N $l.HandledImages), "$(if ($l.HandledImages -eq 1) { 'image' } else { 'images' }), $(Plural $l.HandledFiles 'file')"), @('bad', (N $l.Problems), $(if ($l.Problems) { 'files need you' } else { 'none' }))) } else { @(@('wait', '-', ''), @('send', '-', ''), @('done', '-', ''), @('bad', '-', '')) }
    foreach ($r in $x) { $s = $autoNum[$r[0]]; foreach ($i in 1, 2) { if ($s.Children[$i].Text -cne $r[$i]) { $s.Children[$i].Text = $r[$i] } } }; $ink = if ($l -and $l.Problems) { 'Err' } else { 'Ink' }; if ($ui.AuNums.Tag -ne $ink) { $ui.AuNums.Tag = $ink; Set-Ink $autoNum.bad.Children[1] $ink }
    $copy = @($script:autoDrops)[0]; $ui.AuDropT.Text = if ($copy) { "Copying $(N $copy.Done) of $(N $copy.Total) to the folder" } else { 'Drop files, folders or zip here' }; $ui.AuDropD.Text = if ($IsAdmin) { 'The program runs as administrator, and then Windows does not let files be dropped here. Copy them to the folder instead.' } else { 'They are copied to the folder. The originals stay where they are.' }
    $n = if ($l) { $l.Problems + $l.Standing } else { 0 }; $ui.AuTabP.Content = if ($n) { "Problems ($(N $n))" } else { 'Problems' }; $tab = [bool]$ui.AuTabP.IsChecked; $ui.AuAgain.Content = if ($l -and $l.Problems) { "Try $(Plural $l.Problems 'problem') again" } else { 'Try problems again' }; $ui.AuAgain.IsEnabled = $l -and $l.Problems -gt 0 -and -not $read -and -not $looks.autoagain
    $key = "$($a.id) $tab $(if ($l) { $l.Version })"; if ($key -cne $script:autoSeen -and -not ($tab -and $looks.autorows)) { $script:autoSeen = $key; if (-not $l) { Set-AutoRows @() $tab } elseif (-not $tab) { Set-AutoRows $l.Latest(200) $false } else { Start-Look 'autorows' (New-Object Dm.AutoWork $l) { param($j) if ($page -eq 'Auto' -and $ui.AuTabP.IsChecked) { Set-AutoRows $j.Rows $true } } } }
    Set-Vis $ui.AuMsg ([bool]$ui.AuMsg.Text)
}
# What is chosen and the place in the list stay
function Set-AutoRows($Rows, [bool]$Bad) {
    $old = $ui.AuGrid.SelectedItem; $sv = Get-Scroll $ui.AuGrid; $y = if ($sv) { $sv.VerticalOffset } else { 0 }; $ui.AuGrid.ItemsSource = [Dm.AutoRow[]]@($Rows); if ($old) { foreach ($r in $Rows) { if ($r.Name -ceq $old.Name -and $r.What -ceq $old.What) { $ui.AuGrid.SelectedItem = $r; break } } }; if ($sv -and $y) { $sv.ScrollToVerticalOffset($y) }
    Set-Vis $ui.AuNone (-not @($Rows).Count); $ui.AuNone.Text = if ($Bad) { 'No problems. A file that is broken, that the PACS refuses or that is not DICOM is shown here with the reason.' } else { 'Nothing has been sent yet. Put files in the folder, or drop them above.' }
}
foreach ($k in 'AuTabL', 'AuTabP') { $ui[$k].Add_Checked({ $script:autoSeen = ''; if ($page -eq 'Auto') { Update-Page } }) }
$ui.AuWhich.Add_SelectionChanged({ if ($busyUi -or $this.SelectedIndex -lt 0) { return }; $script:autoNow = $cfg.auto[$this.SelectedIndex].id; $script:autoSeen = ''; $ui.AuMsg.Text = ''; Update-Page })
$ui.AuPause.Add_Click({ $a = Get-Auto; $a.pause = -not $a.pause; $l = $lanes[$a.id]; if ($l) { $l.Paused = $a.pause }; Save-Config; Write-AppLog 'info' "Auto send: $(if ($a.pause) { 'paused' } else { 'continues' }). $($a.dir)"; Update-Page })
$ui.AuEdit.Add_Click({ Edit-Auto (Get-Auto) })
function Open-Place([string]$Path, [switch]$Select) { $i = New-Object Diagnostics.ProcessStartInfo('explorer.exe', $(if ($Select) { "/select,`"$Path`"" } else { "`"$Path`"" })); [void][Dm.Away]::Start($i) }
$ui.AuOpen.Add_Click({ Open-Place (Get-Auto).dir })
function New-AutoMenu($Items) { $m = New-Object Windows.Controls.ContextMenu; foreach ($i in $Items) { if (-not $i) { continue }; if ($i -eq '-') { [void]$m.Items.Add((New-Object Windows.Controls.Separator)); continue }; $x = New-Object Windows.Controls.MenuItem; $x.Header = $i[0]; $x.Tag = $i[2]; $x.Add_Click($i[1]); [void]$m.Items.Add($x) }; foreach ($k in 'Card', 'Line', 'Ink', 'Hov') { $m.Resources[$k] = $win.Resources[$k] }; $m.FontFamily = $win.FontFamily; , $m }
$ui.AuMenu.Add_Click({ $m = New-AutoMenu @(@('Open Handled', { Open-Place (Get-Auto).handled }), @('Open Problems', { Open-Place (Get-Auto).problems }), '-', @('Another folder...', { $script:autoEdit = $null; Edit-Auto $null }), @('Stop using this folder...', { Request-AutoRemove })); $m.PlacementTarget = $ui.AuMenu; $m.Placement = 'Bottom'; $m.IsOpen = $true; $script:autoMenu = $m })
function Request-AutoRemove { $a = Get-Auto; Show-Ask "Stop using $(Get-AutoName $a)?" @($a.dir, 'Nothing more is sent from it. All files stay where they are, also in Handled and Problems.') 'Stop using it' { $a = Get-Auto; $cfg.auto = @($cfg.auto | Where-Object { $_.id -cne $a.id }); Save-Config; $script:autoNow = ''; $script:autoSeen = ''; Write-AppLog 'info' "Auto send: the folder is not used any more. $($a.dir)"; Sync-Auto -Now; Update-Page } }
function Start-AutoAgain($Row, [bool]$Anyway) { $l = $lanes[(Get-Auto).id]; if (-not $l) { return }; $ui.AuMsg.Text = 'Moving the files back...'; Start-Look 'autoagain' (New-Object Dm.AutoWork($l, $Row, $Anyway)) { param($j) $ui.AuMsg.Text = "$(Plural $j.Count 'file') moved back to the folder and $(if ($j.Count -eq 1) { 'is' } else { 'are' }) tried again."; $script:autoSeen = ''; Update-Page }; Update-Page }
$ui.AuAgain.Add_Click({ Start-AutoAgain $null $false })
$ui.AuGrid.Add_ContextMenuOpening({
        $r = $_.OriginalSource; while ($r -and $r -isnot [Windows.Controls.DataGridRow]) { $r = if ($r -is [Windows.Media.Visual]) { [Windows.Media.VisualTreeHelper]::GetParent($r) } else { [Windows.LogicalTreeHelper]::GetParent($r) } }; $r = if ($r) { $r.Item } else { $ui.AuGrid.SelectedItem }; $_.Handled = $true; if ($r -isnot [Dm.AutoRow]) { return }; $ui.AuGrid.SelectedItem = $r; $bad = $r.Path -and $r.Kind -eq 'bad'; $same = $bad -and $r.What -like '*same ID*'
        $m = New-AutoMenu @($(if ($bad) { , @('Try again', { Start-AutoAgain $this.Tag $false }, $r) }), $(if ($same) { , @('Send anyway...', { $script:autoRow = $this.Tag; Show-Ask "Send $(if ($autoRow.Alone) { 'this image' } else { "$(Plural $autoRow.Files 'file')" }) anyway?" @($autoRow.Name, 'The PACS has another image with the same ID. It depends on the PACS whether the new one takes its place or is refused. If the PACS keeps the old one, the file comes back here.') 'Send anyway' { Start-AutoAgain $script:autoRow $true } }, $r) }), $(if ($r.Path) { , @('Show in the folder', { Open-Place $this.Tag.Path -Select }, $r) } else { , @('Open Handled', { Open-Place (Get-Auto).handled }) }), @('Copy the text', { try { [Windows.Clipboard]::SetText("$($this.Tag.Name)`t$($this.Tag.What)") } catch { } }, $r))
        $m.PlacementTarget = $ui.AuGrid; $m.Placement = 'MousePoint'; $m.IsOpen = $true; $script:autoMenu = $m
    })
$ui.AuGrid.ContextMenu = New-Object Windows.Controls.ContextMenu

# ---- files that are dropped are copied into the folder
function Test-AutoDrop { $page -eq 'Auto' -and -not $autoEdit -and $cfg.mode -ne 'read' -and [bool](Get-Auto) }
$ui.AuDrop.Add_DragEnter({ if (Test-AutoDrop) { $ui.AuDropB.SetResourceReference([Windows.Shapes.Shape]::StrokeProperty, 'Acc'); $ui.AuDropB.StrokeThickness = 2 } }); $dropOff = { $ui.AuDropB.SetResourceReference([Windows.Shapes.Shape]::StrokeProperty, 'Edge'); $ui.AuDropB.StrokeThickness = 1 }; $ui.AuDrop.Add_DragLeave($dropOff)
$ui.AuDrop.Add_DragOver({ $_.Effects = if ((Test-AutoDrop) -and $_.Data.GetDataPresent('FileDrop')) { 'Copy' } else { 'None' }; $_.Handled = $true })
$ui.AuDrop.Add_Drop({ & $dropOff; $_.Handled = $true; $_.Effects = 'Copy'; if (Test-AutoDrop) { $f = [string[]]$_.Data.GetData('FileDrop'); if ($f) { Copy-AutoFiles $f } } })
function Copy-AutoFiles([string[]]$Files) { $a = Get-Auto; $j = New-Object Dm.AutoDrop($Files, $a.dir); $script:autoDrops += $j; $ui.AuMsg.Text = ''; if ($script:autoDrops.Count -eq 1) { [void]$j.Start() }; Update-Page }
function Update-AutoDrops {
    $j = $script:autoDrops[0]; if ($j.Running -or (-not $j.Done -and -not $j.Error -and -not $j.Stop -and $j.Began.Year -le 1)) { return }; [void]$book.Drain($j.Log, 500); $script:autoDrops = @($script:autoDrops | Select-Object -Skip 1); if ($script:autoDrops.Count) { [void]$script:autoDrops[0].Start() }
    if ($j.Error) { Write-AppLog 'error' "Auto send: $($j.Error)"; Show-Fail 'The files could not be copied' $j.Error } elseif ($j.Failed) { Show-Ask 'Some files were not copied' @("$(Plural $j.Files 'file') copied, $(N $j.Failed) could not be read. They are listed in the log. See the log.") 'OK' $null } elseif (-not $j.Files) { $ui.AuMsg.Text = 'There were no files in it.' } else { $ui.AuMsg.Text = "$(Plural $j.Files 'file') copied to the folder." }
    foreach ($l in $lanes.Values) { $l.Look() }
}
# In a low window the list gets the room
$ui.PAuto.Add_SizeChanged({ $ui.AuDrop.Height = if ($ui.PAuto.ActualHeight -lt 560) { 52 } else { 84 } })
# In a small window there is no room for the buttons between the title and the search field: they get a row of their own
$ui.AuRun.Add_SizeChanged({ $n = $ui.AuRun.ActualWidth -lt 730; $d = if ($n) { 'Bottom' } else { 'Right' }; if ("$([Windows.Controls.DockPanel]::GetDock($ui.AuTop))" -ne $d) { [Windows.Controls.DockPanel]::SetDock($ui.AuTop, $d); $ui.AuTop.Margin = if ($n) { '0,10,0,0' } else { '0,0,334,0' } } })
