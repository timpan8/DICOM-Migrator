# Measures the engine. Only one measurement runs at a time on the computer, also when several copies of the project are measured.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests/Bench.ps1 -What scan,send -Work D:\bench
# scan, edit, sort, delete, send, latency: real files.  big: a catalogue in memory with -Big images, no files.
param([string[]]$What = @('scan', 'edit', 'sort', 'send', 'latency', 'delete', 'big'), [Parameter(Mandatory = $true)][string]$Work, [int]$Files = 40000, [int]$Bytes = 60000, [int]$Big = 5000000, [int]$Port = 21071, [int]$Threads = 0)
. "$PSScriptRoot\Own.ps1"
$ErrorActionPreference = 'Stop'; $What = @($What -split ','); . "$PSScriptRoot\Load.ps1"; [Dm.Speed]::Files = $Threads
$mx = New-Object Threading.Mutex($false, 'Local\dm-bench'); try { [void]$mx.WaitOne() } catch [Threading.AbandonedMutexException] { }
$inv = [Globalization.CultureInfo]::InvariantCulture; $me = [Diagnostics.Process]::GetCurrentProcess()
function Show($n, $sec, $count, $mb) { $me.Refresh(); Write-Host ('{0,-26} {1,8} s {2,10} files/s {3,7} MB/s   memory {4:N0} MB' -f $n, $sec.ToString('0.00', $inv), $(if ($count) { [int]($count / $sec) }), $(if ($mb) { [int]($mb / $sec) }), ($me.WorkingSet64 / 1MB)) }
function Run($j) { $s = [Diagnostics.Stopwatch]::StartNew(); [void]$j.Start(); [void]$j.Join(1800000); if ($j.Error) { throw $j.Error }; $s.Elapsed.TotalSeconds }
# Opening a file without buffering makes Windows drop it from the cache, so the next read comes from the disk
Add-Type -Namespace B -Name Cold -MemberDefinition '[DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string n, uint a, uint s, IntPtr p, uint c, uint f, IntPtr t); public static void Drop(string root) { System.Threading.Tasks.Parallel.ForEach(System.IO.Directory.EnumerateFiles(root, "*", System.IO.SearchOption.AllDirectories), delegate(string f) { using (Microsoft.Win32.SafeHandles.SafeFileHandle h = CreateFileW(f, 0x80000000, 7, IntPtr.Zero, 3, 0x20000000, IntPtr.Zero)) { } }); }'
Write-Host "PowerShell $($PSVersionTable.PSVersion), $Files files of $([int]($Bytes / 1000)) KB, $Work"
$in = "$Work\in-$Files-$Bytes"; $mb = $Files * [double]$Bytes / 1e6; $h = "$Work\home"; if (Test-Path -LiteralPath $h) { Remove-Item -LiteralPath $h -Recurse -Force }; [void][IO.Directory]::CreateDirectory($h)
if (@($What | Where-Object { $_ -ne 'big' }).Count) {
    if (-not (Test-Path -LiteralPath "$in.ok")) { [Dm.Gen]::Many($in, $Files, $Bytes, $true); [IO.File]::WriteAllText("$in.ok", '') }
    if ($What -contains 'scan') { [B.Cold]::Drop($in); $j = New-Object Dm.Scanner($in, $h, $false, $null); $s = Run $j; Show 'scan, cold' $s $Files; $j = New-Object Dm.Scanner($in, $h, $false, $null); $s = Run $j; Show 'scan, warm' $s $Files; $j = New-Object Dm.Scanner($in, $h, $false, $j.Result); $s = Run $j; Show 'scan, nothing new' $s $Files; [B.Cold]::Drop($in); $j2 = New-Object Dm.Scanner($in, $h, $true, $null); $s = Run $j2; Show 'scan, full, cold' $s $Files $mb; $c = $j.Result }
    else { $j = New-Object Dm.Scanner($in, $h, $false, $null); [void](Run $j); $c = $j.Result }
    if ($What -contains 'edit') { $r = New-Object 'Collections.Generic.List[Dm.Rule]'; $r.Add([Dm.Rule]::Make([uint32]0x00102297, 'set', '', 'Unknown')); [B.Cold]::Drop($in); $s = Run (New-Object Dm.EditJob($c.Where(''), $r, $null, $in, "$Work\copies", $false, $true, $null)); Show 'edit, test run, cold' $s $Files; [B.Cold]::Drop($in); $s = Run (New-Object Dm.EditJob($c.Where(''), $r, $null, $in, "$Work\copies", $false, $false, $null)); Show 'edit, save copies, cold' $s $Files $mb; [void](Run (New-Object Dm.DeleteJob("$Work\copies", $false, $false, $false))) }
    if ($What -contains 'sort') { [B.Cold]::Drop($in); $m = New-Object 'Collections.Generic.Dictionary[string,string]'; $s = Run (New-Object Dm.SortJob($c.Where(''), [string[]]('Clinic', 'Patient ID', 'Study date'), "$Work\sorted", $false, $m)); Show 'sort, copy, cold' $s $Files $mb; $s = Run (New-Object Dm.DeleteJob("$Work\sorted", $false, $false, $false)); Show 'delete' $s $Files }
    elseif ($What -contains 'delete') { [Dm.Gen]::Many("$Work\del", $Files, 2000, $true); $s = Run (New-Object Dm.DeleteJob("$Work\del", $false, $false, $false)); Show 'delete, small files' $s $Files }
    foreach ($w in 'send', 'latency') {
        if ($What -notcontains $w) { continue }; $p = New-Object Dm.TestPacs($Port); if ($w -eq 'latency') { $p.DelayMs = 20 }; $t = New-Object Dm.Target; $t.Nodes.Add([Dm.Node]::Make('127.0.0.1', $Port, 1, 0, 0, 0)); $f = $c.Where(''); if ($w -eq 'latency') { $f = $f.GetRange(0, [Math]::Min(12000, $f.Count)) }; $hs = "$Work\home-$w"; if (Test-Path -LiteralPath $hs) { Remove-Item -LiteralPath $hs -Recurse -Force }; $st = New-Object Dm.State($hs, 'pacs')
        $ae = New-Object 'Collections.Generic.Dictionary[string,string]'; [B.Cold]::Drop($in); foreach ($r in $f) { $r.F = 0 }; $j = New-Object Dm.Sender($t, $f, $ae, 'KLINIK01', $in, $st); $s = Run $j; Show $(if ($w -eq 'send') { 'send, cold' } else { 'send, PACS needs 20 ms' }) $s $f.Count ($f.Count * [double]$Bytes / 1e6); if ($p.Images.Count -ne $f.Count) { Write-Host "  WRONG: $($p.Images.Count) of $($f.Count) images arrived, $($j.Failed) failed" }; $st.Dispose(); $p.Close()
    }
}
if ($What -contains 'big') {
    # Ten images in a study, 500 clinic names: what 10-20 TB can look like
    $s = [Diagnostics.Stopwatch]::StartNew(); $c = [Dm.Gen]::Big($Big, "$h\big"); Show 'big: made' $s.Elapsed.TotalSeconds $Big
    foreach ($x in @(
            @('count', { $c.Count() }), @('save', { $c.Save() }), @('load', { $script:c = $null; [GC]::Collect(); $script:c = [Dm.Catalog]::Load("$h\big") }), @('names', { [void]$c.Names() }), @('progress', { [void]$c.Progress() }), @('list of broken', { [void]$c.Where('broken') }), @('files for all clinics', { $script:f = $c.Where('') }),
            @('mark all as sent', { $script:st = New-Object Dm.State("$h\big", 'pacs'); [Dm.Gen]::SendAll($script:st, $c); $script:st.Dispose() }), @('open status', { $script:st = New-Object Dm.State("$h\big", 'pacs'); $script:st.Apply($c) }), @('forget sent', { foreach ($i in 1) { [Dm.Gen]::Reset($c) } }),
            @('prepare sending', { $t = New-Object Dm.Target; $t.Nodes.Add([Dm.Node]::Make('127.0.0.1', $Port, 1, 0, 0, 0)); $script:j = New-Object Dm.Sender($t, $script:f, (New-Object 'Collections.Generic.Dictionary[string,string]'), 'KLINIK01', 'D:\DICOM', $script:st) }))) { $s = [Diagnostics.Stopwatch]::StartNew(); . $x[1]; Show "big: $($x[0])" $s.Elapsed.TotalSeconds }
    [GC]::Collect(); $me.Refresh(); Write-Host ('big: memory in use {0:N0} MB' -f ([GC]::GetTotalMemory($true) / 1MB)); $script:st.Dispose()
}
$mx.ReleaseMutex()
