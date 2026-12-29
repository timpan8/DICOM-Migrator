# Several real computers without a window. Copy the folders src\engine and tests to every computer (or start from a share).
# Main:    powershell -ExecutionPolicy Bypass -File Team.Run.ps1 -Role main -Team \\server\share\team -Files \\server\share\images -Pacs 192.0.2.10 -Port 104 -Ae PACS -Calling MIGRATOR
# Helper:  powershell -ExecutionPolicy Bypass -File Team.Run.ps1 -Role helper -Team \\server\share\team
# The helper says yes by itself to the PACS and the folders that the main computer gives, so use it for tests only.
# Stop: Ctrl+C, or a file with the name "stop" in -Data. Start again with the same line: it goes on. The files are only read. Another PACS needs another -Data, or -PacsId.
param([Parameter(Mandatory)][ValidateSet('main', 'helper')][string]$Role, [Parameter(Mandatory)][string]$Team, [string]$Files, [string]$SeenAs = '', [string]$Pacs, [int]$Port = 104, [string]$Ae, [string]$Calling = 'MIGRATOR', [string]$PacsId = 'test', [int]$Connections = 0,
    [switch]$MainRests, [string]$Data = (Join-Path $env:TEMP "dm-team-run-$Role"), [string]$Name = $env:COMPUTERNAME, [int]$Parent = 0)
$ErrorActionPreference = 'Stop'; $dir = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\engine'; $cs = (Get-ChildItem -LiteralPath $dir -Filter *.cs | Sort-Object Name | ForEach-Object { [IO.File]::ReadAllText($_.FullName) }) -join "`n"
if ($PSVersionTable.PSVersion.Major -ge 6) { Add-Type -TypeDefinition $cs -CompilerOptions '-optimize+' -IgnoreWarnings -WarningAction SilentlyContinue }
else { $p = New-Object CodeDom.Compiler.CompilerParameters; $p.CompilerOptions = '/optimize+ /nowarn:420'; $p.GenerateInMemory = $true; [void]$p.ReferencedAssemblies.AddRange(@('System.dll', 'System.Core.dll', 'System.IO.Compression.dll', 'System.Data.dll', 'System.Xml.dll')); Add-Type -TypeDefinition $cs -CompilerParameters $p }
$sha = [Security.Cryptography.SHA256]::Create(); $version = 'run ' + ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($cs.Replace("`r", '')))) -replace '-').Substring(0, 6); [void](New-Item -ItemType Directory $Data -Force); $stop = Join-Path $Data 'stop'; Remove-Item -LiteralPath $stop -ErrorAction SilentlyContinue
function Say([string]$t) { $x = "$([DateTime]::Now.ToString('HH:mm:ss')) $t"; Write-Host $x; try { [IO.File]::AppendAllText((Join-Path $Data 'log.txt'), "$x`r`n") } catch { } }
function Logs($j) { $l = ''; while ($j.Log.TryDequeue([ref]$l)) { Say $l } }
if ($Role -eq 'helper') {
    $h = New-Object Dm.Helper($Team, $Data, $version, $Name); $was = ''; $n = 0; [void]$h.Start(); Say "$Name helps, version $version"
    try { while ($h.Running -and -not (Test-Path -LiteralPath $stop) -and (-not $Parent -or (Get-Process -Id $Parent -ErrorAction SilentlyContinue))) { if ($h.Question) { Say "yes to: $($h.Question -replace "`n", '; ')"; $h.Approve() }; Logs $h; $m = $h.Me; $s = "$($m.Status) $($m.Problem)"; if ($s -ne $was -or ++$n % 50 -eq 0) { Say "$s | $($m.Done) sent, $($m.Failed) failed, $($m.Speed)"; $was = $s }; Start-Sleep -Milliseconds 200 } } finally { $h.Stop = $true; [void]$h.Join(40000); Logs $h; Say "END sent $($h.Me.Done) failed $($h.Me.Failed) $($h.Error)" }
    return
}
if (-not $Files -or -not $Pacs -or -not $Ae) { throw 'The main computer needs -Files, -Pacs and -Ae' }
if (-not (Test-Path -LiteralPath "$Data\catalog.bin")) { Say "Scans $Files"; $sc = New-Object Dm.Scanner($Files, $Data, $false, $null); [void]$sc.Start(); while ($sc.Running) { Start-Sleep -Milliseconds 200 }; if ($sc.Error) { throw $sc.Error } }
$c = [Dm.Catalog]::Load($Data); $st = New-Object Dm.State($Data, $PacsId); $st.Apply($c); $to = New-Object Dm.Target; $to.Calling = $Calling; $to.Connections = $Connections; $to.Nodes.Add([Dm.Node]::Make($Pacs, $Port, 100, 0, 0, 0)); $map = New-Object 'Collections.Generic.Dictionary[string,string]'
$main = [Dm.Team]::Create($Team, $version, $Name); Say "$Name is the main computer, version $version. $($c.Images) images, $($st.SentCount) are sent already"
$j = New-Object Dm.TeamSend($main, $to, $c.Files, $map, $Ae, $Files, $st); $j.MainSends = -not $MainRests; $j.Setup = New-Object Dm.TeamSetup($main, $c.Files, $st, [string[]]@($Files), [string[]]@($SeenAs), $to, $Ae, $PacsId, $Files); [void]$j.Start(); $n = 0
try { while ($j.Running -and -not (Test-Path -LiteralPath $stop) -and (-not $Parent -or (Get-Process -Id $Parent -ErrorAction SilentlyContinue))) { Logs $main; Logs $j; if (++$n % 25 -eq 0) { Say "$($j.Done) of $($j.Total), $($j.Failed) failed, $([int]$j.Rate) images/s, $([int]$j.MbRate) MB/s $($j.Wait)$($main.Problem) | $(($main.Computers | ForEach-Object { "$($_.Name): $($_.Status) $($_.Done)" }) -join ', ')" }; Start-Sleep -Milliseconds 200 } } finally {
    $all = -not $j.Running; $j.Stop = $true; [void]$j.Join(40000); Logs $j; Logs $main; $who = ($main.Computers | ForEach-Object { "$($_.Name) $($_.Done)" }) -join ', '; $marked = @($c.Files | Where-Object { $_.Sent }).Count; $main.Close(5000); $st.Dispose(); Say "$(if ($all) { 'END' } else { 'STOPPED' }) handled $($j.Done) of $($j.Total) failed $($j.Failed) held $($j.Held) in $([int]$j.Seconds) s. Marked as sent in all: $marked. $who $($j.Error)"
}
