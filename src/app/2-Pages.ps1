
# ---------------------------------------------------------------- navigation
$pages = @(foreach ($p in @($ui.NavList) + @($navGroups | ForEach-Object { $ui["Nav$_"] })) { foreach ($r in $p.Children) { if ($r -is [Windows.Controls.RadioButton]) { $r.Name.Substring(3) } } })   # every row in the menu is a page
$panes = @{}   # pages whose layout has another name
function Get-Pane([string]$p) { if ($panes[$p]) { $panes[$p] } else { "P$p" } }
function Show-Page([string]$Name) { $script:page = $Name; $script:sendFiles = $false; $script:errClinic = ''; if ($finding) { Close-Find }; $o = Get-Pane $Name; foreach ($p in $pages) { if ((Get-Pane $p) -ne $o) { Set-Vis $ui[(Get-Pane $p)] $false } }; Set-Vis $ui[$o] $true; if (-not $ui["Nav$Name"].IsChecked) { $ui["Nav$Name"].IsChecked = $true }; Open-NavGroup $Name; Update-Page }
foreach ($p in $pages) { $ui["Nav$p"].Add_Checked({ $n = $this.Name.Substring(3); if ($script:page -ne $n) { Show-Page $n } }) }
function Update-Page {
    if ($script:busyUi) { return }; $script:busyUi = $true
    try {
        $ui.ModeT.Text = @{ read = 'Read-only'; hybrid = 'Edit copies only'; open = 'Full access'; '' = '' }[$cfg.mode]; $ui.ModeD.Text = @{ read = 'Nothing is changed.'; hybrid = 'The DICOM folder is only read.'; open = 'Originals change only if you choose it.'; '' = '' }[$cfg.mode]
        if ($page) { & "Update-$page" }
    } finally { $script:busyUi = $false }
}
$ui.Ver.Text = "Version $AppVersion" + $(if ($IsAdmin) { ', administrator' }) + $(if ($PSVersionTable.PSVersion.Major -ge 7) { ', PowerShell 7' })
function Update-Theme { Set-Theme; $ui.ThemeI.Text = [string][char]$(if ($isDark) { 0xE706 } else { 0xE708 }); $n = if ($isDark) { 'Light theme' } else { 'Dark theme' }; $ui.ThemeGo.ToolTip = $n; [Windows.Automation.AutomationProperties]::SetName($ui.ThemeGo, $n) }
# The theme of Windows is followed until the other one is chosen, and again when both are the same
$ui.ThemeGo.Add_Click({ $to = if ($isDark) { 1 } else { 2 }; $cfg.theme = 0; Set-Theme; if ($isDark -ne ($to -eq 2)) { $cfg.theme = $to }; Save-Config; Update-Theme })
# Why a page has nothing to show yet
function Get-Need { if ($job -is [Dm.LoadJob]) { 'Opening the list of files...' } elseif ($job -is [Dm.Scanner]) { 'Wait until the scan is done.' } else { 'Scan the files first.' } }
$ui.ModeGo.Add_Click({ Show-Guide 1 }); $ui.SetWiz.Add_Click({ Show-Guide 1 })

# ---------------------------------------------------------------- first start: access, DICOM folder, work folder
$gStep = 1
function Update-Steps { $ui.GStep.Text = "Step $script:gStep of $(if ($ui.GRead.IsChecked) { 2 } else { 3 })" }
foreach ($k in 'GRead', 'GHyb', 'GOpen') { $ui[$k].Add_Checked({ Update-Steps }) }
function Get-NeedText { if ($cat -and $cfg.dicom -eq $script:gDicom) { "Copies of all images need $(Size $cat.Size). Less is enough when only some of them are changed." } else { 'Copies of all images need as much space as the DICOM folder. Less is enough when only some of them are changed.' } }
function Get-GuideMode { if ($ui.GRead.IsChecked) { 'read' } elseif ($ui.GOpen.IsChecked) { 'open' } else { 'hybrid' } }
function Get-GuidePath { $p = $ui.GDir.Text.Trim().Trim('"').Trim().Replace('/', '\'); if ($p -match '^[A-Za-z]:$') { $p += '\' }; if ($p.Length -gt 3) { $p = $p.TrimEnd('\') }; $p }
# What is made in the work folder, what it is for, and how much room it takes
function Show-GuideTable {
    $g = $ui.GRows; $g.Children.Clear(); $g.RowDefinitions.Clear(); $all = if ($cat -and $cfg.dicom -eq $script:gDicom) { "up to $(Size $cat.Size)" } else { 'up to the whole archive' }; $r = 0
    $l = @($(if ($ui.GOpen.IsChecked) { , @('Originals', 'The files as they were before they were overwritten', 'As much as the files you correct') }), @('Copies', 'Corrected copies. Send uses them', 'As much as the files you correct'), @('Sorted', 'Files sorted into folders, if you copy them there', "$($all.Substring(0, 1).ToUpper())$($all.Substring(1))"), @('Export', 'Lists and reports', 'Very little')) | Where-Object { $_ }
    foreach ($x in $l) { $g.RowDefinitions.Add((New-Object Windows.Controls.RowDefinition)); foreach ($c in 0..2) { $t = New-Object Windows.Controls.TextBlock; $t.Text = $x[$c]; $t.Margin = '0,3,12,3'; if ($c -eq 0) { $t.Style = $win.Resources['Path']; $t.Margin = '0,4,12,3' } elseif ($c -eq 2) { Set-Ink $t 'Mut' }; [Windows.Controls.Grid]::SetRow($t, $r); [Windows.Controls.Grid]::SetColumn($t, $c); [void]$g.Children.Add($t) }; $r++ }
}
function Show-Guide([int]$Step) {
    if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }; $script:gStep = $Step; Set-Vis $ui.Guide $true; $last = if ($ui.GRead.IsChecked) { 2 } else { 3 }; $ui.GMsg.Text = ''; Set-Vis $ui.GAdmin $false
    Update-Steps; $ui.GTitle.Text = @('', 'What may the program do with your files?', 'Where are the DICOM files?', 'Where may the program save files?')[$Step]; Set-Vis $ui.G1 ($Step -eq 1); Set-Vis $ui.G2 ($Step -gt 1); $ui.GBack.Content = if ($Step -eq 1) { 'Cancel' } else { 'Back' }; Set-Vis $ui.GBack ($Step -gt 1 -or [bool]$cfg.dicom); Set-Vis $ui.GTab ($Step -eq 3); if ($Step -eq 3) { Show-GuideTable }
    if ($Step -eq 1 -and -not ($ui.GRead.IsChecked -or $ui.GHyb.IsChecked -or $ui.GOpen.IsChecked)) { if ($cfg.mode -eq 'read') { $ui.GRead.IsChecked = $true } elseif ($cfg.mode -eq 'open') { $ui.GOpen.IsChecked = $true } else { $ui.GHyb.IsChecked = $true } }
    if ($Step -eq 2) { $ui.G2D.Text = 'Choose the folder with the files. Subfolders are included. You can also paste a path, for example to a shared folder.'; $ui.GDir.Text = $cfg.dicom; $ui.G2I.Text = '' }
    if ($Step -eq 3) { $ui.G2D.Text = 'Corrected copies, saved originals and lists end up here. Choose a disk with plenty of room.'; $ui.GDir.Text = $cfg.work }
    Set-Vis $ui.GDbP ($Step -ge $last -and -not $cfg.sqlon -and -not [Dm.SqlLite]::Missing()); $ui.GNext.Content = if ($Step -ge $last) { 'Done' } else { 'Next' }; if ($Step -gt 1) { [void]$ui.GDir.Focus(); Update-Free; Start-FolderLook }
}
$ui.GDirGo.Add_Click({ $p = Select-Folder $ui.GTitle.Text $ui.GDir.Text; if ($p) { $ui.GDir.Text = $p } })
# The folder and its free space are looked up a moment after the last key, in the background, because a server that does not exist takes long to answer
function Update-Free { $t = Get-GuidePath; $f = if ($script:gStep -eq 3 -and $t -match '^([A-Za-z]:\\|\\\\[^\\]+\\[^\\]+)') { [Dm.Space]::Free($t) } else { -1 }; $ui.G2I.Text = if ($script:gStep -ne 3) { '' } elseif ($f -ge 0) { "$(Size $f) is free. $(Get-NeedText)" } else { Get-NeedText } }
function Set-GuideLook([string]$Text, [string]$Ink) { $ui.G2S.Text = $Text; Set-Ink $ui.G2S $Ink }
function Start-FolderLook {
    $p = Get-GuidePath; if ($p -notmatch '^([A-Za-z]:\\|\\\\[^\\]+\\[^\\]+)') { Set-GuideLook $(if ($p) { 'Write a full path, for example D:\DICOM or \\server\images' } else { '' }) 'Mut'; return }; Set-GuideLook 'Looking...' 'Mut'
    Start-Look 'guide' (New-Object Dm.FolderLook($p, ($script:gStep -eq 3))) { param($j) if (-not $ui.Guide.IsVisible -or $j.Path -cne (Get-GuidePath)) { return }; $x = $j.Text
        if ($x.StartsWith('!')) { Set-GuideLook "$($x.Substring(1).TrimEnd('.'))." 'Err' } elseif ($x -eq 'new') { Set-GuideLook 'The folder does not exist yet. It is created.' 'Good' } elseif ($script:gStep -eq 3) { Set-GuideLook $(if ($x -eq 'busy') { 'The folder exists and has files already. They are not touched, the program makes a folder of its own there.' } else { 'The folder exists and is empty.' }) 'Good' } elseif ($x -eq 'ok') { Set-GuideLook 'The folder exists, but it is empty.' 'Warn' } else { Set-GuideLook 'The folder exists.' 'Good' } }
}
$gTimer = New-Object Windows.Threading.DispatcherTimer; $gTimer.Interval = [TimeSpan]::FromMilliseconds(500); $gTimer.Add_Tick({ if ($gLooked -ne $ui.GDir.Text) { $script:gLooked = $ui.GDir.Text; Start-FolderLook }; Update-Free; if ($script:gStep -ne 3 -or [Dm.Space]::Free($ui.GDir.Text.Trim()) -ne -2) { $gTimer.Stop() } }); $gLooked = $null
$ui.GDir.Add_TextChanged({ $ui.GMsg.Text = ''; Set-GuideLook '' 'Mut'; $script:gLooked = $null; Set-Vis $ui.GAdmin $false; Update-Free; $gTimer.Stop(); if ($ui.GDir.Text.Trim()) { $gTimer.Start() } })
$ui.GBack.Add_Click({ if ($script:gStep -eq 1) { Set-Vis $ui.Guide $false } else { Show-Guide ($script:gStep - 1) } })
$ui.GAdmin.Add_Click({ $cfg.mode = Get-GuideMode; $cfg.dicom = $script:gDicom; if ($script:gStep -eq 3) { $cfg.work = Get-GuidePath }; Restart-Program -Admin })
$gDicom = ''; $gWork = ''; $modeName = @{ read = 'Read-only'; hybrid = 'Edit copies only'; open = 'Full access' }
$ui.GNext.Add_Click({
        if ($script:gStep -eq 1) { Show-Guide 2; return }
        $p = Wait-For ([Dm.Away]::Unc((Get-GuidePath))); if ($p.Length -gt 3) { $p = $p.TrimEnd('\') }
        if ($p -notmatch '^([A-Za-z]:\\|\\\\[^\\]+\\[^\\]+)') { $ui.GMsg.Text = 'Write a full path, for example D:\DICOM or \\server\images'; return }
        $mode = Get-GuideMode; Set-GuideLook '' 'Mut'; $e = Test-AutoClash $p; if ($e) { $ui.GMsg.Text = $e; return }
        if ($script:gStep -eq 2) {
            $script:gDicom = $p; $e = Test-Folder $p ($mode -eq 'open'); if ($e) { $ui.GMsg.Text = "$($e.TrimEnd('.')). $(Get-Advice $e)"; Set-Vis $ui.GAdmin ($e -eq 'Access denied' -and -not $IsAdmin); return }
            if ($mode -ne 'read') { Show-Guide 3; return }; $script:gWork = $cfg.work
        }
        else {
            if (@(Get-Clash $p @($script:gDicom)).Count) { $ui.GMsg.Text = 'The work folder and the DICOM folder cannot be inside each other. Choose another one.'; return }
            $e = Wait-For ([Dm.Away]::Target($p)); if ($e) { $ui.GMsg.Text = "$($e.TrimEnd('.')). $(Get-Advice $e)"; Set-Vis $ui.GAdmin ($e -like 'Access denied*' -and -not $IsAdmin); return }; $script:gWork = $p
        }
        # The first time there is nothing to compare with. Later the old and the new values are shown before anything is changed
        if (-not $cfg.mode -or -not $cfg.dicom) { $e = Complete-Guide; if ($e) { $ui.GMsg.Text = $e.TrimStart('!') }; return }
        $l = @(if ($cfg.mode -ne $mode) { "Access: $($modeName[$cfg.mode]) is changed to $($modeName[$mode])." }; if ($cfg.dicom -ne $script:gDicom) { "DICOM folder: $($cfg.dicom) is changed to $($script:gDicom)." }; if ($cfg.work -ne $script:gWork) { "Work folder: $(if ($cfg.work) { $cfg.work } else { '(none)' }) is changed to $($script:gWork)." })
        if ($ui.GDbP.IsVisible -and $ui.GDb.IsChecked) { $l += 'A database on this computer saves the list of files. It holds patient data.' }
        if (-not $l.Count) { if ($cat) { Set-Vis $ui.Guide $false } else { [void](Complete-Guide) }; return }
        Show-Ask 'Save these changes?' ($l + @($(if ($cfg.dicom -ne $script:gDicom) { 'The new folder has to be scanned if it has not been scanned before. Folders of your own for results go back to the root folder.' }), $(if ($cfg.work -and $cfg.work -ne $script:gWork) { 'What is in the old work folder stays there. Nothing is moved or deleted.' }), $(if ($mode -eq 'open' -and $cfg.mode -ne 'open') { 'With Full access originals can be overwritten, moved and deleted, but only when you choose it.' }), 'All other settings are kept: clinics, AE titles, PACS and what has been sent.')) 'Save the changes' { Complete-Guide }
    })
# '' or '!' and why it did not work
function Complete-Guide {
    $p = $script:gWork; $mode = Get-GuideMode; if ($job -or $send) { return '!Wait until the job is done, or stop it first.' }
    if ($mode -ne 'read') { if ($fixes -and $cfg.work -and $cfg.work -ne $p -and $cfg.dicom -eq $script:gDicom) { $e = Wait-For ([Dm.Away]::Carry($fixes, $p, $cfg.dicom)); if ($e) { return "!The corrections could not be saved there. $e" } }; if ($cfg.work -ne $p) { $script:cat = $null }; $cfg.work = $p }
    $cfg.mode = $mode; $db = $ui.GDbP.IsVisible -and $ui.GDb.IsChecked; Set-Vis $ui.Guide $false; if ($db -and -not $cfg.sqlon) { $cfg.sqlkind = 1; $cfg.sqlon = $true; $script:sqlShow = 1; $script:cat = $null }; $ui.GDb.IsChecked = $false; Set-Dicom $script:gDicom
}
# Overwriting is never left chosen for another folder or another access
function Reset-How { foreach ($k in 'ChHow', 'TgHow', 'RpHow', 'SortHow') { $ui[$k].SelectedIndex = 0 } }
function Set-Dicom([string]$p) { Reset-How; $new = $cfg.dicom -ne $p -or -not $cat; if ($cfg.dicom -ne $p) { $script:lifeTodo = $null }; $cfg.dicom = $p; if ($new) { $cfg.copies = ''; $cfg.sorted = ''; $cfg.unpacked = ''; $cfg.pictures = ''; $cfg.originals = ''; $cfg.moved = ''; $cfg.repaired = '' }; Save-Config; Write-AppLog 'info' "Access: $($cfg.mode). DICOM folder: $p"; if ($new) { Open-Data }; Show-Page 'Scan' }
function Get-Home([string]$Of = $cfg.dicom) { $sha = [Security.Cryptography.SHA256]::Create(); Join-Path $DataDir ('data\' + ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Of.ToLowerInvariant()))) -replace '-').Substring(0, 12)) }
function Get-Unpacked { if ($cfg.unpacked) { $cfg.unpacked } else { Sub 'Unpacked' } }
# Every DICOM folder has a folder of its own in the work folder
$own = ''; $fixes = $null
function Sub([string]$n) { if ($n -eq 'Originals' -and $cfg.originals) { return $cfg.originals }; if ($cfg.work) { [Dm.Win]::Join([Dm.Win]::Join($cfg.work, $(if ($own) { $own } else { [Dm.Places]::Name($cfg.dicom) })), $n) } else { '' } }
function Get-FixFile { [Dm.Places]::Rules($cfg.work, $own) }
# Results that belong to an earlier list of files. They would also keep the old list in memory
function Clear-Results { $script:edit = $null; $script:tested = $null; $script:ver = $null; $script:verDiff = $null; $script:verMiss = $null; $script:verShown = ''; Set-Rows $ui.VerGrid $null; $script:fix = $null; $script:fixFound = $null; $script:fixShown = ''; Set-Rows $ui.FixGrid $null; $script:catV++; Clear-Problems; Clear-Report }
function Open-Data {
    if ($job) { Show-Error 'Wait until the job is done, or stop it first.'; return }   # nothing is closed that cannot be opened again
    Stop-Sql; if ($state) { $state.Dispose(); $script:state = $null }; $script:cat = $null; $script:own = ''; $script:fixes = $null; Close-Splits; $board.Clear(); Clear-Results; Clear-Skips; [Dm.Space]::Forget()
    $j = New-Object Dm.LoadJob((Get-Home), $cfg.target, (New-Object 'Collections.Generic.Dictionary[string,string]' $board.Links)); $j.Work = $cfg.work; $j.Dicom = $cfg.dicom; $j.Rule = Get-Likeness
    Start-Work $j { param($j) $script:state = $j.St; $script:cat = $j.Cat; $script:own = $j.Own; $script:fixes = $j.Active; Set-Splits $j.Splits; Start-Sql; if ($cat) { Show-Names $j } }
}

# ---------------------------------------------------------------- scan
$tiles = @{}; $tileGo = @{ broken = 'Show and repair'; zip = 'Unpack'; ext = 'Add .dcm'; names = 'Match'; dup = 'Show'; other = 'Show' }
foreach ($t in @('images', 'DICOM files'), @('studies', 'Studies'), @('broken', 'Broken files'), @('zip', 'Dicomzip archives'), @('ext', 'Without .dcm'), @('names', 'Clinic names to link'), @('dup', 'Duplicates'), @('other', 'Not DICOM')) {
    $b = New-Object Windows.Controls.Button; $b.Style = $win.Resources['Tile']; $b.Tag = $t[0]; $s = New-Object Windows.Controls.StackPanel; foreach ($i in 0..2) { $x = New-Object Windows.Controls.TextBlock; $x.TextWrapping = 'NoWrap'; $x.TextTrimming = 'CharacterEllipsis'; [void]$s.Children.Add($x) }; $s.Children[0].Text = $t[1]; $s.Children[1].FontSize = 22; $s.Children[1].FontWeight = 'SemiBold'; $s.Children[2].FontSize = 12.5; Set-Ink $s.Children[2] $(if ($tileGo[$t[0]]) { 'Acc' } else { 'Mut' }); $b.Content = $s; [void]$ui.Tiles.Children.Add($b); $tiles[$t[0]] = $s
    $b.Add_Click({ if ($this.Tag -eq 'names') { Show-Page 'Clinics' } elseif ($tileGo[$this.Tag]) { Show-Files $this.Tag } })
}
$ui.ScanHow.SelectedIndex = [int]$cfg.full
# $null = not known yet
function Set-Tile([string]$k, $Value, [string]$Under = '', [bool]$Go = $false) {
    $s = $tiles[$k]; $b = $s.Parent; $v = if ($null -eq $Value) { '-' } else { N $Value }; if ($s.Children[1].Text -cne $v) { $s.Children[1].Text = $v }; if ($s.Children[2].Text -cne $Under) { $s.Children[2].Text = $Under }
    if ("$($b.Focusable) $($b.Uid)" -ne "$Go set") { $b.Uid = 'set'; $b.IsHitTestVisible = $Go; $b.Focusable = $Go; $b.SetResourceReference([Windows.Controls.Control]::BorderBrushProperty, $(if ($Go) { 'Edge' } else { 'Line' })) }; Set-Ink $s.Children[1] $(if ($null -eq $Value) { 'Mut' } elseif ($k -eq 'broken' -and $Value) { 'Err' } else { 'Ink' }); [Windows.Automation.AutomationProperties]::SetName($b, "$($s.Children[0].Text), $(if ($null -eq $Value) { 'not known yet' } else { $v })$(if ($Go) { ", $Under" })")
}
# The numbers count up during the first scan. While a folder is scanned again the old ones stay until it is done
function Update-Tiles {
    $live = if (-not $cat -and $job -is [Dm.Scanner]) { , $job.Live() }; $tiles.names.Children[0].Text = if ($live -or $cfg.one) { 'Clinic names' } else { 'Clinic names to link' }
    if ($live) { Set-Tile 'images' $live[0]; Set-Tile 'studies' $live[1]; Set-Tile 'names' $live[2]; Set-Tile 'broken' $live[3]; Set-Tile 'zip' $live[4]; Set-Tile 'ext' $live[5]; Set-Tile 'other' $live[6]; Set-Tile 'dup' $null }
    elseif ($cat) {
        Set-Tile 'images' $cat.Images $(if ($cat.Images) { Size $cat.Size }); Set-Tile 'studies' $cat.Studies $(if ($cat.Studies) { Plural $cat.Patients 'patient' }); $n = if ($cfg.one) { $nameRows.Count } else { [Dm.Home]::Loose($nameRows) }
        foreach ($x in @('broken', $cat.Broken), @('zip', $cat.Zips), @('ext', $cat.NoExt), @('names', $n), @('dup', $cat.Dups), @('other', $cat.Others)) { $go = $x[1] -gt 0; Set-Tile $x[0] $x[1] $(if (-not $go) { '' } elseif ($x[0] -eq 'names' -and $cfg.one) { 'Not used, all in one group' } else { $tileGo[$x[0]] }) ($go -and -not ($x[0] -eq 'names' -and $cfg.one)) }
    } else { foreach ($k in $tiles.Keys) { Set-Tile $k $null } }
}
function Update-Scan {
    Set-Path $ui.ScanPath $cfg.dicom; $scan = $job -is [Dm.Scanner]; $ui.ScanWhen.Text = if ($scan) { "Reads $(Plural $job.Threads 'file') at the same time" } elseif ($job -is [Dm.LoadJob]) { Get-Need } elseif ($cat) { 'Scanned ' + $cat.Scanned.ToString('yyyy-MM-dd HH:mm') + $(if ($cat.Full) { ', full check' }) } else { 'Not scanned yet' }
    $ui.ScanGo.Content = if ($cat) { 'Scan again' } else { 'Scan' }; $ui.ScanGo.Style = if ($cat) { $win.Resources[[Windows.Controls.Button]] } else { $win.Resources['Pri'] }; $ui.ScanGo.IsEnabled = -not $job -and -not $send; foreach ($k in 'ScanDir', 'ScanDir2') { $ui[$k].IsEnabled = $ui.ScanGo.IsEnabled }; $ui.ScanHowD.Text = if ($ui.ScanHow.SelectedIndex) { 'Also finds bad sectors and compressed images that are cut off. Takes much longer.' } else { 'Finds files that are cut off and damaged tags. A new scan only reads new and changed files.' }
    $ui.ScanFastT.Text = if ($cfg.low) { 'Speed: calm, so that others can use the disk at the same time.' } elseif ($cfg.files) { "Speed: reads $(Plural $cfg.files 'file') at the same time." } else { 'Speed: the program finds out how many files the disk can read at the same time.' }
    $none = [bool]$cat -and -not $cat.Images -and -not $scan; Set-Vis $ui.ScanNone $none; if ($none) { Set-Vis $ui.ScanZip ($cat.Zips -gt 0); $ui.ScanNoneT.Text = if (-not $cat.Files.Count) { 'The folder is empty. Choose the folder that has the files. Its subfolders are included.' } elseif ($cat.Zips) { "There $(if ($cat.Zips -eq 1) { 'is 1 archive' } else { "are $(N $cat.Zips) archives" }) that can have images. Unpack them, or choose another folder." } elseif ($cat.Broken) { "$(Plural $cat.Broken 'file') $(if ($cat.Broken -eq 1) { 'is' } else { 'are' }) broken. Choose another folder, or see the broken files." } else { "$(Plural $cat.Others 'file') $(if ($cat.Others -eq 1) { 'was' } else { 'were' }) found, but none of them is a DICOM image. Choose another folder." } }
    $ui.ScanNext.IsEnabled = [bool]$cat -and $cat.Images -gt 0; Set-Vis $ui.ScanNext (-not $none); $lost = -not $scan -and [Dm.Space]::Lost($cfg.dicom); $ui.ScanMsg.Text = if ($lost) { 'The DICOM folder cannot be reached. Connect the disk or share, or change the folder.' } else { '' }; Set-Ink $ui.ScanMsg $(if ($lost) { 'Err' } else { 'Ink' }); Update-Tiles
}
$ui.ScanFast.Add_Click({ Show-Settings 'Speed' 'Scan' }); $ui.ScanZip.Add_Click({ Show-Files 'zip' }); $ui.ScanDir2.Add_Click({ Invoke-Click $ui.ScanDir })
# After a scan: files that match the corrections and have not got them are held until they have
$oldCat = $null; $overDone = $false
function Test-Fixes { ($fixes -and $fixes.Any) -or ($state -and $state.Typed.Count -gt 0) }   # is anything saved: corrections, or values from the tag editor
function Test-Checked { -not (Test-Fixes) -or ($fixes -and $fixes.Seen -ceq [Dm.NeedJob]::Stamp($cat)) }
function Start-Need([scriptblock]$Next) {
    $o = $script:oldCat; $script:oldCat = $null; $k = $script:overDone; $script:overDone = $false; $script:needNext = $Next; if (-not $cat -or -not $state -or (Test-Checked)) { if ($Next) { & $Next }; return }
    if (-not $fixes) { $script:fixes = New-Object Dm.Fixes }; $j = New-Object Dm.NeedJob($o, $cat, $state, $fixes, (Get-FixFile)); $j.Known = $k; Start-Work $j { param($j) if ($j.Found) { Write-AppLog 'warn' "$(N $j.Found) images need the saved corrections and are not sent before they have them" }; if (-not $j.Stop -and $script:needNext) { & $script:needNext } }
}
function Start-Scan([switch]$ForgetUnpacked) {
    if (-not $state) { Open-Data; return }   # opening failed before, for example because the disk was full
    [Dm.Space]::Forget(); $e = Test-Folder $cfg.dicom $false; if ($e) { if ($e -eq 'Access denied' -and -not $IsAdmin) { Show-Ask 'Windows denies access to the DICOM folder' @("$($cfg.dicom) cannot be read as an ordinary user.", 'The program can restart as administrator and try again.') 'Restart as administrator' { Restart-Program -Admin } } else { Show-Fail 'The DICOM folder cannot be read' "$($e.TrimEnd('.')): $($cfg.dicom)" }; return }
    $cfg.full = [bool]$ui.ScanHow.SelectedIndex; $j = New-Object Dm.Scanner($cfg.dicom, (Get-Home), $cfg.full, $cat); $j.St = $state; $u = Get-Unpacked; if ($u -and -not [Dm.Win]::Inside($u, $cfg.dicom)) { $j.Extra = $u }; $j.ForgetExtra = [bool]$ForgetUnpacked
    Write-AppLog 'info' "Scan started: $($cfg.dicom)"; $script:oldCat = $cat; Start-Work $j { param($j) $script:cat = $j.Result; Clear-Results; $script:scanned = $j; Set-Names; Write-AppLog 'info' ("Scan $(if ($j.Stop) { 'stopped' } else { 'done' }): $(N $cat.Images) images, $(N $cat.Broken) broken, $(N ($j.Done - $j.Reused)) files read in $(Span $j.Seconds)") }
}
$ui.ScanGo.Add_Click({ Start-Scan }); $ui.ScanDir.Add_Click({ $p = Select-Folder 'Where are the DICOM files?' $cfg.dicom; if ($p) { Request-Dicom $p } })
# Asks first when a list of files is put away, or when the new folder can be changed
function Request-Dicom([string]$p) {
        if (-not $p -or $p -eq $cfg.dicom) { return }; if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }; $e = Test-AutoClash $p; if ($e) { Show-Error $e; return }; if ($cfg.work -and @(Get-Clash $p @($cfg.work)).Count) { Show-Error "The folder and the work folder $($cfg.work) are inside each other. Choose another one, or change the work folder under Settings."; return }
        $e = Test-Folder $p ($cfg.mode -eq 'open'); if ($e) { Show-Fail 'The folder cannot be used' "$($e.TrimEnd('.')): $p"; return }; if (-not $cat -and $cfg.mode -ne 'open') { Set-Dicom $p; return }
        $script:dicomTo = $p; $mine = @(foreach ($k in 'copies', 'originals', 'sorted', 'unpacked', 'pictures') { if ($cfg[$k]) { $k } }).Count
        Show-Ask 'Change the DICOM folder?' @("From $($cfg.dicom)", "To $p", $(if ($cat -and $cat.Images) { "The list of $(Plural $cat.Images 'image') is closed. It is kept, and comes back when you choose the old folder again." }), 'Clinics and AE titles stay. The new folder has to be scanned if it has not been scanned before.', $(if ($mine) { 'Folders of your own for copies, originals and other results go back to the root folder.' }), $(if ($cfg.mode -eq 'open') { 'You have Full access, so files in the new folder can be changed, moved and deleted. If a PACS server uses the folder, change the access to Edit copies only first.' })) 'Change folder' { if ($job -or $send) { return '!Wait until the job is done, or stop it first.' }; Set-Dicom $script:dicomTo }
}
$ui.ScanNext.Add_Click({ Show-Page 'Clinics' }); $ui.ScanHow.Add_SelectionChanged({ Update-Page })


# ---------------------------------------------------------------- send
$ui.SrvGrid.ItemsSource = $nodeRows; $ui.SrvShare.SelectedIndex = $cfg.share; $ui.SrvAe.Text = $cfg.ae; $ui.SrvRae.Text = $cfg.rae; $ui.SrvTls.IsChecked = $cfg.tls
function Get-Day { [DateTime]::Now.ToString('yyyy-MM-dd', $inv) }
function Save-Nodes { $cfg.nodes = @($nodeRows | ForEach-Object { @{ host = $_.Host; port = $_.Port; share = $_.Share; ps = $_.PerSecond; gb = $_.GbDay; day = $_.DayOf; used = $_.DayBytes } }); Save-Config }
$nodeChanged = [Action] { Save-Nodes; if ('Send', 'Settings' -contains $page) { Update-Page } }
function Add-Node($h) { $r = New-Object Dm.NodeRow; if ($h) { $r.Host = "$($h.host)"; $r.Port = "$($h.port)"; $r.Share = "$($h.share)"; $r.PerSecond = "$($h.ps)"; $r.GbDay = "$($h.gb)"; $used = [long]0; if ("$($h.day)" -eq (Get-Day) -and [long]::TryParse("$($h.used)", [ref]$used)) { $r.DayOf = "$($h.day)"; $r.DayBytes = $used } }; if (-not $h -and $nodeRows.Count) { $r.PerSecond = $nodeRows[0].PerSecond; $r.GbDay = $nodeRows[0].GbDay }; $r.Changed = $nodeChanged; $nodeRows.Add($r) }
foreach ($h in $cfg.nodes) { if ($h) { Add-Node $h } }; if (-not $nodeRows.Count) { Add-Node $null }
function Get-Target {
    $t = New-Object Dm.Target; $t.Calling = $cfg.ae.Trim(); $t.Tls = $cfg.tls; $t.Thumb = $cfg.thumb; $t.Timeout = [Math]::Max(5, $cfg.timeout); $t.Retries = $cfg.retries; $t.Connections = $cfg.conn; $t.Share = @('auto', 'even', 'weight', 'reserve')[$cfg.share]; if (-not $t.Calling) { throw 'Fill in your AE title, the name that the PACS knows this program by.' }
    foreach ($n in $nodeRows) { if (-not $n.Host) { throw 'Fill in the address of the PACS.' }; $p = 0; if (-not [int]::TryParse($n.Port, [ref]$p) -or $p -lt 1 -or $p -gt 65535) { throw 'Fill in a port. PACS usually use 104 or 11112.' }; $x = [Dm.Node]::Make($n.Host, $p, [Dm.NodeRow]::Num($n.Share), [Dm.NodeRow]::Num($n.PerSecond), [Dm.NodeRow]::Num($n.GbDay), $(if ($n.DayOf -eq (Get-Day)) { $n.DayBytes } else { 0 })); $t.Nodes.Add($x) }; $t
}
function Update-Send {
    Update-SendTab
    Update-SendPacs
    Update-TroubleLink; Set-Vis $ui.SendOne $cfg.one; $all, $sent, $err = $board.Sum($cfg.one); $left = $all - $sent; if (-not $err) { $script:sendFiles = $false }; $bad = $script:sendFiles; Set-Vis $ui.ClinPlace (-not $cfg.one -and -not $bad); if (-not $cfg.one -and -not $bad) { Update-ClinicList }; Update-Old; Set-Vis $ui.SendBad $bad; if ($bad) { [void](Update-List 'error' $ui.SendPlace); $ui.SendBadT.Text = "$(if ($errClinic) { "$(Plural (@($clinicRows | Where-Object { $_.Name -ceq $errClinic })[0].Errors) 'image') in $errClinic" } else { Plural $err 'image' }) could not be sent"; Update-Why }
    $ui.SendOne.Text = "$($cfg.oneName) are in one group and are sent to the AE title above. $(N $sent) of $(N $all) images are sent."; Set-Vis $ui.SendRetry ($err -gt 0); $ui.SendRetry.Content = if ($bad) { 'Hide failed images' } else { "Show $(Plural $err 'failed image')" }
    Set-Vis $ui.SendGo (-not $send -and (-not $cat -or $left -gt 0)); Set-Vis $ui.SendNext ([bool]$cat -and $all -gt 0 -and -not $left -and -not $send); $ui.SendGo.IsEnabled = [bool]$cat -and $left -gt 0 -and -not $send -and -not $job; $ui.SendGo.Content = if ($bad) { 'Send again' } elseif ($left -and $state -and $state.NeedCount -ge $left) { 'Send' } elseif ($left) { "$(if ($sent) { 'Continue, send' } else { 'Send' }) $(Plural $left 'image')" } else { 'Send' }; $ui.SendMsg.Text = if (-not $cat) { Get-Need } elseif ($send -or $bad) { '' } elseif ($all -and -not $left) { if ($w = Get-WaitText) { "The rest is sent. $w" } else { 'Everything is sent.' } } elseif ($cfg.one -and -not $cfg.rae.Trim()) { 'Which AE title should get the files?' } else { '' }
    $hide = if ($state) { $state.Hiding } else { 0 }; $need = if ($hide -eq 1) { [Math]::Max($left, 1) } elseif ($state) { $state.NeedCount } else { 0 }; Set-Vis $ui.SendHeld ($need -gt 0); $ui.HeldGo.Content = if ($hide -eq 1) { 'Save the copies...' } else { 'Finish corrections' }; $ui.HeldAs.Content = if ($hide) { 'Switch Anonymise off...' } else { 'Send them as they are' }
    if ($hide -eq 1) { $ui.SendGo.Content = 'Send'; $ui.SendGo.IsEnabled = $false; Set-Vis $ui.SendRetry $false }
    if ($need) { $ui.HeldT.Text = if ($hide -eq 1) { $(if ($fixes -and $fixes.Old) { $anonOld } else { 'Anonymise is on, but the anonymised copies are not saved. No image is sent before that.' }) + $(if ($sent) { " $(Plural $sent 'image') $(if ($sent -eq 1) { 'was' } else { 'were' }) sent before this." }) } elseif ($hide) { "$(Plural $need 'image') $(if ($need -eq 1) { 'has' } else { 'have' }) no finished anonymised copy and $(if ($need -eq 1) { 'is' } else { 'are' }) not sent." } else { "$(Plural $need 'image') still $(if ($need -eq 1) { 'needs' } else { 'need' }) a correction and $(if ($need -eq 1) { 'is' } else { 'are' }) not sent." }; foreach ($k in 'HeldGo', 'HeldAs') { $ui[$k].IsEnabled = -not $send -and -not $job }; if (-not $bad -and $left -gt $need) { $ui.SendGo.Content = "$(if ($sent) { 'Continue, send' } else { 'Send' }) $(Plural ($left - $need) 'image')" } }
    if (-not $send -and $cat -and (Test-PacsMoved)) { $ui.SendMsg.Text = 'The address of the PACS has changed.'; Set-Vis $ui.SendNext $false; Set-Vis $ui.SendGo $true; $ui.SendGo.Content = 'Continue...'; $ui.SendGo.IsEnabled = -not $job }
    if ($hide -eq 1) { $ui.SendGo.IsEnabled = $false }; if ($state -and $state.Problem -and -not $send) { $ui.SendMsg.Text = 'Sending is stopped. The list of sent or corrected images has a problem.' }
}
# Lost: only these images start over from the originals. Patients that would become one are asked about in both cases
function Request-Finish($Lost) {
    if ($cfg.mode -eq 'read') { Show-Error 'Read-only does not save copies. Change the access to Edit copies only first, at the top of the menu.'; return }
    if (-not (Test-Fixes)) { if ($Lost) { Start-Finish (Get-Fixes) $Lost } else { Show-Left @() }; return }; $script:finLost = $Lost; $jj = New-Object Dm.JoinJob($cat, $fixes); $jj.Saved = Get-TagAsk; Start-Work $jj { param($j) if ($j.Stop) { return }; if (-not $j.Joins.Count) { Start-Finish (Get-Fixes) $script:finLost; return }; $script:joins = $j.Joins
        Show-Ask 'New images change which patients become one' (New-JoinBox $j.Joins) 'Correct the images' { if (-not $script:joinBox.IsChecked) { return '!Tick the box if they are the same patient. Otherwise press Cancel and change the corrections under Change tags.' }; foreach ($x in $script:joins) { [void]$fixes.Joined.Add($x.Key) }; $e = Wait-For ([Dm.Away]::Keep($fixes, (Get-FixFile))); if ($e) { return "!$e" }; Start-Finish (Get-Fixes) $script:finLost } }
}
function Get-Fixes { if ($fixes) { $fixes } else { New-Object Dm.Fixes } }
# Lost: only these images, from the originals
function Start-Finish($Set, $Lost) {
    $t = Get-Copies; $e = Test-Target $t; if ($e) { Show-Error $e; return }; $script:again = $state.ResentCount; $script:needAt = $state.NeedCount; $j = if ($Lost) { [Dm.Prep]::Over($Lost, $state, $Set, $cfg.dicom, $t) } else { [Dm.Prep]::Finish($cat, $state, $Set, $cfg.dicom, $t) }; Set-Books $j
    Start-Work $j { param($j) Write-AppLog 'info' "$($j.Title): $(N $j.Changed) changed, $(N $j.Failed) failed"; $l = @($(if ($j.Stop) { 'Stopped.' }), "$(Plural ([Math]::Max(0, $script:needAt - $state.NeedCount)) 'image') corrected. The copies are saved in $(Get-Copies).", (Get-Again ($state.ResentCount - $script:again))); if ($state.NeedCount) { Show-Left $l } else { Show-Ask 'Done' $l 'OK' $null } }
}
# What still waits, why, and the way on
function Show-Left($Lines) {
    $script:leftLines = $Lines; Start-Work (New-Object Dm.LeftJob($cat, $state)) { param($j) $n = $state.NeedCount; $script:lost = $j.Lost; $k = $j.Lost.Count; $l = @($script:leftLines) + "$(Plural $n 'image') $(if ($n -eq 1) { 'is' } else { 'are' }) still not sent:"; foreach ($x in @($j.Reasons) | Select-Object -First 3) { $l += "$(N $x.Value): $($x.Key)" }; if (@($j.Reasons | Where-Object { $_.Key -eq [Dm.State]::PickText }).Count) { $l += 'Which image is sent for an ID is chosen under Problem files, Same ID.' }; if (@($j.Reasons | Where-Object { $_.Key -eq [Dm.State]::OldWhy }).Count) { $l += [Dm.Many]::Cure([Dm.State]::OldWhy) }
        if ($k) { $l += "$(Plural $k 'image') $(if ($k -eq 1) { 'has' } else { 'have' }) a copy with changes that were never saved. $(if ($k -eq 1) { 'It' } else { 'They' }) can start over from the originals."; Show-Ask $(if ($script:leftLines) { 'Some images still wait' } else { 'The correction has to be made again' }) $l 'Start over from the originals...' { Request-Over } }
        elseif (-not (Test-Fixes) -and $j.Plain) { Show-Ask 'The correction has to be made again' @('It was stopped before it was ready, and what it should change is not saved.', 'Make it again under Change tags or DICOM tag editor. If the images are right, choose Send them as they are.') 'OK' $null } else { Show-Ask 'Some images still wait' $l 'OK' $null } }
}
function Request-Over {
    $k = $script:lost.Count; Show-Ask "Start over with $(Plural $k 'image')?" @("$(if ($k -eq 1) { 'A new copy is made from the original' } else { 'New copies are made from the originals' })$(if ($fixes -and $fixes.Any) { ' with the saved corrections' }). The other images are not touched.", 'Changes that were made in the tag editor before are lost for these images and have to be made again.', $(if (-not $fixes -or -not $fixes.Any) { 'There are no saved corrections, so these images are then sent with their original values.' })) 'Start over' { Request-Finish $script:lost }
}
function Show-Anon { Show-Page 'Change'; Show-ChangeTab 'Anon'; Update-Page }
$ui.HeldGo.Add_Click({ if ($state.Hiding -eq 1) { Show-Anon } else { Request-Finish } })
$ui.HeldAs.Add_Click({
        if ($state.Hiding -eq 1 -and -not ($fixes -and $fixes.Kinds.Count)) { Show-Ask 'Switch Anonymise off?' @('The images are sent with the names and IDs they have.', 'Nothing is sent until you press Send.') 'Switch it off' { Clear-Anon; Update-Page }; return }
        if ($state.Hiding) { Show-Ask 'Switch Anonymise off?' @('Anonymised copies are saved for this DICOM folder, and Send uses them. To send the names and IDs again, untick Anonymise under Change tags and save the copies once more, or choose Remove the copies there.') 'Open Change tags' { Show-Anon }; return }
        # Only images that wait for a correction and nothing else. The others stay where they are
        Start-Work (New-Object Dm.LeftJob($cat, $state)) { param($j) if ($j.Stop) { return }; $n = $j.Plain; $k = $state.NeedCount - $n; if ($n -le 0) { Show-Left @('These images cannot be sent as they are.'); return }
            Show-Ask "Send $(Plural $n 'image') as $(if ($n -eq 1) { 'it is' } else { 'they are' })?" @('The values stay as they are now, also where you have chosen a correction.', $(if ($k -gt 0) { "$(Plural $k 'image') $(if ($k -eq 1) { 'waits' } else { 'wait' }) for something else and $(if ($k -eq 1) { 'is' } else { 'are' }) still not sent." }), $(if ($fixes -and $fixes.Kinds.Count) { 'The images are not anonymised then. Names and IDs are sent.' }), 'Nothing is sent until you press Send.') 'Send as they are' { Start-Work (New-Object Dm.AsTheyAre($cat, $state)) { param($j) Write-AppLog 'warn' "$(N $j.Done) images may be sent without their correction"; if ($j.Kept) { Show-Left @("$(Plural $j.Done 'image') can be sent now.") } } } } })
# One line for each reason, with what to do about it
$whyOf = $null
function Update-Why {
    if ([object]::ReferenceEquals($script:whyOf, $fixFound)) { return }; $script:whyOf = $fixFound; $ui.SendWhy.Children.Clear(); if (-not $fixFound) { return }; $l = @($fixFound.Reasons); $most = if ($ui.Root.ActualHeight -lt 680) { 2 } else { 5 }
    foreach ($x in $l | Select-Object -First $most) { $t = New-Object Windows.Controls.TextBlock; $t.Margin = '0,0,0,3'; $t.Text = "$(N $x.Value): $($x.Key). $([Dm.Many]::Cure($x.Key))"; [void]$ui.SendWhy.Children.Add($t) }; if ($l.Count -gt $most) { $t = New-Object Windows.Controls.TextBlock; $t.Style = $win.Resources['D']; $t.Text = "$(Plural ($l.Count - $most) 'more reason') in the list"; [void]$ui.SendWhy.Children.Add($t) }
}
$ui.SendNext.Add_Click({ Show-Page 'Verify' })
function Save-Aes { $a = $ui.SrvAe.Text.Trim(); $r = $ui.SrvRae.Text.Trim(); if ($cfg.ae -cne $a -or $cfg.rae -cne $r) { $cfg.ae = $a; $cfg.rae = $r; Save-Config; Update-Page } }
foreach ($k in 'SrvAe', 'SrvRae') { $ui[$k].Add_LostFocus({ Save-Aes }) }
$ui.SrvShare.Add_SelectionChanged({ $cfg.share = $ui.SrvShare.SelectedIndex; Save-Config; Update-Page }); $ui.SrvTls.Add_Click({ $cfg.tls = [bool]$ui.SrvTls.IsChecked; Save-Config }); $ui.SrvAdd.Add_Click({ Add-Node $null; Save-Nodes; Update-Page })
function New-CheckLines($checks, [switch]$Ways) {   # what must be fixed comes first, and hundreds of AE titles do not fill the window
    $all = @(@($checks | Where-Object { $_.Level -eq 'bad' }) + @($checks | Where-Object { $_.Level -ne 'bad' })); $more = $all.Count - 30; if ($more -gt 0) { $all = @($all[0..29]) + (New-Object Dm.Check("And $more more", 'Fix these first, then test again', 'warn')) }
    foreach ($c in $all) { $g = New-Object Windows.Controls.DockPanel; $g.Margin = '0,0,0,10'; $i = New-Object Windows.Controls.TextBlock; $i.Width = 26; $i.FontFamily = 'Segoe Fluent Icons, Segoe MDL2 Assets'; $i.FontSize = 15; $i.Text = [string][char]@{ ok = 0xE73E; warn = 0xE7BA; bad = 0xE711 }[$c.Level]; Set-Ink $i @{ ok = 'Good'; warn = 'Warn'; bad = 'Err' }[$c.Level]; [Windows.Automation.AutomationProperties]::SetName($i, @{ ok = 'Ready'; warn = 'Good to know'; bad = 'Must be fixed' }[$c.Level]); [void]$g.Children.Add($i); $way = if ($Ways -and $c.Level -ne 'ok') { New-CheckWay $c }; $s = New-Object Windows.Controls.StackPanel; $a = New-Object Windows.Controls.TextBlock; $a.Text = $c.Text; $b = New-Object Windows.Controls.TextBlock; $b.Text = $c.Detail; $b.Style = $win.Resources['D']; [void]$s.Children.Add($a); [void]$s.Children.Add($b); if ($way) { [Windows.Controls.DockPanel]::SetDock($way, 'Right'); [void]$g.Children.Add($way) }; [void]$g.Children.Add($s); $g }
}
function Start-Check([bool]$Then) {
    $go = $script:goingOn; $script:goingOn = $false; if ($Then -and -not $go -and $script:lifeTodo -and $script:lifeTodo.wait) { $script:lifeTodo = $null }   # the user has taken over
    Save-Aes; try { $t = Get-Target } catch { Show-Error $_.Exception.Message; return }; $l = if ($cat) { if ($Then) { Get-SendList } else { $board.ToSend($cfg.one, $cfg.rae.Trim()) } }; if ($Then) {
        if (-not $state -or -not $cat -or -not (Confirm-Sql)) { return }; if ($state.Hiding -eq 1) { Show-Ask 'Nothing can be sent yet' @('Anonymise is on, but the anonymised copies are not saved. Save them under Change tags, or switch Anonymise off.') 'Open Change tags' { Show-Anon }; return }; if (-not (Confirm-Pacs { if ($ui.SendGo.IsVisible -and ($ui.SendGo.IsEnabled -or $sendOnly)) { Start-Check $true } })) { return }
        if ($state.Problem -and $state.Problem -match 'damaged|missing|not complete') {
            Show-Ask 'Sending cannot start yet' @("$($state.Problem.TrimEnd('.')).", 'The program can go on with the part of the list that could be read. What could not be read is lost. All files are checked against the saved corrections again, but values that were typed in the tag editor may be lost.', $(if ($state.Problem -match 'damaged') { 'The damaged file is kept with .damaged at the end of its name.' })) 'Go on without what is lost' { try { $state.Accept() } catch { return "!$($_.Exception.InnerException.Message)" }; Write-AppLog 'warn' 'A damaged list was replaced with the part that could be read'; if ($fixes) { $fixes.Seen = '' }; Start-Work (New-Object Dm.ApplyJob($state, $cat)) { param($j) Set-Clinics; Start-Check $true } }; return
        }
        if ($state.Problem) { Show-Ask 'Sending cannot start' @("$($state.Problem.TrimEnd('.')).", 'The program keeps a list of what has been sent and corrected. Without a list that is whole, wrong images could be sent.', $(if ($state.Problem -match 'disk|space|write') { "Free some space on the disk with $DataDir, then start the program again." } else { 'Do the corrections under Change tags again. The log has the details.' })) 'OK' $null; return }
        if (-not (Test-Checked)) { $script:needGo = $go; Start-Need { $script:goingOn = $script:needGo; Start-Check $true }; return }
    }
    $used = @(if ($l) { $l.Used }); if (-not $used.Count -and -not ($Then -and $l)) { $used = @($cfg.rae.Trim() | Where-Object { $_ }) }   # Test works also before any image is known
    if (-not $used.Count) { Show-Error $(if ($cfg.one) { 'All files are in one group. Fill in the AE title that should get them.' } else { 'Fill in an AE title to send to.' }); return }; $names = $null; if ($Then -and $l) { $names = $l.Names }; $script:preThen = $Then; $script:preGo = $go; $script:preMissing = if ($l) { $l.Missing } else { 0 }
    Find-Trial $Then $l
    $pre = New-Object Dm.PreCheck($cfg.dicom, $DataDir, $t, [string[]]$used, $cat, $names, $script:onlyFailed, $(if ($Then -and $l) { $l.Ae }), $(if ($Then -and -not $cfg.one) { Get-NameChanges })); $pre.St = $state; if ($Then) { $pre.Homes = [IO.Path]::Combine($DataDir, 'data'); $pre.Open = Get-Home }; if ($Then -and $sendOnly -and $sendOnly.study) { $pre.Study = $sendOnly.study }; if ($Then -and $l.Images -le $l.Sent -and $sendOnly) { Show-Error "There is nothing left to send for $($sendOnly.name)."; return }
    Start-Work $pre { param($j) if ($j.Stop) { return }; for ($i = 0; $i -lt $nodeRows.Count -and $i -lt $j.NodeState.Count; $i++) { $nodeRows[$i].Status = $j.NodeState[$i] }
        $c = @($j.Checks.ToArray()); if ($script:preMissing) { $c += New-Object Dm.Check('AE titles', "$(Plural $script:preMissing 'clinic') without AE title $(if ($script:preMissing -eq 1) { 'is' } else { 'are' }) left out", 'warn') }
        if ($script:preThen) {
            if ($j.Held -and -not $j.Left) { Show-Ask 'Nothing can be sent yet' @("$(Plural $j.Held 'image') still $(if ($j.Held -eq 1) { 'needs' } else { 'need' }) a correction. Choose Finish corrections.") 'Finish corrections' { Request-Finish }; return }
            if ($j.Held) { $c += New-Object Dm.Check('Corrections', "$(Plural $j.Held 'image') still $(if ($j.Held -eq 1) { 'needs' } else { 'need' }) a correction and $(if ($j.Held -eq 1) { 'is' } else { 'are' }) not sent", 'warn') }
            if ($state.ReplacedCount) { $c += New-Object Dm.Check('Replaced images', "$(Plural $state.ReplacedCount 'image') $(if ($state.ReplacedCount -eq 1) { 'has' } else { 'have' }) another content than when $(if ($state.ReplacedCount -eq 1) { 'it was' } else { 'they were' }) sent, and $(if ($state.ReplacedCount -eq 1) { 'is' } else { 'are' }) sent again", 'warn') }
            if ($state.ResentCount) { $c += New-Object Dm.Check('Corrected after sending', "$(Plural $state.ResentCount 'image') $(if ($state.ResentCount -eq 1) { 'is' } else { 'are' }) sent again. The PACS may keep its old version", 'warn') }
            if ($cat.Undecided) { $c += New-Object Dm.Check('Same ID, different content', "$(Plural $cat.Undecided 'file') $(if ($cat.Undecided -eq 1) { 'has' } else { 'have' }) the ID of another image and $(if ($cat.Undecided -eq 1) { 'is' } else { 'are' }) not sent. Choose what to send under Problem files", 'warn') }
            if (-not $cfg.one -and $board.Suggestions) { $c += New-Object Dm.Check('Clinic suggestions', "$(Plural $board.Suggestions 'suggestion') not accepted. Those names count as their own clinics. See Clinics", 'warn') }
            if ($j.Uncorrected) { $c += New-Object Dm.Check('Clinic names in the files', "$(Plural $j.Uncorrected 'image') $(if ($j.Uncorrected -eq 1) { 'is' } else { 'are' }) sent with the old name. Correct it under Change tags", 'warn') }
            if ($cat.Zips) { $c += New-Object Dm.Check('Archives', "$(Plural $cat.Zips 'archive') not unpacked. Images in them are not sent. See Unpack zipped studies", 'warn') }
            if ($cat.Held) { $c += New-Object Dm.Check('Images that are not complete', "$(Plural $cat.Held 'repaired image') $(if ($cat.Held -eq 1) { 'is' } else { 'are' }) not sent. See Repair files, Not complete", 'warn') }
            $q = Get-SqlCheck; if ($q) { $c += $q }
            if (-not $cfg.tls) { $c += New-Object Dm.Check('Encryption', 'The images are sent without encryption. That is common inside a clinic network', 'warn') }
        }
        $bad = @($c | Where-Object { $_.Level -eq 'bad' }).Count; $sum = if ($bad) { 'Something must be fixed first.' } else { 'Everything that is needed works.' }
        if ($script:preThen) { $script:sendBytes = $j.LeftBytes; if (-not $bad) { $sum += " $(Plural $j.Left 'image'), $(Size $j.LeftBytes), will be sent." }; if ($script:preGo -and -not $bad) { Write-AppLog 'info' 'Sending goes on by itself'; $r = Start-Sending; if ($r -is [string]) { Write-AppLog 'warn' $r.TrimStart('!') }; return }; if ($script:preGo -and (Set-GoLater "$(@($c | Where-Object { $_.Level -eq 'bad' } | ForEach-Object { "$($_.Text), $($_.Detail)" })[0])")) { return }; Show-Ask 'Check before start' (@($j.Who, $(if ($sendOnly) { "Only $($sendOnly.name)." }), (New-CheckSum $sum)) + @(New-CheckLines $c -Ways) + @(New-TroubleLink)) 'Start sending' { Start-Sending } -NoOk:([bool]$bad); Show-TrialButton } else { Show-Ask 'Test' (@($sum) + @(New-CheckLines $c) + @(New-TroubleLink)) 'OK' $null } }
}
$ui.SrvTest.Add_Click({ $script:onlyFailed = $false; Start-Check $false }); $ui.SendGo.Add_Click({ $script:sendBytes = 0; $script:onlyFailed = [bool]$script:sendFiles; $script:sendOnly = $(if ($script:sendFiles -and $errClinic) { @{ name = $errClinic; clinic = $errClinic; names = $null; study = '' } }); Start-Check $true }); $onlyFailed = $false; $sendFiles = $false
function Start-Sending {
    if ($send) { return }; $q = Test-SqlSend; if ($q) { return "!$q" }; if ($helper) { return "!This computer helps $($helper.MainName) now. Choose Leave under Several computers first." }; if (-not $state) { return '!Open the list of files first.' }; $t = Get-Target; $l = Get-SendList; if ($l.Images -le $l.Sent) { return '!There is nothing left to send.' }
    $from = $cat.For($l.Names); if ($sendOnly -and $sendOnly.study) { $from = [Dm.Home]::Only($from, $sendOnly.study) }; if ($script:onlyFailed) { $from = [Dm.Many]::Failed($from) }; $n = if ($script:onlyFailed) { $board.Sum($cfg.one)[2] } else { $l.Images - $l.Sent }; $s = New-Sending $t $from $l; Write-AppLog 'info' "Sending started: $(N $n) images to $(($t.Nodes | ForEach-Object Address) -join ', ')"; $script:nodesAt = 0; $script:sendMeter = New-Object Dm.Meter; $script:keptAt = $state.KeptCount; [void]$state.Rep.Begin($s, '', (Get-PacsText)); $script:sendAim = Get-SendAim $l; $script:send = $s; Start-Follow $s; [void]$s.Start(); Update-Bar; Update-Page
}
function Update-Sending {
    $s = $script:send; $day = Get-Day; for ($i = 0; $i -lt $nodeRows.Count -and $i -lt $s.Target.Nodes.Count; $i++) { $n = $s.Target.Nodes[$i]; $r = $nodeRows[$i]; $r.DayBytes = $n.DayBytes; $r.DayOf = $day; $r.Status = if ($n.Down) { "Not answering: $($n.Message)" } else { "$(N $n.Sent) sent" }; $r.Now = if ($n.Down) { 'Tried again every 30 seconds' } else { '{0} images/s, {1} MB/s, {2}' -f (N $n.Rate), (N $n.MbRate), (Plural $n.Open 'connection') } }
    if (++$script:nodesAt % 60 -eq 0) { Save-Nodes }   # the limit per day is right also after a power failure
    if ($page -eq 'Send' -or $script:nodesAt % 10 -eq 0) { Update-Progress }; if ($page -eq 'Send') { Update-Page }
}
# What a sending of everything did not take with it. '' when there is nothing, or when only some images were chosen
function Get-LeftOut {
    if (-not $cat -or $sendOnly -or $script:onlyFailed -or $script:repBack) { return '' }; $l = Get-SendList; $v = if ($rep.Last) { $rep.Last.All.Values }; $x = @($(if ($cat.Broken) { Plural $cat.Broken 'broken file' }), $(if ($cat.Zips) { "$(Plural $cat.Zips 'archive') not unpacked" }), $(if ($l.Missing) { "$(Plural $l.Missing 'clinic') without AE title" }), $(if ($l.Off) { "$(Plural $l.Off 'clinic') not ticked" }) | Where-Object { $_ }); @($(if ($x.Count) { "Not among them: $($x -join ', ')." }), $(if ($v) { "$(Plural $v 'image') $(if ($v -eq 1) { 'has' } else { 'have' }) other values in the PACS." }) | Where-Object { $_ }) -join ' '
}
function Update-Progress { if ($cat) { $board.Progress($cat.Progress()) } }
function Complete-Sending($s) {
    Update-Progress; foreach ($r in $nodeRows) { $r.Now = '' }; Save-Nodes; $ok = $s.Done - $s.Failed; Write-AppLog $(if ($s.Failed) { 'warn' } else { 'info' }) "Sending $(if ($s.Error) { 'ended with an error' } elseif ($s.Stop) { 'stopped' } else { 'done' }): $(N $ok) sent, $(N $s.Failed) errors, $(Size $s.Bytes) in $(Span $s.Seconds)"
    $kept = if ($state) { $state.KeptCount - $script:keptAt } else { 0 }; $more = @($(if ($s.Held) { "$(Plural $s.Held 'image') still $(if ($s.Held -eq 1) { 'needs' } else { 'need' }) a correction and $(if ($s.Held -eq 1) { 'was' } else { 'were' }) not sent. Choose Finish corrections." }), $(if ($kept) { "$(Plural $kept 'corrected image'): $(if ($s.Unsure) { "the PACS already had them. For $(N $s.Unsure) of them nobody knows if it has the corrected version or the old one. Look at them in the PACS, delete the old ones there" } else { 'the PACS kept its old version, or may have. Delete the old images in the PACS' }), then send again." }))
    if ($s.Error) { Write-AppLog 'error' "Sending: $($s.Error)"; Show-Fail 'Sending stopped' $s.Error } elseif (-not $s.Stop -and -not $s.Done) { Show-Ask 'Nothing was sent' @($(if (-not $s.Held) { 'All chosen images are sent already.' }), $more[0], (Get-WaitText), (Get-LeftOut)) 'OK' $null }
    elseif (-not $s.Stop) { Show-Ask 'Sending is done' @("$(Plural $ok 'image') sent and confirmed by the PACS.", $(if ($s.Failed) { "$(Plural $s.Failed 'image') could not be sent. Choose Show failed images to see why." }), $more[0], $more[1], (Get-WaitText), (Get-LeftOut)) 'OK' $null; try { [Media.SystemSounds]::Asterisk.Play() } catch { } }
    else { $x = Get-LeftOut; if ($x -and -not $ui.Ask.IsVisible) { Show-Ask 'Sending is stopped' @("$(Plural $ok 'image') sent.", $x) 'OK' $null } }; Update-Page; Complete-Report $s
}
$ui.SendRetry.Add_Click({ $script:sendFiles = -not $script:sendFiles; $script:errClinic = ''; Update-Page })
