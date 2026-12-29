# Reads all SQL of the program with the parser of Microsoft, for SQL Server 2012 and 2022. No server is needed. Skipped when the parser is not on this computer
param([string]$Parser = '')
$ErrorActionPreference = 'Stop'; . "$PSScriptRoot\Load.ps1"
if (-not $Parser) { $Parser = @(Get-ChildItem -Path "$env:ProgramFiles\Microsoft SQL Server Management Studio*\Release\Common7\IDE\Extensions\Application\Microsoft.SqlServer.TransactSql.ScriptDom.dll" -ErrorAction SilentlyContinue | ForEach-Object FullName)[0] }
if (-not $Parser) { 'SKIPPED: the parser is not on this computer'; return }
Add-Type -Path $Parser; $bad = 0; $n = 0
$all = @([Dm.SqlText]::Schema) + @([Dm.SqlText]::Tables()) + @([Dm.SqlText]::Views()) + @([Dm.SqlText]::Script('A "strange] name', '', $true)) + @([Dm.SqlText]::Script("it's", 'x', $false))
foreach ($t in [Dm.SqlTab]::All) { $all += $t.Temp(), $t.Update(), $t.Insert(), $t.Delete(), $t.Keys(), $t.Read(), $t.Some(50) }; $v = New-Object 'Collections.Generic.List[object]'; $all += [Dm.SqlFind]::Sql([string[]]('a', 'b'), 0, 50, $false, $v); $all += [Dm.SqlFind]::Sql([string[]]('a'), 3, 50, $false, $v)
# The texts that stand in the source
$src = [IO.File]::ReadAllText("$root\src\engine\8-Sql.cs"); foreach ($m in [regex]::Matches($src, '"((?:SELECT|UPDATE|INSERT|DECLARE|SET|TRUNCATE|CREATE TABLE #Gone)\b(?:[^"\\]|\\.)*)"')) { $x = $m.Groups[1].Value; if ($x -match '(#|dicom\.|= |\()$|a LEFT JOIN|^UPDATE t SET $|^SELECT t\.K|^INSERT INTO dicom\.$|^SET $|NEWID\(\), $') { continue }; $all += $x }
$arch = [regex]::Match($src, 'const string Arch = "([^"]+)"').Groups[1].Value; $all += "$arch WHERE a.Id = @i"; $all += "$arch ORDER BY a.Beat DESC, a.ArchiveNo"
foreach ($kind in 'TSql110Parser', 'TSql160Parser') {
    $p = New-Object "Microsoft.SqlServer.TransactSql.ScriptDom.$kind" $true
    foreach ($q in $all) { $n++; $err = $null; $r = New-Object IO.StringReader $q; [void]$p.Parse($r, [ref]$err); foreach ($e in $err) { $bad++; "BAD ($kind, line $($e.Line), column $($e.Column)): $($e.Message)`n    $($q.Substring(0, [Math]::Min(300, $q.Length)))" } }
}
"$n texts read, $bad errors"; if ($bad) { exit 1 }; exit 0
