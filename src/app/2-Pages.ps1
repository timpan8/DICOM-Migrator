
# ---------------------------------------------------------------- navigation
$pages = @(foreach ($p in @($ui.NavList) + @($navGroups | ForEach-Object { $ui["Nav$_"] })) { foreach ($r in $p.Children) { if ($r -is [Windows.Controls.RadioButton]) { $r.Name.Substring(3) } } })   # every row in the menu is a page
$panes = @{ Problem = 'PFiles'; Repair = 'PFiles'; Unpack = 'PFiles' }   # these pages share one layout
function Get-Pane([string]$p) { if ($panes[$p]) { $panes[$p] } else { "P$p" } }
function Show-Page([string]$Name) { $script:page = $Name; $script:sendFiles = $false; $o = Get-Pane $Name; foreach ($p in $pages) { if ((Get-Pane $p) -ne $o) { Set-Vis $ui[(Get-Pane $p)] $false } }; Set-Vis $ui[$o] $true; if (-not $ui["Nav$Name"].IsChecked) { $ui["Nav$Name"].IsChecked = $true }; Open-NavGroup $Name; Update-Page }
foreach ($p in $pages) { $ui["Nav$p"].Add_Checked({ $n = $this.Name.Substring(3); if ($script:page -ne $n) { Show-Page $n } }) }
function Update-Page {
    if ($script:busyUi) { return }; $script:busyUi = $true
    try {
        $ui.ModeT.Text = @{ read = 'Read-only'; hybrid = 'Hybrid'; open = 'Full access'; '' = '' }[$cfg.mode]; $ui.ModeD.Text = @{ read = 'Nothing is changed.'; hybrid = 'The DICOM folder is only read.'; open = 'Originals change only if you choose it.'; '' = '' }[$cfg.mode]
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
function Show-Guide([int]$Step) {
    if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }; $script:gStep = $Step; Set-Vis $ui.Guide $true; $last = if ($ui.GRead.IsChecked) { 2 } else { 3 }; $ui.GMsg.Text = ''; Set-Vis $ui.GAdmin $false
    Update-Steps; $ui.GTitle.Text = @('', 'What may the program do with your files?', 'Where are the DICOM files?', 'Where may the program save files?')[$Step]; Set-Vis $ui.G1 ($Step -eq 1); Set-Vis $ui.G2 ($Step -gt 1); $ui.GBack.Content = if ($Step -eq 1) { 'Cancel' } else { 'Back' }; Set-Vis $ui.GBack ($Step -gt 1 -or [bool]$cfg.dicom)
    if ($Step -eq 1 -and -not ($ui.GRead.IsChecked -or $ui.GHyb.IsChecked -or $ui.GOpen.IsChecked)) { if ($cfg.mode -eq 'read') { $ui.GRead.IsChecked = $true } elseif ($cfg.mode -eq 'open') { $ui.GOpen.IsChecked = $true } else { $ui.GHyb.IsChecked = $true } }
    if ($Step -eq 2) { $ui.G2D.Text = 'Choose the folder with the files. Subfolders are included. You can also paste a path, for example to a shared folder.'; $ui.GDir.Text = $cfg.dicom; $ui.G2I.Text = '' }
    if ($Step -eq 3) { $ui.G2D.Text = 'Corrected copies, saved originals and lists end up here. Choose a disk with plenty of room.'; $ui.GDir.Text = $cfg.work; Update-Free }
    $ui.GNext.Content = if ($Step -ge $last) { 'Done' } else { 'Next' }; if ($Step -gt 1) { [void]$ui.GDir.Focus() }
}
$ui.GDirGo.Add_Click({ $p = Select-Folder $ui.GTitle.Text $ui.GDir.Text; if ($p) { $ui.GDir.Text = $p } })
# Free space is looked up a moment after the last key, because a server that does not exist takes long to answer
function Update-Free { $t = $ui.GDir.Text.Trim().Trim('"'); $f = if ($script:gStep -eq 3 -and $t -match '^([A-Za-z]:\\|\\\\[^\\]+\\[^\\]+)') { [Dm.Space]::Free($t) } else { -1 }; $ui.G2I.Text = if ($script:gStep -ne 3) { '' } elseif ($f -ge 0) { "$(Size $f) is free. $(Get-NeedText)" } else { Get-NeedText } }
$gTimer = New-Object Windows.Threading.DispatcherTimer; $gTimer.Interval = [TimeSpan]::FromMilliseconds(500); $gTimer.Add_Tick({ Update-Free; if ([Dm.Space]::Free($ui.GDir.Text.Trim()) -ne -2) { $gTimer.Stop() } })
$ui.GDir.Add_TextChanged({ $ui.GMsg.Text = ''; Set-Vis $ui.GAdmin $false; Update-Free; $gTimer.Stop(); if ($script:gStep -eq 3 -and $ui.GDir.Text.Trim()) { $gTimer.Start() } })
$ui.GBack.Add_Click({ if ($script:gStep -eq 1) { Set-Vis $ui.Guide $false } else { Show-Guide ($script:gStep - 1) } })
$ui.GAdmin.Add_Click({ $cfg.mode = if ($ui.GRead.IsChecked) { 'read' } elseif ($ui.GOpen.IsChecked) { 'open' } else { 'hybrid' }; $cfg.dicom = $script:gDicom; if ($script:gStep -eq 3) { $cfg.work = $ui.GDir.Text.Trim().Trim('"') }; Restart-Program -Admin })
$gDicom = ''
$ui.GNext.Add_Click({
        if ($script:gStep -eq 1) { Show-Guide 2; return }
        $p = Wait-For ([Dm.Away]::Unc($ui.GDir.Text.Trim().Trim('"').Replace('/', '\'))); if ($p -match '^[A-Za-z]:$') { $p += '\' }; if ($p.Length -gt 3) { $p = $p.TrimEnd('\') }
        if ($p -notmatch '^([A-Za-z]:\\|\\\\[^\\]+\\[^\\]+)') { $ui.GMsg.Text = 'Write a full path, for example D:\DICOM or \\server\images'; return }
        $mode = if ($ui.GRead.IsChecked) { 'read' } elseif ($ui.GOpen.IsChecked) { 'open' } else { 'hybrid' }
        if ($script:gStep -eq 2) {
            $script:gDicom = $p; $e = Test-Folder $p ($mode -eq 'open'); if ($e) { $ui.GMsg.Text = "$($e.TrimEnd('.')). $(Get-Advice $e)"; Set-Vis $ui.GAdmin ($e -eq 'Access denied' -and -not $IsAdmin); return }
            if ($mode -ne 'read') { Show-Guide 3; if (-not $ui.GDir.Text) { $ui.GDir.Text = '' }; return }
        }
        else {
            if (@(Get-Clash $p @($script:gDicom)).Count) { $ui.GMsg.Text = 'The work folder and the DICOM folder cannot be inside each other. Choose another one.'; return }
            $e = Wait-For ([Dm.Away]::Target($p)); if ($e) { $ui.GMsg.Text = "$($e.TrimEnd('.')). $(Get-Advice $e)"; Set-Vis $ui.GAdmin ($e -like 'Access denied*' -and -not $IsAdmin); return }; if ($fixes -and $cfg.work -and $cfg.work -ne $p -and $cfg.dicom -eq $script:gDicom) { $e = Wait-For ([Dm.Away]::Carry($fixes, $p, $cfg.dicom)); if ($e) { $ui.GMsg.Text = "The corrections could not be saved there. $e"; return } }; if ($cfg.work -ne $p) { $script:cat = $null; }; $cfg.work = $p
        }
        $cfg.mode = $mode; Set-Vis $ui.Guide $false; Set-Dicom $script:gDicom
    })
# Overwriting is never left chosen for another folder or another access
function Reset-How { foreach ($k in 'ChHow', 'TgHow', 'FixHow', 'SortHow') { $ui[$k].SelectedIndex = 0 } }
function Set-Dicom([string]$p) { Reset-How; $new = $cfg.dicom -ne $p -or -not $cat; $cfg.dicom = $p; if ($new) { $cfg.copies = ''; $cfg.sorted = ''; $cfg.unpacked = ''; $cfg.pictures = ''; $cfg.originals = '' }; Save-Config; Write-AppLog 'info' "Access: $($cfg.mode). DICOM folder: $p"; if ($new) { Open-Data }; Show-Page 'Scan' }
function Get-Home { $sha = [Security.Cryptography.SHA256]::Create(); Join-Path $DataDir ('data\' + ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($cfg.dicom.ToLowerInvariant()))) -replace '-').Substring(0, 12)) }
function Get-Unpacked { if ($cfg.unpacked) { $cfg.unpacked } else { Sub 'Unpacked' } }
# Every DICOM folder has a folder of its own in the work folder
$own = ''; $fixes = $null
function Sub([string]$n) { if ($n -eq 'Originals' -and $cfg.originals) { return $cfg.originals }; if ($cfg.work) { [Dm.Win]::Join([Dm.Win]::Join($cfg.work, $(if ($own) { $own } else { [Dm.Places]::Name($cfg.dicom) })), $n) } else { '' } }
function Get-FixFile { [Dm.Places]::Rules($cfg.work, $own) }
# Results that belong to an earlier list of files. They would also keep the old list in memory
function Clear-Results { $script:edit = $null; $script:ver = $null; $script:verDiff = $null; $script:verMiss = $null; $script:verShown = ''; Set-Rows $ui.VerGrid $null; $script:fix = $null; $script:fixFound = $null; $script:fixShown = ''; Set-Rows $ui.FixGrid $null; $script:twin = $null; $script:catV++; Clear-Report }
function Open-Data {
    if ($state) { $state.Dispose(); $script:state = $null }; $script:cat = $null; $script:own = ''; $script:fixes = $null; $board.Clear(); Clear-Results; [Dm.Space]::Forget()
    $j = New-Object Dm.LoadJob((Get-Home), $cfg.target, (New-Object 'Collections.Generic.Dictionary[string,string]' $board.Links)); $j.Work = $cfg.work; $j.Dicom = $cfg.dicom
    Start-Work $j { param($j) $script:state = $j.St; $script:cat = $j.Cat; $script:own = $j.Own; $script:fixes = $j.Active; if ($cat) { Show-Names $j } }
}

# ---------------------------------------------------------------- scan
$tiles = @{}
foreach ($t in @('images', 'DICOM images'), @('studies', 'Studies'), @('patients', 'Patients'), @('broken', 'Broken files'), @('zip', 'Archives'), @('ext', 'Without .dcm'), @('dup', 'Duplicates'), @('other', 'Not DICOM')) {
    $b = New-Object Windows.Controls.Button; $b.Style = $win.Resources['Tile']; $b.Tag = $t[0]; $s = New-Object Windows.Controls.StackPanel; foreach ($i in 0..2) { $x = New-Object Windows.Controls.TextBlock; [void]$s.Children.Add($x) }; $s.Children[0].Text = $t[1]; $s.Children[1].FontSize = 22; $s.Children[1].FontWeight = 'SemiBold'; $s.Children[2].FontSize = 12.5; $s.Children[2].SetResourceReference([Windows.Controls.TextBlock]::ForegroundProperty, 'Acc'); $b.Content = $s; [void]$ui.Tiles.Children.Add($b); $tiles[$t[0]] = $s
    $b.Add_Click({ if ('broken', 'zip', 'ext', 'dup', 'other' -contains $this.Tag) { Show-Files $(if ($this.Tag -eq 'dup' -and $twin -and -not $twin.Same.Count) { 'twin' } else { $this.Tag }) } })
}
$ui.ScanHow.SelectedIndex = [int]$cfg.full
function Update-Scan {
    Set-Path $ui.ScanPath $cfg.dicom; $scan = $job -is [Dm.Scanner]; $ui.ScanWhen.Text = if ($scan) { "Reads $(Plural $job.Threads 'file') at the same time" } elseif ($job -is [Dm.LoadJob]) { Get-Need } elseif ($cat) { 'Scanned ' + $cat.Scanned.ToString('yyyy-MM-dd HH:mm') + $(if ($cat.Full) { ', full check' }) } else { 'Not scanned yet' }
    $ui.ScanGo.Content = if ($cat) { 'Scan again' } else { 'Scan' }; $ui.ScanGo.Style = if ($cat -and $cat.Images) { $win.Resources[[Windows.Controls.Button]] } else { $win.Resources['Pri'] }; $ui.ScanGo.IsEnabled = -not $job -and -not $send; $ui.ScanDir.IsEnabled = $ui.ScanGo.IsEnabled; $ui.ScanHowD.Text = if ($ui.ScanHow.SelectedIndex) { 'Also finds bad sectors and compressed images that are cut off. Takes much longer.' } else { 'Finds files that are cut off and damaged tags. A new scan only reads new and changed files.' }
    Set-Vis $ui.Tiles ([bool]$cat); $ui.ScanNext.IsEnabled = [bool]$cat -and $cat.Images -gt 0; $lost = -not $scan -and [Dm.Space]::Lost($cfg.dicom); $ui.ScanMsg.Text = if ($lost) { 'The DICOM folder cannot be reached. Connect the disk or share, or change the folder.' } else { '' }; Set-Ink $ui.ScanMsg $(if ($lost) { 'Err' } else { 'Ink' })
    if ($cat) {
        $v = @{ images = $cat.Images; studies = $cat.Studies; patients = $cat.Patients; broken = $cat.Broken; zip = $cat.Zips; ext = $cat.NoExt; dup = $cat.Dups; other = $cat.Others }
        foreach ($k in $v.Keys) { $tiles[$k].Children[1].Text = N $v[$k]; $b = $tiles[$k].Parent; $go = $v[$k] -gt 0 -and 'images', 'studies', 'patients' -notcontains $k; $b.IsHitTestVisible = $go; $b.Focusable = $go; $b.SetResourceReference([Windows.Controls.Control]::BorderBrushProperty, $(if ($go) { 'Edge' } else { 'Line' })); [Windows.Automation.AutomationProperties]::SetName($b, "$($tiles[$k].Children[0].Text), $(N $v[$k])"); if ('images', 'studies', 'patients' -notcontains $k) { $tiles[$k].Children[2].Text = if ($v[$k]) { 'Show' } else { '' }; $tiles[$k].Children[1].SetResourceReference([Windows.Controls.TextBlock]::ForegroundProperty, $(if ($v[$k] -and $k -eq 'broken') { 'Err' } else { 'Ink' })) } }; $tiles.images.Children[2].Text = Size $cat.Size
    }
}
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
    $cfg.full = [bool]$ui.ScanHow.SelectedIndex; $j = New-Object Dm.Scanner($cfg.dicom, (Get-Home), $cfg.full, $cat); $j.St = $state; $u = Get-Unpacked; if ($u -and -not [Dm.Win]::Inside($u, $cfg.dicom)) { $j.Extra = $u; $j.ForgetExtra = [bool]$ForgetUnpacked }
    Write-AppLog 'info' "Scan started: $($cfg.dicom)"; $script:oldCat = $cat; Start-Work $j { param($j) $script:cat = $j.Result; Clear-Results; $script:scanned = $j; Set-Names; Write-AppLog 'info' ("Scan $(if ($j.Stop) { 'stopped' } else { 'done' }): $(N $cat.Images) images, $(N $cat.Broken) broken, $(N ($j.Done - $j.Reused)) files read in $(Span $j.Seconds)") }
}
$ui.ScanGo.Add_Click({ Start-Scan }); $ui.ScanDir.Add_Click({
        $p = Select-Folder 'Where are the DICOM files?' $cfg.dicom; if (-not $p -or $p -eq $cfg.dicom) { return }; if ($cfg.work -and @(Get-Clash $p @($cfg.work)).Count) { Show-Error "The folder and the work folder $($cfg.work) are inside each other. Choose another one, or change the work folder under Settings."; return }
        $e = Test-Folder $p ($cfg.mode -eq 'open'); if ($e) { Show-Fail 'The folder cannot be used' "$($e.TrimEnd('.')): $p"; return }; Set-Dicom $p
    }); $ui.ScanNext.Add_Click({ Show-Page 'Clinics' }); $ui.ScanHow.Add_SelectionChanged({ Update-Page })

# ---------------------------------------------------------------- clinics
$ui.ClinGrid.ItemsSource = $nameRows; $view = [Windows.Data.CollectionViewSource]::GetDefaultView($nameRows); $view.Filter = $board.Pass
function Show-Names($j) { Edit-Rows $ui.ClinGrid { [void]$board.SetNames($j.Names) }; Edit-Rows $ui.SendGrid { [void]$board.SetClinics($j.Now2) } }
# After a scan. When something is changed while the names are read, they are read once more
function Set-Names { $script:nameV = $board.Version; Start-Work (New-Object Dm.NameJob($cat, (New-Object 'Collections.Generic.Dictionary[string,string]' $board.Links))) { param($j) if ($board.Version -ne $script:nameV) { Set-Names; return }; Show-Names $j; if ($script:oldCat -or $script:overDone) { Start-Need $null } } }
function Set-Clinics { if ($cat) { Edit-Rows $ui.SendGrid { [void]$board.SetClinics($cat.Progress()) } } }
$board.NameChanged = [Action] { $script:edit = $null; Set-Clinics; Save-Config; if ($page -eq 'Clinics') { Update-Page } }
$board.ClinicChanged = [Action] { Save-Config; if ($page -eq 'Send') { Update-Page } }
function Update-Clinics {
    Set-Vis $ui.ClinOne $cfg.one; Set-Vis $ui.ClinMany (-not $cfg.one); $sug = $board.Suggestions; $ui.ClinAccept.IsEnabled = $sug -gt 0; $ui.ClinAccept.Content = if ($sug) { "Accept $(Plural $sug 'suggestion')" } else { 'Accept suggestions' }
    $ui.ClinMsg.Text = if (-not $cat) { Get-Need } elseif ($cfg.one) { '' } else { "$(Plural $nameRows.Count 'name') in $(Plural $clinicRows.Count 'clinic')" }; Set-Vis $ui.ClinSkip (-not $cfg.one); $ui.ClinSkip.IsEnabled = [bool]$cat; $ui.ClinNext.IsEnabled = [bool]$cat; $ui.ClinNext.Content = if ($cfg.one) { 'Continue to Send' } else { 'Continue to Change tags' }; $ui.ClinSplit.IsEnabled = -not $send
}
$ui.ClinQ.Add_TextChanged({ $board.Q = $ui.ClinQ.Text.Trim(); $view.Refresh() }); $ui.ClinOnly.Add_Click({ $board.Only = [bool]$ui.ClinOnly.IsChecked; $view.Refresh() }); $ui.ClinNext.Add_Click({ Show-Page $(if ($cfg.one) { 'Send' } else { 'Change' }) })
$ui.ClinSkip.Add_Click({ if ($send) { Show-Error 'Pause or stop the sending first.'; return }; $cfg.one = $true; Save-Config; $script:edit = $null; Show-Page 'Send' }); $ui.ClinSplit.Add_Click({ $cfg.one = $false; Save-Config; $script:edit = $null; Show-Page 'Clinics' })
$ui.ClinAccept.Add_Click({ $board.Accept(); if ($board.Only) { $view.Refresh() } })
$ui.ClinSame.Add_Click({ $sel = @($ui.ClinGrid.SelectedItems); if (-not $sel.Count) { Show-Error 'Select one or more names first. Hold Ctrl or Shift to select several.'; return }; $script:sel = $sel; $best = ($sel | Sort-Object Files -Descending)[0]; Show-Ask "Same clinic for $(Plural $sel.Count 'name')" @(($sel | Select-Object -First 8 | ForEach-Object Shown) -join "`n") 'Save' { param($t) if (-not $t.Trim()) { return '!Write a name.' }; $board.Join($script:sel, $t.Trim()) } $(if ($best.Clinic) { $best.Clinic } else { $best.Name }) })

# ---------------------------------------------------------------- change tags
$ui.ChRules.ItemsSource = $ruleRows; $ui.ChHow.SelectedIndex = 0; $edit = $null; $ui.ChClinic.IsChecked = $cfg.clinicTag; $lists = @{}
function New-Rule([string]$tag, [string]$how, [string]$value) { $r = New-Object Dm.RuleRow; $r.Tag = $tag; $r.How = $how; $r.Value = $value; $r.Changed = [Action] { $script:edit = $null; Update-Page }; $ruleRows.Add($r); $script:edit = $null; Update-Page }
function Get-NameChanges { $n = [long]0; $board.Changes(($ui.ChClinic.IsChecked -and -not $cfg.one), [ref]$n); $script:nameFiles = $n }
function Get-Rules {
    $l = New-Object 'Collections.Generic.List[Dm.Rule]'; $h = @{ 'Set to' = 'set'; 'Empty' = 'empty'; 'Replace text' = 'replace'; 'Add before' = 'prefix'; 'Add after' = 'suffix'; 'Remove extra spaces' = 'trim' }
    foreach ($r in $ruleRows) {
        $t = [Dm.RuleRow]::TagOf($r.Tag); if (-not $t) { throw "Choose a tag, or write its number, for example 0010,0020." }; if ([Dm.Tags]::Locked($t, [Dm.Tags]::Vr($t)) -and [Dm.Tags]::Vr($t) -ne 'UN') { throw "$($r.Tag) cannot be changed." }
        if ($r.How -eq 'From a list') { $l.Add([Dm.Rule]::MakeMap($t, (Read-Map $r.Value))) } else { if ($r.How -eq 'Replace text' -and -not $r.Find) { throw 'Write the text to replace.' }; $l.Add([Dm.Rule]::Make($t, $h[$r.How], $r.Find, $r.Value)) }
    }; , $l
}
function Read-Map([string]$File) { if (-not (Test-Path -LiteralPath $File)) { throw "The list was not found: $File" }; $d = New-Dict; $n = 0; foreach ($line in [IO.File]::ReadAllLines($File)) { $n++; if (-not $line.Trim()) { continue }; $s = if ($line.Contains(';')) { ';' } elseif ($line.Contains("`t")) { "`t" } else { ',' }; $x = @($line -split [regex]::Escape($s) | ForEach-Object { $_.Trim().Trim('"') }); if ($x.Count -lt 2) { throw "Line $n in the list does not have two columns." }; $d[$x[0]] = $x[1] }; , $d }
function Get-Copies { if ($cfg.copies) { $cfg.copies } else { Sub 'Copies' } }
function Get-EditTarget { if ($ui.ChHow.SelectedIndex -eq 1) { Sub 'Originals' } else { Get-Copies } }
function Update-Change {
    $nc = Get-NameChanges; $n = $script:nameFiles; $over = $ui.ChHow.SelectedIndex -eq 1; $read = $cfg.mode -eq 'read'; $ui.ChClinic.IsEnabled = -not $cfg.one
    $ui.ChClinicD.Text = if ($cfg.one) { 'Clinics are skipped, so the names in the files are kept.' } elseif ($n) { "$(Plural $nc.Count 'name') in about $(Plural $n 'file') get the name of the clinic." } else { 'All files already have the name of their clinic.' }
    Set-Path $ui.ChPath (Get-EditTarget); Set-Vis $ui.ChDir (-not $over -and -not $read); $any = [bool]$cat -and ($nc.Count -or $ruleRows.Count); $ui.ChTest.IsEnabled = $any -and -not $job; $ui.ChTest.Content = if ($edit) { 'Test again' } else { 'Test run' }
    $ui.ChHow.IsEnabled = -not $read; $msg = if ($over) { 'The files are overwritten. The originals are first saved in the folder above.' } else { 'Copies are saved in the folder above. Send uses the copies.' }; $ok = $false
    if ($read) { $msg = 'Read-only does not change files. You can still do a test run.' } elseif ($edit) { $room = Test-Room (Get-EditTarget) $edit.Need; $ok = $edit.Changed -gt 0 -and -not $room.StartsWith('!'); $msg = "$(Plural $edit.Changed 'file') would change" + $(if ($edit.Failed) { ", $(N $edit.Failed) cannot be changed (see the log)" }) + '. ' + $room.TrimStart('!') }
    $ui.ChMsg.Text = $msg; $ui.ChMsg.SetResourceReference([Windows.Controls.TextBlock]::ForegroundProperty, $(if ($edit -and $room -and $room.StartsWith('!')) { 'Err' } else { 'Mut' })); $ui.ChGo.IsEnabled = $ok -and -not $job -and -not $send; $ui.ChGo.Content = if ($over) { 'Overwrite files...' } else { 'Save copies...' }
    $k = $fixes -and $fixes.Any; Set-Vis $ui.ChKept $k; if ($k) { $w = @($(if ($fixes.Rules.Count) { Plural $fixes.Rules.Count 'tag correction' }), $(if ($fixes.Clinic.Count) { Plural $fixes.Clinic.Count 'clinic name' }) | Where-Object { $_ }) -join ' and '; $ui.ChKeptT.Text = "Saved for this DICOM folder: $w. New files that need them are not sent before they have them."; $ui.ChForget.IsEnabled = -not $job -and -not $send }
    if (-not $edit) { $ui.ChGrid.ItemsSource = $null }; $o = Sub 'Originals'; Set-Vis $ui.ChUndo ($cfg.mode -eq 'open' -and [Dm.Space]::There($o) -and -not $job)
}
$ui.ChClinic.Add_Click({ $cfg.clinicTag = [bool]$ui.ChClinic.IsChecked; $script:edit = $null; Save-Config; Update-Page }); $ui.ChAdd.Add_Click({ New-Rule $ctx.Tags[0] 'Set to' '' })
$ui.ChList.Add_Click({ $d = New-Object Microsoft.Win32.OpenFileDialog; $d.Filter = 'Lists (*.csv;*.txt)|*.csv;*.txt'; $d.Title = 'A list with two columns: value now, new value'; if ($d.ShowDialog($win)) { New-Rule ($ctx.Tags | Where-Object { $_ -like '0010,0020*' }) 'From a list' $d.FileName } })
$ui.ChRules.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { param($s, $e) if ($e.OriginalSource.Tag -is [Dm.RuleRow]) { [void]$ruleRows.Remove($e.OriginalSource.Tag); $script:edit = $null; Update-Page } })
$ui.ChDir.Add_Click({ Show-Settings 'Folders' 'Change' })
function Request-Overwrite($combo, [string]$Root = $cfg.dicom) {   # hybrid never changes originals, so it has to be allowed first
    $combo.SelectedIndex = 0; $script:ovCombo = $combo; $script:ovRoot = $Root
    Show-Ask $(if ($Root -eq $cfg.dicom) { "Overwrite files in the DICOM folder?" } else { "Overwrite the originals?" }) @('Hybrid only changes copies. This changes the access to Full access.', "Each original is first saved in $(Sub 'Originals').", 'Do not do this if a PACS server is using the folder.') 'Allow overwriting' { $e = Test-Folder $script:ovRoot $true; if ($e) { return "!$($e.TrimEnd('.')): $script:ovRoot. $(Get-Advice $e)" }; $cfg.mode = 'open'; Save-Config; Write-AppLog 'warn' 'Access changed to Full access'; $script:ovCombo.SelectedIndex = 1; Update-Page }
}
$ui.ChHow.Add_SelectionChanged({ if ($ui.ChHow.SelectedIndex -eq 1 -and $cfg.mode -eq 'hybrid') { Request-Overwrite $ui.ChHow } else { Update-Page } })
$ui.ChForget.Add_Click({ Show-Ask 'Forget the saved corrections?' @('Files that are found later are sent as they are.', 'Copies that have been made are used until the next correction. That one starts from the originals, without these.') 'Forget' { $e = Wait-For ([Dm.Away]::Keep($null, (Get-FixFile))); if ($e) { return "!$e" }; $script:fixes = $null; Write-AppLog 'warn' 'The saved corrections are forgotten'; Update-Page } })
function Get-Again([long]$n) { if ($n) { "$(Plural $n 'image') $(if ($n -eq 1) { 'was' } else { 'were' }) sent before the correction and will be sent again. The PACS may keep its old version, so check some of them there." } }
function Start-Edit([bool]$Dry) {
    if (-not $Dry -and $ui.ChHow.SelectedIndex -eq 1 -and $cfg.mode -ne 'open') { Reset-How; Show-Error 'Overwriting needs Full access. Nothing was changed.'; return }
    try { $r = Get-Rules } catch { Show-Error $_.Exception.Message; return }; $over = $ui.ChHow.SelectedIndex -eq 1; $t = Get-EditTarget; if (-not $Dry) { $e = Test-Target $t; if ($e) { Show-Error $e; return } }
    # The corrections are saved before the first file is touched. If the run is stopped, everything is checked again before anything is sent
    $nc = Get-NameChanges; $f = [Dm.Fixes]::Add($fixes, $r, $nc, $(if ($over) { $t } else { '' }))
    # Copies are always made from the originals with all saved corrections. A file that is overwritten has the earlier ones already, so it gets only the new ones
    if ($over) { $all = $f.Rules.Count -eq $r.Count -and $f.Clinic.Count -eq $nc.Count } else { $all = $true; $r = $f.Rules; $nc = $f.Clinic }
    if (-not $Dry) { $e = Wait-For ([Dm.Away]::Keep($f, (Get-FixFile))); if ($e) { Show-Error "The corrections could not be saved in $($cfg.work). $e"; return }; $script:fixes = $f; $script:again = $state.ResentCount }
    $j = [Dm.Prep]::Edit($cat, $r, $nc, $cfg.dicom, $t, $over, $Dry, $state, ($cfg.mode -eq 'open'), $all)
    if ($Dry) { Start-Work $j { param($j) if ($j.Stop) { return }; $script:edit = $j; $ui.ChGrid.ItemsSource = $j.Sample.ToArray() } }
    else { Write-AppLog 'info' "$($j.Title): $t"; Start-Work $j { param($j) Write-AppLog 'info' "$($j.Title): $(N $j.Changed) changed, $(N $j.Failed) failed, $(Span $j.Seconds)"; $script:edit = $null; Show-Ask $(if ($j.Stop) { 'Stopped' } else { 'Done' }) @("$(Plural $j.Changed 'file') changed and checked." , $(if ($j.Failed) { "$(N $j.Failed) could not be changed and $(if ($j.Failed -eq 1) { 'is' } else { 'are' }) not sent. See the log." }), (Get-Again ($state.ResentCount - $script:again))) 'OK' $null; Complete-Edit $j ($ui.ChHow.SelectedIndex -eq 1) } }
}
function Complete-Edit($j, [bool]$Over) {
    if (-not $j.Stop -and -not $j.Failed -and -not $j.Error) { $fixes.Seen = [Dm.NeedJob]::Stamp($cat); $e = Wait-For ([Dm.Away]::Keep($fixes, (Get-FixFile))); if ($e) { Write-AppLog 'warn' "The corrections could not be saved: $e" }; $script:overDone = $Over }
    if (-not $Over) { Update-Page; return }; Start-Work (New-Object Dm.AgainJob($state, $j.Edited.ToArray())) { param($j) if ($j.Done) { Show-Ask 'Sent before' @(Get-Again $j.Done) 'OK' $null }; Start-Scan }
}
$ui.ChTest.Add_Click({ Start-Edit $true })
$ui.ChGo.Add_Click({ $over = $ui.ChHow.SelectedIndex -eq 1; $what = @(); foreach ($g in ($edit.Sample.ToArray() | Group-Object Name | Select-Object -First 6)) { $x = $g.Group[0]; $what += "$($g.Name): $(if ($x.OldText) { $x.OldText } else { '(empty)' }) -> $(if ($x.NewText) { $x.NewText } else { '(empty)' })" }
        Show-Ask $(if ($over) { "Overwrite $(Plural $edit.Changed 'file')?" } else { "Save $(N $edit.Changed) copies?" }) (@($what) + @($(if ($over) { "The files in $($cfg.dicom) are overwritten. The originals are first saved in $(Get-EditTarget)." } else { "The copies are saved in $(Get-EditTarget). The originals are not touched." }), $(if (-not $over -and $fixes -and $fixes.Any) { 'The copies get all saved corrections, also the earlier ones.' }), $(if (-not $over -and $state.Typed.Count) { "Values that were typed in the tag editor are kept in $(Plural $state.Typed.Count 'image'), also where a correction here changes the same tag." }), (Test-Room (Get-EditTarget) $edit.Need).TrimStart('!'))) $(if ($over) { 'Overwrite' } else { 'Save copies' }) { Start-Edit $false } })
$ui.ChUndo.Add_Click({ Show-Ask 'Put the originals back?' @("Files saved in $(Sub 'Originals') are moved back to $($cfg.dicom). Changes made to them are lost.", $(if ($fixes -and $fixes.Saved) { 'The saved corrections are forgotten too.' })) 'Put back' { if ($cfg.mode -ne 'open') { return '!Needs Full access.' }; $rj = New-Object Dm.RestoreJob((Sub 'Originals'), $cfg.dicom); $rj.MayOverwrite = $cfg.mode -eq 'open'; Start-Work $rj { param($j) Write-AppLog 'info' "Originals put back: $(N $j.Done)"; if ($j.Failed) { Show-Ask 'Some originals were not put back' @("$(Plural $j.Failed 'file') could not be moved. They are still in $(Sub 'Originals'). See the log.") 'OK' $null }; if ($fixes -and $fixes.Saved -and -not (Wait-For ([Dm.Away]::Keep($null, (Get-FixFile))))) { $script:fixes = $null }; Start-Work (New-Object Dm.TidyJob((Sub 'Originals'))) { param($j) [Dm.Space]::Forget(); Start-Scan } } } })
$ui.ChNext.Add_Click({ Show-Page 'Send' })

# ---------------------------------------------------------------- send
$ui.SrvGrid.ItemsSource = $nodeRows; $ui.SendGrid.ItemsSource = $clinicRows; $ui.SrvShare.SelectedIndex = $cfg.share; $ui.SrvAe.Text = $cfg.ae; $ui.SrvRae.Text = $cfg.rae; $ui.SrvTls.IsChecked = $cfg.tls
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
    Update-TroubleLink; Set-Vis $ui.SendOne $cfg.one; $all, $sent, $err = $board.Sum($cfg.one); $left = $all - $sent; if (-not $err) { $script:sendFiles = $false }; $bad = $script:sendFiles; Set-Vis $ui.SendGrid (-not $cfg.one -and -not $bad); Set-Vis $ui.SendBad $bad; if ($bad) { [void](Update-List 'error' $ui.SendPlace); $ui.SendBadT.Text = "$(Plural $err 'image') could not be sent"; Update-Why }
    $ui.SendOne.Text = "All files are in one group and are sent to the AE title above. $(N $sent) of $(N $all) images are sent."; Set-Vis $ui.SendRetry ($err -gt 0); $ui.SendRetry.Content = if ($bad) { 'Hide failed images' } else { "Show $(Plural $err 'failed image')" }
    Set-Vis $ui.SendGo (-not $send -and (-not $cat -or $left -gt 0)); Set-Vis $ui.SendNext ([bool]$cat -and $all -gt 0 -and -not $left -and -not $send); $ui.SendGo.IsEnabled = [bool]$cat -and $left -gt 0 -and -not $send -and -not $job; $ui.SendGo.Content = if ($bad) { 'Send again' } elseif ($left -and $state -and $state.NeedCount -ge $left) { 'Send' } elseif ($left) { "$(if ($sent) { 'Continue, send' } else { 'Send' }) $(Plural $left 'image')" } else { 'Send' }; $ui.SendMsg.Text = if (-not $cat) { Get-Need } elseif ($send -or $bad) { '' } elseif ($all -and -not $left) { 'Everything is sent.' } elseif ($cfg.one -and -not $cfg.rae.Trim()) { 'Which AE title should get the files?' } else { '' }
    $need = if ($state) { $state.NeedCount } else { 0 }; Set-Vis $ui.SendHeld ($need -gt 0); if ($need) { $ui.HeldT.Text = "$(Plural $need 'image') still $(if ($need -eq 1) { 'needs' } else { 'need' }) a correction and $(if ($need -eq 1) { 'is' } else { 'are' }) not sent."; foreach ($k in 'HeldGo', 'HeldAs') { $ui[$k].IsEnabled = -not $send -and -not $job }; if (-not $bad -and $left -gt $need) { $ui.SendGo.Content = "$(if ($sent) { 'Continue, send' } else { 'Send' }) $(Plural ($left - $need) 'image')" } }
    if (-not $send -and $cat -and (Test-PacsMoved)) { $ui.SendMsg.Text = 'The address of the PACS has changed.'; Set-Vis $ui.SendNext $false; Set-Vis $ui.SendGo $true; $ui.SendGo.Content = 'Continue...'; $ui.SendGo.IsEnabled = -not $job }
    if ($state -and $state.Problem -and -not $send) { $ui.SendMsg.Text = 'Sending is stopped. The list of sent or corrected images has a problem.' }
}
function Request-Finish {
    if ($cfg.mode -eq 'read') { Show-Error 'Read-only does not save copies. Change the access to Hybrid first, at the top of the menu.'; return }
    if (Test-Fixes) { Start-Finish (Get-Fixes) $null } else { Show-Left @() }
}
function Get-Fixes { if ($fixes) { $fixes } else { New-Object Dm.Fixes } }
# Lost: only these images, from the originals
function Start-Finish($Set, $Lost) {
    $t = Get-Copies; $e = Test-Target $t; if ($e) { Show-Error $e; return }; $script:again = $state.ResentCount; $script:needAt = $state.NeedCount; $j = if ($Lost) { [Dm.Prep]::Over($Lost, $state, $Set, $cfg.dicom, $t) } else { [Dm.Prep]::Finish($cat, $state, $Set, $cfg.dicom, $t) }
    Start-Work $j { param($j) Write-AppLog 'info' "$($j.Title): $(N $j.Changed) changed, $(N $j.Failed) failed"; $l = @($(if ($j.Stop) { 'Stopped.' }), "$(Plural ([Math]::Max(0, $script:needAt - $state.NeedCount)) 'image') corrected. The copies are saved in $(Get-Copies).", (Get-Again ($state.ResentCount - $script:again))); if ($state.NeedCount) { Show-Left $l } else { Show-Ask 'Done' $l 'OK' $null } }
}
# What still waits, why, and the way on
function Show-Left($Lines) {
    $script:leftLines = $Lines; Start-Work (New-Object Dm.LeftJob($cat, $state)) { param($j) $n = $state.NeedCount; $script:lost = $j.Lost; $k = $j.Lost.Count; $l = @($script:leftLines) + "$(Plural $n 'image') $(if ($n -eq 1) { 'is' } else { 'are' }) still not sent:"; foreach ($x in @($j.Reasons) | Select-Object -First 3) { $l += "$(N $x.Value): $($x.Key)" }
        if ($k) { $l += "$(Plural $k 'image') $(if ($k -eq 1) { 'has' } else { 'have' }) a copy with changes that were never saved. $(if ($k -eq 1) { 'It' } else { 'They' }) can start over from the originals."; Show-Ask $(if ($script:leftLines) { 'Some images still wait' } else { 'The correction has to be made again' }) $l 'Start over from the originals...' { Request-Over } }
        elseif (-not (Test-Fixes)) { Show-Ask 'The correction has to be made again' @('It was stopped before it was ready, and what it should change is not saved.', 'Make it again under Change tags or View and edit tags. If the images are right, choose Send them as they are.') 'OK' $null } else { Show-Ask 'Some images still wait' $l 'OK' $null } }
}
function Request-Over {
    $k = $script:lost.Count; Show-Ask "Start over with $(Plural $k 'image')?" @("$(if ($k -eq 1) { 'A new copy is made from the original' } else { 'New copies are made from the originals' })$(if ($fixes -and $fixes.Any) { ' with the saved corrections' }). The other images are not touched.", 'Changes that were made in the tag editor before are lost for these images and have to be made again.', $(if (-not $fixes -or -not $fixes.Any) { 'There are no saved corrections, so these images are then sent with their original values.' })) 'Start over' { Start-Finish (Get-Fixes) $script:lost }
}
$ui.HeldGo.Add_Click({ Request-Finish })
$ui.HeldAs.Add_Click({ Show-Ask "Send $(Plural $state.NeedCount 'image') as they are?" @('They keep the values they have now, also where you have chosen a correction.', 'Nothing is sent until you press Send.') 'Send them as they are' { Start-Work (New-Object Dm.AsTheyAre($cat, $state)) { param($j) Write-AppLog 'warn' "$(N $j.Done) images may be sent without their correction" } } })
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
function New-CheckLines($checks) {   # what must be fixed comes first, and hundreds of AE titles do not fill the window
    $all = @(@($checks | Where-Object { $_.Level -eq 'bad' }) + @($checks | Where-Object { $_.Level -ne 'bad' })); $more = $all.Count - 30; if ($more -gt 0) { $all = @($all[0..29]) + (New-Object Dm.Check("And $more more", 'Fix these first, then test again', 'warn')) }
    foreach ($c in $all) { $g = New-Object Windows.Controls.DockPanel; $g.Margin = '0,0,0,10'; $i = New-Object Windows.Controls.TextBlock; $i.Width = 26; $i.FontFamily = 'Segoe Fluent Icons, Segoe MDL2 Assets'; $i.FontSize = 15; $i.Text = [string][char]@{ ok = 0xE73E; warn = 0xE7BA; bad = 0xE711 }[$c.Level]; Set-Ink $i @{ ok = 'Good'; warn = 'Warn'; bad = 'Err' }[$c.Level]; [Windows.Automation.AutomationProperties]::SetName($i, @{ ok = 'Ready'; warn = 'Good to know'; bad = 'Must be fixed' }[$c.Level]); [void]$g.Children.Add($i); $s = New-Object Windows.Controls.StackPanel; $a = New-Object Windows.Controls.TextBlock; $a.Text = $c.Text; $b = New-Object Windows.Controls.TextBlock; $b.Text = $c.Detail; $b.Style = $win.Resources['D']; [void]$s.Children.Add($a); [void]$s.Children.Add($b); [void]$g.Children.Add($s); $g }
}
function Start-Check([bool]$Then) {
    Save-Aes; try { $t = Get-Target } catch { Show-Error $_.Exception.Message; return }; $l = if ($cat) { $board.ToSend($cfg.one, $cfg.rae.Trim()) }; if ($Then) {
        if (-not $state -or -not $cat) { return }; if (-not (Confirm-Pacs { if ($ui.SendGo.IsVisible -and $ui.SendGo.IsEnabled) { Start-Check $true } })) { return }
        if ($state.Problem -and $state.Problem -match 'damaged|missing|not complete') {
            Show-Ask 'Sending cannot start yet' @("$($state.Problem.TrimEnd('.')).", 'The program can go on with the part of the list that could be read. What could not be read is lost. All files are checked against the saved corrections again, but values that were typed in the tag editor may be lost.', $(if ($state.Problem -match 'damaged') { 'The damaged file is kept with .damaged at the end of its name.' })) 'Go on without what is lost' { try { $state.Accept() } catch { return "!$($_.Exception.InnerException.Message)" }; Write-AppLog 'warn' 'A damaged list was replaced with the part that could be read'; if ($fixes) { $fixes.Seen = '' }; Start-Work (New-Object Dm.ApplyJob($state, $cat)) { param($j) Set-Clinics; Start-Check $true } }; return
        }
        if ($state.Problem) { Show-Ask 'Sending cannot start' @("$($state.Problem.TrimEnd('.')).", 'The program keeps a list of what has been sent and corrected. Without a list that is whole, wrong images could be sent.', $(if ($state.Problem -match 'disk|space|write') { "Free some space on the disk with $DataDir, then start the program again." } else { 'Do the corrections under Change tags again. The log has the details.' })) 'OK' $null; return }
        if (-not (Test-Checked)) { Start-Need { Start-Check $true }; return }; if (($cat.Dups -or $cat.Clashes) -and -not $twin) { Start-Work (New-Object Dm.SameJob($cat, $false, $null)) { param($j) if (-not $j.Stop) { $script:twin = $j; Start-Check $true } }; return }
    }
    $used = @(if ($l) { $l.Used } else { $cfg.rae.Trim() | Where-Object { $_ } })
    if (-not $used.Count) { Show-Error $(if ($cfg.one) { 'All files are in one group. Fill in the AE title that should get them.' } else { 'Fill in an AE title to send to.' }); return }; $names = $null; if ($Then -and $l) { $names = $l.Names }; $script:preThen = $Then; $script:preMissing = if ($l) { $l.Missing } else { 0 }
    Find-Trial $Then $l
    $pre = New-Object Dm.PreCheck($cfg.dicom, $DataDir, $t, [string[]]$used, $cat, $names, $script:onlyFailed, $(if ($Then -and $l) { $l.Ae }), $(if ($Then -and -not $cfg.one) { Get-NameChanges })); $pre.St = $state
    Start-Work $pre { param($j) if ($j.Stop) { return }; for ($i = 0; $i -lt $nodeRows.Count -and $i -lt $j.NodeState.Count; $i++) { $nodeRows[$i].Status = $j.NodeState[$i] }
        $c = @($j.Checks.ToArray()); if ($script:preMissing) { $c += New-Object Dm.Check('AE titles', "$(Plural $script:preMissing 'clinic') without AE title $(if ($script:preMissing -eq 1) { 'is' } else { 'are' }) left out", 'warn') }
        if ($script:preThen) {
            if ($j.Held -and -not $j.Left) { Show-Ask 'Nothing can be sent yet' @("$(Plural $j.Held 'image') still $(if ($j.Held -eq 1) { 'needs' } else { 'need' }) a correction. Choose Finish corrections.") 'Finish corrections' { Request-Finish }; return }
            if ($j.Held) { $c += New-Object Dm.Check('Corrections', "$(Plural $j.Held 'image') still $(if ($j.Held -eq 1) { 'needs' } else { 'need' }) a correction and $(if ($j.Held -eq 1) { 'is' } else { 'are' }) not sent", 'warn') }
            if ($state.ReplacedCount) { $c += New-Object Dm.Check('Replaced images', "$(Plural $state.ReplacedCount 'image') $(if ($state.ReplacedCount -eq 1) { 'has' } else { 'have' }) another content than when $(if ($state.ReplacedCount -eq 1) { 'it was' } else { 'they were' }) sent, and $(if ($state.ReplacedCount -eq 1) { 'is' } else { 'are' }) sent again", 'warn') }
            if ($state.ResentCount) { $c += New-Object Dm.Check('Corrected after sending', "$(Plural $state.ResentCount 'image') $(if ($state.ResentCount -eq 1) { 'is' } else { 'are' }) sent again. The PACS may keep its old version", 'warn') }
            if ($twin -and $twin.Other.Count) { $c += New-Object Dm.Check('Same ID, different content', "$(Plural $twin.Other.Count 'file') $(if ($twin.Other.Count -eq 1) { 'has' } else { 'have' }) the ID of another image and $(if ($twin.Other.Count -eq 1) { 'is' } else { 'are' }) not sent. See Problem files", 'warn') }
            if (-not $cfg.one -and $board.Suggestions) { $c += New-Object Dm.Check('Clinic suggestions', "$(Plural $board.Suggestions 'suggestion') not accepted. Those names count as their own clinics. See Clinics", 'warn') }
            if ($j.Uncorrected) { $c += New-Object Dm.Check('Clinic names in the files', "$(Plural $j.Uncorrected 'image') $(if ($j.Uncorrected -eq 1) { 'is' } else { 'are' }) sent with the old name. Correct it under Change tags", 'warn') }
            if ($cat.Zips) { $c += New-Object Dm.Check('Archives', "$(Plural $cat.Zips 'archive') not unpacked. Images in them are not sent. See Unpack archives", 'warn') }
            if (-not $cfg.tls) { $c += New-Object Dm.Check('Encryption', 'The images are sent without encryption. That is common inside a clinic network', 'warn') }
        }
        $bad = @($c | Where-Object { $_.Level -eq 'bad' }).Count; $sum = if ($bad) { 'Something must be fixed first.' } else { 'Everything that is needed works.' }
        if ($script:preThen) { $script:sendBytes = $j.LeftBytes; if (-not $bad) { $sum += " $(Plural $j.Left 'image'), $(Size $j.LeftBytes), will be sent." }; Show-Ask 'Check before start' (@($j.Who, $sum) + @(New-CheckLines $c) + @(New-TroubleLink)) 'Start sending' { Start-Sending } -NoOk:([bool]$bad); Show-TrialButton } else { Show-Ask 'Test' (@($sum) + @(New-CheckLines $c) + @(New-TroubleLink)) 'OK' $null } }
}
$ui.SrvTest.Add_Click({ $script:onlyFailed = $false; Start-Check $false }); $ui.SendGo.Add_Click({ $script:sendBytes = 0; $script:onlyFailed = [bool]$script:sendFiles; Start-Check $true }); $onlyFailed = $false; $sendFiles = $false
function Start-Sending {
    if ($send) { return }; if ($helper) { return "!This computer helps $($helper.MainName) now. Choose Leave under Several computers first." }; if (-not $state) { return '!Open the list of files first.' }; $t = Get-Target; $l = $board.ToSend($cfg.one, $cfg.rae.Trim()); if ($l.Images -le $l.Sent) { return '!There is nothing left to send.' }
    $from = $cat.For($l.Names); if ($script:onlyFailed) { $from = [Dm.Many]::Failed($from) }; $n = if ($script:onlyFailed) { $board.Sum($cfg.one)[2] } else { $l.Images - $l.Sent }; $s = New-Sending $t $from $l; Write-AppLog 'info' "Sending started: $(N $n) images to $(($t.Nodes | ForEach-Object Address) -join ', ')"; $script:nodesAt = 0; $script:sendMeter = New-Object Dm.Meter; $script:keptAt = $state.KeptCount; [void]$state.Rep.Begin($s, '', (Get-PacsText)); $script:send = $s; Start-Follow $s; [void]$s.Start(); Update-Bar; Update-Page
}
function Update-Sending {
    $s = $script:send; $day = Get-Day; for ($i = 0; $i -lt $nodeRows.Count -and $i -lt $s.Target.Nodes.Count; $i++) { $n = $s.Target.Nodes[$i]; $r = $nodeRows[$i]; $r.DayBytes = $n.DayBytes; $r.DayOf = $day; $r.Status = if ($n.Down) { "Not answering: $($n.Message)" } else { "$(N $n.Sent) sent" }; $r.Now = if ($n.Down) { 'Tried again every 30 seconds' } else { '{0} images/s, {1} MB/s, {2}' -f (N $n.Rate), (N $n.MbRate), (Plural $n.Open 'connection') } }
    if (++$script:nodesAt % 60 -eq 0) { Save-Nodes }   # the limit per day is right also after a power failure
    if ($page -eq 'Send' -or $script:nodesAt % 10 -eq 0) { Update-Progress }; if ($page -eq 'Send') { Update-Page }
}
function Update-Progress { if ($cat) { $board.Progress($cat.Progress()) } }
function Complete-Sending($s) {
    Update-Progress; foreach ($r in $nodeRows) { $r.Now = '' }; Save-Nodes; $ok = $s.Done - $s.Failed; Write-AppLog $(if ($s.Failed) { 'warn' } else { 'info' }) "Sending $(if ($s.Error) { 'ended with an error' } elseif ($s.Stop) { 'stopped' } else { 'done' }): $(N $ok) sent, $(N $s.Failed) errors, $(Size $s.Bytes) in $(Span $s.Seconds)"
    $kept = if ($state) { $state.KeptCount - $script:keptAt } else { 0 }; $more = @($(if ($s.Held) { "$(Plural $s.Held 'image') still $(if ($s.Held -eq 1) { 'needs' } else { 'need' }) a correction and $(if ($s.Held -eq 1) { 'was' } else { 'were' }) not sent. Choose Finish corrections." }), $(if ($kept) { "$(Plural $kept 'corrected image'): $(if ($s.Unsure) { "the PACS already had them. For $(N $s.Unsure) of them nobody knows if it has the corrected version or the old one. Look at them in the PACS, delete the old ones there" } else { 'the PACS kept its old version, or may have. Delete the old images in the PACS' }), then send again." }))
    if ($s.Error) { Write-AppLog 'error' "Sending: $($s.Error)"; Show-Fail 'Sending stopped' $s.Error } elseif (-not $s.Stop -and -not $s.Done) { Show-Ask 'Nothing was sent' @($(if (-not $s.Held) { 'All chosen images are sent already.' }), $more[0]) 'OK' $null }
    elseif (-not $s.Stop) { Show-Ask 'Sending is done' @("$(Plural $ok 'image') sent and confirmed by the PACS.", $(if ($s.Failed) { "$(Plural $s.Failed 'image') could not be sent. Choose Show failed images to see why." }), $more[0], $more[1]) 'OK' $null; try { [Media.SystemSounds]::Asterisk.Play() } catch { } }; Update-Page; Complete-Report $s
}
$ui.SendRetry.Add_Click({ $script:sendFiles = -not $script:sendFiles; Update-Page })
