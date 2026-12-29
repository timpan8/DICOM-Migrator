# The other computer in SqlNews.Tests.ps1: a process of its own that takes the archive over and changes something. Do: link, hold, or keep (has the archive until a line comes)
param([string]$File, [string]$Dir, [string]$Images, [string]$Id, [string]$Do)
$ErrorActionPreference = 'Stop'; . "$PSScriptRoot\SqlLoad.ps1"; [Dm.SqlFollow]::Every = 100; [Dm.SqlFollow]::Beats = 500; [Dm.SqlFollow]::Fill = $false
$w = New-Object Dm.SqlWorld; $w.At = New-Object Dm.SqlAt; $w.At.File = $File; $f = New-Object Dm.SqlFault; $p = $w.Pc($Dir, 'COMPUTER-2', $Images, $f)
$j = New-Object Dm.SqlFetch($w.Follower($f), $Id, $p.Home, $Images); [void]$j.Start(); [void]$j.Join(60000); if ($j.Error) { throw $j.Error }; $p.Open(); $p.Follow(); [void]$p.Until({ $p.F.Phase -ne 'start' }, 20000); if ($p.F.Phase -eq 'wait') { $p.F.TakeOver() }; if (-not $p.Done(60000)) { throw "$($p.F.Phase) $($p.F.Problem)" }
if ($Do -eq 'link') { $p.Links['Vet North'] = 'Clinic North'; $p.F.Lists($p.Links, $p.Aes, $p.Off, '', $p.Parts.Pack()) }; if ($Do -eq 'hold') { $p.St.Hide(1, '') }; Start-Sleep -Milliseconds 700; if (-not $p.Done(60000)) { throw "$($p.F.Phase) $($p.F.Problem)" }
[Console]::Out.WriteLine('ready'); if ($Do -eq 'keep') { [void][Console]::In.ReadLine() }; $p.Shut()
