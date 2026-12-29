# One computer in the team tests: a helper, or the main computer. Started by Team.Tests.ps1, ends when the file "stop" is in its folder
param([string]$Role, [string]$Folder, [string]$Home1, [string]$Name, [string]$Version = 'test', [string]$Src, [string]$Copies, [int]$Port, [int]$Yes = 1, [string]$Path = '', [int]$Parent)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\TeamLoad.ps1"
function Say($t) { try { [IO.File]::AppendAllText("$Home1\out.txt", "$t`r`n") } catch { } }
function Logs($j) { $l = ''; while ($j.Log.TryDequeue([ref]$l)) { Say $l } }
$go = { -not (Test-Path -LiteralPath "$Home1\stop") -and (Get-Process -Id $Parent -ErrorAction SilentlyContinue) }
if ($Role -eq 'helper') {
    $h = New-Object Dm.Helper($Folder, $Home1, $Version, $Name); if ($Path) { $h.SetPath($Src, $Path) }; [void]$h.Start(); Say 'started'; $was = ''
    while ((& $go) -and $h.Running) { if ($Yes -and $h.Question) { Say "question|$($h.Question -replace "`n", '; ')"; $h.Approve() }; $m = $h.Me; $s = "$($m.Status)|$($m.Problem)"; if ($s -ne $was) { Say "status|$s"; $was = $s }; Logs $h; Start-Sleep -Milliseconds 100 }
    $h.Stop = $true; [void]$h.Join(40000); Logs $h; Say "end|$($h.Me.Done)|$($h.Me.Failed)|$($h.Error)"
} else {
    $c = [Dm.Catalog]::Load($Home1); $st = New-Object Dm.State($Home1, 'x'); $st.Apply($c); $t = New-Object Dm.Target; $t.Calling = 'MIGRATOR'; $t.Timeout = 5; $t.Nodes.Add([Dm.Node]::Make('127.0.0.1', $Port, 50, 0, 0, 0))
    $team = [Dm.Team]::Create($Folder, $Version, $Name); $team.LostSeconds = 6; $team.BatchSeconds = 3; $team.Setup($c.Files, $st, [string[]]($Src, $Copies), $null, $t, 'KLINIK01', 'x', "$Src"); $ae = New-Object 'Collections.Generic.Dictionary[string,string]'
    $j = New-Object Dm.TeamSend($team, $t, $c.Files, $ae, 'KLINIK01', $Src, $st); $trace = [Dm.TeamTest]::Watch($j); [void]$j.Start(); Say 'started'; while ((& $go) -and $j.Running) { Logs $j; Start-Sleep -Milliseconds 100 }
    $j.Stop = $true; [void]$j.Join(40000); Logs $j; $st.Dispose(); $team.Close(5000); foreach ($x in $trace.ToArray()) { Say "trace|$x" }; Say "end|$($j.Done)|$($j.Total)|$($j.Failed)|$($j.Error)"
}
