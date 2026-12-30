# Auto send against invented images, folders of its own and test PACS on 127.0.0.1. In every case the files are counted and compared before and after: none may be lost. Works in Windows PowerShell 5.1 and PowerShell 7.
param([string]$Work = (Join-Path $env:TEMP 'dm-auto-test'), [int]$Port = 23200, [string]$Kill = '', [int]$Nth = 1, [int]$Many = 20000, [string]$Only = '', [switch]$Bare)   # Bare: the lane is not told what Send holds, to see that the tests of the holds then fail
. "$PSScriptRoot\Own.ps1" -OwnEmpty -OwnChild:([bool]$Kill)
$ErrorActionPreference = 'Stop'; . "$PSScriptRoot\Load.ps1"
$H = [Dm.AutoHooks]; $H::Settle = 300; $H::Look = 1000; $H::Soon = 700; $H::Grace = 1500; $H::Quiet = 800; $H::Away = 1500; $H::Probe = 600; $H::Stuck = 700; $H::Give = 4000; $H::Rounds = 2
function New-Set([string]$Dir, [int]$At, [string]$Pacs = 'p1', [string]$Called = 'ARCHIVE') {
    $t = New-Object Dm.Target; $t.Calling = 'SENDER'; $t.Timeout = 10; $t.RetrySeconds = 1; $t.Connections = 4; $t.Nodes.Add([Dm.Node]::Make('127.0.0.1', $At, 50, 0, 0, 0)); $s = New-Object Dm.AutoSet; $s.Id = 'a1'; $s.Folder = "$Dir\Inbox"; $s.Handled = "$Dir\Handled"; $s.Problems = "$Dir\Problems"; $s.Work = "$Dir\Work"; $s.Home = "$Dir\Home"; $s.PacsId = $Pacs; $s.Called = $Called; $s.Target = $t; $s
}
if ($Kill) {   # the child process that is stopped like by a power failure
    $s = New-Set $Work $Port; if ([IO.File]::Exists("$Work\rules")) { $s.Fix = $true; $s.Fixes = New-Object Dm.Fixes; $s.Fixes.Rules.Add([Dm.Rule]::Make([uint32]0x00100040, 'set', '', 'F')) }; if ([IO.File]::Exists("$Work\far")) { [Dm.TestHooks]::FarDisk = $true }
    if ($Kill -ne 'none') { [Dm.AutoKill]::At($Kill, $Nth) }; $l = New-Object Dm.AutoLane $s; [void]$l.Start(); [IO.File]::WriteAllText("$Work\ready", ''); if ($Kill -eq 'again') { while ($l.Problems -lt 1) { Start-Sleep -Milliseconds 50 }; [void]$l.Again($null, $false) }; for ($i = 0; $i -lt 1200 -and -not [IO.File]::Exists("$Work\stop"); $i++) { Start-Sleep -Milliseconds 100 }; $l.Dispose(); exit
}
$script:ok = 0; $script:bad = 0; $script:caseNr = 0; $gen = [Dm.Gen]; $clock = [Diagnostics.Stopwatch]::StartNew()
function Is($name, $got, $want) { if ("$got" -ceq "$want") { $script:ok++ } else { $script:bad++; Write-Host "FAIL $name`: got '$got', want '$want'" -ForegroundColor Red } }
function Case([string]$Name) { $script:caseNr++; $script:case = $Name; $d = "$Work\c$($script:caseNr)"; [void][IO.Directory]::CreateDirectory("$d\Inbox"); $pacs.Reset(); $pacs.Hash = $true; $d }
function One([string]$Sop, [string]$Kind = 'explicit', [int]$Px = 3000, [string]$Name = 'Max') { , [byte[]]($gen::One($Kind, $Sop, '1.9', '1.9.2', 'P9', $Name, 'Demo Vet', '20200101', $Px, 'ISO_IR 100')) }
function Put([string]$p, [byte[]]$b) { [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($p)); [IO.File]::WriteAllBytes($p, $b) }
function Until([scriptblock]$What, [int]$Sec = 60) { $w = [Diagnostics.Stopwatch]::StartNew(); while (-not (& $What)) { if ($w.Elapsed.TotalSeconds -gt $Sec) { Write-Host "TIMEOUT in $case`: $What" -ForegroundColor Red; if ($script:lane) { Write-Host "  $($lane.Mood) | $($lane.Status) | waiting $($lane.Waiting), problems $($lane.Problems)" }; $script:bad++; return }; Start-Sleep -Milliseconds 30 } }
function Go($Set) { $script:lane = New-Object Dm.AutoLane $Set; [void]$lane.Start() }
function Logs { $x = ''; $r = @(); while ($lane.Log.TryDequeue([ref]$x)) { $r += $x }; $r -join "`n" }
function All([string]$d) { [Dm.Census]::Of("$d\Inbox", "$d\Handled", "$d\Problems") }
function Files([string]$d) { if ([IO.Directory]::Exists($d)) { [Dm.Census]::Count($d, '') } else { 0 } }
function Quiet([string]$d) { Until { (Files "$d\Inbox") -eq 0 -and $lane.Waiting -eq 0 -and $lane.Sending -eq 0 } }
function Why([string]$d) { (@($lane.Issues(100)) | ForEach-Object { "$($_.Name): $($_.What)" } | Sort-Object) -join ' / ' }
# Every handled image is in the PACS with exactly the same content
function Proof([string]$d) { $bad = 0; if ([IO.Directory]::Exists("$d\Handled")) { $h = New-Object Dm.Head; foreach ($f in [IO.Directory]::GetFiles("$d\Handled", '*', 'AllDirectories')) { if ($h.Load($f) -ne 'Ok') { continue }; $s = $h.Str([uint32]0x00080018); if (-not $s) { continue }; if ($pacs.Hashes[$s] -cne [Dm.TestPacs]::HashOf($f)) { $bad++ } } }; $bad }
function Zip([string]$File, $Entries) { Add-Type -AssemblyName System.IO.Compression; [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($File)); $f = [IO.File]::Create($File); $z = New-Object IO.Compression.ZipArchive($f, 'Create'); foreach ($e in $Entries) { $s = $z.CreateEntry($e[0]).Open(); $s.Write($e[1], 0, $e[1].Length); $s.Dispose() }; $z.Dispose(); $f.Dispose() }
function Want([string]$n) { -not $Only -or $n -match $Only }
if ([IO.Directory]::Exists($Work)) { [IO.Directory]::Delete("\\?\$Work", $true) }; [void][IO.Directory]::CreateDirectory($Work); $pacs = New-Object Dm.TestPacs $Port; $pacs2 = New-Object Dm.TestPacs ($Port + 1); $a = [string][char]0xE5; $today = [DateTime]::Now.ToString('yyyy-MM-dd'); $text = [Text.Encoding]::ASCII.GetBytes('This is a note, not an image. ' * 40)

function Say2($n, $v) { Write-Host "SEE  $n => $v" }
function LogsAll { Logs }
function Handled([string]$d) { if ([IO.Directory]::Exists("$d\Handled")) { @([IO.Directory]::GetFiles("$d\Handled", '*', 'AllDirectories') | ForEach-Object { [IO.Path]::GetFileName($_) } | Sort-Object) -join ' ' } else { '' } }
function Still([string]$d, [int]$Ms = 3500) { Start-Sleep -Milliseconds $Ms }
if (Want 'p0111') {
    $d = Case '0111 other content'; $pacs.KeepOld = $true; $pacs.Images['9.1.1'] = 'something else'; Put "$d\Inbox\a.dcm" (One '9.1.1'); $s = New-Set $d $Port; $s.KeepDays = 1; Go $s; Until { $lane.Waiting -eq 0 -and $lane.Sending -eq 0 -and (Files "$d\Inbox") -eq 0 } 20; Still $d 500
    Say2 '0111: handled / problems / row' "$(Handled $d) / $($lane.Problems) / $(@($lane.Latest(1))[0].Kind) $(@($lane.Latest(1))[0].What) / in PACS: $($pacs.Images['9.1.1'])"; $lane.Dispose()
    # and the clean-up takes it away
    $x = @([IO.Directory]::GetDirectories("$d\Handled"))[0]; if ($x) { [IO.Directory]::Move($x, "$d\Handled\" + [DateTime]::Now.AddDays(-5).ToString('yyyy-MM-dd')); Go $s; Start-Sleep 2; Say2 '0111: the only copy after KeepDays' "files left anywhere: $([int]((All $d).Split(' ')[0]))"; $lane.Dispose() }
}
if (Want 'pwarn') {
    foreach ($c in 0xB000, 0xB006, 0xB007) { $d = Case "warn $c"; $pacs.Status = $c; Put "$d\Inbox\w.dcm" (One "9.2.$c"); Go (New-Set $d $Port); Until { (Files "$d\Inbox") -eq 0 } 20; Start-Sleep -Milliseconds 500; Say2 "warning $($c.ToString('X4')): row / problems / log" "$(@($lane.Latest(1))[0].What) / $($lane.Problems) / $((Logs) -replace "`n", ' ;; ')"; $lane.Dispose() }
}
if (Want 'pjunk') {
    $d = Case 'junk names'; Put "$d\Inbox\DICOMDIR" (One '9.3.1'); Put "$d\Inbox\._IM0001" (One '9.3.2'); Put "$d\Inbox\Thumbs.db" (One '9.3.3'); Put "$d\Inbox\ok.dcm" (One '9.3.4'); Go (New-Set $d $Port); Until { (Files "$d\Inbox") -eq 0 } 20; Start-Sleep 1
    Say2 'images with the names DICOMDIR, ._IM0001, Thumbs.db: in PACS / handled / problems / rows' "$(($pacs.Images.Keys | Sort-Object) -join ' ') / $(Handled $d) / $($lane.Problems) / $(@($lane.Latest(9) | ForEach-Object { "$($_.Name): $($_.What)" }) -join ' ; ')"; $lane.Dispose()
}
if (Want 'pzip') {
    $good = One '9.4.1'; $brok = One '9.4.2'; for ($i = 0; $i -lt 200; $i++) { $brok[$i] = 0 }; $trunc = [byte[]](One '9.4.3')[0..100]; $cut = [byte[]](One '9.4.6')[0..1500]
    Zip "$Work\in.zip" @(, @('IM', (One '9.4.5')))
    foreach ($c in @('empty image', 'E.dcm', [byte[]]@()), @('image with a destroyed start', 'B.dcm', $brok), @('first 100 bytes of an image', 'T.dcm', $trunc), @('7z archive', 'more.7z', [byte[]](0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 4, 1, 2, 3, 4)), @('rar archive', 'more.rar', [byte[]](0x52, 0x61, 0x72, 0x21, 0x1A, 7, 1, 0, 1, 2, 3)), @('image named DICOMDIR', 'x/DICOMDIR', (One '9.4.4')), @('zip named Thumbs.db', 'Thumbs.db', [IO.File]::ReadAllBytes("$Work\in.zip")), @('cut image', 'C.dcm', $cut)) {
        $d = Case "zip $($c[0])"; Zip "$d\Inbox\st.zip" @(@('IM1', $good), @($c[1], $c[2])); Go (New-Set $d $Port); Until { (Files "$d\Inbox") -eq 0 } 25; Start-Sleep -Milliseconds 300; Say2 "zip with one image and $($c[0])" "handled: $(Handled $d) / problems: $($lane.Problems) / row: $(@($lane.Latest(1))[0].What) / in PACS $($pacs.Images.Count)"; $lane.Dispose()
    }
    foreach ($c in @('empty', [byte[]]@()), @('destroyed start', $brok)) { $d = Case "loose $($c[0])"; Put "$d\Inbox\x.dcm" $c[1]; Go (New-Set $d $Port); Until { (Files "$d\Inbox") -eq 0 } 25; Start-Sleep -Milliseconds 300; Say2 "the same loose: $($c[0])" "handled: $(Handled $d) / problems: $($lane.Problems) $(Why $d)"; $lane.Dispose() }
}
if (Want 'paddress') {
    # the same PACS in the list gets another address: another server
    $d = Case 'address'; $pacs2.Reset(); $in = @(1..10 | ForEach-Object { , @("IM$_", (One "9.5.$_")) }); Zip "$d\Inbox\study.zip" $in; $pacs.Poison = '9.5.7'; $pacs.PoisonHow = 'C000'; Go (New-Set $d $Port); Until { $lane.Problems -eq 1 }; Say2 'address: first server has' $pacs.Images.Count
    $lane.Change((New-Set $d ($Port + 1))); Start-Sleep 1; [void]$lane.Again($null, $false); Until { (Files "$d\Inbox") -eq 0 -and $lane.Waiting -eq 0 } 25; Start-Sleep 1; Say2 'address changed to another server (same entry), Try again: the new server has / handled / row' "$($pacs2.Images.Count) of 10 / $(Handled $d) / $(@($lane.Latest(1))[0].What)"; $lane.Dispose()
}
if (Want 'pwork') {
    # no root folder: Work is the data folder, and Windows makes no difference between Auto and auto
    foreach ($same in $true, $false) {
        $d = Case "work same=$same"; $mk = { $s = New-Set $d $Port; $s.Id = 'aabbccdd'; $s.Home = "$d\app\auto\aabbccdd"; $s.Work = $(if ($same) { "$d\app" } else { "$d\Work" }); $s }
        Put "$d\Inbox\a.dcm" (One '9.6.1' 'explicit' 3000 'First'); Go (& $mk); Until { (Files "$d\Inbox") -eq 0 } 20; Start-Sleep -Milliseconds 400; $n1 = @([IO.Directory]::GetFiles("$d\app\auto", '*', 'AllDirectories') | ForEach-Object { [IO.Path]::GetFileName($_) }) -join ' '; $lane.Dispose(); $n2 = $(if ([IO.Directory]::Exists("$d\app\auto")) { @([IO.Directory]::GetFiles("$d\app\auto", '*', 'AllDirectories') | ForEach-Object { [IO.Path]::GetFileName($_) }) -join ' ' })
        Go (& $mk); Start-Sleep 1; $rows = @($lane.Latest(9)).Count; Put "$d\Inbox\b.dcm" (One '9.6.1' 'explicit' 3000 'Another patient'); Until { (Files "$d\Inbox") -eq 0 } 20; Start-Sleep -Milliseconds 400
        Say2 "Work same as data folder=$same`: files while it runs [$n1], after closing [$n2], rows after restart $rows; other content with the ID that was sent" "sent: $($pacs.Got) / problems: $($lane.Problems)"; $lane.Dispose()
    }
}
if (Want 'poff') {
    # a clinic is unticked while a batch is on its way
    function Base([string]$d) { $script:home2 = "$d\Data"; [void][IO.Directory]::CreateDirectory($home2); $script:main = New-Object Dm.State($home2, 'x'); $s = New-Object Dm.Scanner("$d\Dicom", $home2, $false, $null); $s.St = $main; [void]$s.Start(); [void]$s.Join(60000); $script:cat = $s.Result }
    foreach ($how in 'Off', 'Split') {
        $d = Case "untick $how"; Put "$d\Dicom\x.dcm" (One '9.7.0'); Base $d; foreach ($i in 1..400) { Put "$d\Inbox\i$i.dcm" (One "9.7.$i" 'explicit' 400) }; $pacs.DelayMs = 60; $mk = { $s = New-Set $d $Port; $s.Main = $main; $s.List = $cat; $s }; Go (& $mk); Until { $pacs.Got -gt 20 } 30; $n = $pacs.Got
        $set = New-Object 'Collections.Generic.HashSet[string]'; [void]$set.Add('Demo Vet'); $s = & $mk; if ($how -eq 'Off') { $s.Off = $set } else { $s.Split = $set }; $lane.Change($s); Start-Sleep 3; $m = $pacs.Got; $pacs.DelayMs = 0; Start-Sleep 4; Say2 "$how is changed in the middle of a batch of 400" "sent before the change $n, 3 s later $m, in the end $($pacs.Got); status: $($lane.Status)"; $lane.Dispose(); $main.Dispose()
    }
    # split name where one part is not ticked, not corrected on the way
    $d = Case 'split part off'; Put "$d\Dicom\x.dcm" (One '9.8.0'); Base $d; Put "$d\Inbox\a.dcm" (One '9.8.1'); $s = New-Set $d $Port; $s.Main = $main; $s.List = $cat; $s.Split = New-Object 'Collections.Generic.HashSet[string]'; [void]$s.Split.Add('Demo Vet'); $s.Off = New-Object 'Collections.Generic.HashSet[string]'; [void]$s.Off.Add("Demo Vet$([char]0x1f)station:CT1"); Go $s; Start-Sleep 4; Say2 'split clinic, one part not ticked, Fix off' "in PACS: $($pacs.Images.ContainsKey('9.8.1')) status $($lane.Status)"; $lane.Dispose(); $main.Dispose()
}
if (Want 'plink') {
    $d = Case 'links'; [void][IO.Directory]::CreateDirectory("$d\Dicom\sub"); cmd /c mklink /J "$d\Jump" "$d\Dicom" | Out-Null; [void][IO.Directory]::CreateDirectory("$d\box"); cmd /c mklink /J "$d\box\in" "$d\Dicom\sub" | Out-Null; $k = @("$d\Dicom"); $unc = "\\localhost\" + $d.Substring(0, 1) + '$' + $d.Substring(2); foreach ($x in "$d\Jump", "$d\Jump\sub", "$d\box\in", "$unc\Dicom", "$unc\Dicom\sub", $d) { Say2 "choose $($x.Replace($d, '<d>').Replace($unc, '<unc d>'))" ([Dm.AutoCheck]::Wrong($x, $k, @())) }
    Say2 'choose the folder where a junction to the DICOM folder lies' ([Dm.AutoCheck]::Wrong("$d\box", $k, @()))
}
if (Want 'pboth') {
    # two computers with the same folder
    $d = Case 'both'; $gen::Many("$d\Inbox", 600, 1200, $true); Put "$d\Inbox\t.txt" $text; Zip "$d\Inbox\z.zip" @(1..20 | ForEach-Object { , @("q$_", (One "9.9.$_")) }); $was = All $d; $s1 = New-Set $d $Port; $s2 = New-Set $d $Port; $s2.Home = "$d\Home2"; $s2.Work = "$d\Work2"; $b = New-Object Dm.AutoLane $s2; Go $s1; [void]$b.Start(); Until { (Files "$d\Inbox") -eq 0 -and $lane.Sending -eq 0 -and $b.Sending -eq 0 } 90; Start-Sleep 3
    Say2 'two programs on one folder: nothing lost / images / problems / proof' "$((All $d) -eq $was) / $($pacs.Images.Count) / $($lane.Problems) $($b.Problems) / $(Proof $d) / $(Why $d)"; $b.Dispose(); $lane.Dispose()
    foreach ($q in 1..6) { $d = Case "both loop $q"; $gen::Many("$d\Inbox", 150, 600, $false); foreach ($i in 1..30) { Put "$d\Inbox\n$i.txt" $text }; $was = All $d; $s1 = New-Set $d $Port; $s2 = New-Set $d $Port; $s2.Home = "$d\Home2"; $s2.Work = "$d\Work2"; $b = New-Object Dm.AutoLane $s2; Go $s1; [void]$b.Start(); Until { (Files "$d\Inbox") -eq 0 -and $lane.Sending -eq 0 -and $b.Sending -eq 0 } 60; Start-Sleep 2; if ((All $d) -ne $was -or (Proof $d)) { Say2 "both loop $q" 'LOST' }; $w = @($lane.Issues(99) | Where-Object What -like '*not saved*').Count + [Math]::Abs(30 - [Dm.Census]::Count("$d\Problems", 'why')); if ($w) { Say2 "both loop ${q}: reasons that are gone" $w }; $b.Dispose(); $lane.Dispose() }
}
if (Want 'pgrow') {
    # a file that is cut exactly where the pixels begin, closed, and goes on after the time of grace
    $d = Case 'grow'; $x = One '9.10.1' 'explicit' 30000; $at = -1; for ($i = 200; $i -lt $x.Length - 4; $i++) { if ($x[$i] -eq 0xE0 -and $x[$i + 1] -eq 0x7F -and $x[$i + 2] -eq 0x10 -and $x[$i + 3] -eq 0) { $at = $i; break } }; Put "$d\Inbox\g.dcm" ([byte[]]$x[0..($at - 1)]); Go (New-Set $d $Port); Start-Sleep 5; Say2 'image that ends exactly before its pixels' "in PACS: $($pacs.Images.Count) handled: $(Handled $d) problems: $(Why $d)"; $lane.Dispose()
    # zeros at the end: the size is set first and the copy was broken off
    $d = Case 'zeros'; $y = [byte[]]$x.Clone(); for ($i = $at + 2000; $i -lt $y.Length; $i++) { $y[$i] = 0 }; Put "$d\Inbox\z.dcm" $y; Go (New-Set $d $Port); Start-Sleep 4; Say2 'broken-off copy with its full size and zeros' "in PACS: $($pacs.Images.Count) handled: $(Handled $d)"; $lane.Dispose()
}
if (Want 'pfull') {
    # the list of what is sent cannot be written (like a full disk): is it sent again and again?
    $d = Case 'seen fails'; foreach ($i in 1..20) { Put "$d\Inbox\i$i.dcm" (One "9.11.$i" 'explicit' 400) }; $was = All $d; $script:hits = 0; $l0 = New-Object Dm.AutoLane (New-Set $d $Port); $script:lane = $l0; $f = [Dm.AutoLane].GetField('seen', 'NonPublic,Instance'); $l0.Paused = $true; [void]$l0.Start(); Until { $null -ne $f.GetValue($l0) }; $sl = $f.GetValue($l0); $ff = $sl.GetType().GetField('f', 'NonPublic,Instance'); $fs = $ff.GetValue($sl); $ro = [IO.File]::Open($fs.Name, 'Open', 'Read', 'ReadWrite'); $ff.SetValue($sl, $ro); $l0.Paused = $false; Start-Sleep 9
    Say2 'the list cannot be written' "sent $($pacs.Got) of 20 images, still in the folder $(Files "$d\Inbox"), handled $(Files "$d\Handled"), nothing lost $((All $d) -eq $was), status $($l0.Status)"; $ff.SetValue($sl, $fs); $ro.Dispose(); Until { (Files "$d\Inbox") -eq 0 } 80; Say2 'and when it can again' "sent $($pacs.Got), handled $(Files "$d\Handled")"; $l0.Dispose()
}
if (Want 'pbreak') {
    # saved but the answer never came: then 0111, also with corrections on the way
    foreach ($fix in $false, $true) { $d = Case "mute fix=$fix"; $pacs.KeepOld = $true; $pacs.Mute = 1; $pacs.MuteSaves = $true; Put "$d\Inbox\m.dcm" (One '9.12.1'); $s = New-Set $d $Port; if ($fix) { $s.Fix = $true; $s.Fixes = New-Object Dm.Fixes; $s.Fixes.Rules.Add([Dm.Rule]::Make([uint32]0x00100010, 'set', '', 'New name')) }; Go $s; Until { (Files "$d\Inbox") -eq 0 } 30; Start-Sleep -Milliseconds 500; Say2 "connection broke after the image was saved, fix=$fix" "handled: $(Handled $d) / problems: $(Why $d) / $(@($lane.Latest(1))[0].What)"; $lane.Dispose() }
}
$pacs.Close(); $pacs2.Close(); Write-Host "done, $bad timeouts"
