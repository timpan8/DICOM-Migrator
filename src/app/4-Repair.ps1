# ---------------------------------------------------------------- repair files: what can be repaired, what cannot, what has been repaired, and images that are not complete
$rp = @{ tab = 0; shown = ''; lists = $null; busy = $false; other = $null; dir = ''; pick = $null; kind = ''; nr = 0; btn = @() }; $ui.RpHow.SelectedIndex = 0
$rpText = @(
    'Damaged files are never sent as they are. Each repaired file is checked before it is saved, and then Send, Sort and Convert use it. The originals are kept.'
    'These files are never sent. Get new copies from the source if you can. Problem files can move them away.'
    'Send, Sort and Convert use the repaired files.'
    'Part of each image is missing and was filled out, so that it can be opened. These images are not sent before you allow it. Image comments says INCOMPLETE IMAGE in each of them.'
)
$rpNone = 'There is nothing to repair.', 'All damaged files can be repaired.', 'No files have been repaired.', 'All repaired images are complete.'
New-FileList 'repair' $ui.RpPlace @(@{ h = 'File'; b = 'File'; w = '1.5*'; s = 'Path' }, @{ h = 'Problem'; b = 'Kind'; b2 = 'Detail'; w = '1.5*'; s = 'Kind' }, @{ h = 'After repair'; b = 'Extra'; two = $true; w = '1.4*'; s = 'Extra' }) @{ Kinds = 'All problems'; Changed = { if (-not $busyUi) { Update-Page } } }
foreach ($i in 0..3) { $b = New-Object Windows.Controls.RadioButton; $b.Style = $win.Resources['Tab']; $b.Tag = $i; $b.GroupName = 'repair'; [void]$ui.RpTabs.Children.Add($b); $rp.btn += $b; $b.Add_Checked({ if ($rp.tab -ne $this.Tag) { $rp.tab = $this.Tag; Show-RepairList; Update-Page } }) }
$rp.btn[0].IsChecked = $true
function Get-RepairCat { if ($rp.other) { $rp.other } else { $cat } }
function Test-RepairOver { $cfg.mode -eq 'open' -and -not $rp.other -and $ui.RpHow.SelectedIndex -eq 1 }
# The folder that repaired files are saved in
function Get-RepairTarget { if ($rp.other) { Sub 'Repaired from other folders' } else { Get-Place 'repaired' } }
function Show-RepairList {
    $l = if ($rp.lists) { $rp.lists[$rp.tab] }; $c = $fileLists.repair.G.Columns; $c[2].Header = if ($rp.tab -ge 2) { 'Status' } else { 'Problem' }; $c[3].Header = @('After repair', 'Why it cannot be repaired', 'What was changed', 'What was changed')[$rp.tab]; $n = if ($l) { $l.Files.Count } else { 0 }; Set-Vis $fileLists.repair.Bar ($n -gt 0); if ($n) { Set-FileList 'repair' $l } else { Set-FileList 'repair' $null $(if ($rp.lists) { if ($rp.tab -eq 0 -and -not $rp.other -and $cat -and $cat.Past) { 'Scan again. The list is from an earlier version, which did not look for damaged tags.' } else { $rpNone[$rp.tab] } } else { '' }) }
    if ($n -and $rp.kind) { $k = $fileLists.repair.K; foreach ($x in $k.Items) { if ($x.Tag -ceq $rp.kind) { $k.SelectedItem = $x } }; $rp.kind = '' }
}
# Looks at the damaged files in the background. That reads them, so it is only done when the page is shown
function Read-Repairs {
    $c = Get-RepairCat; if (-not $c) { if ($rp.shown) { $rp.shown = ''; $rp.lists = $null; Show-RepairList }; return }; if (-not $job -and $state) { $rp.ed = $state.EditedCount }; $new = "$catV $($rp.dir) $($rp.nr) $($cfg.rpend) $($rp.ed)"; if ($rp.shown -ceq $new) { return }
    $rp.shown = $new; $rp.lists = $null; Show-RepairList; $j = New-Object Dm.RepairLists($c, $(if ($rp.other) { $null } else { $state }), $cfg.rpend); $j.Folder = "$(Get-RepairTarget)"; if ($rp.pick) { $j.Only = $rp.pick; $rp.pick = $null }
    Start-Look 'repair' $j { param($j) $rp.lists = $j.Lists; $rp.nameOnly = $j.NameOnly; $rp.asks = $j.Asks; $rp.unread = $j.Unread; if ($j.Only) { $rp.tab = 0 }; $rp.btn[$rp.tab].IsChecked = $true; Show-RepairList; Update-Page }
}
# From other pages: opens the page with these files ticked, or with one kind of files shown
function Show-Repair($Recs) { $rp.pick = New-Object 'Collections.Generic.HashSet[Dm.Rec]' (, [Collections.Generic.IEnumerable[Dm.Rec]]$Recs); $rp.other = $null; $rp.dir = ''; $rp.nr++; $rp.tab = 0; Show-Page 'Repair' }
function Show-RepairKind([string]$Kind) { $rp.kind = @{ meta = 'Missing header'; ext = 'No .dcm in the name' }[$Kind]; $rp.other = $null; $rp.dir = ''; $rp.tab = 0; $rp.btn[0].IsChecked = $true; if ($rp.lists) { Show-RepairList }; Show-Page 'Repair' }
function Update-Repair {
    Set-AnonNote $ui.RpAnon $anonNot $true; Read-Repairs; $c = Get-RepairCat; $all = $rp.lists; $names = 'To repair', 'Cannot be repaired', 'Repaired', 'Not complete'; foreach ($i in 0..3) { $n = if ($all) { $all[$i].Files.Count } else { 0 }; $rp.btn[$i].Content = if ($all) { "$($names[$i]) ($(N $n))" } else { $names[$i] }; Set-Vis $rp.btn[$i] ($i -eq 0 -or $n -gt 0 -or $rp.tab -eq $i) }
    Set-Vis $ui.RpOther ([bool]$rp.other); if ($rp.other) { Set-Path $ui.RpFrom $rp.dir }; $ui.RpBack.IsEnabled = -not $job; $t = $rp.tab; $l = if ($all) { $all[$t] }; $any = $l -and $l.Files.Count -gt 0; $ui.RpD.Text = if ($rp.other -and $t -eq 0) { 'Each repaired file is checked before it is saved. The files in the folder are not touched. Send does not use these files, because the folder is not the DICOM folder.' } else { $rpText[$t] + $(if ($t -eq 0 -and $cat -and $cat.Past) { ' Scan again to find damaged tags too. The list is from an earlier version, which did not look for them.' }) }; Set-Vis $ui.RpD $any
    $read = $cfg.mode -eq 'read'; $over = Test-RepairOver; $n = if ($l) { $l.Ticked } else { 0 }; $to = if ($over) { Get-Place 'originals' } else { Get-RepairTarget }; $room = if ($any -and $t -eq 0 -and $n -and -not $read) { Test-Room $to $l.TickedBytes } else { '' }
    Set-Vis $ui.RpTo ($any -and $t -eq 0 -and -not $read); Set-Vis $ui.RpHow ($cfg.mode -eq 'open' -and -not $rp.other); $ui.RpHow.IsEnabled = -not $job; $ui.RpDir.IsEnabled = -not $job; Set-Vis $ui.RpDir (-not $rp.other); $ui.RpToT.Text = if ($over) { 'The files are changed where they are. The originals are first saved in' } else { 'Repaired files are saved in' }; Set-Path $ui.RpPath $to; $ui.RpRoom.Text = $room.TrimStart('!'); Set-Vis $ui.RpRoom ([bool]$room)
    $what = @("$(if ($over) { 'Overwrite' } else { 'Repair' }) $(Plural $n 'file')$(if ($over) { '...' })", 'Open Problem files', "Take back $(Plural $n 'repair')...", "Allow $(Plural $n 'image') to be sent...")[$t]; if (-not $n) { $what = @('Repair files', $what, 'Take back repairs...', 'Allow images to be sent...')[$t] }
    $ui.RpGo.Content = $what; Set-Vis $ui.RpGo ($any -and -not ($t -eq 1 -and $rp.other)); $free = -not $job -and ($rp.other -or -not $send); $ui.RpGo.IsEnabled = $t -eq 1 -or ($free -and $n -gt 0 -and -not $read -and -not $room.StartsWith('!')); $ui.RpMore.IsEnabled = -not $job; Set-Vis $ui.RpMore ([bool]$c -or -not $job)
    $ui.RpMsg.Text = if (-not $c) { Get-Need } elseif (-not $all) { 'Looking at the damaged files...' } elseif (-not $any) { '' } elseif ($t -eq 1) { Plural $l.Files.Count 'file' } elseif ($read) { 'Read-only does not save files. Change the access at the lower left.' } elseif ($room.StartsWith('!')) { 'Not enough space. Choose another folder.' } elseif (-not $free -and $send) { 'Wait until the sending is done, or stop it first.' } elseif ($t -eq 0 -and $rp.asks.Count -and $n -le $l.CanTickN - $rp.asks.Count) { "$($l.Summary). $(Plural $rp.asks.Count 'file') $(if ($rp.asks.Count -eq 1) { 'is' } else { 'are' }) not ticked, because the patient ID or name would change. Look at After repair first." } elseif ($t -eq 0 -and $rp.nameOnly -and $n -le $l.CanTickN - $rp.nameOnly) { "$($l.Summary). $(if ($rp.other) { "Files that only lack $($cfg.rpend) are not ticked." } else { "Files that only lack $($cfg.rpend) can be sent as they are." })" } else { $l.Summary }
}
$ui.RpHow.Add_SelectionChanged({ Update-Page }); $ui.RpDir.Add_Click({ Show-Settings 'Folders' 'Repair' }); $ui.RpBack.Add_Click({ $rp.other = $null; $rp.dir = ''; $rp.tab = 0; $rp.btn[0].IsChecked = $true; Update-Page })
# The list from a repair is used in the same way as the list from a scan
function Use-Repaired($j) { $script:oldCat = $cat; $script:cat = $j.Result; Clear-Results; Set-Names }
function Start-Repair {
    $l = $rp.lists[0]; $over = Test-RepairOver; if ($ui.RpHow.SelectedIndex -eq 1 -and -not $over -and -not $rp.other) { Reset-How; Show-Error 'Changing originals needs Full access. Nothing was changed.'; return }; $t = if ($over) { Get-Place 'originals' } else { Get-RepairTarget }; $e = Test-Target $t; if ($e) { Show-Error $e; return }
    $j = New-Object Dm.RepairJob((Get-RepairCat), $(if ($rp.other) { $null } else { $state }), $l.Chosen(), $(if ($over) { '' } else { $t }), $over, $(if ($over) { $t } else { '' })); $j.End = $cfg.rpend; $j.Asks = $rp.asks; $j.MayOverwrite = $over; $script:fix = $j; $script:fixBytes = $l.TickedBytes
    $go = {
        $f = $script:fix; $script:fix = $null; Start-Work $f -Bytes $script:fixBytes -Root $(if ($rp.other) { $rp.dir } else { $cfg.dicom }) -Done { param($j)
            Write-AppLog 'info' "Repair: $(N $j.Made) files repaired, $(N $j.Skipped) not repaired, $(N $j.Failed) failed"; if ($j.Result) { Use-Repaired $j } else { $rp.nr++ }; if ($j.Error) { return }
            Show-Ask $(if ($j.Stop) { 'Stopped' } else { 'Done' }) @("$(Plural $j.Made 'file') repaired and checked.$(if ($rp.other -and $j.Made) { " Saved in $(Get-RepairTarget)." })", $(if ($j.Parts) { "$(Plural $j.Parts 'image') $(if ($j.Parts -eq 1) { 'is' } else { 'are' }) not complete$(if ($rp.other) { '. Image comments says INCOMPLETE IMAGE in them.' } else { " and $(if ($j.Parts -eq 1) { 'is' } else { 'are' }) not sent before you allow it. See Not complete." })" }), $(if ($j.Already) { "$(Plural $j.Already 'file') needed no repair." }), $(if ($j.Skipped) { "$(Plural $j.Skipped 'file') could not be repaired, or did not need it. The reasons are in the log." }), $(if ($j.Failed) { "$(N $j.Failed) failed. See the log." })) 'OK' $null }
    }
    if ($over) { Show-Ask "Overwrite $(Plural $l.Ticked 'file')?" @("The ticked files in $($cfg.dicom) are replaced by repaired ones.", "The originals are first saved in $t.") 'Overwrite' $go } else { & $go }
}
$ui.RpGo.Add_Click({
        switch ($rp.tab) {
            0 { Start-Repair } 1 { Show-Files 'broken' }
            2 { $script:fix = New-Object Dm.UndoRepair($cat, $state, $rp.lists[2].Chosen()); Show-Ask "Take back $(Plural $rp.lists[2].Ticked 'repair')?" @('The repaired files are deleted, and the originals come back in the list. Images that were sent already stay in the PACS.') 'Take back' { $f = $script:fix; $script:fix = $null; Start-Work $f { param($j) Write-AppLog 'info' "$($j.Title): $(N $j.Done) files, $(N $j.Failed) failed"; if ($j.Result) { Use-Repaired $j }; if ($j.Failed) { Show-Error "$(Plural $j.Failed 'file') could not be taken back. See the log." } } } }
            3 { Request-Allow $rp.lists[3].Chosen() $true }
        }
    })
function Request-Allow($Recs, [bool]$On) {
    $script:fix = New-Object Dm.AllowJob($cat, $state, $Recs, $On); $go = { $f = $script:fix; $script:fix = $null; Start-Work $f { param($j) Write-AppLog 'warn' "$($j.Title): $(N $j.Done)"; if ($j.Result) { Use-Repaired $j } } }
    if ($On) { Show-Ask "Allow $(Plural $Recs.Count 'image') to be sent?" @('Part of each image is missing. The missing part is black or grey, and someone who looks at it in the PACS may not notice that.', 'Each one has a new image ID and says INCOMPLETE IMAGE in Image comments. A whole copy from the source is always better.') 'Allow' $go } else { & $go }
}
# ---- rare things
$rpMenu = New-Object Windows.Controls.ContextMenu; $rpMenu.PlacementTarget = $ui.RpMore; $rpMenu.Placement = 'Top'
function Set-RepairMenu {
    $rpMenu.Items.Clear(); if ($rp.tab -eq 3 -and $rp.lists -and @($rp.lists[3].Chosen() | Where-Object { $_.Ok }).Count) { Add-FileMenu $rpMenu 'Do not send the ticked images' { Request-Allow $rp.lists[3].Chosen() $false } $null (-not $send); [void]$rpMenu.Items.Add((New-Object Windows.Controls.Separator)) }
    Add-FileMenu $rpMenu 'Repair files in another folder...' { $p = Select-Folder 'Which folder has the files?' $rp.dir; if ($p) { $script:rpTo = $p; Open-RepairFolder } } $null; $t = Get-RepairTarget; if ($t) { Add-FileMenu $rpMenu 'Open the folder with repaired files' { $i = New-Object Diagnostics.ProcessStartInfo 'explorer.exe', "`"$(Get-RepairTarget)`""; [void][Dm.Away]::Start($i) } $null ([Dm.Space]::There($t)) }
    [void]$rpMenu.Items.Add((New-Object Windows.Controls.Separator)); foreach ($e in '.dcm', '.dicom', '.ima') { Add-FileMenu $rpMenu "$(if ($cfg.rpend -eq $e) { [char]0x2713 } else { '    ' }) Names without an ending get $e" { param($r) $cfg.rpend = $r; Save-Config; Update-Page } $e }
}
$ui.RpMore.Add_Click({ Set-RepairMenu; $rpMenu.IsOpen = $true })
function Open-RepairFolder { if ([Dm.Win]::Inside($rpTo, $cfg.dicom) -or $rpTo -eq $cfg.dicom) { $rp.other = $null; $rp.dir = ''; Update-Page; return }; Start-Work (New-Object Dm.FolderJob($rpTo)) -Root $rpTo -Done { param($j) if ($j.Stop) { return }; if (-not $j.Result.Files.Count) { Show-Error "There are no files in $rpTo."; return }; $rp.other = $j.Result; $rp.dir = $rpTo; $rp.tab = 0; $rp.btn[0].IsChecked = $true; $rp.nr++ } }
