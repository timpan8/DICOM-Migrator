# Several computers that share one job, as several processes on this computer. Invented files, a small test PACS on ports 21700-21799.
# Works in Windows PowerShell 5.1 and PowerShell 7. Only: names of the parts to run, for example -Only basic,killed
param([string]$Work = (Join-Path $env:TEMP "dm-team-$PID"), [string[]]$Only, [int]$Port = 21700, [int]$Times = 20, [switch]$Busy, [string]$Hows = 'other,main,over,again,back,early,proof', [switch]$Keep)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\TeamLoad.ps1"
$Only = @($Only -split ',' | Where-Object { $_ }); $script:ok = 0; $script:bad = 0; $script:kids = @{}; $script:nr = 0; $exe = (Get-Process -Id $PID).Path; $none = New-Object 'Collections.Generic.Dictionary[string,string]'
function Is($name, $got, $want) { if ("$got" -eq "$want") { $script:ok++ } else { $script:bad++; Write-Host "FAIL $name`: got '$got', want '$want'" -ForegroundColor Red } }
function Part($name, $body) { if ($Only -and $Only -notcontains $name) { return }; $w = [Diagnostics.Stopwatch]::StartNew(); $script:part = $name; try { & $body } catch { $script:bad++; Write-Host "FAIL $name`: $_ $($_.ScriptStackTrace)" -ForegroundColor Red } finally { Stop-Kids; if ($script:run) { $script:run.st.Dispose(); $script:run.team.Close(3000); $script:run = $null }; $pacs.Reset() }; Write-Host ('{0,-10} {1,5:0.0} s' -f $name, $w.Elapsed.TotalSeconds) }
function Logs($j) { $l = ''; while ($j.Log.TryDequeue([ref]$l)) { $script:log += $l } }
function Until($sec, $what, $test) { $w = [Diagnostics.Stopwatch]::StartNew(); while (-not (& $test)) { if ($run -and $run.job) { Logs $run.job }; if ($w.Elapsed.TotalSeconds -gt $sec) { throw "Waited $sec s for: $what. $(Get-State)" }; Start-Sleep -Milliseconds 50 } }
function Get-State { if (-not $run) { return '' }; $j = $run.job; "$(if ($j) { "$($j.Done) of $($j.Total), failed $($j.Failed), wait '$($j.Wait)', error '$($j.Error)'; " })team '$($run.team.Problem)'; $(($run.team.Computers | ForEach-Object { "$($_.Name)=$($_.Status) $($_.Problem)" }) -join '; ')" }
function New-Folder { $script:nr++; $d = "$Work\team$nr"; [void](New-Item -ItemType Directory $d -Force); $d }
function Start-Kid($name, $folder, [string[]]$more, [string]$at) { $script:nr++; if (-not $at) { $at = "$Work\pc-$name-$nr" }; [void](New-Item -ItemType Directory $at -Force); Remove-Item "$at\stop" -ErrorAction SilentlyContinue; $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSScriptRoot\Team.Child.ps1`"", '-Folder', "`"$folder`"", '-Home1', "`"$at`"", '-Name', $name, '-Parent', $PID) + $(if ($more -contains '-Role') { @() } else { @('-Role', 'helper') }) + @($more | Where-Object { $_ }); $p = Start-Process $exe $a -PassThru -NoNewWindow -RedirectStandardError "$at\err.txt" -RedirectStandardOutput "$at\std.txt"; [void]$p.Handle; $k = @{ name = $name; p = $p; at = $at }; $script:kids[$name] = $k; $k }
function Out-Kid($k) { if (Test-Path "$($k.at)\out.txt") { (@(foreach ($x in "out", "err") { $s = New-Object IO.StreamReader([IO.File]::Open("$($k.at)\$x.txt", "Open", "Read", "ReadWrite,Delete")); $s.ReadToEnd(); $s.Dispose() }) -join "") } else { '' } }
function Stop-Kid($k) { [IO.File]::WriteAllText("$($k.at)\stop", ''); if (-not $k.p.WaitForExit(45000)) { $k.p.Kill() }; $script:kids.Remove($k.name) }
function Stop-Kids { foreach ($k in @($script:kids.Values)) { if (-not $k.p.HasExited) { try { $k.p.Kill(); [void]$k.p.WaitForExit(5000) } catch { } } }; $script:kids = @{} }
function New-Target($port = $Port) { $t = New-Object Dm.Target; $t.Calling = 'MIGRATOR'; $t.Timeout = 5; $t.Nodes.Add([Dm.Node]::Make('127.0.0.1', $port, 50, 0, 0, 0)); $t }
# The main computer in this process. set: changes the target or the state before the start
function New-Main($folder, [scriptblock]$set, [string]$from = $data, [string]$src1 = $src) {
    $script:nr++; $h = "$Work\main$nr"; [void](New-Item -ItemType Directory $h -Force); Copy-Item "$from\catalog.bin" $h; $c = [Dm.Catalog]::Load($h); $st = New-Object Dm.State($h, 'x'); $st.Apply($c)
    $team = [Dm.Team]::Create($folder, 'test', 'MAIN'); $team.LostSeconds = 6; $team.BatchSeconds = 3; $script:log = @(); $script:run = @{ home = $h; cat = $c; st = $st; team = $team; t = (New-Target); src = $src1; seen = $null; main = $true; conn = 0 }; if ($set) { & $set $run }
    $team.Setup($c.Files, $st, [string[]]($src1, $copies), $run.seen, $run.t, 'KLINIK01', 'x', "$src1"); $run
}
function Wait-Ready($n) { Until 200 "$n computers" { @($run.team.Computers | Where-Object { -not $_.IsMain -and $_.Status -eq 'Ready' -and $_.Problem -eq '' }).Count -eq $n -and -not $run.team.Problem }; Start-Sleep -Milliseconds 700 }
function Start-Send { $j = New-Object Dm.TeamSend($run.team, $run.t, $run.cat.Files, $none, 'KLINIK01', $run.src, $run.st); $j.MainSends = $run.main; $j.MaxConnections = $run.conn; $run.job = $j; if ($run.st.Rep) { [void]$run.st.Rep.Begin($j, '', 'the test PACS') }; $script:watch = [Dm.TeamTest]::Watch($j); $script:clock = [Diagnostics.Stopwatch]::StartNew(); [void]$j.Start(); $j }
function Wait-Send($sec = 300) { Until $sec 'the end' { -not $run.job.Running }; $script:clock.Stop(); Logs $run.job; $script:story = $watch.ToArray(); $run.job }
# Everything arrived, the status is exactly what the PACS has, and nothing is left in the folder
function Check-All($name, $folder, $want = $count, $failed = 0) {
    $j = $run.job; Is "$name`: no error" $j.Error ''; Is "$name`: counted" "$($j.Done) $($j.Total) $($j.Failed)" "$($want + $failed) $($want + $failed) $failed"; Is "$name`: status = PACS" ([Dm.TestPacs]::Compare($run.cat.Files, $pacs)) ''; Is "$name`: arrived" $pacs.Images.Count $want
    # A computer that was away can write its last answer after the end. The main computer looks for such files every five seconds
    if ($folder) { $left = { @(Get-ChildItem $folder -Recurse -File | Where-Object { $_.Name -match '^[br]-' }) }; $w = [Diagnostics.Stopwatch]::StartNew(); $l0 = & $left; while ((& $left).Count -and $w.ElapsedMilliseconds -lt 12000) { Start-Sleep -Milliseconds 100 }; if ($l0.Count) { Write-Host "           $($l0.Count) late files at the end ($(($l0 | ForEach-Object Name) -join ', ')), gone after $([int]$w.ElapsedMilliseconds) ms" }; Is "$name`: batches are cleaned" (& $left).Count 0 }
    # the report of the main computer has every image exactly once, also what the others have sent and when one of them died
    if ($run.st.Rep) { $d = @($run.st.Rep.Deeds())[-1]; Is "$name`: report" "$($d.What) $($d.How) $($d.N[0]) $($d.N[1])" "Send 1 $want $failed" } elseif (-not $script:noRep) { $script:noRep = $true; Write-Host '           (no report in this engine)' }
    # after a restart too
    $run.st.Dispose(); $c = [Dm.Catalog]::Load($run.home); $s = New-Object Dm.State($run.home, 'x'); $s.Apply($c); Is "$name`: status on disk" "$([Dm.TeamTest]::Sent($c)) $([Dm.TestPacs]::Compare($c.Files, $pacs))" "$want "; $s.Dispose(); $script:who = [Dm.TeamTest]::Who($run.home, 'x', $run.cat)
}
function Senders { ($script:who -split '\|')[1] }

if (Test-Path -LiteralPath $Work) { Remove-Item -LiteralPath $Work -Recurse -Force }; $src = "$Work\in"; $data = "$Work\data"; $copies = "$Work\copies"; [void](New-Item -ItemType Directory $src, $data, $copies -Force); $count = 2400
[Dm.Gen]::Many($src, $count, 3000, $false); $s = New-Object Dm.Scanner($src, $data, $false, $null); [void]$s.Start(); [void]$s.Join(60000); if ($s.Result.Images -ne $count) { throw "The scan found $($s.Result.Images): $($s.Error)" }
$pacs = New-Object Dm.TestPacs $Port
try {
    Part 'alone' { $f = New-Folder; [void](New-Main $f); [void](Start-Send); [void](Wait-Send); Check-All 'alone' $f }
    Part 'basic' {
        $pacs.DelayMs = 40; $f = New-Folder; [void](New-Main $f); [void](Start-Kid 'ANNA' $f); [void](Start-Kid 'BO' $f); Wait-Ready 2; [void](Start-Send); [void](Wait-Send); Check-All 'basic' $f; Is 'basic: nothing twice' $pacs.Twice 0; Is 'basic: a study has one computer' ($who -split '\|')[0] 0; Is 'basic: all have sent' ((Senders) -match 'ANNA=\d+.*BO=\d+') $true; Write-Host "           $(Senders)"
        # they leave in order and the folder is empty
        $k = $kids['ANNA']; Stop-Kid $k; Is 'basic: left' ((Out-Kid $k) -match 'end\|\d+\|0\|\r') $true; Until 10 'one left' { $run.team.Computers.Count -eq 2 }; Stop-Kid $kids['BO']; $run.team.Close(8000); Is 'basic: the folder is empty' @(Get-ChildItem $f -Recurse).Count 0
    }
    if ($Only -contains 'many') { Part 'many' {
        # Several rounds of the same thing. A study that was split is explained by the list of who got what
        $worst = 0; for ($i = 1; $i -le $Times; $i++) {
            $pacs.Reset(); $pacs.DelayMs = 40; $f = New-Folder; [void](New-Main $f { param($r) if ($Busy) { $r.team.BatchSeconds = 10; $r.team.LostSeconds = 30 } }); [void](Start-Kid 'ANNA' $f); $bo = Start-Kid 'BO' $f; Wait-Ready 2; $j = Start-Send
            # BO is a busy computer: it stands still more than half of the time
            if ($Busy) { while ($j.Running) { [void][Dm.TeamTest]::Freeze($bo.p, $true); Start-Sleep -Milliseconds 900; [void][Dm.TeamTest]::Freeze($bo.p, $false); Start-Sleep -Milliseconds 300; Logs $j } }
            [void](Wait-Send); $r = $run; Check-All "many $i" $f; $split = @([Dm.TeamTest]::Split($r.home, 'x', $r.cat)); $twice = $pacs.Twice; $lost = @($log | Where-Object { $_ -like 'warn|No contact*' }).Count; $back = @($story | Where-Object { $_ -like '* take back *' }).Count; $cut = @($story | Where-Object { $_ -match ' end .* cut' }).Count
            Write-Host "           $i`: $([int]$clock.Elapsed.TotalSeconds) s, split $($split.Count), twice $twice, lost $lost, taken back $back, cut $cut, $(Senders)"; if (-not $lost) { Is "many $i`: a study has one computer" $split.Count 0; Is "many $i`: nothing twice" $twice 0 }
            foreach ($s in $split | Select-Object -First 3) { Write-Host "             $s"; foreach ($l in $story) { if ("$l " -match "$([regex]::Escape($s))=") { $q = ($l -split ' ')[0..3] -join ' '; Write-Host "               $q $([regex]::Match($l, ' (lost|taken back|cut|tail)( taken back| cut)*').Value) $([regex]::Match("$l ", "$([regex]::Escape($s))=\S+").Value)"; $id = ($l -split ' ')[2]; foreach ($m in $story) { if ($m -like "* take back $id *") { Write-Host "               $m" } } } } }
            Stop-Kids; $run.team.Close(3000); $script:run = $null
        }
    } }
    Part 'back' {
        # Batches are asked for back all the time, also begun ones. Only the computer itself knows if it has begun, so a study is never split
        $pacs.DelayMs = 60; $f = New-Folder; [void](New-Main $f { param($r) $r.team.BatchSeconds = 2 }); [void](Start-Kid 'ANNA' $f); [void](Start-Kid 'BO' $f); Wait-Ready 2; $j = Start-Send; $n = 0; $w = [Diagnostics.Stopwatch]::StartNew(); while ($j.Running -and $w.Elapsed.TotalSeconds -lt 150) { $n += [Dm.TeamTest]::AskBack($j); Logs $j; Start-Sleep -Milliseconds 700 }
        [void](Wait-Send); Check-All 'back' $f; $kept = @($story | Where-Object { $_ -like '* keeps *' }).Count; $gave = @($story | Where-Object { $_ -match ' end .* taken back' }).Count; Is 'back: a study has one computer' ($who -split '\|')[0] 0; Is 'back: nothing twice' $pacs.Twice 0; Is 'back: both answers were seen' ($kept -gt 0 -and $gave -gt 0) $true; Write-Host "           asked for $n batches, $kept had been begun and were kept, $gave given back, $(Senders)"
    }
    Part 'large' {
        # A study that does not fit in one batch: the same computer gets all of it
        [Dm.TeamTest]::Most(5); try { $pacs.DelayMs = 40; $f = New-Folder; [void](New-Main $f); [void](Start-Kid 'ANNA' $f); [void](Start-Kid 'BO' $f); Wait-Ready 2; [void](Start-Send); [void](Wait-Send); Check-All 'large' $f; Is 'large: a study has one computer' ($who -split '\|')[0] 0; Is 'large: nothing twice' $pacs.Twice 0; Write-Host "           $(Senders)" } finally { [Dm.TeamTest]::Most(50000) }
    }
    Part 'unsure' {
        # A helper dies while it has corrected images. One of them is in the PACS already (0111). Nobody knows which version that is, so it is held as not sent, and no comparison makes its study complete
        $sop = { param($x) "1.2.826.0.1.9.$([int]$x.Name.Substring(2, 7) + 1)" }
        # back, early: it is started again and goes on itself. early: it is lost before it has begun with the batch. Then it knows that this version was never sent, so the PACS has an old one
        # proof: the lost computer comes with its answer. The PACS is slow until then and the job is paused, so that it is not done before the answer is read
        foreach ($how in $Hows -split ',') {
            Stop-Kids; $pacs.Reset(); $pacs.DelayMs = 60; $pacs.PoisonHow = '0111'; $f = New-Folder
            [void](New-Main $f { param($r) $r.main = $how -eq 'main'; if ($how -in 'back', 'early') { $r.team.LostSeconds = 60; if ($how -eq 'early') { $r.team.BatchSeconds = 12 } }; foreach ($x in $r.cat.Files) { if ([int]$x.Name.Substring(2, 7) % 8 -eq 0) { if ($how -eq 'over') { [Dm.TeamTest]::Over($r.st, $x) } else { [Dm.TeamTest]::Correct($r.st, $x, $src, $copies, 'first') } } } })
            $a = Start-Kid 'ANNA' $f; if ($how -notin 'main', 'back', 'early') { [void](Start-Kid 'BO' $f) }; Wait-Ready $kids.Count; $j = Start-Send; Until 200 'ANNA to work' { @($run.team.Computers | Where-Object { $_.Name -eq 'ANNA' -and $_.Done -gt $(if ($how -eq 'early') { 0 } else { 40 }) }).Count }
            [void][Dm.TeamTest]::Freeze($a.p, $true); Start-Sleep -Milliseconds 1500; $l = $watch.ToArray(); $id = ''; $study = ''; foreach ($s in $l) { if ($s -match ' give (\S+) ANNA.* (\S+)=\d+/\d+$') { $i = $matches[1]; $u = $matches[2]; if (-not @($l | Where-Object { $_ -like "* end $i *" }).Count) { $id = $i; $study = $u } } }
            $one = @($run.cat.Files | Where-Object { $_.M.Study -eq $study -and [Dm.State]::Corrected($_) })[0]; Is "unsure $how`: an image that ANNA has not sent" "$([bool]$one) $($pacs.Images.ContainsKey((& $sop $one)))" 'True False'; $pacs.Poison = & $sop $one; if ($how -eq 'again') { [Dm.TeamTest]::Correct($run.st, $one, $src, $copies, 'second') }; $a.p.Kill(); [void]$a.p.WaitForExit(5000)
            $old = $how -eq 'again'; if ($how -in 'back', 'early') { $began = [Dm.TeamTest]::Began($a.at, $id); $old = -not $began; $in = @($l | Where-Object { $_ -like "* give $id *" })[0]; $was = @($run.cat.Files | Where-Object { [Dm.State]::Corrected($_) -and $in.Contains(" $($_.M.Study)=") -and $pacs.Images.ContainsKey((& $sop $_)) }).Count; Is "unsure $how`: what has reached the PACS was marked first" ($began -or -not $was) $true; Write-Host "           ${how}: the lost computer had $(if (-not $began) { 'not ' })begun with the corrected images of the batch, $was of them are in the PACS" }
            if ($how -in 'back', 'early') { [void](Start-Kid 'ANNA' $f @() $a.at) } elseif ($how -eq 'proof') { $pacs.DelayMs = 500; Until 200 'the image to be unsure' { $j.Unsure -eq 1 }; $j.Paused = $true; $d = @(Get-ChildItem $f -Recurse -File -Filter "b-$id.dat")[0].FullName; [Dm.TeamTest]::Proof("$(Split-Path $d)\r-$id.dat", 'test', "$src|x|127.0.0.1:$Port", $run.st, $one); $told = $j.Done; Until 60 'the answer to be read' { $j.Unsure -eq 0 }; Write-Host "           proof: the lost computer told at $told of $($j.Total)"; $pacs.DelayMs = 60; $j.Paused = $false }
            [void](Wait-Send); $text = $log -join '|'; $want = switch ($how) { { $old } { '0 1 1 False'; break } 'proof' { '0 0 0 True' } default { '1 1 1 False' } }; Is "unsure $how`: unsure, kept, failed, counts as sent" "$($j.Unsure) $($j.Kept) $($j.Failed) $($one.Sent)" $want; Is "unsure $how`: all are handled" "$($j.Done) $($j.Total) $($pacs.Images.Count)" "$count $count $($count - 1)"; Is "unsure $how`: an old version is only told when it is one" ($text -like '*kept its old version*') $old; Is "unsure $how`: it is told" ($text -like '*1 corrected images are not called sent*') ($j.Unsure -gt 0); Is "unsure $how`: what the list says" $run.st.WhyBad($one) $(if ($old) { [Dm.State]::KeptWhy } elseif ($one.Sent) { '' } else { [Dm.State]::DoubtWhy })
            if ($how -in 'other', 'main', 'over') {
                # An old version with the same ID is in the PACS: the comparison finds every ID, but the study is not complete. Also after a restart
                $pacs.Images[(& $sop $one)] = 'old'; $studies = @($run.cat.Files | ForEach-Object { $_.M.Study } | Sort-Object -Unique).Count
                foreach ($sentOnly in $false, $true) { $v = New-Object Dm.VerifyJob((New-Target), $run.cat.Files, $none, 'KLINIK01', $none, $sentOnly); [void]$v.Start(); [void]$v.Join(60000); Is "unsure $how`, only sent $sentOnly`: an old version makes nothing complete" "$($v.Error)$($v.Complete) $($v.Missing)" "$($studies - 1) 1" }
                $run.st.Dispose(); $c = [Dm.Catalog]::Load($run.home); $s = New-Object Dm.State($run.home, 'x'); $s.Apply($c); $r = @($c.Files | Where-Object { $_.Sop.Equals($one.Sop) })[0]; Is "unsure $how`: after a restart" "$($r.Sent) $($r.Kept) $($s.WhyBad($r))" "False True $([Dm.State]::DoubtWhy)"; foreach ($sentOnly in $false, $true) { $v = New-Object Dm.VerifyJob((New-Target), $c.Files, $none, 'KLINIK01', $none, $sentOnly); [void]$v.Start(); [void]$v.Join(60000); Is "unsure $how`, only sent $sentOnly`: nor after a restart" "$($v.Error)$($v.Complete) $($v.Missing)" "$($studies - 1) 1" }
                # The user removes it in the PACS and sends again: only that one is sent
                $x = ''; [void]$pacs.Images.TryRemove((& $sop $one), [ref]$x); $pacs.Poison = ''; $got = $pacs.Got; Stop-Kids; $run.team.Close(3000); $run.st = $s; $run.cat = $c; $run.team = [Dm.Team]::Create((New-Folder), 'test', 'MAIN'); $run.main = $true; $run.team.Setup($c.Files, $s, [string[]]($src, $copies), $null, $run.t, 'KLINIK01', 'x', "$src"); $script:log = @(); [void](Start-Send); [void](Wait-Send); $j = $run.job; Is "unsure $how`: sent again when it is removed" "$($j.Total) $($j.Unsure) $($j.Failed) $($r.Sent) $($s.WhyBad($r)) $($pacs.Got - $got) $($pacs.Images.Count)" "1 0 0 True  1 $count"
            }
        }
    }
    Part 'killed' {
        $pacs.DelayMs = 60; $f = New-Folder; [void](New-Main $f); $a = Start-Kid 'ANNA' $f; [void](Start-Kid 'BO' $f); Wait-Ready 2; $j = Start-Send; Until 200 'ANNA to work' { @($run.team.Computers | Where-Object { $_.Name -eq 'ANNA' -and $_.Done -gt 40 }).Count }
        $a.p.Kill(); Until 200 'no contact' { ($run.team.Computers | Where-Object Name -eq 'ANNA').Status -eq 'No contact' }; [void](Wait-Send); Check-All 'killed' $f; Is 'killed: it is said' @($log | Where-Object { $_ -like 'warn|No contact with ANNA*' }).Count 1; Write-Host "           $(Senders), twice $($pacs.Twice)"
    }
    Part 'restarted' {
        # A helper that is killed and started again on the same computer goes on with the same work
        $pacs.DelayMs = 60; $f = New-Folder; [void](New-Main $f { param($r) $r.team.LostSeconds = 60 }); $a = Start-Kid 'ANNA' $f; Wait-Ready 1; $j = Start-Send; Until 200 'ANNA to work' { @($run.team.Computers | Where-Object { $_.Name -eq 'ANNA' -and $_.Done -gt 40 }).Count }
        $a.p.Kill(); [void]$a.p.WaitForExit(5000); [void](Start-Kid 'ANNA' $f @() $a.at); [void](Wait-Send); Check-All 'restarted' $f; Is 'restarted: never lost' @($log | Where-Object { $_ -like 'warn|No contact*' }).Count 0; Write-Host "           $(Senders), twice $($pacs.Twice)"
    }
    Part 'frozen' {
        $pacs.DelayMs = 150; $f = New-Folder; [void](New-Main $f); $a = Start-Kid 'ANNA' $f; [void](Start-Kid 'BO' $f); Wait-Ready 2; $j = Start-Send; Until 200 'ANNA to work' { @($run.team.Computers | Where-Object { $_.Name -eq 'ANNA' -and $_.Done -gt 40 }).Count }
        [void][Dm.TeamTest]::Freeze($a.p, $true); Until 200 'no contact' { ($run.team.Computers | Where-Object Name -eq 'ANNA').Status -eq 'No contact' }; $before = ($run.team.Computers | Where-Object Name -eq 'ANNA').Done; Is 'frozen: more to do' $j.Running $true; [void][Dm.TeamTest]::Freeze($a.p, $false)
        Until 200 'ANNA back' { ($run.team.Computers | Where-Object Name -eq 'ANNA').Status -ne 'No contact' }; if ($j.Running) { Until 200 'ANNA to work again' { -not $j.Running -or ($run.team.Computers | Where-Object Name -eq 'ANNA').Done -gt $before + 20 } }; [void](Wait-Send); Check-All 'frozen' $f; Is 'frozen: it is said' @($log | Where-Object { $_ -like 'info|ANNA is back*' }).Count 1; Write-Host "           $(Senders), twice $($pacs.Twice)"
    }
    Part 'mainkill' {
        # The main computer dies. The helpers finish what they have, and the new main computer uses their results
        $pacs.DelayMs = 60; $f = New-Folder; $h = "$Work\mk"; [void](New-Item -ItemType Directory $h -Force); Copy-Item "$data\catalog.bin" $h; $more = @('-Role', 'main', '-Src', "`"$src`"", '-Copies', "`"$copies`"", '-Port', $Port)
        $a = Start-Kid 'ANNA' $f; [void](Start-Kid 'BO' $f); $m = Start-Kid 'MAIN' $f $more $h; Until 200 'some images' { $pacs.Images.Count -gt 700 }; $m.p.Kill(); $n1 = $pacs.Images.Count; [void]$m.p.WaitForExit(5000)
        Until 200 'the helpers to finish' { $n = $pacs.Images.Count; Start-Sleep -Milliseconds 1500; $pacs.Images.Count -eq $n }; $n2 = $pacs.Images.Count; Is 'mainkill: helpers went on' ($n2 -gt $n1) $true; Is 'mainkill: not finished without it' ($n2 -lt $count) $true; Until 200 'no contact with main' { (Out-Kid $a) -match 'status\|No contact\|The main computer' }; $c = [Dm.Catalog]::Load($h); $s = New-Object Dm.State($h, 'x'); $s.Apply($c); $known = [Dm.TeamTest]::Sent($c); $s.Dispose(); $told = [Dm.TeamTest]::Told($f)
        $m = Start-Kid 'MAIN' $f $more $h; if (-not $m.p.WaitForExit(120000)) { throw "The main computer did not finish: $(Out-Kid $m)" }; $o = Out-Kid $m; Is 'mainkill: finished' (($o -split "`r`n" | Where-Object { $_ -like 'end|*' }) -match '\|0\|$').Count 1; $c = [Dm.Catalog]::Load($h); $s = New-Object Dm.State($h, 'x'); $s.Apply($c); Is 'mainkill: status = PACS' "$([Dm.TeamTest]::Sent($c)) $([Dm.TestPacs]::Compare($c.Files, $pacs))" "$count "; $s.Dispose(); Is 'mainkill: batches are cleaned' @(Get-ChildItem $f -Recurse -File | Where-Object { $_.Name -match '^[br]-' }).Count 0
        Write-Host "           PACS had $n2, the status $known when it started again, twice $($pacs.Twice)"; $no = [Dm.TeamTest]::NotUsed($h, 'x', $told); Is 'mainkill: the helpers had left results' ($told.Count -gt 0) $true; Is 'mainkill: every result was used, none of them was sent again' $no 0; Write-Host "           $($told.Count) results from the helpers were waiting, $no not used. The rest that came twice is what the main computer itself had sent in its last second"
    }
    Part 'folder' {
        # The team folder goes away for everybody and comes back. A junction, so that it can be taken away while files are open
        $pacs.DelayMs = 120; $real = New-Folder; $f = "$Work\link"; cmd /c mklink /J "$f" "$real" | Out-Null; [void](New-Main $f { param($r) $r.main = $false }); $a = Start-Kid 'ANNA' $f; [void](Start-Kid 'BO' $f); Wait-Ready 2; $j = Start-Send; Until 200 'work' { $j.Done -gt 200 }; Until 10 'the folder to be away' { cmd /c rmdir "$f" 2>&1 | Out-Null; -not (Test-Path -LiteralPath $f) }
        Until 200 'it is noticed' { $run.team.Problem }; Start-Sleep 10; $n1 = $pacs.Images.Count; Start-Sleep 2; Is 'folder: they pause' ($pacs.Images.Count - $n1) 0; Is 'folder: nobody is called lost' @($run.team.Computers | Where-Object Status -eq 'No contact').Count 0; cmd /c mklink /J "$f" "$real" | Out-Null; [void](Wait-Send); Check-All 'folder' $f; Is 'folder: it is said' @($log | Where-Object { $_ -like 'warn|The team folder cannot be used*' }).Count 1; Is 'folder: nothing twice' $pacs.Twice 0; Write-Host "           $(Senders)"; Stop-Kids; $run.team.Close(5000); cmd /c rmdir "$f"
    }
    Part 'posted' {
        # The folder goes away just after the first batches were posted, before ANNA has said that it has them. The time away does not count, so they are not called lost
        foreach ($sec in 6, 60) {
            Stop-Kids; $pacs.Reset(); $pacs.DelayMs = 60; $real = New-Folder; $f = "$Work\link$sec"; cmd /c mklink /J "$f" "$real" | Out-Null; [void](New-Main $f { param($r) $r.main = $false; $r.team.LostSeconds = $sec }); $a = Start-Kid 'ANNA' $f; [void](Start-Kid 'BO' $f); Wait-Ready 2
            [void][Dm.TeamTest]::Freeze($a.p, $true); $j = Start-Send; Until 5 'a batch for both' { @(Get-ChildItem $real -Recurse -File -Filter 'b-*.dat' | Group-Object DirectoryName).Count -eq 2 }; Start-Sleep -Milliseconds 300
            Until 10 'the folder to be away' { cmd /c rmdir "$f" 2>&1 | Out-Null; -not (Test-Path -LiteralPath $f) }; Until 60 'it is noticed' { $run.team.Problem }; Is "posted $sec`: nobody is called lost" @($run.team.Computers | Where-Object Status -eq 'No contact').Count 0
            Start-Sleep ($sec + 4); cmd /c mklink /J "$f" "$real" | Out-Null; Until 60 'the folder to be back' { -not $run.team.Problem }; Start-Sleep 1; [void][Dm.TeamTest]::Freeze($a.p, $false); [void](Wait-Send); Check-All "posted $sec" $f; Is "posted $sec`: no batch is called lost" @($story | Where-Object { $_ -match ' end .* lost' }).Count 0; Is "posted $sec`: nothing twice" $pacs.Twice 0; Write-Host "           $(Senders)"; Stop-Kids; $run.team.Close(5000); $script:run = $null; cmd /c rmdir "$f"
        }
    }
    Part 'asleep' {
        # The main computer stands still just after a batch was posted, longer than the time after which a computer is lost. ANNA has not said yet that it has the batch
        $pacs.DelayMs = 60; $f = New-Folder; $h = "$Work\sleep"; [void](New-Item -ItemType Directory $h -Force); Copy-Item "$data\catalog.bin" $h; $a = Start-Kid 'ANNA' $f; $m = Start-Kid 'MAIN' $f @('-Role', 'main', '-Src', "`"$src`"", '-Copies', "`"$copies`"", '-Port', $Port) $h
        $w = [Diagnostics.Stopwatch]::StartNew(); while (-not [IO.Directory]::GetFiles($f, 'b-*.dat', 'AllDirectories').Length) { if ($w.Elapsed.TotalSeconds -gt 200) { throw "No batch was posted: $(Out-Kid $m)" }; Start-Sleep -Milliseconds 5 }
        [void][Dm.TeamTest]::Freeze($a.p, $true); Start-Sleep -Milliseconds 300; [void][Dm.TeamTest]::Freeze($m.p, $true); Start-Sleep 10; [void][Dm.TeamTest]::Freeze($m.p, $false); Start-Sleep -Milliseconds 1500; [void][Dm.TeamTest]::Freeze($a.p, $false)
        if (-not $m.p.WaitForExit(200000)) { throw "The main computer did not finish: $(Out-Kid $m)" }; $o = (Out-Kid $m) -split "`r`n"; Is 'asleep: finished' @($o | Where-Object { $_ -eq "end|$count|$count|0|" }).Count 1; Is 'asleep: the batches are in the list' (@($o | Where-Object { $_ -match '^trace.* end ' }).Count -gt 0) $true; Is 'asleep: no batch is called lost' @($o | Where-Object { $_ -match '^trace.* end .* lost' }).Count 0; Is 'asleep: nobody is called lost' @($o | Where-Object { $_ -like '*No contact with*' }).Count 0
        Is 'asleep: arrived' $pacs.Images.Count $count; Is 'asleep: nothing twice' $pacs.Twice 0; $c = [Dm.Catalog]::Load($h); $s = New-Object Dm.State($h, 'x'); $s.Apply($c); Is 'asleep: status = PACS' "$([Dm.TeamTest]::Sent($c)) $([Dm.TestPacs]::Compare($c.Files, $pacs))" "$count "; $s.Dispose()
    }
    Part 'hostile' {
        foreach ($x in @('..', ''), @('a\..\b', 'x'), @('C:\a', 'x'), @('\\s\a', 'x'), @('a', '..'), @('a', 'b\c'), @('a', 'b:c'), @('a', 'b/c'), @("a`0", 'x'), @('a', "x`0"), @('a\\b', 'x')) { Is "hostile: path '$($x[0])' '$($x[1])'" ([Dm.TeamTest]::Name($x[0], $x[1])) $false }; Is 'hostile: a usual path' ([Dm.TeamTest]::Name('Clinic A (old)\2019..01', 'IM 1.dcm')) $true
        $f = New-Folder; [void](New-Main $f { param($r) $r.main = $false }); $a = Start-Kid 'ANNA' $f; Wait-Ready 1; $d = (Get-ChildItem "$f\DICOM-Migrator-team" -Directory)[0].FullName; $tmp = "$Work\msg.dat"
        foreach ($h in 'dots', 'drive', 'slash', 'share', 'stream', 'many', 'root') { [Dm.TeamTest]::Hostile("$Work\b-00000000-1.dat", $h, 'test', '', $run.cat, "$src x"); Is "hostile: $h" ([bool][Dm.TeamTest]::Reads("$Work\b-00000000-1.dat")) $true }; [Dm.TeamTest]::Hostile("$Work\b-00000000-1.dat", 'fine', 'test', '', $run.cat, "$src x"); Is 'hostile: the same without the fault' ([Dm.TeamTest]::Reads("$Work\b-00000000-1.dat")) ''
        # everything in the folder is overwritten with rubbish again and again while they work
        $pacs.DelayMs = 60; $rnd = New-Object Random 7; $j = Start-Send; $w = [Diagnostics.Stopwatch]::StartNew(); $hits = $lies = 0
        while ($j.Running -and $w.Elapsed.TotalSeconds -lt 12) {
            foreach ($q in Get-ChildItem $d -File -ErrorAction SilentlyContinue) {
                if ($rnd.Next(4)) { continue }; try {
                    $how = $rnd.Next(4); $fs = [IO.File]::Open($q.FullName, 'Open', 'ReadWrite', 'ReadWrite,Delete'); try { if ($q.Name -like 'r-*' -and $fs.Length -gt 40) { if ($how -eq 0) { $fs.Position = $rnd.Next([int]$fs.Length); $fs.WriteByte($rnd.Next(256)); $hits++ } } elseif ($q.Name -notlike 'r-*') { if ($how -eq 1) { $fs.SetLength([int]($fs.Length / 2)) } elseif ($how -eq 2) { $fs.Position = 0; $b = New-Object byte[] 40; $rnd.NextBytes($b); $fs.Write($b, 0, 40) } elseif ($how -eq 3) { $fs.Position = 0; $fs.Write([byte[]](0x44, 0x4D, 0x42, 0x31, 255, 255, 255, 127, 1, 2, 3, 4, 5, 6, 7, 8), 0, 16) }; $hits++ } } finally { $fs.Dispose() }
                } catch { }
            }
            foreach ($h in 'r-lie', 'r-index', 'r-other', 'r-copy') { $q = @(Get-ChildItem $d -Filter 'b-*.dat' -ErrorAction SilentlyContinue)[0]; if ($q) { $n = $q.Name -replace '^b-', 'r-'; if (-not (Test-Path "$d\$n")) { try { [Dm.TeamTest]::Hostile("$d\$n", $h, 'test', '', $run.cat, "$src|x|127.0.0.1:$Port"); $lies++ } catch { } } } }; Logs $j; Start-Sleep -Milliseconds 300
        }
        Write-Host "           $hits files were damaged, $lies false answers"; Is 'hostile: there were false answers' ($lies -gt 0) $true; [void](Wait-Send 180); Check-All 'hostile' $f; Is 'hostile: the helper is still there' $a.p.HasExited $false
    }
    Part 'changed' {
        # One file is changed after the scan, one corrected copy exists, one is missing
        $f = New-Folder; $s2 = "$Work\in2"; Copy-Item $src\0000 $s2\0000 -Recurse -Container -Force; $d2 = "$Work\data2"; [void](New-Item -ItemType Directory $d2 -Force); $s = New-Object Dm.Scanner($s2, $d2, $false, $null); [void]$s.Start(); [void]$s.Join(60000); $n = $s.Result.Images; $pacs.Hash = $true
        [void](New-Main $f { param($r) $r.main = $false; $all = @($r.cat.Files); $script:one = $all[10]; $script:copy = $all[20]; $script:gone = $all[30]; $g = [Dm.Gen]; foreach ($x in $copy, $gone) { $to = $copies + $x.Path.Substring($s2.Length); [void](New-Item -ItemType Directory (Split-Path $to) -Force); $k = [int]$x.Name.Substring(2, 7); [IO.File]::WriteAllBytes($to, $g::One('explicit', "1.2.826.0.1.9.$($k + 1)", $x.M.Study, $x.M.Series, '77', 'Corrected', 'New name', '20190114', 3000, '')); $r.st.Edited($x, $copies, $to); if ($x -eq $gone) { Remove-Item $to } } } $d2 $s2)
        $k = [int]$one.Name.Substring(2, 7); [IO.File]::WriteAllBytes($one.Path, [Dm.Gen]::One('explicit', "1.2.826.0.1.9.$($k + 1)", $one.M.Study, $one.M.Series, '1', 'Changed', 'Other', '20190114', 5000, ''))
        $a = Start-Kid 'ANNA' $f; Wait-Ready 1; [void](Start-Send); [void](Wait-Send); $j = $run.job; Is 'changed: counted' "$($j.Done) $($j.Total) $($j.Failed)" "$($n - 1) $($n - 1) 1"; Is 'changed: arrived' $pacs.Images.Count ($n - 2); Is 'changed: status = PACS' ([Dm.TestPacs]::Compare($run.cat.Files, $pacs)) ''
        Is 'changed: separate results' "$($j.Changed) $($j.Kept) $($j.Damaged) $($j.Held)" '1 0 0 1'; Is 'changed: the changed file' "$($one.Sent) $($run.st.WhyBad($one) -like '*changed since the scan*')" 'False True'; Is 'changed: the missing copy' "$($gone.Sent) $(($log -join '|') -like '*copy is missing*')" 'False True'; $sop = { param($x) "1.2.826.0.1.9.$([int]$x.Name.Substring(2, 7) + 1)" }; Is 'changed: the copy was sent, not the original' $pacs.Hashes[(& $sop $copy)] ([Dm.TestPacs]::HashOf($copies + $copy.Path.Substring($s2.Length))); Is 'changed: the original of the missing copy was never sent' $pacs.Images.ContainsKey((& $sop $gone)) $false
        # The main computer sends what the others cannot, as it would alone
        $j2 = New-Object Dm.TeamSend($run.team, $run.t, $run.cat.Files, $none, 'KLINIK01', $s2, $run.st); [void]$j2.Start(); [void]$j2.Join(60000); Is 'changed: the main computer tries itself' "$($j2.Running) $($j2.Total) $($j2.Failed) $($j2.Held) $($one.Sent) $($gone.Sent)" 'False 1 0 1 True False'
    }
    Part 'anonymise' {
        # Anonymise is on: no computer sends an original, and not a copy with other choices either
        $f = New-Folder; $fix = [Dm.Fixes]::Add($null, (New-Object 'Collections.Generic.List[Dm.Rule]'), $null, $null, '', [string[]]('name', 'owner', 'id', 'birth', 'vet', 'acc', 'note', 'private', 'clinic')); $cp = "$copies\anon"
        foreach ($how in 'chosen', 'other', 'saved') {
            $pacs.Reset(); $pacs.SaveTo = "$Work\anon-$how"; [void](New-Item -ItemType Directory $pacs.SaveTo -Force); $f = New-Folder
            [void](New-Main $f { param($r) $r.main = $false; if ($how -eq 'chosen') { $r.st.Hide(1, '') } else { $j = New-Object Dm.EditJob($r.cat.Files, $fix.Rules, $null, $src, $cp, $false, $false, $r.st); $j.AllRules = $true; $j.Hide = $fix.Mark; [void]$j.Start(); [void]$j.Join(120000); if ($j.Error -or $j.Failed) { throw "not anonymised: $($j.Error) $($j.Failed)" }; if ($how -eq 'other') { $r.st.Hide(2, 'DICOM Migrator, other choices') } } })
            [void](Start-Kid 'ANNA' $f); Wait-Ready 1; [void](Start-Send); [void](Wait-Send); $sent = @([IO.Directory]::GetFiles($pacs.SaveTo))
            if ($how -ne 'saved') { Is "anonymise, $how`: nothing is sent" "$($pacs.Images.Count) $($sent.Count) $(@($run.cat.Files | Where-Object { $_.Sent }).Count)" '0 0 0' }
            else { Is 'anonymise, saved: all are sent' "$($pacs.Images.Count) $($sent.Count)" "$count $count"; $ids = @($run.cat.Files | ForEach-Object { $_.M.PatientId; $_.M.PatientName } | Where-Object { "$_".Length -gt 4 } | Select-Object -Unique); $hit = 0; foreach ($p in $sent) { $a = [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes($p)); if (-not $a.Contains($fix.Mark)) { $hit++ }; foreach ($w in $ids) { if ($a.Contains($w)) { $hit++ } } }; Is 'anonymise, saved: no name and no ID is left' $hit 0 }
            Stop-Kids; $run.st.Dispose(); $run.team.Close(3000)
        }
        $pacs.SaveTo = $null
    }
    Part 'needs' {
        # Images that need a correction are never sent, the PACS that keeps an old version is not called sent, and another PACS is another job
        $pacs.DelayMs = 20; foreach ($mainSends in $false, $true) {
            $pacs.Reset(); $f = New-Folder; $pacs.PoisonHow = '0111'; $script:sop = { param($x) "1.2.826.0.1.9.$([int]$x.Name.Substring(2, 7) + 1)" }
            [void](New-Main $f { param($r) $r.main = $mainSends; $all = @($r.cat.Files); $script:hold = $all[0..4]; foreach ($x in $hold) { $r.st.Need($x, 'The clinic name is wrong') }; $script:copy = $all[$(if ($mainSends) { 50 } else { 20 })]; $to = $copies + $copy.Path.Substring($src.Length); [void](New-Item -ItemType Directory (Split-Path $to) -Force); Copy-Item $copy.Path $to; $r.st.Edited($copy, $copies, $to); $pacs.Poison = (& $sop $copy) })
            [void](Start-Kid 'ANNA' $f); Wait-Ready 1; [void](Start-Send); [void](Wait-Send); $j = $run.job; Is 'needs: counted' "$($j.Held) $($j.Kept) $($j.Already) $($j.Failed) $($j.Done) $($j.Total)" "5 1 0 1 $($count - 5) $($count - 5)"; Is 'needs: none was sent' @($hold | Where-Object { $pacs.Images.ContainsKey((& $sop $_)) -or $_.Sent }).Count 0; Is 'needs: the corrected one is not called sent' "$($copy.Sent) $($run.st.WhyBad($copy))" 'False The PACS kept its old version'; Is 'needs: the rest' $pacs.Images.Count ($count - 6)
            Stop-Kids; $run.st.Dispose(); $run.team.Close(3000)
        }
        # an ordinary image that the PACS has already is in the PACS
        $pacs.Reset(); $pacs.PoisonHow = '0111'; $f = New-Folder; [void](New-Main $f { param($r) $r.main = $false; $script:one = @($r.cat.Files)[7]; $pacs.Poison = (& $sop $one); $pacs.Images[$pacs.Poison] = 'x' }); [void](Start-Kid 'ANNA' $f); Wait-Ready 1; [void](Start-Send); [void](Wait-Send); $j = $run.job; Is 'needs: already there' "$($j.Already) $($j.Kept) $($j.Failed) $($one.Sent)" '1 0 0 True'; Check-All 'needs' $f
    }
    Part 'otherpacs' {
        # Results from one PACS are never used for another
        $pacs.DelayMs = 60; $f = New-Folder; $h = "$Work\op"; [void](New-Item -ItemType Directory $h -Force); Copy-Item "$data\catalog.bin" $h; $a = Start-Kid 'ANNA' $f; $m = Start-Kid 'MAIN' $f @('-Role', 'main', '-Src', "`"$src`"", '-Copies', "`"$copies`"", '-Port', $Port) $h; Until 200 'some images' { $pacs.Images.Count -gt 500 }; $m.p.Kill(); [void]$m.p.WaitForExit(5000); $a.p.Kill(); [void]$a.p.WaitForExit(5000)
        # first another address where the ID by mistake is the same, then the same address with another ID
        $p2 = New-Object Dm.TestPacs ($Port + 1); $pacs.Reset(); try { foreach ($o in @(1, 'x', $p2), @(0, 'another', $pacs)) { $script:nr++; $h2 = "$Work\op2$nr"; [void](New-Item -ItemType Directory $h2 -Force); Copy-Item "$data\catalog.bin" $h2; $c = [Dm.Catalog]::Load($h2); $st = New-Object Dm.State($h2, $o[1]); $st.Apply($c); $team = [Dm.Team]::Create($f, 'test', 'MAIN'); $team.LostSeconds = 6; $team.BatchSeconds = 3; $script:log = @(); $script:run = @{ home = $h2; cat = $c; st = $st; team = $team; t = (New-Target ($Port + $o[0])); src = $src; main = $true; conn = 0 }; $team.Setup($c.Files, $st, [string[]]($src, $copies), $null, $run.t, 'KLINIK01', $o[1], "$src"); [void](Start-Send); [void](Wait-Send); Is "otherpacs: everything is sent, $($o[1])" "$($run.job.Done) $($o[2].Images.Count) $([Dm.TestPacs]::Compare($c.Files, $o[2]))" "$count $count "; $team.Close(3000); $st.Dispose() } } finally { $p2.Close() }
    }
    Part 'version' {
        $f = New-Folder; [void](New-Main $f); $a = Start-Kid 'OLD' $f @('-Version', '0.0.1'); Until 200 'it is seen' { ($run.team.Computers | Where-Object Name -eq 'OLD').Status -eq 'Another version' }; Is 'version: the main says why' (($run.team.Computers | Where-Object Name -eq 'OLD').Problem -like '*0.0.1*test*') $true; [void](Start-Send); [void](Wait-Send); Check-All 'version' $f; Is 'version: it has sent nothing' ((Senders) -match 'OLD') $false; Is 'version: the helper says why' ((Out-Kid $a) -match 'status\|Another version\|This computer has version 0.0.1') $true
    }
    Part 'paths' {
        # The files have another address on the helper. A wrong folder is noticed
        $f = New-Folder; $o = "$Work\other"; cmd /c mklink /J "$o" "$src" | Out-Null; [void](New-Main $f { param($r) $r.main = $false; $r.seen = [string[]]("$Work\nowhere", '') }); $w = "$Work\wrong"; [void](New-Item -ItemType Directory $w -Force)
        $a = Start-Kid 'ANNA' $f @('-Src', "`"$src`"", '-Path', "`"$o`""); [void](Start-Kid 'BO' $f @('-Src', "`"$src`"", '-Path', "`"$o`"", '-Yes', '0')); Until 200 'ready' { ($run.team.Computers | Where-Object Name -eq 'ANNA').Status -eq 'Ready' -and ($run.team.Computers | Where-Object Name -eq 'BO').Status -eq 'Waits for an answer' }; [void](Start-Send); [void](Wait-Send); Check-All 'paths' $f; Is 'paths: only the one that got a yes' (Senders) "ANNA=$count"; Is 'paths: the question' ((Out-Kid $a) -match "question\|127.0.0.1:$Port, as MIGRATOR") $true; Stop-Kids; cmd /c rmdir "$o"
    }
    Part 'nofiles' {
        # The folder is there but has other files in it
        $f = New-Folder; $s3 = "$Work\in3"; Copy-Item $src\0000 $s3\0000 -Recurse -Container -Force; [void](New-Main $f { param($r) $r.seen = [string[]]("$Work\pretend", ''); [void](New-Item -ItemType Directory "$Work\pretend" -Force) }); $script:run.team.Setup($run.cat.Files, $run.st, [string[]]($src), [string[]]("$Work\pretend"), $run.t, 'KLINIK01', 'x', "$src"); Rename-Item $src "$src-away"
        try { $a = Start-Kid 'ANNA' $f; Until 200 'it is seen' { ($run.team.Computers | Where-Object Name -eq 'ANNA').Status -eq 'Cannot read the files' }; $script:ok++ } finally { Stop-Kids; Rename-Item "$src-away" $src }
    }
    Part 'refused' {
        # Images that the PACS refuses: one for ever, and now and then one that works the next time
        $pacs.DelayMs = 20; $pacs.FailEvery = 9; $pacs.Poison = '1.2.826.0.1.9.500'; $pacs.PoisonHow = 'C000'; $f = New-Folder; [void](New-Main $f); [void](Start-Kid 'ANNA' $f); [void](Start-Kid 'BO' $f); Wait-Ready 2; [void](Start-Send); [void](Wait-Send); Check-All 'refused' $f ($count - 1) 1; Is 'refused: nothing twice' $pacs.Twice 0
        # and with the PACS away for a while
        $pacs.Reset(); $pacs.DelayMs = 60; $run.team.Close(5000); $f = New-Folder; Stop-Kids; [void](New-Main $f { param($r) $r.t.RetrySeconds = 2 }); [void](Start-Kid 'ANNA' $f); Wait-Ready 1; $j = Start-Send; Until 200 'work' { $j.Done -gt 300 }; $pacs.Down(); Start-Sleep 5; Is 'refused: it waits' $j.Running $true; $pacs.Up(); [void](Wait-Send); Check-All 'PACS away' $f
    }
    Part 'limits' {
        # The ordinary Sender with the same limits is the measure, because the computer can be busy with other things
        [void](New-Main (New-Folder) { param($r) $r.t.MaxPerSecond = 150; $r.t.Connections = 7 }); $one = New-Object Dm.Sender($run.t, $run.cat.Files, $none, 'KLINIK01', $src, $run.st); [void]$one.Start(); [void]$one.Join(200000); $alone = $one.Seconds; $run.st.Dispose(); $run.team.Close(3000); $pacs.Reset()
        $f = New-Folder; [void](New-Main $f { param($r) $r.t.MaxPerSecond = 150; $r.conn = 7; $r.team.BatchSeconds = 30 }); [void](Start-Kid 'ANNA' $f); [void](Start-Kid 'BO' $f); Wait-Ready 2; $j = Start-Send; $most = 0; $peak = 0; $at = [Diagnostics.Stopwatch]::StartNew(); $n0 = $pacs.Images.Count; $seen = @(); $pacs.MaxOpen = 0
        while ($j.Running) { $r1, $c1 = [Dm.TeamTest]::Allowed($run.team) -split '\|'; $most = [Math]::Max($most, [double]::Parse($r1, [Globalization.CultureInfo]::InvariantCulture)); if ([int]$c1 -lt 1e6) { $peak = [Math]::Max($peak, [int]$c1) }; Logs $j; if ($at.Elapsed.TotalSeconds -ge 2) { $seen += ($pacs.Images.Count - $n0) / $at.Elapsed.TotalSeconds; $n0 = $pacs.Images.Count; $at.Restart() }; Start-Sleep -Milliseconds 100 }
        [void](Wait-Send); Check-All 'limits' $f; Is 'limits: never more allowed than the limit' ($most -le 150.1 -and $peak -le 7) $true; Is 'limits: images/s over 2 s' (($seen | Measure-Object -Maximum).Maximum -le 175) $true; Is 'limits: connections' ($pacs.MaxOpen -le 8) $true; $mid = @($seen | Sort-Object)[[int][Math]::Floor($seen.Count / 2)]; Is 'limits: used in the middle, images/s' ($mid -ge 120) $true; Is 'limits: used, with at most 14 s for start and end' ($clock.Elapsed.TotalSeconds -le 1.1 * $alone + 14) $true; Write-Host "           the ordinary Sender: $([int]$alone) s, together: $([int]$clock.Elapsed.TotalSeconds) s, most allowed $most images/s and $peak connections, seen $([int]($seen | Measure-Object -Maximum).Maximum) and $($pacs.MaxOpen), $([int]($count / $clock.Elapsed.TotalSeconds)) on average, $(Senders), every 2 s: $(($seen | ForEach-Object { [int]$_ }) -join ' ')"
        # bytes per day: stops at the limit for all together
        $run.team.Close(5000); Stop-Kids; $pacs.Reset(); $pacs.DelayMs = 30; $f = New-Folder; [void](New-Main $f { param($r) $r.t.Nodes[0].MaxGbDay = 0.004 }); [void](Start-Kid 'ANNA' $f); [void](Start-Kid 'BO' $f); Wait-Ready 2; $j = Start-Send; Until 200 'the limit' { $j.Bytes -gt 3000000 }; $n = 0; Until 200 'it stops' { $n1 = $pacs.Images.Count; Start-Sleep 3; $pacs.Images.Count -eq $n1 }; $size = ($run.cat.Files[0]).Size; $sum = $pacs.Images.Count * $size; Is 'limits: bytes per day' ($sum -le 4e6 + 3 * 24 * $size -and $sum -gt 3.4e6) $true; Is 'limits: it waits' $j.Running $true; Write-Host "           $([Math]::Round($sum / 1e6, 2)) MB of 4 MB"; $j.Stop = $true; [void]$j.Join(30000); Is 'limits: status = PACS after stop' ([Dm.TestPacs]::Compare($run.cat.Files, $pacs)) ''
    }
    Part 'run' {
        # The script for real computers: two helpers, one is killed and comes back, the main computer too
        $pacs.DelayMs = 60; $f = New-Folder; $tmp = "$Work\run"; $go = { param($name, $more) [void](New-Item -ItemType Directory "$tmp-$name" -Force); $p = Start-Process $exe (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSScriptRoot\Team.Run.ps1`"", '-Team', "`"$f`"", '-Data', "`"$tmp-$name`"", '-Name', $name, '-Parent', $PID) + $more) -PassThru -NoNewWindow -RedirectStandardOutput "$tmp-$name.out" -RedirectStandardError "$tmp-$name.err"; [void]$p.Handle; $p }
        $mainArgs = @('-Role', 'main', '-Files', "`"$src`"", '-Pacs', '127.0.0.1', '-Port', $Port, '-Ae', 'KLINIK01'); $all = @(); try {
            $all += $h1 = & $go 'H1' @('-Role', 'helper'); $all += $h2 = & $go 'H2' @('-Role', 'helper'); $all += $m = & $go 'M' $mainArgs; Until 200 'some images' { $pacs.Images.Count -gt 300 }; $h1.Kill(); [void]$h1.WaitForExit(5000); $all += & $go 'H1' @('-Role', 'helper'); Until 200 'more' { $pacs.Images.Count -gt 800 }; $m.Kill(); [void]$m.WaitForExit(5000); $all += $m = & $go 'M' $mainArgs
            Is 'run: the main computer gets ready' $m.WaitForExit(200000) $true; $last = @([IO.File]::ReadAllLines("$tmp-M\log.txt"))[-1]; Is 'run: everything is marked' ($last -like "* END handled * failed 0 held 0 *Marked as sent in all: $count.*") $true; Is 'run: everything arrived' $pacs.Images.Count $count; Write-Host "           $last twice $($pacs.Twice)"; foreach ($x in 'H1', 'H2') { [IO.File]::WriteAllText("$tmp-$x\stop", '') }; foreach ($x in $all) { [void]$x.WaitForExit(45000) }; Is 'run: the helpers end' @($all | Where-Object { -not $_.HasExited }).Count 0
        } finally { foreach ($x in $all) { if (-not $x.HasExited) { $x.Kill() } } }
    }
    Part 'sums' {
        # Corrected copies with a checksum: one is right, one is damaged with the same size, one is cut off, and an original that was overwritten is damaged later. Only the helper sends
        $f = New-Folder; $s2 = "$Work\in4"; Copy-Item $src\0000 $s2\0000 -Recurse -Container -Force; $d2 = "$Work\data4"; [void](New-Item -ItemType Directory $d2 -Force); $s = New-Object Dm.Scanner($s2, $d2, $false, $null); [void]$s.Start(); [void]$s.Join(60000); $n = $s.Result.Images; $pacs.Hash = $true
        [void](New-Main $f { param($r) $r.main = $false; $script:four = @($r.cat.Files)[3, 13, 23, 33]; $w = New-Object Dm.Hash64
                for ($i = 0; $i -lt 4; $i++) {
                    $x = $four[$i]; $to = if ($i -eq 3) { $x.Path } else { $copies + $x.Path.Substring($s2.Length) }; [void](New-Item -ItemType Directory (Split-Path $to) -Force); $k = [int]$x.Name.Substring(2, 7)
                    $b = [Dm.Gen]::One('explicit', "1.2.826.0.1.9.$($k + 1)", $x.M.Study, $x.M.Series, '77', 'Corrected', 'New name', '20190114', 3000, ''); [IO.File]::WriteAllBytes($to, $b); $w.Reset(); $w.Add($b, 0, $b.Length); $q = Get-Item $to; $at = $q.LastWriteTimeUtc
                    if ($i -eq 3) { $r.st.Overwritten($x, $q.Length, $at.ToFileTimeUtc(), $w.Value) } else { $r.st.Edited($x, $copies, $to, $w.Value, $false) }
                    if ($i -eq 1 -or $i -eq 3) { $b[$b.Length - 700] = $b[$b.Length - 700] -bxor 1; [IO.File]::WriteAllBytes($to, $b) } elseif ($i -eq 2) { [IO.File]::WriteAllBytes($to, [byte[]]$b[0..($b.Length - 501)]) }; (Get-Item $to).LastWriteTimeUtc = $at
                } } $d2 $s2)
        $a = Start-Kid 'ANNA' $f; Wait-Ready 1; [void](Start-Send); [void](Wait-Send); $j = $run.job; $sop = { param($x) "1.2.826.0.1.9.$([int]$x.Name.Substring(2, 7) + 1)" }
        Is 'sums: counted' "$($j.Done) $($j.Total) $($j.Failed)" "$n $n 3"; Is 'sums: the right copy is sent' "$($four[0].Sent) $($pacs.Hashes[(& $sop $four[0])] -eq [Dm.TestPacs]::HashOf($copies + $four[0].Path.Substring($s2.Length)))" 'True True'; Is 'sums: the damaged ones need a correction' (($four | ForEach-Object { "$($_.Sent)/$($_.Need)" }) -join ' ') 'True/False False/True False/True False/True'
        Is 'sums: they never came to the PACS' @($four[1..3] | Where-Object { $pacs.Images.ContainsKey((& $sop $_)) }).Count 0; Is 'sums: status = PACS' ([Dm.TestPacs]::Compare($run.cat.Files, $pacs)) ''
    }
    Part 'clash' {
        # Two different images with the same ID: one is sent, the other is never handed out, never marked, and it is told
        $pacs.DelayMs = 20; $f = New-Folder; [void](New-Main $f); $odd = @($run.cat.Files[10], $run.cat.Files[700], $run.cat.Files[1900]); foreach ($r in $odd) { $r.Kind = 'Clash' }; [void](Start-Kid 'ANNA' $f); Wait-Ready 1; $j = Start-Send; [void](Wait-Send)
        Is 'clash: the others are sent' "$($pacs.Images.Count) $($j.Done) $($j.Total)" "$($count - 3) $($count - 3) $($count - 3)"; Is 'clash: told' $j.Differ.Count 3; Is 'clash: not marked as sent' @($odd | Where-Object { $_.Sent }).Count 0; Is 'clash: status = PACS' ([Dm.TestPacs]::Compare($run.cat.Files, $pacs)) ''
    }
    Part 'stop' {
        $pacs.DelayMs = 60; $f = New-Folder; [void](New-Main $f); [void](Start-Kid 'ANNA' $f); Wait-Ready 1; $j = Start-Send; Until 200 'work' { $j.Done -gt 400 }; $j.Paused = $true; Start-Sleep 3; $n = $pacs.Images.Count; Start-Sleep 2; Is 'stop: paused' ($pacs.Images.Count - $n) 0; $j.Paused = $false; Until 200 'more' { $pacs.Images.Count -gt $n + 100 }; $j.Stop = $true; Is 'stop: ends' $j.Join(30000) $true; Is 'stop: status = PACS' ([Dm.TestPacs]::Compare($run.cat.Files, $pacs)) ''; Start-Sleep 1; $n = $pacs.Images.Count; Start-Sleep 2; Is 'stop: the helper too' ($pacs.Images.Count - $n) 0
        [void](Start-Send); [void](Wait-Send); Is 'stop: the rest' $pacs.Images.Count $count; Is 'stop: status = PACS at the end' ([Dm.TestPacs]::Compare($run.cat.Files, $pacs)) ''; Is 'stop: nothing twice' $pacs.Twice 0
    }
    Part 'gain' {
        # A PACS where every connection waits: more computers have more connections. Not a measure of real speed
        $m = New-Object Threading.Mutex($false, 'Local\dm-bench'); $mine = $m.WaitOne(600000); if (-not $mine) { Write-Host '           somebody else is measuring too, so the numbers are too low' }; try {
            $pacs.Reset(); $pacs.DelayMs = 100; [void](New-Main (New-Folder) { param($r) $r.t.Connections = 8 }); $one = New-Object Dm.Sender($run.t, $run.cat.Files, $none, 'KLINIK01', $src, $run.st); [void]$one.Start(); [void]$one.Join(200000); Write-Host ('           the ordinary Sender alone: {0:0.0} s' -f $one.Seconds); $run.st.Dispose(); $run.team.Close(3000)
            $list = @(); foreach ($n in 0..3) { $pacs.Reset(); $pacs.DelayMs = 100; $f = New-Folder; [void](New-Main $f { param($r) $r.t.Connections = 8; $r.team.BatchSeconds = 10 }); for ($i = 1; $i -le $n; $i++) { [void](Start-Kid "PC$i" $f) }; Wait-Ready $n; [void](Start-Send); [void](Wait-Send 200); $s = $clock.Elapsed.TotalSeconds; $list += $s; Check-All "gain $n" $f; Write-Host ('           {0} helpers: {1:0.0} s, {2:0} images/s, {3:0.00} times as fast. {4}' -f $n, $s, ($count / $s), ($list[0] / $s), (Senders)); $run.team.Close(3000); Stop-Kids }
            Is 'gain: three helpers' ($list[0] / $list[3] -gt 2.5) $true
        } finally { if ($mine) { $m.ReleaseMutex() } }
    }
} finally { Stop-Kids; $pacs.Close(); if (-not $Keep) { foreach ($l in 'link', 'other') { if (Test-Path "$Work\$l") { cmd /c rmdir "$Work\$l" } }; Start-Sleep -Milliseconds 500; Remove-Item -LiteralPath $Work -Recurse -Force -ErrorAction SilentlyContinue } }
Write-Host "$ok passed, $bad failed (PowerShell $($PSVersionTable.PSVersion))"; if ($bad) { exit 1 }