# ---------------------------------------------------------------- several PACS. $cfg.servers has all of them. The one that is used (target) is also in $cfg.ae, rae, tls, nodes and so on, where the rest of the program reads it
# What has been sent belongs to the id. A new name or address never changes the id
$pacsKeys = @(@('ae', 'rae', 'tls', 'thumb', 'share', 'press') | Where-Object { $cfg.ContainsKey($_) })
function New-PacsId { 'pacs-' + [Guid]::NewGuid().ToString('N').Substring(0, 8) }
function Get-Field($o, [string]$k) { if ($o -is [Collections.IDictionary]) { $o[$k] } elseif ($o) { $p = $o.PSObject.Properties[$k]; if ($p) { $p.Value } } }
function ConvertTo-Nodes($l) { @(foreach ($n in $l) { if ($n) { @{ host = "$(Get-Field $n 'host')"; port = "$(Get-Field $n 'port')"; share = "$(Get-Field $n 'share')"; ps = "$(Get-Field $n 'ps')"; gb = "$(Get-Field $n 'gb')"; day = "$(Get-Field $n 'day')"; used = "$(Get-Field $n 'used')" } } }) }
# Whatever is in the file becomes a whole PACS. One wrong value does not stop the others
function ConvertTo-Pacs($o) {
    $p = @{ id = "$(Get-Field $o 'id')"; name = "$(Get-Field $o 'name')".Trim(); at = "$(Get-Field $o 'at')"; nodes = @(ConvertTo-Nodes (Get-Field $o 'nodes')); aes = @(@(Get-Field $o 'aes') | Where-Object { $_ -is [string] -and $_.IndexOf("`t") -gt 0 }) }
    foreach ($k in $pacsKeys) { $v = Get-Field $o $k; try { $p[$k] = if ($null -eq $v) { $cfgNew[$k] } elseif ($cfgNew[$k] -is [bool]) { [bool]$v } elseif ($cfgNew[$k] -is [int]) { [int]$v } else { "$v" } } catch { $p[$k] = $cfgNew[$k] } }; $p.share = [Math]::Max(0, [Math]::Min(3, $p.share))
    $s = Get-Field $o 'sure'; if ($s) { $p.sure = @{ nodes = @(ConvertTo-Nodes (Get-Field $s 'nodes')); rae = "$(Get-Field $s 'rae')" } }; $p
}
function Get-FreeName([string]$Name, $List) { $Name = $Name.Trim(); if ($Name.Length -gt 36) { $Name = $Name.Substring(0, 36).Trim() }; if (-not $Name) { $Name = 'PACS' }; $n = $Name; for ($i = 2; @($List | Where-Object { $_.name -eq $n }).Count; $i++) { $n = "$Name $i" }; $n }
function Get-Pacs([string]$Id = $cfg.target) { foreach ($p in $cfg.servers) { if ($p.id -ceq $Id) { return $p } } }
function Set-PacsAes($p) { $board.Forget(); $board.Aes.Clear(); foreach ($x in $p.aes) { $i = $x.LastIndexOf("`t"); if ($i -gt 0) { $board.Aes[$x.Substring(0, $i)] = $x.Substring($i + 1) } } }
# The PACS in use is written back to the list
function Save-Pacs { $p = Get-Pacs; if (-not $p) { return }; foreach ($k in $pacsKeys) { $p[$k] = $cfg[$k] }; $p.at = $cfg.pacs; $p.nodes = @(ConvertTo-Nodes $cfg.nodes); $p.aes = @(foreach ($a in $board.Aes.GetEnumerator()) { "$($a.Key)`t$($a.Value)" }) }
# Also moves settings from an earlier version over: its PACS gets a name, and every PACS that images have been sent to before gets a place in the list
function Read-Servers {
    $old = -not @($cfg.servers | Where-Object { $_ }).Count; $l = @(); $seen = @{}
    foreach ($o in $cfg.servers) { if (-not $o) { continue }; $p = ConvertTo-Pacs $o; if ($p.id -cnotmatch '^[A-Za-z0-9_-]{1,60}$' -or $seen[$p.id]) { $p.id = New-PacsId; $p.at = '' }; $seen[$p.id] = $true; $p.name = Get-FreeName $p.name $l; $l += $p }
    if (-not $cfg.target) { $cfg.target = 'pacs' }
    if (-not $seen[$cfg.target]) {
        $h = "$(Get-Field @($cfg.nodes)[0] 'host')"
        if ($l.Count -and -not $h) { $p = @($l | Where-Object { $_.name -eq $presetUsed })[0]; if (-not $p) { $p = $l[0] }; $cfg.target = $p.id; foreach ($k in $pacsKeys) { $cfg[$k] = $p[$k] }; $cfg.pacs = $p.at; $cfg.nodes = @($p.nodes); Set-PacsAes $p }   # settings as code: the chosen one has a name but no id
        else { $l = @(@{ id = $cfg.target; name = (Get-FreeName $h $l) }) + $l; $seen[$cfg.target] = $true }
    }
    $cfg.servers = @($l); Save-Pacs
    if ($old) { $me = Get-Pacs; foreach ($k in $cfg.known) { $id = "$(Get-Field $k 'id')"; $x = "$(Get-Field $k 'at')".Split('|'); if (-not $id -or $seen[$id] -or $x.Count -ne 3 -or -not $x[0]) { continue }; $seen[$id] = $true; $p = ConvertTo-Pacs $me; $p.id = $id; $p.name = Get-FreeName $x[0] $cfg.servers; $p.at = "$(Get-Field $k 'at')"; $p.rae = $x[2]; $p.thumb = ''; $p.nodes = @(ConvertTo-Nodes @(@{ host = $x[0]; port = $x[1]; share = '50' })); $cfg.servers += $p } }
}
# The boxes and the lists show the PACS in use
function Show-Live {
    $nodeRows.Clear(); foreach ($h in $cfg.nodes) { if ($h) { Add-Node $h } }; if (-not $nodeRows.Count) { Add-Node $null }
    $b = $script:busyUi; $script:busyUi = $true; try { $ui.SrvAe.Text = $cfg.ae; $ui.SrvRae.Text = $cfg.rae; $s = $cfg.share; $ui.SrvShare.SelectedIndex = $s; $cfg.share = $s; $ui.SrvTls.IsChecked = $cfg.tls; if ($ui.SrvPress) { $ui.SrvPress.IsChecked = [bool]$cfg.press } } finally { $script:busyUi = $b }; Set-Clinics
}
function Use-Pacs { $p = Get-Pacs; foreach ($k in $pacsKeys) { $cfg[$k] = $p[$k] }; $cfg.pacs = $p.at; $cfg.nodes = @($p.nodes); Set-PacsAes $p; Show-Live }
function Switch-Pacs([string]$Id) {
    if ($Id -ceq $cfg.target -or -not (Get-Pacs $Id)) { return }; if ($send -or $job) { Show-Error 'Wait until the job is done, or stop it first.'; Update-Page; return }
    $script:lifeTodo = $null; Save-Aes; Save-Pacs; $cfg.target = $Id; Use-Pacs; Save-Config; Write-AppLog 'info' "PACS: $((Get-Pacs).name)"; if ($cfg.dicom) { Open-Data }; Update-Page
}
function Test-PacsName([string]$Name) { if (-not $Name.Trim()) { 'Write a name.' } elseif ($Name.Trim().Length -gt 40) { 'Use at most 40 characters.' } elseif (@($cfg.servers | Where-Object { $_.name -eq $Name.Trim() -and $_ -ne $script:pcEdit }).Count) { 'There is a PACS with that name already.' } else { '' } }
function Add-Pacs([string]$Name) { Save-Pacs; $p = ConvertTo-Pacs @{ id = (New-PacsId); name = $Name.Trim(); ae = $cfg.ae }; $cfg.servers = @($cfg.servers) + $p; Write-AppLog 'info' "PACS added: $($p.name)"; Switch-Pacs $p.id }
function Rename-Pacs([string]$Name) { $p = Get-Pacs; Write-AppLog 'info' "PACS renamed: $($p.name) is now $($Name.Trim())"; $p.name = $Name.Trim(); Save-Config; Update-Page }
function Remove-Pacs { $id = $cfg.target; $p = Get-Pacs; $next = @($cfg.servers | Where-Object { $_.id -cne $id })[0]; if (-not $next) { return }; Switch-Pacs $next.id; if ($cfg.target -ceq $id) { return }; if ($p.at -and -not @($cfg.known | Where-Object { (Get-Field $_ 'id') -ceq $id }).Count) { $cfg.known = @($cfg.known) + @{ id = $id; at = $p.at } }; $cfg.servers = @($cfg.servers | Where-Object { $_.id -cne $id }); Save-Config; Write-AppLog 'info' "PACS removed: $($p.name)"; Update-Page }

# ---- what has been sent belongs to one PACS. Its list has a name that does not change with the address, so a new address is always asked about
function Get-PacsAt { $n = $nodeRows[0]; if ($n -and $n.Host.Trim()) { "$($n.Host.Trim().ToLowerInvariant())|$("$($n.Port)".Trim())|$($cfg.rae.Trim())" } else { '' } }
function Set-Pacs([string]$Id, [string]$At) { $cfg.known = @($cfg.known | Where-Object { $_ -and (Get-Field $_ 'id') -ne $Id }) + @{ id = $Id; at = $At }; $cfg.target = $Id; $cfg.pacs = $At; $p = Get-Pacs; if ($p) { $p.at = $At; $p.sure = @{ nodes = @(ConvertTo-Nodes $cfg.nodes); rae = $cfg.rae } }; Save-Config }
function Test-AnySent { if ($state -and $state.SentCount) { return $true }; try { foreach ($f in [IO.Directory]::GetFiles([IO.Path]::Combine($DataDir, 'data'), "status-$($cfg.target).*", 'AllDirectories')) { if ((New-Object IO.FileInfo $f).Length -gt 40) { return $true } } } catch { }; $false }
function Find-Known([string]$At) { @(@($cfg.known) + @($cfg.servers) | Where-Object { $_ -and (Get-Field $_ 'at') -ceq $At -and (Get-Field $_ 'id') -cne $cfg.target })[0] }
# A PACS that is not sent to yet may have an address that was used before. Then it is asked about too
function Test-PacsMoved { $a = Get-PacsAt; [bool]($a -and $a -cne $cfg.pacs -and ((Find-Known $a) -or ($cfg.pacs -and (Test-AnySent)))) }
function Format-Pacs([string]$At) { $x = $At.Split('|'); "$($x[0]) port $($x[1])$(if ($x[2]) { ", AE title $($x[2])" })" }
# The PACS that was used before gets its address back, and the new address gets a PACS of its own
function Split-Pacs {
    if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }
    $a = Get-PacsAt; $k = Find-Known $a; Save-Pacs; $old = Get-Pacs; $new = ConvertTo-Pacs $old; $id = if ($k) { "$(Get-Field $k 'id')" } else { New-PacsId }
    if ($old.sure) { $old.nodes = @($old.sure.nodes); $old.rae = $old.sure.rae } else { $x = $old.at.Split('|'); if ($x.Count -eq 3 -and @($old.nodes).Count) { $old.nodes[0].host = $x[0]; $old.nodes[0].port = $x[1]; $old.rae = $x[2] } }
    if (-not (Get-Pacs $id)) { $new.id = $id; $new.name = Get-FreeName $a.Split('|')[0] $cfg.servers; $new.thumb = ''; $new.Remove('sure'); $cfg.servers = @($cfg.servers) + $new }; $cfg.target = $id; $cfg.pacs = $a; Use-Pacs; Set-Pacs $id (Get-PacsAt); Write-AppLog 'info' "Another PACS: $((Get-Pacs).name), $(Format-Pacs $a)"; Open-Data
}
# True when the address is known. Otherwise it asks, and goes on with Next when it is the same PACS
function Confirm-Pacs([scriptblock]$Next) {
    if (-not (Test-SharedReady)) { return $false }
    $a = Get-PacsAt; if (-not (Test-PacsMoved)) { if ($a) { Set-Pacs $cfg.target $a }; return $true }; if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return $false }; $script:pacsNext = $Next; $k = Find-Known $a
    if (-not $cfg.pacs) {   # a new PACS in the list, with an address from before. Its list may belong to another PACS in the list or to one that was removed
        $p = Get-Pacs (Get-Field $k 'id'); Show-Ask 'This address has been used before' @("$(Format-Pacs $a)$(if ($p) { " is also $($p.name)" }).", 'Use the earlier list: images that were sent there are not sent again.', 'Start from zero: nothing counts as sent, so all images are sent.') 'Use the earlier list' {
            if ($job -or $send) { return '!Wait until the job is done, or stop it first.' }; $k = Find-Known (Get-PacsAt); $id = "$(Get-Field $k 'id')"; $me = Get-Pacs; if (Get-Pacs $id) { Switch-Pacs $id } else { Save-Pacs; $me.id = $id; Set-Pacs $id (Get-PacsAt); Open-Data }
        } -Other 'Start from zero' -OtherAct { Set-Pacs $cfg.target (Get-PacsAt); Update-Page; if ($script:pacsNext) { & $script:pacsNext } }; return $false
    }
    Show-Ask 'Is this the same PACS?' @("Before: $(Format-Pacs $cfg.pacs)", "Now: $(Format-Pacs $a)", 'Same PACS: images that have been sent are not sent again.', $(if ($k) { 'Another PACS: this address has been used before. Its own list of sent images is used again.' } else { 'Another PACS: nothing counts as sent there, so all images are sent. Both are then in the list of PACS.' })) 'Same PACS' {
        Write-AppLog 'info' "New address for the same PACS: $(Format-Pacs (Get-PacsAt))"; Set-Pacs $cfg.target (Get-PacsAt); Update-Page; if ($script:pacsNext) { & $script:pacsNext }
    } -Other 'Another PACS' -OtherAct { Split-Pacs }
    $false
}

# ---------------------------------------------------------------- AE titles: one list, and every field picks from it
$titleRows = New-Object 'Collections.ObjectModel.ObservableCollection[Dm.TitleRow]'; $ui.TiGrid.ItemsSource = $titleRows; $titleView = [Windows.Data.CollectionViewSource]::GetDefaultView($titleRows)
$titleView.Filter = [Predicate[object]] { param($r) $q = $ui.TiQ.Text.Trim(); -not $q -or $r.Title.IndexOf($q, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $r.Text.IndexOf($q, [StringComparison]::OrdinalIgnoreCase) -ge 0 }
function Get-Uses {
    Save-Pacs; $u = @{}; $many = @($cfg.servers).Count -gt 1; $add = { param($t, $what) $t = [Dm.TitleRow]::Clean($t); if ($t) { if (-not $u.ContainsKey($t)) { $u[$t] = [Collections.ArrayList]@() }; [void]$u[$t].Add($what) } }
    foreach ($p in $cfg.servers) { $in = if ($many) { " ($($p.name))" } else { '' }; & $add $p.ae "This program$in"; & $add $p.rae "Default$in"; $c = @{}; foreach ($x in $p.aes) { $i = $x.LastIndexOf("`t"); $t = $x.Substring($i + 1); if (-not $c[$t]) { $c[$t] = @() }; $c[$t] += $x.Substring(0, $i) }; foreach ($t in $c.Keys) { $n = $c[$t]; $k = [Dm.TitleRow]::Clean($t); if ($k) { $h = $u[$k]; if (-not $h) { $h = $u[$k] = [Collections.ArrayList]@() }; [void]$h.Add($(if ($n.Count -eq 1) { $n[0] + $in } else { "$($n.Count) clinics$in" })) } } }; foreach ($a in $cfg.auto) { if ($a) { & $add "$(Get-Field $a 'ae')" 'Auto send'; & $add "$(Get-Field $a 'rae')" 'Auto send' } }; $u
}
function Get-TitleOf($x) { [Dm.TitleRow]::Clean("$(Get-Field $x 'a')") }
# A title that is written somewhere else joins the list by itself
function Get-Rows($List, [string[]]$Keys) { $l = [object[]]@(foreach ($x in $List) { if ($null -ne $x) { $x } }); if ([Dm.Bulk]::Can($l)) { return $l }; foreach ($x in $l) { $h = @{}; foreach ($k in $Keys) { $h[$k] = "$(Get-Field $x $k)" }; $h } }   # lines that the engine can read
function Get-TitleList($List, [bool]$Right) { [Dm.Bulk]::Titles([object[]]@(Get-Rows $List @('a', 'd')), $Right) }
function Sync-Titles { $u = Get-Uses; $l = @(Get-TitleList $cfg.aelist $false); $have = @{}; foreach ($x in $l) { $have[$x.a] = $true }; $new = @(@(foreach ($t in $u.Keys) { if (-not $have[$t] -and -not [Dm.TitleRow]::Wrong($t)) { $t } }) | Sort-Object | ForEach-Object { @{ a = $_; d = '' } }); $n = @($cfg.aelist).Count; $cfg.aelist = @($l + $new); if ($new.Count -or $l.Count -ne $n) { Save-Config }; $u }
function Save-Titles { $cfg.aelist = @(foreach ($r in $titleRows) { @{ a = $r.Title; d = $r.Text } }); Save-Config }
function Show-Titles {
    $u = Sync-Titles; $now = @($titleRows | ForEach-Object Title); $want = @($cfg.aelist | ForEach-Object { $_.a } | Sort-Object)
    if (($now -join '|') -cne ($want -join '|')) { $d = @{}; foreach ($x in $cfg.aelist) { $d[$x.a] = $x.d }; $titleRows.Clear(); foreach ($t in $want) { $r = New-Object Dm.TitleRow; $r.Set($t); $r.SetText($d[$t]); $r.Changed = [Action] { Save-Titles }; $r.Rename = [Action[Dm.TitleRow, string]] { param($r, $to) Request-Title $r.Title $to }; $titleRows.Add($r) } }
    foreach ($r in $titleRows) { $r.Used = if ($u[$r.Title]) { @($u[$r.Title]) -join ', ' } else { '' } }
}
# Changes it everywhere: in every PACS, for every clinic, and in the list
function Rename-Title([string]$Old, [string]$New) {
    Save-Pacs; foreach ($p in $cfg.servers) { foreach ($k in 'ae', 'rae') { if ([Dm.TitleRow]::Clean($p[$k]) -ceq $Old) { $p[$k] = $New } }; $p.aes = @(foreach ($x in $p.aes) { if ($x.EndsWith("`t$Old", [StringComparison]::Ordinal)) { $x.Substring(0, $x.Length - $Old.Length) + $New } else { $x } }) }; foreach ($a in $cfg.auto) { if ($a -is [hashtable]) { foreach ($k in 'ae', 'rae') { if ([Dm.TitleRow]::Clean($a[$k]) -ceq $Old) { $a[$k] = $New } } } }
    $text = @{}; foreach ($x in $cfg.aelist) { $text[(Get-TitleOf $x)] = "$(Get-Field $x 'd')" }; $done = $false; $cfg.aelist = @(foreach ($x in $cfg.aelist) { $t = Get-TitleOf $x; if ($t -ceq $Old -or $t -ceq $New) { if (-not $done) { $done = $true; @{ a = $New; d = $(if ($text[$New]) { $text[$New] } else { $text[$Old] }) } } } else { $x } })
    Use-Pacs; Save-Config; Write-AppLog 'info' "AE title $Old is now $New"; Update-Page
}
function Request-Title([string]$Old, [string]$New) {
    $e = [Dm.TitleRow]::Wrong($New); if ($e) { Show-Error $e; return }; if ($send) { Show-Error 'Stop the sending first.'; return }; $u = (Get-Uses)[$Old]; $there = @($cfg.aelist | Where-Object { (Get-TitleOf $_) -ceq $New }).Count; $script:tiOld = $Old; $script:tiNew = $New
    if (-not $u -and -not $there) { Rename-Title $Old $New; return }
    Show-Ask "Change $Old to ${New}?" @($(if ($u) { "It changes for: $(@($u) -join ', ')." }), $(if ($there) { "$New is in the list already. The two become one." }), $(if (@($u) -match '^Default') { 'If images have been sent, the program asks whether it is the same PACS before it sends more.' })) 'Change' { Rename-Title $script:tiOld $script:tiNew }
}
$ui.TiQ.Add_TextChanged({ $titleView.Refresh() })
$ui.TiAdd.Add_Click({ Show-Ask 'Add AE title' @('At most 16 characters.') 'Add' { param($t) $t = [Dm.TitleRow]::Clean($t); $e = [Dm.TitleRow]::Wrong($t); if ($e) { return "!$e" }; if (@($cfg.aelist | Where-Object { (Get-TitleOf $_) -ceq $t }).Count) { return '!It is in the list already.' }; $cfg.aelist = @($cfg.aelist) + @{ a = $t; d = '' }; Save-Config; $ui.TiQ.Text = ''; Update-Page } '' })
$ui.TiGrid.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { param($s, $e) $r = $e.OriginalSource.Tag; if ($r -is [Dm.TitleRow] -and $r.Free) { [void]$titleRows.Remove($r); Save-Titles } })
# ---- the list under a field
$aeFor = $null
function Show-Pick($Button, $For) { $script:aeFor = $For; [void](Sync-Titles); $ui.AePop.PlacementTarget = $Button; $ui.AeQ.Text = ''; Update-Pick; $ui.AePop.IsOpen = $true; [void]$ui.AeQ.Focus() }
function Update-Pick { $q = $ui.AeQ.Text.Trim(); $l = @($cfg.aelist | Where-Object { -not $q -or $_.a.IndexOf($q, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or "$($_.d)".IndexOf($q, [StringComparison]::OrdinalIgnoreCase) -ge 0 } | Sort-Object { $_.a } | ForEach-Object { $r = New-Object Dm.TitleRow; $r.Set($_.a); $r.SetText($_.d); $r }); if ($script:aeFor -is [scriptblock]) { $x = [Dm.TitleRow]::Clean($q); $r = New-Object Dm.TitleRow; if (-not $q) { if ($cfg.rae.Trim()) { $r.Set(''); $r.SetText("Use the default, $($cfg.rae.Trim())"); $l = @($r) + $l } } elseif ($hit = @($l | Where-Object { $_.Title -ceq $x })[0]) { $l = @($hit) + @($l | Where-Object { $_ -ne $hit }) } elseif (-not [Dm.TitleRow]::Wrong($x)) { $r.Set($x); $r.SetText('New AE title'); $l = @($r) + $l } }; $ui.AeList.ItemsSource = [Dm.TitleRow[]]$l; Set-Vis $ui.AeList ($l.Count -gt 0); Set-Vis $ui.AeNone ($l.Count -eq 0) }
function Set-Pick($Row) { $ui.AePop.IsOpen = $false; if (-not $Row -or -not $script:aeFor) { return }; if ($script:aeFor -is [scriptblock]) { & $script:aeFor $Row.Title } else { $script:aeFor.Text = $Row.Title; [void]$script:aeFor.Focus(); Save-Aes } }
$ui.AeQ.Add_TextChanged({ Update-Pick }); $ui.AeQ.Add_PreviewKeyDown({ if ($_.Key -eq 'Down' -and $ui.AeList.Items.Count) { $_.Handled = $true; $ui.AeList.SelectedIndex = 0; $ui.AeList.UpdateLayout(); [void]$ui.AeList.ItemContainerGenerator.ContainerFromIndex(0).Focus() } elseif ($_.Key -eq 'Return') { $_.Handled = $true; if ($ui.AeList.Items.Count) { Set-Pick $ui.AeList.Items[0] } } elseif ($_.Key -eq 'Escape') { $_.Handled = $true; $ui.AePop.IsOpen = $false } })
$ui.AeList.Add_PreviewMouseLeftButtonUp({ $x = $_.OriginalSource; if ($x -is [Windows.FrameworkElement] -and $x.DataContext -is [Dm.TitleRow]) { Set-Pick $x.DataContext } }); $ui.AeList.Add_KeyDown({ if ($_.Key -eq 'Return') { $_.Handled = $true; Set-Pick $ui.AeList.SelectedItem } })
$ui.SrvAeGo.Add_Click({ Show-Pick $ui.SrvAeGo $ui.SrvAe }); $ui.SrvRaeGo.Add_Click({ Show-Pick $ui.SrvRaeGo $ui.SrvRae })

# ---------------------------------------------------------------- the parts of the settings, for export, import and the names of earlier settings
$parts = [ordered]@{
    titles  = @{ n = 'AE titles'; k = @('aelist') }
    clinics = @{ n = 'Clinics and their names in the files'; k = @('one', 'clinicTag', 'like', 'likeRings', 'likeShort', 'likeTypos', 'oneName', 'nameOff') }
    pacs    = @{ n = 'PACS servers'; k = @() }
    access  = @{ n = 'Access and folders'; k = @('mode', 'dicom', 'work', 'copies', 'originals', 'sorted', 'unpacked', 'moved', 'repaired', 'pictures', 'export', 'logdir', 'pics') }
    tags    = @{ n = 'Changes of tags'; k = @() }
    sort    = @{ n = 'Sorting'; k = @('levels', 'sortname', 'sorts', 'sortdate', 'sortsame') }
    speed   = @{ n = 'Speed and sending'; k = @('files', 'conn', 'low', 'timeout', 'retries', 'hours', 'hourFrom', 'hourTo', 'hourWeek', 'full') }
    storage = @{ n = 'Index database'; k = @('sqlkind', 'sqltags', 'sqlsrv', 'sqldb', 'sqlauth', 'sqluser', 'sqlenc', 'sqltrust') }
    log     = @{ n = 'How long the log is kept'; k = @('logkeep') }
    update  = @{ n = 'Where updates come from'; k = @('upd', 'updauto') }
}
foreach ($k in @($parts.Keys)) { $parts[$k].k = @($parts[$k].k | Where-Object { $cfg.ContainsKey($_) }) }
$pastDir = [IO.Path]::Combine($DataDir, 'history'); $pastAt = @{}; $savedText = ''
# A text for each part. When it is another one, that part has been changed. Counters such as the images of today do not count
function Get-Marks {
    $m = @{}; foreach ($k in $parts.Keys) { $m[$k] = @($parts[$k].k | Where-Object { $_ -ne 'aelist' } | ForEach-Object { "$_=$(@($cfg[$_]) -join '|')" }) -join "`n" }; $m.titles = [Dm.Bulk]::Text([object[]]@(Get-Rows $cfg.aelist @('a', 'd'))); $m.clinics += $board.Json()
    $m.pacs = "$($cfg.target)`n" + (@($cfg.servers | ForEach-Object { $p = $_; "$($p.id)|$($p.name)|$(@($pacsKeys | ForEach-Object { $p[$_] }) -join '|')|$(@($p.nodes | ForEach-Object { "$($_.host):$($_.port):$($_.share):$($_.ps):$($_.gb)" }) -join ',')" }) -join "`n"); $m.Remove('tags'); $m
}
function Add-Past([string]$What, [bool]$Now) { if (-not $savedText) { return }; if ($Now) { try { [void][Dm.Past]::Put($pastDir, $What, $savedText, [DateTime]::Now, 60) } catch { Write-AppLog 'warn' "The earlier settings could not be saved: $($_.Exception.GetBaseException().Message)" } } else { [Dm.Past]::Later($pastDir, $What, $savedText, [DateTime]::Now, 60) } }
# Every save of the settings goes through here. The settings from before the change are kept. Many small changes of the same thing within three minutes count as one
function Write-Config([switch]$Now) {
    $t = Get-LocalText (Get-ConfigText); $m = Get-Marks; $ch = @($parts.Keys | Where-Object { $m.ContainsKey($_) -and $m[$_] -cne $script:marks[$_] })
    if ($ch.Count) { $t0 = [DateTime]::UtcNow; if (@($ch | Where-Object { -not $pastAt[$_] -or ($t0 - $pastAt[$_]).TotalMinutes -ge 3 }).Count) { Add-Past (@($ch | ForEach-Object { $parts[$_].n }) -join ', ') $Now; foreach ($k in $ch) { $pastAt[$k] = $t0 } }; $script:marks = $m }
    $script:savedText = $t; $saver.Put($t)
}
# A step with a name of its own, for example an import
function Save-Step([string]$What) { Save-Config -Now; $pastAt.Clear(); Add-Past $What $true }

# ---- export
function Get-PartCount([string]$k) { switch ($k) { 'titles' { @($cfg.aelist).Count } 'clinics' { $board.Links.Count + $board.Aes.Count } 'pacs' { @($cfg.servers | Where-Object { @($_.nodes | Where-Object { $_.host }).Count }).Count } 'access' { [int][bool]$cfg.dicom } 'tags' { @(Get-TagList).Count } 'sort' { @($cfg.levels | Where-Object { $_ }).Count } 'update' { [int][bool]$cfg.upd } 'storage' { [int]([bool]$cfg.sqlsrv -or $cfg.sqlon) } default { 1 } } }
function Format-Count([string]$k, [int]$n) { if ($n -eq 0) { return 'Nothing yet' }; switch ($k) { 'titles' { Plural $n 'title' } 'clinics' { Plural $n 'link' } 'pacs' { if ($n -eq 1) { '1 PACS' } else { "$n PACS" } } 'tags' { Plural $n 'change' } 'sort' { Plural $n 'folder level' } default { '' } } }
# The changes on the page Change tags, or else those that are saved for this DICOM folder. A list goes along with its values
function Get-TagList {
    $t = { param($n) if ($n) { "$([Dm.Tags]::Show($n)) $([Dm.Tags]::Name($n))".Trim() } else { '' } }; $ls = @($listSets.Values | Where-Object { $_.Lines().Count })
    if ($ruleRows.Count + $ls.Count) { foreach ($s in $ls) { @{ tag = (& $t $s.Tag); how = 'From a list'; find = ''; value = ''; map = @($s.Lines()) } }; foreach ($r in $ruleRows) { @{ tag = $r.Tag; how = $r.How; find = $r.Find; value = $r.Value; map = $null; off = -not $r.On; from = $r.From; when = $r.When; iftag = $r.IfTag; iftext = $r.IfText } }; return }
    $h = @{ set = 'Set to'; empty = 'Empty'; replace = 'Replace text'; prefix = 'Add before'; suffix = 'Add after'; trim = 'Remove extra spaces'; map = 'From a list'; copy = 'Copy from another tag' }
    # Anonymising is not in the file: its codes are made from a secret that stays in the work folder
    if ($fixes) { foreach ($r in $fixes.Rules) { if ($r.Set) { continue }; @{ tag = (& $t $r.Tag); how = $h[$r.How]; find = "$($r.Find)"; value = "$($r.Value)"; off = $false; from = (& $t $r.From); when = [Dm.RuleRow]::Whens[[Array]::IndexOf([Dm.Rule]::Ifs, $r.IfHow)]; iftag = (& $t $r.IfTag); iftext = $r.IfText; map = $(if ($r.Map) { @($r.Map.GetEnumerator() | ForEach-Object { "$($_.Key)`t$($_.Value)" }) }) } } }
}
function Get-ExportText([string[]]$Keys) {
    [void](Sync-Titles); $o = [ordered]@{ app = 'DICOM Migrator'; format = 2; version = $AppVersion; saved = [DateTime]::Now.ToString('yyyy-MM-dd HH:mm', $inv); parts = @($Keys) }
    foreach ($k in $Keys) { foreach ($n in $parts[$k].k) { $o[$n] = $cfg[$n] } }
    # Clinics take the AE titles they use with them
    if ($Keys -contains 'clinics' -and $Keys -notcontains 'titles') { $u = @{}; foreach ($t in $board.Aes.Values) { $u[$t] = $true }; $o.aelist = @($cfg.aelist | Where-Object { $u[(Get-TitleOf $_)] }) }
    # What has been sent is not in the file, so neither the id nor the address it was sent to
    if ($Keys -contains 'pacs') { $o.used = (Get-Pacs).name; $o.servers = @(foreach ($p in $cfg.servers) { $x = [ordered]@{ name = $p.name }; foreach ($k in $pacsKeys) { $x[$k] = $p[$k] }; $x.nodes = @($p.nodes | ForEach-Object { [ordered]@{ host = $_.host; port = $_.port; share = $_.share; ps = $_.ps; gb = $_.gb } }); $x.aes = @($p.aes); $x }) }
    if ($Keys -contains 'tags') { $o.changes = @(Get-TagList) }
    $t = ($o | ConvertTo-Json -Depth 8).TrimEnd(); if ($Keys -contains 'clinics') { $t = $t.TrimEnd('}').TrimEnd() + ",`r`n    " + $board.Json() + "`r`n}" }; $t
}

# ---- import. Reading a file changes nothing
function Read-Settings([string]$File) {
    if ((New-Object IO.FileInfo $File).Length -gt 50MB) { throw 'The file is too large to be a settings file.' }; if ($File -match '\.(csv|txt)$') { return Read-SettingsList $File }
    try { $o = [IO.File]::ReadAllText($File) | ConvertFrom-Json } catch { throw 'The file is damaged or is not a settings file from DICOM Migrator.' }; if ($o -isnot [Management.Automation.PSCustomObject]) { throw 'This is not a settings file from DICOM Migrator.' }; ConvertTo-Import $o
}
function ConvertTo-Import($o) {
    $f = @{ o = $o; n = [ordered]@{}; servers = @(); used = '' }; $has = { param($k) $p = $o.PSObject.Properties[$k]; $p -and $null -ne $p.Value }; $list = { param($k) foreach ($x in (Get-Field $o $k)) { if ($null -ne $x) { $x } } }
    if (& $has 'servers') { $f.servers = @(foreach ($s in (& $list 'servers')) { ConvertTo-Pacs $s }); $f.used = "$(Get-Field $o 'used')"; if (-not $f.used) { $f.used = "$(@($f.servers | Where-Object { $_.id -and $_.id -ceq "$(Get-Field $o 'target')" } | ForEach-Object { $_.name })[0])" } }
    elseif (& $has 'nodes') { $p = ConvertTo-Pacs $o; $p.name = Get-FreeName "$(Get-Field @($p.nodes)[0] 'host')" @(); $p.aes = @(foreach ($a in (& $list 'aes')) { if ((Get-Field $a 'c') -and (Get-Field $a 'a')) { "$(Get-Field $a 'c')`t$(Get-Field $a 'a')" } }); if (@($p.nodes | Where-Object { $_.host }).Count) { $f.servers = @($p); $f.used = $p.name } }   # from the version with one PACS
    foreach ($p in $f.servers) { if (-not $p.name) { $p.name = Get-FreeName '' @($f.servers | Where-Object { $_.name }) } }; $chosen = & $list 'parts'
    foreach ($k in $parts.Keys) {
        if ($chosen.Count -and $chosen -notcontains $k) { continue }
        $n = switch ($k) { 'titles' { @(& $list 'aelist').Count } 'clinics' { @(& $list 'links').Count + @(& $list 'aes').Count } 'pacs' { @($f.servers).Count } 'access' { [int]((& $has 'mode') -and [bool](Get-Field $o 'dicom')) } 'tags' { @(& $list 'changes').Count } 'sort' { @(& $list 'levels' | Where-Object { $_ }).Count } 'update' { [int][bool](Get-Field $o 'upd') } 'storage' { [int]((& $has 'sqlkind') -or [bool](Get-Field $o 'sqlsrv')) } default { [int](@($parts[$k].k | Where-Object { & $has $_ }).Count -gt 0) } }
        if ($n) { $f.n[$k] = $n }
    }
    if (-not $f.n.Count) { throw 'There are no settings from DICOM Migrator in this file.' }; $f
}
# A list in CSV: name in the files, clinic and perhaps AE title. Or AE title and description
function Read-SettingsList([string]$File) {
    $l = @([IO.File]::ReadAllLines($File) | Where-Object { $_.Trim() }); if ($l.Count -lt 2) { throw 'The list is empty. The first line must have the names of the columns.' }; $s = @(';', "`t", ',' | Sort-Object { -($l[0].Split($_).Count) })[0]; $cols = @(($l[0] | ConvertFrom-Csv -Delimiter $s -Header (1..20)).PSObject.Properties | ForEach-Object { "$($_.Value)".Trim() } | Where-Object { $_ })
    $rows = @($l[1..($l.Count - 1)] | ConvertFrom-Csv -Delimiter $s -Header (1..[Math]::Max(2, $cols.Count))); $at = { param($re) for ($i = 0; $i -lt $cols.Count; $i++) { if ($cols[$i] -match $re) { return "$($i + 1)" } } }; $name = & $at '^(name|alias|name in the files|names?)$'; $clinic = & $at '^clinic$'; $ae = & $at '^(own )?ae( |-|_)?titles?$'; $text = & $at '^(description|text)$'
    if ($clinic) { $o = [ordered]@{ links = @(); aes = @(); aelist = @() }; $c = @{}; $o.links = @(foreach ($r in $rows) { $q = "$($r.$clinic)".Trim(); if (-not $q) { continue }; if ($ae -and "$($r.$ae)".Trim()) { $c[$q] = [Dm.TitleRow]::Clean($r.$ae) }; if ($name) { [pscustomobject]@{ n = "$($r.$name)"; c = $q } } }); $o.aes = @($c.Keys | ForEach-Object { [pscustomobject]@{ c = $_; a = $c[$_] } }); $o.aelist = @($c.Values | Sort-Object -Unique | ForEach-Object { [pscustomobject]@{ a = $_; d = '' } }); $o.parts = @('clinics') }
    elseif ($ae) { $o = [ordered]@{ parts = @('titles'); aelist = @(foreach ($r in $rows) { $t = [Dm.TitleRow]::Clean($r.$ae); if ($t) { [pscustomobject]@{ a = $t; d = $(if ($text) { "$($r.$text)".Trim() } else { '' }) } } }) } }
    else { throw 'The first line must have the names of the columns: Name, Clinic and AE title, or AE title and Description.' }
    ConvertTo-Import ([pscustomobject]$o)
}
function Merge-Titles($List, [bool]$Replace) { $l = @(Get-TitleList $List $true); if ($Replace) { $cfg.aelist = $l; return }; $all = @(Get-TitleList $cfg.aelist $false); $at = @{}; foreach ($x in $all) { if (-not $at[$x.a]) { $at[$x.a] = $x } }; $new = @(foreach ($x in $l) { $h = $at[$x.a]; if ($h) { if ($x.d) { $h.d = $x.d } } else { $at[$x.a] = $x; $x } }); $cfg.aelist = @($all + $new) }
# Puts the chosen parts in the settings. Gives lines about what could not be used. Images that have been sent stay with the PACS of the same name, and a new address is asked about before anything is sent to it
function Merge-Import($f, [string[]]$Keys, [bool]$Replace) {
    $o = $f.o; $say = @(); Save-Pacs; $v = { param($k) Get-Field $o $k }; $kept = [ordered]@{}   # kept: AE titles of clinics that are here already
    # storage first: when the database is turned off, what stops the sending is kept for the archive that is open now, and access can change that
    foreach ($k in 'storage', 'access', 'sort', 'speed', 'log', 'update') {
        if ($Keys -notcontains $k) { continue }; $before = @{}; foreach ($n in $parts[$k].k) { $before[$n] = $cfg[$n]; $x = & $v $n; if ($null -ne $x) { Set-Value $n $x } }
        # Profiles of the user are added to those that are here
        if ($k -eq 'sort' -and -not $Replace) { $names = @($cfg.sorts | ForEach-Object { "$_".Split("`t")[0] }); $cfg.sorts = @($cfg.sorts) + @($before.sorts | Where-Object { $names -notcontains "$_".Split("`t")[0] }) }
        if ($k -eq 'storage') { $say += @(Import-Sql $before) }
        if ($k -eq 'access') {
            if ($cfg.mode -eq 'open' -and $before.mode -ne 'open') { $cfg.mode = 'hybrid'; $say += 'Full access is not imported. The access is Edit copies only until you choose something else here.' }
            if ($cfg.work -and $cfg.dicom -and @(Get-Clash $cfg.work @($cfg.dicom)).Count) { foreach ($n in $before.Keys) { $cfg[$n] = $before[$n] }; $say += 'Access and folders were not changed: the work folder and the DICOM folder in the file are inside each other.' }
            foreach ($n in 'work', 'dicom') { $e = if ($cfg[$n] -and $cfg[$n] -ne $before[$n]) { Test-AutoClash $cfg[$n] }; if ($e) { foreach ($q in $before.Keys) { $cfg[$q] = $before[$q] }; $say += "Access and folders were not changed. $e"; break } }
            foreach ($n in 'copies', 'originals', 'sorted', 'unpacked', 'moved', 'repaired', 'pictures', 'export', 'logdir') { if ($cfg[$n] -and $cfg[$n] -ne $before[$n] -and (Test-AutoClash $cfg[$n])) { $cfg[$n] = ''; $say += 'A folder of its own was left out, because Auto send uses it.' }; if ($cfg[$n] -and $cfg.dicom -and $cfg[$n] -ne $before[$n] -and @(Get-Clash $cfg[$n] @($cfg.dicom)).Count) { $cfg[$n] = ''; $say += 'A folder of its own was left out, because it is inside the DICOM folder.' } }
            if ($cfg.logdir -ne $before.logdir) { Set-LogPlace $cfg.logdir }
        }
    }
    if ($Keys -contains 'update' -and $cfg.upd -and [Dm.UpdateJob]::Wrong($cfg.upd)) { $cfg.upd = ''; $say += 'The address for updates was not used. It has to be a folder or begin with https.' }; Limit-Config
    if ($Keys -contains 'pacs') {
        $l = if ($Replace) { @() } else { @($cfg.servers) }; $had = @($cfg.servers)
        foreach ($p in $f.servers) { $me = @($had | Where-Object { $_.name -eq $p.name })[0]; $x = ConvertTo-Pacs $p; if ($me) { $x.id = $me.id; $x.at = $me.at; if ($me.sure) { $x.sure = $me.sure }; if (-not $Replace) { $have = New-Object 'Collections.Generic.Dictionary[string,string]'; foreach ($a in $me.aes) { $i = $a.LastIndexOf("`t"); $have[$a.Substring(0, $i)] = $a.Substring($i + 1) }; $x.aes = @($me.aes) + @(foreach ($a in $x.aes) { $i = $a.LastIndexOf("`t"); $c = $a.Substring(0, $i); if (-not $have.ContainsKey($c)) { $a } elseif ($have[$c] -cne [Dm.TitleRow]::Clean($a.Substring($i + 1))) { $kept["$c ($($have[$c]) here, $([Dm.TitleRow]::Clean($a.Substring($i + 1))) in the file)"] = $true } }) } } else { $x.id = New-PacsId; $x.at = ''; $x.Remove('sure') }
            $l = @(@($l | Where-Object { $_.id -cne $x.id }) + $x) }
        $cfg.servers = @($l); if (-not (Get-Pacs) -or $Replace) { $u = @($l | Where-Object { $_.name -eq $f.used })[0]; if (-not $u) { $u = $l[0] }; $cfg.target = $u.id }
        $p = Get-Pacs; foreach ($k in $pacsKeys) { $cfg[$k] = $p[$k] }; $cfg.pacs = $p.at; $cfg.nodes = @($p.nodes); Set-PacsAes $p
    }
    if ($Keys -contains 'clinics') {
        $board.Forget(); if ($Replace) { $board.ClearSaved(); $board.Aes.Clear(); $board.Off.Clear(); foreach ($x in (& $v 'off')) { [void]$board.Off.Add("$x") } }
        [Dm.Bulk]::Links($board.Links, [object[]]@(Get-Rows (& $v 'links') @('n', 'c')))   # a name that is linked already stays where it is. An empty clinic: the user has said that the name is not linked
        foreach ($x in [Dm.Bulk]::Aes($board.Aes, [object[]]@(Get-Rows (& $v 'aes') @('c', 'a')), $Replace)) { $kept[$x] = $true }
        foreach ($n in $parts.clinics.k) { $x = & $v $n; if ($null -ne $x) { Set-Value $n $x } }; Save-Pacs; if ($Keys -notcontains 'titles') { Merge-Titles (& $v 'aelist') $false }
    }
    if ($Keys -contains 'titles') { Merge-Titles (& $v 'aelist') $Replace }
    if ($Keys -contains 'tags') {
        if ($Replace) { $ruleRows.Clear(); foreach ($s in $listSets.Values) { if ($s.Rows.Count) { $s.Clear() } } }; foreach ($r in (& $v 'changes')) {
            $value = "$(Get-Field $r 'value')"; $m = @((Get-Field $r 'map') | Where-Object { $_ }); $how = "$(Get-Field $r 'how')"; if (($ctx.Hows -notcontains $how -and $how -ne 'From a list') -or -not [Dm.RuleRow]::TagOf("$(Get-Field $r 'tag')")) { $say += "A change of a tag was left out: $(Get-Field $r 'tag')"; continue }
            if ($how -eq 'From a list') { if ($m.Count) { $s = Get-ListSet ([Dm.RuleRow]::TagOf("$(Get-Field $r 'tag')")); $have = @{}; foreach ($x in $s.Lines()) { $have["$x"] = 1 }; $a = New-Object 'Collections.Generic.List[string[]]'; foreach ($x in $m) { if (-not $have["$x"]) { $a.Add([string[]]"$x".Split("`t")) } }; if ($a.Count) { [void]$s.Add($a) } }; continue }
            $when = "$(Get-Field $r 'when')"; if ([Dm.RuleRow]::Whens -notcontains $when) { $when = [Dm.RuleRow]::Whens[0] }; $if = "$(Get-Field $r 'iftag')"; $ift = "$(Get-Field $r 'iftext')"; $from = "$(Get-Field $r 'from')"
            if (-not @($ruleRows | Where-Object { $_.Tag -eq (Get-Field $r 'tag') -and $_.How -eq $how -and $_.Value -eq $value -and $_.Find -eq "$(Get-Field $r 'find')" -and $_.When -eq $when -and $_.IfTag -eq $if -and $_.IfText -eq $ift -and $_.From -eq $from }).Count) { New-Rule "$(Get-Field $r 'tag')" $how $value; $x = $ruleRows[$ruleRows.Count - 1]; $x.Find = "$(Get-Field $r 'find')"; $x.When = $when; $x.IfTag = $if; $x.IfText = $ift; $x.From = $from; $x.On = "$(Get-Field $r 'off')" -ne 'True' }
        }
    }
    if ($kept.Count) { $say += "$(Plural $kept.Count 'clinic') kept the AE title from before: $(@($kept.Keys | Select-Object -First 8) -join ', ')$(if ($kept.Count -gt 8) { " and $(N ($kept.Count - 8)) more" })." }
    [void](Sync-Titles); $say | Select-Object -Unique
}
# The whole window shows the settings as they are now
function Use-Config([bool]$Reload) {
    Show-Live; $b = $script:busyUi; $script:busyUi = $true; try { Show-SortChoices; $ui.ChClinic.IsChecked = $cfg.clinicTag; $script:nameKey = ''; $ui.ScanHow.SelectedIndex = [int]$cfg.full } finally { $script:busyUi = $b }
    Reset-How; $script:edit = $null; Update-Theme; if ($Reload -and $cfg.dicom -and $cfg.mode) { Open-Data }; Update-Page
}
function Import-Parts($f, [string[]]$Keys, [bool]$Replace, [string]$From) {
    $was = "$($cfg.target)|$($cfg.dicom)|$($cfg.work)"; Save-Step "Import of $From"; $say = @(Merge-Import $f $Keys $Replace); if ($Keys -contains 'tags' -and (Get-PartCount 'tags')) { $script:ruleFrom = "the file $From" }; $script:marks = Get-Marks; Use-Config ($was -ne "$($cfg.target)|$($cfg.dicom)|$($cfg.work)" -or $Keys -contains 'clinics'); Save-Config -Now
    Write-AppLog 'info' "Imported from ${From}: $(@($Keys | ForEach-Object { $parts[$_].n }) -join ', ')$(if ($Replace) { '. Replaced what was there' })"; foreach ($x in $say) { Write-AppLog 'warn' $x }; $say
}
# Everything becomes as it was. What has been sent, and where, is never taken back
function Restore-Past([string]$File) {
    $o = [IO.File]::ReadAllText($File) | ConvertFrom-Json; if ($o -isnot [Management.Automation.PSCustomObject]) { throw 'The file has no settings.' }; Save-Step 'Restored earlier settings'; $day = @{}; foreach ($p in $cfg.servers) { foreach ($n in $p.nodes) { $day["$($p.id) $($n.host) $($n.port)"] = $n } }; $log = $cfg.logdir
    foreach ($k in @($cfg.Keys)) { if ('win', 'max', 'known', 'ps7', 'menu', 'team', 'teamdir', 'teamat', 'teamjob', 'clDay', 'rlDay', 'auto', 'crash', 'shared', 'sqlon', 'sqlkind', 'sqlfile', 'sqltags', 'sqlsrv', 'sqldb', 'sqlauth', 'sqluser', 'sqlenc', 'sqltrust' -contains $k) { continue }; $cfg[$k] = $cfgNew[$k]; $v = Get-Field $o $k; if ($null -ne $v) { Set-Value $k $v } }; $ids = @($cfg.known | ForEach-Object { "$(Get-Field $_ 'id')" }); $cfg.known = @($cfg.known) + @((Get-Field $o 'known') | Where-Object { $_ -and $ids -notcontains "$(Get-Field $_ 'id')" }); Limit-Config; Read-Lists; Read-Servers
    foreach ($p in $cfg.servers) { foreach ($n in $p.nodes) { $x = $day["$($p.id) $($n.host) $($n.port)"]; if ($x) { $n.day = $x.day; $n.used = $x.used } } }; $cfg.nodes = @((Get-Pacs).nodes); if ($cfg.logdir -ne $log) { Set-LogPlace $cfg.logdir }; $script:marks = Get-Marks; Use-Config $true; Save-Config -Now; Write-AppLog 'info' "Earlier settings restored: $([IO.Path]::GetFileNameWithoutExtension($File))"
}
# Letters outside ASCII are written as numbers, because the program file has only ASCII
function Get-Code { $k = @($parts.Keys | Where-Object { $_ -ne 'tags' -and (Get-PartCount $_) }); $t = (Get-ExportText $k | ConvertFrom-Json | ConvertTo-Json -Depth 8 -Compress); "`$Preset = @'`r`n$([regex]::Replace($t, '[^\x20-\x7E]', { param($m) '\u{0:x4}' -f [int][char]$m.Value }))`r`n'@" }

# ---------------------------------------------------------------- the Settings page: one tab at a time
$setTabs = [ordered]@{ Folders = 'SpFolders'; Pacs = 'SpPacs'; Titles = 'SpTitles'; Speed = 'SpSpeed'; Storage = 'SpStorage'; Move = 'SpMove'; Program = 'SpProgram' }; $setFrom = ''; $pcEdit = $null
function Get-SetTab { foreach ($k in $setTabs.Keys) { if ($ui["St$k"].IsChecked) { return $k } }; 'Folders' }
foreach ($k in $setTabs.Keys) { $ui["St$k"].Add_Checked({ foreach ($x in $setTabs.Keys) { Set-Vis $ui[$setTabs[$x]] ($this.Name -eq "St$x") }; Update-Page }) }; foreach ($k in $setTabs.Keys) { Set-Vis $ui[$setTabs[$k]] ($k -eq 'Folders') }
# Other pages lead here, and a button leads back
function Show-Settings([string]$Tab, [string]$From = '') { Show-Page 'Settings'; $script:setFrom = $From; $ui["St$Tab"].IsChecked = $true; Update-Page }
$ui.SetBack.Add_Click({ $p = $script:setFrom; $script:setFrom = ''; if ($p) { Show-Page $p } }); $ui.NavSettings.Add_Checked({ $script:setFrom = '' })
$folds = 'FoFiles', 'FoRun', 'FoOut'; foreach ($k in $folds) { $ui[$k].Add_Expanded({ foreach ($x in $folds) { if ($x -ne $this.Name) { $ui[$x].IsExpanded = $false } }; Update-Page }) }
$ui.PSettings.Add_SizeChanged({ $w = $ui.PSettings.ActualWidth; $ui.MvTwo.Columns = $(if ($w -ge 560) { 2 } else { 1 }); $ui.PcAes.Columns = $(if ($w -ge 560) { 2 } else { 1 }); if ($page -eq 'Settings') { Update-Places } })
function Update-SetPage {
    Set-Vis $ui.SetBackP ([bool]$setFrom); if ($setFrom) { $ui.SetBack.Content = "Back to $($ui["Nav$setFrom"].Content)" }
    switch (Get-SetTab) { 'Folders' { Update-Places } 'Pacs' { Update-Pacs } 'Titles' { Show-Titles } 'Speed' { Update-Speed } 'Storage' { Update-Storage } 'Move' { Update-Move } 'Program' { Update-Program } }
}

# ---- Folders
$heavy = 'copies', 'originals', 'sorted', 'unpacked', 'repaired'; $placeRows = [Dm.PlaceRow[]]@(foreach ($x in @('copies', 'Copies', 'Corrected copies. Send uses them'), @('originals', 'Originals', 'Saved before a file is overwritten'), @('sorted', 'Sorted', 'Sorted files'), @('unpacked', 'Unpacked', 'Files from archives'), @('repaired', 'Repaired', 'Files from Repair files. Send uses them'), @('pictures', 'Pictures', 'Images and films from DICOM to image/video'), @('export', 'Export', 'Lists and reports'), @('logdir', 'Log', 'What the program has done')) { $r = New-Object Dm.PlaceRow; $r.Key = $x[0]; $r.Name = $x[1]; $r.About = $x[2]; $r }); $ui.PlaceList.ItemsSource = $placeRows
function Get-Place([string]$k) { if ($cfg[$k]) { $cfg[$k] } else { switch ($k) { 'logdir' { [IO.Path]::Combine($DataDir, 'log') } 'copies' { Sub 'Copies' } 'originals' { Sub 'Originals' } 'sorted' { Sub 'Sorted' } 'unpacked' { Sub 'Unpacked' } 'repaired' { Sub 'Repaired' } 'pictures' { Sub 'Pictures' } 'export' { Sub 'Export' } } } }
# Where a list is saved from the start
function Get-ExportDir { $p = Get-Place 'export'; if ($p -and ($cfg.export -or [Dm.Space]::There($cfg.work))) { try { [void][IO.Directory]::CreateDirectory($p); return $p } catch { } }; if ($cfg.work -and [Dm.Space]::There($cfg.work)) { $cfg.work } else { '' } }
function Get-PathRoom([double]$Taken) { if (-not $script:pathWide) { $t = New-Object Windows.Controls.TextBlock; $t.Style = $win.Resources['Path']; $t.Text = 'm' * 100; $t.Measure((New-Object Windows.Size([double]::PositiveInfinity, 100))); $script:pathWide = $t.DesiredSize.Width / 100 }; [int][Math]::Max(20, [Math]::Floor(($ui.PSettings.ActualWidth - $Taken) / $script:pathWide)) }
function Update-Places {
    $ui.SetMode.Text = @{ read = 'Read-only'; hybrid = 'Edit copies only'; open = 'Full access'; '' = 'Not chosen yet' }[$cfg.mode]; $n = Get-PathRoom 380; $ui.SetDirs.Text = "DICOM folder: $([Dm.Many]::Short("$($cfg.dicom)", $n))$(if ($cfg.work) { "`nRoot folder for what is saved: $([Dm.Many]::Short($cfg.work, $n))" })"; $ui.SetDirs.ToolTip = "$($cfg.dicom)`n$($cfg.work)"
    foreach ($r in $placeRows) { $p = Get-Place $r.Key; $r.Own = [bool]$cfg[$r.Key]; $r.Full = $p; $r.Tip = $(if ($p) { $p } else { $null }); $r.Path = if ($p) { [Dm.Many]::Short($p, (Get-PathRoom $(if ($r.Own) { 330 } else { 165 }))) } elseif ($r.Key -eq 'export') { 'You choose a folder when you save a list' } else { 'Not used in Read-only' }; $r.Can = -not $send -and -not $job -and ([bool]$cfg.work -or 'export', 'logdir' -contains $r.Key) }
    $ui.SetKeep.SelectedIndex = @{ 0 = 0; 12 = 1; 3 = 2; 1 = 3 }[[int]$cfg.logkeep]; $ui.SetKeepD.Text = if ($cfg.logkeep) { 'There is one file for each month. Whole months that are older are deleted when the program starts.' } else { 'One small file for each month. Nothing is deleted.' }
}
# '' when the folder may be used. The disk is asked, so a link, a share or another drive letter to the DICOM folder is found too
function Test-Place([string]$k, [string]$p) {
    if ($p -notmatch '^([A-Za-z]:\\|\\\\[^\\]+\\[^\\]+)') { return 'Choose a whole path, for example D:\Copies.' }
    if ($cfg.dicom -and @(Get-Clash $p @($cfg.dicom)).Count) { return 'The folder and the DICOM folder are inside each other. Choose another one.' }; $e = Test-AutoClash $p; if ($e) { return $e }
    if ($heavy -contains $k) { $o = @($heavy | Where-Object { $_ -ne $k -and (Get-Place $_) }); $l = @($o | ForEach-Object { Get-Place $_ }); if ($l.Count) { $hit = @(Get-Clash $p $l); if ($hit.Count) { $x = $o[$hit[0]]; return "The folder is also used for $(@($placeRows | Where-Object { $_.Key -eq $x })[0].Name). Files with the same name would meet there. Choose another one." } } }
    $e = Wait-For ([Dm.Away]::Write($p, "$($cfg.dicom)", $false)); if ($e.StartsWith('?')) { $e.Substring(1) } elseif ($e) { "The program cannot write in $p. $($e.TrimEnd('.')). $(Get-Advice $e)" } else { '' }
}
function Set-LogPlace([string]$p) {   # '' = where it is from the start. Falls back to that when the folder cannot be used
    $d = [IO.Path]::Combine($DataDir, 'log'); if ($p) { $e = Wait-For ([Dm.Away]::Target($p)) 5; if ($e) { $cfg.logdir = ''; Write-AppLog 'warn' "The log cannot be saved in ${p}: $e"; $p = '' } else { $d = $p } }; [void][IO.Directory]::CreateDirectory($d); $script:LogDir = $d; $book.Dir = $d; $cfg.logdir = $p
}
# Gives '' or why not
function Set-Place([string]$k, [string]$p) {
    if ($send -or $job) { return 'Wait until the job is done, or stop it first.' }; if ($p) { $p = Wait-For ([Dm.Away]::Unc($p.Trim().Trim('"').Replace('/', '\'))); if ($p.Length -gt 3) { $p = $p.TrimEnd('\') }; $e = Test-Place $k $p; if ($e) { return $e } }
    $old = Get-Place $k; if ($k -eq 'logdir') { Set-LogPlace $p } else { $cfg[$k] = $p }; if ($k -eq 'copies') { $script:edit = $null }; Save-Config; Write-AppLog 'info' "Folder for $(@($placeRows | Where-Object { $_.Key -eq $k })[0].Name): $(Get-Place $k)"; Update-Page; ''
}
function Request-Place([string]$k, [string]$p) {
    $old = Get-Place $k; $script:plKey = $k; $script:plTo = $p; $set = { $e = Set-Place $script:plKey $script:plTo; if ($e) { "!$e" } }; if ($p) { $e = Test-Place $k $p; if ($e) { Show-Error $e; return } }
    $t = switch ($k) { 'originals' { 'Originals that are saved there stay there. To put them back you have to choose that folder here again.' } 'unpacked' { 'Images that are unpacked there are left out of the next scan.' } 'copies' { 'Copies that are made already stay there, and Send still uses them.' } 'repaired' { 'Files that are repaired already stay there, and Send still uses them.' } 'logdir' { 'The log so far stays there.' } default { '' } }
    if ($t -and $old -and ($k -eq 'logdir' -or [Dm.Space]::There($old))) { Show-Ask 'Change the folder?' @("From $old", "To $(if ($p) { $p } else { 'the root folder' })", $t) 'Change' $set } else { $e = & $set; if ($e) { Show-Error $e.TrimStart('!') } }
}
$ui.PlaceList.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { param($s, $e) $r = $e.OriginalSource.Tag; if ($r -isnot [Dm.PlaceRow]) { return }; if ($e.OriginalSource.Content -eq 'Follow the root folder') { Request-Place $r.Key '' } else { $p = Select-Folder "Folder for $($r.Name)" $r.Full; if ($p) { Request-Place $r.Key $p } } })
$ui.SetKeep.Add_SelectionChanged({
        if ($busyUi) { return }; $m = @(0, 12, 3, 1)[$ui.SetKeep.SelectedIndex]; if ($m -eq $cfg.logkeep) { return }; $script:keepTo = $m; $n = [Dm.LogKeep]::Old($LogDir, $m, [DateTime]::Now).Count
        $set = { $cfg.logkeep = $script:keepTo; Save-Config; $n = [Dm.LogKeep]::Clean($LogDir, $cfg.logkeep, [DateTime]::Now); Write-AppLog 'info' "The log is kept: $($ui.SetKeep.Text)$(if ($n) { ". $(Plural $n 'old file') deleted" })"; Update-Page }
        if ($n) { Update-Page; Show-Ask "Delete $(Plural $n 'log file')?" @("They are older than what you want to keep, in $LogDir.", 'This cannot be undone.') 'Delete' $set } else { & $set }
    })

# ---- PACS
function Get-NodeText { $n = $nodeRows[0]; if (-not $n.Host) { '' } elseif ($nodeRows.Count -gt 1) { "$($nodeRows.Count) servers that work as one PACS. If one stops, the others take over." } else { "$($n.Host), port $($n.Port)" } }
function Update-PacsLists { $names = @($cfg.servers | ForEach-Object { $_.name }); $i = [Array]::IndexOf(@($cfg.servers | ForEach-Object { $_.id }), $cfg.target); foreach ($k in 'PcWhich', 'SndPacs') { if ((@($ui[$k].ItemsSource) -join '|') -cne ($names -join '|')) { $ui[$k].ItemsSource = $names }; $ui[$k].SelectedIndex = $i; $ui[$k].IsEnabled = -not $send -and -not $job; Set-Vis $ui[$k] ($names.Count -gt 1) } }
function Update-Pacs {
    $free = -not $send; $idle = $free -and -not $job; Update-PacsLists; $many = @($cfg.servers).Count -gt 1; $me = Get-Pacs; Set-Vis $ui.PcOne (-not $many); $ui.PcOne.Text = $me.name; Set-Vis $ui.PcDel $many; foreach ($k in 'PcDel', 'PcAdd', 'PcTest') { $ui[$k].IsEnabled = $idle }
    $two = $nodeRows.Count -gt 1; $ui.PcSrvT.Text = if ($two) { 'Addresses' } else { 'Address' }; $ui.PcSrvD.Text = if ($two) { 'They work as one PACS. If one stops, the others take over.' } else { 'Add more only if the PACS has several addresses that share the load.' }; Set-Vis $ui.SrvShareP $two; $ui.SrvEdit.Tag = [Windows.Visibility]$(if ($two) { 'Visible' } else { 'Collapsed' }); $ui.SrvEdit.DataContext = [Windows.Visibility]$(if ($two -and $cfg.share -eq 2) { 'Visible' } else { 'Collapsed' })
    foreach ($k in 'SrvEdit', 'SrvAe', 'SrvRae', 'SrvAeGo', 'SrvRaeGo', 'SrvShare', 'SrvTls', 'SrvAdd', 'SrvThumb', 'SetTry', 'SetTime') { $ui[$k].IsEnabled = $free }; $ui.SrvRaeD.Text = if ($cfg.one) { 'All images are sent to it.' } elseif ($board.Aes.Count) { "For clinics without their own. $(Plural $board.Aes.Count 'clinic') $(if ($board.Aes.Count -eq 1) { 'has' } else { 'have' }) one, see Send." } else { 'For clinics without their own. Those are written on the Send page.' }
    $ui.SrvTlsD.Text = if ($cfg.tls) { 'The PACS must also use TLS on this port.' } else { 'Images are sent without encryption, so others on the network can read them. Only for a network that you trust.' }; Set-Ink $ui.SrvTlsD $(if ($cfg.tls) { 'Mut' } else { 'Warn' }); Set-Vis $ui.SrvThumb ($cfg.tls -and [bool]$cfg.thumb)
    $n = if ($state) { $state.SentCount } else { 0 }; $ui.PcSent.Text = if (-not $state) { '' } elseif ($n) { "$(Plural $n 'image') from this DICOM folder $(if ($n -eq 1) { 'has' } else { 'have' }) been sent to this PACS." } else { 'Nothing from this DICOM folder has been sent to this PACS.' }; foreach ($x in @('SetTry', 'retries'), @('SetTime', 'timeout')) { if (-not $ui[$x[0]].IsKeyboardFocused) { $ui[$x[0]].Text = "$($cfg[$x[1]])" } }
}
$ui.SrvEdit.ItemsSource = $nodeRows; $ui.SrvEdit.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { param($s, $e) if ($e.OriginalSource.Tag -is [Dm.NodeRow] -and $nodeRows.Count -gt 1) { [void]$nodeRows.Remove($e.OriginalSource.Tag); Save-Nodes; Update-Page } })
foreach ($k in 'PcWhich', 'SndPacs') { $ui[$k].Add_SelectionChanged({ if ($busyUi -or $this.SelectedIndex -lt 0) { return }; Switch-Pacs $cfg.servers[$this.SelectedIndex].id }) }
$ui.PcAdd.Add_Click({ $script:pcEdit = $null; Show-Ask 'Add PACS' @('What do you call it? You fill in the address after this.') 'Add' { param($t) $e = Test-PacsName $t; if ($e) { return "!$e" }; Add-Pacs $t; $ui.SrvEdit.UpdateLayout(); $b = @(Get-Boxes $ui.SrvEdit)[-1]; if ($b) { [void]$b.Focus() } } '' })
$ui.PcName.Add_Click({ $script:pcEdit = Get-Pacs; Show-Ask 'Rename the PACS' @('What has been sent to it is remembered.') 'Rename' { param($t) $e = Test-PacsName $t; if ($e) { return "!$e" }; Rename-Pacs $t } $script:pcEdit.name })
$ui.PcDel.Add_Click({ Show-Ask "Remove $((Get-Pacs).name)?" @('Its address and AE titles leave the settings. Nothing changes in the PACS.', 'If you add the same address again, the program asks whether what was sent still counts.') 'Remove' { Remove-Pacs } })
$ui.PcTest.Add_Click({ $script:onlyFailed = $false; Start-Check $false }); $ui.SrvSet.Add_Click({ Show-Settings 'Pacs' 'Send' }); $ui.SrvThumb.Add_Click({ Show-Ask 'Forget the certificate?' @('After this the certificate of the PACS must be one that Windows trusts.') 'Forget' { $cfg.thumb = ''; Save-Config; Update-Page } }); $ui.SrvTls.Add_Click({ Update-Page })
function Save-Number($Box, [string]$Key, [int]$Low, [int]$High) { $n = 0; if ([int]::TryParse($Box.Text.Trim(), [ref]$n)) { $n = [Math]::Max($Low, [Math]::Min($High, $n)); if ($n -ne $cfg[$Key]) { $cfg[$Key] = $n; Save-Config } }; $Box.Text = "$($cfg[$Key])" }
$ui.SetTry.Add_LostFocus({ Save-Number $ui.SetTry 'retries' 0 20 }); $ui.SetTime.Add_LostFocus({ Save-Number $ui.SetTime 'timeout' 5 600 })
# The card on the Send page. Called by Update-Send
function Update-SendPacs {
    Update-PacsLists; $ok = [bool]$nodeRows[0].Host; $ui.SndPacsT.Text = if (@($cfg.servers).Count -gt 1) { '' } elseif ($ok) { (Get-Pacs).name } else { 'No PACS yet' }; Set-Vis $ui.SndPacsT ([bool]$ui.SndPacsT.Text); $ui.SrvD.Text = if ($ok) { Get-NodeText } else { 'Fill in the address and the AE titles first.' }
    $ui.SrvSet.Content = if ($ok) { 'Change...' } else { 'Add the PACS...' }; $ui.SrvSet.Style = $win.Resources[$(if ($ok) { [Windows.Controls.Button] } else { 'Pri' })]; $ui.SrvTest.IsEnabled = $ok -and -not $send -and -not $job; Set-Vis $ui.SrvAes $ok; $r = $cfg.rae.Trim(); $a = $cfg.ae.Trim()
    $ui.SrvLine.Text = "Sends as $(if ($a) { $a } else { '(no AE title)' }) to $(if ($r) { $r } else { '(no AE title)' })$(if (-not $cfg.one -and $board.Aes.Count) { ', and to the own AE titles below' })."; Set-Vis $ui.SrvPlain (-not $cfg.tls)
    $ui.SrvAdd.IsEnabled = -not $send; Set-Vis $ui.SrvGrid ($ok -and ($nodeRows.Count -gt 1 -or [bool]$send -or [bool]$nodeRows[0].Status))
}

# ---- Speed
function Update-Speed {
    $ui.SetFiles.SelectedIndex = [int]($cfg.files -gt 0); Set-Vis $ui.SetFilesN ($cfg.files -gt 0); if ($cfg.files -and -not $ui.SetFilesN.IsKeyboardFocused) { $ui.SetFilesN.Text = "$($cfg.files)" }; $ui.SetConn.SelectedIndex = [int]($cfg.conn -gt 0); Set-Vis $ui.SetConnN ($cfg.conn -gt 0); if ($cfg.conn -and -not $ui.SetConnN.IsKeyboardFocused) { $ui.SetConnN.Text = "$($cfg.conn)" }; $ui.SetLow.IsChecked = $cfg.low
    foreach ($k in 'SetPs', 'SetGb') { $ui[$k].IsEnabled = -not $send }; if (-not $ui.SetPsN.IsKeyboardFocused) { $ui.SetPsN.Text = $nodeRows[0].PerSecond }; if (-not $ui.SetGbN.IsKeyboardFocused) { $ui.SetGbN.Text = $nodeRows[0].GbDay }
}
$ui.SetFiles.Add_SelectionChanged({ if ($busyUi) { return }; $cfg.files = if ($ui.SetFiles.SelectedIndex) { 32 } else { 0 }; Save-Config; Update-Page }); $ui.SetConn.Add_SelectionChanged({ if ($busyUi) { return }; $cfg.conn = if ($ui.SetConn.SelectedIndex) { 8 } else { 0 }; Save-Config; Update-Page })
$ui.SetFilesN.Add_LostFocus({ $n = 0; if ([int]::TryParse($ui.SetFilesN.Text, [ref]$n) -and $n -gt 0) { $cfg.files = [Math]::Min(128, $n); Save-Config }; Update-Page }); $ui.SetConnN.Add_LostFocus({ $n = 0; if ([int]::TryParse($ui.SetConnN.Text, [ref]$n) -and $n -gt 0) { $cfg.conn = [Math]::Min(64, $n); Save-Config }; Update-Page })
$ui.SetLow.Add_Click({ $cfg.low = [bool]$ui.SetLow.IsChecked; Save-Config })
# The same limit for every server of every PACS
function Save-Limits { $a = $ui.SetPsN.Text.Trim(); $b = $ui.SetGbN.Text.Trim(); foreach ($x in @($a, 'SetPsN'), @($b, 'SetGbN')) { if ($x[0] -and [Dm.NodeRow]::Num($x[0]) -le 0) { $ui[$x[1]].Text = ''; if ($x[1] -eq 'SetPsN') { $a = '' } else { $b = '' } } }; if ($a -eq $nodeRows[0].PerSecond -and $b -eq $nodeRows[0].GbDay) { return }; foreach ($p in $cfg.servers) { foreach ($n in $p.nodes) { $n.ps = $a; $n.gb = $b } }; foreach ($n in $nodeRows) { $n.PerSecond = $a; $n.GbDay = $b } }
foreach ($k in 'SetPsN', 'SetGbN') { $ui[$k].Add_LostKeyboardFocus({ Save-Limits }) }

# ---- Import and export
$pastMore = $false
function Update-Move { Set-Vis $ui.SetMsg ([bool]$ui.SetMsg.Text); $l = @([Dm.Past]::List($pastDir)); $ui.PastD.Text = if ($l.Count) { 'Saved by themselves before every change. What has been sent is not affected.' } else { 'Nothing has been changed yet. The settings are saved here before every change.' }; Set-Vis $ui.PastAll ($l.Count -gt 5); $ui.PastAll.Content = if ($pastMore) { 'Show fewer' } else { "Show all $($l.Count)" }; $ui.PastList.ItemsSource = [Dm.PastRow[]]@($l | Select-Object -First $(if ($pastMore) { 100 } else { 5 })) }
$ui.PastAll.Add_Click({ $script:pastMore = -not $pastMore; Update-Page })
$ui.PastList.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { param($s, $e) $r = $e.OriginalSource.Tag; if ($r -isnot [Dm.PastRow]) { return }; if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }; $script:pastFile = $r.File; Show-Ask "Go back to $($r.When)?" @("All settings become as they were before this change: $($r.What).", 'The settings you have now are saved here too, so you can change your mind.', 'What has been sent is not affected.') 'Restore' { try { Restore-Past $script:pastFile } catch { return '!These settings are damaged and cannot be used.' } } })
# The list of parts in a question. off: not ticked from the start
function New-PartList($Counts, [string[]]$Off, [string]$Note) {
    $script:partRows = @(foreach ($k in $parts.Keys) { if (-not $Counts.Contains($k)) { continue }; $r = New-Object Dm.PartRow; $r.Key = $k; $r.Name = $parts[$k].n; $r.Count = Format-Count $k $Counts[$k]; $r.Can = $Counts[$k] -gt 0; $r.On = $Off -notcontains $k; $r.Changed = [Action] { Update-PartList }; $r }); $s = New-Object Windows.Controls.StackPanel; $script:partAll = New-Object Windows.Controls.CheckBox; $partAll.Content = 'Everything'; $partAll.FontWeight = 'SemiBold'; $partAll.Margin = '0,2,0,8'; $partAll.Add_Click({ $on = [bool]$partAll.IsChecked; foreach ($r in $partRows) { $r.On = $on } }); [void]$s.Children.Add($partAll)
    foreach ($r in $partRows) { $d = New-Object Windows.Controls.DockPanel; $d.Margin = '0,0,0,8'; $t = New-Object Windows.Controls.TextBlock; $t.Text = $r.Count; $t.Style = $win.Resources['D']; [Windows.Controls.DockPanel]::SetDock($t, 'Right'); $c = New-Object Windows.Controls.CheckBox; $c.Content = $r.Name; $c.IsEnabled = $r.Can; $c.DataContext = $r; [void]$c.SetBinding([Windows.Controls.Primitives.ToggleButton]::IsCheckedProperty, 'On'); [void]$d.Children.Add($t); [void]$d.Children.Add($c); [void]$s.Children.Add($d) }
    if ($Note) { $t = New-Object Windows.Controls.TextBlock; $t.Text = $Note; $t.Style = $win.Resources['D']; $t.Margin = '0,2,0,8'; [void]$s.Children.Add($t) }; $s
}
function Update-PartList { $n = @($partRows | Where-Object { $_.On }).Count; $partAll.IsChecked = $n -eq @($partRows | Where-Object { $_.Can }).Count; $ui.AskOk.IsEnabled = $n -gt 0 }
function Get-Ticked { [string[]]@($partRows | Where-Object { $_.On } | ForEach-Object { $_.Key }) }
function Show-Export { [void](Sync-Titles); $n = [ordered]@{}; foreach ($k in $parts.Keys) { $n[$k] = Get-PartCount $k }; $l = New-PartList $n @('tags') 'Changes of tags can have patient data in their lists. Passwords are never in the file.'; Show-Ask 'What do you want to export?' @($l) 'Export...' { $f = Select-Save 'DICOM-Migrator-settings' 'json'; if ($f) { Save-Export $f (Get-Ticked) } else { '!Nothing was saved.' } }; Update-PartList }
function Save-Export([string]$File, [string[]]$Keys) { [Dm.Saver]::Write($File, (Get-ExportText $Keys)); try { [IO.File]::Delete("$File.bak") } catch { }; $ui.SetMsg.Text = "Saved: $File"; Update-Page; Write-AppLog 'info' "Settings exported to ${File}: $(@($Keys | ForEach-Object { $parts[$_].n }) -join ', ')" }
$ui.SetExp.Add_Click({ Show-Export })
function Show-Import([string]$File, [string]$Text) {
    if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }; try { $f = if ($Text) { ConvertTo-Import ($Text | ConvertFrom-Json) } else { Read-Settings $File } } catch { Show-Error $_.Exception.Message; return }; $script:impData = $f; $script:impFrom = [IO.Path]::GetFileName($File); $note = @($(if ($f.n.Contains('access')) { 'Access and folders belong to one computer, so they are not ticked.' }), $(if ($f.n.Contains('tags')) { 'Changes of tags can have patient data. They are only put on the page Change tags.' }) | Where-Object { $_ }) -join ' '
    $s = New-Object Windows.Controls.StackPanel; $s.Margin = '0,4,0,0'; $script:impAdd = New-Object Windows.Controls.ComboBox; foreach ($x in 'Add to what I have', 'Replace what I have, in the parts I tick') { [void]$impAdd.Items.Add($x) }; $impAdd.SelectedIndex = 0; [Windows.Automation.AutomationProperties]::SetName($impAdd, 'How to import'); $script:impD = New-Object Windows.Controls.TextBlock; $impD.Style = $win.Resources['D']; $impD.Margin = '0,6,0,0'
    $say = { $impD.Text = if ($impAdd.SelectedIndex) { 'What you have now in these parts is taken away. It is saved under Earlier settings.' } else { 'The same name is updated. Clinic names that are linked already stay where they are, and clinics keep their AE titles.' } }; $impAdd.Add_SelectionChanged($say); & $say; [void]$s.Children.Add($impAdd); [void]$s.Children.Add($impD)
    Show-Ask "Import from $($script:impFrom)" @((New-PartList $f.n @('access', 'tags') $note), $s) 'Import' { $k = Get-Ticked; if (-not $k.Count) { return '!Choose at least one part.' }; $say = @(Import-Parts $script:impData $k ([bool]$impAdd.SelectedIndex) $script:impFrom | Where-Object { $_ }); $ui.SetMsg.Text = "Imported from $($script:impFrom)."; Update-Page; if ($say.Count) { Show-Ask 'Imported' $say 'OK' $null } }; Update-PartList
}
$ui.SetImp.Add_Click({ if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }; $d = New-Object Microsoft.Win32.OpenFileDialog; $d.Filter = 'Settings and lists (*.json;*.csv)|*.json;*.csv'; if ($d.ShowDialog($win)) { Show-Import $d.FileName } })
$ui.CodeGo.Add_Click({ try { [Windows.Clipboard]::SetText((Get-Code)); $ui.CodeGo.Content = 'Copied' } catch { Show-Error 'The code could not be copied. Try again.' } }); $ui.CodeFold.Add_Expanded({ $ui.CodeGo.Content = 'Copy the code' })

# ---- Program. install.json says where the program was put and which icons were made
$setup = @{ desk = [Environment]::GetFolderPath('Desktop'); menu = [Environment]::GetFolderPath('Programs'); std = [IO.Path]::Combine([Environment]::GetFolderPath('LocalApplicationData'), 'Programs\DICOM Migrator'); file = [IO.Path]::Combine($DataDir, 'install.json'); dir = ''; seen = ''; end = { [Environment]::Exit(0) } }
function Get-LinkTarget([string]$File) { if (-not [IO.File]::Exists($File)) { return '' }; try { (New-Object -ComObject WScript.Shell).CreateShortcut($File).Arguments } catch { '' } }
function Get-Install {   # $null when it is not installed. Icons from an earlier version point to a copy in the settings folder
    $links = @{ desk = [IO.Path]::Combine($setup.desk, 'DICOM Migrator.lnk'); menu = [IO.Path]::Combine($setup.menu, 'DICOM Migrator.lnk') }; $to = ''; if ([IO.File]::Exists($setup.file)) { try { $to = "$(([IO.File]::ReadAllText($setup.file) | ConvertFrom-Json).program)" } catch { } }
    if (-not $to) { $p = [IO.Path]::Combine($DataDir, 'DICOM-Migrator.ps1'); if ([IO.File]::Exists($p) -and @($links.Values | Where-Object { (Get-LinkTarget $_).Contains($p) }).Count) { $to = $p } }; if (-not $to -or -not [IO.File]::Exists($to)) { return $null }
    @{ to = $to; dir = [IO.Path]::GetDirectoryName($to); links = $links; desk = (Get-LinkTarget $links.desk).Contains($to); menu = (Get-LinkTarget $links.menu).Contains($to); version = [Dm.Setup]::VersionOf($to); sha = [Dm.Setup]::ShaOf($to) }
}
function Set-Link([string]$File, [string]$To, [bool]$On) {
    if (-not $On) { if ((Get-LinkTarget $File).Contains($To)) { [IO.File]::Delete($File) }; return }; [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($File)); $l = (New-Object -ComObject WScript.Shell).CreateShortcut($File); $l.TargetPath = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"; $l.Arguments = '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "{0}"' -f $To; $l.WindowStyle = 7; $l.IconLocation = "$env:SystemRoot\System32\imageres.dll,166"; $l.WorkingDirectory = [IO.Path]::GetDirectoryName($To); $l.Save()
}
function Install-Program([string]$Dir, [bool]$Desk, [bool]$Menu) {
    $i = Get-Install; $to = [IO.Path]::Combine($Dir, 'DICOM-Migrator.ps1'); $links = @{ desk = [IO.Path]::Combine($setup.desk, 'DICOM Migrator.lnk'); menu = [IO.Path]::Combine($setup.menu, 'DICOM Migrator.lnk') }; $from = if ($i -and -not (Test-Newer $AppVersion $i.version)) { $i.to } else { $ScriptPath }
    [Dm.Setup]::Put($from, [Dm.Setup]::ShaOf($from), $to); [Dm.Saver]::Write($setup.file, (@{ program = $to } | ConvertTo-Json)); if ($i -and $i.to -ne $to) { foreach ($f in $i.to, [Dm.Setup]::PreviousOf($i.to)) { if ($f -ne $ScriptPath) { [void][Dm.Win]::Delete($f) } }; foreach ($k in 'desk', 'menu') { Set-Link $links[$k] $i.to $false }; if ($i.dir -ne $DataDir) { try { [IO.Directory]::Delete($i.dir) } catch { } } }
    Set-Link $links.desk $to $Desk; Set-Link $links.menu $to $Menu; if ((Test-StartMine -Data) -and $cfg.mode -ne 'read') { Set-StartWin $true }; Write-AppLog 'info' "Installed in $Dir"
}
function Test-Newer([string]$a, [string]$b) { $x = [Dm.Setup]::Parse($a); $y = [Dm.Setup]::Parse($b); $x -and (-not $y -or $x.CompareTo($y) -gt 0) }
$inst = $null; $instSeen = $false
function Update-Install([switch]$Again) {
    if ($Again -or -not $instSeen) { $script:inst = Get-Install; $script:instSeen = $true; $setup.dir = if ($inst) { $inst.dir } else { $setup.std }; $ui.InDesk.IsChecked = -not $inst -or $inst.desk; $ui.InMenu.IsChecked = -not $inst -or $inst.menu }
    $i = $inst; $ui.InT.Text = "DICOM Migrator $AppVersion"; $here = [IO.Path]::GetDirectoryName($ScriptPath); $n = Get-PathRoom 60; $ui.InD.Text = if (-not $i) { "Runs without installation, from $([Dm.Many]::Short($here, $n))" } elseif ($i.to -eq $ScriptPath) { 'Installed for you. No administrator is needed.' } else { "Version $($i.version) is installed. This one runs from $([Dm.Many]::Short($here, $n))" }
    $ui.InPath.Text = [Dm.Many]::Short($setup.dir, (Get-PathRoom 180)); $ui.InPath.ToolTip = $setup.dir; $ch = -not $i -or $i.dir -ne $setup.dir -or $i.desk -ne [bool]$ui.InDesk.IsChecked -or $i.menu -ne [bool]$ui.InMenu.IsChecked; $new = $i -and (Test-Newer $AppVersion $i.version)
    $ui.InGo.Content = if (-not $i) { 'Install...' } elseif ($new) { "Update to $AppVersion..." } elseif ($ch) { 'Save changes...' } else { 'Installed, no changes' }; $ui.InGo.IsEnabled = ($ch -or $new) -and -not $job -and -not $send
}
$ui.InDesk.Add_Click({ Update-Install }); $ui.InMenu.Add_Click({ Update-Install })
$ui.InDir.Add_Click({ $p = Select-Folder 'Where should the program be?' $setup.dir; if (-not $p) { return }; if ([IO.Path]::GetFileName($p) -ne 'DICOM Migrator') { $p = [Dm.Win]::Join($p, 'DICOM Migrator') }; if ($cfg.dicom -and @(Get-Clash $p @($cfg.dicom)).Count) { Show-Error 'The program cannot be in the DICOM folder. Choose another one.'; return }; $e = Test-AutoClash $p; if ($e) { Show-Error $e; return }; $setup.dir = $p; Update-Install })
$ui.InGo.Add_Click({
        if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }; $k = @($(if ($ui.InDesk.IsChecked) { 'an icon on the desktop' }), $(if ($ui.InMenu.IsChecked) { 'one in the Start menu' }) | Where-Object { $_ }) -join ' and '
        Show-Ask "$("$($ui.InGo.Content)".TrimEnd('.'))?" @("The program is saved in $($setup.dir)$(if ($k) { ", with $k" }).", 'Settings and what has been sent stay as they are.') "$(("$($ui.InGo.Content)".TrimEnd('.') -split ' ')[0])" { try { Install-Program $setup.dir ([bool]$ui.InDesk.IsChecked) ([bool]$ui.InMenu.IsChecked) } catch { return "!$($_.Exception.GetBaseException().Message)" }; Update-Install -Again; Update-Page }
    })

# ---- updates. Nothing is installed by itself, and never while a job runs
function Get-ProgramFile { $i = Get-Install; if ($i) { $i.to } else { $ScriptPath } }
$upFound = $null; $upText = ''
function Start-UpdateLook([bool]$Quiet) {
    $s = $cfg.upd; $w = [Dm.UpdateJob]::Wrong($s); if ($w) { if (-not $Quiet) { $script:upText = $w; Update-Page }; return }; $script:upText = 'Looking...'; $j = New-Object Dm.UpdateJob($s, $AppVersion); $j.Title = 'Updates'; $script:upJob = $j; $script:upAt = [DateTime]::UtcNow; [void]$j.Start(); Update-Page
}
# Called every second. An answer that could not be fetched is told on the page and is not an error of the program
function Update-Look {
    $j = $script:upJob; if (-not $j -or $j.Running) { return }; $script:upJob = $null
    if ($j.Error) { $script:upFound = $null; $script:upText = "$(($j.Error -replace '^[A-Za-z]+Exception: ', '').TrimEnd('.'))."; if ($j.Into) { Show-Error $upText }; Write-AppLog 'warn' "Updates: $upText" }
    elseif ($j.Ready) { $script:upText = "Version $($j.Found.Version) is ready."; Request-Update $j.Ready $j.Found.Sha $j.Found.News }
    else { $r = $j.Found; $script:upFound = if ($j.Answer -eq 'newer') { $r } else { $null }; $script:upText = @{ newer = "Version $($r.Version) is available."; same = 'You have the latest version.'; older = "The source has an older version, $($r.Version)." }[$j.Answer]; if ($upFound) { $ui.Ver.Text = "$verText. $($r.Version) is available"; $ui.Ver.ToolTip = 'See Settings, Program' } }
    if ($page -eq 'Settings') { Update-Page }
}
$verText = $ui.Ver.Text; $script:upJob = $null
function Request-Update([string]$File, [string]$Sha, [string]$News) {
    if ($job -or $send) { Show-Error 'A job is running. The program is not updated before it is done.'; return }; $script:upNew = $File; $script:upSha = $Sha; $v = [Dm.Setup]::VersionOf($File); $to = Get-ProgramFile; $l = @("The file is whole and has the right checksum. It replaces $to", 'The version you have now is kept, and you can go back to it. Settings and what has been sent stay.'); if (-not (Test-Newer $v $AppVersion)) { $l += "This is not newer than the version you have, $AppVersion." }; if ($News) { $l += "New:`n$News" }
    Show-Ask "Update to ${v}?" $l 'Update and restart' { if ($job -or $send) { return '!A job is running. Wait until it is done.' }; $to = Get-ProgramFile; try { [Dm.Setup]::Put($script:upNew, $script:upSha, $to) } catch { return "!$($_.Exception.GetBaseException().Message)" }; Write-AppLog 'info' "Updated from $AppVersion to $([Dm.Setup]::VersionOf($to))"; $script:ScriptPath = $to; $script:upFound = $null; Restart-Program }
}
# A file that somebody sent. The checksum is read from a file beside it, or pasted
function Open-Update([string]$File) {
    if ($job -or $send) { Show-Error 'A job is running. The program is not updated before it is done.'; return }; $v = [Dm.Setup]::VersionOf($File); if (-not $v) { Show-Error 'The file is not DICOM Migrator. It is not used.'; return }; $script:upNew = $File; $s = ''; if ([IO.File]::Exists("$File.sha256")) { $s = ([IO.File]::ReadAllText("$File.sha256").Trim() -split '\s')[0] }
    if ($s) { $e = [Dm.Setup]::Check([IO.File]::ReadAllBytes($File), $s, ''); if ($e) { Write-AppLog 'warn' "$File. $e"; Show-Error "$e."; return }; Request-Update $File $s ''; return }
    Show-Ask "Version $v" @('Paste the checksum (SHA-256) that you got together with the file. The file is only used if they match.') 'Check' { param($t) $t = ($t -replace '[\s:-]', ''); if (-not [Dm.Setup]::IsSha($t)) { return '!A checksum has 64 characters, 0 to 9 and A to F.' }; $e = [Dm.Setup]::Check([IO.File]::ReadAllBytes($script:upNew), $t, ''); if ($e) { Write-AppLog 'warn' "$($script:upNew). $e"; return "!$e." }; Request-Update $script:upNew $t '' } ''
}
$ui.UpFile.Add_Click({ $d = New-Object Microsoft.Win32.OpenFileDialog; $d.Filter = 'DICOM Migrator (*.ps1)|*.ps1'; if ($d.ShowDialog($win)) { Open-Update $d.FileName } })
$ui.UpGo.Add_Click({ Save-Source; if ($upFound) { if ($job -or $send) { Show-Error 'A job is running. The program is not updated before it is done.'; return }; $j = New-Object Dm.UpdateJob($cfg.upd, $AppVersion); $j.Into = [IO.Path]::Combine($DataDir, 'update'); $script:upText = 'Fetching...'; $script:upJob = $j; [void]$j.Start(); Update-Page } else { Start-UpdateLook $false } })
function Save-Source { $t = $ui.UpSrc.Text.Trim().Trim('"'); if ($t -eq $cfg.upd) { return }; $w = if ($t) { [Dm.UpdateJob]::Wrong($t) } else { '' }; $script:upFound = $null; $ui.Ver.Text = $verText; if ($w) { $script:upText = $w } else { $cfg.upd = $t; $script:upText = ''; Save-Config }; Update-Page }
$ui.UpSrc.Add_LostFocus({ Save-Source }); $ui.UpSrc.Add_KeyDown({ if ($_.Key -eq 'Return') { $_.Handled = $true; Save-Source; Start-UpdateLook $false } }); $ui.UpDir.Add_Click({ $p = Select-Folder 'Folder with new versions' $cfg.upd; if ($p) { $ui.UpSrc.Text = $p; Save-Source } }); $ui.UpAuto.Add_Click({ $cfg.updauto = [bool]$ui.UpAuto.IsChecked; Save-Config })
$ui.UpBack.Add_Click({ if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }; $to = Get-ProgramFile; Show-Ask "Go back to $([Dm.Setup]::VersionOf([Dm.Setup]::PreviousOf($to)))?" @('The program restarts. The version you have now is kept, so you can change back.') 'Go back' { $to = Get-ProgramFile; try { [Dm.Setup]::Back($to) } catch { return "!$($_.Exception.GetBaseException().Message)" }; Write-AppLog 'info' "Went back from $AppVersion to $([Dm.Setup]::VersionOf($to))"; $script:ScriptPath = $to; Restart-Program } })
function Update-Program {
    Update-Install; Update-Starting; $busy = [bool]$script:upJob; $ui.UpT.Text = if ($upText) { $upText } else { 'The program is never updated by itself.' }; $ui.UpGo.Content = if ($upFound) { "Update to $($upFound.Version)..." } else { 'Check for updates' }; $ui.UpGo.Style = $win.Resources[$(if ($upFound) { 'Pri' } else { [Windows.Controls.Button] })]; $ui.UpGo.IsEnabled = -not $busy; $ui.UpFile.IsEnabled = -not $busy -and -not $job -and -not $send
    if (-not $ui.UpSrc.IsKeyboardFocused -and -not ($upText -and [Dm.UpdateJob]::Wrong($ui.UpSrc.Text))) { $ui.UpSrc.Text = $cfg.upd }; $ui.UpAuto.IsChecked = $cfg.updauto; $old = [Dm.Setup]::VersionOf([Dm.Setup]::PreviousOf((Get-ProgramFile))); Set-Vis $ui.UpBack ([bool]$old); $ui.UpBack.Content = "Go back to $old..."
    Update-SharedCard; if ($ui.FoFiles.IsExpanded) { $ui.HomeList.ItemsSource = [Dm.PlaceRow[]]@(Get-Homes) }
    if ($ui.FoRun.IsExpanded) {
        $now7 = $PSVersionTable.PSVersion.Major -ge 7; $has = [bool](Find-Pwsh); $ui.SetPs7T.Text = if ($now7) { "The program runs in PowerShell $($PSVersionTable.PSVersion)" } else { "The program runs in Windows PowerShell $($PSVersionTable.PSVersion.Major).$($PSVersionTable.PSVersion.Minor)" }; $ui.SetPs7D.Text = if ($has) { 'PowerShell 7 has a newer .NET. It can be a little faster when the disk is not the limit.' } else { 'PowerShell 7 is not installed. It is optional and can be a little faster when the disk is not the limit.' }; $ui.SetPs7.Content = if ($now7) { 'Turn off' } elseif ($has) { 'Turn on' } else { 'Install...' }
        $ui.SetAdminT.Text = if ($IsAdmin) { 'The program runs as administrator' } else { 'The program runs as an ordinary user' }; Set-Vis $ui.SetAdmin (-not $IsAdmin)
    }
    if ($ui.FoOut.IsExpanded) { $ui.OutD.Text = if ($inst) { 'The settings and what is known to be sent stay on the computer.' } else { 'The program is not installed.' }; $ui.OutGo.IsEnabled = [bool]$inst -and -not $job -and -not $send; $ui.OutAll.IsEnabled = -not $job -and -not $send }
}
function Get-Homes {
    $n = Get-PathRoom 170; foreach ($x in @('Program', "Version $AppVersion", [IO.Path]::GetDirectoryName((Get-ProgramFile))), @('Settings and status', 'Settings, list of files, what has been sent', $DataDir), @('Database', 'The built-in database', $(if ($cfg.sqlon -and $cfg.sqlkind -eq 1) { [IO.Path]::GetDirectoryName((Get-SqlFile)) })), @('Log', 'One file for each month', $LogDir), @('Work folder', 'Copies, saved originals, sorted files and lists', $cfg.work)) { if (-not $x[2]) { continue }; $r = New-Object Dm.PlaceRow; $r.Name = $x[0]; $r.About = $x[1]; $r.Full = $x[2]; $r.Tip = $x[2]; $r.Path = [Dm.Many]::Short($x[2], $n); $r.Can = -not [Dm.Space]::Lost($x[2]); $r }
}
$ui.HomeList.AddHandler([Windows.Controls.Primitives.ButtonBase]::ClickEvent, [Windows.RoutedEventHandler] { param($s, $e) if ($e.OriginalSource.Tag -is [Dm.PlaceRow]) { [void][Dm.Away]::Start((New-Object Diagnostics.ProcessStartInfo('explorer.exe', "`"$($e.OriginalSource.Tag.Full)`""))) } })
$ui.SetAdmin.Add_Click({ Restart-Program -Admin })
$ui.SetPs7.Add_Click({ if ($PSVersionTable.PSVersion.Major -ge 7) { $cfg.ps7 = $false; Restart-Program } elseif (Find-Pwsh) { $cfg.ps7 = $true; Restart-Program } else { Show-Ask 'Install PowerShell 7?' @('It is downloaded from Microsoft with winget. Windows PowerShell stays as it is.', 'Turn it on here when the installation is done.') 'Install' { try { Start-Process winget.exe -ArgumentList 'install --id Microsoft.PowerShell --source winget' } catch { return '!winget is not available on this computer. Install PowerShell 7 from Microsoft instead.' } } } })

# ---- uninstall. The list on the screen is the list that is used
function Get-Removal([bool]$All) {
    $r = New-Object Dm.Removal(, [string[]]@(@($cfg.dicom, $cfg.copies, $cfg.originals, $cfg.sorted, $cfg.unpacked, $cfg.moved, $cfg.repaired, $cfg.pictures) + @(if ($cfg.work) { foreach ($n in 'Copies', 'Originals', 'Sorted', 'Unpacked', 'Repaired', 'Repaired from other folders', 'Fixed', 'Edited', 'Moved', 'New image IDs', 'Pictures') { Sub $n } }) | Where-Object { $_ })); $i = Get-Install
    if ($i) { foreach ($f in $i.to, [Dm.Setup]::PreviousOf($i.to)) { $r.File($f) }; foreach ($k in 'desk', 'menu') { if ($i[$k]) { $r.File($i.links[$k]) } }; $r.File($setup.file); if ($i.dir -ne $DataDir) { $r.Folders.Add($i.dir) } }
    if ((Test-StartMine) -and ($All -or $i)) { $r.File((Get-StartFile)) }
    if ($All) { if ($cfg.logdir) { foreach ($f in [IO.Directory]::GetFiles($cfg.logdir)) { if ([Dm.LogKeep]::Mine([IO.Path]::GetFileName($f))) { $r.File($f) } } }; $r.Data($DataDir); if ($cfg.sqlfile) { foreach ($x in '', '-wal', '-shm') { $r.File("$($cfg.sqlfile)$x") } } }; $r
}
function Request-Remove([bool]$All) {
    if ($job -or $send) { Show-Error 'Wait until the job is done, or stop it first.'; return }; if ($All) { Save-Config -Now; $book.Wait(2000) }; $r = Get-Removal $All; $script:rmAll = $All; $t = New-Object Windows.Controls.TextBlock; $t.Style = $win.Resources['D']; $t.Margin = '0,0,0,10'; $t.Text = @($r.Lines()) -join "`n"; $every = $null; if ($t.Text -match '(?m) \.\.\.$') { $t.Margin = '0,0,0,4'; $every = New-Object Windows.Controls.Button; $every.Style = $win.Resources['Link']; $every.Content = "Show all $(N $r.Files.Count) files"; $every.HorizontalAlignment = 'Left'; $every.Margin = '0,0,0,10'; $every.Tag = @($t, (@($r.Files) -join "`n")); $every.Add_Click({ param($b) $b.Tag[0].Text = $b.Tag[1]; $b.Visibility = 'Collapsed' }) }; $l = @($(if ($All) { 'This disappears. It cannot be undone:' } else { 'This disappears:' }), $t, $every) + @($(if ($All) { "What has been sent is forgotten, so a new installation would send all images again. Corrections are forgotten too, so make them again before you send. $(Size $r.Size) in all." } else { 'Settings, log and what has been sent stay.' }), $(if (Test-StartMine) { 'It does not start with Windows any more.' }), "DICOM files, copies and saved originals stay$(if ($cfg.work) { ", with everything else in $($cfg.work)" })."); if ($All -and $r.Kept.Count) { $l += "Not made by the program, so it stays: $(@($r.Kept | Select-Object -First 5) -join ', ')$(if ($r.Kept.Count -gt 5) { " and $($r.Kept.Count - 5) more" })" }
    if ($All) { $l += 'Write REMOVE to go on:' }; if (-not $All) { Show-Ask 'Uninstall the program?' $l 'Uninstall' { Remove-Program $false } } else { Show-Ask 'Remove everything?' $l 'Remove everything' { param($t) if ($t.Trim() -ne 'REMOVE') { return '!Write REMOVE in the box to go on.' }; Remove-Program $true } '' }
}
function Remove-Program([bool]$All) {
    if ($job -or $send) { return '!Wait until the job is done.' }; $r = Get-Removal $All
    if (-not $All) { Write-AppLog 'info' 'Uninstalled'; $left = @($r.Run([IO.Path]::GetTempPath())); Update-Install -Again; Update-Page; Show-Ask 'The program is uninstalled' @($(if ($left.Count) { "These could not be deleted: $($left -join ', ')" }), 'This window works until you close it.') 'OK' $null; return }
    Close-Auto; Stop-Life; $script:gone = $true; if ($timer) { $timer.Stop() }; $script:dirtyAt = 0; [void]$saver.Wait(5000); if ($state) { $state.Dispose(); $script:state = $null }; $script:cat = $null; $book.Wait(2000); Unlock-Data; $left = @($r.Run([IO.Path]::GetTempPath())); if ($left.Count) { Start-Sleep -Milliseconds 300; $left = @((Get-Removal $true).Run([IO.Path]::GetTempPath())) }
    Show-Ask 'Everything is removed' @($(if ($left.Count) { "These could not be deleted: $($left -join ', ')" }), 'The program closes now.') 'Close' { & $setup.end }
}
$ui.OutGo.Add_Click({ Request-Remove $false }); $ui.OutAll.Add_Click({ Request-Remove $true })

# ---------------------------------------------------------------- when the program starts
foreach ($k in 'SrvAe', 'SrvRae') { $ui[$k].Add_LostFocus({ [void](Sync-Titles) }) }
Read-Servers; Show-Live; if (-not $cfg.pacs -and @($cfg.servers).Count -eq 1 -and -not @($cfg.known | Where-Object { $_ }).Count) { $cfg.pacs = Get-PacsAt; Save-Pacs }
$marks = Get-Marks; if ([IO.File]::Exists($CfgFile)) { try { $savedText = [IO.File]::ReadAllText($CfgFile) } catch { } }
if ($cfg.logkeep) { $n = [Dm.LogKeep]::Clean($LogDir, $cfg.logkeep, [DateTime]::Now); if ($n) { Write-AppLog 'info' "$(Plural $n 'old log file') deleted" } }
if ($cfg.updauto -and $cfg.upd -and -not $Test) { Start-UpdateLook $true }
