# Speed of "PACS to PACS" through this computer, against two PACS in memory in the same process (they take a part of the processor too).  tests\Relay.Measure.ps1 [-Quick]
param([int]$Port = 23130, [string]$Work = (Join-Path $PSScriptRoot '..\work-m'), [switch]$Quick)
. "$PSScriptRoot\Own.ps1" -OwnEmpty
. "$PSScriptRoot\Relay.Tests.ps1" -Only 'none at all' -NoExit -Work $Work -Port $Port
[void][IO.Directory]::CreateDirectory($Work); $me = [Diagnostics.Process]::GetCurrentProcess()
foreach ($z in @(@{ n = 'small, 50 KB'; s = 200; i = 25; px = 50000 }, @{ n = 'large, 20 MB'; s = 20; i = 8; px = 20000000 })) {
    foreach ($d in 0, 20) { foreach ($way in 'C-GET', 'C-MOVE') {
        if ($Quick -and $way -eq 'C-MOVE') { continue }; Clear-Work; New-Pair -NoFill; $new.Light = $true; $old.Fill(1, $z.s, $z.i, $z.px, 'explicit'); $old.DelayMs = $d; $new.DelayMs = $d; $new.Window = 32
        $r = New-Relay (New-Plan -Move:($way -eq 'C-MOVE')); $r.Plan.From.Timeout = 60; $r.Plan.Timeout = 60; [void](Read-List $r $null); $j = New-Object Dm.RelayJob $r, $null, $r.Find($r.Plan.Pick, $null); $me.Refresh(); $c = $me.TotalProcessorTime.TotalSeconds; $w = [Diagnostics.Stopwatch]::StartNew(); [void]$j.Start(); $io = 0; while (-not $j.Join(20)) { $io = [Math]::Max($io, $j.InOpen) }; $t = $w.Elapsed.TotalSeconds; $me.Refresh()
        $n = $z.s * $z.i; "{0,-13} {1,2} ms {2,-6} {3,6:N0} images/s {4,6:N0} MB/s  {5,5:N1} s  memory at most {6:N0} MB  {7} connections in  processor {8:N0} s  done {9}/{10}{11}" -f $z.n, $d, $way, ($n / $t), ($new.GotBytes / 1e6 / $t), $t, ($j.MemoryTop / 1e6), $io, ($me.TotalProcessorTime.TotalSeconds - $c), $r.Sums()[3], $z.s, $(if ($j.Error) { " $($j.Error)" }); $r.Dispose(); $old.Close(); $new.Close(); $old.Clear(); [GC]::Collect() } }
}
exit 0
