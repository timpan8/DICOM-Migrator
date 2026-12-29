# ---------------------------------------------------------------- settings from a file: on a disk, in a shared folder or at an https address. $cfg.shared says where, -Settings goes first
# It is read in the background at every start. The parts are those of the export. A part that is changed only in the file is used at once,
# one that is changed on both sides is asked about, and one that says where images or files go always needs a yes. Nothing is changed while a job runs
$shared = @{ busy = $false; ready = $false; show = $false; doc = $null; steps = @(); problem = ''; missing = $false; own = ''; used = @{}; memo = $null; pick = @{}; from = -1; saving = $false; tags = $false; sha = '' }
$sharedMemo = [IO.Path]::Combine($DataDir, 'shared.txt')
function Get-SharedSource { if ($SharedArg) { $SharedArg } else { "$($cfg.shared)" } }
function Get-SharedKeys { [Dm.SharedKey[]]@(foreach ($p in $parts.Keys) { foreach ($k in $parts[$p].k) { if ($k -eq 'aelist') { continue }; $v = $cfgNew[$k]; New-Object Dm.SharedKey($p, $k, $(if ($v -is [bool]) { 'bool' } elseif ($v -is [int]) { 'int' } elseif ($v -is [array]) { 'list' } else { 'text' })) } }) }
function Get-SharedMine { [Dm.SharedDoc]::Read((Get-ExportText @($parts.Keys | Where-Object { $_ -ne 'tags' })), (Get-SharedKeys), $false) }
function Get-SharedFirst { $o = @{}; foreach ($k in (Get-SharedKeys)) { $o[$k.Key] = $cfgNew[$k.Key] }; , [Dm.SharedDoc]::Read(($o | ConvertTo-Json -Depth 4), (Get-SharedKeys), $false).Values() }
function Get-SharedMemo { if (-not $shared.memo) { $shared.memo = [Dm.SharedMemo]::Load($sharedMemo) }; $m = $shared.memo; $s = [Dm.Shared]::Sha((Get-SharedSource)); if ($m.Source -cne $s) { $m.Forget(); $m.Source = $s }; $m }
function Save-SharedMemo { try { $shared.memo.Save($sharedMemo) } catch { Write-AppLog 'warn' "What was read from the settings file could not be remembered: $($_.Exception.GetBaseException().Message)" } }
# What is the same now. Kept: the user chose what is here
function Set-SharedMemo([string[]]$Keys, [bool]$Kept, $Mine) { if (-not $Keys) { return }; $m = Get-SharedMemo; $d = $shared.doc; if (-not $Kept -and -not $Mine) { $Mine = Get-SharedMine }; foreach ($k in $Keys) { $f = $d.Fields($k); $m.Set($k, $d.Mark($k, $f), $(if ($Kept) { '' } else { $mine.Mark($k, $f) }), $f, ($cfg.mode -eq 'read')) } }
function Format-Parts([string[]]$Keys) { @($Keys | ForEach-Object { $parts[$_].n }) -join ', ' }

# ---- reading
function Start-Shared {
    $s = Get-SharedSource; foreach ($k in 'ready', 'show', 'missing', 'busy') { $shared[$k] = $false }; $shared.steps = @(); $shared.problem = ''; $shared.doc = $null; if (-not $s) { if ($looks['shared']) { $looks['shared'].j.Stop = $true }; Update-SharedNote; return }
    $shared.busy = $true; Start-Look 'shared' (New-Object Dm.SharedJob($s, (Get-SharedKeys))) { param($j) Complete-Shared $j }; Update-SharedNote; if ($page -eq 'Settings') { Update-Page }
}
function Complete-Shared($j) {
    $shared.busy = $false; $shared.seen = ''; $shared.missing = $j.Missing; $shared.problem = $j.Problem.TrimEnd('.'); if ($j.Doc) { $shared.doc = $j.Doc; $shared.sha = $j.Doc.Sha; $shared.ready = $true; Update-Shared } else { Write-AppLog 'warn' "Settings file $([Dm.Shared]::Show((Get-SharedSource))): $(Get-SharedState)" }
    Update-SharedNote; if ($page -eq 'Settings') { Update-Page }
}
# Called every second while something waits
function Update-Shared {
    if ($askOn -or $waiting -or $closing -or $job -or $send -or ($helper -and $helper.Me.Status -eq 'Working')) { return }
    if ($shared.ready) { $shared.ready = $false; try { Compare-Shared } catch { $shared.problem = "The settings file could not be used. $($_.Exception.GetBaseException().Message)".TrimEnd('.'); Write-AppLog 'error' "$($shared.problem) $($_.ScriptStackTrace)" }; Update-SharedNote; if ($page -eq 'Settings') { Update-Page } }
    elseif ($shared.show) { Show-SharedAsk }
}
function Compare-Shared {
    $d = $shared.doc; $d.LimitMode($cfg.mode); foreach ($n in $d.Notes) { Write-AppLog 'warn' "Settings file: $n" }; $mine = Get-SharedMine; $d.Complete($mine); $m = Get-SharedMemo; $l = @([Dm.SharedDoc]::Plan($d, $mine, $m, (Get-SharedFirst), ($cfg.mode -eq 'read')))
    $same = @($l | Where-Object { $_.What -eq 'same' } | ForEach-Object Part); $take = @($l | Where-Object { $_.What -eq 'take' } | ForEach-Object Part); $shared.steps = @($l | Where-Object { 'yes', 'choose' -contains $_.What }); $shared.show = $shared.steps.Count -gt 0
    if ($take.Count) { Set-SharedParts $take @(); $mine = $null }; Set-SharedMemo ($same + $take) $false $mine; $m.When = [DateTime]::Now.ToString('yyyy-MM-dd HH:mm', $inv); Save-SharedMemo; foreach ($k in $same) { $shared.used[$k] = $true }
    # Changes of tags are only put on their page, once, and never on top of others
    if ($d.Parts.Contains('tags') -and -not $shared.tags -and $cfg.mode -ne 'read' -and -not (Get-PartCount 'tags') -and -not (Test-Fixes)) {
        $shared.tags = $true; foreach ($x in @(Merge-Import (Get-SharedImport) @('tags') $false | Where-Object { $_ })) { Write-AppLog 'warn' $x }; $n = Get-PartCount 'tags'; if ($n) { $script:ruleFrom = "the settings file $([Dm.Shared]::Show((Get-SharedSource)))"; Write-AppLog 'info' "$(Plural $n 'change') of tags from the settings file $(if ($n -eq 1) { 'is' } else { 'are' }) on the page Change tags"; if ($page -eq 'Change') { Update-Page } }
    }
}
function Get-SharedImport { $h = [ordered]@{}; foreach ($k in $shared.doc.Data.Keys) { $h[$k] = $shared.doc.Data[$k] }; ConvertTo-Import ([pscustomobject]$h) }
function Get-AddressOf($p) { $n = @($p.nodes)[0]; if ($n -and "$($n.host)".Trim()) { "$("$($n.host)".Trim().ToLowerInvariant())|$("$($n.port)".Trim())|$("$($p.rae)".Trim())" } else { '' } }
# Puts parts of the file in the settings. File: as in the file, Both: added to what is here. What has been sent stays with its PACS, also when the PACS has another name in the file
function Set-SharedParts([string[]]$File, [string[]]$Both) {
    if (-not $File -and -not $Both) { return }; $keys = @(@($File) + @($Both) | Where-Object { $_ }); Save-Step 'Reading the settings file'; Save-Pacs; $f = Get-SharedImport; $d = $shared.doc; $was = "$($cfg.target)|$($cfg.dicom)|$($cfg.work)"; $dicom = $cfg.dicom; $had = @($cfg.servers); $say = @(); $day = @{}; foreach ($p in $had) { foreach ($n in $p.nodes) { $day["$($p.id) $($n.host) $($n.port)"] = $n } }
    if ($File -contains 'pacs') {
        foreach ($p in $f.servers) { $a = Get-AddressOf $p; if (@($had | Where-Object { $_.name -eq $p.name }).Count) { continue }; $me = @($had | Where-Object { $x = $_; (Get-AddressOf $x) -ceq $a -and -not @($f.servers | Where-Object { $_.name -eq $x.name }).Count })[0]; if ($me) { $me.name = $p.name } }
        $now = (Get-Pacs).name; if (@($f.servers | Where-Object { $_.name -eq $now }).Count) { $f.used = $now }; $say += @(Merge-Import $f @('pacs') $true)
        $ids = @($cfg.servers | ForEach-Object { $_.id }); foreach ($p in $had) { if ($p.at -and $ids -cnotcontains $p.id -and -not @($cfg.known | Where-Object { (Get-Field $_ 'id') -ceq $p.id }).Count) { $cfg.known = @($cfg.known) + @{ id = $p.id; at = $p.at } } }
        # An address that images have been sent to before has its list of sent images already
        foreach ($p in $cfg.servers) { if ($p.at) { continue }; $a = Get-AddressOf $p; $k = @($cfg.known | Where-Object { $a -and (Get-Field $_ 'at') -ceq $a -and $ids -cnotcontains (Get-Field $_ 'id') })[-1]; if ($k) { $id = "$(Get-Field $k 'id')"; if ($cfg.target -ceq $p.id) { $cfg.target = $id; $cfg.pacs = $a }; $p.id = $id; $p.at = $a; $ids += $id } }
        foreach ($p in $cfg.servers) { foreach ($n in $p.nodes) { $x = $day["$($p.id) $($n.host) $($n.port)"]; if ($x) { $n.day = $x.day; $n.used = $x.used } } }; $cfg.nodes = @((Get-Pacs).nodes)
    }
    $rest = @($File | Where-Object { $_ -and 'pacs', 'clinics', 'titles' -notcontains $_ }); if ($rest.Count) { $say += @(Merge-Import $f $rest $true); foreach ($p in $rest) { foreach ($k in $parts[$p].k) { if ($cfgNew[$k] -is [array] -and $d.Data.ContainsKey($k) -and -not $d.Data[$k].Count) { $cfg[$k] = @() } } }; Limit-Config }
    foreach ($x in @($File, $true), @($Both, $false)) {   # with PACS servers in the file the AE titles of the clinics are there
        $k = @($x[0] | Where-Object { 'clinics', 'titles' -contains $_ }); if (-not $k.Count) { continue }; if ($k -contains 'clinics' -and ($d.Data.ContainsKey('servers') -or -not $d.Data.ContainsKey('aes'))) { $f.o | Add-Member -Force NoteProperty aes @($board.Aes.GetEnumerator() | ForEach-Object { @{ c = $_.Key; a = $_.Value } }) }
        $say += @(Merge-Import $f $k $x[1]); if ($x[1] -and $k -contains 'clinics') { foreach ($n in $parts.clinics.k) { if ($cfgNew[$n] -is [array] -and $d.Data.ContainsKey($n) -and -not $d.Data[$n].Count) { $cfg[$n] = @() } } }
    }
    if ($cfg.dicom -ne $dicom) { foreach ($k in 'copies', 'originals', 'sorted', 'unpacked', 'repaired', 'moved', 'pictures') { if ($cfg.ContainsKey($k) -and -not $d.Data.ContainsKey($k)) { $cfg[$k] = '' } } }
    $shared.seen = ''; foreach ($k in $keys) { $shared.used[$k] = $true }; $script:marks = Get-Marks; if ($ui.Guide.Visibility -eq 'Visible' -and $keys -contains 'access' -and $cfg.mode -and $cfg.dicom) { Set-Vis $ui.Guide $false }
    Use-Config ($was -ne "$($cfg.target)|$($cfg.dicom)|$($cfg.work)" -or $keys -contains 'clinics'); Save-Config -Now; Write-AppLog 'info' "Read from the settings file: $(Format-Parts $keys)"; foreach ($x in $say) { if ($x) { Write-AppLog 'warn' $x } }
}
# In Read-only nothing from the file is written on this computer. What is saved is what was here before, with the access, the folders and what has been sent
function Get-LocalText([string]$t) {
    if ($cfg.mode -ne 'read' -or -not $shared.used.Count) { $shared.own = ''; return $t }; if (-not $shared.own) { $shared.own = if ($savedText) { $savedText } else { '{}' } }; $o = $t | ConvertFrom-Json; $own = $shared.own | ConvertFrom-Json; $u = $shared.used
    $keys = @(foreach ($k in $u.Keys) { if ($k -ne 'access' -and $parts.Contains($k)) { $parts[$k].k } }) + @(if ($u.pacs) { @('servers', 'target', 'pacs', 'nodes') + $pacsKeys }) + @(if ($u.clinics) { 'links', 'off', 'aelist' }) + @(if ($u.clinics -or $u.pacs) { 'aes', 'aelist' })
    foreach ($k in ($keys | Select-Object -Unique)) { $p = $own.PSObject.Properties[$k]; $o.PSObject.Properties.Remove($k); if ($p) { $o | Add-Member NoteProperty $k $p.Value } }
    if ($u.clinics -and -not $u.pacs) { foreach ($p in $o.servers) { $x = @($own.servers | Where-Object { $_ -and $_.id -ceq $p.id })[0]; $p.aes = @(if ($x) { $x.aes }) } }; $o | ConvertTo-Json -Depth 8
}

# ---- questions
# Where images go is never cut
function New-DiffList($Diffs, [int]$Most) {
    $g = New-Object Windows.Controls.Grid; $g.Margin = '0,4,0,10'; foreach ($w in 1.25, 1, 1) { $c = New-Object Windows.Controls.ColumnDefinition; $c.Width = New-Object Windows.GridLength $w, 'Star'; $g.ColumnDefinitions.Add($c) }; $put = { param($text, $r, $c, $style) $t = New-Object Windows.Controls.TextBlock; $t.Text = $text; $t.TextWrapping = 'Wrap'; $t.Margin = '0,3,12,3'; if ($style) { $t.Style = $win.Resources[$style] }; [Windows.Controls.Grid]::SetRow($t, $r); [Windows.Controls.Grid]::SetColumn($t, $c); [void]$g.Children.Add($t) }
    $l = @($Diffs | Select-Object -First $Most); foreach ($i in 0..($l.Count + 1)) { $r = New-Object Windows.Controls.RowDefinition; $r.Height = 'Auto'; $g.RowDefinitions.Add($r) }; & $put 'Here now' 0 1 'D'; & $put 'In the file' 0 2 'D'; $i = 1
    foreach ($x in $l) { $v = @(foreach ($s in $x.Mine, $x.Theirs) { if (-not $s) { '-' } elseif ($s.Length -gt 90 -and -not $x.Ask) { $s.Substring(0, 90) + '...' } else { $s } }); & $put $(if ($x.Label.Length -gt 90 -and -not $x.Ask) { $x.Label.Substring(0, 90) + '...' } else { $x.Label }) $i 0 ''; & $put $v[0] $i 1 ''; & $put $v[1] $i 2 ''; $i++ }
    $n = @($Diffs).Count - $l.Count; if ($n -gt 0) { & $put "and $(Plural $n 'more difference')" $i 0 'D' }; $g
}
# Everything that differs, uncut, with addresses and AE titles first. A long list scrolls, and only the rows that are seen are made
function New-YesList($Step, [int]$Height) {
    $s = New-Object Windows.Controls.StackPanel; $s.Margin = '0,6,0,8'; $t = New-Object Windows.Controls.TextBlock; $t.Text = "$($parts[$Step.Part].n): $(Plural $Step.Diffs.Count 'change')"; $t.FontWeight = 'SemiBold'; [void]$s.Children.Add($t)
    $cols = '<Grid.ColumnDefinitions><ColumnDefinition Width="1.25*"/><ColumnDefinition/><ColumnDefinition/></Grid.ColumnDefinitions>'; $cell = { param($i, $b) "<TextBlock Grid.Column=`"$i`" Text=`"$b`" TextWrapping=`"Wrap`" Margin=`"0,3,12,3`"/>" }
    $g = [Windows.Markup.XamlReader]::Parse("<StackPanel xmlns=`"http://schemas.microsoft.com/winfx/2006/xaml/presentation`"><Grid Margin=`"0,4,0,0`">$cols$(& $cell 1 'Here now')$(& $cell 2 'In the file')</Grid><ItemsControl MaxHeight=`"$Height`" Focusable=`"False`" VirtualizingPanel.IsVirtualizing=`"True`" VirtualizingPanel.VirtualizationMode=`"Recycling`" VirtualizingPanel.ScrollUnit=`"Pixel`"><ItemsControl.Template><ControlTemplate TargetType=`"ItemsControl`"><ScrollViewer CanContentScroll=`"True`" VerticalScrollBarVisibility=`"Auto`" HorizontalScrollBarVisibility=`"Disabled`"><ItemsPresenter/></ScrollViewer></ControlTemplate></ItemsControl.Template><ItemsControl.ItemsPanel><ItemsPanelTemplate><VirtualizingStackPanel/></ItemsPanelTemplate></ItemsControl.ItemsPanel><ItemsControl.ItemTemplate><DataTemplate><Grid>$cols$(& $cell 0 '{Binding Label, Mode=OneTime}')$(& $cell 1 '{Binding MineText, Mode=OneTime}')$(& $cell 2 '{Binding TheirsText, Mode=OneTime}')</Grid></DataTemplate></ItemsControl.ItemTemplate></ItemsControl></StackPanel>")
    foreach ($x in $g.Children[0].Children) { $x.Style = $win.Resources['D'] }; $g.Children[1].Tag = $g.Children[0]; $g.Children[0].HorizontalAlignment = 'Left'; $g.Children[1].AddHandler([Windows.Controls.ScrollViewer]::ScrollChangedEvent, [Windows.Controls.ScrollChangedEventHandler] { param($o, $e) if ($e.ViewportWidth -gt 0 -and $o.Tag.Width -ne $e.ViewportWidth) { $o.Tag.Width = $e.ViewportWidth } }); $g.Children[1].ItemsSource = $Step.Diffs; [Windows.Automation.AutomationProperties]::SetName($g.Children[1], $t.Text); [void]$s.Children.Add($g); $s
}
function Show-SharedAsk { $shared.show = $false; $shared.pick = @{}; $shared.all = $shared.steps; $c = @($shared.steps | Where-Object { $_.What -eq 'choose' }); if ($c.Count) { Show-SharedPick 'Changed both here and in the file' $c } elseif ($shared.steps.Count) { Show-SharedYes }; Update-SharedNote }
# One choice for each part. It begins with what is here, so OK alone never takes anything away
function Show-SharedPick([string]$Title, $Steps) {
    $s = New-Object Windows.Controls.StackPanel; $shared.boxes = @{}; $shared.asked = @($Steps); foreach ($x in $Steps) {
        $p = New-Object Windows.Controls.DockPanel; $p.Margin = '0,6,0,0'; $b = New-Object Windows.Controls.ComboBox; $b.Width = 160; foreach ($t in @('Keep mine', 'Use the file') + @(if ('clinics', 'titles' -contains $x.Part) { 'Both together' })) { [void]$b.Items.Add($t) }; $b.SelectedIndex = 0; [Windows.Automation.AutomationProperties]::SetName($b, $parts[$x.Part].n); [Windows.Controls.DockPanel]::SetDock($b, 'Right'); $shared.boxes[$x.Part] = $b
        $t = New-Object Windows.Controls.TextBlock; $t.Text = $parts[$x.Part].n; $t.FontWeight = 'SemiBold'; $t.VerticalAlignment = 'Center'; [void]$p.Children.Add($b); [void]$p.Children.Add($t); [void]$s.Children.Add($p); [void]$s.Children.Add((New-DiffList $x.Diffs $(if (@($Steps).Count -gt 2) { 3 } else { 6 })))
    }
    Show-Ask $Title @($s, 'What you have now is saved under Earlier settings.') 'Done' { foreach ($k in $shared.boxes.Keys) { $shared.pick[$k] = @('mine', 'file', 'both')[$shared.boxes[$k].SelectedIndex] }; $shared.all = @($shared.steps | Where-Object { $shared.boxes.Keys -notcontains $_.Part }) + $shared.asked; if (@(Get-SharedYes).Count) { Show-SharedYes } else { Complete-SharedAsk } }
}
# The parts that say where images or files go, and that are going to be used
function Get-SharedYes { @($shared.all | Where-Object { $_.What -eq 'yes' -and -not $shared.pick[$_.Part] }) + @($shared.all | ForEach-Object { if ($shared.pick[$_.Part] -eq 'both') { $_.Added() } elseif ($shared.pick[$_.Part] -eq 'file') { $_ } } | Where-Object { $_.Ask }) }
function Show-SharedYes {
    $l = @(Get-SharedYes | Sort-Object { $_.Part -ne 'pacs' }); $shared.yes = @($l | ForEach-Object Part); $to = [bool]@($l | Where-Object { $_.Way }).Count; $stop = [bool]@($l | Where-Object { 'pacs', 'clinics' -contains $_.Part }).Count; $new = $to -and -not @($cfg.nodes | Where-Object { $_.host }).Count; $v = @(foreach ($x in $l) { New-YesList $x $(if ($l.Count -gt 1) { 150 } else { 300 }) })
    Show-Ask $(if ($new) { 'Send images to this place?' } elseif ($to) { 'Send images to another place?' } else { 'Use these from the settings file?' }) (@("The settings file $([Dm.Shared]::Show((Get-SharedSource))) $(if ($new) { 'says' } else { 'changes' }) $(if ($to) { 'where images are sent' } else { 'the following' }). Is that right?") + $v + @(if ($stop) { 'Nothing is sent before you have answered.' })) 'Yes, use them' { foreach ($k in $shared.yes) { if (-not $shared.pick[$k]) { $shared.pick[$k] = 'file' } }; Complete-SharedAsk } -Other 'No, keep mine' -OtherAct { foreach ($k in $shared.yes) { $shared.pick[$k] = 'mine' }; $e = Complete-SharedAsk; if ($e) { Show-Error $e.TrimStart('!') } }
}
function Complete-SharedAsk {
    if ($job -or $send) { return '!Wait until the job is done, or stop it first.' }; $by = @{ file = @(); both = @(); mine = @() }; foreach ($k in $shared.pick.Keys) { $by[$shared.pick[$k]] += $k }; $shared.steps = @($shared.steps | Where-Object { -not $shared.pick[$_.Part] }); $shared.pick = @{}
    if ($by.file.Count + $by.both.Count) { Set-SharedParts $by.file $by.both }; Set-SharedMemo $by.file $false; Set-SharedMemo ($by.both + $by.mine) $true; Save-SharedMemo; if ($by.mine.Count) { Write-AppLog 'info' "Kept, although the settings file has something else: $(Format-Parts $by.mine)" }; Update-SharedNote; Update-Page
}
# Asked by everything that sends. Where to send must not be waiting for an answer
function Test-SharedReady {
    if (-not (Get-SharedSource)) { return $true }; if ($shared.busy) { Show-Error 'The settings file is being read. Try again in a few seconds.'; return $false }
    if ($shared.ready) { Update-Shared; if ($job) { Show-Error 'New settings have come from the settings file. Look at them, then press the button again.'; return $false } }
    if (@($shared.steps | Where-Object { $_.Ask -and ('pacs', 'clinics' -contains $_.Part) }).Count) { Show-SharedAsk; return $false }; $true
}

# ---- saving
# What is not as in the file. Worked out again only when something here has changed
function Get-SharedDiffer {
    $d = $shared.doc; if (-not $d) { return }; Save-Pacs; $m = Get-Marks; $t = "$($cfg.mode)`n$($d.Sha)`n" + (@($parts.Keys | ForEach-Object { $m[$_] }) -join "`n"); if ($shared.seen -cne $t) { $m = Get-SharedMine; $shared.list = @(foreach ($p in $d.Items.Keys) { $x = $d.Diff($m, $p); if ($x.Count) { $s = New-Object Dm.SharedStep; $s.Part = $p; $s.What = 'choose'; $s.Diffs = $x; $s } }); $shared.seen = $t }; $shared.list
}
function Show-SharedSave {
    $web = [Dm.Shared]::IsWeb((Get-SharedSource)); $d = $shared.doc; [void](Sync-Titles); $n = [ordered]@{}; foreach ($k in $parts.Keys) { $n[$k] = Get-PartCount $k }; $ch = @(Get-SharedDiffer | ForEach-Object { $_.Part }); $on = if (-not $d) { @($parts.Keys | Where-Object { 'access', 'tags' -notcontains $_ }) } elseif ($ch.Count) { $ch } else { @($d.Items.Keys) }
    $l = New-PartList $n @($parts.Keys | Where-Object { $on -notcontains $_ }) "$(if ($d) { 'Parts that are not ticked stay as they are in the file. ' })Access and folders belong to one computer. Changes of tags can have patient data. Passwords are never in the file."
    Show-Ask $(if ($web) { 'What should be in the new file?' } else { 'What should be saved to the file?' }) @($(if ($web) { 'The program cannot write to a web address. Save the file here, then put it at the address.' } else { "Everybody who uses $(Get-SharedFull) gets it at the next start." }), $l) 'Save' {
        $k = Get-Ticked; if (-not $k.Count) { return '!Choose at least one part.' }; $t = Get-SharedText $k; if (-not [Dm.Shared]::IsWeb((Get-SharedSource))) { return Save-Shared $t }
        $f = Select-Save 'DICOM-Migrator-settings' 'json'; if (-not $f) { return '!Nothing was saved.' }; Save-SharedCopy $f $t
    }; Update-PartList
}
function Get-SharedFull { [Dm.Shared]::Show([Dm.Shared]::Full((Get-SharedSource))) }
function Get-SharedText([string[]]$Keys) { $k = Get-SharedKeys; [Dm.SharedDoc]::Compose([Dm.SharedDoc]::Read((Get-ExportText $Keys), $k, $false), $shared.doc, $Keys, $k) }
function Save-SharedCopy([string]$File, [string]$Text) { [Dm.Saver]::Write($File, $Text); try { [IO.File]::Delete("$File.bak") } catch { }; Write-AppLog 'info' "Settings saved as $File"; Show-Ask 'Saved' @("$File", 'Put it at the web address. Then all who use the address get it at their next start.') 'OK' $null }
function Save-Shared([string]$Text) {
    $f = [Dm.Shared]::Full((Get-SharedSource)); if ($cfg.dicom -and (Wait-For ([Dm.Away]::In([Dm.Win]::Parent($f), $cfg.dicom)))) { return '!The file is in the DICOM folder, or that folder cannot be checked now. Choose another place for it.' }
    $shared.saving = $true; Start-Look 'shared-save' (New-Object Dm.SharedSave($f, $Text, $(if ($shared.doc) { $shared.sha } else { '' }))) { param($j) $shared.saving = $false
        if ($j.Problem) { Show-Error "The settings file could not be saved. $($j.Problem.TrimEnd('.'))."; Write-AppLog 'warn' "The settings file could not be saved: $($j.Problem)" } elseif ($j.Changed) { Show-Ask 'Nothing was saved' @('Somebody else has changed the settings file since it was read. It is read again now, so that nothing is lost.', 'Look at what differs, then save again.') 'OK' $null; Start-Shared } else { Write-AppLog 'info' "Settings saved to $(Get-SharedFull)"; Start-Shared }; Update-Page }; Update-Page
}

# ---- the card under Settings, Program, and the line at the bottom of the menu that is only there when something is wrong
function Get-SharedState {
    if ($shared.busy) { return 'Reading...' }; if ($shared.saving) { return 'Saving...' }; $w = (Get-SharedMemo).When
    if ($shared.missing) { return "$($shared.problem). Save to the file makes it." }; if ($shared.problem) { return "$($shared.problem). $(if ($w -and $cfg.mode -ne 'read') { "The settings from the last time, $w, are used." } else { 'The settings of this computer are used.' })" }; if ($shared.ready) { return 'Read. It is used when the job is done.' }; if ($shared.steps.Count) { return "Waits for your answer: $(Format-Parts @($shared.steps | ForEach-Object Part))." }; if (-not $shared.doc) { return '' }
    $c = @(Get-SharedDiffer | ForEach-Object Part); $shared.differ = $c.Count; $n = $shared.doc.Notes.Count; "Read $w. $(if ($c.Count) { "Changed here: $(Format-Parts $c)." } else { 'The same as here.' })$(if ($n) { " $(if ($n -eq 1) { '1 thing' } else { "$n things" }) in the file could not be used, see Log." })$(if ($cfg.mode -eq 'read') { ' Read-only: nothing from the file is saved on this computer.' })"
}
function Update-SharedNote { $t = if ($shared.steps.Count) { 'Settings file: answer needed' } elseif ($shared.problem -and -not $shared.missing) { 'Settings file not read' } else { '' }; Set-Vis $ui.ShNote ([bool]$t); $ui.ShNote.Content = $t; $ui.ShNote.ToolTip = $(if ($t) { Get-SharedState }) }
function Update-SharedCard {
    $s = Get-SharedSource; $i = if ($shared.from -ge 0) { $shared.from } elseif (-not $s) { 0 } elseif ([Dm.Shared]::IsWeb($s)) { 2 } else { 1 }; $ui.ShFrom.SelectedIndex = $i; $ui.ShFrom.IsEnabled = -not $SharedArg; $ui.ShSrc.IsEnabled = -not $SharedArg; $on = [bool]$s -and $shared.from -lt 0
    $ui.ShD.Text = if ($SharedArg) { 'Chosen with -Settings when the program was started.' } elseif ($i -eq 0) { 'Or from one file that many computers share. It is then read at every start.' } else { "Read at every start.$(if ($cfg.mode -ne 'read') { ' This computer keeps a copy for when it cannot be reached.' })" }; Set-Vis $ui.ShMore ($i -gt 0); if ($i -eq 0) { return }
    Set-Vis $ui.ShDir ($i -eq 1 -and -not $SharedArg); $ui.ShSrc.Tag = if ($i -eq 1) { '\\server\settings\DICOM-Migrator-settings.json' } else { 'https://server/DICOM-Migrator-settings.json' }; if (-not $ui.ShSrc.IsKeyboardFocused -and $shared.from -lt 0) { $ui.ShSrc.Text = $s }
    $ui.ShGo.IsEnabled = -not $shared.busy -and -not $shared.saving; $shared.differ = 0; $t = if ($shared.wrong) { $shared.wrong } elseif ($on) { Get-SharedState } else { '' }; $ui.ShT.Text = $t; Set-Ink $ui.ShT $(if ($shared.wrong -or $shared.problem -or $shared.steps.Count) { 'Warn' } else { 'Mut' }); $idle = $on -and -not $shared.wrong -and -not $shared.busy -and -not $shared.saving
    Set-Vis $ui.ShRow ([bool]$t); $ui.ShSee.Content = if ($shared.steps.Count) { 'Answer...' } else { 'See what differs...' }; $ui.ShSee.Style = $win.Resources[$(if ($shared.steps.Count) { 'Pri' } else { [Windows.Controls.Button] })]; Set-Vis $ui.ShSee ($idle -and ($shared.steps.Count -gt 0 -or $shared.differ -gt 0)); $ui.ShSee.IsEnabled = -not $job -and -not $send
    $ui.ShSave.Content = if ($i -eq 2) { 'Save as file...' } else { 'Save to the file...' }; Set-Vis $ui.ShSave ($idle -and -not $shared.steps.Count -and (($shared.doc -and $shared.differ -gt 0) -or ($shared.missing -and $i -eq 1)))
}
function Save-SharedSource([string]$t) {
    if ($SharedArg -or $ui.ShFrom.SelectedIndex -eq 0) { return }; $t = $t.Trim().Trim('"'); $web = $ui.ShFrom.SelectedIndex -eq 2; if (-not $web -and -not [Dm.Shared]::IsWeb($t)) { $t = $t.Replace('/', '\') }; if (-not $t) { return }; $w = [Dm.Shared]::Wrong($t); if (-not $w -and $web -ne [Dm.Shared]::IsWeb($t)) { $w = if ($web) { 'Write an address that begins with https.' } else { 'This is a web address. Choose A web address in the list.' } }
    $shared.wrong = $w; if ($w) { Update-Page; return }; if (-not $web) { $t = Wait-For ([Dm.Away]::Unc($t)) }; $shared.from = -1; if ($t -cne $cfg.shared) { $cfg.shared = $t; Save-Config; Write-AppLog 'info' "The settings come from $([Dm.Shared]::Show($t))"; Start-Shared }; Update-Page
}
$ui.ShFrom.Add_SelectionChanged({
        if ($busyUi) { return }; $i = $ui.ShFrom.SelectedIndex; $shared.wrong = ''; if ($i -eq 0) { $shared.from = -1; $ui.ShSrc.Text = ''; if ($cfg.shared) { $cfg.shared = ''; $shared.used = @{}; Save-Config; Write-AppLog 'info' 'The settings are only on this computer'; Start-Shared }; Update-Page; return }
        $s = Get-SharedSource; if ($s -and ($i -eq 2) -eq [Dm.Shared]::IsWeb($s)) { $shared.from = -1; Update-Page } else { $shared.from = $i; $ui.ShSrc.Text = ''; Update-Page; [void]$ui.ShSrc.Focus() }
    })
$ui.ShSrc.Add_LostFocus({ Save-SharedSource $ui.ShSrc.Text }); $ui.ShSrc.Add_KeyDown({ if ($_.Key -eq 'Return') { $_.Handled = $true; Save-SharedSource $ui.ShSrc.Text } })
$ui.ShDir.Add_Click({ $d = New-Object Microsoft.Win32.SaveFileDialog; $d.Title = 'Choose the settings file, or write the name of a new one'; $d.Filter = 'Settings (*.json)|*.json'; $d.FileName = [Dm.Shared]::Name; $d.OverwritePrompt = $false; if ($d.ShowDialog($win)) { $ui.ShSrc.Text = $d.FileName; Save-SharedSource $d.FileName } })
$ui.ShGo.Add_Click({ Save-SharedSource $ui.ShSrc.Text; if (-not $shared.wrong -and -not $shared.busy -and (Get-SharedSource)) { Start-Shared } }); $ui.ShSave.Add_Click({ Show-SharedSave })
$ui.ShSee.Add_Click({ if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }; if ($shared.steps.Count) { Show-SharedAsk } else { $l = @(Get-SharedDiffer); if ($l.Count) { $shared.pick = @{}; Show-SharedPick 'Here and in the file' $l } } })
$ui.ShNote.Add_Click({ Show-Settings 'Program'; if ($shared.steps.Count -and -not $job -and -not $send) { Show-SharedAsk } })
