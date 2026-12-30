<#
  Tests DICOM Migrator against a real SQL Server. One command, nothing is asked:
    powershell -NoProfile -ExecutionPolicy Bypass -File .\Sql.Tests.ps1 -Server .\SQLEXPRESS -Database DicomMigratorTest
  It makes the database, runs everything and removes the database again, also after an error. A database with that name that it did not make itself is never touched.
  The result fits on one screen and is saved in Sql.Result.txt. Everything that was done is in Sql.Log.txt.
#>
param([Parameter(Mandatory = $true)][string]$Server, [Parameter(Mandatory = $true)][string]$Database, [int]$Million = 1000000, [string]$Out = '', [int]$Minutes = 14)
$ErrorActionPreference = 'Stop'; if (-not $Out) { $Out = $PSScriptRoot }; $all = [Diagnostics.Stopwatch]::StartNew(); $LogFile = Join-Path $Out 'Sql.Log.txt'; $ResultFile = Join-Path $Out 'Sql.Result.txt'; [IO.File]::WriteAllText($LogFile, ''); $Quiet = $true; $made = $false; $n = 2000; $Max = 60000; $head = @(); $stop = ''
if ('master', 'model', 'msdb', 'tempdb' -contains $Database -or $Database -notmatch '^[A-Za-z0-9_]{1,100}$') { "The name $Database cannot be used. Use letters and digits."; exit 2 }
$Work = Join-Path ([IO.Path]::GetTempPath()) 'dm-sql'; . "$PSScriptRoot\Own.ps1" -OwnEmpty; $dir = $Work; [void][IO.Directory]::CreateDirectory($dir)
function Get-At([string]$Db = $Database, [string]$To = $Server) { $a = New-Object Dm.SqlAt; $a.Server = $To; $a.Database = $Db; $a.Trust = $true; $a }
function Ask([string]$Sql, $At = (Get-At)) { , [Dm.SqlWorld]::Ask($At, $Sql) }
function One([string]$Sql, $At = (Get-At)) { $r = [Dm.SqlWorld]::Ask($At, $Sql); if ($r.Count) { $r[0][0] } }
$Mark = "EXEC [$Database].sys.sp_addextendedproperty @name = N'DicomMigratorTest', @value = N'made by the test'"
# Only a database with the mark of this test is removed
function Remove-TestDb { if ((One "SELECT DB_ID(N'$Database')" (Get-At 'master')) -is [DBNull]) { return }; $m = [int](One "SELECT COUNT(*) FROM [$Database].sys.extended_properties WHERE class = 0 AND name = N'DicomMigratorTest'" (Get-At 'master')); if (-not $m) { throw "The database $Database was there already and was not made by this test. Nothing is changed. Choose another name." }; [void](Ask "ALTER DATABASE [$Database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$Database]" (Get-At 'master')) }
try {
    . "$PSScriptRoot\SqlLoad.ps1"
    # The program never opens master. The test does it only to make and remove its own database
    $v = Ask "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(50)), CAST(SERVERPROPERTY('Edition') AS nvarchar(100)), CAST(SERVERPROPERTY('Collation') AS nvarchar(100))" (Get-At 'master'); $head += "SQL Server $($v[0][0]), $($v[0][1]), $($v[0][2]). PowerShell $($PSVersionTable.PSVersion)"
    Remove-TestDb; [void](Ask "CREATE DATABASE [$Database]" (Get-At 'master')); $made = $true; [void](Ask $Mark (Get-At 'master')); [void](Ask "ALTER DATABASE [$Database] SET RECOVERY SIMPLE" (Get-At 'master'))
    foreach ($f in (Ask 'SELECT name, type FROM sys.database_files')) { [void](Ask "ALTER DATABASE [$Database] MODIFY FILE (NAME = N'$("$($f[0])".Replace("'", "''"))', MAXSIZE = $(if ($f[1] -eq 0) { 1300 } else { 500 })MB, FILEGROWTH = 64MB)" (Get-At 'master')) }
    $port = 0; try { foreach ($r in (Ask "SELECT port FROM sys.dm_tcp_listener_states WHERE type = 0 AND state = 0 AND is_ipv4 = 1 ORDER BY CASE WHEN ip_address = '0.0.0.0' THEN 0 ELSE 1 END" (Get-At 'master'))) { try { if ([int](One 'SELECT 1' (Get-At 'master' "tcp:127.0.0.1,$($r[0])")) -eq 1) { $port = [int]$r[0]; break } } catch { } } } catch { $head += "The port could not be looked up: $($_.Exception.Message)" }
    $head += if ($port) { "TCP port $port" } else { 'TCP/IP IS TURNED OFF on this instance, or cannot be reached on 127.0.0.1. The tests that cut the network were NOT run' }
    $world = New-Object Dm.SqlWorld; $world.At = Get-At; $HasSql = $true
    $cases = [IO.File]::ReadAllText("$PSScriptRoot\SqlCases.ps1"); $at0 = $cases.IndexOf("`nCase '"); . ([scriptblock]::Create($cases.Substring(0, $at0)))

    Case 'An account with the rights of the script can make the tables' {
        $c = [Dm.SqlWorld]::Link((Get-At)); try { [void][Dm.SqlWorld]::Ask($c, "CREATE USER dm_least WITHOUT LOGIN; ALTER ROLE db_datareader ADD MEMBER dm_least; ALTER ROLE db_datawriter ADD MEMBER dm_least; ALTER ROLE db_ddladmin ADD MEMBER dm_least; EXECUTE AS USER = N'dm_least'; BEGIN TRANSACTION"); [void][Dm.SqlWorld]::Ask($c, "DECLARE @r int; EXEC @r = sp_getapplock @Resource = N'x', @LockMode = 'Exclusive', @LockOwner = 'Transaction'; IF @r < 0 RAISERROR('no lock', 16, 1)")
            foreach ($q in @([Dm.SqlText]::Schema) + @([Dm.SqlText]::Tables()) + @([Dm.SqlText]::Views())) { [void][Dm.SqlWorld]::Ask($c, $q) }; [void][Dm.SqlWorld]::Ask($c, 'SELECT COUNT(*) FROM dicom.Sending; SELECT CAST(@@DBTS AS bigint); UPDATE dicom.Info SET Version = Version'); [void][Dm.SqlWorld]::Ask($c, 'ROLLBACK; REVERT; DROP USER dm_least') } finally { $c.Dispose() }; Is ((One "SELECT OBJECT_ID(N'dicom.Info')") -is [DBNull]) 'taken back'
    }
    Case 'The test on the page' {
        $j = New-Object Dm.SqlTest (Get-At); [void]$j.Start(); [void]$j.Join(180000); Is $j.Ok 'an empty database is accepted' (($j.Steps | ForEach-Object { "$($_.Name) $($_.State) $($_.Detail)" }) -join '; '); $script:note = "$($j.Steps[4].Detail). $($j.Steps[3].Detail)"
        $j = New-Object Dm.SqlTest (Get-At "${Database}_not_there"); [void]$j.Start(); [void]$j.Join(180000); Is ($j.Steps[2].State -eq 'bad' -and $j.Steps[1].State -eq 'ok') 'a database that is not there' $j.Steps[2].Detail
        $a = Get-At; $a.User = 'dm_nobody'; $a.Password = ConvertTo-SecureString 'not a real one' -AsPlainText -Force; $j = New-Object Dm.SqlTest $a; [void]$j.Start(); [void]$j.Join(180000); Is ($j.Steps[1].State -eq 'bad') 'a wrong account' (($j.Steps | ForEach-Object { "$($_.State) $($_.Detail)" }) -join '; ')
        $a = Get-At; $a.Trust = $false; $j = New-Object Dm.SqlTest $a; [void]$j.Start(); [void]$j.Join(180000); if ($LogFile) { [IO.File]::AppendAllText($LogFile, "  without trust: $(($j.Steps | ForEach-Object { "$($_.State) $($_.Detail)" }) -join '; ')`r`n") }; Is ($j.Ok -or $j.Cert) 'the certificate is named' $j.Steps[0].Detail
    }
    . ([scriptblock]::Create($cases.Substring($at0)))

    if ($port) {
        Case 'The network is cut in the middle of a batch' {
            $relay = New-Object Dm.SqlRelay('127.0.0.1', $port, 0); $w2 = New-Object Dm.SqlWorld; $w2.At = Get-At $Database "tcp:127.0.0.1,$($relay.Port)"; $f = New-Object Dm.SqlFault; $old = $world; try {
                $a = New-Object Dm.SqlPc("$dir\cut", 'A', '\\files.example.net\cut', $w2.Maker($f)); [void][Dm.SqlCheck]::Make($a.Home, $a.Root, 40000, 40, 9); $a.Open(); $script:pcs += $a; $relay.CutAt = $relay.Bytes + 300000; $a.Follow(); $sent = 0
                for ($i = 0; $i -lt 12; $i++) { [void](Until $a { $relay.CutAt -lt 0 } 4000); $a.Send($sent, 1500, "cut $i"); $sent += 1500; $a.St.Flush(); $relay.CutAt = $relay.Bytes + 20000 + 90000 * $i; [void](Until $a { $a.F.Phase -ne 'down' } 5000) }; $relay.CutAt = -1; Is $a.Done(120000) 'copied' $a.F.Phase; $s = $world.Same($a); Is (-not $s) 'no lost and no double rows' $s; $script:note = "cut $($relay.Cuts) times"; Is ($relay.Cuts -ge 8) 'was cut' $relay.Cuts
                $relay.Silent = $true; [Dm.SqlServer]::Seconds = 5; $w = [Diagnostics.Stopwatch]::StartNew(); $ms = [Dm.SqlCheck]::Send($a, $sent, 10000); $a.St.Flush(); Is ($ms -lt 1500) 'sending goes on when the server is silent' "$([int]$ms) ms"; Is (Until $a { $a.F.Problem -ne '' } 40000) 'the silence is noticed' "$([int]$w.Elapsed.TotalSeconds) s"; $relay.Silent = $false; $relay.Cut(); [Dm.SqlServer]::Seconds = 60; Is $a.Done(120000) 'copied afterwards'; $s = $world.Same($a); Is (-not $s) 'the same' $s
            } finally { $relay.Dispose(); [Dm.SqlServer]::Seconds = 60 }
        }
    }
    if ($all.Elapsed.TotalMinutes -lt $Minutes - 6) {
        Case "$($Million.ToString('N0', [Globalization.CultureInfo]::InvariantCulture)) images" {
            [GC]::Collect(); $c = [Globalization.CultureInfo]::InvariantCulture; $a = New-Pc 'Big' $Million; $w = [Diagnostics.Stopwatch]::StartNew(); $a.Follow(); Is $a.Done(420000) 'the list is copied' "$($a.F.Phase) $($a.F.Done)"; $t1 = $w.Elapsed.TotalSeconds; $w.Restart(); $ms = [Dm.SqlCheck]::Send($a, 0, $Million); Is $a.Done(300000) 'the status is copied'; $t2 = $w.Elapsed.TotalSeconds
            $size = One 'SELECT SUM(CAST(FILEPROPERTY(name, ''SpaceUsed'') AS bigint)) * 8 / 1024 FROM sys.database_files WHERE type = 0'; $est = [Math]::Round([Dm.SqlText]::Estimate($a.Cat, 1) / 1MB); $w.Restart(); $x = One "SELECT SUM(Sent) FROM dicom.PerClinic WHERE ArchiveNo = $($world.Of($a).No)"; $t3 = $w.Elapsed.TotalSeconds; Is ([long]$x -eq $a.St.SentCount) 'the view says the same' $x
            $a.Shut(); $a.Cat = $null; [GC]::Collect(); $b = $world.Pc("$dir\c$caseNo", 'Other', $a.Root, (New-Object Dm.SqlFault)); [Dm.SqlFetch]::Sample = $false; $w.Restart(); $j = $world.Fetch($a, $b, "$dir"); [void]$j.Start(); [void]$j.Join(300000); $t4 = $w.Elapsed.TotalSeconds; Is ($j.Error -eq '') 'opened on another computer' $j.Error; $b.Root = "$dir"; $b.Open(); $script:pcs += $b; $w.Restart(); $b.Follow(); Is (Until $b { $b.F.Phase -eq 'follow' -or $b.F.Phase -eq 'copy' } 300000) 'ready'; $t5 = $w.Elapsed.TotalSeconds; Is ($b.St.SentCount -eq $Million) 'all are known to be sent' $b.St.SentCount
            $script:note = "list $($t1.ToString('N0', $c)) s, status $($t2.ToString('N0', $c)) s, view $($t3.ToString('N1', $c)) s, open elsewhere $($t4.ToString('N0', $c)) + $($t5.ToString('N0', $c)) s, $size MB (guess $est)"
        }
    } else { $head += 'The large test was NOT run, because the others took too long' }
    $x = [int](One "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE program_name = N'DICOM Migrator' AND database_id = DB_ID() AND session_id <> @@SPID"); if ($x) { $head += "$x connections were still open at the end" }
} catch { $stop = "STOPPED: $($_.Exception.Message)"; [IO.File]::AppendAllText($LogFile, "$_`r`n$($_.ScriptStackTrace)`r`n") }
finally {
    $gone = if (-not $made) { 'No database was made' } else { try { Remove-TestDb; 'The test database is removed' } catch { "THE TEST DATABASE COULD NOT BE REMOVED: $($_.Exception.Message)" } }; try { [IO.Directory]::Delete($dir, $true) } catch { }
    $r = @($head) + @($lines | ForEach-Object { if ($_.Length -gt 180) { $_.Substring(0, 180) + '...' } else { $_ } }) + @($(if ($stop) { $stop }), "$gone. $([int]$good) right, $([int]$bad) wrong, $([Math]::Round($all.Elapsed.TotalMinutes, 1)) minutes. Everything: $LogFile") | Where-Object { $_ }
    [IO.File]::WriteAllLines($ResultFile, [string[]]$r); [IO.File]::AppendAllText($LogFile, "`r`n$($r -join "`r`n")`r`n"); $r
}
if ($stop -or $bad) { exit 1 }; exit 0
