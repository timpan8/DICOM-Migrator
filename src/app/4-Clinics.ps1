# ---------------------------------------------------------------- clinics: names that mean the same clinic are linked to one main name. The board in the engine has the rows, this only shows them
$ui.ClinList.ItemsSource = $board.Groups; $ui.ClinGrid.ItemsSource = $board.Shown; $ui.LooseGrid.ItemsSource = $board.Loose; [Dm.Names]::Everything = $cfg.oneName
$clinBusy = $false; $clinTo = $null; $clinRows = @(); $clinFrom = @{ ClinGrid = -1; LooseGrid = -1; SavedGrid = -1 }; $clinMenu = $null; $clinRow = $null; $clueRow = $null; $clueList = @(); $clueMost = 40; $clueJob = $null; $clueV = -1; $clueSay = ''; $splits = $null; $splitSaver = $null; $savedV = ''; $clinSame = ''
function Get-Likeness {
    $r = New-Object Dm.MatchRule; $r.Level = [Math]::Max(0, [Math]::Min(2, [int]$cfg.like)); $r.Rings = [bool]$cfg.likeRings; $r.Short = [bool]$cfg.likeShort; $r.Typos = [bool]$cfg.likeTypos
    foreach ($p in $cfg.servers) { foreach ($x in $p.aes) { $i = "$x".LastIndexOf("`t"); if ($i -gt 0) { [void]$r.Fixed.Add("$x".Substring(0, $i)) } } }; $board.Fix($r, $(if ($fixes) { $fixes.Clinic } else { $null }))
}
# True when a name got another clinic than before
function Set-Board($j) { $board.Eye = $j.Eye; $a = @{ v = $false }; $script:clinBusy = $true; try { Edit-Rows $ui.ClinList { Edit-Rows $ui.ClinGrid { Edit-Rows $ui.LooseGrid { $a.v = $board.SetNames($j.Names) } } } } finally { $script:clinBusy = $false }; $a.v }
function Show-Names($j) { $script:sqlDirty = $true; [void](Set-Board $j); Edit-Rows $ui.SendGrid { [void]$board.SetClinics($j.Now2) } }
# After a scan. When something is changed while the names are read, they are read once more
function Set-Names { $script:nameV = $board.Version; $j = New-Object Dm.NameJob($cat, (New-Object 'Collections.Generic.Dictionary[string,string]' $board.Links)); $j.Rule = Get-Likeness; if ($splits) { [void]$splitSaver.Wait(5000); $splits.Links = $board.Parts(); $j.Splits = $splits }; Start-Work $j { param($j) if ($board.Version -ne $script:nameV) { Set-Names; return }; Show-Names $j; if ($script:oldCat -or $script:overDone) { Start-Need $null } } }
function Set-Clinics { if ($cat) { Edit-Rows $ui.SendGrid { [void]$board.SetClinics($cat.Progress()) } } }
# The names are compared again after a change. The page can be used while that is done
function Update-Names { if (-not $cat -or $job -is [Dm.LoadJob] -or $job -is [Dm.NameJob] -or $job -is [Dm.SplitJob]) { return }; Start-Look 'names' (New-Object Dm.SuggestJob($board, (Get-Likeness))) { param($j) if (-not $cat -or $job -is [Dm.LoadJob] -or $job -is [Dm.NameJob] -or $job -is [Dm.SplitJob]) { return }; if (-not $j.Fits($board)) { Update-Names; return }; if (Set-Board $j) { $script:edit = $null; Set-Clinics }; if ($page -eq 'Clinics') { Update-Page } } }
$board.NameChanged = [Action] { $script:edit = $null; Set-Clinics; Save-Config; Save-Splits; Update-Names; if ($page -eq 'Clinics') { Update-Page } }
$board.ClinicChanged = [Action] { Save-Config; if ($page -eq 'Send') { Update-Page } }
$board.TickChanged = [Action] { if ($page -eq 'Clinics') { Update-ClinTicks } }
# Changes the links without moving the lists
function Edit-Clinics([scriptblock]$Do) { $script:clinBusy = $true; try { Edit-Rows $ui.ClinList { Edit-Rows $ui.ClinGrid { Edit-Rows $ui.LooseGrid $Do } } } finally { $script:clinBusy = $false }; Update-Page }

# ---- one name that stands for several clinics is split by device. The parts and their links are saved with the list of files, not in the settings
function Set-Splits($s) { $script:splits = $s; $script:splitSaver = if ($s) { New-Object Dm.Saver([IO.Path]::Combine((Get-Home), 'split names.txt')) }; $board.SetParts($s) }
function Close-Splits { if ($script:splitSaver) { [void]$script:splitSaver.Wait(5000) }; $script:splits = $null; $script:splitSaver = $null }
function Save-Splits { if (-not $script:splits -or -not $script:splits.By.Count) { return }; $script:splits.Links = $board.Parts(); $script:splitSaver.Put($script:splits.Pack()) }
function Start-Split([string]$Name, [string]$By) {
    if ($send -or $job) { Show-Error 'Wait until the job is done, or stop it first.'; return }; [void]$splitSaver.Wait(5000)
    Start-Work (New-Object Dm.SplitJob($cat, $splits, $board, $Name, $By, (Get-Likeness))) { param($j) if ($j.Stop) { return }; $script:splits = $j.Result; $board.SetParts($j.Result); $board.Forget(); $script:edit = $null; Show-Names $j; $script:clueV = -1; Write-AppLog 'info' "Clinics: a name was $(if ($By) { 'split' } else { 'put together again' })"; if ($script:clueRow) { Close-Clues }; $ui.ClinTab1.IsChecked = $true; $ui.LooseQ.Text = ''; Update-Page }
}
function Request-Split($Row) {
    if ($Row.Part) { $script:splitOf = [Dm.Splits]::Base($Row.Name); Show-Ask 'Put the name together again?' @("All parts of $(if ($script:splitOf) { $script:splitOf } else { 'the empty name' }) become one name, and the links of the parts are removed.", 'No files are changed.') 'Put together' { Start-Split $script:splitOf '' }; return }
    $script:splitOf = $Row.Name; $n = [Dm.Splits]::Stations($cat, $Row.Name); $box = New-Object Windows.Controls.StackPanel; $script:splitPick = @(); $i = 0
    foreach ($o in @('station', "Station name of the device ($(if ($n -eq 1) { '1 station' } else { "$(N $n) stations" }))"), @('serial', 'Serial number of the device'), @('address', 'Address of the clinic'), @('vet', 'Referring vet'), @('folder', 'Folder')) { $b = New-Object Windows.Controls.RadioButton; $b.Content = $o[1]; $b.Tag = $o[0]; $b.Margin = '0,5,0,5'; $b.SetResourceReference([Windows.Controls.Control]::ForegroundProperty, 'Ink'); $b.IsChecked = if ($n -gt 1) { $i -eq 0 } else { $i -eq 1 }; $i++; $script:splitPick += $b; [void]$box.Children.Add($b) }
    Show-Ask "Split $($Row.Shown)" @("Use this when one name stands for several clinics. Each part gets its own row under Not matched, and you link it by itself.", $box, 'The links of the parts belong to this DICOM folder and are not saved for others.', $(if ($board.Links.ContainsKey($Row.Name) -and $board.Links[$Row.Name]) { 'The link of the whole name is not used while it is split.' })) 'Split' { $p = @($script:splitPick | Where-Object { $_.IsChecked })[0]; Start-Split $script:splitOf $p.Tag }
}

# ---- what the page shows
function Get-Loose { [bool]$ui.ClinTab1.IsChecked }
function Update-ClinTicks {
    $n = $board.TickedNames; $at = $board.At; $loose = Get-Loose; $grid = if ($loose) { $board.Loose } else { $board.Shown }; $sel = $board.TickedRows($loose); $sug = @($sel | Where-Object { $_.How -eq 'Suggestion' }).Count
    Set-Vis $ui.ClinAccept ($n -gt 0 -and -not $cfg.one); $ui.ClinAccept.Content = "Link all $(N $n) ticked"; $ui.ClinAccept.ToolTip = 'Links every ticked suggestion for all clinics. It can be undone'
    if ($n -gt 0 -and -not $cfg.one) { $ui.ClinNext.ClearValue([Windows.FrameworkElement]::StyleProperty) } else { $ui.ClinNext.Style = $win.Resources['Pri'] }
    $ui.ClinTick.Text = if ($grid.Count) { "$(N $sel.Count) of $(N $grid.Count) ticked" } else { '' }; $box = if ($loose) { $ui.LooseAll } else { $ui.ClinAll }; $box.IsEnabled = $grid.Count -gt 0; $box.IsChecked = if (-not $sel.Count) { $false } elseif ($sel.Count -eq $grid.Count) { $true } else { $null }
    $k = if ($loose) { $sel.Count } else { $sug }; $ui.ClinLink.IsEnabled = $k -gt 0 -and [bool]$at; $ui.ClinLink.Content = if ($k) { "Link $(Plural $k 'name')" } else { 'Link names' }; $ui.ClinLink.ToolTip = if ($at) { "Link the ticked names to $($at.Name)" }; $ui.ClinMove.IsEnabled = $sel.Count -gt 0
    Set-Vis $ui.ClinStrong ($loose -and $board.StrongCount -gt 0); $ui.ClinStrong.Content = "Link $(N $board.StrongCount) with strong clues"; $ui.ClinTab1.Content = "Not matched ($(N $board.LooseCount))"
    if (-not $cat -or $cfg.one) { return }; $s = $board.Suggestions; $ui.ClinMsg.Text = "$(N $board.LinkedCount) of $(Plural $nameRows.Count 'name') linked$(if ($s) { ", $(N $s) suggested" })"
}
function Update-Clinics {
    $one = [bool]$cfg.one; $has = [bool]$cat; $clue = [bool]$script:clueRow -and -not $one -and $has; $kept = [bool]$ui.ClinSaved.IsChecked -and -not $one -and -not $clue; Set-Vis $ui.ClinOne $one; Set-Vis $ui.ClinTabs (-not $one -and -not $clue); Set-Vis $ui.ClinMany (-not $one -and -not $clue -and -not $kept); Set-Vis $ui.ClinInfo $clue; Set-Vis $ui.ClinBack $clue; Set-Vis $ui.ClinKept $kept; Set-Vis $ui.ClinFoot (-not $clue -and -not $kept); $ui.ClinT.Text = if ($clue) { $script:clueRow.Shown } else { 'Clinics' }
    $ui.ClinMany.IsEnabled = $has; Set-Vis $ui.ClinSkip (-not $one); $ui.ClinSkip.IsEnabled = $has; $ui.ClinNext.IsEnabled = $has; $ui.ClinNext.Content = if ($one) { 'Continue to Send' } else { 'Continue to Change tags' }; $ui.ClinSplit.IsEnabled = -not $send
    foreach ($b in $ui.ClinUndo, $ui.SavedUndo) { Set-Vis $b ($board.Undos -gt 0 -and -not $one); $b.Content = "Undo: $($board.UndoText)" }; if ($one) { $ui.ClinMsg.Text = ''; if (-not $ui.OneName.IsKeyboardFocused) { $ui.OneName.Text = $cfg.oneName } } elseif (-not $has) { $ui.ClinMsg.Text = Get-Need }
    foreach ($i in 0..2) { $ui["Like$i"].IsChecked = $cfg.like -eq $i }; $ui.LikeRings.IsChecked = $cfg.likeRings; $ui.LikeShort.IsChecked = $cfg.likeShort; $ui.LikeTypos.IsChecked = $cfg.likeTypos; if ($kept) { Update-Saved; return }; if ($clue) { return }; if ($one) { Update-ClinTicks; return }
    $b = $script:clinBusy; $script:clinBusy = $true; try { $at = $board.Start(); if (-not [object]::ReferenceEquals($ui.ClinList.SelectedItem, $at)) { $ui.ClinList.SelectedItem = $at } } finally { $script:clinBusy = $b }
    $loose = Get-Loose; Set-Vis $ui.ClinGrid (-not $loose); Set-Vis $ui.LooseGrid $loose; Set-Vis $ui.LooseQ $loose; Set-Vis $ui.ClinD (-not $loose); $ui.ClinHead.Text = "Clinics ($(N $board.GroupCount))"; $ui.ClinName.Text = if ($at -and $loose) { "Link to $($at.Name)" } elseif ($at) { $at.Name } else { '' }; $ui.ClinName.ToolTip = $ui.ClinName.Text; $ui.ClinMore.IsEnabled = [bool]$at
    $ui.ClinSort.Content = @('All', 'To check', 'Linked')[$board.Filter] + ', ' + $(if ($board.ByName) { 'A to Z' } else { 'most files' })
    if ($at) { $r = $at.Suggested; $u = $at.Unsure; $ui.ClinD.Text = if ($u) { "$(Plural $r 'suggestion'), $(N $u) not ticked. Look at $(if ($u -eq 1) { 'it' } else { 'them' }) and tick what belongs here." } elseif ($r) { "$(Plural $r 'suggestion'). Untick what does not belong here." } else { 'All names that are linked to this clinic.' } } else { $ui.ClinD.Text = '' }
    $q = $ui.ClinQ.Text.Trim(); $ui.ClinAdd.IsEnabled = $has -and $q.Length -gt 0; Set-Vis $ui.ClinNone ($has -and $board.Groups.Count -eq 0); $ui.ClinNone.Text = if ($q) { "No clinic matches. Press Add to make $q a clinic." } elseif ($board.Filter -eq 1) { 'Nothing left to check.' } elseif ($board.Filter -eq 2) { 'No linked names yet.' } else { 'No clinics yet.' }
    $empty = if (-not $has) { '' } elseif ($loose) { if (-not $board.Loose.Count) { if ($ui.LooseQ.Text.Trim()) { 'No name matches the search.' } else { 'All names belong to a clinic.' } } } elseif ($at -and -not $board.Shown.Count) { 'No names yet. Add some from Not matched.' }; $ui.ClinEmpty.Text = "$empty"; Set-Vis $ui.ClinEmpty ([bool]$empty)
    Update-ClinTicks; if ($has -and $loose -and $script:clueV -ne $board.Version -and -not $job) { Find-Clues }
}
# First what the list of files says, which is ready at once. Then a few files of each name are read
function Find-Clues { $script:clueV = $board.Version; Start-Look 'stations' (New-Object Dm.StationJob($cat, $board, $false)) { param($j) Set-Clues $j; Start-Look 'stations' (New-Object Dm.StationJob($cat, $board, $true)) { param($j) Set-Clues $j } } }
function Set-Clues($j) { if ($cat) { Edit-Rows $ui.LooseGrid { $board.SetClues($j.Found) }; if ($page -eq 'Clinics') { Update-ClinTicks } } }

# ---- what can be done with names
function Get-ClinTicked { @($board.TickedRows((Get-Loose))) }
function Join-Names($Rows, [string]$To) { $r = @($Rows); if ($r.Count -and $To) { Edit-Clinics { $board.Join([Dm.NameRow[]]$r, $To) }; Write-AppLog 'info' "Clinics: $(Plural $r.Count 'name') linked to $To" } }
function Split-Names($Rows) { $r = @($Rows); if ($r.Count) { Edit-Clinics { [void]$board.Unlink([Dm.NameRow[]]$r) } } }
function Set-MainName([string]$Old, [string]$New) {
    $New = $New.Trim(); if (-not $New -or $New -ceq $Old) { return }; Save-Pacs; $moved = @{}; $lost = @{}
    foreach ($p in $cfg.servers) {   # the AE titles for the other PACS follow the clinic
        if ($p.id -ceq $cfg.target) { continue }; $a = @($p.aes | Where-Object { "$_".StartsWith("$Old`t", [StringComparison]::Ordinal) })[0]; if (-not $a) { continue }
        if (@($p.aes | Where-Object { "$_".StartsWith("$New`t", [StringComparison]::Ordinal) }).Count) { $lost[$p.id] = $a; $p.aes = @($p.aes | Where-Object { $_ -cne $a }) } else { $moved[$p.id] = $true; $p.aes = @($p.aes | ForEach-Object { if ($_ -ceq $a) { $New + $a.Substring($Old.Length) } else { $_ } }) }
    }
    Edit-Clinics { $board.Rename($Old, $New, @{ old = $Old; new = $New; moved = $moved; lost = $lost }) }; Write-AppLog 'info' "Clinics: $Old is now $New"
}
function Undo-Clinics {
    $script:undoTag = $null; Edit-Clinics { $script:undoTag = $board.Undo() }; $t = $script:undoTag; if ($t -isnot [hashtable]) { return }
    foreach ($p in $cfg.servers) { if ($p.id -ceq $cfg.target) { continue }; if ($t.lost[$p.id]) { $p.aes = @($p.aes) + $t.lost[$p.id] } elseif ($t.moved[$p.id]) { $n = $t.new; $o = $t.old; $p.aes = @($p.aes | ForEach-Object { if ("$_".StartsWith("$n`t", [StringComparison]::Ordinal)) { $o + $_.Substring($n.Length) } else { $_ } }) } }; Save-Config
}
function Request-MainName([string]$Old) {
    $script:clinOld = $Old; $script:clinSame = ''; Show-Ask 'Main name' @('This name is used for all its files when you send or sort. The old name stays linked to it.') 'Save' {
        param($t) $t = $t.Trim(); if (-not $t) { return '!Write a name.' }; $g = $board.Find($t); if ($g -and $t -cne $script:clinOld -and $t -cne $script:clinSame) { $script:clinSame = $t; return "!$t is a clinic already. Press Save again to put them together." }; Set-MainName $script:clinOld $t } $Old
}
function Request-ClinicGone([string]$Name) { $script:clinOld = $Name; Show-Ask 'Remove this clinic?' @("$Name is removed, and its names are free again. No files are changed.", 'You can undo it.') 'Remove' { Edit-Clinics { $board.Remove($script:clinOld) } } }

# ---- the list where a clinic is chosen
function Show-ClinPick($Button, $Rows) {
    $script:clinRows = @($Rows); if (-not $script:clinRows.Count) { return }; $ui.ClinPop.PlacementTarget = $Button; $ui.ClinPopT.Text = "Link $(if ($script:clinRows.Count -eq 1) { $script:clinRows[0].Shown } else { Plural $script:clinRows.Count 'name' }) to"; $ui.ClinPopQ.Text = ''; Update-ClinPick; $ui.ClinPop.IsOpen = $true; [void]$ui.ClinPopQ.Focus()
}
function Update-ClinPick {
    $q = $ui.ClinPopQ.Text.Trim(); $r = $script:clinRows; $not = if ($board.At -and -not (Get-Loose) -and -not $script:clueRow) { $board.At.Name } else { '' }; $l = $board.Choices($q, $(if ($r.Count) { $r[0] } else { $null }), $not, 60); $ui.ClinPopList.ItemsSource = $l
    $script:clinNew = if ($q) { $q } elseif ($r.Count) { [Dm.Board]::Best([Dm.NameRow[]]$r) } else { '' }; $ui.ClinPopNewT.Text = "New clinic: $($script:clinNew)"; $g = $board.Find($script:clinNew); Set-Vis $ui.ClinPopNew ([bool]$script:clinNew -and (-not $g -or -not $g.Count -or ($g.Count -eq 1 -and -not $q)))
}
function Set-ClinPick([string]$To) { $ui.ClinPop.IsOpen = $false; $r = $script:clinRows; $script:clinRows = @(); if (-not $To -or -not $r.Count) { return }; Join-Names $r $To; if ($script:clueRow) { Step-Clue 1 $true } }
$ui.ClinPopQ.Add_TextChanged({ Update-ClinPick }); $ui.ClinPopNew.Add_Click({ Set-ClinPick $script:clinNew })
$ui.ClinPopQ.Add_PreviewKeyDown({ if ($_.Key -eq 'Down' -and $ui.ClinPopList.Items.Count) { $_.Handled = $true; $ui.ClinPopList.SelectedIndex = 0; $ui.ClinPopList.UpdateLayout(); [void]$ui.ClinPopList.ItemContainerGenerator.ContainerFromIndex(0).Focus() } elseif ($_.Key -eq 'Return') { $_.Handled = $true; if (-not $ui.ClinPopQ.Text.Trim()) { return }; if ($ui.ClinPopList.Items.Count) { Set-ClinPick $ui.ClinPopList.Items[0].Name } else { Set-ClinPick $script:clinNew } } elseif ($_.Key -eq 'Escape') { $_.Handled = $true; $ui.ClinPop.IsOpen = $false } })
$ui.ClinPopList.Add_PreviewMouseLeftButtonUp({ $x = $_.OriginalSource; if ($x -is [Windows.FrameworkElement] -and $x.DataContext -is [Dm.GroupRow]) { Set-ClinPick $x.DataContext.Name } }); $ui.ClinPopList.Add_KeyDown({ if ($_.Key -eq 'Return' -and $ui.ClinPopList.SelectedItem) { $_.Handled = $true; Set-ClinPick $ui.ClinPopList.SelectedItem.Name } })

# ---- menus. Items: text, what it does, if it can be chosen, if it has a mark
function Show-ClinMenu($On, $Items) {
    $m = New-Object Windows.Controls.ContextMenu; foreach ($k in 'Card', 'Line', 'Ink', 'Hov') { $m.Resources[$k] = $win.Resources[$k] }; $m.Style = $ui.PClinics.Resources['Pop']; $m.FontFamily = $win.FontFamily; $marks = @($Items | Where-Object { $_ -and $_.Count -gt 3 }).Count
    foreach ($i in $Items) { if (-not $i) { continue }; $x = New-Object Windows.Controls.MenuItem; $x.Style = $ui.PClinics.Resources['PopItem']; $t = New-Object Windows.Controls.TextBlock; $t.Text = $(if ($marks) { if ($i[3]) { [string][char]0x2713 + '  ' } else { '      ' } }) + $i[0]; $x.Header = $t; $x.Tag = $i[1]; $x.IsEnabled = [bool]$i[2]; [Windows.Automation.AutomationProperties]::SetName($x, $i[0]); $x.Add_Click({ & $this.Tag }); [void]$m.Items.Add($x) }
    $script:clinMenu = $m; $m.PlacementTarget = $On; if ($On -is [Windows.Controls.Button]) { $m.Placement = 'Bottom' }; $m.IsOpen = $true
}
function Show-NameMenu($Grid, $Row) {
    $loose = Get-Loose; $t = Get-ClinTicked; $r = if (@($t | Where-Object { [object]::ReferenceEquals($_, $Row) }).Count) { $t } else { @($Row) }; $script:clinPicked = @($r); $script:clinRow = $Row; $script:clinGridAt = $Grid; $n = @($r).Count; $at = $board.At; $many = if ($n -eq 1) { 'this name' } else { "$(N $n) names" }; $named = @($r | Where-Object { $_.Name }).Count -eq $n
    $can = if ($loose) { [bool]$at } else { @($r | Where-Object { $_.How -eq 'Suggestion' }).Count -gt 0 }; $off = @($r | Where-Object { [Dm.Board]::CanUnlink($_) }).Count; $items = New-Object Collections.ArrayList
    [void]$items.Add(@("Link $many to $(if ($at) { $at.Name } else { 'this clinic' })", { Join-Names $script:clinPicked $board.At.Name }, $can)); [void]$items.Add(@("Link $many to another clinic...", { Show-ClinPick $script:clinGridAt $script:clinPicked }, $true))
    [void]$items.Add(@($(if ($n -eq 1) { 'Make this name a clinic' } else { "Make $(N $n) clinics, one for each name" }), { $r = $script:clinPicked; Edit-Clinics { $board.Own([Dm.NameRow[]]$r) } }, ($named -and -not ($n -eq 1 -and $Row.Main -and -not $loose))))
    if (-not $loose) { [void]$items.Add(@($(if ($n -eq 1 -and $Row.How -eq 'Suggestion') { 'Not this clinic' } else { "Unlink $many" }), { Split-Names $script:clinPicked }, ($off -gt 0))); [void]$items.Add(@('Make this the main name', { Set-MainName $board.At.Name $script:clinRow.Name }, ($n -eq 1 -and $named -and -not $Row.Main -and -not $Row.Part))) }
    [void]$items.Add(@($(if ($Row.Part) { 'Put the split name together again...' } else { 'Split this name by device...' }), { Request-Split $script:clinRow }, ($n -eq 1 -and -not $job -and -not $send))); [void]$items.Add(@('Look for clues in the files', { Show-Clues $script:clinRow }, $true)); Show-ClinMenu $Grid $items
}
function Show-GroupMenu($On) { $g = $board.At; if (-not $g) { return }; $real = $g.Name -ne '(no clinic)'; Show-ClinMenu $On @(@('Change main name...', { Request-MainName $board.At.Name }, $real), @('Remove this clinic and its links...', { Request-ClinicGone $board.At.Name }, $board.CanRemove($g.Name)), @('Look for clues in the files', { Show-Clues $board.Shown[0] }, ($board.Shown.Count -gt 0))) }
function Set-ClinView([scriptblock]$Do) { $script:clinBusy = $true; try { & $Do } finally { $script:clinBusy = $false }; $sv = Get-Scroll $ui.ClinList; if ($sv) { $sv.ScrollToTop() }; Update-Page }
$ui.ClinSort.Add_Click({ $f = $board.Filter; $a = $board.ByName; Show-ClinMenu $ui.ClinSort @(@('All clinics', { Set-ClinView { $board.Filter = 0 } }, $true, ($f -eq 0)), @('With names to check', { Set-ClinView { $board.Filter = 1 } }, $true, ($f -eq 1)), @('With linked names', { Set-ClinView { $board.Filter = 2 } }, $true, ($f -eq 2)), @('Most files first', { Set-ClinView { $board.ByName = $false } }, $true, (-not $a)), @('A to Z', { Set-ClinView { $board.ByName = $true } }, $true, $a)) })

# ---- the lists
$ui.ClinList.Add_SelectionChanged({ if ($script:clinBusy) { return }; $g = $ui.ClinList.SelectedItem; if ($g -isnot [Dm.GroupRow] -or $g.IsHead) { return }; $script:clinFrom.ClinGrid = -1; $script:clinFrom.LooseGrid = -1; foreach ($c in $ui.ClinGrid.Columns) { $c.SortDirection = $null }; foreach ($c in $ui.LooseGrid.Columns) { $c.SortDirection = $null }
        $script:clinBusy = $true; try { Edit-Rows $ui.ClinList { $board.Show($g) } } finally { $script:clinBusy = $false }; foreach ($k in 'ClinGrid', 'LooseGrid') { $sv = Get-Scroll $ui[$k]; if ($sv) { $sv.ScrollToTop() } }; Update-Page })
$ui.ClinList.Add_PreviewMouseRightButtonUp({ $x = $_.OriginalSource; if ($x -is [Windows.FrameworkElement] -and $x.DataContext -is [Dm.GroupRow] -and -not $x.DataContext.IsHead) { $_.Handled = $true; $ui.ClinList.SelectedItem = $x.DataContext; Show-GroupMenu $ui.ClinList } })
# A clinic that is ticked in the list is also shown, so that nothing is ticked without being seen
$ui.ClinList.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { $g = $_.OriginalSource.DataContext; if ($g -is [Dm.GroupRow] -and -not $g.IsHead -and -not [object]::ReferenceEquals($ui.ClinList.SelectedItem, $g)) { $ui.ClinList.SelectedItem = $g } })
$ui.ClinList.Add_PreviewKeyDown({ $g = $ui.ClinList.SelectedItem; if ($_.Key -eq 'Space' -and $g -is [Dm.GroupRow] -and $g.HasSug) { $_.Handled = $true; $g.Any = -not $g.Any } })
function Test-Shift { [bool]([Windows.Input.Keyboard]::Modifiers -band [Windows.Input.ModifierKeys]::Shift) }
foreach ($g in $ui.ClinGrid, $ui.LooseGrid) {
    $g.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { param($s, $e)
            $b = $e.OriginalSource; $loose = Get-Loose; if ($b.Name -eq 'ClinAll' -or $b.Name -eq 'LooseAll') { $on = @($board.TickedRows($loose)).Count -lt $s.Items.Count; $board.TickRange($loose, 0, $s.Items.Count - 1, $on); return }
            $r = $b.Tag; if ($r -isnot [Dm.NameRow]) { return }
            if ($b -is [Windows.Controls.CheckBox]) { $i = $s.Items.IndexOf($r); $from = $script:clinFrom[$s.Name]; if ((Test-Shift) -and $from -ge 0) { $board.TickRange($loose, $from, $i, [bool]$b.IsChecked) }; $script:clinFrom[$s.Name] = $i; return }
            switch ($b.CommandParameter) { 'info' { Show-Clues $r } 'main' { Set-MainName $board.At.Name $r.Name } 'off' { Split-Names @($r) } 'like' { Join-Names @($r) $r.Like } } })
    $g.Add_PreviewKeyDown({ $s = $this; if ($_.OriginalSource -is [Windows.Controls.TextBox]) { return }; $loose = Get-Loose
            if ($_.Key -eq 'Space' -and $s.SelectedItems.Count) { $_.Handled = $true; $l = @($s.SelectedItems); $on = @($l | Where-Object { -not $(if ($loose) { $_.Pick } else { $_.On }) }).Count -gt 0; $board.TickRows($loose, [Dm.NameRow[]]$l, $on) }
            elseif ($_.Key -eq 'A' -and [Windows.Input.Keyboard]::Modifiers -eq [Windows.Input.ModifierKeys]::Control) { $_.Handled = $true; $board.TickRange($loose, 0, $s.Items.Count - 1, $true) }
            elseif ($_.Key -eq 'Apps' -and $s.SelectedItem) { $_.Handled = $true; Show-NameMenu $s $s.SelectedItem } })
    $g.Add_PreviewMouseRightButtonUp({ $x = $_.OriginalSource; if ($x -is [Windows.FrameworkElement] -and $x.DataContext -is [Dm.NameRow]) { $_.Handled = $true; Show-NameMenu $this $x.DataContext } })
    $g.Add_Sorting({ $_.Handled = $true; $c = $_.Column; $d = $board.Order((Get-Loose), $c.SortMemberPath); foreach ($x in $this.Columns) { $x.SortDirection = $null }; $c.SortDirection = $(if ($d) { 'Descending' } else { 'Ascending' }) })
}

# ---- buttons and fields
function Set-Like { foreach ($i in 0..2) { if ($ui["Like$i"].IsChecked) { $cfg.like = $i } }; $cfg.likeRings = [bool]$ui.LikeRings.IsChecked; $cfg.likeShort = [bool]$ui.LikeShort.IsChecked; $cfg.likeTypos = [bool]$ui.LikeTypos.IsChecked; Save-Config; Update-Names }
foreach ($k in 'Like0', 'Like1', 'Like2', 'LikeRings', 'LikeShort', 'LikeTypos') { $ui[$k].Add_Click({ Set-Like }) }
$ui.ClinQ.Add_TextChanged({ $script:clinBusy = $true; try { $board.Q = $ui.ClinQ.Text } finally { $script:clinBusy = $false }; Update-Page })
function Add-Clinic { $q = $ui.ClinQ.Text.Trim(); if (-not $q -or -not $cat) { return }; if (-not $board.Find($q)) { Edit-Clinics { $board.Add($q) } }; $board.Filter = 0; $ui.ClinQ.Text = ''; $g = $board.Find($q); if ($g) { $ui.ClinTab0.IsChecked = $true; $ui.ClinList.SelectedItem = $g; $ui.ClinList.ScrollIntoView($g); if (-not $board.Shown.Count) { $ui.ClinTab1.IsChecked = $true }; Update-Page } }
$ui.ClinAdd.Add_Click({ Add-Clinic }); $ui.ClinQ.Add_KeyDown({ if ($_.Key -eq 'Return') { $_.Handled = $true; foreach ($g in $board.Groups) { if (-not $g.IsHead) { $ui.ClinList.SelectedItem = $g; return } }; Add-Clinic } elseif ($_.Key -eq 'Escape') { $_.Handled = $true; $ui.ClinQ.Text = '' } })
$ui.LooseQ.Add_TextChanged({ $board.LooseQ = $ui.LooseQ.Text; Update-Page }); $ui.ClinTab0.Add_Click({ Update-Page }); $ui.ClinTab1.Add_Click({ Update-Page }); $ui.ClinMore.Add_Click({ Show-GroupMenu $ui.ClinMore }); $ui.ClinMatch.Add_Click({ Update-Page }); $ui.ClinSaved.Add_Click({ $script:savedV = ''; Update-Page })
$ui.ClinLink.Add_Click({ $t = Get-ClinTicked; if (-not (Get-Loose)) { $t = @($t | Where-Object { $_.How -eq 'Suggestion' }) }; Join-Names $t $board.At.Name }); $ui.ClinMove.Add_Click({ Show-ClinPick $ui.ClinMove (Get-ClinTicked) })
$ui.ClinStrong.Add_Click({ $script:clinN = 0; Edit-Clinics { $script:clinN = $board.LinkStrong() }; Write-AppLog 'info' "Clinics: $(Plural $script:clinN 'name') linked by strong clues" })
$ui.ClinAccept.Add_Click({ $n = $board.TickedNames; if ($n) { Edit-Clinics { $board.Accept() }; Write-AppLog 'info' "Clinics: $(Plural $n 'suggested name') linked" } }); $ui.ClinUndo.Add_Click({ Undo-Clinics }); $ui.SavedUndo.Add_Click({ Undo-Clinics })
$ui.ClinNext.Add_Click({ Show-Page $(if ($cfg.one) { 'Send' } else { 'Change' }) }); $ui.OneName.Add_LostFocus({ $t = $ui.OneName.Text.Trim(); if (-not $t) { $t = 'All files' }; $ui.OneName.Text = $t; if ($cfg.oneName -cne $t) { $cfg.oneName = $t; [Dm.Names]::Everything = $t; Save-Config } })
$ui.ClinSkip.Add_Click({ if ($send) { Show-Error 'Pause or stop the sending first.'; return }; $cfg.one = $true; Save-Config; $script:edit = $null; Show-Page 'Send' }); $ui.ClinSplit.Add_Click({ $cfg.one = $false; Save-Config; $script:edit = $null; Show-Page 'Clinics' })
$win.Add_PreviewKeyDown({ if ($_.Key -eq 'Z' -and [Windows.Input.Keyboard]::Modifiers -eq [Windows.Input.ModifierKeys]::Control -and $page -eq 'Clinics' -and -not $askOn -and -not $clueRow -and $board.Undos -and -not $cfg.one -and [Windows.Input.Keyboard]::FocusedElement -isnot [Windows.Controls.TextBox]) { $_.Handled = $true; Undo-Clinics } })

# ---- the saved names of all archives
function Update-Saved {
    $k = "$($board.Version)|$($ui.SavedQ.Text)|$($board.Undos)"; if ($k -cne $script:savedV) { $script:savedV = $k; $script:clinFrom.SavedGrid = -1; Edit-Rows $ui.SavedGrid { $ui.SavedGrid.ItemsSource = $board.Saved($ui.SavedQ.Text) } }; Update-SavedTicks; $ui.SavedAdd.IsEnabled = $ui.SavedName.Text.Trim().Length -gt 0 -and $ui.SavedTo.Text.Trim().Length -gt 0
}
function Update-SavedTicks {
    $l = $ui.SavedGrid.ItemsSource; $n = 0; $g = 0; foreach ($r in $l) { if ($r.On) { $n++ }; if ($r.First) { $g++ } }; $ui.SavedDel.IsEnabled = $n -gt 0; $ui.SavedDel.Content = if ($n) { "Remove $(Plural $n 'name')" } else { 'Remove names' }; $ui.SavedAll.IsEnabled = $l.Count -gt 0; $ui.SavedAll.IsChecked = if (-not $n) { $false } elseif ($n -eq $l.Count) { $true } else { $null }
    $ui.SavedMsg.Text = if ($l.Count) { "$(N $n) of $(Plural $l.Count 'saved name') ticked, $(Plural $g 'clinic')" } else { '' }; Set-Vis $ui.SavedNone ($l.Count -eq 0); $ui.SavedNone.Text = if ($ui.SavedQ.Text.Trim()) { 'No saved name matches the search.' } else { 'No names are saved yet. Names you link are saved here.' }
}
function Remove-Saved($Rows) { $n = [string[]]@($Rows | ForEach-Object { $_.Name }); if ($n.Count) { Edit-Clinics { $board.Forget($n) }; Write-AppLog 'info' "Clinics: $(Plural $n.Count 'saved name') removed" } }
$ui.SavedQ.Add_TextChanged({ Update-Saved }); foreach ($k in 'SavedName', 'SavedTo') { $ui[$k].Add_TextChanged({ $ui.SavedAdd.IsEnabled = $ui.SavedName.Text.Trim().Length -gt 0 -and $ui.SavedTo.Text.Trim().Length -gt 0 }); $ui[$k].Add_KeyDown({ if ($_.Key -eq 'Return') { $_.Handled = $true; Invoke-Click $ui.SavedAdd } }) }
$ui.SavedAdd.Add_Click({ $n = $ui.SavedName.Text.Trim(); $c = $ui.SavedTo.Text.Trim(); $old = ''; if ($board.Links.TryGetValue($n, [ref]$old) -and $old -and $old -cne $c) { $script:savedN = $n; $script:savedC = $c; Show-Ask 'This name is saved already' @("$n is linked to $old.") "Link it to $c" { Edit-Clinics { $board.Save($script:savedN, $script:savedC) }; $ui.SavedName.Text = '' }; return }; Edit-Clinics { $board.Save($n, $c) }; $ui.SavedName.Text = ''; [void]$ui.SavedName.Focus() })
$ui.SavedDel.Add_Click({ Remove-Saved @($ui.SavedGrid.ItemsSource | Where-Object { $_.On }) })
$ui.SavedGrid.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { param($s, $e) $b = $e.OriginalSource; $l = $s.ItemsSource; if ($b.Name -eq 'SavedAll') { $on = @($l | Where-Object { -not $_.On }).Count -gt 0; foreach ($r in $l) { $r.On = $on }; Update-SavedTicks; return }; $r = $b.Tag; if ($r -isnot [Dm.SavedRow]) { return }
        if ($b -is [Windows.Controls.CheckBox]) { $i = $l.IndexOf($r); $f = $script:clinFrom.SavedGrid; if ((Test-Shift) -and $f -ge 0) { foreach ($k in [Math]::Min($i, $f)..[Math]::Max($i, $f)) { $l[$k].On = $r.On } }; $script:clinFrom.SavedGrid = $i; Update-SavedTicks } else { Remove-Saved @($r) } })
$ui.SavedGrid.Add_PreviewKeyDown({ $l = @($this.SelectedItems); if ($_.Key -eq 'Space' -and $l.Count) { $_.Handled = $true; $on = @($l | Where-Object { -not $_.On }).Count -gt 0; foreach ($r in $l) { $r.On = $on }; Update-SavedTicks } elseif ($_.Key -eq 'A' -and [Windows.Input.Keyboard]::Modifiers -eq [Windows.Input.ModifierKeys]::Control) { $_.Handled = $true; foreach ($r in $this.ItemsSource) { $r.On = $true }; Update-SavedTicks } })

# ---- clues: some of the studies with a name, and what in them points at a clinic
$clueAll = [ordered]@{ Date = @('Study date', 96); Address = @('Clinic address', 180); Station = @('Station name', 110); Device = @('Device', 130); Serial = @('Serial number', 115); Vet = @('Referring vet', 115); Folder = @('Folder', 135); Study = @('Study description', 170); Kind = @('Modality', 80); Department = @('Department', 130); Operator = @('Operator', 130); Performer = @('Performed by', 130) }
function Set-ClueCols {
    $ui.ClueGrid.Columns.Clear(); $x = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'"
    foreach ($k in $clueAll.Keys) {
        if ($cfg.clueCols -notcontains $k) { continue }; $c = New-Object Windows.Controls.DataGridTemplateColumn; $c.Header = $clueAll[$k][0]; $c.SortMemberPath = $k; $c.Width = New-Object Windows.Controls.DataGridLength $clueAll[$k][1]; $hit = 'Address', 'Station', 'Serial', 'Vet', 'Folder' -contains $k
        # A value that points at a clinic is marked, and the tooltip says which one
        $t = if ($hit) { "<DataTemplate $x><Border x:Name='b' CornerRadius='4' Padding='6,2' Margin='-6,0' HorizontalAlignment='Left' Background='{DynamicResource Sel}' ToolTip='{Binding ${k}T, Mode=OneWay}'><TextBlock x:Name='t' Text='{Binding $k, Mode=OneWay}' FontWeight='SemiBold' TextWrapping='NoWrap' TextTrimming='CharacterEllipsis'/></Border><DataTemplate.Triggers><DataTrigger Binding='{Binding ${k}T}' Value='{x:Null}'><Setter TargetName='b' Property='Background' Value='Transparent'/><Setter TargetName='b' Property='ToolTip' Value='{Binding $k, Mode=OneWay}'/><Setter TargetName='t' Property='FontWeight' Value='Normal'/></DataTrigger></DataTemplate.Triggers></DataTemplate>" } else { "<DataTemplate $x><TextBlock Text='{Binding $k, Mode=OneWay}' ToolTip='{Binding $k, Mode=OneWay}' TextWrapping='NoWrap' TextTrimming='CharacterEllipsis'/></DataTemplate>" }
        $c.CellTemplate = [Windows.Markup.XamlReader]::Parse($t); $ui.ClueGrid.Columns.Add($c)
    }
}
Set-ClueCols
$ui.ClueCols.Add_Click({ $p = New-Object Windows.Controls.Primitives.UniformGrid; $p.Columns = 2; $script:colBox = @(foreach ($k in $clueAll.Keys) { $b = New-Object Windows.Controls.CheckBox; $b.Content = $clueAll[$k][0]; $b.Tag = $k; $b.Margin = '0,5,0,5'; $b.IsChecked = $cfg.clueCols -contains $k; [void]$p.Children.Add($b); $b }); Show-Ask 'Columns' @('What to show for each study.', $p) 'Save' { $l = @($script:colBox | Where-Object { $_.IsChecked } | ForEach-Object { $_.Tag }); if (-not $l.Count) { return '!Choose at least one.' }; $cfg.clueCols = $l; Save-Config; Set-ClueCols } })
function Show-Clues($Row) { if (-not $Row -or -not $cat) { return }; $script:clueList = @($(if (Get-Loose) { $board.Loose } else { $board.Shown })); $script:clueMost = 40; Read-Clues $Row }
function Read-Clues($Row) { $script:clueRow = $Row; $script:clueJob = $null; $ui.ClueGrid.ItemsSource = $null; $ui.ClueOnly.IsChecked = $false; Update-Page; Update-Clues; Start-Look 'clue' (New-Object Dm.ClueJob($cat, $Row.Name, $board.Map, $script:clueMost)) { param($j) $script:clueJob = $j; Update-Clues } }
function Update-Clues {
    $j = $script:clueJob; $r = $script:clueRow; if (-not $r) { return }; $i = [Array]::IndexOf([object[]]$script:clueList, $r); $ui.CluePrev.IsEnabled = $i -gt 0; $ui.ClueNext.IsEnabled = $i -ge 0 -and $i -lt $script:clueList.Count - 1; $p = @(if ($j) { $j.Points })
    $own = if ($r.How -ne 'Suggestion') { $r.Clinic } else { '' }; $script:clinTo = if ($p.Count) { $p[0].Clinic } elseif ($r.How -eq 'Suggestion') { $r.Clinic } else { '' }; if ($script:clinTo -ceq $own) { $script:clinTo = '' }; $both = $p.Count -gt 1 -and $p[0].Weight -eq $p[1].Weight
    $ui.ClueT.Text = if (-not $j) { 'Reading some of the images...' } elseif (-not $p.Count) { 'No clue points at a clinic' } elseif ($both) { "The clues point at both $($p[0].Clinic) and $($p[1].Clinic)" } elseif ($p[0].Clinic -ceq $own) { "The clues agree with $own" } else { "Points at $($p[0].Clinic)" }
    $ui.ClueD.Text = if (-not $j) { '' } elseif ($both) { 'The name may stand for several clinics. Then split it by device.' } elseif ($p.Count) { (@($p | Select-Object -First 3 | ForEach-Object { "$($_.Clinic): $($_.Why)" }) -join '. ') + '.' } else { 'Look at the values below, or go on to the next name.' }
    Set-Vis $ui.ClueGo ([bool]$script:clinTo -and [bool]$j -and -not $both); $ui.ClueGo.Content = "Link to $($script:clinTo)"; $ui.ClueGo.ToolTip = $ui.ClueGo.Content; if ($j) { $ui.ClueGrid.ItemsSource = @(if ($ui.ClueOnly.IsChecked) { $j.Rows | Where-Object { $_.Any } } else { $j.Rows }) }; $ui.ClueOnly.IsEnabled = [bool]$p.Count
    $ui.ClueSplit.Content = if ($r.Part) { 'Put together...' } else { 'Split name...' }; $ui.ClueSplit.IsEnabled = -not $job -and -not $send; Set-Vis $ui.ClueStop (-not $j); $ui.ClueMsg.Text = if ($j) { "$(N $j.Rows.Count) of $(Plural $j.Images 'image') read, $(Plural $j.Studies 'study')$(if ($j.Unread) { ". $(N $j.Unread) could not be read" })." } else { '' }; Set-Vis $ui.ClueMore ([bool]$j -and $j.Studies -gt $j.Rows.Count -and $j.Images -gt 10)
}
function Close-Clues { if ($looks['clue']) { $looks['clue'].j.Stop = $true }; $script:clueRow = $null; $script:clueJob = $null; $ui.ClueGrid.ItemsSource = $null; Update-Page }
function Step-Clue([int]$By, [bool]$Done) { $i = [Array]::IndexOf([object[]]$script:clueList, $script:clueRow) + $By; if ($Done) { $script:clueList = @($script:clueList | Where-Object { -not [object]::ReferenceEquals($_, $script:clueRow) }); $i-- }; if ($i -ge 0 -and $i -lt $script:clueList.Count) { $script:clueMost = 40; Read-Clues $script:clueList[$i] } elseif ($Done) { Close-Clues } }
$ui.ClinBack.Add_Click({ Close-Clues }); $ui.ClueNext.Add_Click({ Step-Clue 1 $false }); $ui.CluePrev.Add_Click({ Step-Clue -1 $false }); $ui.ClueOnly.Add_Click({ Update-Clues }); $ui.ClueMore.Add_Click({ $script:clueMost += 40; Read-Clues $script:clueRow }); $ui.ClueStop.Add_Click({ if ($looks['clue']) { $looks['clue'].j.Enough = $true } })
$ui.ClueGo.Add_Click({ if ($script:clinTo -and $script:clueRow) { Join-Names @($script:clueRow) $script:clinTo; Step-Clue 1 $true } }); $ui.ClueTo.Add_Click({ Show-ClinPick $ui.ClueTo @($script:clueRow) }); $ui.ClueSplit.Add_Click({ Request-Split $script:clueRow })
$ui.NavClinics.Add_Click({ if ($script:clueRow) { Close-Clues } })
