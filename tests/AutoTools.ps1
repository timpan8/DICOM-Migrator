# What the small tests of Auto send share: invented images, a watched folder and a test PACS on 127.0.0.1. Dot-sourced after param. -Work must be outside the folder of the program: it is emptied first
if (-not $Work) { throw 'Run one of the tests of Auto send instead, such as AutoSame.Tests.ps1' }
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\Load.ps1"

# Short waits, so that the tests do not take long
$hooks = [Dm.AutoHooks]
$hooks::Settle = 300; $hooks::Look = 1000; $hooks::Soon = 700; $hooks::Grace = 1500; $hooks::Quiet = 800
$hooks::Away = 1500; $hooks::Probe = 600; $hooks::Stuck = 700; $hooks::Give = 4000; $hooks::Rounds = 2

$script:passed = 0
$script:failed = 0
$script:lane = $null
$today = [DateTime]::Now.ToString('yyyy-MM-dd')

function Is($Name, $Got, $Want) {
    if ("$Got" -ceq "$Want") { $script:passed++; return }
    $script:failed++
    Write-Host "FAIL $Name`: got '$Got', want '$Want'" -ForegroundColor Red
}

function Until([string]$Name, [scriptblock]$What, [int]$Seconds = 120) {
    $end = [DateTime]::UtcNow.AddSeconds($Seconds)
    while (-not (& $What)) {
        if ([DateTime]::UtcNow -gt $end) { Is "$Name, in time ($($lane.Status))" 'no' 'yes'; return }
        Start-Sleep -Milliseconds 50
    }
}

function New-Case([string]$Name) {
    $dir = "$Work\$Name"
    [void][IO.Directory]::CreateDirectory("$dir\Inbox")
    $pacs.Reset()
    $dir
}

function New-Image([string]$Id, [string]$Patient = 'Max', [string]$Form = 'explicit') {
    , [byte[]]([Dm.Gen]::One($Form, $Id, '1.9', '1.9.2', 'P9', $Patient, 'Demo Vet', '20200101', 3000, 'ISO_IR 100'))
}

function Save-File([string]$Path, [byte[]]$Bytes) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    [IO.File]::WriteAllBytes($Path, $Bytes)
}

function New-Set([string]$Dir) {
    $target = New-Object Dm.Target
    $target.Calling = 'SENDER'; $target.Timeout = 10; $target.RetrySeconds = 1; $target.Connections = 2
    $target.Nodes.Add([Dm.Node]::Make('127.0.0.1', $Port, 50, 0, 0, 0))
    $set = New-Object Dm.AutoSet
    $set.Id = 'a1'; $set.PacsId = 'p1'; $set.Called = 'ARCHIVE'; $set.Target = $target
    $set.Folder = "$Dir\Inbox"; $set.Handled = "$Dir\Handled"; $set.Problems = "$Dir\Problems"; $set.Work = "$Dir\Work"; $set.Home = "$Dir\Home"
    $set
}

function Start-Lane($Set) { $script:lane = New-Object Dm.AutoLane $Set; [void]$lane.Start() }
function Get-Reasons { (@($lane.Issues(100)) | ForEach-Object { "$($_.Name): $($_.What)" } | Sort-Object) -join ' / ' }
function Get-Names([string]$Dir) { if ([IO.Directory]::Exists($Dir)) { (@([IO.Directory]::GetFiles($Dir, '*', 'AllDirectories')) | Where-Object { $_ -notlike '*.why.txt' } | ForEach-Object { [IO.Path]::GetFileName($_) } | Sort-Object) -join ' ' } }
function Get-All([string]$Dir) { [Dm.Census]::Of("$Dir\Inbox", "$Dir\Handled", "$Dir\Problems") }

function Complete-Tests {
    if ($lane) { $lane.Dispose() }
    $pacs.Close()
    Write-Host "$passed passed, $failed failed (PowerShell $($PSVersionTable.PSVersion))"
    if ($failed) { exit 1 }
}

if ([IO.Directory]::Exists($Work)) { [IO.Directory]::Delete($Work, $true) }
[void][IO.Directory]::CreateDirectory($Work)
$pacs = New-Object Dm.TestPacs $Port
