# Several jobs send to the same PACS, and the user's limit gives fewer places than there are jobs. The real Auto send and the real PACS to PACS, against PACS in this process on 127.0.0.1
#   powershell -File tests\Turns.Tests.ps1 [-Only 'slow*']
param([string]$Work = (Join-Path $env:TEMP "dm-turns-$PID"), [int]$Port = 23180, [string]$Only = '*', [switch]$Show)
. "$PSScriptRoot\Own.ps1" -OwnEmpty
. "$PSScriptRoot\AutoTools.ps1"
$hooks::Give = 600000; $seats = [Dm.Seats]; $at = "127.0.0.1"; $script:lanes = @(); $script:made = @{}
$trace = New-Object 'Collections.Concurrent.ConcurrentQueue[string]'

function Test([string]$Name, [scriptblock]$Body) {
    if ($Name -notlike $Only) { return }
    $was = $failed; $w = [Diagnostics.Stopwatch]::StartNew(); $x = ''; while ($trace.TryDequeue([ref]$x)) { }; $seats::Trace = $trace; $seats::Most = -1; $seats::TurnMs = 3000
    $script:old = $script:new = $script:r = $script:job = $null; $script:lanes = @(); $script:made = @{}; $script:dir = New-Case ($Name -replace '\W', '')
    try { & $Body } catch { Is "$Name $($_.ScriptStackTrace)" $_ '' }
    if ($job) { $job.Stop = $true; [void]$job.Join(30000) }; $lanes | ForEach-Object { $_.Dispose() }; if ($r) { $r.Dispose() }
    if ($new) { Is "$Name`: every place is given back" $seats::OpenAt($at, $Port + 2) 0; $old.Close(); $new.Close() }
    if ($failed -gt $was) { Write-Host "     the last of what happened with the places (ms, server, who, what, its own, all)"; $trace.ToArray() | Select-Object -Last 40 | ForEach-Object { Write-Host "     $_" } }
    Write-Host "$Name, $([Math]::Round($w.Elapsed.TotalSeconds, 1)) s"
}

# The PACS: Window images may be on their way on one connection, and each takes SlowMs. Nothing is slow until the lists are read
function New-Both([int]$Studies = 30, [int]$Images = 20, [int]$Bytes = 20000) {
    $script:old = New-Object Dm.MemPacs ($Port + 1), 'OLD'; $script:new = New-Object Dm.MemPacs ($Port + 2), 'NEW'; $old.Peers['MIGRATOR'] = "$($Port + 3)"; $old.Peers['NEW'] = "$($Port + 2)"; $new.Window = 16; $old.Fill(1, $Studies, $Images, $Bytes, 'explicit')
}
function New-Job([int]$Limit) {
    $p = New-Object Dm.RelayPlan; $f = $p.From; $f.Host = $at; $f.Port = $Port + 1; $f.Called = 'OLD'; $f.Calling = 'MIGRATOR'; $f.Bind = $at; $f.Listen = $Port + 3; $f.Timeout = 30; $f.Get = $true; $p.Way = 'through'; $p.Hosts = "${at}:$($Port + 2)"; $p.ToAe = 'NEW'; $p.Timeout = 30; $p.ToConnections = $Limit; $p.Pick.What = 'missing'
    $script:r = New-Object Dm.Relay "$dir\relay", $p; $j = New-Object Dm.RelayRead $r, $null; [void]$j.Start(); if (-not $j.Join(60000) -or $j.Error) { throw "The list: $($j.Error)" }
    $script:job = New-Object Dm.RelayJob $r, $null, $r.Find($r.Plan.Pick, $null); $job.RetrySeconds = 1; $job.AskAfter = 0, 0.1, 0.3, 0.5
}
function New-Lane([int]$Limit, [int]$Files, [int]$Nr = 1) {
    $box = "$dir\box$Nr"; for ($i = 1; $i -le $Files; $i++) { Save-File "$box\Inbox\$i.dcm" ([Dm.Gen]::One('explicit', "1.$Nr.9.$i", "1.$Nr.9", "1.$Nr.9.2", "P$Nr", 'Max', 'Demo Vet', '20200101', 20000, 'ISO_IR 100')) }
    $s = New-Set $box; $s.Id = "a$Nr"; $s.Called = 'NEW'; $t = $s.Target; $t.Nodes.Clear(); $t.Nodes.Add([Dm.Node]::Make($at, $Port + 2, 50, 0, 0, 0)); $t.Connections = $Limit; $t.Timeout = 30; $script:made["$Nr"] = $Files; $l = New-Object Dm.AutoLane $s; $script:lanes += $l; $script:lane = $l; $l
}
function Sent([int]$Nr = 1) { $x = $null; [Threading.Monitor]::Enter($new.Studies); try { if ($new.Studies.TryGetValue("1.$Nr.9", [ref]$x)) { $x.Count } else { 0 } } finally { [Threading.Monitor]::Exit($new.Studies) } }
function Moved { $n = $new.Images; foreach ($k in $made.Keys) { $n -= Sent $k }; $n }
# Everybody gets a turn, twice: neither is done meanwhile
function Test-Turns([string]$Name, [int]$Lanes = 1, [int]$Sec = 60) {
    foreach ($round in 1, 2) {
        $m = Moved; Until "$Name, round ${round}: PACS to PACS gets a turn" { (Moved) -gt $m } $Sec
        foreach ($k in 1..$Lanes) { $s = Sent $k; Until "$Name, round ${round}: Auto send $k gets a turn" { (Sent $k) -gt $s } $Sec }
    }
    Is "${Name}: all of them still have something to do" "$($job.Running) $(@(1..$Lanes | Where-Object { (Sent $_) -ge $made["$_"] }).Count)" 'True 0'
}
# Nothing is slow any more: all of it arrives, and nothing twice or changed
function Test-End([string]$Name) {
    $new.SlowMs = 0; $new.KBps = 0; if (-not $job.Join(120000)) { Is "${Name}: PACS to PACS is done in time" $job.OutWait '' }; foreach ($k in @($made.Keys)) { Until "${Name}: Auto send $k is done" { (Sent $k) -eq $made[$k] } 120 }
    $sum = 0; $made.Values | ForEach-Object { $sum += $_ }; Is "${Name}: everything is there" "$($r.Sums()[3]) $($new.Compare($old, $true))" "$($r.Count) $sum extra"
}

# ---- the real jobs. 16 images of 250 ms are on their way when the turn is over: it takes 4 s to finish them, and a turn is 3 s
Test 'slow answers, PACS to PACS was first' {
    New-Both; New-Job 1; $l = New-Lane 1 300; $new.SlowMs = 250; [void]$job.Start(); Until 'it sends' { (Moved) -gt 20 }; [void]$l.Start(); Test-Turns 'slow, PACS to PACS first'; Is 'slow, PACS to PACS first: one connection' $new.MaxSenders 1; Test-End 'slow, PACS to PACS first'
}
Test 'slow answers, Auto send was first' {
    New-Both; New-Job 1; $l = New-Lane 1 300; $new.SlowMs = 250; [void]$l.Start(); Until 'it sends' { (Sent) -gt 20 }; [void]$job.Start(); Test-Turns 'slow, Auto send first'; Is 'slow, Auto send first: one connection' $new.MaxSenders 1; Test-End 'slow, Auto send first'
}
Test 'three jobs and two places' {
    New-Both; New-Job 2; $a = New-Lane 2 300 1; $b = New-Lane 2 300 2; $new.SlowMs = 250; [void]$job.Start(); [void]$a.Start(); Until 'two of them send' { (Moved) -gt 20 -and (Sent 1) -gt 20 }; [void]$b.Start(); Test-Turns 'three jobs' 2; Is 'three jobs: two connections' $new.MaxSenders 2; Test-End 'three jobs'
}
Test 'an image that takes longer than a turn' {
    New-Both 6 2 30MB; New-Job 1; $job.MemoryMost = 40MB; $l = New-Lane 1 60; $new.SlowMs = 1000; $new.KBps = 6000; [void]$job.Start(); Until 'it is on its way' { $job.Streamed -gt 0 -and $new.Senders -gt 0 }; [void]$l.Start(); $s = Sent; Until 'large: Auto send gets the place after it' { (Sent) -gt $s } 90; Is 'large: it was allowed to finish' ((Moved) -ge 1) True; $m = Moved; Until 'large: and then PACS to PACS again' { (Moved) -gt $m } 90; Is 'large: one connection' "$($new.MaxSenders) $($job.Running)" '1 True'; Test-End 'large'
}
Test 'the limit is changed while they run' {
    New-Both 60; New-Job 4; $l = New-Lane 4 1000; $seats::Most = 1; $new.SlowMs = 60; [void]$job.Start(); [void]$l.Start(); Until 'both have sent' { (Moved) -and (Sent) }
    foreach ($n in 4, 1, 0, 1, 2, 1) {
        $seats::Most = $n; $top = if ($n) { $n } else { 8 }; Until "limit ${n}: the PACS sees no more" { $new.Senders -le $top -and $seats::OpenAt($at, $Port + 2) -le $top } 60; $new.ResetMost(); $m = Moved; $s = Sent; Until "limit ${n}: both go on" { (Moved) -gt $m -and (Sent) -gt $s } 60; if ($n -eq 4) { Until 'limit 4: all are used' { $new.Senders -eq 4 } }; Is "limit ${n}: never more" ($new.MaxSenders -le $top) True
    }
    Is 'the limit is changed: both still have something to do' "$($job.Running) $((Sent) -lt 1000)" 'True True'; Test-End 'the limit is changed'
}
Test 'one that has nothing to send does not hold up the other' {
    New-Both; New-Job 1; $l = New-Lane 1 300; $new.SlowMs = 100; $old.Hang = $true; [void]$job.Start(); [void]$l.Start(); Until 'Auto send works' { (Sent) -gt 5 }; $x = ''; while ($trace.TryDequeue([ref]$x)) { }; $s = Sent
    Start-Sleep 10; Until 'nothing to send: the other one goes on' { (Sent) - $s -gt 60 } 60   # a pause is right here: the place must not go to and fro
    $moves = @($trace.ToArray() | Where-Object { $_ -match '\|(open|close|holds)\|' }).Count; Is 'nothing to send: the place stays where it is used' "$moves $((Sent) - $s -gt 60) $($job.Running)" '0 True True'; $old.Hang = $false; $new.SlowMs = 20; Until 'nothing to send: it gets its turn when it has something' { (Moved) -gt 0 } 60; Test-End 'nothing to send'
}

Test 'a PACS with two addresses' {
    # The turns at the two addresses are not the same. Another job holds the second one and never gives it back, and Auto send works at the first
    New-Both; New-Job 1; $r.Plan.Hosts = "${at}:$($Port + 2);localhost:$($Port + 2)"; $o = $seats::Join('localhost', $Port + 2, 'other', 1, $false); $o.Wants = $true; [void]$o.Enter(); $l = New-Lane 1 300; $new.SlowMs = 250; [void]$l.Start(); Until 'it sends' { (Sent) -gt 20 }; [void]$job.Start(); Test-Turns 'two addresses, one of them taken'; Is 'two addresses, one of them taken: one connection' $new.MaxSenders 1
    $o.Leave(); $o.Wants = $false; Test-Turns 'two addresses'; Is 'two addresses: one connection to each at the most' ($new.MaxSenders -le 2) True; $o.Quit(); Test-End 'two addresses'
}

# ---- the rules alone. The others are pretended here
function New-Seats([int]$Server, [int]$Limit, [string[]]$Who) { foreach ($w in $Who) { $x = $seats::Join('demo', $Server, $w, $Limit, $false); $x.Wants = $true; $x } }
function Remove-Seats($l) { foreach ($x in $l) { while ($x.Open) { $x.Leave() }; $x.Quit() } }
Test 'one that does not take its place holds up the others for one turn at the most' {
    $seats::TurnMs = 1000; $a, $dead, $b = $l = New-Seats 11 1 'a', 'dead', 'b'; $got = 0; $w = [Diagnostics.Stopwatch]::StartNew(); [void]$a.Enter(); [void]$dead.Share; while ($w.ElapsedMilliseconds -lt 20000 -and -not $got) { if ($a.Open -and -not $a.Share) { $a.Leave() }; if ($b.Enter()) { $got = $w.ElapsedMilliseconds }; Start-Sleep -Milliseconds 5 }
    Is 'the next one gets it' ($got -ge 2000 -and $got -lt 7500) True; $changes = 0; $w.Restart(); while ($w.ElapsedMilliseconds -lt 15000 -and $changes -lt 3) { foreach ($x in $a, $b) { if ($x.Open -and -not $x.Share) { $x.Leave(); $changes++ }; [void]$x.Enter() }; Start-Sleep -Milliseconds 5 }; Is 'the two others go on' ($changes -ge 3) True; Remove-Seats $l
}
Test 'one that is alone, and enough places for all, is as before' {
    $a, $b = $l = New-Seats 12 1 'a', 'b'; $b.Wants = $false; $seats::TurnMs = 50; [void]$a.Enter(); Start-Sleep -Milliseconds 300; Is 'alone: it keeps the place, however long' "$($a.Share) $($a.Open)" '1 1'; $b.Wants = $true; [void]$b.Share; Is 'its time is up when another one comes' "$($a.Share) $($b.Enter())" '0 False'; $b.Wants = $false; Is 'the other one has changed its mind: it is not closed for nothing' $a.Share 1; Remove-Seats $l
    $l = New-Seats 13 3 'a', 'b', 'c'; $l | ForEach-Object { [void]$_.Enter() }; Start-Sleep -Milliseconds 300; Is 'as many places as jobs: no turns' (@($l | ForEach-Object Share) -join ' ') '1 1 1'; Remove-Seats $l; $l = New-Seats 14 0 'a', 'b'; Is 'no limit' (@($l | ForEach-Object Share) -join ' ') "$([int]::MaxValue) $([int]::MaxValue)"; Remove-Seats $l
}
Test 'only as many give back as there are others that wait' {
    # The turn is only short while it is asked whose time is up. Else a slow computer uses up a whole turn between two lines here, and the one that is next has missed it
    $seats::TurnMs = 60000; $a, $b, $c = $l = New-Seats 15 2 'a', 'b', 'c'; [void]$a.Enter(); [void]$b.Enter(); Start-Sleep -Milliseconds 300; $seats::TurnMs = 100; Is 'the one that has had it longest' "$($a.Share) $($b.Share) $($c.Share)" '0 1 0'; $seats::TurnMs = 60000; $a.Leave(); Is 'the one that has waited gets it, not the one that just had it' "$($a.Enter()) $($c.Enter()) $($seats::OpenAt('demo', 15))" 'False True 2'; Remove-Seats $l
    $seats::TurnMs = 60000; $a, $b = $l = New-Seats 16 4 'a', 'b'; 1..2 | ForEach-Object { [void]$a.Enter(); [void]$b.Enter() }; $seats::Most = 1; Is 'the limit is lower: only one goes on, with one' (@($a.Share, $b.Share | Sort-Object) -join ' ') '0 1'; $seats::Most = 4; Is 'and higher again' "$($a.Share) $($b.Share)" '2 2'; $seats::Most = -1; Remove-Seats $l
}
Complete-Tests
