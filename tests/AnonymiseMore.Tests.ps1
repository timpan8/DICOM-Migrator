# Anonymise: ways that a name could be left in the copy up to version 0.10.0, and that copies from then are held. All names are invented. Works in Windows PowerShell 5.1 and PowerShell 7.
param([string]$Work = (Join-Path $env:TEMP 'dm-anonymise-more'), [int]$Port = 22811)
. "$PSScriptRoot\Own.ps1" -OwnEmpty
$tokens = $null; $errs = $null; $file = "$PSScriptRoot\Anonymise.Tests.ps1"; $src = [IO.File]::ReadAllText($file)
# The helpers are those of Anonymise.Tests.ps1: everything before its first files
. ([scriptblock]::Create($src.Substring(0, $src.IndexOf('# 1. four levels down')).Replace('$PSScriptRoot', "$PSScriptRoot"))) -Work $Work -Port $Port
$all = [string[]]('name', 'owner', 'id', 'birth', 'vet', 'acc', 'note', 'private', 'clinic'); $keep = [string[]]($all | Where-Object { $_ -ne 'private' }); $A = [Text.Encoding]::ASCII
# One image with only these tags beside the ones that it needs. NoTop: without the first 132 bytes
function Bare($dir, $sop, $mode, [scriptblock]$tags, [switch]$NoTop, [byte[]]$meta = @())
{
    $x = New-Object Evil($mode, $false); $b = [Evil]::Join((& $tags $x), $x.T(0x00080005, 'CS', 'ISO_IR 100'), $x.T(0x00080016, 'UI', '1.2.840.10008.5.1.4.1.1.1.1'), $x.T(0x00080018, 'UI', "1.2.9.$sop"), $x.T(0x00080060, 'CS', 'CR'), $x.T(0x0020000D, 'UI', "1.2.8.$sop"), $x.T(0x0020000E, 'UI', "1.2.8.$sop.1"), $x.U(0x00280002, 1), $x.T(0x00280004, 'CS', 'MONOCHROME2'), $x.U(0x00280010, 16), $x.U(0x00280011, 16), $x.U(0x00280100, 16), $x.U(0x00280101, 16), $x.U(0x00280102, 15), $x.U(0x00280103, 0), $x.El(0x7FE00010, 'OW', (New-Object byte[] 512), $false))
    $f = [Evil]::File($mode, "1.2.9.$sop", $b, '', 'VETFIELD'); if ($NoTop) { $f = [byte[]]$f[132..($f.Length - 1)] }
    if ($meta.Length) { $n = 144 + [BitConverter]::ToInt32($f, 140); $f = [Evil]::Join([byte[]]$f[0..($n - 1)], $meta, [byte[]]$f[$n..($f.Length - 1)]); [BitConverter]::GetBytes([uint32]($n - 144 + $meta.Length)).CopyTo($f, 140) }; Put "$Work\$dir\$sop.dcm" $f
}
function Many([int]$n, [int]$w) { (0..($n - 1) | ForEach-Object { "Vet$($_.ToString("D$w"))" }) -join '\' }
$cases = [ordered]@{}; function Case($sop, $what, $mode, $tags, $kinds = 'all') { $cases["$sop"] = @($what, $kinds); Bare $kinds $sop $mode $tags }
$who = { param($x) $x.T(0x00100010, 'PN', 'Snowball^Testson') }

# ---- 1. texts in files without types
Case 501 'no types: method and tracer' 'i' { param($x) [Evil]::Join((& $who $x), $x.T(0x00181040, 'LO', 'given by Snowball'), $x.T(0x00541105, 'LO', 'For Testson')) }
Case 502 'no types: in an item' 'i' { param($x) [Evil]::Join((& $who $x), $x.Sq(0x00540016, $x.T(0x00080104, 'LO', 'Tracer for Snowball'))) }
# ---- 2. the first tags: there twice, or with the wrong type
Case 511 'birth date twice' 'e' { param($x) [Evil]::Join((& $who $x), $x.T(0x00100030, 'DA', '20110101'), $x.T(0x00100030, 'DA', '20110423')) }
Case 512 'accession number twice' 'e' { param($x) [Evil]::Join($x.T(0x00080050, 'SH', ''), $x.T(0x00080050, 'SH', 'ACC55501')) }
Case 513 'vet twice' 'i' { param($x) [Evil]::Join($x.T(0x00080090, 'PN', ''), $x.T(0x00080090, 'PN', 'Vetfield^Ann')) }
Case 514 'study ID twice' 'e' { param($x) [Evil]::Join($x.T(0x00200010, 'SH', ' '), $x.T(0x00200010, 'SH', 'Hiddenname')) }
Case 515 'accession number of type OB' 'e' { param($x) $x.El(0x00080050, 'OB', $A.GetBytes('ACC55501'), $false) }
Case 516 'vet of type OB' 'e' { param($x) $x.El(0x00080090, 'OB', $A.GetBytes('Vetfield^Ann'), $false) }
Case 517 'birth date of type UN and OB' 'e' { param($x) [Evil]::Join($x.T(0x00100030, 'UN', '20110423'), $x.El(0x00100030, 'OB', $A.GetBytes('20110423'), $false)) }
Case 518 'study ID of type OW' 'e' { param($x) $x.El(0x00200010, 'OW', $A.GetBytes('Hiddenname'), $false) }
Case 519 'vet as a sequence' 'e' { param($x) $x.Sq(0x00080090, $x.T(0x00080104, 'LO', 'Vetfield')) }
Case 520 'name twice' 'e' { param($x) [Evil]::Join($x.T(0x00100010, 'PN', ''), $x.T(0x00100010, 'PN', 'Snowball^Testson'), $x.T(0x00100020, 'LO', ''), $x.T(0x00100020, 'LO', 'PID-778812')) }
Case 523 'ID twice, once as a sequence' 'e' { param($x) [Evil]::Join((& $who $x), $x.T(0x00100020, 'LO', 'PID-778812'), $x.Sq(0x00100020, $x.T(0x00080104, 'LO', 'PID-778812'))) }
Case 524 'an unknown tag twice, once as a sequence' 'e' { param($x) [Evil]::Join((& $who $x), $x.T(0x00541234, 'LO', 'Hiddenname'), $x.Sq(0x00541234, $x.T(0x00080104, 'LO', 'for Snowball'))) }
# ---- 3. 0009,1001 when private tags are kept
Case 521 'a name in 0009,1001' 'e' { param($x) [Evil]::Join($x.T(0x00090010, 'LO', 'MAKER 1'), $x.T(0x00091001, 'PN', 'Hiddenname^Zedsson')) } 'keep'
Case 522 'and the same name in a text' 'e' { param($x) [Evil]::Join($x.T(0x00090010, 'LO', 'MAKER 1'), $x.T(0x00091001, 'PN', 'Hiddenname^Zedsson'), $x.T(0x00181030, 'LO', 'for Zedsson')) } 'keep'
# ---- 4. very many names
Case 531 '450 names' 'e' { param($x) [Evil]::Join($x.T(0x00081070, 'PN', "$(Many 450 3)\Hiddenname"), $x.T(0x00181030, 'LO', 'for Hiddenname')) }
Case 532 'names that are longer than 4096 signs together' 'e' { param($x) [Evil]::Join($x.T(0x00081070, 'PN', "Hiddenname\$(Many 1000 4)"), $x.T(0x00181030, 'LO', 'for Hiddenname')) }
# ---- the same kind of hole beside them
Case 541 'a name in a tag of type UI' 'e' { param($x) [Evil]::Join((& $who $x), $x.T(0x00189998, 'UI', 'Snowball')) }
Case 542 'who anonymised it before, in an item' 'e' { param($x) [Evil]::Join($x.T(0x00081070, 'PN', 'Vetfield^Ann'), $x.Sq(0x00540016, $x.T(0x00120063, 'LO', 'by Vetfield'))) }
Case 543 'groups below 0008' 'e' { param($x) [Evil]::Join($x.T(0x00050010, 'LO', 'Hiddenname'), (& $who $x)) }
Case 544 'the length of a group with a text in it' 'e' { param($x) [Evil]::Join((& $who $x), $x.T(0x00180000, 'LO', 'Snowball')) }
Case 545 'a long address' 'e' { param($x) $t = 'Hiddenname Road ' + ('1 long street ' * 20); [Evil]::Join($x.T(0x00080081, 'ST', $t), $x.T(0x00181030, 'UT', "Sent to $t")) }
Case 546 'a type that does not exist' 'e' { param($x) $x.T(0x00189999, 'XX', 'Hiddenname is here') }
Case 547 'a large private value' 'e' { param($x) $v = New-Object byte[] 1300000; $A.GetBytes('Snowball').CopyTo($v, 1200000); [Evil]::Join($x.T(0x00090010, 'LO', 'MAKER 1'), $x.El(0x00091002, 'OB', $v, $false), (& $who $x)) } 'keep'
Case 548 'a long private text in capitals' 'e' { param($x) [Evil]::Join($x.T(0x00090010, 'LO', 'MAKER 1'), $x.El(0x00091002, 'UN', $A.GetBytes(('line of text ' * 400) + 'SNOWBALL '), $false), (& $who $x)) } 'keep'
$cases['551'] = @('a file header without its first 132 bytes', 'all'); Bare 'all' 551 'e' $who -NoTop
$m = New-Object Evil('e', $false); $cases['552'] = @('a number in the file header that does not exist', 'all'); Bare 'all' 552 'e' $who -meta $m.T(0x00020005, 'LO', 'Vetfield')

$copies = @{}; foreach ($d in 'all', 'keep') { $c = Open $d; Is "$d`: files" "$($c.Images) $(($c.Files | Where-Object { -not $_.Ok } | ForEach-Object { $_.Name + $_.Why }) -join ',')" "$(@($cases.Values | Where-Object { $_[1] -eq $d }).Count) "; $fix = [Dm.Fixes]::Add($null, $noRules, $null, $null, '', $(if ($d -eq 'all') { $all } else { $keep })); $j = Save $fix; Is "$d`: none is held" "$($j.Failed) $($said -join ' ')" '0 '; foreach ($f in $c.Files) { if ($f.Ok -and -not $f.Need) { $copies[$f.Name.Replace('.dcm', '')] = $st.PathOf($f, $c.Root) } } }
foreach ($s in $cases.Keys) { Is "$s $($cases[$s][0])" $(if ($copies[$s]) { Hits $copies[$s] } else { 'no copy' }) '' }
# what may stay is still there
[void]$h.Load($copies['501']); Is 'the kept tags are in the copy' "$($h.Kind) $($h.Str([uint32]0x00280004)) $($h.Str([uint32]0x00080060))" 'Ok MONOCHROME2 CR'; [void]$h.Load($copies['523']); Is 'the patient has a code' ($h.Str([uint32]0x00100020) -like 'ANON-*') True; [void]$h.Load($copies['551']); Is 'without the first 132 bytes it can still be read' "$($h.Kind) $($h.HasMeta) $($h.Ts)" 'Ok False 1.2.840.10008.1.2.1'
Bare 'plain' 561 'i' { param($x) [Evil]::Join((& $who $x), $x.T(0x00180015, 'CS', 'HEAD'), $x.T(0x00181040, 'LO', 'Into the vein'), $x.T(0x00281055, 'LO', 'Lung'), $x.T(0x00180000, 'UL', '1234')) }
# more names than are looked for, and a value that is too large to look through: held, not sent
Bare 'plain' 562 'i' { param($x) [Evil]::Join($x.T(0x00081070, 'PN', (Many 5100 4)), $x.T(0x00181030, 'LO', 'for Vet5000')) }; $c = Open 'plain'; $fix = [Dm.Fixes]::Add($null, $noRules, $null, $null, '', $all); $j = Save $fix; Is 'more than 5,000 names' "$($j.Failed) $((Of 562).Need) $(@($said | Where-Object { $_ -like '*562.dcm*too many names*' }).Count)" '1 True 1'
[void]$h.Load($st.PathOf((Of 561), $c.Root)); $a1 = $A.GetString($h.B, 0, $h.N); Is 'harmless texts without types stay' "$($a1.Contains('HEAD')) $($a1.Contains('Into the vein')) $($a1.Contains('Lung'))" 'True True True'

# ---- copies that 0.10.0 made. Their mark has no number for the rules, and everything is held until they are made again
Img 'old' 601 'e' $false; Img 'old' 602 'i' $false; $c = Open 'old'; $fix = [Dm.Fixes]::Add($null, $noRules, $null, $null, '', $all); $o = [Dm.Fixes]::Add($fix, $noRules, $null, ''); foreach ($r in $o.Rules) { if ($r.Tag -eq 0x00120063) { $r.Value = 'Names and IDs replaced. UIDs, dates and text in the image kept\0123456789A' } }
$mark = 'Names and IDs replaced. UIDs, dates and text in the image kept\0123456789A'; [void](Save $o "copies$nr" $null $mark); $before = [IO.File]::ReadAllBytes($st.PathOf((Of 601), $c.Root)); [void]$h.Load($st.PathOf((Of 601), $c.Root)); Is 'an old copy' $h.Str([uint32]0x00120063) $mark
[void](New-Item -ItemType Directory "$Work\w" -Force); [IO.File]::WriteAllText("$Work\w\DICOM folders.txt", ''); $own = [Dm.Places]::Find("$Work\w", $c.Root); $o.Save([Dm.Places]::Rules("$Work\w", $own)); [IO.File]::WriteAllText("$Work\home$nr\anonymise.txt", "1`r`ncopies`t$mark`r`nend`r`n"); $st.Dispose(); $script:st = $null
function Start-Again { if ($script:st) { $script:st.Dispose(); $script:st = $null }; $lj = New-Object Dm.LoadJob("$Work\home$nr", 'x', $none); $lj.Work = "$Work\w"; $lj.Dicom = $c.Root; [void](Run $lj); $script:st = $lj.St; $script:cat = $lj.Cat; $lj }
$lj = Start-Again; $c = $cat; Is 'opened by this version: held' "$($st.Hiding) $($st.NeedCount) $($lj.Active.Old) '$($lj.Active.Mark)'" "1 2 True ''"; $s = Send; Is 'and nothing is sent' "$($s.Done) $($s.Held) $((Sent).Count)" '0 2 0'
Remove-Item -LiteralPath "$Work\home$nr\anonymise.txt"; $lj = Start-Again; $c = $cat; Is 'also when only the corrections are left' "$($st.Hiding) $((Send).Done)" '1 0'
$new = [Dm.Fixes]::Add($lj.Active, $noRules, $null, $null, '', $all); $j = Save $new; $s = Send; Is 'made again: they are sent' "$($j.Changed) $($new.Old) $($st.Hiding) $($s.Done) $($s.Held) $(Hits ([IO.Directory]::GetFiles($to)))" '2 False 2 2 0 '; $n1 = $h.Load($st.PathOf((Of 601), $c.Root)); $id = $h.Str([uint32]0x00100020); [IO.File]::WriteAllBytes("$Work\x.dcm", $before); [void]$h.Load("$Work\x.dcm"); Is 'the patient keeps the code' $id $h.Str([uint32]0x00100020)
$lj = Start-Again; Is 'and after a restart' "$($st.Hiding) $($st.NeedCount)" '2 0'
# "Forget the saved corrections" (here or in 0.10.0) leaves the copies and nothing that says that they are old. The sender reads it in each copy
$rf = [Dm.Places]::Rules("$Work\w", $own); [void](Save $o "copies$nr" $null $mark); $o.Save($rf); $forget = { Remove-Item -LiteralPath $rf; $st.Hide(0, ''); $st.Cover($cat.Files); $script:lj = Start-Again; $script:c = $cat }; & $forget; Is 'forgotten' "$($st.Hiding) $($st.NeedCount) $($st.EditedCount)" '0 0 2'
$s = Send; Is 'forgotten: old copies are not sent' "$($s.Done) $($s.Held) $((Sent).Count) $($st.NeedCount) $($st.WhyNeed((Of 601)))" '0 2 0 2 The anonymised copy was made by an older version, which could leave a name in it'
$as = Run (New-Object Dm.AsTheyAre($c, $st)); $s = Send; Is 'Send them as they are does not open it' "$($as.Done) $($s.Done) $($s.Held)" '0 0 2'; $lj = Start-Again; $c = $cat; Is 'nor a restart' "$((Send).Done) $($st.NeedCount)" '0 2'
$new = [Dm.Fixes]::Add($null, $noRules, $null, $null, '', $all); $j = Save $new; $s = Send; Is 'made again: sent' "$($j.Changed) $($st.NeedCount) $($s.Done) $(Hits ([IO.Directory]::GetFiles($to)))" '2 0 2 '; $new.Save($rf); & $forget; $st.Unsent((Of 601)); $s = Send; Is 'copies of this version are sent as before' "$($s.Done) $($s.Held) $(Hits ([IO.Directory]::GetFiles($to)))" '1 0 '
[void](Save $o "copies$nr" $null $mark); $st.Hide(0, ''); $st.Cover($c.Files); [void](Send); Is 'held again' $st.NeedCount 2; [void](Run (New-Object Dm.UncopyJob($c, $st, $rf))); $s = Send; Is 'Remove the copies: the originals are sent' "$($st.NeedCount) $($s.Done) $($s.Held)" '0 2 0'
$pacs.Down(); $st.Dispose(); Write-Host "$script:ok passed, $script:bad failed" -ForegroundColor $(if ($script:bad) { 'Red' } else { 'Green' }); if ($script:bad) { exit 1 }; exit 0
