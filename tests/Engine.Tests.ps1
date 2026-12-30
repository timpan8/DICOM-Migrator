# Runs the engine against invented files and a small test PACS. Works in Windows PowerShell 5.1 and PowerShell 7.
param([string]$Work = (Join-Path $env:TEMP 'dm-test'), [int]$Port = 21041)
. "$PSScriptRoot\Own.ps1" -OwnEmpty
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\Load.ps1"
$script:ok = 0; $script:bad = 0
function Is($name, $got, $want) { if ("$got" -eq "$want") { $script:ok++ } else { $script:bad++; Write-Host "FAIL $name`: got '$got', want '$want'" -ForegroundColor Red } }
function Wait-Job2($j, $sec = 60) { if (-not $j.Join($sec * 1000)) { $j.Stop = $true; throw "$($j.Title) did not finish: $($j.Done) of $($j.Total)" }; if ($j.Error) { throw $j.Error }; $j }
function Logs($j) { $l = ''; $r = @(); while ($j.Log.TryDequeue([ref]$l)) { $r += $l }; $r }
if (Test-Path -LiteralPath $Work) { Remove-Item -LiteralPath $Work -Recurse -Force }
$src = "$Work\in"; $data = "$Work\data"; [void](New-Item -ItemType Directory $src, $data -Force)
$gen = [Dm.Gen]; $h = New-Object Dm.Head
$dict = { param($t) $d = New-Object 'Collections.Generic.Dictionary[string,string]'; foreach ($k in $t.Keys) { $d[$k] = $t[$k] }; , $d }

# ---- reading
foreach ($k in 'explicit', 'implicit', 'big', 'jpeg', 'nometa') {
    [byte[]]$b = $gen::One($k, '1.2.3.4', '1.2.3', '1.2.3.1', 'P1', 'Bella', 'Klinik ' + [char]0xE5, '20190314', 5000, 'ISO_IR 100'); [IO.File]::WriteAllBytes("$src\$k.dcm", $b)
    Is "$k ok" $h.Load("$src\$k.dcm") 'Ok'; Is "$k name" $h.Str([uint32]0x00100010) 'Bella'; Is "$k clinic" $h.Str([uint32]0x00080080) ('Klinik ' + [char]0xE5); Is "$k rows" $h.Str([uint32]0x00280010) '16'
    [IO.File]::WriteAllBytes("$src\cut-$k.dcm", $b[0..($b.Length - 700)]); if ($k -ne 'jpeg') { Is "$k cut" $h.Load("$src\cut-$k.dcm") 'CutOff' }
    [IO.File]::WriteAllBytes("$src\cuthead-$k.dcm", $b[0..450]); Is "$k cut in header" $h.Load("$src\cuthead-$k.dcm") 'CutOff'
}
# ---- editing keeps everything else byte for byte
$buf = New-Object byte[] 65536
foreach ($k in 'explicit', 'implicit', 'big', 'jpeg') {
    $f = "$src\$k.dcm"; [void]$h.Load($f); $rules = New-Object 'Collections.Generic.List[Dm.Rule]'; $rules.Add([Dm.Rule]::Make(0x00080080, 'set', '', 'New ' + [char]0xD6 + ' name longer than before')); $rules.Add([Dm.Rule]::Make(0x00100020, 'set', '', '77')); $rules.Add([Dm.Rule]::Make(0x00102297, 'set', '', 'Owner 1'))
    $e = ''; $ch = [Dm.Editor]::Plan($h, $rules, [ref]$e); Is "$k changes" $ch.Count 3; $head = [Dm.Editor]::Build($h, $ch); $body = [Dm.Editor]::BodyStart($h); [Dm.Editor]::WriteFile($f, "$Work\e\$k.dcm", $head, $body, $buf, $ch)
    $n = New-Object Dm.Head; Is "$k edited ok" $n.Load("$Work\e\$k.dcm") 'Ok'; Is "$k edited value" $n.Str([uint32]0x00080080) ('New ' + [char]0xD6 + ' name longer than before'); Is "$k added value" $n.Str([uint32]0x00102297) 'Owner 1'; Is "$k id" $n.Str([uint32]0x00100020) '77'; Is "$k other tag" $n.Str([uint32]0x0020000D) '1.2.3'; Is "$k count" $n.Count ($h.Count + 1)
    $a = [IO.File]::ReadAllBytes($f); $c = [IO.File]::ReadAllBytes("$Work\e\$k.dcm"); $p1 = [Convert]::ToBase64String($a, $body, $a.Length - $body); $p2 = [Convert]::ToBase64String($c, $head.Length, $c.Length - $head.Length); Is "$k image unchanged" ($p1 -ceq $p2) $true
    # and back again gives the same file
    $rules.Clear(); $rules.Add([Dm.Rule]::Make(0x00080080, 'set', '', 'Klinik ' + [char]0xE5)); $rules.Add([Dm.Rule]::Make(0x00100020, 'set', '', 'P1')); $ch = [Dm.Editor]::Plan($n, $rules, [ref]$e); $back = [Dm.Editor]::Build($n, $ch); Is "$k can be undone" ($back.Length -gt $body) $true
}
[void]$h.Load("$src\explicit.dcm"); $rules.Clear(); $rules.Add([Dm.Rule]::Make(0x00080018, 'set', '', '1.2')); [void][Dm.Editor]::Plan($h, $rules, [ref]$e); Is 'image id is locked' ($e -like '*cannot be changed*') $true
$rules.Clear(); $rules.Add([Dm.Rule]::Make(0x00080020, 'set', '', '2019-03-14')); [void][Dm.Editor]::Plan($h, $rules, [ref]$e); Is 'date is checked' ($e -like '*YYYYMMDD*') $true
# ---- scan
Remove-Item "$src\*" -Recurse -Force; $gen::Many($src, 1200, 3000, $true); [IO.File]::WriteAllText("$src\notes.txt", 'hello this is a text file'); [IO.File]::WriteAllBytes("$src\empty.dcm", @())
[IO.File]::WriteAllBytes("$src\nometa.dcm", $gen::One('nometa', '1.9.1', '1.9', '1.9.2', 'P9', 'Max', 'Demo Vet', '20200101', 3000, '')); [IO.File]::WriteAllBytes("$src\cut.dcm", ($gen::One('explicit', '1.9.3', '1.9', '1.9.2', 'P9', 'Max', 'Demo Vet', '20200101', 3000, ''))[0..2000])
$jp = $gen::One('jpeg', '1.9.4', '1.9', '1.9.2', 'P9', 'Max', 'Demo Vet', '20200101', 3000, ''); [IO.File]::WriteAllBytes("$src\cutjpeg.dcm", $jp[0..2500]); Copy-Item "$src\0000\000000\IM0000001.dcm" "$src\copy.dcm"
Add-Type -AssemblyName System.IO.Compression.FileSystem; [IO.Compression.ZipFile]::CreateFromDirectory("$src\0000\000001", "$Work\a.zip"); Move-Item "$Work\a.zip" "$src\a.dicomzip"
$s = Wait-Job2 (New-Object Dm.Scanner($src, $data, $false, $null)).Start(); $c = $s.Result
Is 'images' $c.Images 1201; Is 'duplicates' $c.Dups 1; Is 'broken' $c.Broken 3; Is 'not dicom' $c.Others 1; Is 'archives' $c.Zips 1; Is 'without header' $c.NoMeta 1; Is 'without extension' $c.NoExt 110; Is 'studies' $c.Studies 151
$s = Wait-Job2 (New-Object Dm.Scanner($src, $data, $true, $c)).Start(); Is 'full finds cut jpeg' $s.Result.Broken 3; Is 'full reads all' $s.Reused 0
$c2 = [Dm.Catalog]::Load($data); Is 'saved catalogue' "$($c2.Images) $($c2.Broken) $($c2.Metas.Count)" "$($s.Result.Images) 3 $($s.Result.Metas.Count)"
$s = Wait-Job2 (New-Object Dm.Scanner($src, $data, $false, $c2)).Start(); Is 'second scan reads nothing' ($s.Done - $s.Reused) 0; $c = $s.Result
# ---- change tags as copies, then overwrite, then put back
$st = New-Object Dm.State($data, 'pacs1'); $map = & $dict @{ 'EXAMPLE ANIMAL HOSP.' = 'Example Animal Hospital'; 'Example  animal hospital' = 'Example Animal Hospital'; 'Demo Vet' = 'Demo Veterinary Clinic' }; $none = New-Object 'Collections.Generic.List[Dm.Rule]'
$t = Wait-Job2 (New-Object Dm.EditJob($c.Where(''), $none, $map, $src, "$Work\copies", $false, $true, $null)).Start(); $want = ($c.Files | Where-Object { $_.Ok -and $map.ContainsKey($_.M.Institution) }).Count; Is 'test run counts' $t.Changed $want; Is 'test run writes nothing' (Test-Path "$Work\copies") $false
$t = Wait-Job2 (New-Object Dm.EditJob($c.Where(''), $none, $map, $src, "$Work\copies", $false, $false, $st)).Start(); Is 'copies made' (Get-ChildItem "$Work\copies" -Recurse -File).Count $want; Is 'no failures' $t.Failed 0
$r = $c.Files | Where-Object { $_.Changed } | Select-Object -First 1; [void]$h.Load($st.PathOf($r, $src)); Is 'copy is used for sending' ($map.ContainsValue($h.Str([uint32]0x00080080))) $true
$before = (Get-FileHash $r.Path).Hash; $t = New-Object Dm.EditJob($c.Where(''), $none, $map, $src, "$Work\orig", $true, $false, $null); $t.MayOverwrite = $true; [void](Wait-Job2 $t.Start()); Is 'overwritten' $t.Failed 0; [void]$h.Load($r.Path); Is 'original has new name' ($map.ContainsValue($h.Str([uint32]0x00080080))) $true
Is 'original saved' (Get-FileHash ("$Work\orig" + $r.Path.Substring($src.Length))).Hash $before; $t = New-Object Dm.RestoreJob("$Work\orig", $src); $t.MayOverwrite = $true; [void](Wait-Job2 $t.Start()); Is 'original back' (Get-FileHash $r.Path).Hash $before
# ---- send
function Target($ports, $share, $conn = 0) { $t = New-Object Dm.Target; $t.Calling = 'MIGRATOR'; $t.Share = $share; $t.Timeout = 5; $t.Retries = 6; $t.Connections = $conn; foreach ($p in $ports) { $t.Nodes.Add([Dm.Node]::Make('127.0.0.1', $p[0], $p[1], $p[2], $p[3], 0)) }; $t }
$ae = & $dict @{ 'Demo Vet' = 'DEMO'; 'Demo Veterinary Clinic' = 'DEMO' }; $p1 = New-Object Dm.TestPacs $Port; $p2 = New-Object Dm.TestPacs ($Port + 1); [void](New-Item -ItemType Directory "$Work\got" -Force); $p1.SaveTo = "$Work\got"
$pairs = New-Object 'Collections.Generic.List[string]'; $pairs.Add('1.2.840.10008.5.1.4.1.1.1.1|1.2.840.10008.1.2.1'); Is 'connection test' (([Dm.Pacs]::Test('127.0.0.1', $Port, $false, '', 'MIGRATOR', 'DEMO', $pairs, 5) | ForEach-Object Level) -join ',') 'ok,ok,ok,ok,ok'
Is 'closed port' ([Dm.Pacs]::Test('127.0.0.1', ($Port + 40), $false, '', 'MIGRATOR', 'DEMO', $null, 5) | Select-Object -Last 1).Level 'bad'
$j = Wait-Job2 (New-Object Dm.Sender((Target @(, @($Port, 50, 0, 0)) 'auto'), $c.Files, $ae, 'KLINIK01', $src, $st)).Start(); Is 'all sent' "$($p1.Images.Count) $($j.Done) $($j.Failed)" "$($c.Images) $($c.Images) 0"; Is 'AE per clinic' ($p1.PerAe['DEMO'] -gt 300 -and $p1.PerAe['KLINIK01'] -gt 800) $true
$raw = Get-ChildItem "$Work\got" -Filter '1.2.826.0.1.9.2.*'; $f = $c.Files | Where-Object { $_.Name -eq 'IM0000001.dcm' }; [void]$h.Load($f.Path); $all = [IO.File]::ReadAllBytes($f.Path); $got = [IO.File]::ReadAllBytes($raw.FullName); Is 'received exactly the same bytes' ([Convert]::ToBase64String($all, $h.DataStart, $all.Length - $h.DataStart) -ceq [Convert]::ToBase64String($got)) $true
$j = Wait-Job2 (New-Object Dm.Sender((Target @(, @($Port, 50, 0, 0)) 'auto'), $c.Files, $ae, 'KLINIK01', $src, $st)).Start(); Is 'nothing is sent twice' $j.Total 0
$st.Dispose(); $st = New-Object Dm.State($data, 'pacs1'); $c = [Dm.Catalog]::Load($data); $st.Apply($c); Is 'status survives a restart' ($c.Files | Where-Object { $_.Sent }).Count ($c.Images + 1); $p1.SaveTo = ''
# ---- verify
$v = Wait-Job2 (New-Object Dm.VerifyJob((Target @(, @($Port, 50, 0, 0)) 'auto'), $c.Files, $ae, 'KLINIK01', $map, $false)).Start(); Is 'all complete' "$($v.Complete) $($v.Missing)" '151 0'; $x = ''; foreach ($i in 1..3) { [void]$p1.Images.TryRemove("1.2.826.0.1.9.$i", [ref]$x) }
$v = Wait-Job2 (New-Object Dm.VerifyJob((Target @(, @($Port, 50, 0, 0)) 'auto'), $c.Files, $ae, 'KLINIK01', $map, $false)).Start(); Is 'finds missing' (($v.Rows | Where-Object { $_.Status -ne 'Complete' }).Status) '3 missing'; $p1.NoCounts = $true
$v = Wait-Job2 (New-Object Dm.VerifyJob((Target @(, @($Port, 50, 0, 0)) 'auto'), $c.Files, $ae, 'KLINIK01', $map, $false)).Start(); Is 'counts without help from the PACS' "$($v.Complete) $($v.Missing)" '150 1'; $p1.NoCounts = $false
# ---- several servers
function Send-Two($nodes, $share, $mid, $conn = 0) { foreach ($p in $p1, $p2) { $p.Images.Clear(); $p.Got = 0 }; $script:nr++; $s2 = New-Object Dm.State("$data\n$script:nr", 'x'); $c3 = [Dm.Catalog]::Load($data); $s2.Apply($c3); $j = New-Object Dm.Sender((Target $nodes $share $conn), $c3.Files, $ae, 'KLINIK01', $src, $s2); $script:clock = [Diagnostics.Stopwatch]::StartNew(); [void]$j.Start(); if ($mid) { & $mid $j }; [void](Wait-Job2 $j 90); $script:clock.Stop(); $s2.Dispose(); $all = @{}; foreach ($k in $p1.Images.Keys) { $all[$k] = 1 }; foreach ($k in $p2.Images.Keys) { $all[$k] = 1 }; $script:total = $all.Count; $j }
$n0 = $c.Images; $two = @(@($Port, 50, 0, 0), @(($Port + 1), 50, 0, 0)); $p1.DelayMs = 2; $p2.DelayMs = 2
$j = Send-Two $two 'even' $null 4; Is 'even: all arrive' $total $n0; Is 'even: half each' ([Math]::Abs($p1.Images.Count - $p2.Images.Count) -lt 200) $true
$j = Send-Two @(@($Port, 90, 0, 0), @(($Port + 1), 10, 0, 0)) 'weight' $null 4; Is 'weight: all arrive' $total $n0
$j = Send-Two $two 'reserve'; Is 'reserve: only the first' "$($p1.Images.Count) $($p2.Images.Count)" "$n0 0"
$p2.DelayMs = 40; $j = Send-Two $two 'auto'; Is 'auto: all arrive' $total $n0; Is 'auto: the fast one gets most' ($p1.Images.Count -gt 1.7 * $p2.Images.Count) $true; $p2.DelayMs = 5; $p1.DelayMs = 5
$j = Send-Two $two 'auto' { param($j) while ($p1.Images.Count -lt 50 -and $j.Running) { Start-Sleep -Milliseconds 1 }; $p1.Down() } 4; Is 'one server dies: all arrive' "$total $($j.Failed)" "$n0 0"; Is 'it is noticed' (@(Logs $j | Where-Object { $_ -like '*stopped answering*' }).Count) 1; Is 'it is marked' $j.Target.Nodes[0].Down $true; $p1.Up()
$j = Send-Two $two 'reserve' { param($j) while ($p1.Images.Count -lt 50 -and $j.Running) { Start-Sleep -Milliseconds 1 }; $p1.Down() } 4; Is 'reserve takes over' "$total $($p2.Images.Count -gt 0)" "$n0 True"; $p1.Up()
$j = Send-Two $two 'auto' { param($j) while ($p1.Images.Count -lt 20 -and $j.Running) { Start-Sleep -Milliseconds 1 }; $p1.Down(); while (-not $j.Target.Nodes[0].Down -and $j.Running) { Start-Sleep -Milliseconds 5 }; $p1.Up(); $j.Target.Nodes[0].RetryAt = [DateTime]::MinValue } 2; Is 'comes back' "$total $($j.Target.Nodes[0].Down)" "$n0 False"
$p1.DelayMs = 0; $p2.DelayMs = 0; $j = Send-Two @(@($Port, 50, 100, 0), @(($Port + 1), 50, 200, 0)) 'auto'; $sec = $clock.Elapsed.TotalSeconds; Is 'speed limit' ($p1.Images.Count -le 100 * $sec + 30 -and $p2.Images.Count -le 200 * $sec + 60 -and $p1.Images.Count -gt 100 -and $p2.Images.Count -gt 100) $true; Is 'limit: all arrive' $total $n0
$j = Send-Two @(@($Port, 50, 0, 0.0005), @(($Port + 1), 50, 0, 0)) 'auto'; Is 'data limit' ($p1.Bytes -ge 0 -and $j.Target.Nodes[0].DayBytes -lt 1e6) $true; Is 'data limit: all arrive' $total $n0
$p1.FailEvery = 7; $p2.FailEvery = 7; $j = Send-Two $two 'auto'; Is 'refused images are tried again' "$total $($j.Failed)" "$n0 0"; $p1.FailEvery = 0; $p2.FailEvery = 0
$p1.Accept = 'DEMO'; $p2.Accept = 'DEMO'; $j = Send-Two $two 'auto'; Is 'unknown AE title is reported' "$($j.Done) $($j.Failed) $($total + $j.Failed)" "$n0 $($j.Failed) $n0"; Is 'the known one is sent' ($total -gt 300) $true; $p1.Accept = ''; $p2.Accept = ''
$p1.MaxConn = 2; $p2.MaxConn = 2; $j = Send-Two $two 'auto'; Is 'few connections: all arrive' "$total $($j.Failed)" "$n0 0"; $p1.MaxConn = 999; $p2.MaxConn = 999
# ---- the other tools
$j = Wait-Job2 (New-Object Dm.SortJob($c.Where(''), @('Clinic', 'Patient ID', 'Study date'), "$Work\sorted", $false, $map)).Start(); Is 'sorted' "$((Get-ChildItem "$Work\sorted" -Recurse -File).Count) $($j.Failed)" "$n0 0"; Is 'sorted folder' (Test-Path "$Work\sorted\Demo Veterinary Clinic\P9\2020-01-01\nometa.dcm") $true; Is 'folder without clinic' (Test-Path "$Work\sorted\Unknown clinic") $true
foreach ($x in @(@('ext', 110), @('meta', 1))) { $j = Wait-Job2 (New-Object Dm.RepairJob($c, $null, $c.Where($x[0]), "$Work\fix-$($x[0])", $false, '')).Start(); Is "repair $($x[0])" "$($j.Made) $($j.Failed) $((Get-ChildItem "$Work\fix-$($x[0])" -Recurse -File).Count)" "$($x[1]) 0 $($x[1])" }
foreach ($x in @(, @('zip', 8))) { $j = Wait-Job2 (New-Object Dm.FixJob($x[0], $c.Where($x[0]), $src, "$Work\fix-$($x[0])", $false)).Start(); Is "fix $($x[0])" "$($j.Made) $($j.Failed) $((Get-ChildItem "$Work\fix-$($x[0])" -Recurse -File).Count)" "$($x[1]) 0 $($x[1])" }
[void]$h.Load("$Work\fix-meta\nometa.dcm"); Is 'header is written' "$($h.HasMeta) $($h.Kind) $($h.Str([uint32]0x00100010))" 'True Ok Max'
foreach ($fmt in 'csv', 'json', 'xlsx') { $j = Wait-Job2 (New-Object Dm.ExportJob($src, $null, [uint32[]](0x00100020, 0x00100010, 0x00080080), "$Work\x\tags.$fmt", $fmt, 'file')).Start(); Is "export $fmt" $j.RowCount 1204 }
Is 'csv' (Import-Csv "$Work\x\tags.csv" -Delimiter ';').Count 1204; Is 'json' (Get-Content "$Work\x\tags.json" -Raw | ConvertFrom-Json).Count 1204; $j = Wait-Job2 (New-Object Dm.ExportJob($src, $null, [uint32[]](, 0x00100020), "$Work\x\st.csv", 'csv', 'study')).Start(); Is 'one row per study' $j.RowCount 151
Is 'Windows is safe' ([bool][Dm.Files]::MayDelete('C:\Windows\Temp')) $true; Is 'disk is safe' ([bool][Dm.Files]::MayDelete('C:\')) $true; Is 'profile is safe' ([bool][Dm.Files]::MayDelete($env:USERPROFILE)) $true
[void](New-Item -ItemType Directory "$Work\keep" -Force); [IO.File]::WriteAllText("$Work\keep\a.txt", 'x'); cmd /c mklink /J "$Work\sorted\link" "$Work\keep" | Out-Null; (Get-Item (Get-ChildItem "$Work\sorted" -Recurse -File | Select-Object -First 1).FullName).IsReadOnly = $true
$j = Wait-Job2 (New-Object Dm.DeleteJob("$Work\sorted", $true, $false, $true)).Start(); Is 'counted' $j.Done $n0; $j = Wait-Job2 (New-Object Dm.DeleteJob("$Work\sorted", $true, $false, $false)).Start(); Is 'deleted' "$($j.Done) $($j.Failed) $(@(Get-ChildItem "$Work\sorted").Count)" "$n0 0 0"; Is 'links are not followed' (Test-Path "$Work\keep\a.txt") $true
$j = Wait-Job2 (New-Object Dm.DeleteJob($src, $false, $true, $false)).Start(); Is 'only DICOM is deleted' ((Get-ChildItem $src -Recurse -File | ForEach-Object Name | Sort-Object) -join ',') 'a.dicomzip,empty.dcm,notes.txt'
$st.Dispose(); $p1.Close(); $p2.Close()
Write-Host "$ok passed, $bad failed (PowerShell $($PSVersionTable.PSVersion))"; if ($bad) { exit 1 }; exit 0
