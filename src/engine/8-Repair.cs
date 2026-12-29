namespace Dm
{
    // What is wrong with a file and can be shown in the list. Several can be true at once
    [Flags] public enum Ill { None = 0, Header = 1, Ext = 2, Tags = 4, Format = 8, Ids = 16, Junk = 32, Cut = 64, Lost = 128 }   // Lost: cannot be repaired

    // What will be done with one file, or why nothing can be done. Holds no values from the file, only the names of tags
    public sealed class Fix
    {
        public Ill Ill; public string Detail = "", After = "", Why = ""; public bool Can { get { return Why.Length == 0 && Ill != Ill.None && (Ill & Ill.Lost) == 0; } }
        // Part: some of the picture is missing, so the result is held until the user allows it. Same: exactly the same tags and image, so what was sent before still counts
        public bool Part, Same = true;
        // Ask: the patient ID or the name changes in the middle, so it may become the one of another patient. After has both values, and the user has to look at them first
        public bool Ask;
        internal byte[] Head, Tail = new byte[0]; internal long From, Take, Fill; internal byte With; internal long PixelAt = -1, PixelTake; internal uint PixelLen; internal Key Sop, Was; internal bool Whole;   // Whole: copy the file as it is
        public string Problem
        {
            get
            {
                if ((Ill & Ill.Cut) != 0) return "Cut off"; if ((Ill & Ill.Lost) != 0) return "Damaged"; if ((Ill & Ill.Format) != 0) return "Wrong format in the header"; if ((Ill & Ill.Tags) != 0) return "Damaged tags"; if ((Ill & Ill.Ids) != 0) return "Missing ID"; if ((Ill & Ill.Junk) != 0) return "Extra data at the end"; if ((Ill & Ill.Header) != 0) return "Missing header"; return "No .dcm in the name";
            }
        }
        internal Fix No(string why) { Why = why; return this; }
        internal void Say(Ill i, string detail, string after) { Ill |= i; if (detail.Length > 0) Detail = Detail.Length == 0 ? detail : Detail + ". " + detail; if (after.Length > 0) After = After.Length == 0 ? after : After + ". " + after; }
    }
    sealed class Bit { public uint Tag, Len; public ushort Vr; public int Pos, Val, End; public byte[] New; public string As; }   // New: another value. As: another VR

    // Finds out what is wrong with a file and how it can be made whole again. Never changes anything itself
    sealed class Medic
    {
        public const string Mark = "INCOMPLETE IMAGE"; const uint Undefined = 0xFFFFFFFF; const string Imp = "1.2.840.10008.1.2", Exp = "1.2.840.10008.1.2.1", BigTs = "1.2.840.10008.1.2.2", Defl = "1.2.840.10008.1.2.1.99";
        static readonly HashSet<string> vrs = new HashSet<string>("AE AS AT CS DA DS DT FD FL IS LO LT OB OD OF OL OV OW PN SH SL SQ SS ST SV TM UC UI UL UN UR US UT UV".Split(' '));
        static readonly bool[] known = Codes(vrs), text = Codes("AE AS CS DA DS DT IS LO LT PN SH ST TM UC UI UR UT".Split(' ')), longText = Codes("LT ST UT".Split(' ')), wide = Codes("OB OD OF OL OV OW SQ SV UC UN UR UT UV".Split(' '));
        static bool[] Codes(IEnumerable<string> l) { bool[] b = new bool[65536]; foreach (string s in l) b[s[0] << 8 | s[1]] = true; return b; }
        static ushort Code(string s) { return (ushort)(s[0] << 8 | s[1]); }
        static string Name(uint t) { string n = Tags.Name(t); return n.Length > 0 ? n : Tags.Show(t); }
        static string Num(long n) { return n.ToString("N0", CultureInfo.InvariantCulture); }
        static string Mb(long n) { return n < 100000 ? Num(n) + " bytes" : (n / 1e6).ToString(n < 9950000 ? "0.0" : "#,0", CultureInfo.InvariantCulture) + " MB"; }

        // ---- a quick look at every image during the scan
        static bool Date(byte[] b, int p, int n, out string good)
        {
            good = ""; if (n != 10 || b[p + 4] != b[p + 7] || (b[p + 4] != '.' && b[p + 4] != '-' && b[p + 4] != '/')) return false; string s = Encoding.ASCII.GetString(b, p, 4) + Encoding.ASCII.GetString(b, p + 5, 2) + Encoding.ASCII.GetString(b, p + 8, 2); DateTime d; if (!DateTime.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return false; good = s; return true;
        }
        static bool IsId(uint t) { return t == 0x00080016 || t == 0x00080018 || t == 0x0020000D || t == 0x0020000E; }
        static bool Uid(byte[] b, int p, int n) { if (n == 0 || n > 64) return false; for (int i = 0; i < n; i++) if (b[p + i] != '.' && (b[p + i] < '0' || b[p + i] > '9')) return false; return b[p] != '.' && b[p + n - 1] != '.'; }
        // What is wrong with one tag: 0 nothing, 1 characters that are not allowed, 2 odd length, 3 wrong type, 4 the old way to write a date, 5 an ID that is not valid
        static int Flaw(byte[] b, uint tag, ushort vr, int p, uint len, bool expl)
        {
            uint g = tag >> 16; if ((g & 1) != 0 || g < 8 || g >= 0x7FE0 || len == Undefined || (tag & 0xFFFF) == 0) return 0; string dict = null; ushort v = vr;
            if (!expl) { dict = Tags.Vr(tag); if (dict == "UN") return (len & 1) != 0 ? 2 : 0; v = Code(dict); }
            else if (v != 0x554E && (!known[v] || text[v] || v == 0x4F42 || v == 0x4F57)) { dict = Tags.Vr(tag); ushort d = Code(dict); if (d != 0x554E && d != v && text[d] && (text[v] || !known[v] || v == 0x4F42 || v == 0x4F57)) return 3; if (!known[v]) return 3; }
            int n = (int)len; if (text[v] && n > 0)
            {
                int q = p + n; while (q > p && (b[q - 1] == 0 || b[q - 1] == 32)) q--; bool lt = longText[v]; for (int i = p; i < q; i++) { byte c = b[i]; if (c < 32 && c != 27 && !(lt && (c == 9 || c == 10 || c == 12 || c == 13))) return 1; }
                if (v == 0x5549 && q > p && IsId(tag) && !Uid(b, p, q - p)) return 5; string s; if (v == 0x4441 && q - p == 10 && Date(b, p, 10, out s)) return 4;
            }
            return (len & 1) != 0 && (text[v] || v == 0x4F42 || v == 0x554E) ? 2 : 0;
        }
        static bool None(Head h, uint t) { int i = h.Find(t); if (i < 0 || h.E[i].Len == 0) return true; El e = h.E[i]; if (e.Len == Undefined) return true; for (int k = e.Val; k < e.End; k++) if (h.B[k] != 0 && h.B[k] != 32) return false; return true; }
        // Is there something in the tags that can be repaired? Only what is already in memory, so it costs nothing
        internal static bool Flawed(Head h)
        {
            if (h.Deflated) return false; if (h.HasMeta && h.Find(0x00020010) < 0) return true; for (int i = 0; i < h.Count; i++) { El e = h.E[i]; if (e.Pos >= h.DataStart && Flaw(h.B, e.Tag, e.Vr, e.Val, e.Len, h.Explicit) != 0) return true; } return None(h, 0x00080018) || None(h, 0x0020000D) || None(h, 0x0020000E);
        }
        // The image was filled out by this program and is not complete
        internal static bool Incomplete(Head h) { int i = h.Find(0x00204000); if (i < 0 || h.E[i].Len < Mark.Length) return false; for (int k = 0; k < Mark.Length; k++) if (h.B[h.E[i].Val + k] != Mark[k]) return false; return true; }
        // Bytes after the image that are neither tags nor empty. Reads only when there is something after it
        internal static bool Extra(Head h, SafeFileHandle f) { if (h.Deflated || h.PixelPos <= 0) return false; long end = h.PixelLen == Undefined ? EndOf(h, f) : h.PixelPos + h.PixelLen; if (end <= 0 || end >= h.FileLen) return false; long good; return !After(f, end, h.FileLen, h.Explicit, h.Big, out good); }
        static long EndOf(Head h, SafeFileHandle f)
        {
            byte[] t = new byte[8]; if (h.FileLen - h.PixelPos >= 8) { Win.Seek(f, h.FileLen - 8); if (Win.Read(f, t, 0, 8) == 8 && t[0] == 0xFE && t[1] == 0xFF && t[2] == 0xDD && t[3] == 0xE0 && BitConverter.ToInt32(t, 4) == 0) return h.FileLen; }   // nearly always
            List<long[]> l = new List<long[]>(); long end; bool cut; Items(f, h.PixelPos, h.FileLen, l, out end, out cut); return cut ? -1 : end;
        }
        // The pieces of a compressed image: place and length. end: after the last whole piece, or after the end mark when cut is false
        static bool Items(SafeFileHandle f, long p, long len, List<long[]> l, out long end, out bool cut)
        {
            byte[] t = new byte[8]; cut = true; end = p; while (true)
            {
                end = p; if (p + 8 > len) return true; Win.Seek(f, p); if (Win.Read(f, t, 0, 8) < 8) return true; uint tag = (uint)(t[0] | t[1] << 8) << 16 | (uint)(t[2] | t[3] << 8), n = BitConverter.ToUInt32(t, 4);
                if (tag == 0xFFFEE0DD) { cut = false; end = p + 8; return true; } if (tag != 0xFFFEE000) return false; if (p + 8 + n > len) { l.Add(new long[] { p, len - p - 8, n }); return true; } l.Add(new long[] { p, n, n }); p += 8 + (long)n; if (l.Count > 5000000) return false;
            }
        }
        // Is everything after the image tags or zeros? good: how far it is
        static bool After(SafeFileHandle f, long p, long len, bool expl, bool big, out long good)
        {
            good = p; byte[] b = new byte[4096]; while (p < len)
            {
                Win.Seek(f, p); int n = Win.Read(f, b, 0, b.Length); bool zero = true; for (int i = 0; i < n && zero; i++) zero = b[i] == 0;
                if (zero) { long q = p + n; while (zero && q < len) { n = Win.Read(f, b, 0, b.Length); if (n == 0) break; for (int i = 0; i < n && zero; i++) zero = b[i] == 0; q += n; } return zero; }
                if (n < 8) return false; int g = big ? b[0] << 8 | b[1] : b[0] | b[1] << 8; if (g < 0x7FE0 || g == 0xFFFE) return false; long v; uint l;
                if (expl) { ushort vr = (ushort)(b[4] << 8 | b[5]); if (!known[vr]) return false; if (wide[vr]) { if (n < 12) return false; l = U32(b, 8, big); v = p + 12; } else { l = (uint)(big ? b[6] << 8 | b[7] : b[6] | b[7] << 8); v = p + 8; } } else { l = U32(b, 4, big); v = p + 8; }
                if (l == Undefined || v + l > len) return false; p = v + l; good = p;
            }
            return true;
        }
        static uint U32(byte[] b, int p, bool big) { return big ? (uint)(b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3]) : (uint)(b[p] | b[p + 1] << 8 | b[p + 2] << 16 | b[p + 3] << 24); }

        // ---- one file at a time
        readonly SafeFileHandle f; readonly Head h; readonly string rel; readonly Func<string, string> studyOf; readonly Fix x = new Fix(); byte[] b; int n; long len; bool expl, big, more, reread; string ts = ""; List<Bit> l = new List<Bit>(); Bit pix; readonly List<uint[]> lost = new List<uint[]>(); readonly List<string> said = new List<string>(); int spots;
        // rel: where the file lies below the DICOM folder. studyOf: series ID -> study ID in the other files, "" when it is not known
        Medic(SafeFileHandle f, Head h, string rel, Func<string, string> studyOf) { this.f = f; this.h = h; this.rel = rel; this.studyOf = studyOf; }
        // ext: .dcm is wanted at the end of the name
        public static Fix Look(SafeFileHandle f, Head h, string rel, bool ext, Func<string, string> studyOf)
        {
            Medic m = new Medic(f, h, rel, studyOf); Fix x; try { x = m.Run(); } catch (DmException) { throw; } catch (Exception e) { if (e is OutOfMemoryException) throw; x = new Fix(); x.Ill = Ill.Lost; x.Detail = h.Why; x.Why = "The tags cannot be understood"; }
            if (ext && (x.Can || x.Ill == Ill.None)) { bool only = x.Ill == Ill.None; x.Say(Ill.Ext, "", "The name gets .dcm at the end"); if (only) x.Whole = true; } return x;
        }
        Fix Lose(string why) { x.Ill |= Ill.Lost; if (first == Kind.CutOff) x.Ill |= Ill.Cut; x.Detail = h.Why.Length > 0 ? h.Why : x.Detail; return x.No(why); }
        Fix Run()
        {
            Win.Seek(f, 0); Kind k = h.Load(f); if (k == Kind.Ok) k = h.CheckEnd(f); first = k; len = h.FileLen; b = h.B; n = h.N; string why = h.Why;
            if (k == Kind.NoAccess) return Lose(why); if (k == Kind.Empty) return Lose("There is nothing in the file"); if (k == Kind.Zip || k == Kind.NotDicom) return Lose("This is not a DICOM file");
            if (h.Deflated || h.Ts == Defl) { if (k != Kind.Ok) return Lose("All of the file is compressed in one piece, so a damaged file of this kind cannot be opened"); if (h.Str(0x0020000D).Length == 0 || h.Str(0x0020000E).Length == 0) return Lose("All of the file is compressed in one piece. The program does not change files of this kind"); return x; }
            bool image = h.Count > 0 && h.PixelPos > 0 && h.E[h.Count - 1].Val == h.PixelPos && !h.Guessed;
            if (k == Kind.Ok || image) { ts = h.Ts; expl = h.Explicit; big = h.Big; for (int i = 0; i < h.Count; i++) { El e = h.E[i]; if (e.Pos < h.DataStart) continue; Bit p = new Bit(); p.Tag = e.Tag; p.Vr = e.Vr; p.Len = e.Len; p.Pos = e.Pos; p.Val = e.Val; p.End = e.End; l.Add(p); if (h.PixelPos > 0 && e.Val == h.PixelPos) pix = p; } }
            else if (!Rebuild(why)) { if (k == Kind.CutOff) x.Ill |= Ill.Cut; if (k == Kind.CutOff && l.Count > 0) x.Why = "The file ends before the image begins"; return x; }
            { string s = Str(0x00080018); if (s.Length > 0) { byte[] d = Encoding.ASCII.GetBytes(s); x.Was = Key.New(); x.Was.Add(d, 0, d.Length); } } if (!Clean()) return x; if (!Ids()) return x; if (pix == null) { if (!Has(0x00080060)) return Lose("It has neither an image nor a type of examination, so nobody knows what it is"); if (k == Kind.CutOff) return Lose("The file ends before the image begins"); }
            if (!Body()) return x; if (h.HasMeta && !reread && h.Find(0x00020010) < 0) x.Say(Ill.Header, "The header does not say how the file is stored", "The header is written again"); if (!h.HasMeta && !reread) x.Say(Ill.Header, x.Ill == Ill.None ? "The file has no DICOM file header" : "", "The header is added"); if (x.Ill == Ill.None) return x; Build(); return x;
        }
        Bit Find(uint t) { foreach (Bit p in l) if (p.Tag == t) return p; return null; }
        string Str(Bit p) { if (p == null) return ""; if (p.New != null) return Encoding.ASCII.GetString(p.New).Trim('\0', ' '); return p.Len == Undefined ? "" : Encoding.ASCII.GetString(b, p.Val, p.End - p.Val).Trim('\0', ' '); }
        string Str(uint t) { return Str(Find(t)); }
        bool Has(uint t) { return Str(t).Length > 0; }
        int U16(int p) { return big ? b[p] << 8 | b[p + 1] : b[p] | b[p + 1] << 8; }
        long Us(uint t) { Bit p = Find(t); return p == null || p.Len < 2 || p.Len == Undefined ? 0 : U16(p.Val); }
        long Frames { get { long v; return long.TryParse(Str(0x00280008).Split('\\')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v > 0 ? v : 1; } }
        // The bytes that a picture without compression must have. 0 = the tags do not say
        long Expect() { long a = Us(0x00280010) * Us(0x00280011) * Math.Max(1, Us(0x00280002)) * Frames, s = Us(0x00280100); if (Str(0x00280004) == "YBR_FULL_422") a = a / 3 * 2; return s == 1 ? (a + 7) / 8 : a * ((s + 7) / 8); }

        // ---- a file whose tags or header cannot be read as they are: the way to read it that fits all of the file is looked for
        const int Top = 16 << 20;   // so much of a damaged file is read at most to find the image
        bool Rebuild(string why)
        {
            while (true)
            {
                more = false; l.Clear(); lost.Clear(); said.Clear(); pix = null; spots = 0; bool ok = Try(why); if (ok) return true;
                if (!more || n >= len || n >= Top) { x.Ill = x.Ill | Ill.Lost; x.Detail = why; if (x.Why.Length == 0) x.Why = "What comes after the damage cannot be found"; return false; } x.Why = ""; x.Ill = Ill.None; x.Detail = x.After = "";
                int want = (int)Math.Min(len, Math.Max(1L << 20, Math.Min((long)Top, n * 4L))); byte[] c = new byte[want]; Win.Seek(f, 0); n = Win.Read(f, c, 0, want); b = c;   // more of the file is needed to be sure
            }
        }
        bool Try(string why)
        {
            string own = ""; int start = 0, p = 0; bool meta = true; reread = false; if (n >= 132 && b[128] == 0x44 && b[129] == 0x49 && b[130] == 0x43 && b[131] == 0x4D) p = 132; else if (n > 4 && b[0] == 0x44 && b[1] == 0x49 && b[2] == 0x43 && b[3] == 0x4D) { p = 4; reread = true; }
            // the header at the beginning, as far as it can be read
            while (p + 8 <= n && b[p] == 2 && b[p + 1] == 0) { Bit e; big = false; if (!One(p, true, out e) || e.Len == Undefined || e.End > n || e.Len > 1 << 20) { meta = false; break; } if (e.Tag == 0x00020010) own = Str(e); if (e.Tag == 0x00020002) mClass = Str(e); if (e.Tag == 0x00020003) mSop = Str(e); p = e.End; }
            start = p; if (!meta || !Begins(p)) { int q = -1; for (int i = p; i < Math.Min(n - 16, p + 8192); i++) if (Begins(i)) { q = i; break; } if (q < 0) { if (p + 16 > n) x.Why = "There are no tags after the header"; return false; } start = q; reread = true; if (own.Length == 0) own = Written(p, q); }
            // the ways to store tags. The one that the header says comes first, and one that fits all of the file without any repair is preferred
            string[] all = { own == Imp ? Imp : (own == BigTs ? BigTs : Exp), Exp, Imp, BigTs }; List<string> fits = new List<string>(); foreach (string t in all) { if (fits.Contains(t)) continue; Set(t); if (Walk(start, false)) fits.Add(t); }
            if (own.Length > 0 && !own.StartsWith("1.2.840.10008.1.2", StringComparison.Ordinal)) { x.Why = "The image is stored in the own format of a manufacturer"; return false; } string use = ""; if (fits.Count > 0) use = fits[0]; else { bool up = known[b[start + 4] << 8 | b[start + 5]]; string t = up ? (b[start] == 0 && b[start + 1] == 8 ? BigTs : Exp) : Imp; Set(t); if (!Walk(start, true)) return false; use = t; }
            if (fits.Count > 0) { Set(use); if (!Walk(start, false)) return false; } if (reread) x.Say(Ill.Header, "The file header is damaged", "The header is written again");
            bool packed = pix != null && pix.Len == Undefined, plain = own == Imp || own == Exp || own == BigTs; if (packed)
            {
                if (use != Exp) { x.Why = "The image is compressed, but the tags are stored in a way that is not allowed for that"; return false; } string seen = Sniff(); if (plain || own.Length == 0) { if (seen.Length == 0) { x.Why = "The image is compressed, and what is in it does not say how"; return false; } own = seen; x.Say(Ill.Format, "The image is compressed, but the header does not say how", "The header says how the image is compressed"); } else if (seen.Length > 0 && Family(seen) != Family(own)) { own = seen; x.Say(Ill.Format, "The image is compressed in another way than the header says", "The header is corrected"); }
                ts = own;
            }
            else { if (own.Length > 0 && !plain && pix != null && own.StartsWith("1.2.840.10008.1.2.4", StringComparison.Ordinal) || own == "1.2.840.10008.1.2.5") { x.Why = "The header says that the image is compressed, but it is not stored that way"; return false; } if (own.Length > 0 && own != use) x.Say(Ill.Format, "The header says another format than the tags have", "The header is corrected to the format of the tags"); ts = use; }
            if (said.Count > 0) { foreach (string s in said) { int i = s.IndexOf('|'); x.Say(Ill.Tags, s.Substring(0, i), s.Substring(i + 1)); } } if (x.Ill == Ill.None) x.Say(Ill.Header, why, "The header is written again"); reread = true; return Certain();
        }
        string mClass = "", mSop = ""; Kind first;
        void Set(string t) { ts = t; big = t == BigTs; expl = t != Imp; l.Clear(); lost.Clear(); said.Clear(); pix = null; spots = 0; }
        // Some transfer syntax that stands as text in a damaged header
        string Written(int p, int q) { string s = Tags.Latin.GetString(b, p, q - p); int i = s.IndexOf("1.2.840.10008.1.2", StringComparison.Ordinal); while (i >= 0) { int e = i; while (e < s.Length && (s[e] == '.' || char.IsDigit(s[e]))) e++; string t = s.Substring(i, e - i); if (t == Imp || t == Exp || t == BigTs || t.StartsWith("1.2.840.10008.1.2.4.", StringComparison.Ordinal) || t == "1.2.840.10008.1.2.5") return t; i = s.IndexOf("1.2.840.10008.1.2", i + 1, StringComparison.Ordinal); } return ""; }
        // Can the tags begin here?
        bool Begins(int p)
        {
            if (p + 16 > n) return false; bool le = b[p] == 8 && b[p + 1] == 0, be = b[p] == 0 && b[p + 1] == 8; if (!le && !be) return false; string t = ts; bool ok = false; foreach (string s in be ? new string[] { BigTs } : new string[] { Exp, Imp }) { big = s == BigTs; expl = s != Imp; if (Chain(p, 0, 3)) { ok = true; break; } } ts = t; return ok;
        }
        // One tag exactly as it stands. False = it cannot be one
        bool One(int p, bool ex, out Bit e)
        {
            e = null; if (p < 0) return false; if (p + 8 > n) { if (n < len) more = true; return false; } uint g = (uint)U16(p), t = g << 16 | (uint)U16(p + 2); if (g == 0 || g == 0xFFFE) return false; Bit r = new Bit(); r.Tag = t; r.Pos = p;
            if (ex) { r.Vr = (ushort)(b[p + 4] << 8 | b[p + 5]); if (!known[r.Vr]) return false; if (wide[r.Vr]) { if (p + 12 > n) { if (n < len) more = true; return false; } r.Len = U32(b, p + 8, big); r.Val = p + 12; } else { r.Len = (uint)U16(p + 6); r.Val = p + 8; } }
            else { r.Len = U32(b, p + 4, big); r.Val = p + 8; if ((g & 1) == 0 && Tags.Name(t).Length == 0 && !Usual(g)) return false; }
            if (Pixel(t)) { r.End = r.Val; e = r; return r.Len == Undefined ? !ex || r.Vr == 0x4F42 || r.Vr == 0x4F57 || r.Vr == 0x554E : true; }
            if (r.Len == Undefined) { if (ex && r.Vr != 0x5351 && r.Vr != 0x554E) return false; r.End = Skip(r.Val, ex && r.Vr != 0x554E, 0); if (r.End < 0) return false; } else { if (r.Val + (long)r.Len > len) return false; if (r.Val + (long)r.Len > n) { more = true; return false; } r.End = r.Val + (int)r.Len; }
            e = r; return true;
        }
        static bool Pixel(uint t) { return t == 0x7FE00010 || t == 0x7FE00008 || t == 0x7FE00009; }
        static bool Usual(uint g) { return g == 8 || g == 0x10 || g == 0x12 || g == 0x14 || g == 0x18 || g == 0x20 || g == 0x22 || g == 0x28 || g == 0x32 || g == 0x38 || g == 0x3A || g == 0x40 || g == 0x42 || g == 0x44 || g == 0x46 || g == 0x48 || g == 0x50 || g == 0x54 || g == 0x60 || g == 0x62 || g == 0x68 || g == 0x70 || g == 0x72 || g == 0x88 || g == 0x100 || g == 0x400 || g == 0x2050 || g == 0x3006 || g == 0x4008 || g == 0x5200 || g == 0x5400 || (g & 0xFF00) == 0x6000; }
        int Skip(int p, bool ex, int depth)
        {
            if (depth > 40) return -1; while (true)
            {
                if (p + 8 > n) { if (n < len) more = true; return -1; } uint t = (uint)U16(p) << 16 | (uint)U16(p + 2), k = U32(b, p + 4, big); if (t == 0xFFFEE0DD) return p + 8; if (t != 0xFFFEE000) return -1; p += 8; if (k != Undefined) { if (p + (long)k > len) return -1; if (p + (long)k > n) { more = true; return -1; } p += (int)k; continue; }
                while (true) { if (p + 8 > n) { if (n < len) more = true; return -1; } if (((uint)U16(p) << 16 | (uint)U16(p + 2)) == 0xFFFEE00D) { p += 8; break; } Bit e; if (!Inner(p, ex, depth, out e)) return -1; p = e.End; }
            }
        }
        bool Inner(int p, bool ex, int depth, out Bit e)
        {
            e = new Bit(); uint k; ushort vr = 0; int v; if (ex) { vr = (ushort)(b[p + 4] << 8 | b[p + 5]); if (!known[vr]) return false; if (wide[vr]) { if (p + 12 > n) return false; k = U32(b, p + 8, big); v = p + 12; } else { k = (uint)U16(p + 6); v = p + 8; } } else { k = U32(b, p + 4, big); v = p + 8; }
            if (k == Undefined) { e.End = Skip(v, ex && vr != 0x554E, depth + 1); return e.End >= 0; } if (v + (long)k > len) return false; if (v + (long)k > n) { more = true; return false; } e.End = v + (int)k; return true;
        }
        bool Ends(int p) { if (p == len) return true; if (p > len || len > n || len - p > 65536) return false; for (long i = p; i < len; i++) if (b[i] != 0) return false; return true; }
        // Do steps more tags follow each other from here? To the image or the end of the file is always enough
        bool Chain(int p, uint prev, int steps) { while (steps-- > 0) { if (Ends(p)) return prev != 0; Bit e; if (!One(p, expl, out e) || e.Tag <= prev || e.Tag >> 16 < 8) return false; if (Pixel(e.Tag)) return true; prev = e.Tag; p = e.End; } return true; }
        // Reads all tags up to the image. mend: damaged places are left out or corrected when what follows is certain
        bool Walk(int p, bool mend)
        {
            uint prev = 0; while (true)
            {
                if (Ends(p)) return l.Count > 0; Bit e; if (One(p, expl, out e) && e.Tag > prev && e.Tag >> 16 >= 8)
                {
                    if (Pixel(e.Tag)) { if (!Image(e, mend)) return false; l.Add(e); pix = e; return true; }
                    if (!mend || Chain(e.End, e.Tag, 1) || Seems(e.End, e.Tag) && Sound(e)) { l.Add(e); prev = e.Tag; p = e.End; continue; }
                }
                else { e = null; if (!mend) return false; }
                if (more && n < Math.Min(len, Top)) return false;
                if (++spots > 20) { x.Why = "Too much of the file is damaged"; return false; }
                if (e != null)   // the tag can be read, but not what comes after it
                {
                    Bit y = Other(e.End, e.Tag); if (y != null && Sound(e)) { l.Add(e); l.Add(y); prev = y.Tag; p = y.End; Told(y, "The type of " + Name(y.Tag) + " is damaged", "The type of " + Name(y.Tag) + " is corrected"); continue; }
                    int q = Next(e.Val, e.Tag); if (q < 0) return false; if (e.Vr == 0x5351 || (!expl && Tags.Vr(e.Tag) == "SQ")) { Lost(prev, q, Name(e.Tag)); p = q; continue; }
                    bool isText = expl ? text[e.Vr] : Tags.Vr(e.Tag) != "UN" && text[Code(Tags.Vr(e.Tag))]; int size = q - e.Val; if (isText && (q < e.End || q == e.End + 1 && (e.Len & 1) == 1) && Tags.Name(e.Tag).Length > 0 && Plain(e.Val, q) && size <= 10240) { if (!Sure(e.Tag, e.Len, e.Val, q)) return false; bool any = size > 0; e.End = q; e.Len = (uint)size; e.New = new byte[size]; Buffer.BlockCopy(b, e.Val, e.New, 0, size); if ((size & 1) == 1) e.New = Pad(e.New, 32); l.Add(e); prev = e.Tag; p = q; Told(e, "The length of " + Name(e.Tag) + " is wrong", "The length of " + Name(e.Tag) + " is corrected"); continue; }
                    Lost(prev, q, q > e.End ? "" : Name(e.Tag)); p = q; continue;   // when the length is too small nobody knows where the value ends, so it is not kept
                }
                { Bit y = Other(p, prev); if (y != null) { l.Add(y); prev = y.Tag; p = y.End; Told(y, "The type of " + Name(y.Tag) + " is damaged", "The type of " + Name(y.Tag) + " is corrected"); continue; } int q = Next(p + 1, prev); if (q < 0) return false; y = Long(p, q, prev); if (y != null) { if (!Sure(y.Tag, expl ? (uint)U16(p + 6) : U32(b, p + 4, big), y.Val, q)) return false; l.Add(y); prev = y.Tag; p = q; Told(y, "The length of " + Name(y.Tag) + " is wrong", "The length of " + Name(y.Tag) + " is corrected"); continue; } Lost(prev, q, ""); p = q; }
            }
        }
        void Told(Bit e, string a, string c) { said.Add(a + "|" + c); }
        static byte[] Pad(byte[] v, int with) { byte[] c = new byte[v.Length + 1]; Buffer.BlockCopy(v, 0, c, 0, v.Length); c[v.Length] = (byte)with; return c; }
        void Lost(uint prev, int q, string name) { uint to = (uint)U16(q) << 16 | (uint)U16(q + 2); lost.Add(new uint[] { prev, to }); string w = name.Length > 0 ? name : "Something between " + Tags.Show(prev) + " and " + Tags.Show(to); said.Add(w + " is damaged and cannot be read|" + w + " is left out"); }
        bool Plain(int p, int q) { while (q > p && (b[q - 1] == 0 || b[q - 1] == 32)) q--; for (int i = p; i < q; i++) if (b[i] < 32 && b[i] != 27 && b[i] != 9 && b[i] != 10 && b[i] != 13) return false; return true; }
        bool Sound(Bit e) { ushort v = expl ? e.Vr : Code(Tags.Vr(e.Tag)); if (e.Len == Undefined) return true; if (text[v]) return Plain(e.Val, e.End); return v != 0x5553 && v != 0x5353 || e.Len % 2 == 0; }
        // The same tag read as if only its type is damaged. Only when exactly one way fits all that follows
        Bit Other(int p, uint prev)
        {
            if (!expl || p + 12 > n) return null; uint t = (uint)U16(p) << 16 | (uint)U16(p + 2); if (t <= prev || t >> 16 < 8 || Pixel(t) || Tags.Name(t).Length == 0) return null; string dict = Tags.Vr(t); if (dict == "SQ") return null; Bit got = null; long[] v = { U16(p + 6), U32(b, p + 4, big), U32(b, p + 8, big) }; int[] at = { p + 8, p + 8, p + 12 };
            for (int i = 0; i < 3; i++) { long end = at[i] + v[i]; if (end > n) { continue; } if (!Chain((int)end, t, 1000000)) continue; if (got != null && got.End != (int)end) return null; if (got != null) continue; Bit e = new Bit(); e.Tag = t; e.Pos = p; e.Val = at[i]; e.End = (int)end; e.Len = (uint)v[i]; e.Vr = Code("UN"); e.New = new byte[e.Len]; Buffer.BlockCopy(b, e.Val, e.New, 0, e.New.Length); bool tx = dict != "UN" && text[Code(dict)]; if (tx && !Plain(e.Val, e.End)) return null; e.As = dict; if ((e.New.Length & 1) == 1) e.New = Pad(e.New, tx && dict != "UI" ? 32 : 0); got = e; }
            return got;
        }
        // Does a well-known tag of the right type begin here, whatever its length says?
        bool Seems(int p, uint prev) { if (p + 8 > n) return false; uint t = (uint)U16(p) << 16 | (uint)U16(p + 2); if (t <= prev || Tags.Name(t).Length == 0) return false; string d = Tags.Vr(t); return d != "UN" && (!expl || (b[p + 4] << 8 | b[p + 5]) == Code(d)); }
        // The length that is written does not fit the value. When it could be the true length, some of the value has been lost, and for these tags that would be another patient or another image
        bool Sure(uint tag, uint len, int p, int q)
        {
            if (tag != 0x00100010 && tag != 0x00100020 && !IsId(tag)) return true; if ((len & 1) == 0 && len <= (tag == 0x00100010 ? 200 : 64)) { x.Why = Name(tag) + " may not be complete"; return false; }
            while (q > p && (b[q - 1] == 0 || b[q - 1] == 32)) q--; if (IsId(tag) && !Uid(b, p, q - p)) { x.Why = Name(tag) + " is damaged"; return false; } return true;
        }
        // A text whose length points outside the file, but where the next tag is found. Tags have bytes that are never in a text, so nothing else can be hidden in it
        Bit Long(int p, int q, uint prev)
        {
            if (p + 8 > q) return null; uint t = (uint)U16(p) << 16 | (uint)U16(p + 2); string dict = Tags.Vr(t); if (t <= prev || Tags.Name(t).Length == 0 || dict == "UN" || !text[Code(dict)] || wide[Code(dict)] || expl && (b[p + 4] << 8 | b[p + 5]) != Code(dict)) return null; int size = q - p - 8; if (size > 10240 || !Plain(p + 8, q)) return null;
            Bit e = new Bit(); e.Tag = t; e.Pos = p; e.Val = p + 8; e.End = q; e.Len = (uint)size; e.Vr = expl ? Code(dict) : (ushort)0; e.New = new byte[size]; Buffer.BlockCopy(b, e.Val, e.New, 0, size); if ((size & 1) == 1) e.New = Pad(e.New, dict == "UI" ? 0 : 32); return e;
        }
        // The first place from p where a tag begins and everything after it can be read to the image or the end
        int Next(int p, uint prev) { for (int q = p; q + 8 <= n && q < p + (1 << 20); q++) { uint g = (uint)U16(q); if (g < prev >> 16 || g > 0x7FE0 || g < 8) continue; Bit e; if (!One(q, expl, out e) || e.Tag <= prev || (Tags.Name(e.Tag).Length == 0 && !Usual(g) && (g & 1) == 0)) continue; if (Chain(q, prev, 1000000) && Whole(q, prev)) return q; } if (n < len) more = true; return -1; }
        // The tags from here must end with an image, or with the end of the file
        bool Whole(int p, uint prev) { while (true) { if (Ends(p)) return true; Bit e; if (!One(p, expl, out e)) return false; if (Pixel(e.Tag)) return e.Len == Undefined ? Item(e.Val) : e.Val + (long)e.Len <= len + 1 || len - e.Val > 0; p = e.End; } }
        bool Item(int p) { return p + 8 <= n && b[p] == 0xFE && b[p + 1] == 0xFF && b[p + 2] == 0 && b[p + 3] == 0xE0; }
        bool Image(Bit e, bool mend)
        {
            if (e.Len == Undefined) return Item(e.Val); long want = Expect(); if (e.Val + (long)e.Len > len + 1) { if (want > 0 && len - e.Val >= want && len - e.Val <= want + 1) { e.Len = (uint)(len - e.Val); e.New = new byte[0]; Told(e, "The length of the image is wrong", "The length of the image is corrected"); return mend; } return want > 0 && Math.Abs(want - e.Len) <= 1; } return !mend || want == 0 || Math.Abs(want - e.Len) <= 1;
        }
        // After damage: nothing that says who the animal is or how the picture is read may be among what was lost
        bool Certain()
        {
            if (said.Count > 0) foreach (uint t in new uint[] { 0x00100010, 0x00100020 }) if (Find(t) == null) { x.Why = Name(t) + " may have been among what was damaged"; return false; }
            if (said.Count > 0 && pix == null) { string m = Str(0x00080060); if (m != "SR" && m != "PR" && m != "KO") { x.Why = "The image may have been among what was damaged"; return false; } }   // these three never have an image
            foreach (uint[] r in lost) { foreach (uint t in new uint[] { 0x00080005, 0x00100010, 0x00100020 }) if (t > r[0] && t < r[1] && Find(t) == null) { x.Why = (t == 0x00080005 ? "The character set" : Name(t)) + " may have been among what was damaged"; return false; } if (r[0] < 0x00280000 && r[1] > 0x00280000 || r[0] >> 16 == 0x28) { if (pix != null && (Us(0x00280010) == 0 || Us(0x00280011) == 0 || Us(0x00280100) == 0)) { x.Why = "The size of the image is among what was damaged"; return false; } } }
            if (lost.Count > 0 && pix != null && pix.Len != Undefined && (Expect() == 0 || Math.Abs(Expect() - pix.Len) > 1)) { x.Why = "The size of the image does not fit after the damage"; return false; } return true;
        }
        static string Family(string t) { return t.EndsWith(".4.80", StringComparison.Ordinal) || t.EndsWith(".4.81", StringComparison.Ordinal) ? "jls" : (t.EndsWith(".4.90", StringComparison.Ordinal) || t.EndsWith(".4.91", StringComparison.Ordinal) || t.EndsWith(".4.92", StringComparison.Ordinal) || t.EndsWith(".4.93", StringComparison.Ordinal) ? "j2k" : (t == "1.2.840.10008.1.2.5" ? "rle" : (t.StartsWith("1.2.840.10008.1.2.4.5", StringComparison.Ordinal) || t.EndsWith(".4.70", StringComparison.Ordinal) ? "jpeg" : t))); }
        // How the image is compressed, from its first bytes. "" = not certain
        string Sniff()
        {
            List<long[]> it = new List<long[]>(); long end; bool cut; if (!Items(f, pix.Val, len, it, out end, out cut) && it.Count < 2 || it.Count < 2) return ""; byte[] d = new byte[(int)Math.Min(65536, it[1][1])]; Win.Seek(f, it[1][0] + 8); int m = Win.Read(f, d, 0, d.Length); if (m < 64) return "";
            if (d[0] == 0xFF && d[1] == 0x4F) { for (int i = 2; i + 14 < m; ) { if (d[i] != 0xFF || d[i + 1] == 0x90 || d[i + 1] == 0x93) return ""; if (d[i + 1] == 0x52) return d[i + 13] == 1 && Str(0x00282110) != "01" ? "1.2.840.10008.1.2.4.90" : (d[i + 13] <= 1 ? "1.2.840.10008.1.2.4.91" : ""); i += 2 + (d[i + 2] << 8 | d[i + 3]); } return ""; }
            if (d[0] == 0xFF && d[1] == 0xD8)
            {
                int sof = 0, prec = 0; for (int i = 2; i + 9 < m; ) { if (d[i] != 0xFF) return ""; int k = d[i + 1]; if (k == 0xFF) { i++; continue; } int lng = d[i + 2] << 8 | d[i + 3]; if (lng < 2) return ""; if (k == 0xC0 || k == 0xC1 || k == 0xC2 || k == 0xC3 || k == 0xF7) { sof = k; prec = d[i + 4]; } else if (k == 0xDA) { int c = d[i + 4]; int at = i + 5 + 2 * c; if (at >= m) return ""; if (sof == 0xC3) return d[at] == 1 ? "1.2.840.10008.1.2.4.70" : "1.2.840.10008.1.2.4.57"; if (sof == 0xF7) return d[at] == 0 ? "1.2.840.10008.1.2.4.80" : "1.2.840.10008.1.2.4.81"; if (sof == 0xC0 && prec == 8) return "1.2.840.10008.1.2.4.50"; if (sof == 0xC1 || sof == 0xC0) return "1.2.840.10008.1.2.4.51"; return ""; } i += 2 + lng; } return "";
            }
            uint seg = BitConverter.ToUInt32(d, 0); if (seg == Math.Max(1, Us(0x00280002)) * ((Us(0x00280100) + 7) / 8) && seg <= 15 && BitConverter.ToUInt32(d, 4) == 64) { for (int i = (int)seg + 1; i < 16; i++) if (BitConverter.ToUInt32(d, 4 * i) != 0) return ""; return "1.2.840.10008.1.2.5"; } return "";
        }

        // A wrong length can make a value swallow the tags after it. The file can still be read, but the patient or the IDs are then inside another value. Lists may have such tags in them
        string Over()
        {
            foreach (Bit p in l)
            {
                if (p == pix || p.Len == Undefined || p.End - p.Val < 8 || p.Vr == 0x5351 || Tags.Vr(p.Tag) == "SQ" || p.Val + 4 <= n && U16(p.Val) == 0xFFFE) continue;
                for (int i = p.Val, to = Math.Min(p.End, n) - 8; i <= to; i++)
                {
                    int g = U16(i); if (!Usual((uint)g) && g != 0x7FE0) continue; uint t = (uint)g << 16 | (uint)U16(i + 2); if (t == 0x7FE00010) { if (!expl || b[i + 4] == 0x4F || b[i + 4] == 0x55) return Name(p.Tag); continue; } if (expl) { if (known[b[i + 4] << 8 | b[i + 5]] && Tags.Name(t).Length > 0 && (b[i + 4] << 8 | b[i + 5]) == Code(Tags.Vr(t))) return Name(p.Tag); continue; }
                    bool id = t == 0x00100010 || t == 0x00100020 || t == 0x00080018 || t == 0x0020000D || t == 0x0020000E, pic = t == 0x00280010 || t == 0x00280011 || t == 0x00280100 || t == 0x00280101 || t == 0x00280102 || t == 0x00280103; if (id && U32(b, i + 4, big) <= 256 || pic && U32(b, i + 4, big) == 2) return Name(p.Tag);
                }
            }
            return "";
        }
        // ---- the values of the tags
        bool Clean()
        {
            string over = Over(); if (over.Length > 0) { x.Ill |= Ill.Lost; x.Why = over + " runs over the tags that follow it"; return false; }
            foreach (Bit p in l)
            {
                if (p.New != null || p == pix) continue; int k = Flaw(b, p.Tag, p.Vr, p.Val, p.Len, expl); if (k == 0) continue; string name = Name(p.Tag), dict = Tags.Vr(p.Tag); byte[] v = new byte[p.Len]; Buffer.BlockCopy(b, p.Val, v, 0, v.Length); ushort vr = expl ? p.Vr : Code(dict);
                if (k == 3)
                {
                    bool tx = dict != "UN" && text[Code(dict)]; if (tx && !Plain(p.Val, p.End)) dict = "UN"; p.As = dict; x.Say(Ill.Tags, name + " has the wrong type (" + Vr(p.Vr) + ")", "The type of " + name + " is corrected"); vr = Code(dict); p.New = v; if (dict == "UN") { if ((v.Length & 1) == 1) p.New = Pad(v, 0); continue; } k = Flaw(b, p.Tag, vr, p.Val, p.Len, true); if (k == 0 || k == 3) continue;
                }
                bool ui = vr == 0x5549; if (k == 1)
                {
                    int q = v.Length; while (q > 0 && (v[q - 1] == 0 || v[q - 1] == 32)) q--; bool lt = longText[vr]; List<byte> o = new List<byte>(q); int gone = 0; for (int i = 0; i < q; i++) { byte c = v[i]; if (c < 32 && c != 27 && !(lt && (c == 9 || c == 10 || c == 12 || c == 13))) gone++; else o.Add(c); }
                    if (p.Tag == 0x00100020 || p.Tag == 0x00100010) { int z = q, y = 0; while (z > 0 && v[z - 1] <= 32) z--; while (y < z && (v[y] >= 32 || v[y] == 27)) y++; if (y < z) { x.Ask = true; x.Say(Ill.Tags, "", name + " changes from '" + Seen(v, z) + "' to '" + Seen(o.ToArray(), o.Count).Trim() + "'"); } }
                    v = o.ToArray(); x.Say(Ill.Tags, name + " contains characters that are not allowed", gone == 1 ? "One such character is removed from " + name : Num(gone) + " such characters are removed from " + name); if (IsId(p.Tag) && v.Length > 0 && !Uid(v, 0, v.Length)) k = 5;
                }
                if (k == 4) { string s; Date(v, 0, 10, out s); v = Encoding.ASCII.GetBytes(s); x.Say(Ill.Tags, name + " is written in an old way", name + " is the same date, written as YYYYMMDD"); }
                if (k == 2) x.Say(Ill.Tags, name + " has an odd length", name + " gets an even length");
                if (k == 5)
                {
                    string s = Encoding.ASCII.GetString(v).Trim('\0', ' '), t = s.Trim('.'); if (Uid(Encoding.ASCII.GetBytes(t), 0, t.Length) && t == s.Replace(" ", "")) s = t; else { if (p.Tag == 0x00080016) { x.Ill |= Ill.Lost; x.Why = "The kind of image (SOP class) is not valid"; return false; } string old = s; s = NewUid("id", old); if (p.Tag == 0x00080018) sopNew = true; }
                    v = Encoding.ASCII.GetBytes(s); x.Say(Ill.Ids, "The " + Kind3(p.Tag) + " ID is not valid", "The " + Kind3(p.Tag) + " gets a valid ID, the same for all files that had this one");
                }
                if ((v.Length & 1) == 1) v = Pad(v, ui || vr == 0x4F42 || vr == 0x554E ? 0 : 32); p.New = v;
            }
            return true;
        }
        // The value as it can be shown: control characters as <1F>
        string Seen(byte[] v, int n) { string s; try { s = Tags.Enc(Str(0x00080005)).GetString(v, 0, n); } catch (Exception) { s = Tags.Latin.GetString(v, 0, n); } StringBuilder o = new StringBuilder(); foreach (char c in s) if (c < 32) o.Append('<').Append(((int)c).ToString("X2")).Append('>'); else o.Append(c); return o.Length > 80 ? o.ToString(0, 80) + "..." : o.ToString(); }
        bool sopNew; static string Vr(ushort v) { return "" + (char)(v >> 8) + (char)(v & 255); }
        static string Kind3(uint t) { return t == 0x00080018 ? "image" : (t == 0x0020000D ? "study" : (t == 0x0020000E ? "series" : "SOP class")); }
        // The same words always give the same ID, on every computer
        internal static string NewUid(params string[] from)
        {
            byte[] u; using (System.Security.Cryptography.SHA256 s = System.Security.Cryptography.SHA256.Create()) u = s.ComputeHash(Encoding.UTF8.GetBytes("DICOM Migrator repair 1\n" + string.Join("\n", from))); byte[] d = new byte[16]; Buffer.BlockCopy(u, 0, d, 0, 16); d[6] = (byte)(d[6] & 15 | 0x80); d[8] = (byte)(d[8] & 63 | 128);
            StringBuilder o = new StringBuilder(); bool any = true; while (any) { int rest = 0; any = false; for (int i = 0; i < 16; i++) { int v = rest << 8 | d[i]; d[i] = (byte)(v / 10); rest = v % 10; if (d[i] != 0) any = true; } o.Insert(0, (char)('0' + rest)); } return "2.25." + o;
        }
        string Content() { using (System.Security.Cryptography.SHA256 s = System.Security.Cryptography.SHA256.Create()) { byte[] c = new byte[1 << 18]; Win.Seek(f, 0); int k; while ((k = Win.Read(f, c, 0, c.Length)) > 0) s.TransformBlock(c, 0, k, c, 0); s.TransformFinalBlock(c, 0, 0); return BitConverter.ToString(s.Hash); } }
        void Put(uint t, string v) { byte[] d = Encoding.ASCII.GetBytes(v); if ((d.Length & 1) == 1) d = Pad(d, Tags.Vr(t) == "UI" ? 0 : 32); Bit p = Find(t); if (p == null) { p = new Bit(); p.Tag = t; p.Pos = -1; int i = 0; while (i < l.Count && l[i].Tag < t) i++; l.Insert(i, p); } p.New = d; p.As = Tags.Vr(t); }
        static bool Valid(string s) { byte[] d = Encoding.ASCII.GetBytes(s); return Uid(d, 0, d.Length); }
        bool Ids()
        {
            if (h.HasMeta && !reread) { for (int i = 0; i < h.Count && h.E[i].Pos < h.DataStart; i++) { if (h.E[i].Tag == 0x00020002) mClass = h.At(i); if (h.E[i].Tag == 0x00020003) mSop = h.At(i); } }
            if (pix == null && !Has(0x00080060)) return true;
            if (!Has(0x00080016)) { if (!Valid(mClass)) { x.Ill |= Ill.Lost; if (x.Detail.Length == 0) x.Detail = "The kind of image (SOP class) is missing"; x.Why = "Nothing in the file says what kind of image it is (SOP class)"; return false; } Put(0x00080016, mClass); x.Say(Ill.Ids, "The kind of image (SOP class) is missing", "The kind of image is taken from the file header"); }
            if (!Has(0x00080018)) { if (Valid(mSop)) { Put(0x00080018, mSop); x.Say(Ill.Ids, "The image has no ID", "The image ID is taken from the file header"); } else { Put(0x00080018, NewUid("image", Content())); x.Say(Ill.Ids, "The image has no ID", "The image gets a new ID"); } }
            string series = Str(0x0020000E), study = Str(0x0020000D), who = Raw(0x00100020) + "|" + Raw(0x00100010) + "|" + Raw(0x00100030), when = Raw(0x00080020) + "|" + Raw(0x00080030) + "|" + Raw(0x00080050) + "|" + Raw(0x00200010); int cut = rel.LastIndexOf('\\'); string dir = cut < 0 ? "" : rel.Substring(0, cut).ToUpperInvariant();
            if (study.Length == 0)
            {
                string s = series.Length > 0 && studyOf != null ? studyOf(series) : ""; if (s.Length > 0) { study = s; x.Say(Ill.Ids, "The study ID is missing", "The study ID is taken from other images in the same series"); }
                else { bool clear = Raw(0x00080020).Length > 0 && (Raw(0x00100020).Length > 0 || Raw(0x00080050).Length > 0); study = NewUid("study", who, when, clear ? "" : dir); x.Say(Ill.Ids, "The study ID is missing", clear ? "The study gets a new ID, the same for all its images" : "The study gets a new ID, the same for all images in the folder"); } Put(0x0020000D, study);
            }
            if (series.Length == 0) { string nr = Raw(0x00200011); series = NewUid("series", study, Raw(0x00080060), nr, Raw(0x0008103E), Raw(0x00080031), nr.Length > 0 ? "" : dir); Put(0x0020000E, series); x.Say(Ill.Ids, "The series ID is missing", "The series gets a new ID, the same for all its images"); }
            return true;
        }
        string Raw(uint t) { Bit p = Find(t); if (p == null || p.Len == Undefined && p.New == null) return ""; return (p.New != null ? Tags.Latin.GetString(p.New) : Tags.Latin.GetString(b, p.Val, p.End - p.Val)).Trim('\0', ' '); }

        // ---- the image and what comes after it
        bool Body()
        {
            if (pix == null) { int e = 0; foreach (Bit p in l) if (p.Pos >= 0) e = Math.Max(e, p.End); x.From = e; x.Take = len - e; return true; }
            x.PixelAt = x.From = pix.Val; x.PixelLen = pix.Len; if (pix.Len != Undefined)
            {
                long have = len - pix.Val, end = pix.Val + (long)pix.Len; if (have < pix.Len)
                {
                    if (pix.Len - have == 1) { x.Take = x.PixelTake = have; return true; }   // only the padding, which no program needs
                    long rows = Us(0x00280010) * Frames, line = rows > 0 ? pix.Len / rows : 0, want = Expect(); if (want == 0 || Math.Abs(want - pix.Len) > 1) { x.Ill |= Ill.Cut; x.Detail = Ends2(have); return No2("The size of the image does not fit its tags, so it cannot be filled out"); } if (have < Math.Max(line, 1)) { x.Ill |= Ill.Cut; x.Detail = Ends2(have); return No2("Nothing of the image is left"); }
                    x.Take = x.PixelTake = have; x.Fill = pix.Len - have; int stored = (int)Us(0x00280101); if (Str(0x00280004) == "MONOCHROME1" && Us(0x00280100) == 8 && stored == 8) x.With = 255;
                    Partial(Ends2(have), Mb(x.Fill) + " of " + Mb(pix.Len) + " of the image are missing and are " + (x.With == 0 && Str(0x00280004) == "MONOCHROME1" ? "white" : "black")); return true;
                }
                x.PixelTake = pix.Len; x.Take = len - pix.Val; long good; if (end < len && !After(f, end, len, expl, big, out good)) { x.Take = good - pix.Val; x.Say(Ill.Junk, Mb(len - good) + " after the image do not belong to it", "What is after the image is removed"); } return true;
            }
            return Packed();
        }
        bool No2(string why) { x.Ill |= Ill.Lost; if (first == Kind.CutOff) x.Ill |= Ill.Cut; if (x.Detail.Length == 0) x.Detail = h.Why; x.Why = why; return false; }
        string Ends2(long have) { long all = len - have + pix.Len; return "Ends after " + (all < 100000 ? Num(len) : Mb(len)) + " of " + Mb(all); }
        void Partial(string detail, string what)
        {
            x.Part = true; x.Say(Ill.Cut, detail, "Can be opened, but part of the image is missing"); string old = Raw(0x00204000), note = Mark + ". " + what + ". Filled out by DICOM Migrator."; Bit p = Find(0x00204000); Put(0x00204000, note); if (old.Length > 0) { p = Find(0x00204000); byte[] a = Encoding.ASCII.GetBytes(note + " "), o = Tags.Latin.GetBytes(old); if (a.Length + o.Length < 10240) { byte[] c = new byte[a.Length + o.Length]; a.CopyTo(c, 0); o.CopyTo(c, a.Length); if ((c.Length & 1) == 1) c = Pad(c, 32); p.New = c; } }
            Put(0x00080018, NewUid("part", Str(0x00080018), what, len.ToString(CultureInfo.InvariantCulture)));   // other pixels are another image, and it must never take the place of the whole one
        }
        byte[] Bytes(long at, int count) { byte[] d = new byte[count]; Win.Seek(f, at); if (Win.Read(f, d, 0, count) != count) throw new DmException("The file was changed by another program"); return d; }
        static readonly byte[] close = { 0xFE, 0xFF, 0xDD, 0xE0, 0, 0, 0, 0 }, emptyItem = { 0xFE, 0xFF, 0, 0xE0, 0, 0, 0, 0 };
        bool Packed()
        {
            List<long[]> it = new List<long[]>(); long end; bool cut; if (!Items(f, pix.Val, len, it, out end, out cut)) return No2("The pieces of the compressed image cannot be found");
            if (!cut) { long good; x.PixelTake = end - pix.Val; x.Take = len - pix.Val; if (end < len && !After(f, end, len, true, false, out good)) { x.Take = good - pix.Val; x.Say(Ill.Junk, Mb(len - good) + " after the image do not belong to it", "What is after the image is removed"); } return true; }
            x.Detail = ""; string kind = Family(ts), says = "Ends in the middle of the image"; long frames = Frames; bool torn = it.Count > 0 && it[it.Count - 1][1] < it[it.Count - 1][2]; int whole = it.Count - (torn ? 1 : 0); bool stub = !torn && end < len;   // stub: a few bytes of the next piece
            bool complete = !torn && whole >= 2 && (kind == "rle" ? whole - 1 == frames : Closed(it[whole - 1], kind) && (frames == 1 || whole - 1 == frames)); if (complete) { x.Take = x.PixelTake = end - pix.Val; x.Tail = close; x.Say(Ill.Cut, "Only the mark after the image is missing", "All of the image is there. The mark is added"); return true; }
            if (frames > 1)
            {
                int good = 0; for (int i = 1; i < whole; i++) { if (kind != "rle" && (!Opens(it[i], kind) || !Closed(it[i], kind))) return No2("The pictures in the file are cut in several pieces each, and the last ones are missing"); good++; } if (good == 0) return No2("Not one whole picture is left"); if (good >= frames) return No2("The number of pictures does not fit the tags");
                x.From = it[1][0]; x.PixelAt = -2; x.Take = x.PixelTake = it[good][0] + 8 + it[good][1] - x.From; x.Tail = close; bot = true; Put(0x00280008, good.ToString(CultureInfo.InvariantCulture)); Partial(says, Num(frames - good) + " of " + Num(frames) + " pictures are missing"); x.After = x.After.Replace("part of the image is missing", "only " + Num(good) + " of " + Num(frames) + " pictures are left"); return true;
            }
            // one JPEG picture: the codes that are missing are written, so every program can open it
            if (kind == "jpeg" && it.Count >= 2)
            {
                long sum = 0; for (int i = 1; i < it.Count; i++) sum += it[i][1]; if (sum > 512 << 20) return No2("The image is too large"); byte[] d = new byte[(int)sum]; int at = 0; for (int i = 1; i < it.Count; i++) { byte[] y = Bytes(it[i][0] + 8, (int)it[i][1]); y.CopyTo(d, at); at += y.Length; } int left; byte[] o = JpegEnd.Fill(d, out left); if (o != null) try { Jpg.Decode(o, 0, o.Length, new Frame()); } catch (Exception) { o = null; } if (o == null || left > 99) return No2("The compressed image cannot be opened without its end");
                x.From = pix.Val; x.Take = 0; x.PixelAt = -3; MemoryStream m = new MemoryStream(); m.Write(emptyItem, 0, 8); m.Write(emptyItem, 0, 4); m.Write(BitConverter.GetBytes(o.Length), 0, 4); m.Write(o, 0, o.Length); m.Write(close, 0, 8); x.Tail = m.ToArray(); Partial(says, "About " + left + " percent of the image are missing"); return true;
            }
            return No2("The compressed image cannot be opened without its end");
        }
        bool bot;
        bool Opens(long[] i, string kind) { if (i[1] < 4) return false; byte[] d = Bytes(i[0] + 8, 2); return d[0] == 0xFF && d[1] == (kind == "j2k" ? 0x4F : 0xD8); }
        bool Closed(long[] i, string kind) { if (kind != "jpeg" && kind != "jls" && kind != "j2k" || i[1] < 8) return false; byte[] d = Bytes(i[0] + 8 + i[1] - 6, 6); int k = 6; while (k > 2 && d[k - 1] == 0) k--; return d[k - 2] == 0xFF && d[k - 1] == 0xD9; }

        // ---- the new beginning of the file
        static void W16(Stream s, int v, bool big) { if (big) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); } else { s.WriteByte((byte)v); s.WriteByte((byte)(v >> 8)); } }
        static void W32(Stream s, uint v, bool big) { if (big) { W16(s, (int)(v >> 16), true); W16(s, (int)(v & 0xFFFF), true); } else { W16(s, (int)(v & 0xFFFF), false); W16(s, (int)(v >> 16), false); } }
        static void Start(Stream s, uint tag, string vr, uint size, bool expl, bool big) { W16(s, (int)(tag >> 16), big); W16(s, (int)(tag & 0xFFFF), big); if (!expl) { W32(s, size, big); return; } s.WriteByte((byte)vr[0]); s.WriteByte((byte)vr[1]); if (wide[Code(vr)]) { W16(s, 0, big); W32(s, size, big); } else { if (size > 65534) throw new InvalidDataException(); W16(s, (int)size, big); } }
        static void El(Stream s, uint tag, string vr, byte[] v, bool expl, bool big) { Start(s, tag, vr, (uint)v.Length, expl, big); s.Write(v, 0, v.Length); }
        static byte[] Even(string v) { byte[] d = Encoding.ASCII.GetBytes(v); return (d.Length & 1) == 1 ? Pad(d, 0) : d; }
        void Build()
        {
            MemoryStream o = new MemoryStream(); HashSet<uint> groups = new HashSet<uint>(); bool changed = x.Fill > 0 || x.Tail.Length > 0 || (x.Ill & ~(Ill.Header | Ill.Ext)) != 0; string sop = Str(0x00080018); byte[] key = Encoding.ASCII.GetBytes(sop); x.Sop = Key.New(); x.Sop.Add(key, 0, key.Length); foreach (Bit p in l) if (p.New != null) groups.Add(p.Tag >> 16);
            if (h.HasMeta && !reread && h.Str(0x00020003) == sop && h.Str(0x00020010) == ts) o.Write(b, 0, h.DataStart);
            else
            {
                MemoryStream m = new MemoryStream(); El(m, 0x00020001, "OB", new byte[] { 0, 1 }, true, false); El(m, 0x00020002, "UI", Even(Str(0x00080016)), true, false); El(m, 0x00020003, "UI", Even(sop), true, false); El(m, 0x00020010, "UI", Even(ts), true, false); El(m, 0x00020012, "UI", Even("1.2.826.0.1.3680043.10.1457.1"), true, false);
                byte[] g = m.ToArray(); if (h.HasMeta) o.Write(b, 0, 128); else o.Write(new byte[128], 0, 128); o.Write(new byte[] { 0x44, 0x49, 0x43, 0x4D }, 0, 4); El(o, 0x00020000, "UL", BitConverter.GetBytes((uint)g.Length), true, false); o.Write(g, 0, g.Length);
            }
            foreach (Bit p in l)
            {
                if (p == pix) { if (p.New == null) o.Write(b, p.Pos, p.Val - p.Pos); else Start(o, p.Tag, p.Vr != 0 ? Vr(p.Vr) : "OW", p.Len, expl, big); if (bot) o.Write(emptyItem, 0, 8); continue; }
                if ((p.Tag & 0xFFFF) == 0 && (groups.Contains(p.Tag >> 16) || lost.Count > 0)) { changed = true; continue; }   // the length of the group is no longer right, and nobody needs it
                if (p.New == null) o.Write(b, p.Pos, p.End - p.Pos); else El(o, p.Tag, p.As ?? (p.Vr != 0 ? Vr(p.Vr) : Tags.Vr(p.Tag)), p.New, expl, big);
            }
            if (lost.Count > 0) changed = true; x.Same = !changed; x.Head = o.ToArray(); if (x.PixelAt == -2 || x.PixelAt == -3) x.PixelAt = x.From;
        }

        // ---- writing and proving
        // The new file, complete and read back. Throws when anything is not exactly as it should be
        internal static void Write(NewFile o, SafeFileHandle src, Fix x, Head h, Tray w)
        {
            byte[] buf = w.Buf; int k = 0; Action<byte[], long, int> add = delegate(byte[] d, long at, int c) { while (c > 0) { int m = Math.Min(c, buf.Length - k); Buffer.BlockCopy(d, (int)at, buf, k, m); k += m; at += m; c -= m; if (k == buf.Length) { o.Write(buf, k); k = 0; } } };
            if (x.Whole) { Win.Seek(src, 0); long all = Win.Size(src), done = 0; while (done < all) { k = Win.Read(src, buf, 0, (int)Math.Min(buf.Length, all - done)); if (k == 0) throw new DmException("The file was changed by another program"); o.Write(buf, k); done += k; } if (Win.Size(o.H) != all || !Fs.Equal(src, o.H, buf)) throw new DmException("The check of the new file failed"); return; }
            add(x.Head, 0, x.Head.Length); long left = x.Take; Win.Seek(src, x.From); while (left > 0) { int c = Win.Read(src, buf, k, (int)Math.Min(buf.Length - k, left)); if (c == 0) throw new DmException("The file was changed by another program"); k += c; left -= c; if (k == buf.Length) { o.Write(buf, k); k = 0; } }
            for (left = x.Fill; left > 0; ) { int c = (int)Math.Min(buf.Length - k, left); for (int i = 0; i < c; i++) buf[k + i] = x.With; k += c; left -= c; if (k == buf.Length) { o.Write(buf, k); k = 0; } } add(x.Tail, 0, x.Tail.Length); if (k > 0) o.Write(buf, k);
            // read back
            string no = "The check of the new file failed"; if (Win.Size(o.H) != x.Head.Length + x.Take + x.Fill + x.Tail.Length) throw new DmException("The copy is not complete"); Head y = w.Chk; Win.Seek(o.H, 0); if (y.Load(o.H) != Kind.Ok || y.CheckEnd(o.H) != Kind.Ok) throw new DmException(no + ": " + y.Why);
            if (!y.HasMeta || y.Str(0x00020010) != y.Ts || y.Str(0x00020003) != y.Str(0x00080018) || !Scanner.SopOf(y).Equals(x.Sop) || y.PixelPos < 0 != x.PixelAt < 0 || (x.PixelAt >= 0 && y.PixelLen != x.PixelLen) || Flawed(y) || Extra(y, o.H) || Incomplete(y) != (x.Part || Incomplete(h))) throw new DmException(no);
            if (y.N < x.Head.Length - 16) throw new DmException(no); for (int i = 0, m = Math.Min(y.N, x.Head.Length); i < m; i++) if (y.B[i] != x.Head[i]) throw new DmException(no);
            if (x.PixelAt >= 0 && x.PixelTake > 0 && x.Take > 0) { long at = y.PixelPos + (x.PixelLen == Undefined && x.PixelAt == x.From && x.Tail.Length > 0 && x.Part ? 8 : 0); if (!Fs.Equal(src, x.PixelAt, o.H, at, x.PixelTake, buf)) throw new DmException(no + ": the image is not the same"); }
        }
    }

    // Writes the codes that are missing at the end of a cut off JPEG picture (sequential or lossless, one part), so it has all its lines
    static class JpegEnd
    {
        sealed class Tab { public readonly int[] Min = new int[17], Max = new int[17], Ptr = new int[17]; public byte[] Val; public int Zero = -1, ZeroLen; }
        sealed class Bits
        {
            readonly byte[] b; public int P, Bit; public bool Out; public Bits(byte[] b, int p) { this.b = b; P = p; }
            public int Next() { if (P >= b.Length) { Out = true; return 0; } int v = b[P] >> 7 - Bit & 1; if (b[P] == 255 && (P + 1 >= b.Length || b[P + 1] != 0)) { Out = true; return 0; } if (++Bit == 8) { Bit = 0; P += b[P] == 255 ? 2 : 1; } return v; }
            public int Sym(Tab t) { int c = 0; for (int k = 1; k <= 16; k++) { c = c << 1 | Next(); if (Out) return -1; if (t.Max[k] >= 0 && c <= t.Max[k]) return t.Val[t.Ptr[k] + c - t.Min[k]]; } return -2; }
            public void Skip(int n) { while (n-- > 0) Next(); }
        }
        static Tab Read(byte[] b, ref int a, int e)
        {
            Tab t = new Tab(); int n = 0; if (a + 16 > e) return null; int code = 0, at = 0; for (int k = 1; k <= 16; k++) { int c = b[a + k - 1]; t.Max[k] = -1; if (c > 0) { t.Ptr[k] = at; t.Min[k] = code; code += c; t.Max[k] = code - 1; at += c; } code <<= 1; n += c; } a += 16; if (a + n > e) return null; t.Val = new byte[n]; Buffer.BlockCopy(b, a, t.Val, 0, n); a += n;
            for (int k = 1; k <= 16; k++) if (t.Max[k] >= 0) for (int c = t.Min[k]; c <= t.Max[k]; c++) if (t.Val[t.Ptr[k] + c - t.Min[k]] == 0) { t.Zero = c; t.ZeroLen = k; } return t;
        }
        // null = it cannot be done. left: how much was missing, in percent
        public static byte[] Fill(byte[] b, out int left)
        {
            left = 100; Tab[] dc = new Tab[4], ac = new Tab[4]; int q = 2, ri = 0, sof = 0, w = 0, h = 0, nc = 0; int[] id = new int[4], hs = new int[4], vs = new int[4]; if (b.Length < 100 || b[0] != 255 || b[1] != 0xD8) return null;
            while (true)
            {
                if (q + 4 > b.Length || b[q] != 255) return null; int m = b[q + 1]; if (m == 255) { q++; continue; } int l = b[q + 2] << 8 | b[q + 3], a = q + 4, e = q + 2 + l; if (e > b.Length || l < 2) return null; q = e;
                if (m == 0xC4) while (a < e) { int t = b[a++]; Tab x = Read(b, ref a, e); if (x == null || (t & 15) > 3) return null; if (t >> 4 == 0) dc[t & 3] = x; else ac[t & 3] = x; }
                else if (m == 0xC0 || m == 0xC1 || m == 0xC3) { sof = m; h = b[a + 1] << 8 | b[a + 2]; w = b[a + 3] << 8 | b[a + 4]; nc = b[a + 5]; if (nc != 1 && nc != 3 || h == 0 || w == 0) return null; for (int i = 0; i < nc; i++) { id[i] = b[a + 6 + 3 * i]; hs[i] = b[a + 7 + 3 * i] >> 4; vs[i] = b[a + 7 + 3 * i] & 15; if (nc == 1) hs[0] = vs[0] = 1; if (hs[i] < 1 || vs[i] < 1 || hs[i] > 4 || vs[i] > 4) return null; } }
                else if (m >= 0xC2 && m <= 0xCF && m != 0xC8 && m != 0xCC) return null; else if (m == 0xDD) ri = b[a] << 8 | b[a + 1];
                else if (m == 0xDA)
                {
                    if (sof == 0 || b[a] != nc) return null; List<Tab> d = new List<Tab>(), c = new List<Tab>(); int hm = 1, vm = 1; for (int i = 0; i < nc; i++) { int t = b[a + 2 + 2 * i]; if (b[a + 1 + 2 * i] != id[i]) return null; Tab x = dc[t >> 4 & 3], y = ac[t & 3]; if (x == null || x.Zero < 0 || (sof != 0xC3 && (y == null || y.Zero < 0))) return null; hm = Math.Max(hm, hs[i]); vm = Math.Max(vm, vs[i]); for (int k = 0; k < (sof == 0xC3 ? 1 : hs[i] * vs[i]); k++) { d.Add(x); c.Add(y); } }
                    if (sof == 0xC3 && (hm > 1 || vm > 1)) return null; return Rest(b, q, d.ToArray(), c.ToArray(), sof == 0xC3 ? (long)w * h : (long)((w + 8 * hm - 1) / (8 * hm)) * ((h + 8 * vm - 1) / (8 * vm)), ri, sof == 0xC3, out left);
                }
            }
        }
        static byte[] Rest(byte[] b, int q, Tab[] d, Tab[] c, long all, int ri, bool less, out int left)
        {
            Bits r = new Bits(b, q); long done = 0; int goodP = q, goodBit = 0, rst = 0; left = 100;
            while (done < all)
            {
                if (ri > 0 && done > 0 && done % ri == 0) { if (r.Bit > 0) { r.P += b[Math.Min(r.P, b.Length - 1)] == 255 ? 2 : 1; r.Bit = 0; } while (r.P + 1 < b.Length && b[r.P] == 255 && b[r.P + 1] == 255) r.P++; if (r.P + 2 > b.Length) break; if (b[r.P] != 255 || b[r.P + 1] != 0xD0 + (rst & 7)) return null; r.P += 2; rst++; goodP = r.P; goodBit = 0; }
                for (int i = 0; i < d.Length && !r.Out; i++)
                {
                    int z = r.Sym(d[i]); if (z == -2 || z > 16) return null; if (r.Out) break; if (z < 16) r.Skip(z); if (less) continue;
                    for (int k = 1; k < 64 && !r.Out; k++) { int v = r.Sym(c[i]); if (v == -2) return null; if (r.Out) break; int s = v & 15; if (s == 0) { if (v >> 4 < 15) break; k += 15; continue; } k += v >> 4; if (k > 63) return null; r.Skip(s); }
                }
                if (r.Out) { if (r.P + 1 < b.Length && b[r.P] == 255 && b[r.P + 1] != 0) { if (b[r.P + 1] != 0xD9) return null; } break; } done++; goodP = r.P; goodBit = r.Bit;
            }
            left = (int)Math.Ceiling(100.0 * (all - done) / all); MemoryStream o = new MemoryStream(b.Length + 1024); o.Write(b, 0, goodP); int acc = goodBit > 0 ? b[goodP] >> 8 - goodBit : 0, n = goodBit;
            Action<int, int> put = delegate(int code, int size) { for (int k = size - 1; k >= 0; k--) { acc = acc << 1 | code >> k & 1; if (++n == 8) { o.WriteByte((byte)acc); if (acc == 255) o.WriteByte(0); acc = 0; n = 0; } } }; Action pad = delegate() { while (n > 0) put(1, 1); };
            for (long i = done; i < all; i++) { if (ri > 0 && i > 0 && i % ri == 0 && !(i == done && EndsWithRst(b, goodP))) { pad(); o.WriteByte(255); o.WriteByte((byte)(0xD0 + ((i / ri - 1) & 7))); } for (int k = 0; k < d.Length; k++) { put(d[k].Zero, d[k].ZeroLen); if (!less) put(c[k].Zero, c[k].ZeroLen); } }
            pad(); o.WriteByte(255); o.WriteByte(0xD9); if ((o.Length & 1) == 1) o.WriteByte(0); return o.ToArray();
        }
        static bool EndsWithRst(byte[] b, int p) { return p >= 2 && b[p - 2] == 255 && b[p - 1] >= 0xD0 && b[p - 1] <= 0xD7; }
    }

    // Remembers every repair: from which file, to which file, and exactly what was changed. The original is never touched, unless the user wants that. A repaired file counts only as long as both files are the ones that are written here
    public sealed class Repairs : IDisposable
    {
        const int Altered = 1, Part = 2, Allowed = 4, InPlace = 8, Broken = 16; struct Item { public Key Orig, Copy; public long OPrint, CPrint; public ulong Sum; public int Flags, In, Root; public long At; }
        // Whoever needs both locks takes io first. The other order can make the program stand still, because the list is also saved in the background
        readonly object gate = new object(), io = new object(); FileStream f; Pen now = new Pen(), busy = new Pen(); long end; bool must; readonly List<Item> l = new List<Item>(); readonly KeyMap byOrig = new KeyMap(true), byCopy = new KeyMap(true); readonly HashSet<Key> dirs = new HashSet<Key>(), begun = new HashSet<Key>(), allowed = new HashSet<Key>(); readonly List<string> roots = new List<string>(); public volatile string Problem = ""; long ver; readonly HashSet<int> left = new HashSet<int>();   // left: folders that the user goes on without
        internal static Key Of(string path) { Key k = Key.New(); k.Add(path.ToUpperInvariant()); return k; }
        public Repairs(string file)
        {
            f = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 4096); byte[] b = null; int n; while (f.Position < f.Length)
            {
                long at = f.Position; if (!Pen.Next(f, ref b, out n)) { if (!Pen.Find(f, at + 1)) break; continue; } int p = 0; try { while (p < n) Do(b, ref p, at); } catch (Exception) { } end = f.Position;   // a repair that is forgotten is safe: its file is held and the original comes back in the list
            }
        }
        static string Str(byte[] b, ref int p) { string s = Pack.Get(b, p); p = Pack.Next(b, p); return s; }
        void Do(byte[] b, ref int p, long at)
        {
            int from = p; char op = (char)b[p++]; switch (op)
            {
                case 'F': { Item i = new Item(); i.OPrint = (long)Pen.Get(b, ref p); i.CPrint = (long)Pen.Get(b, ref p); i.Sum = Pen.Get(b, ref p); i.Flags = b[p++]; string a = Str(b, ref p), c = Str(b, ref p); p = Pack.Next(b, Pack.Next(b, p)); i.At = at; i.In = from; Set(i, a, c); break; }
                case 'A': { Key k = Pen.GetKey(b, ref p); if (b[p++] != 0) allowed.Add(k); else allowed.Remove(k); break; }
                case 'X': Remove(Pen.GetKey(b, ref p)); break;
                case 'P': { Key k = Pen.GetKey(b, ref p); long v = (long)Pen.Get(b, ref p); ulong s = Pen.Get(b, ref p); Renew(k, v, s); break; }
                case 'I': begun.Add(Pen.GetKey(b, ref p)); break;
                case 'R': { string s = Str(b, ref p); if (!roots.Contains(s)) roots.Add(s); break; }
                case 'N': { int i = roots.IndexOf(Str(b, ref p)); if (i >= 0) left.Add(i); break; }
                default: throw new InvalidDataException();
            }
        }
        void Set(Item i, string orig, string copy) { i.Root = roots.FindIndex(delegate(string s) { return Win.Inside(copy, s); }); i.Orig = Of(orig); i.Copy = Of(copy); dirs.Add(Of(Win.Parent(orig))); dirs.Add(Of(Win.Parent(copy))); l.Add(i); byOrig.Set(i.Orig, l.Count - 1); byCopy.Set(i.Copy, l.Count - 1); }
        void Remove(Key copy) { byCopy.Remove(copy); }
        void Renew(Key copy, long print, ulong sum) { long i; if (!byCopy.Get(copy, out i)) return; Item x = l[(int)i]; x.CPrint = print; x.Sum = sum; l[(int)i] = x; }
        public int Count { get { lock (gate) return byCopy.Count; } }
        // The folders that repaired files were put in. A scan looks there too
        public string[] Roots { get { lock (gate) return roots.ToArray(); } }
        internal void Root(string s) { s = s.TrimEnd('\\'); lock (gate) { if (roots.Contains(s)) return; roots.Add(s); now.Byte('R'); now.Str(s); must = true; ver++; } }
        // Before an original is replaced: from now on the file may be a repaired one, also if the power fails before Add
        internal void Begin(string path) { Key k = Of(path); lock (gate) { begun.Add(k); now.Byte('I'); now.Key(k); must = true; ver++; } if (!Write(true)) throw new DmException("The list of repairs cannot be saved: " + Problem); }
        internal void Add(string orig, long oprint, string copy, long cprint, ulong sum, bool altered, bool part, bool broken, string detail, string after)
        {
            Item i = new Item(); i.OPrint = oprint; i.CPrint = cprint; i.Sum = sum; i.Flags = (altered ? Altered : 0) | (part ? Part : 0) | (broken ? Broken : 0) | (string.Equals(orig, copy, StringComparison.OrdinalIgnoreCase) ? InPlace : 0); i.At = -1;
            lock (gate) { now.Byte('F'); now.Long((ulong)oprint); now.Long((ulong)cprint); now.Long(sum); now.Byte(i.Flags); now.Str(orig); now.Str(copy); now.Str(detail); now.Str(after); Set(i, orig, copy); must = true; ver++; }
        }
        internal void Allow(Key sop, bool on) { lock (gate) { if (on ? !allowed.Add(sop) : !allowed.Remove(sop)) return; now.Byte('A'); now.Key(sop); now.Byte(on ? 1 : 0); must = true; ver++; } }
        internal void Drop(string copy) { Key k = Of(copy); lock (gate) { Remove(k); now.Byte('X'); now.Key(k); must = true; ver++; } }
        // The repaired file itself was changed by the program (Change tags in Full access)
        internal void Changed(string copy, long print, ulong sum) { Key k = Of(copy); lock (gate) { if (!byCopy.Has(k)) return; Renew(k, print, sum); now.Byte('P'); now.Key(k); now.Long((ulong)print); now.Long(sum); must = true; ver++; } }
        internal ulong SumOf(Rec r) { long i; lock (gate) return byCopy.Get(Of(r.Path), out i) && l[(int)i].CPrint == State.Print(r.Size, r.Time) ? l[(int)i].Sum : 0; }
        // Is the file made by a repair? part: some of the image is missing. here: the original was replaced
        internal bool Told(Rec r, out bool part, out bool here) { long i; part = here = false; lock (gate) { if (!byCopy.Get(Of(r.Path), out i)) return false; part = (l[(int)i].Flags & Part) != 0; here = (l[(int)i].Flags & InPlace) != 0; return true; } }
        // Changes when something in the list does
        internal long Ver { get { lock (gate) return ver; } }
        // Everything that counts now, for the database. See HoldSet
        internal void Tell(List<string[]> fix, List<string> root, List<string> allow, List<string> began)
        {
            Write(false); lock (io) lock (gate)
            {
                root.AddRange(roots); foreach (Key k in allowed) allow.Add(k.ToString()); HashSet<Key> done = new HashSet<Key>(); for (int i = 0; i < l.Count; i++)
                {
                    long c, o; Item x = l[i]; if (!byCopy.Get(x.Copy, out c)) continue; if ((x.Flags & InPlace) != 0) done.Add(x.Copy); if (c != i && !(byOrig.Get(x.Orig, out o) && o == i)) continue; string[] s = Texts(i); if (s == null) throw new DmException("The list of repairs cannot be read"); x = l[i]; Item y = l[(int)c]; fix.Add(new string[] { x.OPrint.ToString(CultureInfo.InvariantCulture), y.CPrint.ToString(CultureInfo.InvariantCulture), y.Sum.ToString(CultureInfo.InvariantCulture), x.Flags.ToString(CultureInfo.InvariantCulture), s[0], s[1], s[2], s[3] });
                }
                foreach (Key k in begun) if (!done.Contains(k)) began.Add(k.ToString());
            }
        }
        internal void Take(HoldSet h)
        {
            foreach (string s in h.Roots) Root(s); foreach (string[] f in h.Fixes) { int g = int.Parse(f[3], CultureInfo.InvariantCulture); Add(f[4], long.Parse(f[0], CultureInfo.InvariantCulture), f[5], long.Parse(f[1], CultureInfo.InvariantCulture), ulong.Parse(f[2], CultureInfo.InvariantCulture), (g & Altered) != 0, (g & Part) != 0, (g & Broken) != 0, f[6], f[7]); if ((g & InPlace) != 0) Mark(Of(f[5])); }
            foreach (string s in h.Allowed) Allow(Key.Parse(s), true); foreach (string s in h.Begun) Mark(Key.Parse(s));
        }
        void Mark(Key k) { lock (gate) { begun.Add(k); now.Byte('I'); now.Key(k); must = true; ver++; } }
        // The original of a repaired file, and its size and time before the repair
        internal bool Source(Rec r, out string orig, out long print) { orig = ""; print = 0; string[] s = About(r.Path); long i; if (s == null) return false; lock (gate) { if (!byCopy.Get(Of(r.Path), out i)) return false; orig = s[0]; print = l[(int)i].OPrint; return true; } }
        // What was done with an original: the repaired file, what was wrong and what was changed. null = it is not repaired
        public string[] Story(string orig) { Write(false); lock (io) lock (gate) { long i; return byOrig.Get(Of(orig), out i) ? Texts((int)i) : null; } }
        // The same, for the repaired file
        public string[] About(string copy) { Write(false); lock (io) lock (gate) { long i; return byCopy.Get(Of(copy), out i) ? Texts((int)i) : null; } }
        internal bool PartOf(string orig) { long i; lock (gate) return byOrig.Get(Of(orig), out i) && (l[(int)i].Flags & Part) != 0; }
        byte[] seen; long seenAt;   // the last part of the file that was read. Rows that follow each other are mostly in the same part
        string[] Texts(int i)
        {
            Item x = l[i]; if (x.At < 0) Where(); x = l[i]; if (x.At < 0) return null; lock (io) { if (f == null) return null; if (seen == null || seenAt != x.At) { byte[] y = null; int n; seen = null; f.Position = x.At; if (!Pen.Next(f, ref y, out n)) return null; seen = y; seenAt = x.At; } byte[] b = seen; int p = x.In + 26; return new string[] { Str(b, ref p), Str(b, ref p), Str(b, ref p), Str(b, ref p) }; }
        }
        // Items that were added since the file was opened get their place in it
        void Where()
        {
            lock (io) { if (f == null) return; int k = 0; f.Position = 0; byte[] b = null; int n; while (f.Position < end) { long at = f.Position; if (!Pen.Next(f, ref b, out n)) { if (!Pen.Find(f, at + 1)) break; continue; } for (int p = 0; p < n; ) { int from = p; char op = (char)b[p++]; if (op == 'F') { p += 25; for (int j = 0; j < 4; j++) p = Pack.Next(b, p); if (k < l.Count) { Item x = l[k]; x.At = at; x.In = from; l[k] = x; } k++; } else if (op == 'A') p += 17; else if (op == 'X' || op == 'I') p += 16; else if (op == 'P') p += 32; else if (op == 'R' || op == 'N') p = Pack.Next(b, p); else break; } } }
        }
        public bool Write(bool hard)
        {
            lock (io)
            {
                if (f == null) return false; try { if (busy.Empty) lock (gate) { Pen x = busy; busy = now; now = x; hard |= must; must = false; } if (!busy.Empty) { busy.Close(); f.Position = end; f.SetLength(end); f.Write(busy.B, 0, busy.N); f.Flush(hard); end += busy.N; busy.Clear(); } Problem = ""; return true; }
                catch (Exception e) { Problem = e.Message; lock (gate) must = true; ver++; return false; }
            }
        }
        public void Dispose() { Write(true); lock (io) if (f != null) { f.Dispose(); f = null; } }

        // After a scan: an original whose repaired file is there steps back for it, and one that has lost it comes back. read: reads the file again
        internal void Settle(List<Rec> all, bool forget, Action<Rec> read)
        {
            HashSet<int> away = new HashSet<int>(); HashSet<Rec> waits = new HashSet<Rec>(); string[] rs = Roots; for (int i = 0; i < rs.Length; i++) if (Win.Look(rs[i]) != 0) lock (gate) { if (forget && left.Add(i)) { now.Byte('N'); now.Str(rs[i]); must = true; ver++; } if (!left.Contains(i)) away.Add(i); }   // forget: the user goes on without the folders that cannot be reached
            const int marks = Rec.Mended | Rec.Altered | Rec.Late; List<string> rt; lock (gate) rt = new List<string>(roots); Dictionary<long, Rec> there = new Dictionary<long, Rec>(); HashSet<long> used = new HashSet<long>(); List<Rec> back = new List<Rec>(), old = new List<Rec>(); lock (gate)
            {
                Folder d = null; bool inside = false, some = false; foreach (Rec r in all)
                {
                    if (r.Is(marks)) r.Change(marks, 0); if (r.D != d) { d = r.D; inside = false; foreach (string s in rt) if (string.Equals(d.Path, s, StringComparison.OrdinalIgnoreCase) || Win.Inside(d.Path, s)) inside = true; some = dirs.Contains(Of(d.Path)); }
                    Kind k = r.Kind; if (some && k != Kind.Repaired) { Key q = Of(r.Path); long i; if (byCopy.Get(q, out i) && l[(int)i].CPrint == State.Print(r.Size, r.Time) && (r.Image || k == Kind.Held)) { Item x = l[(int)i]; there[i] = r; r.Change(marks, Rec.Mended | ((x.Flags & Altered) != 0 ? Rec.Altered : 0) | ((x.Flags & Broken) != 0 ? Rec.Late : 0)); bool hold = (x.Flags & Part) != 0 && !allowed.Contains(r.Sop); if (hold) { r.Kind = Kind.Held; r.Why = PartWhy; r.Set(2, false); } else if (k == Kind.Held) { r.Kind = Kind.Ok; r.Why = null; } old.Add(r); continue; } if (begun.Contains(q)) r.Change(Rec.Altered, Rec.Altered); if (byOrig.Has(q)) old.Add(r); }
                    if (k == Kind.Repaired) { old.Add(r); continue; }
                    if (k == Kind.Held && r.Why == PartWhy && allowed.Contains(r.Sop) && r.M != null) { r.Kind = Kind.Ok; r.Why = null; k = Kind.Ok; }
                    if (inside && (r.Image || k == Kind.Held)) { if (r.Kind != Kind.Held || r.Why != PartWhy) { r.Kind = Kind.Held; r.Why = StrangeWhy; r.Set(2, false); } } else if (k == Kind.Held && (r.Why == StrangeWhy || r.Why == StaleWhy || r.Why == AwayWhy && !byOrig.Has(Of(r.Path)))) back.Add(r);
                }
                List<long> stale = new List<long>(); foreach (Rec r in old) { long i, c; Item x; bool yes = false, wait = false; if (byOrig.Get(Of(r.Path), out i)) { x = l[(int)i]; if ((x.Flags & InPlace) == 0 && byCopy.Get(x.Copy, out c) && there.ContainsKey(c)) { yes = x.OPrint == State.Print(r.Size, r.Time); if (yes) used.Add(c); else stale.Add(c); } else if ((x.Flags & InPlace) == 0 && x.Root >= 0 && away.Contains(x.Root) && byCopy.Has(x.Copy) && x.OPrint == State.Print(r.Size, r.Time)) wait = true; } if (yes) { r.Change(255 | marks | Rec.Flawed | Rec.Whole, 0); r.Kind = Kind.Repaired; r.Why = null; r.M = null; r.Sop = new Key(); } else if (wait && r.Kind != Kind.Repaired) { if (r.Image) { r.Kind = Kind.Held; r.Why = AwayWhy; r.Set(2, false); } } else if (r.Kind == Kind.Repaired || r.Kind == Kind.Held && r.Why == AwayWhy) { back.Add(r); if (wait) waits.Add(r); } }
                foreach (long c in stale) if (!used.Contains(c)) { Rec r = there[c]; r.Change(marks, 0); r.Kind = Kind.Held; r.Why = StaleWhy; r.Set(2, false); }   // the original has been replaced, so the file that was made from the old one is not used
            }
            foreach (Rec r in back) { r.Why = null; r.Change(marks, 0); read(r); if (waits.Contains(r) && r.Image) { r.Kind = Kind.Held; r.Why = AwayWhy; r.Set(2, false); } }
        }
        internal const string PartWhy = "Part of the image is missing and was filled out. It is not sent until you allow it", AwayWhy = "Its repaired file is in a folder that cannot be reached now, so the image is not sent", StaleWhy = "The original has been changed since it was repaired, so this file is not used", StrangeWhy = "This file is not as the repair left it. It is not used. Repair the original again";
    }

    // Jobs that change which files the program uses. Result is the new list, as after a scan
    public abstract class MendJob : FileJob
    {
        protected readonly Catalog cat; protected readonly State st; protected readonly Scanner scan; protected readonly string root; public Catalog Result;
        protected MendJob(Catalog c, State s) { cat = c; st = s; root = c.Root; scan = new Scanner(c.Root, c.Home, false, null); scan.St = s; }   // s: null for files in a folder that is not scanned. Then only the repaired files are made, and Send does not know them
        // The list without the files in gone and with the new ones
        protected void Renew(HashSet<Rec> gone, List<Rec> more, Action before)
        {
            Now = "Updating the list"; if (!st.Safe()) throw new DmException("The list of repairs cannot be saved. " + st.Fixes.Problem); List<Rec> all = new List<Rec>(cat.Files.Count + more.Count); if (gone.Count == 0) all.AddRange(cat.Files); else foreach (Rec r in cat.Files) if (!gone.Contains(r)) all.Add(r); all.AddRange(more);
            scan.Result.Scanned = cat.Scanned; scan.Result.Full = cat.Full; scan.Finish(all, false, Math.Min(16, Speed.Max)); scan.Result.Scanned = cat.Scanned; if (before != null) before(); string s; while (scan.Log.TryDequeue(out s)) Log.Enqueue(s);
            try { scan.Result.Save(); } catch (Exception e) { Log.Enqueue("error|The list of files could not be saved: " + e.Message); } st.Apply(scan.Result); Result = scan.Result; Now = "";
        }
        protected static bool Broken(Kind k) { return k == Kind.CutOff || k == Kind.Damaged || k == Kind.NoAccess || k == Kind.Empty; }
        internal static bool NoExt(string n) { return NoExt(n, ".dcm"); }
        // end: the ending that the user wants. Files that have it, or one of the two usual ones, keep their name
        internal static bool NoExt(string n, string end) { return !n.EndsWith(".dcm", StringComparison.OrdinalIgnoreCase) && !n.EndsWith(".dicom", StringComparison.OrdinalIgnoreCase) && !n.EndsWith(end, StringComparison.OrdinalIgnoreCase); }
        // Series ID -> study ID, where all files agree
        internal static Func<string, string> Studies(Catalog c)
        {
            Dictionary<string, string> d = null; return delegate(string series) { lock (c) if (d == null) { d = new Dictionary<string, string>(StringComparer.Ordinal); foreach (Meta m in c.Metas) { string a = m.Series, b = m.Study, o; if (a.Length == 0 || b.Length == 0) continue; if (d.TryGetValue(a, out o)) { if (o != b) d[a] = ""; } else d[a] = b; } } string s; return d.TryGetValue(series, out s) ? s : ""; };
        }
        // An image that is whole somewhere else does not need a repaired copy
        internal static void Twins(Catalog c, IDictionary<Rec, Fix> l) { Dictionary<Key, List<Fix>> by = new Dictionary<Key, List<Fix>>(); foreach (KeyValuePair<Rec, Fix> k in l) if (k.Value.Can && k.Value.Was.A != 0 && Broken(k.Key.Kind)) { List<Fix> x; if (!by.TryGetValue(k.Value.Was, out x)) by[k.Value.Was] = x = new List<Fix>(); x.Add(k.Value); } if (by.Count > 0) foreach (Rec r in c.Files) { List<Fix> x; if (r.Ok && !r.Is(Rec.Late) && by.TryGetValue(r.Sop, out x)) foreach (Fix f in x) f.Why = "Not needed: the same image is whole in " + r.Path; } }
    }

    // Looks at the files that have something wrong and says what a repair would do with each of them. Changes nothing
    public sealed class LookJob : Job
    {
        readonly Catalog c; readonly List<Rec> l; readonly ConcurrentDictionary<Rec, Fix> found = new ConcurrentDictionary<Rec, Fix>(); public int Most = int.MaxValue; public Dictionary<Rec, Fix> Found = new Dictionary<Rec, Fix>(); public List<Rec> Recs;
        // l: null = everything that can be wrong
        public LookJob(Catalog c, List<Rec> l) { this.c = c; this.l = l; Title = "Looking at damaged files"; }
        public static bool Wanted(Rec r) { switch (r.Kind) { case Kind.CutOff: case Kind.Damaged: case Kind.NoAccess: case Kind.Empty: case Kind.Repaired: case Kind.Held: return true; case Kind.Ok: return !r.Dup && (r.NoMeta || r.Flaw || r.NoExt && !r.Mend); } return false; }
        // What is known without opening the file. null = it must be read
        public static Fix Simple(Rec r)
        {
            if (r.Kind == Kind.Ok && !r.Flaw) { Fix x = new Fix(); if (r.NoMeta) { x.Say(Ill.Header, "The file has no DICOM file header", "The header is added"); if (r.Changed) x.Why = "Not needed: the corrected copy of this image has a header"; } if (r.NoExt) x.Say(Ill.Ext, "", "The name gets .dcm at the end"); return x; }
            if (r.Kind == Kind.NoAccess || r.Kind == Kind.Empty) { Fix x = new Fix(); x.Ill = Ill.Lost; x.Detail = r.Why ?? r.What; x.Why = r.Kind == Kind.Empty ? "There is nothing in the file" : "The file cannot be read. Scan again when it can"; return x; } return null;
        }
        protected override void Run()
        {
            Recs = (l ?? c.Files).FindAll(Wanted); List<Rec> read = Recs.FindAll(delegate(Rec r) { return Simple(r) == null && r.Kind != Kind.Repaired && r.Kind != Kind.Held; }); if (read.Count > Most) { read = read.OrderBy(delegate(Rec r) { return r.Ok ? 1 : 0; }).Take(Most).ToList(); } Total = read.Count; Func<string, string> of = MendJob.Studies(c); int next = -1;
            All(Math.Min(Speed.Max, 16), delegate(int t) { Head h = new Head(); int i; while ((i = Interlocked.Increment(ref next)) < read.Count && Hold()) { Rec r = read[i]; Fix x; int e; try { using (SafeFileHandle f = Win.OpenRead(r.Path, out e)) { if (f.IsInvalid) throw new DmException(Win.Text(e)); x = Medic.Look(f, h, EditJob.Rel(c.Root, r.Path), MendJob.NoExt(r.Name), of); } } catch (Exception y) { x = new Fix(); x.Ill = Ill.Lost; x.Detail = r.Why ?? r.What; x.Why = y.Message; } found[r] = x; Interlocked.Increment(ref Done); } });
            Found = new Dictionary<Rec, Fix>(found); if (!Stop) MendJob.Twins(c, Found);
        }
    }

    // Repairs files. The repaired files are saved in a folder of their own, or take the place of the originals, which are then saved first
    public sealed class RepairJob : MendJob
    {
        readonly List<Rec> files; readonly string target, originals; readonly bool inPlace; public long Made, Skipped, Already, Parts; Room here, there; readonly ConcurrentDictionary<Rec, Fix> looked = new ConcurrentDictionary<Rec, Fix>(); readonly ConcurrentQueue<Rec> made = new ConcurrentQueue<Rec>(), gone = new ConcurrentQueue<Rec>(), sent = new ConcurrentQueue<Rec>(); Func<string, string> studyOf; readonly Dictionary<Key, List<Rec>> twins = new Dictionary<Key, List<Rec>>(); readonly HashSet<Rec> no = new HashSet<Rec>();
        public string End = ".dcm";   // added last in names that have no DICOM ending. Nothing is cut away
        // The files where the user has seen that the patient ID or the name changes. Others that need it are left as they are. null = all may be changed
        public HashSet<Rec> Asks;
        public readonly ConcurrentDictionary<string, long> Reasons = new ConcurrentDictionary<string, long>();   // why files were not repaired
        // target: where repaired files go. originals: where originals are saved when inPlace is true
        public RepairJob(Catalog c, State s, List<Rec> files, string target, bool inPlace, string originals) : base(c, s) { this.files = new List<Rec>(files); this.target = target; this.inPlace = inPlace; this.originals = originals ?? ""; Total = files.Count; Title = "Repairing files"; }
        protected override void Run()
        {
            string to = inPlace ? originals : target; if (inPlace) Allow("Changing originals"); else Outside(root, target); Win.ForgetFolders(); Win.MakeDir(to); if (Fs.SameFolder(root, to)) throw new DmException("Choose another folder. The files are in this one."); if (inPlace) Origin.Set(originals, root, this); else if (st != null) st.Fixes.Root(target);
            if (inPlace && st == null) throw new DmException("The originals can only be changed in the DICOM folder"); if (st != null && !st.Safe()) throw new DmException("Nothing was repaired, because the list of repairs cannot be saved. " + st.Problem + st.Fixes.Problem); here = new Room(this, root); there = new Room(this, to); Watch(root, to); studyOf = Studies(cat); Now = "Looking at damaged files";
            // damaged images that are whole somewhere else are left out
            List<Rec> bad = files.FindAll(delegate(Rec r) { return Broken(r.Kind); }); if (bad.Count > 0) { LookJob j = new LookJob(cat, bad); j.Start(); while (!j.Join(100)) if (Stop) j.Stop = true; foreach (KeyValuePair<Rec, Fix> k in j.Found) if (k.Value.Why.StartsWith("Not needed", StringComparison.Ordinal)) looked[k.Key] = k.Value; }
            // files with exactly the same content share one repaired file
            HashSet<Rec> mine = new HashSet<Rec>(files); if (cat.Dups > 0) { HashSet<Key> ids = new HashSet<Key>(); foreach (Rec r in files) if (r.Ok) ids.Add(r.Sop); foreach (Rec r in cat.Files) if (r.Ok && r.Dup && ids.Contains(r.Sop)) { List<Rec> x; if (!twins.TryGetValue(r.Sop, out x)) twins[r.Sop] = x = new List<Rec>(); x.Add(r); } if (twins.Count > 0) { List<Rec> main = new List<Rec>(); foreach (Rec r in cat.Files) if (r.Ok && !r.Dup && twins.ContainsKey(r.Sop) && !mine.Contains(r)) main.Add(r); files.RemoveAll(delegate(Rec r) { return r.Ok && r.Dup; }); files.AddRange(main); if (inPlace) foreach (List<Rec> x in twins.Values) files.AddRange(x); Total = files.Count; } }
            Now = ""; Exception end = null; try { Each(files, Math.Min(16, Speed.Max), delegate() { return Interlocked.Read(ref Bytes) + Interlocked.Read(ref Done) * 20000.0; }, One, null); } catch (Exception e) { end = e; } foreach (KeyValuePair<string, long> k in Reasons.OrderByDescending(delegate(KeyValuePair<string, long> x) { return x.Value; }).Take(20)) Log.Enqueue("warn|" + k.Value.ToString("N0", CultureInfo.InvariantCulture) + (k.Value == 1 ? " file was" : " files were") + " not repaired. " + k.Key);
            if (made.Count > 0) { List<Rec> l = new List<Rec>(made); Renew(new HashSet<Rec>(gone), l, delegate() { foreach (Rec r in sent) if (r.Ok && !r.Dup) st.Sent(r, "repair"); }); } if (end != null) throw new DmException(end.Message);   // what was repaired before the error is in the list
        }
        void Leave(string why) { Interlocked.Increment(ref Skipped); int i = why.IndexOf(": ", StringComparison.Ordinal); if (why.StartsWith("Not needed", StringComparison.Ordinal) && i > 0) why = "The same image is whole in another file, or already has a header"; Reasons.AddOrUpdate(why, 1, delegate(string s, long n) { return n + 1; }); }
        void One(Rec r, Tray w)
        {
            if (r.Kind == Kind.Repaired || r.Kind == Kind.Held || r.Is(Rec.Mended) && !r.Flaw) { Interlocked.Increment(ref Already); return; } Fix x; if (looked.TryGetValue(r, out x)) { Leave(x.Why); return; } string p = r.Path; int e; Info was, now; ulong sum = 0; string dst; List<Rec> same = null; twins.TryGetValue(r.Sop, out same); bool ok = r.Ok, before = st != null && ok && !r.Kept && r.Sent && st.SentAs(r);
            using (SafeFileHandle src = Win.OpenRead(p, out e))
            {
                if (src.IsInvalid) throw new DmException(Win.Text(e)); if (!Fs.Get(src, out was)) throw new DmException("The file cannot be read"); if (was.Size != r.Size || was.Written != r.Time) throw new DmException("The file has changed since the scan. Scan again first"); x = Medic.Look(src, w.H, EditJob.Rel(root, p), !inPlace && NoExt(r.Name, End), studyOf);
                if (x.Ill == Ill.None && inPlace && NoExt(r.Name, End)) { Rename(r, p); return; } if (x.Ill == Ill.None) { Interlocked.Increment(ref Already); return; } if (!x.Can) { Leave(x.Why); return; } if (x.Ask && Asks != null && !Asks.Contains(r)) { Leave("The patient ID or the name would change. Look at the old and the new value first"); return; } if (st != null && ok && r.Changed && x.Same && (x.Ill & Ill.Header) != 0) { Leave("Not needed: the corrected copy has a header"); return; }
                long size = x.Whole ? was.Size : x.Head.Length + x.Take + x.Fill + x.Tail.Length; if (inPlace)
                {
                    here.Take(size); string saved = Win.Join(originals, EditJob.Rel(root, p)); using (NewFile n = new NewFile(Fs.Tmp(p, ".dmnew"), size))
                    {
                        n.Hash = new Hash64(); Medic.Write(n, src, x, w.H, w); n.Basic(was, false); Win.Flush(n.H); Editor.Backup(p, src, was, w.H, saved, w, there); st.Fixes.Begin(p); src.Dispose(); if (Fs.Stat(p, out now) != 0 || now.Numbered != was.Numbered || (was.Numbered && !now.Same(was)) || !now.Unchanged(was)) throw new DmException("The file was changed by another program"); n.Name(p, true); sum = n.Hash.Value;
                    }
                    dst = p; same = null;
                }
                else
                {
                    there.Take(size); dst = Win.Join(target, EditJob.Rel(root, p)) + (NoExt(r.Name, End) ? End : ""); Win.MakeDir(Win.Parent(dst)); using (NewFile n = new NewFile(Fs.Tmp(dst, ".dmtmp"), size))
                    {
                        n.Hash = new Hash64(); Medic.Write(n, src, x, w.H, w); n.Basic(was, x.Whole); sum = n.Hash.Value; if (Fs.Stat(p, out now) != 0 || !now.Unchanged(was)) throw new DmException("The file was changed by another program");
                        for (int nr = 1; ; nr++) { string c = Fs.NumberedPath(dst, nr); if (n.TryName(c, false)) { dst = c; break; } using (SafeFileHandle o = Win.OpenRead(c, out e)) if (!o.IsInvalid && Fs.Equal(n.H, o, w.Buf)) { dst = c; break; } if (nr > 9999) throw new DmException("No free name was found: " + dst); }
                    }
                }
            }
            x.After = x.After.Replace("gets .dcm at", "gets " + End + " at"); if (Fs.Stat(dst, out now) != 0) throw new DmException("The repaired file is gone"); if (st == null) { Count(x, p, now); return; }
            st.Fixes.Add(p, State.Print(r.Size, r.Time), dst, State.Print(now.Size, now.Written), sum, !x.Same, x.Part, !ok, x.Detail, x.After);
            if (same != null) foreach (Rec t in same) { bool eq; using (SafeFileHandle a = Win.OpenRead(p, out e)) using (SafeFileHandle b = Win.OpenRead(t.Path, out e)) eq = !a.IsInvalid && !b.IsInvalid && Fs.Equal(a, b, w.Buf); if (eq) st.Fixes.Add(t.Path, State.Print(t.Size, t.Time), dst, State.Print(now.Size, now.Written), sum, !x.Same, x.Part, false, x.Detail, x.After); }
            Rec y = scan.ReadNew(dst, now.Size, now.Written); if (y.Kind != Kind.Ok && y.Kind != Kind.Held) throw new DmException("The check of the repaired file failed: " + y.Why); made.Enqueue(y); if (inPlace) gone.Enqueue(r); if (before && x.Same) sent.Enqueue(y); if (st.WhyNeed(y) == Loaded.SpoiledWhy) st.NeedDone(y); Count(x, p, now);
        }
        void Count(Fix x, string p, Info now) { if (x.Part) Interlocked.Increment(ref Parts); Interlocked.Add(ref Bytes, now.Size); if (Interlocked.Increment(ref Made) <= 1000) Log.Enqueue("info|" + p + ": " + x.After); }
        // Only the name changes, so everything that is known about the image stays true
        void Rename(Rec r, string p)
        {
            for (int nr = 1; ; nr++) { string to = Fs.NumberedPath(p + End, nr); int e = Fs.Move(p, to, false); if (e == 80 || e == 183) continue; if (e != 0) throw new DmException(Win.Text(e)); Rec y = scan.ReadNew(to, r.Size, r.Time); made.Enqueue(y); gone.Enqueue(r); if (Interlocked.Increment(ref Made) <= 1000) Log.Enqueue("info|" + p + ": The new name is " + y.Name); return; }
        }
    }

    // The user decides if images that are not complete may be sent
    public sealed class AllowJob : MendJob
    {
        readonly List<Rec> l; readonly bool on; public AllowJob(Catalog c, State s, List<Rec> l, bool on) : base(c, s) { this.l = l; this.on = on; Total = l.Count; Title = on ? "Allowing images that are not complete" : "Holding images that are not complete"; }
        protected override void Run() { foreach (Rec r in l) { if ((r.Kind == Kind.Held && r.Why == Repairs.PartWhy || r.Is(Rec.Mended)) && r.Sop.A != 0) st.Fixes.Allow(r.Sop, on); Done++; } Renew(new HashSet<Rec>(), new List<Rec>(), null); }
    }

    // Takes repairs back: the repaired files are deleted and the originals are used again. Only files that are exactly as the repair left them are deleted
    public sealed class UndoRepair : MendJob
    {
        readonly List<Rec> l; public UndoRepair(Catalog c, State s, List<Rec> l) : base(c, s) { this.l = l; Total = l.Count; Title = "Taking back repairs"; }
        protected override void Run()
        {
            Dictionary<string, Rec> by = new Dictionary<string, Rec>(StringComparer.OrdinalIgnoreCase); foreach (Rec r in cat.Files) if (r.Is(Rec.Mended)) by[r.Path] = r; HashSet<Rec> gone = new HashSet<Rec>(); foreach (Rec r in l)
            {
                if (!Hold()) break; string[] s = st.Fixes.Story(r.Path); Rec y; Info i; if (r.Kind != Kind.Repaired || s == null) { Done++; continue; } if (!by.TryGetValue(s[1], out y)) { Fail(r.Path, "The repaired file is not in the list"); Done++; continue; }
                if (Fs.Stat(s[1], out i) == 0 && i.Size == y.Size && i.Written == y.Time) { int e = Win.Delete(s[1]); if (e != 0 && e != 2) { Fail(s[1], Win.Text(e)); Done++; continue; } } else if (Win.Exists(s[1])) { Fail(s[1], "The file was changed after the repair, so it is left where it is"); Done++; continue; } st.Fixes.Drop(s[1]); gone.Add(y); Done++;
            }
            Renew(gone, new List<Rec>(), null);
        }
    }

    // What the page says about each file. what: 0 to repair, 1 cannot be repaired, 2 repaired, 3 images that are not complete
    public sealed class RepairText : ListText
    {
        readonly int what; readonly Dictionary<Rec, Fix> found; readonly Repairs st; readonly string end; internal RepairText(int what, Dictionary<Rec, Fix> found, Repairs st, string end) { this.what = what; this.found = found; this.st = st; this.end = end; }
        // null = the file has not been read yet, because there are so many
        internal static Fix Of(Rec r, Dictionary<Rec, Fix> found) { Fix x; return found.TryGetValue(r, out x) ? x : LookJob.Simple(r); }
        static bool Part(Rec r) { return r.Why == Repairs.PartWhy; }
        public override string Kind(Rec r)
        {
            if (what == 2) return st != null && st.PartOf(r.Path) ? "Repaired, not complete" : "Repaired"; if (what == 3) return r.Ok ? "May be sent" : (Part(r) ? "Not sent" : "Not used"); Fix x = Of(r, found); if (x != null) return x.Problem; return r.Kind == Dm.Kind.CutOff ? "Cut off" : "Damaged tags";
        }
        public override string Detail(Rec r)
        {
            if (what == 2) { string[] s = Story(r); return s == null ? "" : (s[2].Length > 0 ? s[2] : "No " + end + " in the name"); } if (what == 3 && !r.Ok && !Part(r)) return r.Why ?? ""; if (what == 3) { string[] s = st == null ? null : st.About(r.Path); return s == null ? "" : s[2]; } Fix x = Of(r, found); return x != null ? x.Detail : (r.Why ?? "Something in the tags can be repaired");
        }
        string[] Story(Rec r) { return st == null ? null : st.Story(r.Path); }
        public override string Extra(Rec r)
        {
            if (what == 2) { string[] s = Story(r); return s == null ? "" : s[3]; } if (what == 3) { if (!r.Ok && !Part(r)) return ""; string[] s = st == null ? null : st.About(r.Path); return s == null ? "" : s[3]; } Fix x = Of(r, found); if (x == null) return "Is read when it is repaired"; return what == 1 ? x.Why : (end == ".dcm" ? x.After : x.After.Replace("gets .dcm at", "gets " + end + " at"));
        }
        public override bool Fixed(Rec r) { return what == 1 || (what == 2 && r.Kind != Dm.Kind.Repaired) || (what == 3 && !r.Ok && !Part(r)); }
    }

    // Makes the four lists of the page. Only damaged files are read, and at most Most of them
    public sealed class RepairLists : Job
    {
        readonly Catalog c; readonly State st; readonly string end; public const int Most = 20000; public readonly PickList[] Lists = new PickList[4]; public int NameOnly, Unread; public string Folder = ""; public readonly HashSet<Rec> Asks = new HashSet<Rec>(); /* the patient ID or the name would change: never ticked from the start */ public HashSet<Rec> Only;   // Only: tick just these. Folder: where the repaired files are, so that the short path can be shown
        public RepairLists(Catalog c, State st, string end) { this.c = c; this.st = st; this.end = end; Title = "Looking at damaged files"; }
        static bool Name(Fix x) { return x != null && x.Ill == Ill.Ext; }
        protected override void Run()
        {
            LookJob j = new LookJob(c, null); j.Most = Most; j.Start(); while (!j.Join(50)) { Done = j.Done; Total = j.Total; if (Stop) j.Stop = true; } if (Stop) return; if (j.Error.Length > 0) throw new DmException(j.Error); List<Rec>[] l = { new List<Rec>(), new List<Rec>(), new List<Rec>(), new List<Rec>() }; Repairs f = st == null ? null : st.Fixes;
            foreach (Rec r in c.Files)
            {
                Kind k = r.Kind; if (r.Mend) { bool part, here; if (f != null && f.Told(r, out part, out here)) { if (here) l[2].Add(r); if (part) l[3].Add(r); } if (!r.Flaw) continue; } if (k == Kind.Repaired) { l[2].Add(r); continue; } if (k == Kind.Held) { l[3].Add(r); continue; } if (!LookJob.Wanted(r)) continue; Fix x = RepairText.Of(r, j.Found); if (x == null) { Unread++; l[0].Add(r); continue; }
                if (x.Ill == Ill.None || (Name(x) && !MendJob.NoExt(r.Name, end)) || (st != null && r.Ok && r.Changed && x.Same && (x.Ill & Ill.Header) != 0)) continue;   // the last one: the corrected copy has a header already
                if (x.Can) { if (Name(x)) NameOnly++; if (x.Ask) Asks.Add(r); l[0].Add(r); } else if (!r.Ok || r.Flaw) l[1].Add(r);
            }
            for (int i = 0; i < 4; i++) Lists[i] = new PickList(l[i], i == 3 && Folder.Length > 0 ? Folder : c.Root, new RepairText(i, j.Found, f, end)); Lists[0].Tick(delegate(Rec r) { return Asks.Contains(r) ? false : Only != null ? Only.Contains(r) : !Name(RepairText.Of(r, j.Found)); }, true); Lists[3].Tick(delegate(Rec r) { return !r.Ok; }, true);
        }
    }

    // Reads the files in a folder that is not the DICOM folder, so they can be repaired without a scan. Nothing is saved
    public sealed class FolderJob : Job
    {
        readonly string dir; public Catalog Result; public FolderJob(string dir) { this.dir = dir; Title = "Reading files"; }
        protected override void Run()
        {
            List<Rec> found = new List<Rec>(); Now = "Listing the files"; foreach (string p in Files.Tree(dir, delegate() { return Stop; })) { found.Add(TreeJob.Of(p)); Total = found.Count; } Now = ""; Scanner s = new Scanner(dir, "", false, null); Rec[] got = new Rec[found.Count]; int next = -1;
            All(Math.Min(Speed.Max, 32), delegate(int t) { int i; while ((i = Interlocked.Increment(ref next)) < found.Count && Hold()) { Rec r = found[i]; Info x; string p = r.Path; if (Fs.Stat(p, out x) == 0) got[i] = s.ReadNew(p, x.Size, x.Written); Interlocked.Increment(ref Done); } }); if (Stop) return; s.Finish(new List<Rec>(got.Where(delegate(Rec r) { return r != null; })), false, 8); s.Result.Scanned = DateTime.Now; Result = s.Result;
        }
    }
}
