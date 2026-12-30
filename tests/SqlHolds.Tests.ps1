# What is held on one computer is held on the other one too, when it opens the archive from the database. Two computers with real files, a PACS and a database in memory
param([string]$Work = (Join-Path $env:TEMP 'dm-sqlholds'), [int]$Port = 22880, [string]$Only = '')
. "$PSScriptRoot\Own.ps1" -OwnEmpty
$ErrorActionPreference = 'Stop'; . "$PSScriptRoot\RepairLoad.ps1" -More 'SqlCases.cs'; $good = 0; $bad = 0; $nr = 0; $hd = New-Object Dm.Head; $none = New-Object 'Collections.Generic.Dictionary[string,string]'; $l1 = [Text.Encoding]::GetEncoding(28591)
[Dm.SqlFollow]::Every = 100; [Dm.SqlFollow]::Retry = 200; [Dm.SqlFollow]::Slowest = 1000; [Dm.SqlFollow]::Beats = 500; [Dm.SqlFollow]::Fill = $false
function Is($n, $g, $w) { if ("$g" -ceq "$w") { $script:good++ } else { $script:bad++; Write-Host "FAIL $n`: got '$g', want '$w'. Line $((Get-PSCallStack)[1].ScriptLineNumber)" -ForegroundColor Red } }
if (Test-Path -LiteralPath $Work) { Remove-Item -LiteralPath $Work -Recurse -Force }; [void](New-Item -ItemType Directory $Work); $pacs = New-Object Dm.TestPacs $Port
function Run($j) { [void]$j.Start(); if (-not $j.Join(120000)) { throw "$($j.Title) did not finish" }; $j }
function Go($j) { $j = Run $j; if ($j.Error) { throw "$($j.Title): $($j.Error) line $((Get-PSCallStack)[1].ScriptLineNumber)" }; $j }
function List($l) { $r = New-Object 'Collections.Generic.List[Dm.Rec]'; foreach ($x in $l) { $r.Add($x) }; , $r }
function Put($p, [byte[]]$b, $day = 1) { [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($p)); [IO.File]::WriteAllBytes($p, $b); [IO.File]::SetLastWriteTimeUtc($p, (New-Object DateTime 2020, 1, $day, 0, 0, 0, ([DateTimeKind]::Utc))) }
function Bare([byte[]]$b) { , (Part $b (Data-At $b)) }
function Other([byte[]]$b) { $b[$b.Length - 5] = $b[$b.Length - 5] -bxor 1; , $b }
function Cut($nr) { $b = Native $nr; , (Part $b 0 ($b.Length - 2000)) }
# ---- a computer
function New-Case { foreach ($x in @($script:pcs)) { if ($x) { $x.Shut() } }; $script:pcs = @(); $script:nr++; $script:dir = "$Work\$nr"; $script:world = New-Object Dm.SqlWorld; $world.Db = New-Object Dm.FakeDb; $script:saved = "$dir\pacs"; [void](New-Item -ItemType Directory $saved -Force); $pacs.Reset(); $pacs.Images.Clear(); $pacs.SaveTo = $saved }
function New-Pc([string]$n) { $script:fault = New-Object Dm.SqlFault; $p = $world.Pc($dir, $n, "$dir\in $n", $fault); [void][IO.Directory]::CreateDirectory("$dir\in $n"); $script:pcs += $p; $p }
function Open-Pc($p) { $j = Go (New-Object Dm.LoadJob($p.Home, $p.Target, $none)); $p.Cat = $j.Cat; $p.St = $j.St }
function Scan($p, [switch]$Full) { $s = New-Object Dm.Scanner($p.Root, $p.Home, [bool]$Full, $p.Cat); $s.St = $p.St; $p.Cat = (Go $s).Result; if ($p.F) { $p.F.Cat = $p.Cat } }
function Result($p, $j) { if ($j.Result) { $p.Cat = $j.Result }; if ($p.F) { $p.F.Cat = $p.Cat } }
function Repair($p, [switch]$Here) { $j = New-Object Dm.RepairJob $p.Cat, $p.St, $p.Cat.Where('repair'), "$dir\work $($p.Name)\Repaired", ([bool]$Here), "$dir\work $($p.Name)\Originals"; $j.MayOverwrite = [bool]$Here; Result $p (Go $j) }
function Allow($p, [bool]$on = $true) { Result $p (Go (New-Object Dm.AllowJob $p.Cat, $p.St, (List ($p.Cat.Files | Where-Object { if ($on) { "$($_.Kind)" -eq 'Held' } else { $_.Ok -and $_.Mend } })), $on)) }
function Pick($p, $how, $main) { $w = New-Object 'Collections.Generic.List[Dm.Want]'; $m = $p.Cat.Files | Where-Object { $_.Path -eq "$($p.Root)\$main" }; $w.Add((New-Object Dm.Want($m, $how, $m, 'sent'))); Result $p (Go (New-Object Dm.PickJob($p.Cat, $p.St, $w, "$dir\work $($p.Name)\New image IDs", $null))) }
$anon = [Dm.Fixes]::Add($null, (New-Object 'Collections.Generic.List[Dm.Rule]'), $null, $null, '', [string[]]@('name', 'id', 'birth', 'owner', 'vet', 'acc', 'note', 'private', 'clinic'))
function Wash($p) { $j = [Dm.Prep]::Edit($p.Cat, $anon.Rules, $none, $p.Root, "$dir\work $($p.Name)\Copies", $false, $false, $p.St, $false, $true); $j.Hide = $anon.Mark; [void](Go (Go $j).Next) }
# Like the window: news from the database, and the archive is opened again when another computer holds something. $true when all is read and copied
function Live($p, [int]$ms = 20000) {
    if (-not $p.F) { $p.Follow() }; $w = [Diagnostics.Stopwatch]::StartNew(); $quiet = 0; $script:again = 0
    while ($w.ElapsedMilliseconds -lt $ms) { $p.Beat(); if ($p.F.GotHolds -and -not $p.F.HasNews) { $script:again++; $p.Shut(); Open-Pc $p; $p.Follow() }; $p.St.Flush(); if ($p.F.Phase -eq 'follow' -and $p.F.Idle -and -not $p.F.Problem) { $quiet++; if ($quiet -gt 25) { return $true } } else { $quiet = 0 }; Start-Sleep -Milliseconds 40 }
    Write-Host "  $($p.Name): $($p.F.Phase) $($p.F.Problem) $($p.F.GotHolds) $($p.Said())"; $false
}
function Copy-Files($a, $b) { foreach ($f in [IO.Directory]::GetFiles($a.Root)) { $t = "$($b.Root)\$([IO.Path]::GetFileName($f))"; [IO.File]::Copy($f, $t, $true); [IO.File]::SetLastWriteTimeUtc($t, [IO.File]::GetLastWriteTimeUtc($f)) } }
# The archive of the first computer is opened on another one that has never seen it
function Take-Over($a, [string]$n = 'B') { Is 'copied' (Live $a) 'True'; $b = New-Pc $n; Copy-Files $a $b; $a.F.Dispose(); $a.F = $null; [void](Go ($world.Fetch($a, $b, $b.Root))); Open-Pc $b; $b }
function May($p) { $h = $false; "$($p.F.MaySend([ref]$h))" }
function Send($p) { if ((-not $p.F) -or (May $p)) { $script:sent = [pscustomobject]@{ Done = 'not allowed' }; return }; $t = New-Object Dm.Target; $t.Calling = 'MIGRATOR'; $t.Timeout = 5; $t.Retries = 1; $t.RetrySeconds = 1; $t.EndMinutes = 0.05; $t.Nodes.Add([Dm.Node]::Make('127.0.0.1', $Port, 50, 0, 0, 0)); $script:sent = Go (New-Object Dm.Sender($t, $p.Cat.Files, $none, 'KLINIK01', $p.Root, $p.St)); Start-Sleep -Milliseconds 150 }
function Got { $f = [IO.Directory]::GetFiles($saved); "$($f.Count) $(@($f | Where-Object { $l1.GetString([IO.File]::ReadAllBytes($_)).Contains('Testsson') }).Count)" }
# Every file: +: repaired, *: a copy with a new ID
function Shown($p) { ($p.Cat.Files | ForEach-Object { "$($_.Name)$(if ($_.Path -like '*New image IDs*') { '*' } elseif ($_.Path -like '*\Repaired\*') { '+' }):$(if ("$($_.Kind)" -ne 'Ok') { "$($_.Kind)".ToLower() } elseif ($_.Dup) { 'dup' } elseif ($_.Need) { 'need' } elseif ($_.Sent) { 'sent' } else { 'ready' })" } | Sort-Object { -join ($_.ToCharArray() | ForEach-Object { ([int]$(if ($_ -eq "+") { 126 } else { $_ })).ToString("x4") }) }) -join ' ' }
function Honest($n, $p) { Is "$n`: all that is called sent is in the PACS" @($p.Cat.Files | Where-Object { $_.Sent -and $_.Ok -and -not $_.Dup } | Where-Object { [void]$hd.Load($p.St.PathOf($_, $p.Root)); -not $pacs.Images.ContainsKey($hd.Str([uint32]0x00080018)) }).Count 0 }
function Case([string]$n, [scriptblock]$do) { if ($Only -and $n -notmatch $Only) { return }; $b0 = $script:bad; New-Case; try { . $do } catch { $script:bad++; Write-Host "FAIL $n`: $($_.Exception.Message) $($_.ScriptStackTrace -replace '\s+', ' ')" -ForegroundColor Red }; "$(if ($script:bad -gt $b0) { 'FAIL' } else { 'ok  ' }) $n" }
$pcs = @()

Case 'nothing is held: nothing is asked again' { $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Put "$($a.Root)\b.dcm" (Native 2); Open-Pc $a; Scan $a; $b = Take-Over $a; Is 'read' (Live $b) 'True'; Is 'not opened again' $again 0; Send $b; Is 'sent' "$($sent.Done) $(Shown $b)" '2 a.dcm:sent b.dcm:sent'; Is 'and the other one knows' "$(Live $b)" 'True'; $b.Shut(); Is 'A' (Live $a) 'True'; Send $a; Is 'nothing twice' $sent.Done 0 }
Case 'the database goes away before the first reading' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Put "$($a.Root)\b.dcm" (Native 2); Open-Pc $a; Scan $a; Is 'a' (Live $a) 'True'; Send $a; Is 'A has sent' $sent.Done 2; $b = Take-Over $a; Is 'not read yet' ([Dm.SqlFollow]::IsFresh($b.Home)) 'True'; $fault.Gone = $true; $b.Follow(); $w = [Diagnostics.Stopwatch]::StartNew(); while ($b.F.Phase -ne 'down' -and $w.ElapsedMilliseconds -lt 60000) { Start-Sleep -Milliseconds 30 }
    Is 'away' $b.F.Phase 'down'; Is 'held' (May $b) 'wait'; Send $b; Is 'nothing is sent' "$($sent.Done) $($pacs.Images.Count)" 'not allowed 2'; $b.Shut(); Open-Pc $b; $b.Follow(); Start-Sleep -Milliseconds 600; Is 'also after a restart' (May $b) 'wait'; $fault.Gone = $false; $b.F.TryNow(); Is 'read' (Live $b) 'True'; Is 'then it may' "$(May $b)|$([Dm.SqlFollow]::IsFresh($b.Home))" '|False'; Send $b; Is 'nothing is left' $sent.Done 0
}
Case 'anonymise.txt: chosen but not done' { $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Put "$($a.Root)\b.dcm" (Native 2); Open-Pc $a; Scan $a; $a.St.Hide(1, ''); $a.St.Cover($a.Cat.Files); $b = Take-Over $a; Is 'held from the start' $b.St.Hiding 1; Send $b; Is 'before the reading' (Got) '0 0'; Is 'read' (Live $b) 'True'; Send $b; Is 'nothing is sent' "$($sent.Done) $(Got)" '0 0 0'; $b.Shut(); Open-Pc $b; Scan $b -Full; Is 'after a scan' (Live $b) 'True'; Send $b; Is 'nor after a scan' (Got) '0 0' }
Case 'anonymise.txt: anonymised copies' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Put "$($a.Root)\b.dcm" (Native 2); Open-Pc $a; Scan $a; Wash $a; $b = Take-Over $a; Is 'level' "$($b.St.Hiding)" 2; Put "$($b.Root)\c.dcm" (Native 3); Is 'read' (Live $b) 'True'; Scan $b; Is 'read' (Live $b) 'True'; Send $b; Is 'never a name' (Got).Split(' ')[1] 0; Is 'the new image waits' (Shown $b).Contains('c.dcm:need') 'True'; Honest 'copies' $b
    # the copies cannot be reached
    New-Case; $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Open-Pc $a; Scan $a; Wash $a; $b = Take-Over $a; [IO.Directory]::Move("$dir\work A", "$dir\away"); Is 'read' (Live $b) 'True'; Send $b; Is 'no copy, so nothing' (Got) '0 0'
}
Case 'same-id.txt' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1) 1; Put "$($a.Root)\b.dcm" (Other (Native 1)) 2; Open-Pc $a; Scan $a; Pick $a 'none' 'b.dcm'; $s = Shown $a; $b = Take-Over $a; Is 'none is sent: the same there' (Shown $b) $s; Is 'read' (Live $b) 'True'; Send $b; Is 'none' "$($sent.Done) $(Shown $b)" "0 $s"; Scan $b -Full; Is 'after a scan' (Shown $b) $s
    New-Case; $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1) 1; Put "$($a.Root)\b.dcm" (Other (Native 1)) 2; Open-Pc $a; Scan $a; Pick $a 'one' 'b.dcm'; $s = Shown $a; $b = Take-Over $a; Is 'read' (Live $b) 'True'; Is 'one: the same there' "$(Shown $b) $($b.Cat.Undecided)" "$s 0"; Send $b; Is 'only the chosen one' $sent.Done 1; $f = [IO.File]::ReadAllBytes(@([IO.Directory]::GetFiles($saved))[0]); $o = Other (Native 1); Is 'it is that one' $f[$f.Length - 5] $o[$o.Length - 5]
    # the choice is made while the other computer has its own list
    New-Case; $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1) 1; Put "$($a.Root)\b.dcm" (Other (Native 1)) 2; Open-Pc $a; Scan $a; $b = Take-Over $a; Is 'read' (Live $b) 'True'; $b.F.Dispose(); $b.F = $null; Pick $a 'none' 'a.dcm'; Is 'A' (Live $a) 'True'; $a.Shut(); Is 'B' "$(Live $b) $again" 'True 1'; Is 'the choice came' (Shown $b) 'a.dcm:clash b.dcm:clash'; Send $b; Is 'none' $sent.Done 0
}
Case 'repaired.dat' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Put "$($a.Root)\b.dcm" (Bare (Native 2)); Open-Pc $a; Scan $a; Repair $a; $s = Shown $a; Is 'repaired' $s 'a.dcm:ready b.dcm:repaired b.dcm+:ready'; $b = Take-Over $a; Is 'read' (Live $b) 'True'; Is 'the same there' (Shown $b) $s; Send $b; Is 'the repaired file is sent' "$($sent.Done) $(Shown $b)" '2 a.dcm:sent b.dcm:repaired b.dcm+:sent'; Honest 'repaired' $b; Scan $b -Full; Is 'after a scan' (Shown $b) 'a.dcm:sent b.dcm:repaired b.dcm+:sent'
    New-Case; $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Put "$($a.Root)\b.dcm" (Bare (Native 2)); Open-Pc $a; Scan $a; Repair $a; Is 'A' (Live $a) 'True'; $b = New-Pc 'B'; Copy-Files $a $b; $a.Shut(); [void](Go ($world.Fetch($a, $b, $b.Root))); [IO.Directory]::Move("$dir\work A", "$dir\away"); Open-Pc $b; Is 'read' (Live $b) 'True'; Send $b; Is 'its folder is away: neither is sent' "$($pacs.Images.Count) $($sent.Failed) $(Shown $b)" '1 1 a.dcm:sent b.dcm:repaired b.dcm+:ready'; Honest 'away' $b
}
Case 'an image that is not complete' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Put "$($a.Root)\d.dcm" (Cut 4); Open-Pc $a; Scan $a; Repair $a; $b = Take-Over $a; Is 'read' (Live $b) 'True'; Is 'held there' (Shown $b) 'a.dcm:ready d.dcm:repaired d.dcm+:held'; Send $b; Is 'not sent' $sent.Done 1; Scan $b -Full; Is 'after a scan' (Live $b) 'True'; Send $b; Is 'nor after a scan' "$($sent.Done) $($pacs.Images.Count)" '0 1'
    $b.F.Dispose(); $b.F = $null; Is 'A again' (Live $a) 'True'; Allow $a; Is 'allowed' (Shown $a) 'a.dcm:sent d.dcm:repaired d.dcm+:ready'; Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null; Is 'B hears it' "$(Live $b) $(Shown $b)" 'True a.dcm:sent d.dcm:repaired d.dcm+:ready'
    $b.F.Dispose(); $b.F = $null; Is 'A again' (Live $a) 'True'; Allow $a $false; Is 'held again' (Shown $a) 'a.dcm:sent d.dcm:repaired d.dcm+:held'; Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null; Is 'B hears that too' "$(Live $b) $(Shown $b)" 'True a.dcm:sent d.dcm:repaired d.dcm+:held'; Send $b; Is 'and sends nothing' "$($sent.Done) $($pacs.Images.Count)" '0 1'
}
Case 'an image that is not complete, repaired in its place' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Put "$($a.Root)\d.dcm" (Cut 4); Open-Pc $a; Scan $a; Repair $a -Here; Is 'held' (Shown $a) 'a.dcm:ready d.dcm:held'; $b = Take-Over $a; Is 'read' (Live $b) 'True'; Is 'held there' (Shown $b) 'a.dcm:ready d.dcm:held'; Send $b; Scan $b -Full; Is 'after a scan' (Live $b) 'True'; Send $b; Is 'not sent' "$($sent.Done) $($pacs.Images.Count) $(Shown $b)" '0 1 a.dcm:sent d.dcm:held'
}
Case 'the row is missing or damaged: the archive is not opened' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Open-Pc $a; Scan $a; $a.St.Hide(1, ''); $a.St.Cover($a.Cat.Files); Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null; $no = $world.Of($a).No
    foreach ($m in 'damaged', 'missing') { $d = $world.New(); $d.Open(); $h = $null; $me = $d.Computer('spoil', 'S', 'u'); [void]$d.Take($no, $me, $true, [ref]$h); $k = New-Object 'Collections.Generic.List[Dm.Key]'; $k.Add([Dm.SqlTab]::KeyOf([string[]]'holds')); $r = New-Object 'Collections.Generic.List[Dm.SqlRow]'; $r.Add([Dm.SqlTab]::Holds.Row($k[0], [object[]]([long]5, [byte[]](1, 2, 3)))); if ($m -eq 'missing') { $d.Write([Dm.SqlTab]::Holds, $no, 0, $me, $null, $k, [NullString]::Value, $null) } else { $d.Write([Dm.SqlTab]::Holds, $no, 0, $me, $r, $null, [NullString]::Value, $null) }; $d.Dispose()
        $c = New-Pc "C$m"; Copy-Files $a $c; $j = Run ($world.Fetch($a, $c, $c.Root)); Is $m "$($j.Error -match "held.*$m.*not opened") $([IO.File]::Exists("$($c.Home)\catalog.bin"))" 'True False' }
}
Case 'both have changed something while one was away' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Put "$($a.Root)\d.dcm" (Cut 4); Put "$($a.Root)\e.dcm" (Cut 5); Open-Pc $a; Scan $a; Repair $a; Allow $a; Is 'allowed' (Shown $a) 'a.dcm:ready d.dcm:repaired d.dcm+:ready e.dcm:repaired e.dcm+:ready'; $b = Take-Over $a; Is 'read' (Live $b) 'True'; $b.F.Dispose(); $b.F = $null
    $b.St.Hide(1, ''); $b.St.Cover($b.Cat.Files); Allow $a $false; Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null; Is 'B' "$(Live $b) $again $($b.St.Hiding)" 'True 1 1'; Is 'both holds' ((Shown $b) -replace 'need', 'ready') 'a.dcm:ready d.dcm:repaired d.dcm+:held e.dcm:repaired e.dcm+:held'; Send $b; Is 'nothing is sent' "$($sent.Done) $($pacs.Images.Count)" '0 0'; $b.F.Dispose(); $b.F = $null; Is 'and A gets it back' "$(Live $a) $($a.St.Hiding)" 'True 1'
}
Case 'a list of its own from before' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Open-Pc $a; Scan $a; $a.St.Hide(1, ''); $a.St.Cover($a.Cat.Files); Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null; $b = New-Pc 'B'; Copy-Files $a $b; Start-Sleep -Milliseconds 50; Open-Pc $b; Scan $b; $b.Shut(); $j = Go ($world.Fetch($a, $b, $b.Root)); Is 'its own list is kept' $j.Kept 'True'; Open-Pc $b; $b.Follow(); Is 'nothing before the reading' "$([Dm.SqlFollow]::IsFresh($b.Home) -or $b.F.GotHolds -or $b.St.Hiding -eq 1)" 'True'; Is 'read' (Live $b) 'True'; Is 'held' $b.St.Hiding 1; Send $b; Is 'nothing is sent' $sent.Done 0
}
function Down($p) { $script:fault.Gone = $true; $p.Follow(); $w = [Diagnostics.Stopwatch]::StartNew(); while ($p.F.Phase -ne 'down' -and $w.ElapsedMilliseconds -lt 60000) { Start-Sleep -Milliseconds 30 } }
function Harm($a, $t, $k, $col, $v, $no = 0) { [Dm.SqlCheck]::Harm($world, $world.Of($a).No, $t, $no, $k, $col, $v) }
Case 'its own list is kept, and then the database is gone for good' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Open-Pc $a; Scan $a; $a.St.Hide(1, ''); $a.St.Cover($a.Cat.Files); Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null; $b = New-Pc 'B'; Copy-Files $a $b; Start-Sleep -Milliseconds 50; Open-Pc $b; Scan $b; $b.Shut(); $j = Go ($world.Fetch($a, $b, $b.Root)); Is 'kept' $j.Kept 'True'
    Open-Pc $b; Down $b; Is 'held at once' $b.St.Hiding 1; Is 'not read' (May $b) 'wait'; [Dm.SqlFollow]::Alone($b.Home, $b.F); Is 'the user goes on alone' (May $b) ''; Send $b; Is 'what was read is still held' "$($sent.Done) $(Got)" '0 0 0'
}
Case 'an archive that was open here before cannot be opened again: what was read counts' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Open-Pc $a; Scan $a; $b = Take-Over $a; Is 'read' (Live $b) 'True'; $b.Shut(); Put "$($a.Root)\z.dcm" (Native 9); Scan $a; Is 'A' (Live $a) 'True'; $a.St.Hide(1, ''); $a.St.Cover($a.Cat.Files); Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null
    [IO.File]::Move("$($b.Root)\a.dcm", "$dir\a.dcm"); $j = Run ($world.Fetch($a, $b, $b.Root)); Is 'not opened' ($j.Error -match 'not the ones') 'True'; [IO.File]::Move("$dir\a.dcm", "$($b.Root)\a.dcm"); Is 'it waits' ([Dm.SqlFollow]::Waits($b.Home)) 'True'; Open-Pc $b; Is 'held' "$($b.St.Hiding) $([Dm.SqlFollow]::Waits($b.Home))" '1 False'
}
Case 'another database does not take the stop away' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Open-Pc $a; Scan $a; $b = Take-Over $a; $world.Db = New-Object Dm.FakeDb; Is 'all is copied to the new one' (Live $b) 'True'; Is 'still held' "$(May $b) $($b.F.Unread)" 'wait True'; $b.Shut(); Open-Pc $b; Is 'also after a restart' "$(Live $b) $(May $b)" 'True wait'; [Dm.SqlFollow]::Alone($b.Home, $b.F); Is 'after a yes' (May $b) ''; $b.Shut(); Open-Pc $b; Is 'for good' "$(Live $b) $(May $b)" 'True '
    [Dm.SqlFollow]::Keep($b.Home); $b.Shut(); Open-Pc $b; Is 'the same database reads it all, and then it may' "$(Live $b) $(May $b)" 'True '
}
Case 'damaged: a clinic link' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Open-Pc $a; Scan $a; $a.Links['KLINIK01'] = 'North'; $b = Take-Over $a; Is 'read' "$(Live $b) $($b.Links['KLINIK01'])" 'True North'; $b.Shut(); $k = [Dm.SqlTab]::KeyOf([string[]]'KLINIK01'); Harm $a ([Dm.SqlTab]::Clinics) $k 1 'South'
    Open-Pc $b; Is 'read' (Live $b) 'True'; Is 'not used, and nothing is sent' "$($b.Links['KLINIK01']) $(May $b) $($b.F.Harm)" 'North wait Clinic links, AE titles or corrections from another computer are damaged in the database'; $b.Links['X'] = 'Y'; $b.F.Lists($b.Links, $b.Aes, $b.Off, '', $b.Parts.Pack()); [void](Live $b); $d = $world.New(); Is 'nothing is replaced' ([Dm.SqlCheck]::Rows($d, [Dm.SqlTab]::Clinics, $world.Of($a).No, 0).Count) 1
    $b.Shut(); Open-Pc $b; Down $b; Is 'also when the database is away' (May $b) 'wait'; $script:fault.Gone = $false; $b.F.TryNow(); Is 'read' (Live $b) 'True'; [Dm.SqlFollow]::Alone($b.Home, $b.F); Is 'after a yes' "$(May $b)[$($b.F.Harm)]" '[]'; Is 'then it is saved' "$(Live $b) $([Dm.SqlCheck]::Rows($d, [Dm.SqlTab]::Clinics, $world.Of($a).No, 0).Count)" 'True 2'
}
Case 'send as they are clears only what waits here' {
    $a = New-Pc 'A'; foreach ($i in 1..3) { Put "$($a.Root)\$i.dcm" (Native $i) }; Open-Pc $a; Scan $a; $b = Take-Over $a; Is 'read' (Live $b) 'True'; $b.Shut(); Is 'A' (Live $a) 'True'; $f = @($a.Cat.Files | Sort-Object Name); $w = [Dm.EditJob]::NeedText + ' #0a1b2c3d'; $a.St.Need($f[0], $w); $a.St.Need($f[1], [Dm.EditJob]::NeedText); $a.St.Flush(); Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null
    Open-Pc $b; Is 'read' (Live $b) 'True'; $g = @($b.Cat.Files | Sort-Object Name); $b.St.Need($g[2], [Dm.EditJob]::NeedText); Is 'three wait' (Shown $b) '1.dcm:need 2.dcm:need 3.dcm:need'; $j = Go (New-Object Dm.AsTheyAre($b.Cat, $b.St)); Is 'only the one from here' "$($j.Done) $($j.Kept) $(Shown $b)" '1 2 1.dcm:need 2.dcm:need 3.dcm:ready'; Is 'in words' $b.St.WhyNeed($g[1]) 'A correction on another computer is not finished'
    Is 'B' (Live $b) 'True'; Send $b; Is 'one is sent' "$($sent.Done) $(Shown $b)" '1 1.dcm:need 2.dcm:need 3.dcm:sent'; $b.Shut(); Open-Pc $b; [void](Go (New-Object Dm.AsTheyAre($b.Cat, $b.St))); Is 'also after a restart' $b.St.NeedCount 2; Is 'B' (Live $b) 'True'; $b.Shut()
    Is 'A' (Live $a) 'True'; Is 'the first computer keeps its own words' "$($a.St.WhyNeed($f[0]))|$($a.St.WhyNeed($f[1]))" "$w|$([Dm.EditJob]::NeedText)"; $a.St.NeedDone($f[0]); $a.St.NeedDone($f[1]); $a.St.Flush(); Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null; Open-Pc $b; Is 'read' (Live $b) 'True'; Is 'free when the other one is done' (Shown $b) '1.dcm:ready 2.dcm:ready 3.dcm:sent'
}
foreach ($how in 'anonymise', 'corrected', 'sent') { Case "Clone: a batch that another computer works with, $how" {
    $p = New-Object Dm.ClonePlan; $p.From = 'folder'; $p.To = 'pacs'; $p.Space = "$dir\space"; $p.Folder = "$dir\server"; Put "$dir\server\a.dcm" (Native 1); Put "$dir\server\b.dcm" (Native 2); $cl = New-Object Dm.Clone("$dir\home", $p)
    $lift = { param($shared) $cl.Approve(1); $j = New-Object Dm.CloneJob $cl; $t = New-Object Dm.Target; $t.Calling = 'MIGRATOR'; $t.Timeout = 5; $t.RetrySeconds = 1; $t.EndMinutes = 0.05; $t.Nodes.Add([Dm.Node]::Make('127.0.0.1', $Port, 50, 0, 0, 0)); $j.Pacs = $t; $j.DefaultAe = 'ARKIV'; if ($shared) { $j.Shared = $shared.St; $j.SharedRoot = $shared.Root; $j.Sql = $shared.F }; [void](Run $j); Start-Sleep -Milliseconds 150; "$($j.Error)|$($j.WaitSay -like 'Batch 1 is not uploaded*')" }
    try {
        [void](Go (New-Object Dm.CloneList $cl)); $j = New-Object Dm.CloneJob $cl; $j.Fetch = $true; [void](Go $j); $b = New-Pc 'B'; $b.Root = "$dir\space\Batch 1"; $b.Home = "$dir\home\state\Batch 1"; [void][IO.Directory]::CreateDirectory($b.Home); Open-Pc $b; Scan $b; Is 'B' (Live $b) 'True'; $b.F.Dispose(); $b.F = $null
        $a = New-Pc 'A'; Copy-Files $b $a; [void](Go ($world.Fetch($b, $a, $a.Root))); Open-Pc $a; Is 'A' (Live $a) 'True'; switch ($how) { 'anonymise' { $a.St.Hide(1, ''); $a.St.Cover($a.Cat.Files) } 'corrected' { foreach ($r in $a.Cat.Files) { $a.St.Need($r, [Dm.EditJob]::NeedText) } } 'sent' { Send $a; Is 'A has sent' $sent.Done 2 } }; Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null; $n0 = $pacs.Got
        $b.Shut(); Is 'another archive is open' (& $lift $null) '|True'; Is 'nothing leaves' ($pacs.Got - $n0) 0; Open-Pc $b; Is 'open, but the database is off' (& $lift $b) '|True'; Is 'nothing leaves then either' ($pacs.Got - $n0) 0
        Is 'B reads it' (Live $b) 'True'; $e = & $lift $b; Is 'then the batch itself is asked' $e '|False'; Is 'and nothing is sent that should not be' ($pacs.Got - $n0) 0
    } finally { $cl.Dispose() }
} }
Case 'damaged: what is held' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Open-Pc $a; Scan $a; $b = Take-Over $a; Is 'read' (Live $b) 'True'; $b.Shut(); Is 'A' (Live $a) 'True'; $a.St.Hide(1, ''); $a.St.Cover($a.Cat.Files); Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null; Harm $a ([Dm.SqlTab]::Holds) ([Dm.SqlTab]::KeyOf([string[]]'holds')) 1 ([byte[]](1, 2, 3))
    Open-Pc $b; Is 'read' (Live $b) 'True'; Is 'nothing is sent' "$(May $b) $($b.F.Harm)" 'wait What another computer holds back is damaged in the database'; $b.Shut(); Open-Pc $b; Down $b; Is 'also when the database is away' (May $b) 'wait'; $script:fault.Gone = $false; $b.F.TryNow(); Is 'read' (Live $b) 'True'; [Dm.SqlFollow]::Alone($b.Home, $b.F); Is 'after a yes' "$(Live $b) $(May $b)" 'True '; $b.Shut(); Open-Pc $b; Is 'the row is whole again' "$(Live $b) $(May $b)" 'True '
}
Case 'damaged: a correction and an answer' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1); Put "$($a.Root)\b.dcm" (Native 2); Put "$($a.Root)\c.dcm" (Native 3); Open-Pc $a; Scan $a; $b = Take-Over $a; Is 'read' (Live $b) 'True'; $b.Shut(); Is 'A' (Live $a) 'True'; $f = @($a.Cat.Files | Sort-Object Name); $a.St.Need($f[0], 'look at it'); $a.St.Bad($f[1], 'refused'); $a.St.Flush(); Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null
    $d = $world.New(); $no = $d.Pacs($world.Of($a).No, [Dm.SqlTab]::KeyOf([string[]]('', 'pacs.example.net|104|test')), 'Test pacs', 'x'); Harm $a ([Dm.SqlTab]::Corrections) $f[0].Sop 8 $null; Harm $a ([Dm.SqlTab]::Status) $f[1].Sop 1 ([Dm.SqlCheck]::Proof($f[1])) $no; Harm $a ([Dm.SqlTab]::Status) $f[1].Sop 0 ([byte]1) $no
    Open-Pc $b; Is 'read' (Live $b) 'True'; Is 'it is held, and not called sent' (Shown $b) 'a.dcm:need b.dcm:ready c.dcm:ready'; Is 'it is told' "$($b.Said() -match '2 rows about images')" 'True'; Send $b; Is 'the others are sent' "$($sent.Done) $(Shown $b)" '2 a.dcm:need b.dcm:sent c.dcm:sent'; Honest 'damaged' $b; $b.Shut(); Is 'the first computer is not disturbed' "$(Live $a) $($a.St.WhyNeed($f[0]))" 'True look at it'
}
Case 'damaged: a file that waits for a choice looks as if it does not' {
    $a = New-Pc 'A'; Put "$($a.Root)\a.dcm" (Native 1) 1; Put "$($a.Root)\b.dcm" (Other (Native 1)) 2; Open-Pc $a; Scan $a; Is 'it waits' (Shown $a) 'a.dcm:ready b.dcm:clash'; Is 'A' (Live $a) 'True'; $a.F.Dispose(); $a.F = $null; Harm $a ([Dm.SqlTab]::Files) ([Dm.SqlTab]::KeyOf([string[]]('', 'b.dcm'))) 6 ([byte]0); $b = New-Pc 'B'; Copy-Files $a $b; $j = Go ($world.Fetch($a, $b, $b.Root)); Open-Pc $b; Is 'left out until the next scan' (Shown $b) 'a.dcm:ready'
}
foreach ($x in @($pcs)) { if ($x) { $x.Shut() } }; "PowerShell $($PSVersionTable.PSVersion): $good good, $bad bad"; if ($bad) { exit 1 }; exit 0
