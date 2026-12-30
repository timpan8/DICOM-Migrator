# Memory with 10 million files in the list, and speed. The data is removed afterwards
param([long]$Files = 10000000, [int]$Status = 5000000, [string]$Work = (Join-Path $PSScriptRoot "..\work-m$PID"), [switch]$Speed, [string]$Drive = '', [int]$Port = 24070)
. "$PSScriptRoot\Own.ps1"
$ErrorActionPreference = 'Stop'; $Work = [IO.Path]::GetFullPath($Work); [void][IO.Directory]::CreateDirectory($Work); $ver = $PSVersionTable.PSVersion.Major; try { . "$PSScriptRoot\Load.ps1" } catch { if (-not ('Dm.Clone' -as [type])) { throw } }
if (-not ('Dm.CloneTest' -as [type])) { $d = Get-ChildItem "$PSScriptRoot\..\bin\test-$ver-*.dll" | Sort-Object LastWriteTime | Select-Object -Last 1; throw 'Load.ps1 does not have the test classes' }
$me = [Diagnostics.Process]::GetCurrentProcess(); $sw = [Diagnostics.Stopwatch]::StartNew(); $peak = 0
function Mem([string]$n) { $me.Refresh(); $w = $me.PrivateMemorySize64 / 1MB; [GC]::Collect(); [GC]::WaitForPendingFinalizers(); [GC]::Collect(); $me.Refresh(); '{0,-44} {1,7:N0} MB before collection, {2,7:N0} MB after, peak working set {3:N0} MB, {4:N1} s' -f $n, $w, ($me.PrivateMemorySize64 / 1MB), ($me.PeakWorkingSet64 / 1MB), $sw.Elapsed.TotalSeconds; $sw.Restart() }
function Defender { $s = 0; foreach ($p in Get-CimInstance Win32_Process -Filter "Name='MsMpEng.exe'") { $s += ($p.KernelModeTime + $p.UserModeTime) / 1e7 }; $s }
"PowerShell $($PSVersionTable.PSVersion)"
try {
    if (-not $Speed) {
        Mem 'start'; $p = New-Object Dm.ClonePlan; $p.Folder = 'X:\archive'; $p.Space = "$Work\space"; $p.To = 'pacs'; $c = New-Object Dm.Clone("$Work\home", $p); [Dm.CloneTest]::BigList($c, $Files); Mem "list of $($c.Items) files written"
        "     list.dat $([int]((Get-Item "$Work\home\list.dat").Length / 1MB)) MB"; [void][Dm.CloneTest]::KnownCount($c); Mem 'last look: everything known in memory'
        [Dm.CloneTest]::Status($c, 250000, [int]($Status / 250000)); Mem "status of $Status files written"; "     status $([int]((Get-ChildItem "$Work\home\batch*" | Measure-Object Length -Sum).Sum / 1MB)) MB"; $c.Dispose(); $c = $null; Mem 'closed'
        $c = New-Object Dm.Clone("$Work\home", $null); Mem 'opened again'; "     $([Dm.CloneTest]::SopCount($c)) image IDs"; Mem 'IDs of everything that is cloned'; $c.Dispose()
    } else {
        [Dm.TestHooks]::DiskFloor = 10MB; $to = if ($Drive) { $Drive } else { "$Work\new" }
        foreach ($k in @('small', 20000, 5000), @('images 0.5 MB', 600, 520000)) {
            foreach ($d in 'server', 'home', 'space', 'new') { if (Test-Path "$Work\$d") { [IO.Directory]::Delete("$Work\$d", $true) } }; [Dm.Win]::ForgetFolders(); [Dm.CloneTest]::Many("$Work\server", $k[1], 500, $k[2]); $p = New-Object Dm.ClonePlan; $p.Folder = "$Work\server"; $p.Space = "$Work\space"; $p.To = 'folder'; $p.ToFolder = $to; $c = New-Object Dm.Clone("$Work\home", $p)
            $j = New-Object Dm.CloneList $c; [void]$j.Start(); [void]$j.Join(300000); foreach ($what in 'fetch and check', 'upload, read back, compare, remove') {
                if ($what -like 'upload*') { $c.Approve(1) }; $j = New-Object Dm.CloneJob $c; $j.Fetch = $what -like 'fetch*'; $d0 = Defender; $me.Refresh(); $c0 = $me.TotalProcessorTime.TotalSeconds; $cpu = 0; $n = 0; $t = [Diagnostics.Stopwatch]::StartNew(); [void]$j.Start(); while (-not $j.Join(1000)) { $cpu += (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average; $n++ }; $s = $t.Elapsed.TotalSeconds; $me.Refresh(); if ($j.Error) { throw $j.Error }
                $b = $c.Batches[0].GotBytes; '{0,-14} {1,-36} {2,6:N0} files/s {3,6:N0} MB/s in {4:N1} s. This program {5:N1} s CPU, MsMpEng {6:N1} s CPU, whole computer {7:N0} %' -f $k[0], $what, ($k[1] / $s), ($b / 1e6 / $s), $s, ($me.TotalProcessorTime.TotalSeconds - $c0), ((Defender) - $d0), $(if ($n) { $cpu / $n } else { 0 })
            }; $c.Dispose()
        }
    }
    if ($Speed) {
        foreach ($d in 'server', 'home', 'space', 'new') { if (Test-Path "$Work\$d") { [IO.Directory]::Delete("$Work\$d", $true) } }; [Dm.Win]::ForgetFolders(); [Dm.Gen]::Many("$Work\server", 600, 520000, $false); $a = New-Object Dm.ArchivePacs($Port); $a.MovePort = $Port + 1; $a.Add("$Work\server"); try { foreach ($get in $false, $true) {
            foreach ($d in 'home', 'space') { if (Test-Path "$Work\$d") { [IO.Directory]::Delete("$Work\$d", $true) } }; [Dm.Win]::ForgetFolders(); $p = New-Object Dm.ClonePlan; $p.From = 'pacs'; $p.To = 'none'; $p.Space = "$Work\space"; $q = $p.Server; $q.Host = '127.0.0.1'; $q.Port = $Port; $q.Called = 'NYA_PACS'; $q.Calling = 'MIGRATOR'; $q.Bind = '127.0.0.1'; $q.Listen = $Port + 1; $q.Get = $get; $c = New-Object Dm.Clone("$Work\home", $p); $j = New-Object Dm.CloneList $c; [void]$j.Start(); [void]$j.Join(300000); if ($j.Error) { throw $j.Error }
            $j = New-Object Dm.CloneJob $c; $j.Fetch = $true; $d0 = Defender; $t = [Diagnostics.Stopwatch]::StartNew(); [void]$j.Start(); [void]$j.Join(600000); $s = $t.Elapsed.TotalSeconds; if ($j.Error) { throw $j.Error }; '{0,-14} {1,-36} {2,6:N0} files/s {3,6:N0} MB/s in {4:N1} s ({5} images). MsMpEng {6:N1} s CPU' -f 'from a PACS', $(if ($get) { 'C-GET' } else { 'C-MOVE' }), ($c.Sum('Got') / $s), ($c.Sum('GotBytes') / 1e6 / $s), $s, $c.Sum('Got'), ((Defender) - $d0); $c.Dispose()
        } } finally { $a.Close() }
    }
} finally { if ($c) { $c.Dispose() }; if (Test-Path $Work) { [IO.Directory]::Delete("\\?\$Work", $true) } }
