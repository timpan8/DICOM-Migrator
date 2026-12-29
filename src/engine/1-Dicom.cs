namespace Dm
{
    public struct El { public uint Tag; public ushort Vr; public int Pos, Val, End; public uint Len; }

    public struct Key : IEquatable<Key>
    {
        public ulong A, B;
        public bool Equals(Key o) { return A == o.A && B == o.B; }
        public override bool Equals(object o) { return o is Key && Equals((Key)o); }
        public override int GetHashCode() { return (int)(A ^ (A >> 32)); }
        public override string ToString() { return A.ToString("x16") + B.ToString("x16"); }
        public static Key Parse(string s) { Key k; k.A = ulong.Parse(s.Substring(0, 16), NumberStyles.HexNumber); k.B = ulong.Parse(s.Substring(16, 16), NumberStyles.HexNumber); return k; }
        public static Key New() { Key k; k.A = 14695981039346656037UL; k.B = 0x9E3779B97F4A7C15UL; return k; }
        public void Add(string s)
        {
            ulong x = A, y = B; foreach (char c in s) { x = (x ^ c) * 1099511628211UL; y = (y + c + 1) * 0xD6E8FEB86659FD93UL; y ^= y >> 32; } x = (x ^ 0xFFFFF) * 1099511628211UL; y = (y + 65537) * 0xD6E8FEB86659FD93UL; A = x; B = y ^ (y >> 29);
        }
        public void Add(byte[] b, int off, int n)
        {
            ulong x = A, y = B; int e = off + n; for (int i = off; i < e; i++) { x = (x ^ b[i]) * 1099511628211UL; y = (y + b[i] + 1) * 0xD6E8FEB86659FD93UL; y ^= y >> 32; }
            x = (x ^ 0xFF) * 1099511628211UL; y = (y + 257) * 0xD6E8FEB86659FD93UL; A = x; B = y ^ (y >> 29);
        }
    }

    // What is wrong with a file
    public enum Kind : byte { Ok = 0, NotDicom = 1, CutOff = 2, Damaged = 3, NoAccess = 4, Empty = 5, Zip = 6, Clash = 7, Repaired = 8, Held = 9 }   // Clash: another image has the same ID but other content. Repaired: there is a repaired file, and that one is used. Held: a repaired image that may not be used yet

    // Reads the tags of one file, never the image. One object is reused for many files.
    public sealed class Head
    {
        public byte[] B = new byte[64 * 1024]; public int N; public long FileLen; public El[] E = new El[256]; public int Count;
        public int DataStart; public bool HasMeta, Explicit, Big, Deflated, Unordered, Guessed; public string Ts = ""; public long PixelPos; public uint PixelLen; public Kind Kind; public string Why = "";
        int need; static readonly string[] tsCache = { "1.2.840.10008.1.2", "1.2.840.10008.1.2.1", "1.2.840.10008.1.2.2", "1.2.840.10008.1.2.4.50", "1.2.840.10008.1.2.4.51", "1.2.840.10008.1.2.4.57", "1.2.840.10008.1.2.4.70", "1.2.840.10008.1.2.4.80", "1.2.840.10008.1.2.4.81", "1.2.840.10008.1.2.4.90", "1.2.840.10008.1.2.4.91", "1.2.840.10008.1.2.5" };
        public const int First = 16 * 1024; const int Largest = 512 << 20; public const string Strange = "The tags cannot be understood";
        // Guessed: the format of the image is not known for certain, so the file must not be sent or repaired as it is

        public Kind Load(string path)
        {
            int err; using (SafeFileHandle h = Win.OpenRead(path, out err)) { if (h.IsInvalid) { Why = Win.Text(err); Count = 0; return Kind = Kind.NoAccess; } try { return Load(h); } catch (DmException e) { Why = e.Message; Count = 0; return Kind = Kind.NoAccess; } }
        }
        // Throws DmException when the disk or network fails. A damaged file never throws
        public Kind Load(SafeFileHandle h)
        {
            try { return Whole(h); } catch (DmException) { Count = 0; throw; } catch (Exception) { Count = 0; Why = Strange; return Kind = Kind.Damaged; }
        }
        void Clear() { Count = 0; Why = ""; PixelPos = -1; PixelLen = 0; Deflated = false; Ts = ""; DataStart = 0; HasMeta = false; Unordered = false; Guessed = false; enc = null; need = 0; }
        Kind Whole(SafeFileHandle h)
        {
            if (B == null || B.Length < First || (B.Length > 4 << 20 && N < B.Length >> 2)) B = new byte[64 * 1024]; Clear(); N = 0;   // one file with a very large header does not cost memory for ever
            FileLen = Win.Size(h); if (FileLen < 0) throw new DmException("The size of the file cannot be read");
            if (FileLen == 0) { Why = "The file is empty"; return Kind = Kind.Empty; }
            N = Win.Read(h, B, 0, (int)Math.Min(First, FileLen));
            while (true)
            {
                need = 0; Kind k = Parse(); if (need == 0) return Kind = k;
                if (N >= FileLen) { Why = "The file is cut off"; return Kind = Kind.CutOff; }
                long want = Math.Min(FileLen, Math.Max((long)need + 16384, (long)N * 2)); if (want > Largest) { Why = "The header is too large"; return Kind = Kind.Damaged; }
                if (B.Length < want) Array.Resize(ref B, (int)want); int got = Win.Read(h, B, N, (int)want - N); if (got == 0) { Why = "The file is cut off"; return Kind = Kind.CutOff; } N += got;
            }
        }
        // For a file that is already in memory
        public Kind Load(byte[] all, int n) { B = all; Clear(); N = n; FileLen = n; try { Kind k = Parse(); return Kind = need == 0 ? k : Kind.CutOff; } catch (Exception) { Count = 0; Why = Strange; return Kind = Kind.Damaged; } }

        // For the beginning of an image that is still coming, so its length is not known. Ok = all tags before the pixels are there
        internal Kind LoadPart(byte[] all, int n) { B = all; Clear(); N = n; FileLen = 1L << 50; try { Kind k = Parse(); return Kind = need == 0 && PixelPos > 0 ? k : Kind.CutOff; } catch (Exception) { Count = 0; Why = Strange; return Kind = Kind.Damaged; } }
        Kind Bad(Kind k, string w) { Why = w; return k; }
        static bool Plain(string t) { return t == "1.2.840.10008.1.2" || t == "1.2.840.10008.1.2.1" || t == "1.2.840.10008.1.2.2"; }
        static bool Up(byte c) { return c >= 65 && c <= 90; }
        static bool LongVr(ushort v) { switch (v) { case 0x4F42: case 0x4F44: case 0x4F46: case 0x4F4C: case 0x4F56: case 0x4F57: case 0x5351: case 0x5356: case 0x5543: case 0x554E: case 0x5552: case 0x5554: case 0x5556: return true; } return false; }
        ushort U16(int p) { return Big ? (ushort)(B[p] << 8 | B[p + 1]) : (ushort)(B[p] | B[p + 1] << 8); }
        uint U32(int p) { return Big ? (uint)(B[p] << 24 | B[p + 1] << 16 | B[p + 2] << 8 | B[p + 3]) : (uint)(B[p] | B[p + 1] << 8 | B[p + 2] << 16 | B[p + 3] << 24); }

        // One element header. False = more bytes are needed or it is not valid (bad = true)
        bool Read(int p, bool expl, out El e, out bool bad)
        {
            e = new El(); bad = false; if (p + 8 > N) { need = p + 8; return false; }
            e.Pos = p; e.Tag = (uint)U16(p) << 16 | U16(p + 2);
            if ((e.Tag >> 16) == 0xFFFE) { e.Len = U32(p + 4); e.Val = p + 8; return true; }
            if (expl)
            {
                if (!Up(B[p + 4]) || !Up(B[p + 5])) { bad = true; return false; }
                e.Vr = (ushort)(B[p + 4] << 8 | B[p + 5]);
                if (LongVr(e.Vr)) { if (p + 12 > N) { need = p + 12; return false; } e.Len = U32(p + 8); e.Val = p + 12; } else { e.Len = U16(p + 6); e.Val = p + 8; }
            }
            else { e.Len = U32(p + 4); e.Val = p + 8; }
            return true;
        }
        // Past the end of a sequence with unknown length. -1 = more bytes, -2 = damaged
        int SkipSeq(int p, bool expl, int depth)
        {
            if (depth > 40) return -2;
            while (true)
            {
                El e; bool bad; if (!Read(p, false, out e, out bad)) return bad ? -2 : -1;
                if (e.Tag == 0xFFFEE0DD) return p + 8; if (e.Tag != 0xFFFEE000) return -2;
                if (e.Len != 0xFFFFFFFF) { if (e.Len > FileLen || e.Len > Largest) return -2; p = p + 8 + (int)e.Len; continue; }
                p += 8;
                while (true)
                {
                    if (!Read(p, expl, out e, out bad)) return bad ? -2 : -1; if (e.Tag == 0xFFFEE00D) { p += 8; break; }
                    if (e.Len == 0xFFFFFFFF) { p = SkipSeq(e.Val, expl && e.Vr != 0x554E, depth + 1); if (p < 0) return p; } else { if (e.Len > FileLen || e.Len > Largest) return -2; p = e.Val + (int)e.Len; }
                }
            }
        }
        void Put(ref El e) { if (Count == E.Length) Array.Resize(ref E, Count * 2); E[Count++] = e; }

        Kind Parse()
        {
            Count = 0; Big = false; Unordered = false; Guessed = false; int p = 0; El e; bool bad; Ts = "";
            if (N >= 4 && B[0] == 0x44 && B[1] == 0x49 && B[2] == 0x43 && B[3] == 0x4D) return Bad(Kind.Damaged, "The first part of the file header is missing");
            HasMeta = N >= 132 && B[128] == 0x44 && B[129] == 0x49 && B[130] == 0x43 && B[131] == 0x4D;   // first, because the 128 bytes before it may be anything
            if (!HasMeta && N >= 4 && B[0] == 0x50 && B[1] == 0x4B && B[2] == 3 && B[3] == 4) return Bad(Kind.Zip, "Zip archive");
            if (HasMeta) p = 132;
            else
            {
                if (N < 16) return Bad(Kind.NotDicom, "Not a DICOM file"); uint t = U32(0); int g = B[0] | B[1] << 8;
                if (g != 2 && g != 8) return Bad(Kind.NotDicom, "Not a DICOM file"); bool vr = Up(B[4]) && Up(B[5]);
                if (!vr && (U32(4) > 1024 || (B[2] | B[3] << 8) > 0x0100)) return Bad(Kind.NotDicom, "Not a DICOM file");
                if (vr && !(g == 2 || (B[2] | B[3] << 8) <= 0x0100)) return Bad(Kind.NotDicom, "Not a DICOM file");
            }
            while (true)
            {
                if (p + 8 > N) { if (p >= FileLen) break; need = p + 8; return Kind.CutOff; } if ((B[p] | B[p + 1] << 8) != 2) break;
                if (!Read(p, true, out e, out bad)) { if (!bad) return Kind.CutOff; return Bad(Kind.Damaged, "The file header is damaged"); }
                if (e.Len > 1 << 20) return Bad(Kind.Damaged, "The file header is damaged"); e.End = e.Val + (int)e.Len; if (e.End > N) { need = e.End; return Kind.CutOff; }
                Put(ref e); if (e.Tag == 0x00020010) Ts = TsOf(e.Val, (int)e.Len); p = e.End;
            }
            DataStart = p; string ownTs = Ts; if (p + 6 > N) { if (p >= FileLen) return Bad(Kind.CutOff, "The file has no tags after the header"); need = p + 8; return Kind.CutOff; }
            if (Ts == "1.2.840.10008.1.2.1.99") { if (N < FileLen) { need = (int)Math.Min(FileLen, Largest + 1); return Kind.CutOff; } if (!Inflate(p)) { Count = 0; return Bad(Kind.CutOff, "The file is cut off: the end of its compressed data is missing"); } p = 0; DataStart = 0; Count = 0; Explicit = true; }
            else
            {
                Big = Ts == "1.2.840.10008.1.2.2"; Explicit = Ts != "1.2.840.10008.1.2" && Ts.Length > 0;
                bool looks = Up(B[p + 4]) && Up(B[p + 5]);
                // The header says one thing and the tags another: the PACS would read it wrong. Private formats of manufacturers may be either
                if (looks != Explicit && Ts.StartsWith("1.2.840.10008.1.2", StringComparison.Ordinal) && (looks || FileLen - p >= 16)) { Guessed = true; Explicit = looks; return Bad(Kind.Damaged, "The file header does not match the tags: it says " + (looks ? "implicit" : "explicit") + " format"); }
                if (looks != Explicit) { Explicit = looks; if (Ts.Length == 0) Ts = looks ? "1.2.840.10008.1.2.1" : "1.2.840.10008.1.2"; }
            }
            uint prev = 0;
            while (true)
            {
                if (p >= FileLen) { if (p > FileLen) return Bad(Kind.CutOff, "The file is cut off"); break; }
                if (FileLen - p < 8) { if (N < FileLen) { need = (int)Math.Min(FileLen, Largest + 1); return Kind.CutOff; } bool zero = true; for (int i = p; i < N; i++) if (B[i] != 0) zero = false; if (zero) break; return Bad(Kind.CutOff, "The file is cut off"); }
                if (!Read(p, Explicit, out e, out bad)) { if (!bad) return Kind.CutOff; return Bad(Kind.Damaged, "The tags are damaged after " + Tags.Show(prev)); }
                if (e.Tag == 0 && e.Len == 0) { if (FileLen - p > 4096 && !Deflated) return Bad(Kind.Damaged, "The rest of the file is empty after " + Tags.Show(prev)); break; } if (e.Tag <= prev) { if (e.Tag >> 16 < 8) return Bad(Kind.Damaged, "The tags are damaged after " + Tags.Show(prev)); Unordered = true; } prev = e.Tag;
                if (e.Tag == 0x7FE00010 || e.Tag == 0x7FE00008 || e.Tag == 0x7FE00009)
                {
                    PixelPos = e.Val; PixelLen = e.Len; e.End = e.Val; Put(ref e); if (e.Len == 0xFFFFFFFF && (ownTs.Length == 0 || Plain(ownTs))) { Guessed = true; return Bad(Kind.Damaged, ownTs.Length == 0 ? "The image is compressed, but the file does not say how (no transfer syntax)" : "The image is compressed, but the file header says that it is not"); }
                    if (e.Len != 0xFFFFFFFF && (long)e.Val + e.Len > FileLen + 1) return Bad(Kind.CutOff, "The image is cut off: " + ((long)e.Val + e.Len - FileLen).ToString("N0", CultureInfo.InvariantCulture) + " bytes are missing");
                    if (e.Len == 0xFFFFFFFF && FileLen - e.Val < 16) return Bad(Kind.CutOff, "The image is cut off"); break;
                }
                if (e.Len == 0xFFFFFFFF)
                {
                    if (Explicit && e.Vr != 0x5351 && e.Vr != 0x554E) return Bad(Kind.Damaged, "The tags are damaged at " + Tags.Show(e.Tag));
                    int q = SkipSeq(e.Val, Explicit && e.Vr != 0x554E, 0); if (q == -1) return Kind.CutOff; if (q == -2) return Bad(Kind.Damaged, "The tags are damaged at " + Tags.Show(e.Tag)); e.End = q;
                }
                else { if ((long)e.Val + e.Len > Largest && (long)e.Val + e.Len <= FileLen) return Bad(Kind.Damaged, "The header is too large"); if ((long)e.Val + e.Len > FileLen) return Bad(Kind.CutOff, "The file is cut off at " + Tags.Show(e.Tag)); e.End = e.Val + (int)e.Len; }
                if (e.End > N) { need = e.End; return Kind.CutOff; }
                Put(ref e); p = e.End;
            }
            return Count == 0 ? Bad(Kind.Damaged, "The file has no tags") : Kind.Ok;
        }
        // After Load: is the end of a compressed image there? One small read at the end of the file is nearly always enough. f may be null when the whole file is in memory. Throws DmException when the disk or network fails
        public Kind CheckEnd(SafeFileHandle f)
        {
            if (Kind != Kind.Ok || Deflated || PixelPos <= 0 || PixelLen != 0xFFFFFFFF) return Kind; byte[] t = new byte[8];
            if (N < FileLen)
            {
                t = new byte[(int)Math.Min(4096, FileLen - PixelPos)]; long from = FileLen - t.Length; Win.Seek(f, from); if (Win.Read(f, t, 0, t.Length) < t.Length) return Kind = Bad(Kind.CutOff, "The file is cut off");
                for (int i = t.Length - 8; i >= 0; i--) if (t[i] == 0xFE && t[i + 1] == 0xFF && t[i + 2] == 0xDD && t[i + 3] == 0xE0 && t[i + 4] == 0 && t[i + 5] == 0 && t[i + 6] == 0 && t[i + 7] == 0 && After(t, i + 8)) return Kind;
            }
            for (long p = PixelPos; ; )   // piece by piece
            {
                if (p + 8 > FileLen) return Kind = Bad(Kind.CutOff, "The end of the image is missing"); byte[] b = t; int a = 0; if (p + 8 <= N) { b = B; a = (int)p; } else { Win.Seek(f, p); if (Win.Read(f, t, 0, 8) < 8) return Kind = Bad(Kind.CutOff, "The file is cut off"); }
                uint tag = (uint)(b[a] | b[a + 1] << 8) << 16 | (uint)(b[a + 2] | b[a + 3] << 8); long len = (uint)(b[a + 4] | b[a + 5] << 8 | b[a + 6] << 16 | b[a + 7] << 24); if (tag == 0xFFFEE0DD) return Kind; if (tag != 0xFFFEE000) return Kind = Bad(Kind.Damaged, "The image data is damaged");
                if (p + 8 + len > FileLen) return Kind = Bad(Kind.CutOff, "The image is cut off"); p += 8 + len;
            }
        }
        // What may follow the image: nothing, zeros or more tags
        static bool After(byte[] t, int p) { int q = p; while (q < t.Length && t[q] == 0) q++; return q == t.Length || (t.Length - p >= 8 && (t[p] | t[p + 1] << 8) >= 0x7FE0 && (t[p] | t[p + 1] << 8) != 0xFFFE); }
        // DeflateStream may end quietly when its input does, so the input notes if more was wanted. Zeros at the end may be part of the data, padding, or what was never written of a cut off file.
        // Data that ends before them is whole. Data that needs them is whole only when at most one more follows, which is the padding of DICOM
        sealed class Packed : MemoryStream
        {
            readonly long end; bool more; public Packed(byte[] b, int p, int n) : base(b, p, n) { while (n > 0 && b[p + n - 1] == 0) n--; end = n; }
            public override int Read(byte[] b, int at, int n) { long left = end - Position; if (left > 0) return base.Read(b, at, (int)Math.Min(n, left)); if (Length - end > 3 || Position == Length) { more = true; return 0; } return base.Read(b, at, Math.Min(n, 1)); }
            public bool Short { get { return more; } } public bool Whole { get { return !more && (Position <= end || Position >= Length - 1); } }
        }
        // False = the end is missing
        bool Inflate(int p)
        {
            using (MemoryStream o = new MemoryStream()) using (Packed i = new Packed(B, p, N - p)) { byte[] x = new byte[65536]; int n; try { using (DeflateStream d = new DeflateStream(i, CompressionMode.Decompress, true)) while ((n = d.Read(x, 0, x.Length)) > 0) { o.Write(x, 0, n); if (o.Length > Largest) throw new InvalidDataException(); } } catch (InvalidDataException) { if (!i.Short) throw; } if (!i.Whole) return false; B = o.ToArray(); N = B.Length; FileLen = N; Deflated = true; return true; }
        }
        string TsOf(int p, int n)
        {
            while (n > 0 && (B[p + n - 1] == 0 || B[p + n - 1] == 32)) n--;
            for (int i = 0; i < tsCache.Length; i++) { string s = tsCache[i]; if (s.Length != n) continue; int k = 0; while (k < n && B[p + k] == s[k]) k++; if (k == n) return s; }
            return Encoding.ASCII.GetString(B, p, n);
        }
        public int Find(uint tag)
        {
            if (Unordered) { for (int i = 0; i < Count; i++) if (E[i].Tag == tag) return i; return -1; }
            int a = 0, b = Count - 1; while (a <= b) { int m = (a + b) >> 1; uint t = E[m].Tag; if (t == tag) return m; if (t < tag) a = m + 1; else b = m - 1; } return -1;
        }
        string Cs() { int i = Find(0x00080005); return i < 0 || E[i].Len == 0 || E[i].Len > 1024 ? "" : Encoding.ASCII.GetString(B, E[i].Val, (int)E[i].Len).Trim(' ', '\0'); }
        Encoding enc; public Encoding Charset() { return Tags.Enc(Cs()); }
        // False: the file names a character set that is not known here, so only plain letters can be written
        public bool KnownCharset { get { return Tags.Page(Cs()) != 0; } }
        // The file has no character set of its own (or only says plain letters)
        public bool NoCharset { get { return Tags.Page(Cs()) == 20127; } }
        public string Str(uint tag) { int i = Find(tag); return i < 0 ? "" : At(i); }
        public string At(int i)
        {
            El e = E[i]; if (e.Len == 0 || e.Len == 0xFFFFFFFF || e.Tag >> 16 == 0x7FE0) return ""; string vr = VrOf(i);
            switch (vr)
            {
                case "US": { StringBuilder s = new StringBuilder(); for (int k = 0; k + 2 <= e.Len && k < 64; k += 2) s.Append(k > 0 ? "\\" : "").Append(U16(e.Val + k)); return s.ToString(); }
                case "SS": return e.Len < 2 ? "" : ((short)U16(e.Val)).ToString(CultureInfo.InvariantCulture);
                case "UL": return e.Len < 4 ? "" : U32(e.Val).ToString(CultureInfo.InvariantCulture);
                case "SL": return e.Len < 4 ? "" : ((int)U32(e.Val)).ToString(CultureInfo.InvariantCulture);
                case "FL": return e.Len < 4 ? "" : BitConverter.ToSingle(BitConverter.GetBytes(U32(e.Val)), 0).ToString(CultureInfo.InvariantCulture);
                case "FD": return e.Len < 8 ? "" : BitConverter.Int64BitsToDouble(Big ? (long)((ulong)U32(e.Val) << 32 | U32(e.Val + 4)) : (long)((ulong)U32(e.Val + 4) << 32 | U32(e.Val))).ToString(CultureInfo.InvariantCulture);
                case "AT": return e.Len < 4 ? "" : Tags.Show((uint)U16(e.Val) << 16 | U16(e.Val + 2));
                case "OB": case "OW": case "OF": case "OD": case "OL": case "OV": case "SQ": case "UN": return "";
            }
            if (enc == null) enc = Charset(); return enc.GetString(B, e.Val, (int)e.Len).Trim('\0', ' ');
        }
        public string VrOf(int i) { El e = E[i]; return e.Vr != 0 && e.Vr != 0x554E ? new string(new char[] { (char)(e.Vr >> 8), (char)(e.Vr & 255) }) : Tags.Vr(e.Tag); }
    }

    public static class Tags
    {
        public static readonly Encoding Latin = Encoding.GetEncoding(28591);
        static readonly Dictionary<uint, string[]> D = new Dictionary<uint, string[]>();
        static Tags()
        {
            string t = "00020010 UI Transfer syntax|00080005 CS Character set|00080008 CS Image type|00080012 DA Instance creation date|00080013 TM Instance creation time|00080016 UI SOP class|00080018 UI SOP instance UID|00080020 DA Study date|00080021 DA Series date|00080022 DA Acquisition date|00080023 DA Content date|00080030 TM Study time|00080031 TM Series time|00080032 TM Acquisition time|00080033 TM Content time|00080050 SH Accession number|00080060 CS Modality|00080064 CS Conversion type|00080068 CS Presentation intent|00080070 LO Manufacturer|00080080 LO Clinic name (institution)|00080081 ST Clinic address|00080090 PN Referring vet|00081010 SH Station|00081030 LO Study description|0008103E LO Series description|00081040 LO Department|00081048 PN Physician of record|00081050 PN Performing physician|00081060 PN Reading physician|00081070 PN Operator|00081090 LO Model|00100010 PN Patient name|00100020 LO Patient ID|00100021 LO Issuer of patient ID|00100030 DA Birth date|00100032 TM Birth time|00100040 CS Sex|00101000 LO Other patient IDs|00101001 PN Other patient names|00101010 AS Age|00101020 DS Size|00101030 DS Weight|00101040 LO Address|00102154 SH Phone|00102160 SH Ethnic group|00102201 LO Species|00102203 CS Neutered|00102292 LO Breed|00102297 PN Owner|00102298 CS Owner role|00104000 LT Patient comments|00120063 LO De-identification method|00180015 CS Body part|00180050 DS Slice thickness|00180060 DS KVP|00181000 LO Serial number|00181020 LO Software version|00181030 LO Protocol|00185100 CS Patient position|00185101 CS View position|0020000D UI Study instance UID|0020000E UI Series instance UID|00200010 SH Study ID|00200011 IS Series number|00200012 IS Acquisition number|00200013 IS Image number|00200020 CS Patient orientation|00200060 CS Laterality|00201206 IS Series in study|00201208 IS Images in study|00201209 IS Images in series|00204000 LT Image comments|00280002 US Samples per pixel|00280004 CS Photometric interpretation|00280008 IS Number of frames|00280010 US Rows|00280011 US Columns|00280030 DS Pixel spacing|00280100 US Bits allocated|00280101 US Bits stored|00280102 US High bit|00280103 US Pixel representation|00281050 DS Window center|00281051 DS Window width|00281052 DS Rescale intercept|00281053 DS Rescale slope|00282110 CS Lossy compression|00321032 PN Requesting physician|00321033 LO Requesting service|00321060 LO Requested procedure|00324000 LT Study comments|00380010 LO Admission ID|00380500 LO Patient state|00400254 LO Performed procedure|00401001 SH Requested procedure ID|7FE00010 OW Image";
            foreach (string s in t.Split('|')) D[Convert.ToUInt32(s.Substring(0, 8), 16)] = new string[] { s.Substring(9, 2), s.Substring(12) };
        }
        public static IEnumerable<uint> Known { get { return D.Keys; } }
        public static string Name(uint t) { string[] x; return D.TryGetValue(t, out x) ? x[1] : ((t >> 16 & 1) == 1 ? "Private tag" : ((t & 0xFFFF) == 0 ? "Group length" : "")); }
        public static string Vr(uint t) { string[] x; if (D.TryGetValue(t, out x)) return x[0]; return (t & 0xFFFF) == 0 ? "UL" : "UN"; }
        public static string Show(uint t) { return (t >> 16).ToString("X4") + "," + (t & 0xFFFF).ToString("X4"); }
        public static uint Parse(string s)
        {
            string h = s.Replace(",", "").Replace("(", "").Replace(")", "").Replace(" ", ""); uint u; if (h.Length != 8 || !uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out u)) return 0; return u;
        }
        // Values that identify the image or describe its pixels are never edited
        public static bool Locked(uint t, string vr) { uint g = t >> 16; return g < 8 || g == 0x0028 || g == 0x7FE0 || (g & 1) == 1 || vr == "SQ" || vr == "UI" || vr == "OB" || vr == "OW" || vr == "UN" || vr == "US" || vr == "UL" || vr == "SS" || vr == "SL" || vr == "FL" || vr == "FD" || vr == "AT" || vr == "OF" || vr == "OD" || vr == "OL" || vr == "OV" || t == 0x00080005 || t == 0x00080060; }
        static readonly ConcurrentDictionary<string, Encoding> encs = new ConcurrentDictionary<string, Encoding>();
        public static Encoding Enc(string cs)
        {
            return encs.GetOrAdd(cs, delegate(string c)
            {
                int cp = Page(c); if (cp == 65001) return new UTF8Encoding(false); if (cp == 0 || cp == 20127) return Latin; return Encoding.GetEncoding(cp);
            });
        }
        static readonly ConcurrentDictionary<string, int> pages = new ConcurrentDictionary<string, int>();
        // The Windows number of a DICOM character set. 20127 = none or plain letters, 0 = not known
        public static int Page(string cs)
        {
            return pages.GetOrAdd(cs, delegate(string c)
            {
                string x = c.Split('\\').Select(delegate(string y) { return y.Trim(); }).LastOrDefault(delegate(string y) { return y.Length > 0; }) ?? ""; if (x.Length == 0) return 20127; if (x == "GB18030" || x == "GBK") return Can(54936);
                int k = x.LastIndexOf("IR", StringComparison.Ordinal), nr; if (!x.StartsWith("ISO", StringComparison.Ordinal) || k < 0 || !int.TryParse(x.Substring(k + 2).Trim(' ', '_', '-'), NumberStyles.None, CultureInfo.InvariantCulture, out nr)) return 0;
                switch (nr)
                {
                    case 6: return 20127; case 100: return 28591; case 101: return 28592; case 109: return 28593; case 110: return 28594; case 144: return 28595; case 127: return 28596; case 126: return 28597; case 138: return 28598; case 148: return 28599; case 203: return Can(28605);
                    case 13: return Can(932); case 166: return Can(874); case 87: case 159: return Can(50220); case 149: return Can(949); case 192: return 65001;
                }
                return 0;
            });
        }
        static int Can(int cp) { try { Encoding.GetEncoding(cp); return cp; } catch (Exception) { return 0; } }
        public static int MaxLen(string vr) { switch (vr) { case "AE": case "CS": case "SH": case "DS": return 16; case "LO": return 64; case "PN": return 194; case "IS": return 12; case "DA": return 8; case "TM": return 16; case "AS": return 4; case "ST": return 1024; case "LT": return 10240; } return 0; }
        // "" when the value fits the tag, otherwise what is wrong
        public static string Check(uint tag, string vr, string v)
        {
            if (v.Length == 0) return ""; DateTime d; if (vr == "DA" && !DateTime.TryParseExact(v, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return "Write the date as YYYYMMDD, for example 20190314"; int m = MaxLen(vr); foreach (string one in vr == "ST" || vr == "LT" || vr == "UT" ? new string[] { v } : v.Split('\\')) if (m > 0 && one.Length > m) return "At most " + m + " characters fit in " + (Name(tag).Length > 0 ? Name(tag) : Show(tag));
            return "";
        }
    }
}
