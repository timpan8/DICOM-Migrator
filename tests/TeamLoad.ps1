# The engine, the test PACS and the help for the team tests
$root = Split-Path -Parent $PSScriptRoot
$cs = (Get-ChildItem -LiteralPath "$root\src\engine" -Filter *.cs | Sort-Object Name | ForEach-Object { [IO.File]::ReadAllText($_.FullName) }) -join "`n"
foreach ($f in 'TestPacs.cs', 'Gen.cs', 'TeamTest.cs') { $cs += "`n" + [IO.File]::ReadAllText("$root\tests\$f") }
if ($PSVersionTable.PSVersion.Major -ge 6) { Add-Type -TypeDefinition $cs -CompilerOptions '-optimize+' -IgnoreWarnings -WarningAction SilentlyContinue }
else { $p = New-Object CodeDom.Compiler.CompilerParameters; $p.CompilerOptions = '/optimize+ /nowarn:420'; $p.GenerateInMemory = $true; [void]$p.ReferencedAssemblies.AddRange(@('System.dll', 'System.Core.dll', 'System.IO.Compression.dll', 'System.Data.dll', 'System.Xml.dll')); Add-Type -TypeDefinition $cs -CompilerParameters $p }
