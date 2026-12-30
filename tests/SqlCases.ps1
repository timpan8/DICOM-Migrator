# The same cases for the database in memory and for a real server. $world: where the database is. $dir: a folder for the files. $n: images in each archive
if (-not $dir -or -not $world) { throw 'Run SqlOffline.Tests.ps1 or Sql.Tests.ps1 instead' }
[Dm.SqlFollow]::Every = 100; [Dm.SqlFollow]::Retry = 200; [Dm.SqlFollow]::Slowest = 1000; [Dm.SqlFollow]::Beats = 500; [Dm.SqlFollow]::Fill = $false
$script:bad = 0; $script:good = 0; $script:caseNo = 0; $script:lines = New-Object Collections.Generic.List[string]
function Say([string]$t) { $script:lines.Add($t); if ($LogFile) { [IO.File]::AppendAllText($LogFile, "$([DateTime]::Now.ToString('HH:mm:ss')) $t`r`n") }; if (-not $Quiet -or $t -cmatch '^\s*(WRONG|FAIL)|: phase ') { $t } }   # what is wrong is always said, also with -Quiet
function Is([bool]$ok, [string]$what, [string]$more = '') { if ($ok) { $script:good++; if ($LogFile) { [IO.File]::AppendAllText($LogFile, "$([DateTime]::Now.ToString('HH:mm:ss'))   ok  $what $more`r`n") } } else { $script:bad++; Say "  WRONG: $what. $more" } }
function Case([string]$name, [scriptblock]$do) { if ($Only -and $name -notmatch $Only) { return };   # the names here must not be used by the cases
    $script:caseNo++; $caseW = [Diagnostics.Stopwatch]::StartNew(); $caseB = $script:bad; $script:pcs = @(); $script:note = ''
    try { . $do } catch { $script:bad++; Say "  WRONG: $($_.Exception.Message) $($_.ScriptStackTrace -replace '\s+', ' ')" }
    foreach ($caseP in $script:pcs) { $p = $caseP; if ($p.F -and $script:bad -gt $caseB) { Say "  $($p.Name): phase $($p.F.Phase), $($p.F.Problem). $($p.Said() -replace '\s+', ' ')" }; try { $p.Shut() } catch { } }
    Say ('{0} {1} ({2:N1} s){3}' -f $(if ($script:bad -gt $caseB) { 'FAIL' } else { 'ok  ' }), $name, $caseW.Elapsed.TotalSeconds, $(if ($note) { ": $note" }))
}
# A file can still be open for a moment, by the program that has just been closed or by one that looks for viruses
function Clear-Home([string]$d) { for ($i = 1; ; $i++) { try { Remove-Item -LiteralPath $d -Recurse -Force; return } catch { if ($i -ge 50) { throw }; Start-Sleep -Milliseconds 200 } } }
# A computer with $n images that are only in the list
function New-Pc([string]$name, [int]$images = $n, [Dm.SqlFault]$f = (New-Object Dm.SqlFault), [string]$root = '') { if (-not $root) { $root = "\\files.example.net\archive$caseNo-$([Guid]::NewGuid().ToString('N').Substring(0, 6))" }; $p = $world.Pc("$dir\c$caseNo", $name, $root, $f); if ($images) { [void][Dm.SqlCheck]::Make($p.Home, $root, $images, 40, $caseNo) }; $p.Open(); $script:pcs += $p; $p }
function Until($p, [scriptblock]$t, [int]$ms = $Max) { $w = [Diagnostics.Stopwatch]::StartNew(); while ($w.ElapsedMilliseconds -lt $ms) { $p.Beat(); if (& $t) { return $true }; Start-Sleep -Milliseconds 20 }; $false }
if (-not $Max) { $Max = 60000 }

Case 'What is already scanned, linked, corrected and sent is moved over' {
    $a = New-Pc 'A'; $a.Links['Clinic North'] = 'North'; $a.Links["O'Brien; DROP TABLE x --"] = 'O''Brien'; $a.Links['clinic north'] = 'Other north'; $a.Aes['North'] = 'NORTH1'; [void]$a.Off.Add('North'); $a.Rules = "rule`tx"
    $a.Send(0, 500, 'taken'); $a.Fix(3, 'C:\Copies\3.dcm'); $a.Fix(600, ''); $a.St.Bad($a.Cat.Files[700], "Refused 'x' -- $([char]0xD6)"); $a.St.Kept($a.Cat.Files[701]); $a.St.Need($a.Cat.Files[702], 'needs it')
    $a.Follow(); Is $a.Done($Max) 'copied'; $s = $world.Same($a); Is (-not $s) 'the same' $s; $q = $world.Of($a); Is ($q.Files -eq $a.Cat.Files.Count -and $q.Images -eq $a.Cat.Images) 'numbers'
}
Case 'What is sent while it runs gets there, with the time' {
    $a = New-Pc 'A'; $a.Follow(); [void]$a.Done($Max); $a.Send(0, 300, 'one'); $a.St.Flush(); Start-Sleep -Milliseconds 1200; $a.Send(300, 300, 'two'); Is $a.Done($Max) 'copied'; $s = $world.Same($a); Is (-not $s) 'the same' $s
    $d = $world.New(); $d.Open(); $q = $world.Of($a); $r = [Dm.SqlCheck]::Rows($d, [Dm.SqlTab]::Status, $q.No, $d.Pacs($q.No, [Dm.SqlTab]::KeyOf([string[]]('', 'pacs.example.net|104|test')), 'Test pacs', 'x')); $d.Dispose(); $x = $r[$a.Cat.Files[10].Sop]; $y = $r[$a.Cat.Files[400].Sop]
    Is ($r.Count -eq 600 -and $x.Text(3) -eq 'one' -and $y.Text(3) -eq 'two' -and $x.V[4] -and $y.V[4] -gt $x.V[4]) 'answers and times' "$($r.Count) $($x.V[4]) $($y.V[4])"; Is ([Math]::Abs(([DateTime]::UtcNow - $y.V[4]).TotalSeconds) -lt 120) 'the time is right'
}
Case 'The server is away at the start and comes back after a restart of the program' {
    $f = New-Object Dm.SqlFault; $f.Gone = $true; $a = New-Pc 'A' $n $f; $a.Follow(); Is (Until $a { $a.F.Phase -eq 'down' }) 'says that it is away' $a.F.Phase; $h = $false; Is ($a.F.MaySend([ref]$h) -eq '' -and -not $h) 'sending may go on'
    $a.Send(0, 400, 'x'); $a.Fix(1, ''); $a.Shut(); $a.Open(); $a.Follow(); Is ($a.St.SentCount -eq 399) 'known here' $a.St.SentCount; $a.Send(400, 200, 'y'); $f.Gone = $false; $a.F.TryNow(); Is $a.Done($Max) 'copied'; $s = $world.Same($a); Is (-not $s) 'the same' $s
}
Case 'The connection is lost before and after the server has saved, again and again' {
    $f = New-Object Dm.SqlFault; $a = New-Pc 'A' $n $f; $a.Follow(); for ($i = 0; $i -lt 12; $i++) { $a.Send($i * 50, 50, "t$i"); $a.St.Flush(); if ($i % 3) { $f.Before = 1 + $i % 4 } else { $f.After = 1 + $i % 4 }; if ($i -eq 6) { $a.St.Unsent($a.Cat.Files[20]); $a.Fix(30, '') }; $was = $f.Lost; $w = [Diagnostics.Stopwatch]::StartNew(); while ($f.Lost -eq $was -and $w.ElapsedMilliseconds -lt $Max) { $a.F.TryNow(); Start-Sleep -Milliseconds 50; $a.Beat(); if ($w.ElapsedMilliseconds -gt 1000) { $a.St.Flush(); $a.Fix(40 + $i, '') } } }; $f.Before = $f.After = 0
    Is $a.Done($Max) 'copied'; $s = $world.Same($a); Is (-not $s) 'nothing is lost and nothing is double' $s; $script:note = "$($f.Lost) times"; Is ($f.Lost -ge 12) 'it was lost' $f.Lost
}
Case 'Another computer opens the archive without scanning' {
    $a = New-Pc 'A'; $a.Links['Clinic North'] = 'North'; $a.Aes['North'] = 'NORTH1'; $a.Rules = 'the rules'; $a.Send(0, 700, 'x'); $a.Fix(5, 'C:\Copies\5.dcm'); $a.St.Need($a.Cat.Files[800], 'why'); $a.Follow(); Is $a.Done($Max) 'copied'; $a.Shut(); $a.Open()
    $b = $world.Pc("$dir\c$caseNo", 'B', $a.Root, (New-Object Dm.SqlFault)); $j = $world.Fetch($a, $b, "$dir"); [void]$j.Start(); [void]$j.Join($Max); Is ($j.Error -match 'not the ones') 'the wrong folder is refused' $j.Error
    [Dm.SqlFetch]::Sample = $false; try { $j = $world.Fetch($a, $b, "$dir"); [void]$j.Start(); [void]$j.Join($Max); Is ($j.Error -eq '') 'opened' $j.Error } finally { [Dm.SqlFetch]::Sample = $true }; Is ($j.Rules -eq 'the rules') 'rules'
    $b.Root = "$dir"; $b.Open(); $script:pcs += $b; $s = [Dm.SqlCheck]::SameList($a.Cat, $b.Cat); Is (-not $s) 'the same files' $s; $b.Follow(); Is $b.Done($Max) 'copied'; Is ($b.St.SentCount -eq $a.St.SentCount) 'the same sent' "$($b.St.SentCount) $($a.St.SentCount)"; Is ($b.Links['Clinic North'] -eq 'North' -and $b.Aes['North'] -eq 'NORTH1') 'the clinics'
    Is ($b.Cat.Files[800].Need -and $b.St.WhyNeed($b.Cat.Files[800]) -eq 'why') 'what waits'; $e = ''; try { [void]$b.St.PathOf($b.Cat.Files[5], $b.Root) } catch { $e = "$_" }; Is ($e -match 'corrected copy is missing') 'a corrected image is not sent with the old values' $e; $s = $world.Same($b); Is (-not $s) 'the same' $s
    $b.Send(700, 60, 'by B'); [void]$b.Done($Max); $b.Shut(); $a.Follow(); Is $a.Done($Max) 'back on the first'; Is ($a.St.SentCount -eq 759) 'the first knows what the second has sent' $a.St.SentCount; Is $a.Cat.Files[710].Sent 'marked in the list'
}
Case 'Two computers at once: only one has the archive' {
    $a = New-Pc 'A'; $a.Follow(); [void]$a.Done($Max); $b = New-Pc 'B' $n (New-Object Dm.SqlFault) $a.Root; $b.Follow(); Is (Until $b { $b.F.Phase -eq 'wait' }) 'the second waits' $b.F.Phase; $h = $false; $t = $b.F.MaySend([ref]$h); Is ($h -and $t -eq 'A') 'it is told who' $t
    $a.Send(0, 200, 'A'); Is $a.Done($Max) 'the first goes on'; $a.Shut(); Is (Until $b { $b.F.Phase -eq 'follow' }) 'the second gets it when the first is closed' $b.F.Phase; Is ($b.St.SentCount -eq 200) 'and knows what was sent' $b.St.SentCount
    $a.Open(); $a.Follow(); [void](Until $a { $a.F.Phase -eq 'wait' }); $a.F.TakeOver(); Is (Until $a { $a.F.Phase -eq 'follow' }) 'it can be taken over' $a.F.Phase; Is (Until $b { $b.F.LostIt }) 'the other one notices'; Is (Until $b { $b.F.Phase -eq 'wait' }) 'and stops saving'; $s = $world.Same($a); Is (-not $s) 'the same' $s
}
Case 'Both have changed the same images while one was cut off' {
    $f = New-Object Dm.SqlFault; $a = New-Pc 'A' $n $f; $a.Send(0, 100, 'before'); $a.Follow(); [void]$a.Done($Max); $f.Gone = $true; [void](Until $a { $a.F.Phase -eq 'down' }); $b = New-Pc 'B' $n (New-Object Dm.SqlFault) $a.Root; $b.Follow(); [void](Until $b { $b.F.Phase -ne 'start' }); $b.F.TakeOver(); [void]$b.Done($Max)
    $a.Send(100, 50, 'A only'); $a.Fix(10, ''); $a.Fix(11, ''); $b.St.Unsent($b.Cat.Files[120]); $b.Send(200, 50, 'B only'); $b.Fix(11, ''); $b.Fix(12, ''); $b.St.Kept($b.Cat.Files[130]); $b.St.Kept($b.Cat.Files[12]); [void]$b.Done($Max); $b.Shut(); $f.Gone = $false; $a.F.TryNow(); Is $a.Done($Max) 'copied'
    $c = $a.Cat.Files; Is $c[110].Sent 'sent by A'; Is $c[210].Sent 'sent by B'; Is (-not $c[10].Sent -and $c[10].Changed) 'corrected here'; Is (-not $c[12].Sent -and $c[12].Changed) 'corrected there'; Is ($c[11].Need -and $a.St.WhyNeed($c[11]) -match 'two computers') 'corrected on both is held' $a.St.WhyNeed($c[11]); $s = $world.Same($a); Is (-not $s) 'the same' $s
}
Case 'The status file was written again, and an older copy of the files here' {
    $a = New-Pc 'A'; $a.Send(0, 300, 'x'); $a.Follow(); [void]$a.Done($Max); $a.Shut(); $save = "$($a.Home)-old"; Copy-Item -LiteralPath $a.Home -Destination $save -Recurse
    $a.Open(); $a.Follow(); $a.Send(300, 100, 'y'); $a.Fix(50, ''); [void]$a.Done($Max); $a.Shut(); Clear-Home $a.Home; Move-Item -LiteralPath $save -Destination $a.Home; $a.Open(); $a.Follow(); Is $a.Done($Max) 'copied'; $s = $world.Same($a); Is (-not $s) 'the same' $s
    Is ($a.Cat.Files[50].Need) 'a correction that is only known by the server holds the image' $a.St.WhyNeed($a.Cat.Files[50])
}
Case 'A new list of files replaces the old one' {
    $a = New-Pc 'A'; $a.Follow(); [void]$a.Done($Max); $c = [Dm.SqlCheck]::Make($a.Home, $a.Root, $n - 100, 25, $caseNo); $a.Cat = $c; $a.St.Apply($c); $a.F.Cat = $c; Is $a.Done($Max) 'copied'; $s = $world.Same($a); Is (-not $s) 'the same' $s
}
Case 'Strange letters and long texts come back unchanged' {
    $a = New-Pc 'A' 0; $c = [Dm.SqlCheck]::Make($a.Home, $a.Root, 200, 1, $caseNo); $odd = @("';DROP TABLE dicom.Files;--", "$([char]0)zero$([char]0)", "$([char]0xD83D)$([char]0xDE00) smile", "half $([char]0xD800)", "space ", " space", "`ttab`r`nline", ('x' * 5000), "$([char]0x0130)I$([char]0x0131)i", "$([char]0xE5) a$([char]0x30A)", "$([char]0xFFFF)", '%_[]', 'N''')
    for ($i = 0; $i -lt $c.Metas.Count; $i++) { $v = $c.Metas[$i].V; $v[11] = "$($odd[$i % $odd.Count])$i"; $v[7] = "$($odd[$i % $odd.Count])"; $c.Metas[$i].V = $v }; $c.Files[0].Name = "$($odd[2]) $($odd[9]).dcm"; $c.Files[1].Why = $odd[3]; $c.Save(); $a.Cat = [Dm.Catalog]::Load($a.Home); foreach ($o in $odd) { $a.Links[$o] = "to $o" }; $a.Follow(); Is $a.Done($Max) 'copied'; $s = $world.Same($a); Is (-not $s) 'the same' $s; $a.Shut(); $a.Open()
    $b = $world.Pc("$dir\c$caseNo", 'B', $a.Root, (New-Object Dm.SqlFault)); [Dm.SqlFetch]::Sample = $false; try { $j = $world.Fetch($a, $b, "$dir"); [void]$j.Start(); [void]$j.Join($Max) } finally { [Dm.SqlFetch]::Sample = $true }; Is ($j.Error -eq '') 'opened' $j.Error; $b.Root = "$dir"; $b.Open(); $script:pcs += $b; $s = [Dm.SqlCheck]::SameList($a.Cat, $b.Cat); Is (-not $s) 'every character is the same' $s; $b.Follow(); [void]$b.Done($Max); $m = @($odd | Where-Object { -not $b.Links.ContainsKey($_) -or $b.Links[$_] -cne "to $_" }).Count; Is ($m -eq 0) 'the clinic names' "$m wrong"; Is (-not $b.F.Harm) 'nothing is called damaged' $b.F.Harm; $t = [Dm.SqlTab]::Files; $m = @($odd + ("$([char]0xD800)" * 300) + ('x' * 399 + [char]0xD83D + [char]0xDE00) + ('x' * 396 + [char]0xFFFF) + ('x' * 390 + "$([char]0xF8FF)$([char]0xD83D)$([char]0xDE00)$([char]0xD83D)$([char]0xDE00)$([char]0xD83D)$([char]0xDE00)") | Where-Object { $w = $t.Row((New-Object Dm.Key), [object[]]($null, $null, $null, 'n', [long]1, [long]2, [byte]4, [byte]0, [string]$_, [long]3)); $w.V[8] = [Dm.SqlOdd]::From($t.Fit(8, [Dm.SqlOdd]::To($w.V[8]))); $y = $t.Whole($w); $w.V[8] = "#$($w.V[8].Substring(1))"; -not $y -or $t.Whole($w) }).Count; Is ($m -eq 0) 'a text that was cut or has odd signs is not damaged, and a changed one is' "$m wrong"
}
Case 'What was sent to another PACS is moved too' {
    $a = New-Pc 'A'; $a.St.Dispose(); $a.Target = 'other'; $a.Open(); $a.Send(0, 90, 'x'); $a.St.Unsent($a.Cat.Files[3]); $a.St.Dispose(); $a.Target = 'pacs'; $a.Open(); $a.Follow(); Is $a.Done($Max) 'copied'; $a.Target = 'other'; $a.St.Dispose(); $a.St = New-Object Dm.State($a.Home, 'other'); $s = $world.Same($a); Is (-not $s) 'the same' $s
}
Case 'A name that is split by device goes to the right clinics on the other computer too' {
    $a = New-Pc 'A' 2000; $nm = $a.Cat.Metas[0].Institution; $a.Parts.By[$nm] = 'station'; $a.Parts.Apply($a.Cat); $pl = $a.Cat.Metas[0].Place; $a.Links[$nm] = 'The whole name'; $a.Links[$pl] = 'Clinic of one device'; $a.Parts.Links[$pl] = 'Clinic of one device'; $a.Follow(); Is $a.Done($Max) 'copied'; Is ($pl -cne $nm) 'it is split'
    $d = $world.New(); $d.Open(); $no = $world.Of($a).No; try { $r = [Dm.SqlCheck]::Rows($d, [Dm.SqlTab]::Sets, $no, 0); $q = @($r.Values | Where-Object { $_.Text(8) -ceq $nm -and $_.Text(9) -ceq $a.Cat.Metas[0].Station }); Is ($q.Count -gt 0 -and -not @($q | Where-Object { -not $_.KeyAt(0).Equals([Dm.SqlTab]::KeyOf([string[]]@($pl))) }).Count) 'both names are saved, and the clinic is that of the part' $q.Count } finally { $d.Dispose() }
    $a.Shut(); $b = $world.Pc("$dir\c$caseNo", 'B', $a.Root, (New-Object Dm.SqlFault)); [Dm.SqlFetch]::Sample = $false; try { $j = $world.Fetch($a, $b, "$dir"); [void]$j.Start(); [void]$j.Join($Max); Is ($j.Error -eq '') 'opened' $j.Error; $b.Root = "$dir"; $p = [Dm.Splits]::Load($b.Home); $b.Open(); $script:pcs += $b; $p.Apply($b.Cat); Is (@($b.Cat.Metas | Where-Object { $_.Place -ceq $pl }).Count -eq @($a.Cat.Metas | Where-Object { $_.Place -ceq $pl }).Count -and $p.Links[$pl] -ceq 'Clinic of one device') 'the same parts and links there' $p.Links.Count; $b.Shut()
        # Split in another way after everything was copied
        $a.Open(); $a.Follow(); [void]$a.Done($Max); $a.F.Dispose(); $a.Parts = New-Object Dm.Splits; $a.Parts.By[$nm] = 'station'; $a.Parts.By[$nm] = 'folder'; $a.Parts.Apply($a.Cat); $a.Follow(); [void]$a.Done($Max); $d = $world.New(); $d.Open(); try { $r = [Dm.SqlCheck]::Rows($d, [Dm.SqlTab]::Sets, $no, 0); Is (@($r.Values | Where-Object { $_.Text(8) -ceq $nm -and $_.Text(21) -notmatch 'not read' }).Count -eq 0) 'a new split is saved for the files that were there' } finally { $d.Dispose() }
        foreach ($m in 'damaged', 'missing') { $a.F.Dispose(); [Dm.SqlCheck]::Spoil($world, $no, ($m -eq 'missing')); $c = $world.Pc("$dir\c$caseNo", "C$m", $a.Root, (New-Object Dm.SqlFault)); $j = $world.Fetch($a, $c, "$dir"); [void]$j.Start(); [void]$j.Join($Max); Is ($j.Error -match "split clinic names.*$m.*not opened" -and -not [IO.File]::Exists("$($c.Home)\catalog.bin")) "$m`: the archive is not opened" $j.Error }
    } finally { [Dm.SqlFetch]::Sample = $true }
}
if (-not $HasSql) { return }

Case 'The views count right' {
    $a = New-Pc 'A' 1000; $a.Links['Clinic North'] = 'North'; $a.Send(0, 600, 'x'); $a.Fix(5, ''); $a.St.Need($a.Cat.Files[6], 'why'); $a.St.Bad($a.Cat.Files[700], 'refused'); $a.St.Kept($a.Cat.Files[5]); $a.Follow(); Is $a.Done($Max) 'copied'; $q = $world.Of($a).No
    $sent = $a.St.SentCount - 1; $x = [int](One "SELECT SUM(Sent) FROM dicom.PerClinic WHERE ArchiveNo = $q"); Is ($x -eq $sent) 'sent' "$x of $sent"; $x = [int](One "SELECT COUNT(*) FROM dicom.Missing WHERE ArchiveNo = $q"); Is ($x -eq 1000 - $sent) 'missing' "$x of $(1000 - $sent)"; $x = [int](One "SELECT COUNT(*) FROM dicom.Failures WHERE ArchiveNo = $q"); Is ($x -eq 2) 'failures' $x
    $x = One "SELECT SUM(Images) FROM dicom.PerDay WHERE ArchiveNo = $q"; Is ([int]$x -eq $sent) 'per day' $x; $x = [int](One "SELECT COUNT(DISTINCT Clinic COLLATE Latin1_General_100_BIN2) FROM dicom.PerClinic WHERE ArchiveNo = $q"); Is ($x -ge 6) 'capitals make different clinics' $x
    $f = $a.Cat.Files[100]; $r = Ask "SELECT Folder, ChangedUtc, Clinic, PatientId FROM dicom.FileList WHERE ArchiveNo = $q AND FileName = N'$($f.Name)'"; Is ($r.Count -eq 1 -and $r[0][0] -ceq $f.Dir -and [DateTime]$r[0][1] -eq [DateTime]::FromFileTimeUtc($f.Time)) 'folder and time' "$($r[0][0]) $($r[0][1])"; Is ([int](One "SELECT COUNT(*) FROM dicom.ArchiveList WHERE ArchiveNo = $q AND UsedBy = N'A'") -eq 1) 'who uses it'
}
Case 'The views show what is held, and the same ID' {
    $a = New-Pc 'A' 200; $c = $a.Cat; $c.Files[10].Kind = 'Clash'; $c.Files[11].Kind = 'Held'; $c.Files[11].Why = 'cut off'; $c.Files[12].Kind = 'Repaired'; $c.Count(); $c.Files[10].Kind = 'Clash'; $a.Send(0, 5, 'x'); $a.St.Need($c.Files[20], 'needs it'); $a.Follow(); Is $a.Done($Max) 'copied'; $q = $world.Of($a).No
    $x = @((Ask "SELECT Status, Reason FROM dicom.Sending WHERE ArchiveNo = $q AND Status NOT IN ('Sent', 'Not sent') ORDER BY Status") | ForEach-Object { $_ -join ': ' }) -join ', '; Is ($x -eq 'Not complete: cut off, Same ID: Another image has the same ID, Waits: needs it') 'why they are not sent' $x
    $x = (Ask "SELECT SUM(Images), SUM(Sent), SUM(NotSent), SUM(Held) FROM dicom.PerClinic WHERE ArchiveNo = $q")[0] -join ' '; Is ($x -eq '199 5 194 3') 'each clinic' $x; $x = [int](One "SELECT COUNT(*) FROM dicom.Missing WHERE ArchiveNo = $q"); Is ($x -eq 194) 'missing' $x
    $x = @((Ask "SELECT Kind FROM dicom.FileList WHERE ArchiveNo = $q AND Kind <> 'Image' ORDER BY Kind") | ForEach-Object { $_[0] }) -join ', '; Is ($x -eq 'Held, not complete, Original of a repaired file, Same ID, other content') 'the files' $x
}
Case 'All tags are saved, small, and come back as they were' {
    $files = "$dir\tags$caseNo"; $k = 400; [Dm.Gen]::Many($files, $k, 64, $true); $a = $world.Pc("$dir\c$caseNo", 'A', $files, (New-Object Dm.SqlFault)); $a.Open(); $script:pcs += $a; $a.All = $true; [Dm.SqlFollow]::Fill = $false; $a.Follow(); $j = New-Object Dm.Scanner($files, $a.Home, $false, $null); $j.St = $a.St; [void]$j.Start(); [void]$j.Join(60000); $a.Cat = $j.Result; $a.F.Cat = $a.Cat; Start-Sleep -Milliseconds 1500; Is $a.Done($Max) 'copied'
    $no = $world.Of($a).No; $x = [Dm.SqlCheck]::Tags($world, $a, $no); Is ($x -eq "$($a.Cat.Images) the same") 'every tag from the scan' $x
    [void](Ask "DELETE FROM dicom.Tags WHERE ArchiveNo = $no"); $a.F.Dispose(); [Dm.SqlFollow]::Fill = $true; $a.Follow(); $a.F.Busy = $false; Is (Until $a { $a.F.IdsDone }) 'read afterwards'; [Dm.SqlFollow]::Fill = $false; [void]$a.Done($Max); $x = [Dm.SqlCheck]::Tags($world, $a, $no); Is ($x -eq "$($a.Cat.Images) the same") 'every tag from the files afterwards' $x
    $f = $a.Cat.Files[0]; $f.Time += 10000000; $x = [Dm.SqlCheck]::Tags($world, $a, $no); Is ($x -eq "$($a.Cat.Images - 1) the same") 'a file that has changed is not believed' $x; $b = [long](One "SELECT SUM(CAST(LEN(Body) AS bigint)) FROM dicom.Tags WHERE ArchiveNo = $no") + [long](One "SELECT SUM(CAST(LEN(Body) AS bigint)) FROM dicom.TagBases WHERE ArchiveNo = $no"); $script:note = "$([Math]::Round($b / $k)) bytes for each image"
}
Case 'The settings are saved' {
    $a = New-Pc 'A' 200; $a.Follow(); $a.F.Settings = '{ "one": 1 }'; [void]$a.Done($Max); $a.F.Settings = "{ `"name`": `"$([char]0xD6)st`" }"; Start-Sleep -Milliseconds 300; [void]$a.Done($Max); $b = $world.Pc("$dir\c$caseNo", 'B', $a.Root, (New-Object Dm.SqlFault)); [Dm.SqlFetch]::Sample = $false; try { $j = $world.Fetch($a, $b, "$dir"); [void]$j.Start(); [void]$j.Join($Max) } finally { [Dm.SqlFetch]::Sample = $true }; Is ($j.Settings -ceq "{ `"name`": `"$([char]0xD6)st`" }" -and $j.SettingsOf -eq 'A') 'the last ones come along' "$($j.Settings) $($j.SettingsOf)"
}
Case 'Search finds studies' {
    $a = New-Pc 'A' 2000; $a.Links['Clinic North'] = 'Northern animals'; $m = $a.Cat.Metas[3]; $v = $m.V; $v[11] = "$([char]0xC5)sa^Kalle_50%"; $v[12] = 'P-777'; $m.V = $v; $a.Follow(); Is $a.Done($Max) 'copied'; $d = $world.New(); $d.Open(); $no = $world.Of($a).No
    try { $h = $d.Find([string[]]('p-777', 'KALLE'), 0, 50); Is ($h.Count -eq 1 -and $h[0].PatientId -eq 'P-777' -and $h[0].Images -ge 30 -and $h[0].StudyUid -eq $m.V[17]) 'two words, small and large' "$($h.Count) $($h[0].Images)"; Is ($d.Find([string[]]("$([char]0xE5)sa"), $no, 50).Count -eq 1) 'letters outside ASCII'; Is ($d.Find([string[]]('_50%'), $no, 50).Count -eq 1 -and $d.Find([string[]]('_51%'), $no, 50).Count -eq 0) 'marks are only letters'; $h = $d.Find([string[]]('northern'), $no, 5); Is ($h.Count -eq 5 -and $h[0].Clinic -eq 'Northern animals') 'the name of the clinic' "$($h.Count)"; Is ($d.Find([string[]]("' OR 1=1 --"), 0, 5).Count -eq 0) 'nothing gets into the question' } finally { $d.Dispose() }
}
