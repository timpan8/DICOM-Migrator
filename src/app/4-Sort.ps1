# ---------------------------------------------------------------- sort into folders
# A way to sort is the name, the folder levels and the file name, with a tab between them. Levels are written as Dm.SortPlan reads them
$sortReady = @("Clinic, date and patient`tClinic;Study date;Patient ID`tsop", "Clinic`tClinic`tsop", "Patient`tPatient ID`tsop", "Year, clinic and patient`tYear;Clinic;Patient ID`tsop")
$sortLevels = [ordered]@{ 'Clinic' = 'Clinic'; 'AE title' = 'AE title of the clinic'; 'Study date' = 'Study date'; 'Year' = 'Year'; 'Year and month' = 'Year and month'; 'Patient ID' = 'Patient ID'; 'Patient' = 'Patient name and ID'; 'Owner' = 'Owner'; 'Referring vet' = 'Referring vet'; 'Modality' = 'Modality'; 'Study description' = 'Study description'; 'Series description' = 'Series description'; 'Accession number' = 'Accession number'; 'Station' = 'Station'; 'Study' = 'Study UID'; 'Series' = 'Series UID' }
$sortParts = [ordered]@{ 'Number' = 'Running number'; 'Series number' = 'Series number'; 'Image number' = 'Image number'; 'Image ID' = 'SOP Instance UID' }; foreach ($k in $sortLevels.Keys) { $sortParts[$k] = $sortLevels[$k] }
$sortNames = [ordered]@{
    'sop' = 'SOP Instance UID (always unique)'; 'keep' = 'Keep the name it has'; '_:Number' = 'Running number'; '_:Series number;Image number' = 'Series and image number'; '_:Modality;Series number;Image number' = 'Modality, series and image number'
    '_:Patient ID;Study date;Series number;Image number' = 'Patient ID, date, series and image number'; '_:Study date;Patient ID;Number' = 'Date, patient ID and running number'; '_:Patient;Study date;Number' = 'Patient name, ID, date and running number'
    '_:Accession number;Series number;Image number' = 'Accession, series and image number'; '_:Study date;Modality;Study description;Number' = 'Date, modality, description and running number'
}
$sortParts['Patient'] = 'Name and ID'; $sortSeps = [ordered]@{ '_' = 'Underscore _'; '-' = 'Hyphen -'; ' ' = 'Space'; '.' = 'Dot .' }
$sortOwn = $false; $sortSync = $false; $sortSeen = ''; $sortLook = $null; $sortKey = ''; $sortAt = -1
function Get-Levels { [string[]]@($cfg.levels | Where-Object { $_ -and [Dm.SortPlan]::Good("$_") }) }
function Get-SortName { if ([Dm.SortPlan]::GoodName("$($cfg.sortname)")) { "$($cfg.sortname)" } else { 'sop' } }
function New-SortPlan { $p = New-Object Dm.SortPlan((Get-Levels), (Get-SortName)); $p.Clinic = $board.Map; $p.Ae = if ($cfg.one) { New-Dict } else { $board.Aes }; $p.DefaultAe = "$($cfg.rae)".Trim(); $p.Tidy = $true; $p.FileDate = [bool]$cfg.sortdate; $p.Same = $cfg.sortsame; $p }
function Get-SortTarget { if ($cfg.sorted) { $cfg.sorted } else { Sub 'Sorted' } }
function Set-Say($e, [string]$Text) { [Windows.Automation.AutomationProperties]::SetName($e, $Text) }

# A list to choose from. Values that are not in the table, such as a tag, get a row of their own
function New-SortCombo($Table, [string]$Value, [string]$Say, [string]$None = '') {
    $c = New-Object Windows.Controls.ComboBox; $c.VerticalAlignment = 'Center'; Set-Say $c $Say; $l = [ordered]@{}; foreach ($k in $Table.Keys) { $l[$k] = $Table[$k] }
    if ($Value -and -not $l.Contains($Value)) { $t = [Dm.SortPlan]::Show($Value); $l[$Value] = $t.Substring(0, 1).ToUpperInvariant() + $t.Substring(1) }; $l['?tag'] = 'Another tag...'; $l['?text'] = 'Own text...'; if ($None) { $l[''] = $None }
    foreach ($k in $l.Keys) { $i = New-Object Windows.Controls.ComboBoxItem; $i.Content = $l[$k]; $i.Tag = $k; [void]$c.Items.Add($i); if ($k -ceq $Value) { $c.SelectedItem = $i } }; $c
}
# Gives the chosen value to $Set. A tag or a text is asked for first
function Read-SortCombo($Combo, [scriptblock]$Set) {
    if ($script:sortSync -or -not $Combo.SelectedItem) { return }; $v = "$($Combo.SelectedItem.Tag)"; $script:sortSet = $Set; $script:sortCombo = $Combo
    if ($v -eq '?tag') { Show-SortChoices -Again; Show-TagPick 'Which tag?' 'Choose' { param($n) & $script:sortSet ([Dm.Tags]::Show($n)) } }
    elseif ($v -eq '?text') { Show-SortChoices -Again; Show-Ask 'Own text' @('The same text is used for all files.') 'Choose' { param($t) if (-not "$t".Trim()) { return '!Write a text.' }; & $script:sortSet ([Dm.SortPlan]::Text($t)) } '' }
    else { & $Set $v }
}
# Finds a tag by its name or number. $Act gets the number of the tag
function Show-TagPick([string]$Title, [string]$Ok, [scriptblock]$Act) {
    $script:tagAct = $Act; if (-not $script:tagAll) { $script:tagAll = [string[]]@([Dm.Tags]::Known | Sort-Object | ForEach-Object { '{0} {1}' -f [Dm.Tags]::Show($_), [Dm.Tags]::Name($_) }) }
    $q = New-Object Windows.Controls.TextBox; Set-Say $q 'Name or number of the tag'; $l = New-Object Windows.Controls.ListBox; $l.Height = 220; $l.Margin = '0,8,0,8'; Set-Say $l 'Tags'; foreach ($p in @('Background', 'Card'), @('Foreground', 'Ink'), @('BorderBrush', 'Line')) { $l.SetResourceReference([Windows.Controls.Control]::"$($p[0])Property", $p[1]) }
    $l.ItemsSource = $script:tagAll; $script:tagQ = $q; $script:tagL = $l
    $q.Add_TextChanged({ $t = $script:tagQ.Text.Trim(); $script:tagL.ItemsSource = [string[]]@(if ($t) { foreach ($x in $script:tagAll) { if ($x.IndexOf($t, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $x } } } else { $script:tagAll }); if ($t -and $script:tagL.Items.Count) { $script:tagL.SelectedIndex = 0 }; $ui.AskE.Text = $(if ($t -and -not $script:tagL.Items.Count -and -not [Dm.Tags]::Parse($t)) { 'No tag in the list has that name. Write its number instead.' } else { '' }) })
    $q.Add_KeyDown({ if ($_.Key -eq 'Return') { $_.Handled = $true; Invoke-Click $ui.AskOk } }); $l.Add_MouseDoubleClick({ if ($script:tagL.SelectedItem) { Invoke-Click $ui.AskOk } })
    Show-Ask $Title @('Write a part of the name, or the number of any tag, for example 0008,1040.', $q, $l) $Ok { $n = [Dm.Tags]::Parse($script:tagQ.Text.Trim()); if (-not $n -and $script:tagL.SelectedItem) { $n = [Dm.Tags]::Parse("$($script:tagL.SelectedItem)".Substring(0, 9)) }; if (-not $n -or $n -ge 0x7FE00000) { return '!Choose a tag in the list, or write its number with eight characters.' }; & $script:tagAct $n }; [void]$q.Focus()
}

# ---- the choices
function Set-Sort($Levels, [string]$Name) { $cfg.levels = @($Levels | Where-Object { $_ }); $cfg.sortname = $Name; Save-Config; Show-SortChoices; Update-Page }
function Set-SortLevel([int]$At, [string]$Value) { $l = @(Get-Levels); $l[$At] = $Value; Set-Sort $l (Get-SortName) }
function Move-SortLevel([int]$At, [int]$By) { $l = [Collections.Generic.List[string]](Get-Levels); $v = $l[$At]; $l.RemoveAt($At); if ($By) { $l.Insert($At + $By, $v) }; Set-Sort $l.ToArray() (Get-SortName) }
function New-IconButton([int]$Char, [string]$Say, [bool]$On, $Tag, [scriptblock]$Click) { $b = New-Object Windows.Controls.Button; $b.Style = $win.Resources['Icon']; $b.Content = [string][char]$Char; $b.FontSize = 12; $b.IsEnabled = $On; $b.ToolTip = $Say; $b.Tag = $Tag; $b.VerticalAlignment = 'Center'; [Windows.Controls.DockPanel]::SetDock($b, 'Right'); Set-Say $b "$Say, level $($Tag + 1)"; $b.Add_Click($Click); $b }
function Get-SortNow { "$((Get-Levels) -join ';')`t$(Get-SortName)" }
function Get-NameSplit { $n = Get-SortName; $i = $n.IndexOf(':'); if ($i -lt 0) { @('_', @('Image ID')) } else { @($n.Substring(0, $i), @([Dm.SortPlan]::Split($n.Substring($i + 1)))) } }
function Set-NameParts([string]$Sep, $Parts) { $p = @($Parts | Where-Object { $_ }); if (-not $p.Count) { $p = @('Number') }; $script:sortOwn = $true; Set-Sort (Get-Levels) ($Sep + ':' + ($p -join ';')) }
# Draws the ways to sort, the levels and the file name again when something has been changed
function Show-SortChoices([switch]$Again) {
    $now = Get-SortNow; $name = Get-SortName; if (-not $sortNames.Contains($name)) { $script:sortOwn = $true }; $key = "$now|$($script:sortOwn)|$($cfg.sorts -join '|')|$($cfg.sortdate)$($cfg.sortsame)"; if (-not $Again -and $key -ceq $script:sortSeen) { return }; $script:sortSeen = $key; $script:sortSync = $true
    try {
        $ui.SortDate.SelectedIndex = $cfg.sortdate; $ui.SortSame.SelectedIndex = $cfg.sortsame; $ui.SortProfs.Children.Clear(); $hit = $false
        foreach ($s in $sortReady + @($cfg.sorts)) {
            $f = "$s".Split("`t"); $own = $sortReady -notcontains $s; $on = -not $hit -and "$($f[1])`t$($f[2])" -ceq $now; if ($on) { $hit = $true }
            $b = New-Object Windows.Controls.Button; $b.Content = $f[0]; $b.Tag = "$s"; $b.Margin = $(if ($own) { '0,0,0,8' } else { '0,0,8,8' }); Set-Say $b $f[0]; if ($on) { $b.BorderThickness = 2; $b.SetResourceReference([Windows.Controls.Control]::BorderBrushProperty, 'Acc'); $b.SetResourceReference([Windows.Controls.Control]::ForegroundProperty, 'Acc'); [Windows.Automation.AutomationProperties]::SetItemStatus($b, 'Chosen') }
            $b.Add_Click({ $f = $this.Tag.Split("`t"); $script:sortOwn = $false; Set-Sort ([Dm.SortPlan]::Split($f[1])) $f[2] }); [void]$ui.SortProfs.Children.Add($b)
            if ($own) { $x = New-Object Windows.Controls.Button; $x.Style = $win.Resources['Icon']; $x.Width = 26; $x.FontSize = 10; $x.Content = [string][char]0xE711; $x.Tag = "$s"; $x.ToolTip = 'Remove this profile'; $x.Margin = '0,0,6,8'; Set-Say $x "Remove the profile $($f[0])"; $x.Add_Click({ $script:sortGone = $this.Tag; Show-Ask 'Remove the profile?' @("$($this.Tag.Split("`t")[0]). No files are changed.") 'Remove' { $cfg.sorts = @($cfg.sorts | Where-Object { $_ -cne $script:sortGone }); Save-Config; Show-SortChoices; Update-Page } }); [void]$ui.SortProfs.Children.Add($x) }
        }
        if (-not $hit) { $b = New-Object Windows.Controls.Button; $b.Style = $win.Resources['Link']; $b.Content = 'Save as profile...'; $b.Margin = '0,0,0,8'; $b.Add_Click({ Save-SortProfile }); [void]$ui.SortProfs.Children.Add($b) }
        $ui.SortLv.Children.Clear(); $l = @(Get-Levels)
        for ($i = 0; $i -lt $l.Count; $i++) {
            $d = New-Object Windows.Controls.DockPanel; $d.Margin = '0,0,0,8'; $t = New-Object Windows.Controls.TextBlock; $t.Text = "Level $($i + 1)"; $t.Width = 58; $t.FontSize = 12.5; $t.VerticalAlignment = 'Center'; Set-Ink $t 'Mut'; [void]$d.Children.Add($t)
            [void]$d.Children.Add((New-IconButton 0xE711 'Remove' ($l.Count -gt 1) $i { Move-SortLevel $this.Tag 0 })); [void]$d.Children.Add((New-IconButton 0xE74B 'Move down' ($i -lt $l.Count - 1) $i { Move-SortLevel $this.Tag 1 })); [void]$d.Children.Add((New-IconButton 0xE74A 'Move up' ($i -gt 0) $i { Move-SortLevel $this.Tag -1 }))
            $c = New-SortCombo $sortLevels $l[$i] "Folder level $($i + 1)"; $c.Tag = $i; $c.Margin = '0,0,4,0'; $c.Add_SelectionChanged({ $script:sortAt = $this.Tag; Read-SortCombo $this { param($v) Set-SortLevel $script:sortAt $v } }); [void]$d.Children.Add($c); [void]$ui.SortLv.Children.Add($d)
        }
        $ui.SortName.Items.Clear(); foreach ($k in $sortNames.Keys) { $i = New-Object Windows.Controls.ComboBoxItem; $i.Content = $sortNames[$k]; $i.Tag = $k; [void]$ui.SortName.Items.Add($i); if (-not $script:sortOwn -and $k -ceq $name) { $ui.SortName.SelectedItem = $i } }; $i = New-Object Windows.Controls.ComboBoxItem; $i.Content = 'Build my own'; $i.Tag = '?own'; [void]$ui.SortName.Items.Add($i); if ($script:sortOwn) { $ui.SortName.SelectedItem = $i }
        Set-Vis $ui.SortParts $script:sortOwn; $ui.SortParts.Children.Clear()
        if ($script:sortOwn) {
            $sep, $parts = Get-NameSplit; $parts = @($parts); $n = [Math]::Min([Dm.SortPlan]::MostParts, $parts.Count + 1)
            for ($i = 0; $i -lt $n; $i++) { $v = if ($i -lt $parts.Count) { $parts[$i] } else { '' }; $c = New-SortCombo $sortParts $v "Part $($i + 1) of the file name" $(if ($v) { '(remove)' } else { 'Add a part...' }); $c.Tag = $i; $c.Width = 162; $c.Margin = '0,0,8,8'; $c.Add_SelectionChanged({ $script:sortAt = $this.Tag; Read-SortCombo $this { param($v) $s, $p = Get-NameSplit; $p = @($p); if ($script:sortAt -lt $p.Count) { $p[$script:sortAt] = $v } else { $p += $v }; Set-NameParts $s $p } }); [void]$ui.SortParts.Children.Add($c) }
            $c = New-Object Windows.Controls.ComboBox; $c.Width = 162; $c.Margin = '0,0,8,8'; Set-Say $c 'Sign between the parts'; foreach ($k in $sortSeps.Keys) { $i = New-Object Windows.Controls.ComboBoxItem; $i.Content = "Between: $($sortSeps[$k])"; $i.Tag = $k; [void]$c.Items.Add($i); if ($k -ceq $sep) { $c.SelectedItem = $i } }; $c.Add_SelectionChanged({ if (-not $script:sortSync -and $this.SelectedItem) { $s, $p = Get-NameSplit; Set-NameParts "$($this.SelectedItem.Tag)" $p } }); [void]$ui.SortParts.Children.Add($c)
        }
    } finally { $script:sortSync = $false }
}
function Save-SortProfile {
    Show-Ask 'Save as profile' @('Saves the folder levels and the file name, so that you can choose them again. It is also saved when you export the settings.') 'Save' {
        param($t) $t = "$t".Replace("`t", ' ').Trim(); if (-not $t) { return '!Write a name.' }; if ($t.Length -gt 40) { return '!Write a shorter name.' }; if (@($sortReady + @($cfg.sorts) | Where-Object { "$_".Split("`t")[0] -eq $t }).Count) { return '!There is a profile with that name.' }
        $cfg.sorts = @($cfg.sorts) + "$t`t$(Get-SortNow)"; Save-Config; Show-SortChoices; Update-Page
    } ''
}
$ui.SortHow.SelectedIndex = 0; $ui.SortHow.Add_SelectionChanged({ Update-Page })
$ui.SortDate.Add_SelectionChanged({ if (-not $script:sortSync) { $cfg.sortdate = $ui.SortDate.SelectedIndex; Save-Config; Update-Page } }); $ui.SortSame.Add_SelectionChanged({ if (-not $script:sortSync) { $cfg.sortsame = $ui.SortSame.SelectedIndex; Save-Config; Update-Page } })
$ui.SortAdd.Add_Click({ $l = @(Get-Levels); $n = @('Clinic', 'Study date', 'Patient ID', 'Modality', 'Series description', 'Study description', 'Station', 'Year' | Where-Object { $l -notcontains $_ })[0]; if (-not $n) { $n = 'Series' }; Set-Sort ($l + $n) (Get-SortName) })
$ui.SortName.Add_SelectionChanged({
        if ($script:sortSync -or -not $ui.SortName.SelectedItem) { return }; $v = "$($ui.SortName.SelectedItem.Tag)"
        if ($v -eq '?own') { $s, $p = Get-NameSplit; Set-NameParts $s $p } else { $script:sortOwn = $false; Set-Sort (Get-Levels) $v }
    })
$ui.SortDir.Add_Click({ $p = Select-Folder 'Where should the sorted files be saved?' $ui.SortPath.Tag; if ($p) { Request-Place 'sorted' $p } })

# ---- the page
function Update-Sort {
    Show-SortChoices; $mv = $ui.SortHow.SelectedIndex -eq 1; $open = $cfg.mode -eq 'open'; $to = Get-SortTarget; $busy = $job -is [Dm.SortJob]; $l = @(Get-Levels); $name = Get-SortName; Update-AnonSort $mv
    $ui.SortD.Text = if ($mv) { 'Moves the files to new folders that are named after their tags.' } else { 'Copies the files to new folders that are named after their tags. The originals stay where they are.' }
    Set-Path $ui.SortPath $(if ($to) { $to } else { 'Choose a folder' }); Set-Vis $ui.SortHow ($open -or $mv); $ui.SortScroll.IsEnabled = -not $busy; $ui.SortProfs.IsEnabled = -not $busy
    $ui.SortHowD.Text = if (-not $open) { 'Copied. Moving the originals needs Full access. Change it in the lower left corner.' } elseif ($mv) { 'If the new folder is on another disk, each file is checked there before the original is removed.' } else { 'Corrected copies are used where there are any.' }
    $ui.SortDateD.Text = if ($cfg.sortdate) { 'That is often the day the file was copied, not the day of the study.' } else { '' }; Set-Vis $ui.SortDateD ([bool]$ui.SortDateD.Text)
    $ui.SortSameD.Text = @("The content is compared byte for byte. The others stay where they are and are listed in the log.", 'The second one gets _2 at the end of its name.', 'The work waits for your answer at the first one.')[$cfg.sortsame]
    $plan = if ($l.Count) { New-SortPlan }; $key = if ($cat -and $plan) { "$catV|$($board.Version)|$(Get-SortNow)|$($cfg.sortdate)|$to|$($cat.Images)|$(if ($l -contains 'AE title') { $board.Aes.Values -join ',' })" } else { '' }
    if ($key -cne $script:sortKey -and -not $busy) {
        $script:sortKey = $key; if (-not $key) { $script:sortLook = $null; $ui.SortTree.ItemsSource = $null; if ($looks.sorts) { $looks.sorts.j.Stop = $true; $looks.Remove('sorts') } }
        else { Start-Look 'sorts' (New-Object Dm.SortLook($cat, $plan, $(if ($to) { $to } else { 'Sorted' }), $state, $cfg.dicom)) { param($j) $script:sortLook = $j; $j.Rows[0].Text = [Dm.Many]::Short($j.Rows[0].Text, 34); $ui.SortTree.ItemsSource = $j.Rows; Update-Page } }
    }
    $k = $script:sortLook; $n = if ($k) { $k.Files - $(if ($mv) { 0 } else { $k.Held }) } elseif ($cat) { $cat.Images } else { 0 }
    $ui.SortNone.Text = if (-not $cat) { 'Examples from your own files are shown here after the scan.' } elseif (-not $l.Count) { 'Add a level.' } elseif (-not $k) { 'Making an example...' } elseif ($k.Rows.Count -lt 2) { "There is nothing to show. $($k.Why)".Trim() } else { '' }; Set-Vis $ui.SortNone ([bool]$ui.SortNone.Text)
    $ui.SortN.Text = if (-not $k) { '' } elseif ($k.Folders -ge 0) { "$(if ($k.About) { 'About ' })$(Plural $k.Folders 'folder')" } else { 'A test run counts the folders' }
    $ui.SortEx.Text = if ($k -and $k.Shown) { $k.Shown } else { '' }; $ui.SortEx.ToolTip = $(if ($ui.SortEx.Text) { $ui.SortEx.Text }); Set-Vis $ui.SortEx ([bool]$ui.SortEx.Text)
    $ui.SortNameD.Text = $(if ($script:sortOwn) { 'Signs that Windows does not allow become _. ' }) + 'If a name is already taken, the next file gets _2, then _3. Nothing is overwritten.'
    $a = [Dm.SortPlan]::PrivateDirs($l); $b = [Dm.SortPlan]::Private($name); $ui.SortWho.Text = if ($a -or $b) { "The $(if ($a -and $b) { 'folders and file names' } elseif ($a) { 'folders' } else { 'file names' }) will show the name of the patient or the owner." } else { '' }; Set-Vis $ui.SortWho ($a -or $b)
    $room = if ($cat -and $to -and -not $mv) { Test-Room $to $cat.Size } else { '' }; $full = $room.StartsWith('!'); $ui.SortRoom.Text = $room.TrimStart('!'); Set-Vis $ui.SortRoom ([bool]$room); Set-Ink $ui.SortRoom $(if ($full) { 'Err' } else { 'Mut' })
    $ui.SortGo.Content = if ($cat) { "$(if ($mv) { 'Move' } else { 'Copy' }) $(Plural $n 'file')" } else { if ($mv) { 'Move' } else { 'Copy' } }; $can = [bool]$cat -and $n -gt 0 -and $l.Count -gt 0 -and [bool]$to -and -not $job -and -not $send
    $ui.SortTest.IsEnabled = $can; $ui.SortGo.IsEnabled = $can -and -not $full -and $cfg.mode -ne 'read' -and (-not $mv -or $open)
    $ui.SortMsg.Text = if (-not $cat) { Get-Need } elseif ($busy) { '' } elseif (-not $to) { 'Choose where the sorted files are saved.' } elseif ($cfg.mode -eq 'read') { 'Read-only does not save files. Choose Edit copies only in the lower left corner.' } elseif ($mv -and -not $open) { 'Moving files needs Full access.' } elseif ($full) { 'Not enough space. Choose another folder.' } elseif ($send) { 'Wait until the sending is done.' } elseif ($k -and $k.Held -and -not $mv) { "$(Plural $k.Held 'file') $(if ($k.Held -eq 1) { 'waits' } else { 'wait' }) for a correction and $(if ($k.Held -eq 1) { 'is' } else { 'are' }) skipped." } else { 'A test run shows the result. No files are changed.' }
}
# The engine waits for an answer about files that are the same
function Update-SortAsk {
    $q = $job.Question; if (-not $q -or $script:askOn -or $job.Stop) { return }; $f = $q.Split("`n"); $script:sortAsked = $true
    Show-Ask 'Two files are exactly the same' @($f[0], $f[1], 'What should be done with these two, and with all others that are the same?') 'Keep one of them' { if ($job -is [Dm.SortJob]) { $job.Answer(0) }; $script:sortAsked = $false } -Other 'Keep all' -OtherAct { if ($job -is [Dm.SortJob]) { $job.Answer(1) }; $script:sortAsked = $false }; Set-Vis $ui.AskNo $false; [void]$ui.AskOk.Focus()
}
function Start-Sort([bool]$Dry) {
    $mv = $ui.SortHow.SelectedIndex -eq 1; $script:sortTo = Get-SortTarget; if (-not $Dry) { $e = Test-Target $script:sortTo; if ($e) { Show-Error $e; return } }
    if ((Get-Levels) -contains 'AE title' -and -not $cfg.rae -and -not $board.Aes.Count) { Show-Error 'No clinic has an AE title. Write them on the Send page, or remove that level.'; return }
    $script:fix = [Dm.Prep]::Sort($cat, (New-SortPlan), $script:sortTo, $mv, $state, $cfg.dicom, ($cfg.mode -eq 'open'), $Dry); $go = { $f = $script:fix; $script:fix = $null; $script:sortMv = $ui.SortHow.SelectedIndex -eq 1; Start-Work $f -Bytes $cat.Size -Done { param($j) Complete-Sort $j } }
    if ($mv -and -not $Dry) { Show-Ask "$($ui.SortGo.Content)?" @("From $($cfg.dicom)", "To $($script:sortTo)", 'The files are not left in the old folders. The folder is scanned again afterwards.') 'Move' $go } else { & $go }
}
function Complete-Sort($j) {
    if ($script:sortAsked) { $script:sortAsked = $false; if ($script:askOn) { Close-Ask } }; $mv = $script:sortMv; $did = $j.Done - $j.Failed - $j.Same - $j.Held
    $x = @($(if ($j.Same) { "$(Plural $j.Same 'file') $(if ($j.Same -eq 1) { 'is' } else { 'are' }) the same as another one or already in place, and $(if ($j.Dry) { 'would be' } else { 'were' }) left where $(if ($j.Same -eq 1) { 'it is' } else { 'they are' })." }), $(if ($j.NoValue) { "$(Plural $j.NoValue 'file') $(if ($j.Dry) { 'would go' } else { 'went' }) to a folder for unknown values, because a tag is empty." }), $(if ($j.Renamed) { "$(Plural $j.Renamed 'file') $(if ($j.Dry) { 'would get' } else { 'got' }) a number at the end, because the name was taken." }), $(if ($j.Held) { "$(Plural $j.Held 'file') $(if ($j.Held -eq 1) { 'waits' } else { 'wait' }) for a correction." }), $(if ($j.Failed) { "$(Plural $j.Failed 'file') could not be $(if ($j.Dry) { 'read' } elseif ($mv) { 'moved' } else { 'copied' }). See the log." }))
    Write-AppLog 'info' "Sort into folders, $($j.Title.ToLowerInvariant())$(if ($j.Stop) { ', stopped' }): $(N $did) files, $(N $j.Folders) folders, $(N $j.Same) the same or in place, $(N $j.NoValue) with unknown values, $(N $j.Failed) failed. $($script:sortTo)"
    if ($j.Dry) { Show-Ask $(if ($j.Stop) { 'Test run stopped' } else { 'Test run done' }) (@("$(Plural $did 'file') would be $(if ($mv) { 'moved' } else { 'copied' }) to $(Plural $j.Folders 'folder').$(if (-not $mv) { " Needs $(Size $j.Bytes)." })") + $x + 'Nothing has been written.') 'OK' $null; return }
    Show-Ask $(if ($j.Stop) { 'Stopped' } else { 'Done' }) (@("$(Plural $did 'file') $(if ($mv) { 'moved' } else { 'copied' }) to $(Plural $j.Folders 'folder').") + $x + $(if ($j.Stop) { 'Start again to go on. Files that are ready are not copied twice.' })) 'OK' $null -Other 'Open the folder' -OtherAct { [void][Dm.Away]::Start((New-Object Diagnostics.ProcessStartInfo('explorer.exe', "`"$($script:sortTo)`""))) }; if ($mv) { Start-Scan }
}
$ui.SortTest.Add_Click({ Start-Sort $true }); $ui.SortGo.Add_Click({ if ($ui.SortHow.SelectedIndex -eq 1 -and $cfg.mode -ne 'open') { Reset-How; Show-Error 'Moving files needs Full access. Nothing was moved.'; return }; Start-Sort $false })
foreach ($k in @(@('SortHow', 'Copy or move the files'), @('SortDate', 'Files without a study date'), @('SortSame', 'Files that are exactly the same'), @('SortName', 'File name'), @('SortTree', 'Example of the folders'), @('SortDir', 'Change the folder for sorted files'))) { Set-Say $ui[$k[0]] $k[1] }
