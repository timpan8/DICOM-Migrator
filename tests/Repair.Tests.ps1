# Repair files: makes an archive with damage of many kinds, repairs it, sends it to the small test PACS and checks every byte. Works in Windows PowerShell 5.1 and PowerShell 7.
param([string]$Work = (Join-Path $env:TEMP 'dm-repair-test'), [int]$Port = 22510, [string]$Only = '', [string]$Crash = '', [int]$Fuzz = 600)
. "$PSScriptRoot\Own.ps1" -OwnEmpty -OwnChild:([bool]$Crash)
$ErrorActionPreference = 'Stop'; . "$PSScriptRoot\RepairLoad.ps1"
$script:ok = 0; $script:bad = 0; $script:name = ''; $hd = New-Object Dm.Head
function Is($what, $got, $want) { if ("$got" -ceq "$want") { $script:ok++ } else { $script:bad++; Write-Host "FAIL $script:name, $what`: got '$got', want '$want'" -ForegroundColor Red } }
function Run($j, $sec = 120, [switch]$May) { [void]$j.Start(); if (-not $j.Join($sec * 1000)) { $j.Stop = $true; throw "$($j.Title) did not finish: $($j.Done) of $($j.Total)" }; if ($j.Error -and -not $May) { throw $j.Error }; $j }
function Logs($j) { $l = ''; $r = @(); while ($j.Log.TryDequeue([ref]$l)) { $r += $l }; $r -join "`n" }
function List($l) { $r = New-Object 'Collections.Generic.List[Dm.Rec]'; foreach ($x in $l) { $r.Add($x) }; , $r }
function Dict($t) { $d = New-Object 'Collections.Generic.Dictionary[string,string]'; foreach ($k in $t.Keys) { $d[$k] = $t[$k] }; , $d }
function Put($p, [byte[]]$b) { [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($p)); [IO.File]::WriteAllBytes($p, $b) }
function Sum($p) { $s = [Security.Cryptography.SHA256]::Create(); try { [BitConverter]::ToString($s.ComputeHash([IO.File]::ReadAllBytes($p))) } finally { $s.Dispose() } }
function Sums($d) { $o = @{}; foreach ($f in [IO.Directory]::GetFiles($d, '*', 'AllDirectories')) { if ($f -like '*.dmroot') { continue }; $o[$f.Substring($d.Length)] = Sum $f }; $o }
function Same($a, $b) { if ($a.Count -ne $b.Count) { return "$($a.Count) and $($b.Count) files" }; foreach ($k in $a.Keys) { if ($a[$k] -ne $b[$k]) { return "$k differs" } }; 'same' }
function Tag($p, $t) { [void]$hd.Load([string]$p); $hd.Str([uint32]$t) }
# A place of its own for every test: in, home, repaired
function New-Place($n) { $script:in = "$Work\$n\in"; $script:hm = "$Work\$n\home"; $script:rp = "$Work\$n\repaired"; $script:sv = "$Work\$n\saved"; [void](New-Item -ItemType Directory $in, $hm -Force); if ($script:st) { $script:st.Dispose() }; $script:st = New-Object Dm.State $hm, 'x' }
function Again { $script:st.Dispose(); $script:st = New-Object Dm.State $hm, 'x' }
function Scan($old = $null, [switch]$May, [switch]$Full) { $s = New-Object Dm.Scanner($in, $hm, [bool]$Full, $old); $s.St = $st; $s = Run $s -May:$May; if ($May) { return $s }; $st.Apply($s.Result); , $s.Result }
function Repair($c, $l = $null, [switch]$Over, [switch]$May, $end = '.dcm') { if ($null -eq $l) { $l = $c.Where('repair') }; $j = New-Object Dm.RepairJob $c, $st, (List $l), $rp, ([bool]$Over), $sv; $j.MayOverwrite = [bool]$Over; $j.End = $end; $j = Run $j -May:$May; $script:log = Logs $j; $j }
function Named($c, $n) { $c.Files | Where-Object { $_.Name -eq $n } }
function To-Send($c) { , (List ($c.Files | Where-Object { $_.Ok -and -not $_.Dup -and -not $_.Sent -and -not $_.Need -and -not $_.Kept })) }
function Send($c) { $t = New-Object Dm.Target; $t.Calling = 'MIGRATOR'; $t.Timeout = 5; $t.Retries = 1; $t.RetrySeconds = 1; $t.Nodes.Add([Dm.Node]::Make('127.0.0.1', $Port, 50, 0, 0, 0)); $j = New-Object Dm.Sender($t, (To-Send $c), (Dict @{}), 'KLINIK01', $in, $st); Run $j 60 }
function Edit($c, $l, [switch]$Over) { $r = New-Object 'Collections.Generic.List[Dm.Rule]'; $r.Add([Dm.Rule]::Make([uint32]0x00100020, 'set', '', 'NEW-ID')); $j = New-Object Dm.EditJob((List $l), $r, $null, $in, "$(Split-Path $hm)\changed", [bool]$Over, $false, $st); $j.MayOverwrite = $true; $j.AllRules = $true; $j = Run $j; $st.Apply($c); $j }
function Test($n, [scriptblock]$b) { if ($Only -and $n -notlike "*$Only*") { return }; $script:name = $n; $pacs.Reset(); $w = [Diagnostics.Stopwatch]::StartNew(); try { New-Place ($n -replace '\W', '_'); & $b } catch { $script:bad++; Write-Host "FAIL $n`: $_ $($_.ScriptStackTrace)" -ForegroundColor Red }; Write-Host ('{0,6:n1} s  {1}' -f $w.Elapsed.TotalSeconds, $n) }
if ($Crash) { $in = "$Work\in"; $hm = "$Work\home"; $rp = "$Work\repaired"; $sv = "$Work\saved"; $st = New-Object Dm.State $hm, 'x'; $c = Scan; [IO.File]::WriteAllText("$Work\ready", ''); [void](Repair $c $null -Over:($Crash -eq 'over')); [IO.File]::WriteAllText("$Work\done", ''); return }
if (Test-Path -LiteralPath $Work) { Remove-Item -LiteralPath $Work -Recurse -Force }; [void](New-Item -ItemType Directory $Work); $pacs = New-Object Dm.TestPacs $Port; $set = Damaged
function Fill-In { foreach ($x in $set) { Put "$in\$($x.Name)" $x.Bytes } }

Test 'what is wrong with every kind of file' {
    Fill-In; $c = Scan; $j = Run (New-Object Dm.LookJob $c, $null)
    foreach ($x in $set) { $r = Named $c $x.Name; $p = ''; $can = $false; if ([Dm.LookJob]::Wanted($r)) { $f = [Dm.LookJob]::Simple($r); if (-not $f) { $f = $j.Found[$r] }; $p = $f.Problem; $can = $f.Can; Is "$($x.Name) says why or what" (($f.Can -and $f.After.Length -gt 0) -or (-not $f.Can -and $f.Why.Length -gt 0)) $true }; Is $x.Name "$p $can" "$($x.Problem) $($x.Can)" }
}
Test 'repairs everything that can be repaired' {
    Fill-In; $was = Sums $in; $c = Scan; $j = Repair $c; $can = @($set | Where-Object { $_.Can }).Count; Is 'made' "$($j.Made) $($j.Skipped) $($j.Failed) $($j.Parts)" "$can $(@($set | Where-Object { -not $_.Can -and $_.Problem }).Count) 0 $(@($set | Where-Object { $_.Problem -eq 'Cut off' -and $_.Can }).Count)"
    Is 'the originals are not touched' (Same $was (Sums $in)) 'same'; $n = $j.Result; Is 'list' "$($n.Repaired) $($n.Held)" "$can $($j.Parts)"
    foreach ($x in $set) { if (-not $x.Can) { continue }; $p = "$rp\$($x.Name)"; if ($p -notlike '*.dcm') { $p += '.dcm' }; Is "$($x.Name) is there" ([IO.File]::Exists($p)) $true; Is "$($x.Name) opens" ([string]$hd.Load($p)) 'Ok'; Is "$($x.Name) keeps the patient" "$($hd.Str([uint32]0x00100010)) $($hd.Str([uint32]0x00100020))" 'Testsson^Rex P-1'
        $b = [IO.File]::ReadAllBytes($p); $pic = ''; try { $pic = [Dm.Dc]::Show($b, 0).W } catch { $pic = "$_" }; Is "$($x.Name) can be shown" $pic $Wide; Is "$($x.Name) is not taken for a whole one" ((Tag $p 0x00204000) -like 'INCOMPLETE IMAGE*') ($x.Problem -eq 'Cut off') }
    foreach ($p in 'nohead', 'chars', 'odd', 'type', 'strange', 'date', 'noseries', 'nostudy', 'noimageid', 'junk', 'length', 'lengthname') { [void]$hd.Load("$rp\$p.dcm"); $b = [IO.File]::ReadAllBytes("$rp\$p.dcm"); Is "$p has the same image" ([Convert]::ToBase64String($b, [int]$hd.PixelPos, $Px.Length) -ceq [Convert]::ToBase64String($Px)) $true }
    Is 'date' (Tag "$rp\date.dcm" 0x00080020) '20200102'; Is 'length' (Tag "$rp\length.dcm" 0x00081030) 'Study one'; Is 'study from the series' (Tag "$rp\nostudy.dcm" 0x0020000D) '1.2.9.1'
    $k = Repair $n $n.Where('repair'); Is 'nothing is done twice' "$($k.Made) $($k.Already)" "0 $($can + $j.Parts)"; $f = @([IO.Directory]::GetFiles($rp)).Count; Is 'files' $f $can
    $c2 = Scan $n; Is 'the same after a scan' "$($c2.Images) $($c2.Repaired) $($c2.Held) $($c2.Broken)" "$($n.Images) $($n.Repaired) $($n.Held) $($n.Broken)"; Again; $c3 = Scan $null -Full; Is 'the same after a full scan and a new start' "$($c3.Images) $($c3.Repaired) $($c3.Held) $($c3.Broken)" "$($n.Images) $($n.Repaired) $($n.Held) $($n.Broken)"
    Is 'the story' ($st.Fixes.Story("$in\date.dcm")[3]) 'Study date is the same date, written as YYYYMMDD'
}
Test 'sends the repaired files and never the incomplete ones' {
    Fill-In; $c = (Repair (Scan)).Result; $j = Send $c; Is 'failed' "$($j.Failed) $($j.Error)" '0 '; $want = To-Send $c; Is 'all are sent' $want.Count 0; Is 'marked = in the PACS' ([Dm.TestPacs]::Compare($c.Files, @($pacs))) ''
    foreach ($r in $c.Files) { if ($r.Kind -eq 'Held') { Is "$($r.Name) is not in the PACS" $pacs.Images.ContainsKey((Tag $r.Path 0x00080018)) $false; Is 'nor marked' $r.Sent $false } }
    $n = @($pacs.Images.Keys).Count; $l = List ($c.Files | Where-Object { $_.Kind -eq 'Held' }); $a = Run (New-Object Dm.AllowJob $c, $st, $l, $true); $c = $a.Result; Is 'none is held' $c.Held 0; Is 'to send' (To-Send $c).Count $l.Count; $j = Send $c; Is 'sent when the user says so' @($pacs.Images.Keys).Count ($n + $l.Count); Is 'marked = in the PACS again' ([Dm.TestPacs]::Compare($c.Files, @($pacs))) ''
    Again; $c = Scan $c; Is 'still allowed and sent' "$($c.Held) $((To-Send $c).Count)" '0 0'
}
Test 'IDs are the same every time and a series stays together' {
    foreach ($i in 1..5) { Put "$in\a\$i.dcm" (Native $i $LE '0020000E', '0020000D'); Put "$in\b\$i.dcm" (Native (10 + $i) $LE '0020000E') }; $c = Scan; [void](Repair $c); $ids = @(foreach ($i in 1..5) { Tag "$rp\a\$i.dcm" 0x0020000E }); Is 'one series' @($ids | Select-Object -Unique).Count 1; Is 'one study' @(1..5 | ForEach-Object { Tag "$rp\a\$_.dcm" 0x0020000D } | Select-Object -Unique).Count 1; Is 'valid' ($ids[0] -match '^2\.25\.\d{1,39}$') $true; $other = Tag "$rp\b\1.dcm" 0x0020000E; Is 'another folder' ($other -ne $ids[0]) $true
    $st.Dispose(); Remove-Item $rp, $hm -Recurse -Force; [void](New-Item -ItemType Directory $hm); $script:st = New-Object Dm.State $hm, 'x'; [void](Repair (Scan)); Is 'the same on the next run' (Tag "$rp\a\3.dcm" 0x0020000E) $ids[0]
}
Test 'a whole image goes before a repaired one' {
    $b = Native 1; Put "$in\b\cut.dcm" (Part $b 0 ($b.Length - 500)); $b[(Data-At $b) + 3] = 0; Put "$in\c\bad.dcm" (Join-Bytes (Part (Native 1) 0 (Data-At (Native 1))) (Part (Native 1 $IM) (Data-At (Native 1 $IM)))); Put "$in\a\whole.dcm" (Native 1); $c = Scan; $j = Repair $c; Is 'nothing to repair' "$($j.Made) $($j.Skipped)" '0 2'; $k = Run (New-Object Dm.LookJob $c, $null); Is 'says why' ($k.Found[(Named $c 'cut.dcm')].Why -like 'Not needed: the same image is whole in *whole.dcm') $true
}
Test 'files with the same content share one repair' { $b = Native 1; $b = Part $b (Data-At $b); Put "$in\1.dcm" $b; Put "$in\x\2.dcm" $b; $c = Scan; $c = (Repair $c).Result; Is 'list' "$($c.Images) $($c.Repaired) $($c.Dups)" '1 2 0'; [void](Send $c); Is 'one image' @($pacs.Images.Keys).Count 1 }
Test 'change tags after the repair' {
    Fill-In; $c = (Repair (Scan)).Result; $l = List ($c.Files | Where-Object { $_.Ok }); [void](Edit $c $l); [void](Send $c); Is 'marked = in the PACS' ([Dm.TestPacs]::Compare($c.Files, @($pacs))) ''; Is 'all have it' @($l | Where-Object { -not $_.Changed -or -not $_.Sent }).Count 0; Is 'the new value' (Tag $st.PathOf((Named $c 'date.dcm' | Where-Object { $_.Ok }), $in) 0x00100020) 'NEW-ID'
    $n = Scan $c; $st.Apply($n); Is 'nothing to send after a scan' (To-Send $n).Count 0
}
Test 'change tags before the repair' {
    $b = Native 1; $i = Spot $b ([uint32]0x00104000); $b[$i + 10] = 1; Put "$in\1.dcm" $b; Put "$in\2.dcm" (Part (Native 2) (Data-At (Native 2))); $c = Scan; [void](Edit $c $c.Files); $c = (Repair $c).Result; $r = $c.Files | Where-Object { $_.Ok -and $_.Name -eq '1.dcm' }; Is 'waits for the correction' $r.Need $true; [void](Send $c); Is 'the old value is never sent' (@($pacs.Images.Keys) -contains '1.2.9.7.1') $false; Is 'the header was already there in the corrected copy' ($log -like '*already has a header*') $true
    [void](Edit $c (List @($r))); [void](Send $c); Is 'sent when corrected' (@($pacs.Images.Keys) -contains '1.2.9.7.1') $true; Is 'marked = in the PACS' ([Dm.TestPacs]::Compare($c.Files, @($pacs))) ''
}
Test 'change tags in the repaired files themselves' { Fill-In; $c = (Repair (Scan)).Result; $l = List ($c.Files | Where-Object { $_.Mend -and $_.Ok }); [void](Edit $c $l -Over); $n = Scan $c; Is 'they still count' "$($n.Repaired) $($n.Held)" "$($c.Repaired) $($c.Held)"; [void](Send $n); Is 'marked = in the PACS' ([Dm.TestPacs]::Compare($n.Files, @($pacs))) '' }
Test 'the PACS already has the image' {
    $b = Native 1; $i = Spot $b ([uint32]0x00104000); $b[$i + 10] = 1; Put "$in\1.dcm" $b; Put "$in\2.dcm" (Part (Native 2) (Data-At (Native 2))); $c = Scan; [void](Send $c); $c = (Repair $c).Result; $a = $c.Files | Where-Object { $_.Ok -and $_.Name -eq '1.dcm' }; $h2 = $c.Files | Where-Object { $_.Ok -and $_.Name -eq '2.dcm' }; Is 'only the header: still sent' $h2.Sent $true; Is 'other content: not sent' $a.Sent $false; $pacs.KeepOld = $true; [void](Send $c); Is 'the old version was kept, so it is not called sent' "$($a.Sent) $($a.Kept)" 'False True'
}
Test 'a repaired file that is changed or gone is not used' {
    Fill-In; $c = (Repair (Scan)).Result; Put "$rp\date.dcm" (Native 77); Remove-Item "$rp\odd.dcm"; Put "$rp\stranger.dcm" (Native 78); $n = Scan $c; Is 'held' "$(@($n.Files | Where-Object { $_.Path -eq "$rp\date.dcm" }).Kind) $(@($n.Files | Where-Object { $_.Path -eq "$rp\stranger.dcm" }).Kind)" 'Held Held'; Is 'the originals are back' "$((Named $n 'odd.dcm').Kind) $((Named $n 'odd.dcm').Flaw) $((@($n.Files | Where-Object { $_.Path -eq "$in\date.dcm" })[0]).Kind)" 'Ok True Ok'
    $j = Repair $n; Is 'repaired again' $j.Made 2; $k = $j.Result; Is 'in use' (@($k.Files | Where-Object { $_.Path -eq "$rp\odd.dcm" }).Kind) 'Ok'; [void](Send $k); Is 'marked = in the PACS' ([Dm.TestPacs]::Compare($k.Files, @($pacs))) ''; Is 'the stranger is not sent' $pacs.Images.ContainsKey('1.2.9.7.78') $false
    Put "$in\type.dcm" (Native 6); $m = Scan $k; Is 'a new original is used, not the old repair' "$((@($m.Files | Where-Object { $_.Path -eq "$in\type.dcm" })[0]).Kind) $((@($m.Files | Where-Object { $_.Path -eq "$rp\type.dcm" })[0]).Kind)" 'Ok Held'
}
Test 'the folder with repaired files is gone' { Fill-In; $c = (Repair (Scan)).Result; Rename-Item $rp 'away'; $s = Scan $c -May; Is 'says so' ($s.Error -like 'The folder with repaired files is missing*') $true; Rename-Item "$(Split-Path $rp)\away" 'repaired'; $n = Scan $c; Is 'as before' $n.Repaired $c.Repaired }
Test 'the list of repairs is gone' { Fill-In; $c = (Repair (Scan)).Result; $st.Dispose(); Remove-Item "$hm\repaired.dat"; $script:st = New-Object Dm.State $hm, 'x'; $n = Scan $c; Is 'the originals are back and nothing damaged is used' "$($n.Repaired) $(@($n.Files | Where-Object { $_.Ok -and $_.Path -like "$rp\*" }).Count)" '0 0'; $m = (Repair $n).Result; Is 'and can be repaired again' $m.Repaired $c.Repaired }
Test 'take back' { Fill-In; $c = Scan; $one = "$($c.Images) $($c.Broken) $($c.Flaws)"; $n = (Repair $c).Result; $u = Run (New-Object Dm.UndoRepair $n, $st, $n.Where('repaired')); $m = $u.Result; Is 'as before' "$($m.Images) $($m.Broken) $($m.Flaws) $($u.Failed)" "$one 0"; Is 'no files are left' @([IO.Directory]::GetFiles($rp, '*', 'AllDirectories')).Count 0; $k = Scan $m; Is 'also after a scan' "$($k.Images) $($k.Broken) $($k.Flaws)" $one }
Test 'the list of repairs is read and saved at the same time' {
    $f = New-Object Dm.Repairs "$Work\locks.dat"; $a = [Reflection.BindingFlags]'NonPublic,Instance'; $add = $f.GetType().GetMethod('Add', $a); foreach ($i in 1..50) { [void]$add.Invoke($f, @("C:\x\$i", [long]1, "C:\y\$i", [long]1, [uint64]1, $false, $false, $false, 'd', 'a')) }
    $go = { param($f, $n) if ($n) { for ($i = 0; $i -lt 60000; $i++) { [void]$f.Write($false) } } else { for ($i = 0; $i -lt 60000; $i++) { $null = $f.Story("C:\x\$($i % 50 + 1)") } } }
    $ps = foreach ($n in 0, 1) { $p = [PowerShell]::Create(); [void]$p.AddScript($go).AddArgument($f).AddArgument($n); @{ P = $p; H = $p.BeginInvoke() } }; $ok = $true; foreach ($p in $ps) { $ok = $p.H.AsyncWaitHandle.WaitOne(60000) -and $ok }; Is 'no lock for ever' $ok $true; if ($ok) { Is 'right text' $f.Story('C:\x\7')[2] 'd'; $f.Dispose() }
}
Test 'a value that runs over other tags is never tidied up' {
    $b = Native 1; $h = New-Object Dm.Head; [void]$h.Load([byte[]]$b, $b.Length); $e = $h.E[$h.Find([uint32]0x00100010)]; $q = $h.E[$h.Find([uint32]0x0020000E)]; $n = $q.Pos - $e.Val; $b[$e.Val - 2] = $n -band 255; $b[$e.Val - 1] = $n -shr 8
    New-Place 'over'; [IO.File]::WriteAllBytes("$in\1.dcm", [byte[]]$b); $c = Scan; $j = Run (New-Object Dm.LookJob($c, $c.Files)); Is 'refused' "$($j.Found[$c.Files[0]].Can) $($j.Found[$c.Files[0]].Why)" 'False Patient name runs over the tags that follow it'
}
Test 'in place, with the originals saved' {
    Fill-In; $was = Sums $in; $c = Scan; $no = New-Object Dm.RepairJob $c, $st, $c.Where('repair'), $rp, $true, $sv; $no = Run $no -May; Is 'only when it is allowed' ($no.Error.Length -gt 0) $true; Is 'nothing was changed' (Same $was (Sums $in)) 'same'
    $j = Repair $c -Over; Is 'failed' "$($j.Failed)" 0; foreach ($x in $set) { if ($x.Can -and $x.Problem -ne 'No .dcm in the name') { Is "$($x.Name) is saved" (Sum "$sv\$($x.Name)") $was["\$($x.Name)"] } }; Is 'new name' "$([IO.File]::Exists("$in\noname")) $(Sum "$in\noname.dcm")" "False $($was['\noname'])"; $n = $j.Result; $k = Scan $n; Is 'the same after a scan' "$($k.Images) $($k.Held) $($k.Broken) $($k.Repaired)" "$($n.Images) $($n.Held) $($n.Broken) $($n.Repaired)"; Is 'held' $k.Held $j.Parts
    [void](Send $k); Is 'marked = in the PACS' ([Dm.TestPacs]::Compare($k.Files, @($pacs))) ''; Is 'nothing left to do' @($k.Files | Where-Object { [Dm.LookJob]::Wanted($_) -and $_.Kind -eq 'Ok' }).Count 0
}
Test 'stopped while the note about where the originals came from was written' { Fill-In; Put "$sv\.dmroot.dmtmp" ([byte[]](49, 10)); $j = Repair (Scan) -Over; Is 'the note is there' "$([IO.File]::Exists("$sv\.dmroot")) $([IO.File]::Exists("$sv\.dmroot.dmtmp")) $($j.Failed)" 'True False 0' }
Test 'Sort and Convert use the repaired files' {
    Fill-In; $c = Scan; $n = (Repair $c).Result; $d = Split-Path $in; $ok = @($n.Files | Where-Object { $_.Ok -and -not $_.Dup }).Count
    $l = List $n.Where(''); $l.AddRange($n.Where('clash')); $made = Run (New-Object Dm.SortJob($l, [string[]]@('Patient ID'), "$d\sorted", $false, $null)); $f = [IO.Directory]::GetFiles("$d\sorted", '*', 'AllDirectories'); Is 'sorted' "$($f.Count) $($made.Failed)" "$ok 0"; Is 'every sorted file can be read and has a header' @($f | Where-Object { "$($hd.Load([string]$_))" -ne 'Ok' -or -not $hd.HasMeta }).Count 0
    $k = Run (New-Object Dm.ConvertJob($n, $st, $in, "$d\pictures", $in, '', (New-Object Dm.ConvertOptions))); $g = [IO.Directory]::GetFiles("$d\pictures", '*', 'AllDirectories'); Is 'pictures of repaired files' @($g | Where-Object { $_ -match 'nohead|noimageid' }).Count 2; Write-Host "    $($g.Count) pictures, $($k.Failed) failed, $ok images"
}
Test 'names' { Put "$in\a.7" (Native 1); Put "$in\b.dicom" (Native 2); Put "$in\c.ima" (Native 3); Put "$rp\a.7.ima" (Native 9); $c = Scan; $j = Repair $c $null -end '.ima'; Is 'made' $j.Made 1; Is 'nothing is overwritten' (Tag "$rp\a.7.ima" 0x00200013) 9; Is 'next free name' @([IO.Directory]::GetFiles($rp)).Count 2 }
Test 'stops and goes on after a crash' {
    foreach ($how in 'copy', 'over') { $w = "$Work\crash-$how"; foreach ($i in 1..400) { $b = Native $i; Put "$w\in\$($i % 7)\$i.dcm" (Part $b (Data-At $b)) }; [void](New-Item -ItemType Directory "$w\home" -Force); $was = Sums "$w\in"
        foreach ($wait in 60, 150, 300) { Remove-Item "$w\ready", "$w\done" -ErrorAction SilentlyContinue; $p = Start-Process -PassThru -WindowStyle Hidden (Get-Process -Id $PID).Path "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Work `"$w`" -Crash $how"; while (-not [IO.File]::Exists("$w\ready") -and -not $p.HasExited) { Start-Sleep -Milliseconds 5 }; Start-Sleep -Milliseconds $wait; if (-not $p.HasExited) { $p.Kill() }; $p.WaitForExit() }
        $st.Dispose(); $script:in = "$w\in"; $script:hm = "$w\home"; $script:rp = "$w\repaired"; $script:sv = "$w\saved"; $script:st = New-Object Dm.State $hm, 'x'; $c = Scan; $c = (Repair $c $null -Over:($how -eq 'over')).Result; if (-not $c) { $c = Scan }; Is "$how, images" "$($c.Images) $($c.NoMeta) $($c.Broken) $($c.Held)" '400 0 0 0'
        if ($how -eq 'copy') { Is 'originals' (Same $was (Sums $in)) 'same' } else { $now = Sums $sv; Is 'every original is saved' (Same $was $now) 'same' }; $pacs.Reset(); [void](Send $c); Is "$how, sent" @($pacs.Images.Keys).Count 400; Is 'marked = in the PACS' ([Dm.TestPacs]::Compare($c.Files, @($pacs))) '' }
}
Test 'a control character inside the patient ID or the name needs a yes' {
    foreach ($x in @('id', 0x00100020, 1, 31), @('name', 0x00100010, 3, 1), @('end', 0x00100020, 3, 0), @('other', 0x00104000, 2, 1)) { $b = Native ([array]::IndexOf(@('id', 'name', 'end', 'other'), $x[0]) + 40); $b[(Spot $b ([uint32]$x[1])) + 8 + $x[2]] = [byte]$x[3]; if ($x[0] -eq 'end') { $b[(Spot $b ([uint32]$x[1])) + 10] = 10 }; Put "$in\$($x[0]).dcm" $b }
    $c = Scan; $l = Run (New-Object Dm.RepairLists($c, $st, '.dcm')); $p = $l.Lists[0]; Is 'asked about' (($l.Asks | ForEach-Object Name | Sort-Object) -join ' ') 'id.dcm name.dcm'; Is 'ticked from the start' (($p.Chosen() | ForEach-Object Name | Sort-Object) -join ' ') 'end.dcm other.dcm'; Is 'old and new' $p.Text.Extra((Named $c 'id.dcm')) "Patient ID changes from 'P<1F>1' to 'P1'. One such character is removed from Patient ID"; Is 'the name too' ($p.Text.Extra((Named $c 'name.dcm')) -like "*changes from 'Tes<01>sson^Rex' to 'Tessson^Rex'*") $true
    $j = New-Object Dm.RepairJob $c, $st, (List $c.Where('repair')), $rp, $false, ''; $j.Asks = New-Object 'Collections.Generic.HashSet[Dm.Rec]'; $j = Run $j; Is 'not without a look' "$($j.Made) $($j.Skipped)" '2 2'
}
Test 'random damage is repaired correctly or refused' { foreach ($k in 0..3) { $b = switch ($k) { 0 { Native 1 } 1 { Native 1 $IM } 2 { Squeezed 1 $JB (, $JpgB) } 3 { Native 1 $BE } }; $g = New-Object Dm.Head; [void]$g.Load([byte[]]$b, $b.Length); $r = [Dm.RepairFuzz]::Run($Work, [byte[]]$b, $Fuzz, (Get-Random), $g.DataStart, [int]$g.PixelPos - 20); Is $r[0] (($r | Select-Object -Skip 1) -join '; ') '' } }
if ($script:st) { $script:st.Dispose() }; $pacs.Close(); Write-Host "$script:ok right, $script:bad wrong in PowerShell $($PSVersionTable.PSVersion)"; if ($script:bad) { exit 1 }; exit 0
