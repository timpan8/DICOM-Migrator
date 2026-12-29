# ---------------------------------------------------------------- troubleshoot PACS
$tr = @{ node = $null; tls = $false; thumb = ''; job = $null; busy = $false; list = @(); names = @(); own = $false }; $ui.TrPort.Text = '104'; $trEmpty = (New-Object Dm.TroubleJob '', 104, $false, '', '', '', $null).Steps; $ui.TrSteps.ItemsSource = $trEmpty
# The servers of the other saved PACS. The same objects as long as nothing about them has changed
$trOther = @{}
function Get-TroubleNodes {
    $l = @($nodeRows | Where-Object Host); foreach ($p in $cfg.servers) { if ($p.id -ceq $cfg.target) { continue }; $i = -1; foreach ($n in $p.nodes) { $i++; if (-not "$($n.host)") { continue }; $k = "$($p.id)|$i"; $r = $trOther[$k]; if (-not $r -or $r.Host -cne "$($n.host)" -or $r.Port -cne "$($n.port)") { $r = New-Object Dm.NodeRow; $r.Host = "$($n.host)"; $r.Port = "$($n.port)"; $trOther[$k] = $r }; $l += $r } }; , $l
}
function Get-TroublePacs($Node) { foreach ($k in $trOther.Keys) { if ([object]::ReferenceEquals($trOther[$k], $Node)) { $x = $k.Split('|'); return @{ p = (Get-Pacs $x[0]); i = [int]$x[1] } } } }
function Get-TroubleAe { $o = Get-TroublePacs $tr.node; if ($o) { return "$($o.p.rae)".Trim() }; $a = $cfg.rae.Trim(); if (-not $a) { $a = "$(@($clinicRows | Where-Object { $_.Ae -and $_.On } | Select-Object -First 1 | ForEach-Object Ae)[0])" }; $a }
# A new choice makes the old answer wrong
function Clear-Trouble { if ($tr.job) { $tr.job.Stop = $true }; $looks.Remove('trouble'); $tr.job = $null; $tr.busy = $false; $ui.TrSteps.ItemsSource = $trEmpty; $ui.TrMsg.Text = '' }
function Update-Trouble {
    $l = Get-TroubleNodes; $o = Get-TroublePacs $tr.node; if (-not $tr.own -and ($null -eq $tr.node -or $l -notcontains $tr.node)) { $tr.node = if ($l.Count) { $l[0] } else { $null } }; if (-not $l.Count) { $tr.own = $true }
    $many = @($cfg.servers).Count -gt 1; $names = @($l | ForEach-Object { $x = Get-TroublePacs $_; "$(if ($many) { "$($(if ($x) { $x.p } else { Get-Pacs }).name): " })$($_.Host), port $($_.Port)" }) + 'Another address'; if (($names -join '|') -cne ($tr.names -join '|')) { $tr.names = $names; $ui.TrWhich.ItemsSource = $names }; $tr.list = $l; $ui.TrWhich.SelectedIndex = if ($tr.own) { $l.Count } else { [Array]::IndexOf($l, $tr.node) }
    Set-Vis $ui.TrOwn $tr.own; Set-Vis $ui.TrWhich ($l.Count -gt 0); $ae = Get-TroubleAe; $ui.TrWho.Text = if ($tr.own) { 'No images are sent.' } else { "Calls $(if ($ae) { $ae } else { 'the PACS' }) as $(if ($o) { $o.p.ae } else { $cfg.ae })$(if ($(if ($o) { $o.p.tls } else { $cfg.tls })) { ', with TLS' }). No images are sent." }
    $ui.TrWhich.IsEnabled = -not $tr.busy; $ui.TrOwn.IsEnabled = -not $tr.busy; $ui.TrGo.Content = if ($tr.busy) { 'Stop' } elseif ($tr.job) { 'Check again' } else { 'Check' }; $r = if ($tr.job -and -not $tr.busy) { $tr.job.Result }; $ui.TrSave.IsEnabled = [bool]$r; Set-Vis $ui.TrRes ($tr.busy -or [bool]$r); Set-Vis $ui.TrFix ($r -and [bool]$r.Fix)
    if ($r) {
        $ui.TrHead.Text = $r.Head; $ui.TrDo.Text = $r.Do; $ui.TrIcon.Text = [string][char]@{ ok = 0xE73E; warn = 0xE7BA; bad = 0xE783 }[$r.Level]; Set-Ink $ui.TrIcon @{ ok = 'Good'; warn = 'Warn'; bad = 'Err' }[$r.Level]
        if ($r.Fix) { $ui.TrFix.Content = @{ port = "Use port $($r.Port)"; tls = 'Turn on TLS'; plain = 'Turn off TLS'; cert = 'Trust it' }[$r.Fix] + $(if ($r.Thumb) { '...' }); $ui.TrFix.IsEnabled = $tr.own -or [bool]$o -or -not $send; if (-not $ui.TrFix.IsEnabled) { $ui.TrMsg.Text = 'Stop the sending before you change this.' } }
    } elseif ($tr.busy) { $ui.TrHead.Text = 'Checking...'; $ui.TrDo.Text = 'This takes at most 15 seconds.'; $ui.TrIcon.Text = [string][char]0xE9D9; Set-Ink $ui.TrIcon 'Acc' }
}
function Start-Trouble {
    if ($tr.own) { $h = $ui.TrHost.Text.Trim(); $p = $ui.TrPort.Text.Trim(); $ae = $ui.TrAe.Text.Trim(); if ($h -match '^([^:]+):(\d{1,5})$') { $h = $Matches[1]; $p = $Matches[2]; $ui.TrHost.Text = $h; $ui.TrPort.Text = $p }; $tls = $tr.tls; $thumb = $tr.thumb } else { $h = $tr.node.Host; $p = $tr.node.Port; $ae = Get-TroubleAe; $tls = $cfg.tls; $thumb = $cfg.thumb; $o = Get-TroublePacs $tr.node; if ($o) { $tls = [bool]$o.p.tls; $thumb = "$($o.p.thumb)" } }
    $n = 0; if (-not $h -or $h -match '[\s/\\]') { Show-Error 'Write the address of the PACS, for example pacs01 or 192.0.2.10.'; return }; if (-not [int]::TryParse($p, [ref]$n) -or $n -lt 1 -or $n -gt 65535) { Show-Error 'Fill in a port. PACS usually use 104 or 11112.'; return }
    Clear-Trouble; $j = New-Object Dm.TroubleJob $h, $n, $tls, $thumb, $(if ($o) { "$($o.p.ae)".Trim() } else { $cfg.ae.Trim() }), $ae, $cat; $tr.job = $j; $tr.busy = $true; $ui.TrSteps.ItemsSource = $j.Steps
    Start-Look 'trouble' $j { param($j) $tr.busy = $false; [void]$book.Drain($j.Log, 100); if (-not $tr.own -and $tr.node) { $tr.node.Status = if ($j.Result.Level -eq 'bad') { $j.Result.Head } else { 'Ready' } }; if ($page -eq 'Trouble') { Update-Page } }; Update-Page
}
# From a server that does not work, straight to the answer
function Show-Trouble($Node) { if (-not $tr.busy -or $tr.node -ne $Node) { Clear-Trouble; $tr.own = $false; $tr.node = $Node }; Show-Page 'Trouble'; if (-not $tr.busy) { Start-Trouble } }
function Get-SickNodes { $nodeRows | Where-Object { $_.Host -and $_.Status -and $_.Status -ne 'Ready' -and $_.Status -notmatch ' sent$' } }
function Get-WhyText { $n = @(Get-SickNodes); if ($nodeRows.Count -gt 1) { "Find out why $($n[0].Host), port $($n[0].Port) does not work..." } else { 'Find out why...' } }
function Update-TroubleLink { $n = @(Get-SickNodes); Set-Vis $ui.SrvWhy ($n.Count -gt 0); if ($n.Count) { $ui.SrvWhy.Content = Get-WhyText } }
function New-TroubleLink { $n = @(Get-SickNodes); if ($n.Count) { $b = New-Object Windows.Controls.Button; $b.Style = $win.Resources['Link']; $b.HorizontalAlignment = 'Left'; $b.Margin = '18,0,0,0'; $b.Content = Get-WhyText; $b.Tag = $n[0]; $b.Add_Click({ $x = $this.Tag; Close-Ask; Show-Trouble $x }); $b } }
function Set-TroubleFix {
    $r = $tr.job.Result; if ($tr.own) { $ui.TrPort.Text = "$($r.Port)"; $tr.tls = $r.Tls; if ($r.Thumb) { $tr.thumb = $r.Thumb } }
    elseif ($o = Get-TroublePacs $tr.node) { $n = $o.p.nodes[$o.i]; $n.port = "$($r.Port)"; $tr.node.Port = "$($r.Port)"; $o.p.tls = $r.Tls; if ($r.Thumb) { $o.p.thumb = $r.Thumb }; Save-Config }
    else { if ($send) { return '!Stop the sending first.' }; $tr.node.Port = "$($r.Port)"; $cfg.tls = $r.Tls; $ui.SrvTls.IsChecked = $r.Tls; if ($r.Thumb) { $cfg.thumb = $r.Thumb }; Save-Config }
    Write-AppLog 'info' "Changed after troubleshooting: port $($r.Port), $(if ($r.Tls) { 'TLS' } else { 'no TLS' })$(if ($r.Thumb) { ", trusted certificate $($r.Thumb)" })"; Start-Trouble
}
$ui.TrFix.Add_Click({
        $r = $tr.job.Result; $all = -not $tr.own -and -not (Get-TroublePacs $tr.node) -and $nodeRows.Count -gt 1 -and $r.Tls -ne $cfg.tls
        if ($r.Thumb) { Show-Ask 'Trust this certificate?' @($r.Cert, (($r.Thumb -replace '(..)(?!$)', '$1:')), 'Compare the fingerprint with the person who looks after the PACS. If it is not the same, somebody else may be answering.', $(if (-not $tr.own -and $cfg.thumb) { 'It replaces the certificate you trusted before.' }), $(if ($all) { 'TLS is turned on for all your servers.' })) 'Trust and use it' { Set-TroubleFix } }
        elseif ($all) { Show-Ask "$($ui.TrFix.Content)?" @("TLS is turned $(if ($r.Tls) { 'on' } else { 'off' }) for all your servers.") 'Change' { Set-TroubleFix } } else { $e = Set-TroubleFix; if ($e -is [string]) { Show-Error $e.TrimStart('!') } }
    })
$ui.TrWhich.Add_SelectionChanged({ if ($busyUi -or $ui.TrWhich.SelectedIndex -lt 0) { return }; Clear-Trouble; $i = $ui.TrWhich.SelectedIndex; $tr.own = $i -ge $tr.list.Count; $tr.node = if ($tr.own) { $null } else { $tr.list[$i] }; Update-Page; if ($tr.own) { [void]$ui.TrHost.Focus() } })
foreach ($k in 'TrHost', 'TrPort', 'TrAe') { $ui[$k].Add_KeyDown({ if ($_.Key -eq 'Return') { $_.Handled = $true; Invoke-Click $ui.TrGo } }) }; $ui.TrHost.Add_TextChanged({ $tr.tls = $false; $tr.thumb = '' })
$ui.TrGo.Add_Click({ if ($tr.busy) { Clear-Trouble; $ui.TrMsg.Text = 'Stopped.'; Update-Page } else { Start-Trouble } }); $ui.SrvWhy.Add_Click({ $n = @(Get-SickNodes); if ($n.Count) { Show-Trouble $n[0] } })
function Save-Trouble([string]$File) { try { [IO.File]::WriteAllText($File, $tr.job.Report()); $ui.TrMsg.Text = "Saved: $File" } catch { Show-Error $_.Exception.Message } }
$ui.TrSave.Add_Click({ $f = Select-Save 'pacs-report' 'txt'; if ($f) { Save-Trouble $f } })
