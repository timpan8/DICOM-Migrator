# The engine with what the tests of SQL Server need. In the folder for another computer the engine is one file, engine.cs
$one = "$PSScriptRoot\engine.cs"; $root = Split-Path -Parent $PSScriptRoot
$cs = if ([IO.File]::Exists($one)) { [IO.File]::ReadAllText($one) } else { (Get-ChildItem -LiteralPath "$root\src\engine" -Filter *.cs | Sort-Object Name | ForEach-Object { [IO.File]::ReadAllText($_.FullName) }) -join "`n" }
foreach ($f in 'Gen.cs', 'SqlCases.cs') { $cs += "`n" + [IO.File]::ReadAllText("$PSScriptRoot\$f") }
if ($PSVersionTable.PSVersion.Major -ge 6) { Add-Type -TypeDefinition $cs -CompilerOptions '-optimize+' -IgnoreWarnings -WarningAction SilentlyContinue }
else { $p = New-Object CodeDom.Compiler.CompilerParameters; $p.CompilerOptions = '/optimize+ /nowarn:420'; $p.GenerateInMemory = $true; [void]$p.ReferencedAssemblies.AddRange(@('System.dll', 'System.Core.dll', 'System.IO.Compression.dll', 'System.Data.dll', 'System.Xml.dll')); Add-Type -TypeDefinition $cs -CompilerParameters $p }
