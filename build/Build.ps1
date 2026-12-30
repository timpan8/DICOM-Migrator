<#
Builds DICOM-Migrator.ps1, the one file that contains the whole program.
  powershell -File build\Build.ps1
#>
[CmdletBinding()] param([string]$Version = '0.11.2')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$read = { param($p) [IO.File]::ReadAllText($p, [Text.Encoding]::UTF8).Replace("`r`n", "`n").Trim([char]0xFEFF, "`n") }
$cs = (Get-ChildItem -LiteralPath (Join-Path $root 'src\engine') -Filter *.cs | Sort-Object Name | ForEach-Object { & $read $_.FullName }) -join "`n"
$xaml = & $read (Join-Path $root 'src\app\Window.xaml')
$app = (Get-ChildItem -LiteralPath (Join-Path $root 'src\app') -Filter *.ps1 | Sort-Object Name | ForEach-Object { & $read $_.FullName }) -join "`n"
if ($cs -match "(?m)^'@" -or $xaml -match "(?m)^'@") { throw 'A line starts with a here-string end' }
[void][xml]$xaml
$text = $app.Replace('#VERSION#', $Version).Replace('#ENGINE#', $cs).Replace('#XAML#', $xaml)
$bad = [regex]::Match($text, '[^\x00-\x7F]')
if ($bad.Success) { throw ("Only plain ASCII is allowed, so the file survives every download: '{0}' near '{1}'" -f $bad.Value, $text.Substring([Math]::Max(0, $bad.Index - 40), 60)) }
$err = $null; $tok = $null; [void][Management.Automation.Language.Parser]::ParseInput($text, [ref]$tok, [ref]$err)
if ($err) { $err | ForEach-Object { Write-Host "$($_.Extent.StartLineNumber): $($_.Message)" }; throw 'Syntax error' }
$out = Join-Path $root 'DICOM-Migrator.ps1'
[IO.File]::WriteAllText($out, $text.Replace("`n", "`r`n"), (New-Object Text.ASCIIEncoding))
Write-Host "Built $out, $([int]((Get-Item -LiteralPath $out).Length / 1KB)) KB"
