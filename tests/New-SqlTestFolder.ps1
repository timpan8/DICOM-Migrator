# Puts what the test of SQL Server needs in one folder that can be copied to another computer
param([Parameter(Mandatory = $true)][string]$To)
$ErrorActionPreference = 'Stop'; $root = Split-Path -Parent $PSScriptRoot; [void][IO.Directory]::CreateDirectory($To)
[IO.File]::WriteAllText("$To\engine.cs", ((Get-ChildItem -LiteralPath "$root\src\engine" -Filter *.cs | Sort-Object Name | ForEach-Object { [IO.File]::ReadAllText($_.FullName) }) -join "`n"))
foreach ($f in 'Sql.Tests.ps1', 'SqlBuiltIn.Tests.ps1', 'Sql.Measure.ps1', 'SqlCases.ps1', 'SqlCases.cs', 'SqlLoad.ps1', 'Gen.cs') { [IO.File]::Copy("$PSScriptRoot\$f", "$To\$f", $true) }; "Ready: $To"
