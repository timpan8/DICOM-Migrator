# Compiles the engine and everything that the tests of "Repair files" need, and makes damaged files of many kinds. More: other files with code for the tests
param([switch]$NoCompile, [string[]]$More = @())
if (-not $NoCompile) {
    $root = Split-Path -Parent $PSScriptRoot
    $cs = (@(Get-ChildItem -LiteralPath "$root\src\engine" -Filter *.cs | Sort-Object Name | ForEach-Object { $_.FullName }) + @(@('TestPacs.cs', 'Gen.cs', 'ArchivePacs.cs', 'ConvertGen.cs', 'RepairFuzz.cs') + $More | ForEach-Object { "$root\tests\$_" }) | ForEach-Object { [IO.File]::ReadAllText($_) }) -join "`n"
    if ($PSVersionTable.PSVersion.Major -ge 6) { Add-Type -TypeDefinition $cs -CompilerOptions '-optimize+' -IgnoreWarnings -WarningAction SilentlyContinue }
    else { $p = New-Object CodeDom.Compiler.CompilerParameters; $p.CompilerOptions = '/optimize+ /nowarn:420'; $p.GenerateInMemory = $true; [void]$p.ReferencedAssemblies.AddRange(@('System.dll', 'System.Core.dll', 'System.IO.Compression.dll', 'System.Data.dll', 'System.Xml.dll')); Add-Type -TypeDefinition $cs -CompilerParameters $p }
}
$LE = '1.2.840.10008.1.2.1'; $IM = '1.2.840.10008.1.2'; $BE = '1.2.840.10008.1.2.2'; $JB = '1.2.840.10008.1.2.4.50'; $JL = '1.2.840.10008.1.2.4.70'; $J2 = '1.2.840.10008.1.2.4.90'
$Lat = [Text.Encoding]::GetEncoding(28591); $Wide = 64; $High = 48
$Pic = [Dm.Enc]::Picture($Wide, $High, 1, 12, 0, 7); $Pic8 = [int[]]@(for ($i = 0; $i -lt $Wide * $High; $i++) { $x = $i % $Wide; $y = [Math]::Floor($i / $Wide); if ($x -gt 40) { 90 } else { ($x * $y + 13 * ($i % 7)) % 200 } }); $Px = (New-Object Dm.Dc $LE).Bytes($Pic, 16)
# The usual tags of an invented image. Without: tags that are left out
function Tags-Of($nr, $ts = $LE, [string[]]$Without = @(), $series = '1.2.9.2', $study = '1.2.9.1') {
    $d = New-Object Dm.Dc $ts
    foreach ($t in @(0x00080018, 'UI', "1.2.9.7.$nr"), @(0x00080020, 'DA', '20200102'), @(0x00080050, 'SH', 'ACC1'), @(0x00080060, 'CS', 'CR'), @(0x00080080, 'LO', 'KLINIK01'), @(0x00081030, 'LO', 'Study one'), @(0x00100010, 'PN', 'Testsson^Rex'), @(0x00100020, 'LO', 'P-1'), @(0x00104000, 'LT', 'A comment'), @(0x0020000D, 'UI', $study), @(0x0020000E, 'UI', $series), @(0x00200011, 'IS', '1'), @(0x00200013, 'IS', "$nr")) { if ($Without -notcontains ('{0:X8}' -f $t[0])) { [void]$d.S([uint32]$t[0], $t[1], $t[2]) } }; $d
}
function Native($nr, $ts = $LE, [string[]]$Without = @()) { $d = (Tags-Of $nr $ts $Without).Image($Wide, $High, 1, 'MONOCHROME2', 16, 12, $false); if ($ts -eq $BE) { , $d.File($d.Bytes($Pic, 16), 'OW') } else { , $d.File($Px, 'OW') } }
function Squeezed($nr, $ts, [byte[][]]$frames, $bits = 8) { $d = (Tags-Of $nr $ts); if ($frames.Count -gt 1) { [void]$d.S(0x00280008, 'IS', "$($frames.Count)") }; $f = New-Object 'byte[][][]' $frames.Count; for ($i = 0; $i -lt $frames.Count; $i++) { $f[$i] = [byte[][]](, $frames[$i]) }; , $d.Image($Wide, $High, 1, 'MONOCHROME2', $(if ($bits -gt 8) { 16 } else { 8 }), $bits, $false).Packed($f, 0) }
$JpgB = [Dm.Enc]::JpgEnc($Pic8, $Wide, $High, 1, 8, 2, 1, 1, 0, $false, 0); $JpgL = [Dm.Enc]::LossEnc($Pic, $Wide, $High, 1, 12, 1, 0, 0, $false); $J2kB = [Dm.Enc]::J2Enc($Pic, $Wide, $High, 1, 12, (New-Object Dm.Enc+J2))
# Where a tag starts in the file. Explicit little endian
function Spot([byte[]]$b, [uint32]$tag, $from = 132) { $g = [BitConverter]::GetBytes([uint16]($tag -shr 16)) + [BitConverter]::GetBytes([uint16]($tag -band 0xFFFF)); $s = $Lat.GetString($b); $i = $s.IndexOf($Lat.GetString([byte[]]$g), $from, [StringComparison]::Ordinal); if ($i -lt 0) { throw "tag $tag" }; $i }
function Join-Bytes { $m = New-Object IO.MemoryStream; foreach ($a in $args) { [byte[]]$x = $a; $m.Write($x, 0, $x.Length) }; , $m.ToArray() }
function Part([byte[]]$b, $from, $n = -1) { if ($n -lt 0) { $n = $b.Length - $from }; $r = New-Object byte[] $n; [Array]::Copy($b, $from, $r, 0, $n); , $r }
# Replaces old bytes at a place with new ones
function Swap([byte[]]$b, $at, $old, $new) { , (Join-Bytes (Part $b 0 $at) $new (Part $b ($at + $old))) }
function Text($s) { , [byte[]]$Lat.GetBytes($s) }
function Data-At([byte[]]$b) { Spot $b ([uint32]0x00080016) }
# name -> bytes, what it should be called and if it can be repaired. Problem is the text of Fix.Problem, '' = nothing is wrong
function Damaged {
    $r = New-Object Collections.ArrayList; $n = 0; $add = { param($name, $b, $problem, $can) [void]$r.Add([pscustomobject]@{ Name = $name; Bytes = [byte[]]$b; Problem = $problem; Can = $can }) }
    & $add 'fine.dcm' (Native 1) '' $false
    $b = Native 2; & $add 'nohead.dcm' (Part $b (Data-At $b)) 'Missing header' $true
    & $add 'noname' (Native 3) 'No .dcm in the name' $true
    $b = Native 4; $i = Spot $b ([uint32]0x00104000); $b[$i + 10] = 1; $b[$i + 12] = 0; & $add 'chars.dcm' $b 'Damaged tags' $true
    $b = Native 5; $i = Spot $b ([uint32]0x00080080); & $add 'odd.dcm' (Swap $b ($i + 6) 10 (Join-Bytes ([byte[]](7, 0)) (Text 'KLINIK0'))) 'Damaged tags' $true
    $b = Native 6; $i = Spot $b ([uint32]0x00080020); $b[$i + 4] = [byte][char]'L'; $b[$i + 5] = [byte][char]'O'; & $add 'type.dcm' $b 'Damaged tags' $true
    $b = Native 7; $i = Spot $b ([uint32]0x00080050); $b[$i + 4] = 63; $b[$i + 5] = 63; & $add 'strange.dcm' $b 'Damaged tags' $true
    $b = Native 8; $i = Spot $b ([uint32]0x00080020); & $add 'date.dcm' (Swap $b ($i + 6) 10 (Join-Bytes ([byte[]](10, 0)) (Text '2020.01.02'))) 'Damaged tags' $true
    $b = Native 9 $IM; $m = Native 9; $k = Spot $m ([uint32]0x00080016); & $add 'wrongformat.dcm' (Join-Bytes (Part $m 0 $k) (Part $b (Data-At $b))) 'Wrong format in the header' $true
    $b = Native 10; & $add 'noformat.dcm' (Join-Bytes (Part $b 0 132) (Part $b (Data-At $b))) 'Missing header' $true
    $b = Native 11; & $add 'nopreamble.dcm' (Part $b 128) 'Missing header' $true
    $b = Squeezed 12 $JB (, $JpgB); $m = Native 12; & $add 'saysplain.dcm' (Join-Bytes (Part $m 0 (Data-At $m)) (Part $b (Data-At $b))) 'Wrong format in the header' $true
    $b = Native 13; $i = Spot $b ([uint32]0x00080018); & $add 'noimageid.dcm' (Swap $b $i (8 + $b[$i + 6]) @()) 'Missing ID' $true
    & $add 'noseries.dcm' (Native 14 $LE '0020000E') 'Missing ID' $true
    & $add 'nostudy.dcm' (Native 15 $LE '0020000D') 'Missing ID' $true
    & $add 'junk.dcm' (Join-Bytes (Native 16) (Text ('<html>not a part of the image</html>' * 20))) 'Extra data at the end' $true
    $b = Native 17; & $add 'cut.dcm' (Part $b 0 ($b.Length - 2000)) 'Cut off' $true
    $b = Squeezed 18 $JB (, $JpgB); & $add 'cutjpeg.dcm' (Part $b 0 ($b.Length - 200)) 'Cut off' $true
    $b = Squeezed 19 $JL (, $JpgL) 12; & $add 'cutlossless.dcm' (Part $b 0 ($b.Length - 900)) 'Cut off' $true
    $b = Squeezed 20 $JB ($JpgB, $JpgB, $JpgB); & $add 'cutfilm.dcm' (Part $b 0 ($b.Length - 300)) 'Cut off' $true
    $b = Squeezed 21 $J2 (, $J2kB) 12; & $add 'cutj2k.dcm' (Part $b 0 ($b.Length - 900)) 'Cut off' $false
    $b = Native 22; & $add 'cutearly.dcm' (Part $b 0 ((Spot $b ([uint32]0x00100020)) + 6)) 'Cut off' $false
    $b = Native 23; $i = Spot $b ([uint32]0x00081030); $b[$i + 6] = 0xF0; $b[$i + 7] = 0xFF; & $add 'length.dcm' $b 'Damaged tags' $true
    $b = Native 24; $i = Spot $b ([uint32]0x00100010); $b[$i + 6] = 0xF0; $b[$i + 7] = 0xFF; & $add 'lengthname.dcm' $b 'Damaged tags' $true
    $b = Native 25; $i = Spot $b ([uint32]0x00100010); for ($q = $i; $q -lt $i + 30; $q++) { $b[$q] = 0xA7 }; & $add 'lostname.dcm' $b 'Damaged' $false
    & $add 'empty.dcm' ([byte[]]@()) 'Damaged' $false
    $b = Native 26 $BE; & $add 'big.dcm' (Part $b 0 ($b.Length - 1000)) 'Cut off' $true
    $b = Native 27 $IM; & $add 'cutimplicit' (Part $b 0 ($b.Length - 1000)) 'Cut off' $true
    $b = Native 28; $z = Join-Bytes (Part $b (Data-At $b)); & $add 'nohead-cut' (Part $z 0 ($z.Length - 3000)) 'Cut off' $true
    , $r
}
