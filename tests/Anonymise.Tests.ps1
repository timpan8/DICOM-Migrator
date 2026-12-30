# Anonymising against files that try to hide a name, and that nothing is sent with its original values while Anonymise is on. All names are invented. Works in Windows PowerShell 5.1 and PowerShell 7.
param([string]$Work = (Join-Path $env:TEMP 'dm-anonymise-test'), [int]$Port = 22810)
. "$PSScriptRoot\Own.ps1" -OwnEmpty
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\Load.ps1"
# Builds data sets tag by tag, also wrong ones. Mode: e = explicit, i = implicit, b = big endian. Loose: sequences and items without a length
Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.IO; using System.IO.Compression; using System.Text;
public class Evil
{
    readonly bool ex, big, loose; public Evil(string mode, bool loose) { ex = mode != "i"; big = mode == "b"; this.loose = loose; }
    static readonly Encoding L = Encoding.GetEncoding(28591);
    void W2(Stream s, int v) { if (big) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); } else { s.WriteByte((byte)v); s.WriteByte((byte)(v >> 8)); } }
    void W4(Stream s, uint v) { if (big) { W2(s, (int)(v >> 16)); W2(s, (int)(v & 0xFFFF)); } else { W2(s, (int)(v & 0xFFFF)); W2(s, (int)(v >> 16)); } }
    public byte[] El(uint tag, string vr, byte[] v, bool open)
    {
        MemoryStream s = new MemoryStream(); W2(s, (int)(tag >> 16)); W2(s, (int)(tag & 0xFFFF)); uint n = open ? 0xFFFFFFFF : (uint)v.Length; if (!ex) W4(s, n); else { s.WriteByte((byte)vr[0]); s.WriteByte((byte)vr[1]); if ("OB OW SQ UN UT UC UR OF".IndexOf(vr) >= 0) { W2(s, 0); W4(s, n); } else W2(s, (int)n); } s.Write(v, 0, v.Length); return s.ToArray();
    }
    static byte[] Even(byte[] b, byte pad) { if ((b.Length & 1) == 1) { Array.Resize(ref b, b.Length + 1); b[b.Length - 1] = pad; } return b; }
    public byte[] T(uint tag, string vr, string v) { return El(tag, vr, Even(L.GetBytes(v), (byte)(vr == "UI" ? 0 : 32)), false); }
    public byte[] E(uint tag, string vr, string v, string cs) { return El(tag, vr, Even(Encoding.GetEncoding(cs).GetBytes(v), 32), false); }
    public byte[] U(uint tag, int v) { MemoryStream s = new MemoryStream(); W2(s, v); return El(tag, "US", s.ToArray(), false); }
    public static byte[] Join(params byte[][] l) { MemoryStream s = new MemoryStream(); foreach (byte[] b in l) s.Write(b, 0, b.Length); return s.ToArray(); }
    void Mark(Stream s, int e, uint n) { W2(s, 0xFFFE); W2(s, e); W4(s, n); }
    // The items of a sequence. Each part is one item
    public byte[] Items(params byte[][] l) { MemoryStream s = new MemoryStream(); foreach (byte[] b in l) { Mark(s, 0xE000, loose ? 0xFFFFFFFF : (uint)b.Length); s.Write(b, 0, b.Length); if (loose) Mark(s, 0xE00D, 0); } if (loose) Mark(s, 0xE0DD, 0); return s.ToArray(); }
    public byte[] Sq(uint tag, params byte[][] l) { return El(tag, "SQ", Items(l), loose); }
    // A sequence that a program wrote as unknown: what is in it is implicit
    public byte[] Un(uint tag, params byte[][] l) { return El(tag, "UN", new Evil("i", loose).Items(l), loose); }
    public static byte[] File(string mode, string sop, byte[] body, string preamble, string source)
    {
        string ts = mode == "i" ? "1.2.840.10008.1.2" : mode == "b" ? "1.2.840.10008.1.2.2" : mode == "z" ? "1.2.840.10008.1.2.1.99" : "1.2.840.10008.1.2.1"; Evil m = new Evil("e", false); List<byte[]> l = new List<byte[]>(); l.Add(m.T(0x00020002, "UI", "1.2.840.10008.5.1.4.1.1.1.1")); l.Add(m.T(0x00020003, "UI", sop)); l.Add(m.T(0x00020010, "UI", ts)); if (source.Length > 0) l.Add(m.T(0x00020016, "AE", source)); byte[] b = Join(l.ToArray());
        if (mode == "z") { MemoryStream o = new MemoryStream(); using (DeflateStream d = new DeflateStream(o, CompressionMode.Compress, true)) d.Write(body, 0, body.Length); body = Even(o.ToArray(), 0); } byte[] p = new byte[128]; L.GetBytes(preamble).CopyTo(p, 0); return Join(p, L.GetBytes("DICM"), m.El(0x00020000, "UL", BitConverter.GetBytes((uint)b.Length), false), b, body);
    }
    public static int Find(byte[] b, byte[] w) { for (int i = 0; i + w.Length <= b.Length; i++) { int k = 0; while (k < w.Length && (b[i + k] == w[k] || b[i + k] >= 65 && b[i + k] < 128 && (b[i + k] ^ 32) == w[k] && w[k] < 128)) k++; if (k == w.Length) return i; } return -1; }
}
'@
$script:ok = 0; $script:bad = 0; $h = New-Object Dm.Head
function Is($name, $got, $want) { if ("$got" -ceq "$want") { $script:ok++ } else { $script:bad++; Write-Host "FAIL $name`: got '$got', want '$want'" -ForegroundColor Red } }
function Run($j, $sec = 120) { [void]$j.Start(); if (-not $j.Join($sec * 1000)) { $j.Stop = $true; throw "$($j.Title) did not finish: $($j.Done) of $($j.Total)" }; if ($j.Error) { throw $j.Error }; $j }
function Put($p, [byte[]]$b) { [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($p)); [IO.File]::WriteAllBytes($p, $b) }
if (Test-Path -LiteralPath $Work) { Remove-Item -LiteralPath $Work -Recurse -Force }; [void](New-Item -ItemType Directory $Work)
$none = New-Object 'Collections.Generic.Dictionary[string,string]'; $pacs = New-Object Dm.TestPacs $Port; $noRules = New-Object 'Collections.Generic.List[Dm.Rule]'
function Target { $t = New-Object Dm.Target; $t.Calling = 'M'; $t.Timeout = 5; $t.RetrySeconds = 1; $t.EndMinutes = 0.05; $t.Nodes.Add([Dm.Node]::Make('127.0.0.1', $Port, 50, 0, 0, 0)); $t }
$script:nr = 0; $script:st = $null
function Open($dir, $keep) { if ($script:st) { $script:st.Dispose() }; if (-not $keep) { $script:nr++ }; $d = "$Work\home$script:nr"; [void][IO.Directory]::CreateDirectory($d); $script:st = New-Object Dm.State($d, 'x'); $s = New-Object Dm.Scanner("$Work\$dir", $d, $false, $null); $s.St = $script:st; $script:cat = (Run $s).Result; $script:cat }
function Of($sop) { $cat.Files | Where-Object { $_.Name -eq "$sop.dcm" } }
function Save($fix, $to = "copies$script:nr", $rules = $null, $hide = $null) { $p = [Dm.Prep]::Edit($cat, $(if ($rules) { $rules } else { $fix.Rules }), $none, $cat.Root, "$Work\$to", $false, $false, $st, $false, $true); $p.Hide = if ($null -ne $hide) { $hide } else { $fix.Mark }; [void](Run $p); $script:said = @(); $j = Run $p.Next; $x = ''; while ($j.Log.TryDequeue([ref]$x)) { $script:said += $x }; $j }
function Send($files = $cat.Files) { $pacs.Reset(); $script:to = "$Work\sent$script:nr-$($pacs.Assocs)-$([Guid]::NewGuid().ToString('N').Substring(0, 6))"; [void](New-Item -ItemType Directory $to); $pacs.SaveTo = $to; $s = Run (New-Object Dm.Sender((Target), $files, $none, 'K', $cat.Root, $st)); Start-Sleep -Milliseconds 100; $s }
function Sent { @([IO.Directory]::GetFiles($to) | ForEach-Object { [IO.Path]::GetFileName($_) }) }

# ---- what may never be found again, in every alphabet that is used below
$cyr = -join [char[]](0x421, 0x43D, 0x435, 0x436, 0x43A, 0x430); $swe = "Sn$([char]0xF6)bollen"; $jp = -join [char[]](0x96EA, 0x7389)
$words = 'Snowball', 'Testson', 'PID-778812', 'Ownerling', 'Vetfield', 'Hiddenname', 'Zedsson', 'Otherid9', 'Clinicville', 'ACC55501', 'Secretnote', '20110423', $swe, $cyr, $jp, 'Preamblename'
$find = foreach ($w in $words) { foreach ($e in 'utf-8', 'iso-8859-1', 'iso-8859-5', 'iso-2022-jp', 'utf-16', 'utf-16BE') { $x = [Text.Encoding]::GetEncoding($e); $b = $x.GetBytes($w); if ($x.GetString($b) -ceq $w) { , @($w, $e, $b) } } }
function Hits($files, $except = @()) { $o = @(); foreach ($f in $files) { $b = [IO.File]::ReadAllBytes($f); foreach ($x in $find) { if ($except -notcontains $x[0] -and [Evil]::Find($b, $x[2]) -ge 0) { $o += "$([IO.Path]::GetFileName($f)):$($x[0]) $($x[1])" } } }; ($o | Select-Object -Unique) -join '|' }

# Everything that names somebody, for one level of a file
function Person($x) { , [Evil]::Join($x.T(0x00080050, 'SH', 'ACC55501'), $x.T(0x00080080, 'LO', 'Clinicville Vets'), $x.T(0x00080090, 'PN', 'Vetfield^Ann'), $x.T(0x00081070, 'PN', 'Vetfield^Ann'), $x.T(0x00100010, 'PN', 'Snowball^Testson'), $x.T(0x00100020, 'LO', 'PID-778812'), $x.T(0x00100030, 'DA', '20110423'), $x.T(0x00101000, 'LO', 'Otherid9'), $x.T(0x00102297, 'PN', 'Ownerling^Kim'), $x.T(0x00104000, 'LT', 'Secretnote'), $x.T(0x00189998, 'PN', 'Hiddenname^Zedsson'), $x.T(0x00189999, 'LO', 'Hiddenname is here'), $x.T(0x00204000, 'LT', 'Secretnote')) }
function Deep($x, [int]$n, [byte[]]$in) { if ($n -eq 0) { return , $in }; , $x.Sq(0x00540016, [Evil]::Join($x.T(0x00180031, 'LO', 'Tracer A'), (Deep $x ($n - 1) $in), $x.T(0x00181074, 'DS', '12.5')), $x.T(0x00080104, 'LO', 'Second item')) }
# One image. more: extra tags after 0010, in order of the tags
function Img($dir, $sop, $mode, [bool]$loose, [scriptblock]$more = { , [byte[]]@() }, $cs = 'ISO_IR 100', $name = 'Snowball^Testson', $after = [byte[]]@(), $sopClass = '1.2.840.10008.5.1.4.1.1.1.1', $head = { , [byte[]]@() })
{
    $m = if ($mode -eq 'z') { 'e' } else { $mode }; $x = New-Object Evil($m, $loose); $px = New-Object byte[] 512; for ($i = 0; $i -lt 512; $i++) { $px[$i] = $i % 200 }
    $b = [Evil]::Join($(if ($cs) { $x.T(0x00080005, 'CS', $cs) } else { , [byte[]]@() }), $x.T(0x00080016, 'UI', $sopClass), $x.T(0x00080018, 'UI', "1.2.9.$sop"), $x.T(0x00080020, 'DA', '20240102'), $x.T(0x00080050, 'SH', 'ACC55501'), $x.T(0x00080060, 'CS', 'CR'), $x.T(0x00080080, 'LO', 'Clinicville Vets'), $x.T(0x00080090, 'PN', 'Vetfield^Ann'), (& $head $x),
        $x.T(0x00100010, 'PN', $name), $x.T(0x00100020, 'LO', 'PID-778812'), $x.T(0x00100030, 'DA', '20110423'), $x.T(0x00102297, 'PN', 'Ownerling^Kim'), $x.T(0x0020000D, 'UI', "1.2.8.$sop"), $x.T(0x0020000E, 'UI', "1.2.8.$sop.1"), $x.U(0x00280002, 1), $x.T(0x00280004, 'CS', 'MONOCHROME2'), $x.U(0x00280010, 16), $x.U(0x00280011, 16), $x.U(0x00280100, 16), $x.U(0x00280101, 16), $x.U(0x00280102, 15), $x.U(0x00280103, 0), (& $more $x), $x.El(0x7FE00010, 'OW', $px, $false), $after)
    Put "$Work\$dir\$sop.dcm" ([Evil]::File($mode, "1.2.9.$sop", $b, 'Preamblename', 'VETFIELD'))
}
$no = { param($x) , [byte[]]@() }
# 1. four levels down, with and without lengths, in every way to store a file. 2. unknown tags at the top. 3. a sequence of unknown type with implicit content
$i = 100; foreach ($m in 'e', 'i', 'b', 'z') { foreach ($l in $false, $true) { $i++; Img 'evil' $i $m $l { param($x) Deep $x 4 (Person $x) } } }
Img 'evil' 111 'e' $false $no 'ISO_IR 100' 'Snowball^Testson' ([byte[]]@()) '1.2.840.10008.5.1.4.1.1.1.1' { param($x) [Evil]::Join($x.T(0x00089998, 'LO', 'Hiddenname'), $x.T(0x00089999, 'PN', 'Hiddenname^Zedsson')) }
Img 'evil' 112 'i' $false $no 'ISO_IR 100' 'Snowball^Testson' ([byte[]]@()) '1.2.840.10008.5.1.4.1.1.1.1' { param($x) [Evil]::Join($x.T(0x00089998, 'LO', 'Hiddenname'), $x.T(0x00089999, 'PN', 'Hiddenname^Zedsson')) }
Img 'evil' 113 'e' $false { param($x) $y = New-Object Evil('i', $false); $x.Un(0x00541234, (Person $y)) }; Img 'evil' 114 'e' $true { param($x) $y = New-Object Evil('i', $true); $x.Un(0x00541234, (Deep $y 4 (Person $y))) }
Img 'evil' 115 'e' $false $no 'ISO_IR 100' 'Snowball^Testson' ([byte[]]@()) '1.2.840.10008.5.1.4.1.1.1.1' { param($x) $x.El(0x00089997, 'UN', [Text.Encoding]::ASCII.GetBytes('Hiddenname'), $false) }
# 4. other alphabets: a new one in the item, one that is not named, and one with codes between the letters
Img 'evil' 121 'e' $false { param($x) $x.Sq(0x00540016, [Evil]::Join($x.T(0x00080005, 'CS', 'ISO_IR 192'), $x.E(0x00100010, 'PN', "$swe^$cyr", 'utf-8'), $x.E(0x00189998, 'PN', $cyr, 'utf-8')), [Evil]::Join($x.T(0x00080005, 'CS', 'ISO_IR 144'), $x.E(0x00189999, 'LO', $cyr, 'iso-8859-5'), $x.E(0x00200010, 'SH', $cyr, 'iso-8859-5'))) } 'ISO_IR 100' "$swe^Testson"
Img 'evil' 122 'i' $true { param($x) $x.Sq(0x00540016, [Evil]::Join($x.E(0x00189999, 'LO', $cyr, 'iso-8859-5'), $x.E(0x00189998, 'PN', $swe, 'utf-8'))) } ''
Img 'evil' 123 'e' $false { param($x) $x.Sq(0x00540016, [Evil]::Join($x.E(0x00100010, 'PN', "Yuki=$jp", 'iso-2022-jp'), $x.E(0x00189999, 'LO', $jp, 'iso-2022-jp'))) } '\ISO 2022 IR 87'
# 5. known harmless tags that have the name in them, and codes and numbers of the wrong kind
Img 'evil' 131 'e' $false { param($x) [Evil]::Join($x.T(0x00541105, 'LO', 'For Snowball'), $x.Sq(0x00540016, [Evil]::Join($x.T(0x00080104, 'LO', 'Tracer for Testson, Snowball'), $x.T(0x00181074, 'DS', 'PID-778812'), $x.T(0x00189997, 'CS', 'SNOWBALL'), $x.El(0x00189996, 'OB', [Text.Encoding]::ASCII.GetBytes('xxSnowball'), $false)))) } 'ISO_IR 100' 'Snowball^Testson' ([byte[]]@()) '1.2.840.10008.5.1.4.1.1.1.1' { param($x) $x.T(0x00081090, 'LO', 'CR of Clinicville Vets') }
# 6. a sequence that cannot be read: not needed, needed. 7. tags after the image, padding after the image
$broken = { param($x, $t) $x.El($t, 'SQ', ([Evil]::Join($x.Items($x.T(0x00100010, 'PN', 'Hiddenname')), [byte[]](1, 2, 3, 4, 5, 6))), $false) }
Img 'evil' 141 'e' $false $no 'ISO_IR 100' 'Snowball^Testson' ([byte[]]@()) '1.2.840.10008.5.1.4.1.1.1.1' { param($x) & $broken $x 0x00082218 }
Img 'evil' 142 'e' $false { param($x) & $broken $x 0x52009230 }; $x = New-Object Evil('e', $false); Img 'evil' 143 'e' $false $no 'ISO_IR 100' 'Snowball^Testson' $x.Sq([uint32]4294639610, (Person $x)); Img 'evil' 144 'e' $false $no 'ISO_IR 100' 'Snowball^Testson' $x.El([uint32]4294770684, 'OB', (New-Object byte[] 50), $false); Img 'evil' 145 'e' $false { param($x) & $broken $x 0x00281234 }
Img 'evil' 146 'e' $false { param($x) [Evil]::Join($x.T(0x00289110, 'LO', 'x'), $x.Sq(0x52009229, [Evil]::Join($x.Sq(0x00289110, $x.T(0x00280030, 'DS', '0.5\0.5')), $x.Sq(0x00081140, (Person $x)), $x.Sq(0x00209116, [Evil]::Join((Person $x), $x.T(0x00200037, 'DS', '1\0\0\0\1\0')))))) }

$all = [string[]]('name', 'owner', 'id', 'birth', 'vet', 'acc', 'note', 'private', 'clinic'); $c = Open 'evil'; $n = $c.Files.Count; Is 'all files are read' "$($c.Images) $(($c.Files | Where-Object { -not $_.Ok } | ForEach-Object { $_.Name + $_.Why }) -join ',')" "$n "
Is 'the search finds them in the originals' (($words | Where-Object { $w = $_; $hit = $false; foreach ($f in $c.Files) { $b = [IO.File]::ReadAllBytes($f.Path); foreach ($x in $find) { if ($x[0] -ceq $w -and [Evil]::Find($b, $x[2]) -ge 0) { $hit = $true } } }; -not $hit }) -join ',') ''
$fix = [Dm.Fixes]::Add($null, $noRules, $null, $null, '', $all); $j = Save $fix; foreach ($l in $said) { if ($l -notmatch '14[235]\.dcm') { Write-Host $l } }
Is 'only what cannot be cleaned is held' "$($j.Failed) $((142, 143, 145 | ForEach-Object { (Of $_).Need }) -join ' ') $($st.NeedCount)" '3 True True True 3'
Is 'and says why' "$(@($said | Where-Object { $_ -like '*142.dcm*5200,9230 cannot be read, and the image needs it*' }).Count) $(@($said | Where-Object { $_ -like '*143.dcm*more tags after the image*' }).Count)" '1 1'
$s = Send; Is 'the others are sent' "$($s.Done) $($s.Failed) $($s.Held) $((Sent).Count)" "$($n - 3) 0 3 $($n - 3)"; Is 'NOTHING IS LEFT in what was sent' (Hits ([IO.Directory]::GetFiles($to))) ''; Is 'nor in the copies' (Hits ([IO.Directory]::GetFiles("$Work\copies$nr", '*.dcm', 'AllDirectories') | Where-Object { $_ })) ''
# what is harmless is still there, at the right depth, and the image can be read
foreach ($s1 in 101..108) { $p = $st.PathOf((Of $s1), $c.Root); [void]$h.Load($p); $a = [Text.Encoding]::ASCII.GetString($h.B, 0, $h.N); $q = 0; $k = 0; while (($q = $a.IndexOf('Tracer A', $q)) -ge 0) { $k++; $q++ }; Is "kept in $s1" "$($h.Kind) $k $($a.Contains('Second item')) $($a.Contains('12.5')) $($h.PixelLen) $($h.Str([uint32]0x00120063) -ceq $fix.Mark)" 'Ok 4 True True 512 True' }
[void]$h.Load($st.PathOf((Of 146), $c.Root)); $a = [Text.Encoding]::ASCII.GetString($h.B, 0, $h.N); Is 'functional groups keep the geometry' "$($a.Contains('0.5\0.5')) $($a.Contains('1\0\0\0\1\0')) $($h.Find([uint32]0x52009229) -ge 0)" 'True True True'
[void]$h.Load($st.PathOf((Of 141), $c.Root)); Is 'a sequence that cannot be read is gone' $h.Find([uint32]0x00082218) -1; [void]$h.Load($st.PathOf((Of 131), $c.Root)); Is 'a machine name with a clinic in it' $h.Find([uint32]0x00081090) -1
$j = Run (New-Object Dm.TestJob($c, $fix.Rules, $none, "$Work\copies$nr", $false, $st, $true, $null)); Is 'again changes nothing' "$($j.Edit.Changed) $($j.Edit.Already)" "2 $($n - 5)"   # the two deflated ones are always packed again
# the copies as originals of their own: they are clean, so only the mark is new
$other = [Dm.Fixes]::Add($null, $noRules, $null, $null, '', [string[]]('note', 'private')); $all2 = 0; foreach ($f in $c.Files) { if (-not $f.Changed -or $f.Need) { continue }; [void]$h.Load($st.PathOf($f, $c.Root)); $er = ''; $ch = [Dm.Editor]::Plan($h, $fix.Rules, [ref]$er); $all2 += $ch.Count }; Is 'a clean file stays as it is' $all2 0

# ---- private tags that are kept: still no names in them
Img 'priv' 201 'e' $false $no 'ISO_IR 100' 'Snowball^Testson' ([byte[]]@()) '1.2.840.10008.5.1.4.1.1.1.1' { param($x) [Evil]::Join($x.T(0x00090010, 'LO', 'MAKER 1'), $x.Sq(0x00091001, [Evil]::Join($x.T(0x00090010, 'LO', 'MAKER 1'), (Deep $x 4 (Person $x)), $x.T(0x00091002, 'LO', 'Value 7'))), $x.T(0x00091003, 'PN', 'Hiddenname^Zedsson'), $x.T(0x00091004, 'LO', 'Snowball was here'), $x.Un(0x00091005, (Person (New-Object Evil('i', $false)))), $x.T(0x00091006, 'LO', 'Value 8')) }
Img 'priv' 202 'i' $true $no 'ISO_IR 100' 'Snowball^Testson' ([byte[]]@()) '1.2.840.10008.5.1.4.1.1.1.1' { param($x) [Evil]::Join($x.T(0x00090010, 'LO', 'MAKER 1'), $x.Sq(0x00091001, [Evil]::Join($x.T(0x00090010, 'LO', 'MAKER 1'), (Person $x), $x.T(0x00091002, 'LO', 'Value 7'))), $x.T(0x00091004, 'LO', 'Snowball was here'), $x.T(0x00091006, 'LO', 'Value 8')) }
$c = Open 'priv'; $f2 = [Dm.Fixes]::Add($null, $noRules, $null, $null, '', [string[]]($all | Where-Object { $_ -ne 'private' })); $j = Save $f2; Is 'private' "$($j.Failed) $($j.Changed)" '0 2'; $s = Send; Is 'private sent' $s.Done 2; Is 'nothing left in private tags' (Hits ([IO.Directory]::GetFiles($to))) ''
foreach ($s1 in 201, 202) { [void]$h.Load($st.PathOf((Of $s1), $c.Root)); $a = [Text.Encoding]::ASCII.GetString($h.B, 0, $h.N); Is "private kept in $s1" "$($a.Contains('MAKER 1')) $($a.Contains('Value 7')) $($a.Contains('Value 8'))" 'True True True' }

# ---- choices: what is not ticked stays, also deep down
Img 'part' 301 'e' $false { param($x) $x.Sq(0x00540016, [Evil]::Join((Person $x))) }; $c = Open 'part'; $f3 = [Dm.Fixes]::Add($null, $noRules, $null, $null, '', [string[]]('name', 'id')); [void](Save $f3); $s = Send; $p = [IO.Directory]::GetFiles($to); Is 'only name and ID' (($words[0..10] | Where-Object { $w = $_; $b = [IO.File]::ReadAllBytes($p[0]); [Evil]::Find($b, [Text.Encoding]::ASCII.GetBytes($w)) -ge 0 }) -join ',') 'Ownerling,Vetfield,Clinicville,ACC55501,Secretnote'

# ---- nothing is sent with its original values while Anonymise is on
Img 'hold' 401 'e' $false; Img 'hold' 402 'i' $false; Img 'hold' 403 'e' $true { param($x) Deep $x 2 (Person $x) }; $c = Open 'hold'; Is 'off' "$($st.Hiding) $($st.NeedCount)" '0 0'
$st.Hide(1, ''); $s = Send; Is 'ticked, before the lists know it: nothing is sent' "$($s.Done) $($s.Held) $((Sent).Count)" '0 3 0'; $st.Cover($c.Files); Is 'the lists know it' "$($st.NeedCount) $($st.WhyNeed((Of 401)))" "3 $([Dm.State]::HideWhy)"; $s = Send; Is 'ticked: nothing is sent' "$($s.Done) $($s.Held) $((Sent).Count)" '0 3 0'
[void](Run (New-Object Dm.AsTheyAre($c, $st))); $s = Send; Is 'Send them as they are does not open it' "$($s.Done) $($st.NeedCount)" '0 3'
$c = Open 'hold' $true; Is 'the same after a restart' "$($st.Hiding) $($st.NeedCount) $((Send).Done)" '1 3 0'; Img 'hold' 404 'e' $false; $c = Open 'hold' $true; Is 'and for a file of a later scan' "$($st.NeedCount) $((Send).Done)" '4 0'
$tr = New-Object Dm.TrialPick; foreach ($f in $c.Files) { $tr.Files.Add($f) }; foreach ($q in 'Ae', 'Clinic') { [Dm.TrialPick].GetProperty($q).GetSetMethod($true).Invoke($tr, [object[]]@('')) | Out-Null }; $pacs.Reset(); $pacs.SaveTo = "$Work"; $j = Run (New-Object Dm.Trial((Target), $tr, $none, 'K', $c.Root, $st, $none)); Is 'the trial round sends nothing' "$($j.Sent) $($pacs.Got) $($j.Result.Level) $($j.Result.Detail -like '*Anonymise is on*')" '0 0 bad True'
# switched off again: as before
$st.Hide(0, ''); $st.Cover($c.Files); Is 'off again' "$($st.Hiding) $($st.NeedCount) $(Test-Path "$Work\home$nr\anonymise.txt")" '0 0 False'
# copies from before, with another correction, are not enough
$r1 = New-Object 'Collections.Generic.List[Dm.Rule]'; $r1.Add([Dm.Rule]::Make([uint32]0x00081030, 'set', '', 'Thorax')); [void](Save $null "copies$nr" $r1 ''); Is 'corrected, not anonymised' "$($st.EditedCount) $($st.NeedCount) $($st.Hiding)" '4 0 0'; $st.Hide(1, ''); $st.Cover($c.Files); Is 'they wait too' "$($st.NeedCount) $((Send).Done)" '4 0'
$st.Hide(2, $fix.Mark); $st.Cover($c.Files); Is 'the lists only see that there are copies' $st.NeedCount 0; $s = Send; Is 'but the sender reads that they are not anonymised' "$($s.Done) $($s.Held) $((Sent).Count) $($st.NeedCount) $($s.Reasons[0].Text)" "0 4 0 4 $([Dm.State]::BareWhy)"
# saved: they are sent, and a file of a later scan is held until it has a copy
$f4 = [Dm.Fixes]::Add($null, $r1, $null, $null, '', $all); $st.Hide(1, ''); $st.Cover($c.Files); $j = Save $f4; Is 'saved' "$($j.Changed) $($j.Failed) $($st.Hiding) $($st.NeedCount)" '4 0 2 0'; $s = Send; Is 'sent anonymised' "$($s.Done) $($s.Held) $(Hits ([IO.Directory]::GetFiles($to)))" '4 0 '
Img 'hold' 405 'e' $false; Img 'hold' 406 'i' $true { param($x) Deep $x 4 (Person $x) }; $c = Open 'hold' $true; Is 'later files are held' "$($st.Hiding) $($st.NeedCount) $((Of 405).Need)" '2 2 True'; $s = Send; Is 'and not sent' "$($s.Done) $($s.Held) $((Sent).Count)" '0 2 0'
$p = [Dm.Prep]::Finish($c, $st, $f4, $c.Root, "$Work\copies$nr"); [void](Run $p); $j = Run $p.Next; $s = Send; Is 'Finish corrections opens them' "$($j.Changed) $($s.Done) $($s.Held) $(Hits ([IO.Directory]::GetFiles($to)))" '2 2 0 '
# the choices are changed: the old copies are not enough. A copy that is gone never lets the original out
foreach ($f in $c.Files) { $st.Unsent($f) }; $f5 = [Dm.Fixes]::Add($f4, $noRules, $null, $null, '', [string[]]('name', 'id')); Is 'other choices, another mark' ($f5.Mark -cne $f4.Mark) $true; $st.Hide(2, $f5.Mark); Is 'copies with other choices are not sent' "$((Send).Done) $((Sent).Count)" '0 0'
[void](Save $f4); $gone = $st.PathOf((Of 401), $c.Root); Remove-Item -LiteralPath $gone; $s = Send; Is 'a copy is gone' "$($s.Done) $($s.Held) $(Hits ([IO.Directory]::GetFiles($to)))" '5 1 '
# a stop in the middle, a damaged file, and a lost file
$st.Hide(1, ''); $st.Dispose(); $script:st = $null; [IO.File]::WriteAllText("$Work\home$nr\anonymise.txt", 'garbage'); $c = Open 'hold' $true; Is 'a damaged file holds everything' "$($st.Hiding) $($st.NeedCount)" '1 6'; [IO.File]::WriteAllText("$Work\home$nr\anonymise.txt", "1`r`ncopies`t$($f4.Mark)`r`n"); $c = Open 'hold' $true; Is 'half of it too' $st.Hiding 1
$st.Dispose(); $script:st = $null; Remove-Item -LiteralPath "$Work\home$nr\anonymise.txt"; [void](New-Item -ItemType Directory "$Work\w"); [IO.File]::WriteAllText("$Work\w\DICOM folders.txt", ''); $own = [Dm.Places]::Find("$Work\w", $c.Root); $f4.Save([Dm.Places]::Rules("$Work\w", $own)); $lj = New-Object Dm.LoadJob("$Work\home$nr", 'x', $none); $lj.Work = "$Work\w"; $lj.Dicom = $c.Root; [void](Run $lj); $script:st = $lj.St; Is 'the saved corrections put it back' "$($st.Hiding) $(Test-Path "$Work\home$nr\anonymise.txt")" '2 True'
# saved again without anonymising: that is the user's own choice, and it is switched off
$c = Open 'hold' $true; $j = Save $null "copies$nr" $r1 ''; Is 'saved without anonymising' "$($st.Hiding) $($st.NeedCount) $($j.Failed)" '0 0 0'
$pacs.Down(); $st.Dispose(); Write-Host "$script:ok passed, $script:bad failed" -ForegroundColor $(if ($script:bad) { 'Red' } else { 'Green' }); if ($script:bad) { exit 1 }; exit 0
