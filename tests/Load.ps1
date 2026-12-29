# Compiles the engine and the test PACS for a test run
$root = Split-Path -Parent $PSScriptRoot
$cs = (Get-ChildItem -LiteralPath "$root\src\engine" -Filter *.cs | Sort-Object Name | ForEach-Object { [IO.File]::ReadAllText($_.FullName) }) -join "`n"
$cs += "`n" + [IO.File]::ReadAllText("$root\tests\TestPacs.cs") + "`n" + [IO.File]::ReadAllText("$root\tests\Gen.cs") + "`n" + [IO.File]::ReadAllText("$root\tests\ArchivePacs.cs")  + "`n" + [IO.File]::ReadAllText("$root\tests\RelayPacs.cs")
if ($PSVersionTable.PSVersion.Major -ge 6) { Add-Type -TypeDefinition $cs -CompilerOptions '-optimize+' -IgnoreWarnings -WarningAction SilentlyContinue }
else { $p = New-Object CodeDom.Compiler.CompilerParameters; $p.CompilerOptions = '/optimize+ /nowarn:420'; $p.GenerateInMemory = $true; [void]$p.ReferencedAssemblies.AddRange(@('System.dll', 'System.Core.dll', 'System.IO.Compression.dll', 'System.Data.dll', 'System.Xml.dll')); Add-Type -TypeDefinition $cs -CompilerParameters $p }
