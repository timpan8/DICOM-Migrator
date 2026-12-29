# SQL Server without a server: a database in memory, a server that is slow or gone, and a port that never answers
param([switch]$Quiet)
$ErrorActionPreference = 'Stop'; . "$PSScriptRoot\SqlLoad.ps1"; $LogFile = ''; $n = 1500; $Max = 30000; $dir = Join-Path ([IO.Path]::GetTempPath()) "dm-sql-$PID"; [void][IO.Directory]::CreateDirectory($dir)
$world = New-Object Dm.SqlWorld; $world.Db = New-Object Dm.FakeDb
try {
    . "$PSScriptRoot\SqlCases.ps1"
    Case 'Sending is not slower when the server is slow, gone or silent' {
        $k = 200000; $t = @{}; $o = @{}; $relay = New-Object Dm.SqlRelay('', 0, 0); $at = New-Object Dm.SqlAt; $at.Server = "tcp:127.0.0.1,$($relay.Port)"; $at.Database = 'Test'; [Dm.SqlServer]::Connect = 3
        foreach ($round in 1..3) { foreach ($m in 'off', 'fast', 'slow', 'gone', 'silent') {
            $f = New-Object Dm.SqlFault; if ($m -eq 'slow') { $f.Slow = 1000 }; if ($m -eq 'gone') { $f.Gone = $true }; if ($m -eq 'silent') { $w2 = New-Object Dm.SqlWorld; $w2.At = $at; $p = New-Object Dm.SqlPc("$dir\c$caseNo", "$m$round", '\\files.example.net\speed', $w2.Maker($f)) } else { $p = $world.Pc("$dir\c$caseNo", "$m$round", "\\files.example.net\speed$m$round", $f) }
            [void][Dm.SqlCheck]::Make($p.Home, $p.Root, $k, 40, 5); $p.Open(); if ($m -ne 'off') { $p.Follow(); Start-Sleep -Milliseconds 600 }; [GC]::Collect(); $ms = [Dm.SqlCheck]::Send($p, 0, $k); if (-not $t[$m] -or $ms -lt $t[$m]) { $t[$m] = $ms; $o[$m] = [Dm.SqlCheck]::Worst }; $w = [Diagnostics.Stopwatch]::StartNew(); $p.Shut(); if ($round -eq 1) { Is ($w.ElapsedMilliseconds -lt 4500) "closes at once ($m)" "$($w.ElapsedMilliseconds) ms" } } }
        $relay.Dispose(); $script:note = "$k answers saved in " + (('off', 'fast', 'slow', 'gone', 'silent' | ForEach-Object { "$_ $([int]$t[$_]) ms" }) -join ', '); foreach ($m in 'slow', 'gone', 'silent') { Is ($t[$m] -lt $t.off * 1.6 + 60) "$m is not slower" "$([int]$t[$m]) against $([int]$t.off) ms" }
    }
    Case 'The test on the page: a server that is not there, and one that never answers' {
        $at = New-Object Dm.SqlAt; $at.Server = 'tcp:127.0.0.1,22711'; $at.Database = 'Test'; $j = New-Object Dm.SqlTest $at; [void]$j.Start(); Is $j.Join(20000) 'ends'; Is ($j.Steps[0].State -eq 'bad' -and $j.Steps[1].State -eq 'skip' -and -not $j.Ok) 'not there' $j.Steps[0].Detail; Is ($j.Steps[0].Detail -match 'cannot be reached|did not answer') 'plain words' $j.Steps[0].Detail
        $relay = New-Object Dm.SqlRelay('', 0, 0); $at.Server = "tcp:127.0.0.1,$($relay.Port)"; $w = [Diagnostics.Stopwatch]::StartNew(); $j = New-Object Dm.SqlTest $at; [void]$j.Start(); Is $j.Join(30000) 'ends'; $script:note = "$([int]$w.Elapsed.TotalSeconds) s: $($j.Steps[0].Detail)"; Is ($j.Steps[0].State -eq 'bad') 'silent' $j.Steps[0].Detail; $relay.Dispose()
        foreach ($d in 'master', '', ('x' * 200)) { $at.Database = $d; Is ($at.Bad() -ne '') 'a wrong database name is stopped' }; $at.Database = 'x'; $at.Server = 'a;Password=b'; Is ($at.Bad() -ne '') 'nothing can be put into the connection text'
    }
    Case 'The IDs of the images are written as text, from the scan and afterwards' {
        [Dm.SqlFollow]::Fill = $true; $r = "$dir\files"; [Dm.Gen]::Many($r, 300, 64, $true); $f = New-Object Dm.SqlFault; $p = $world.Pc("$dir\c$caseNo", 'A', $r, $f); $p.Open(); $script:pcs += $p; $s = New-Object Dm.Scanner($r, $p.Home, $false, $null); $s.St = $p.St; [void]$s.Start(); [void]$s.Join(60000); $p.Cat = $s.Result; $p.Follow(); $p.F.Busy = $false; [void]$p.Done(20000); Is (Until $p { $p.F.IdsDone } 20000) 'read afterwards'
        $ids = @{}; foreach ($x in $p.Cat.Files) { if ($x.Sop.A) { $ids["$($x.Sop)"] = 1 } }; $d = $world.New(); Is ([Dm.SqlCheck]::Count($d, [Dm.SqlTab]::ImageIds, $world.Of($p).No, 0) -eq $ids.Count) 'all of them' "$([Dm.SqlCheck]::Count($d, [Dm.SqlTab]::ImageIds, $world.Of($p).No, 0)) of $($ids.Count)"
        [Dm.SqlFollow]::Fill = $false; [Dm.Gen]::Many("$r\more", 100, 64, $true); $s = New-Object Dm.Scanner($r, $p.Home, $false, $p.Cat); $s.St = $p.St; [void]$s.Start(); [void]$s.Join(60000); $p.Cat = $s.Result; $p.F.Cat = $p.Cat; Start-Sleep -Milliseconds 1500; [void]$p.Done(20000); foreach ($x in $p.Cat.Files) { if ($x.Sop.A) { $ids["$($x.Sop)"] = 1 } }; $k = [Dm.SqlCheck]::Count($d, [Dm.SqlTab]::ImageIds, $world.Of($p).No, 0); Is ($k -eq $ids.Count) 'the scan tells new ones' "$k of $($ids.Count)"; $q = $world.Same($p); Is (-not $q) 'the same' $q
    }
} finally { try { [IO.Directory]::Delete($dir, $true) } catch { } }
"$good right, $bad wrong. PowerShell $($PSVersionTable.PSVersion)"; if ($bad) { exit 1 }; exit 0
