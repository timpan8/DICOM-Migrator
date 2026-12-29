# One child of SqlHeap.Tests.ps1. How this process ends is the result
param([string]$Kind = 'close', [string]$Dir, [int]$Seconds = 10, [int]$Seed = 1, [string]$Tests = $PSScriptRoot)
$ErrorActionPreference = 'Stop'; $heap = "$PSScriptRoot\SqlHeap.cs"; $load = [IO.File]::ReadAllText("$Tests\SqlLoad.ps1").Replace("foreach (`$f in 'Gen.cs', 'SqlCases.cs') { `$cs += ", "`$cs += [IO.File]::ReadAllText(`$heap); foreach (`$f in 'Gen.cs', 'SqlCases.cs') { `$cs += ").Replace('$PSScriptRoot', $Tests)
. ([scriptblock]::Create($load))
if ($Kind -eq 'follow') { $w = New-Object Dm.SqlWorld; $w.At = New-Object Dm.SqlAt; $w.At.File = "$Dir\a.db"; [void][IO.Directory]::CreateDirectory($Dir); [Dm.SqlHeap]::Follow($w, $Dir, $Seconds, $Seed) } else { [Dm.SqlHeap]::Go($Kind, $Dir, $Seconds, $Seed) }
"END $Kind SQLite $([Dm.SqlLite]::Release()), PowerShell $($PSVersionTable.PSVersion), $([IntPtr]::Size * 8) bit"
if ($Kind -eq 'exit') { [Environment]::Exit(0) }
