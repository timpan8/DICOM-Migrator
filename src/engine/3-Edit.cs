namespace Dm
{
    // One change of one tag
    public sealed class Rule
    {
        public uint Tag; public string How = "set"; public string Value = "", Find = ""; public Dictionary<string, string> Map;   // set, empty, replace, prefix, suffix, trim, map, copy, and those of Anon: code, year, strip
        // From: the tag that is copied. If...: only in files where another tag (or the same) has this value. Set: rules that belong together. "anon" is always done last
        internal bool Named;   // the clinic name from the page Clinics. Conditions still see the name that the file has
        public uint From, IfTag; public string IfHow = "", IfText = "", Set = "";
        public static readonly string[] Ifs = { "", "has", "is", "starts", "not", "empty", "filled" };
        public static Rule Make(uint tag, string how, string find, string value) { Rule r = new Rule(); r.Tag = tag; r.How = how; r.Find = find; r.Value = value; return r; }
        public static Rule MakeMap(uint tag, System.Collections.IDictionary d) { Rule r = new Rule(); r.Tag = tag; r.How = "map"; r.Map = new Dictionary<string, string>(StringComparer.Ordinal); foreach (System.Collections.DictionaryEntry e in d) r.Map[(string)e.Key] = (string)e.Value; return r; }
        // Is the value the same whatever was there before?
        public bool Whole { get { return IfTag == 0 && (How == "set" || How == "empty"); } }
        // Everything that the rule does, as text
        public string Id
        {
            get
            {
                StringBuilder s = new StringBuilder(); s.Append(Tag).Append('|').Append(How).Append('|').Append(Find).Append('|').Append(Value).Append('\n'); if (IfTag != 0 || From != 0) s.Append("if ").Append(IfTag).Append('|').Append(IfHow).Append('|').Append(IfText).Append("|from ").Append(From).Append('\n');
                if (Map != null) foreach (string k in Map.Keys.OrderBy(delegate(string x) { return x; }, StringComparer.Ordinal)) s.Append(k).Append('>').Append(Map[k]).Append('\n'); return s.ToString();
            }
        }
        // at gives the value of a tag as it is now, after the rules before this one. Capital letters make no difference in the condition
        public bool Hits(Func<uint, string> at)
        {
            if (IfTag == 0) return true; string v = at(IfTag) ?? ""; switch (IfHow) { case "has": return v.IndexOf(IfText, StringComparison.OrdinalIgnoreCase) >= 0; case "is": return v.Equals(IfText, StringComparison.OrdinalIgnoreCase); case "starts": return v.StartsWith(IfText, StringComparison.OrdinalIgnoreCase); case "not": return v.IndexOf(IfText, StringComparison.OrdinalIgnoreCase) < 0; case "empty": return v.Length == 0; case "filled": return v.Length > 0; }
            throw new DmException("The condition is not known: " + IfHow);
        }
        public string Apply(string v, Func<uint, string> at, Func<uint, string> when = null)
        {
            if (!Hits(when ?? at)) return v; if (How == "copy") { string x = at(From) ?? ""; return x.Length == 0 ? v : x; }   // nothing to copy: the old value is kept
            if (How == "code" || How == "year") return Anon.Apply(this, v, at); return Apply(v);
        }
        public string Apply(string v)
        {
            switch (How)
            {
                case "set": return Value; case "empty": return ""; case "replace": return Find.Length == 0 ? v : v.Replace(Find, Value); case "prefix": return v.Length == 0 || v.StartsWith(Value) ? v : Value + v; case "suffix": return v.Length == 0 || v.EndsWith(Value) ? v : v + Value;
                case "trim": return System.Text.RegularExpressions.Regex.Replace(v, @"\s+", " ").Trim(); case "map": { string x; return Map.TryGetValue(v, out x) ? x : v; }
            }
            return v;
        }
    }
    public sealed class Change { public uint Tag; public string Old, New; internal string In; internal Rule By; internal byte[] Raw; public RuleSum Sum; public bool Gone; public string TagText { get { return Tags.Show(Tag); } } public string Name { get { string n = Tags.Name(Tag); return n.Length > 0 ? n : Tags.Show(Tag); } } public string File { get; set; } public string OldText { get { return Old; } } public string NewText { get { return New; } } }   // Gone: the whole tag is taken away. Raw: the whole tag as it is written, for a sequence that has been cleaned. By: the last rule that changed it, In: the value that rule got

    public static class Editor
    {
        static bool High(Head h, int i) { El e = h.E[i]; for (int k = e.Val; k < e.End; k++) if (h.B[k] > 126) return true; return false; }
        static string Cs(Head h) { int i = h.Find(0x00080005); return i < 0 ? "" : Encoding.ASCII.GetString(h.B, h.E[i].Val, (int)h.E[i].Len).Trim(' ', '\0'); }
        // Plain ISO 646 has no letters beyond A-Z, so the file can be given a real character set
        static bool NoCs(string cs) { return cs.Length == 0 || cs == "ISO_IR 6" || cs == "ISO 2022 IR 6"; }
        public static List<Change> Plan(Head h, List<Rule> rules, out string error)
        {
            error = ""; List<Change> o = new List<Change>(); Func<uint, string> at = delegate(uint t) { foreach (Change x in o) if (x.Tag == t) return x.New; return h.Str(t); };
            bool named = false; Func<uint, string> when = delegate(uint t) { return named && t == 0x00080080 ? h.Str(t) : at(t); };
            foreach (Rule r in rules)
            {
                if (r.How == "strip") { error = Anon.Strip(h, r, o); if (error.Length > 0) return o; continue; }
                int i = h.Find(r.Tag); string vr = i >= 0 ? h.VrOf(i) : Tags.Vr(r.Tag); Change c = o.Find(delegate(Change x) { return x.Tag == r.Tag; }); string old = i >= 0 ? h.At(i) : "", now = c == null ? old : c.New, v = r.Apply(now, at, when) ?? ""; if (r.Tag == 0x00080080) named = r.Named;
                if (i < 0 && v.Length == 0) continue; if (v == now) continue; if (Tags.Locked(r.Tag, vr)) { error = Tags.Show(r.Tag) + " cannot be changed"; return o; }
                string bad = Tags.Check(r.Tag, vr, v); if (bad.Length > 0) { error = bad; return o; }
                if (v.IndexOf('\uFFFD') >= 0) { error = "The characters in " + Tags.Show(r.Tag) + " cannot be read with the character set of the file"; return o; }
                if (c == null && i >= 0 && (r.How == "replace" || r.How == "prefix" || r.How == "suffix" || r.How == "trim") && High(h, i))
                {
                    // Part of the old text is kept, so it must have been understood completely
                    byte[] b = h.Charset().GetBytes(old); El e = h.E[i]; int p = e.Val, q = e.End; while (q > p && (h.B[q - 1] == 0 || h.B[q - 1] == 32)) q--; while (p < q && (h.B[p] == 0 || h.B[p] == 32)) p++; bool same = b.Length == q - p; for (int k = 0; same && k < b.Length; k++) same = b[k] == h.B[p + k];
                    if (!same) { error = "The characters in " + Tags.Show(r.Tag) + " cannot be read with the character set of the file"; return o; }
                }
                if (c == null) { c = new Change(); c.Tag = r.Tag; c.Old = old; o.Add(c); } c.In = now; c.By = r; c.New = v; if (v.Length > 0) { c.Gone = false; c.Raw = null; }
            }
            o.RemoveAll(delegate(Change x) { return x.Old == x.New && !x.Gone; }); return o;
        }
        static void W16(Stream s, int v, bool big) { if (big) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); } else { s.WriteByte((byte)v); s.WriteByte((byte)(v >> 8)); } }
        static void W32(Stream s, uint v, bool big) { if (big) { W16(s, (int)(v >> 16), true); W16(s, (int)(v & 0xFFFF), true); } else { W16(s, (int)(v & 0xFFFF), false); W16(s, (int)(v >> 16), false); } }
        static void WriteEl(Stream s, uint tag, string vr, byte[] v, bool expl, bool big)
        {
            W16(s, (int)(tag >> 16), big); W16(s, (int)(tag & 0xFFFF), big); if (!expl) { W32(s, (uint)v.Length, big); s.Write(v, 0, v.Length); return; }
            bool wide = vr == "UT" || vr == "UC" || vr == "UR" || vr == "OB" || vr == "UN"; if (!wide && v.Length > 65534) throw new DmException("The value is too long for " + Tags.Show(tag));
            s.WriteByte((byte)vr[0]); s.WriteByte((byte)vr[1]); if (wide) { W16(s, 0, big); W32(s, (uint)v.Length, big); } else W16(s, v.Length, big); s.Write(v, 0, v.Length);
        }
        static byte[] Bytes(string v, string vr, Encoding e) { byte[] b = e.GetBytes(v); if ((b.Length & 1) == 1) { Array.Resize(ref b, b.Length + 1); b[b.Length - 1] = (byte)(vr == "UI" ? 0 : 32); } return b; }
        // The new beginning of the data: everything before the image. Untouched tags are copied byte by byte.
        // For compressed (deflated) files it is the beginning of the data after unpacking
        public static byte[] Build(Head h, List<Change> ch)
        {
            Encoding enc = h.Charset(); string setCs = null; bool ascii = true;
            foreach (Change c in ch) foreach (char x in c.New) if (x > 126) ascii = false;
            if (!ascii)
            {
                string cs = Cs(h); bool none = NoCs(cs); if (none) { setCs = "ISO_IR 100"; enc = Tags.Latin; }
                else
                {
                    if (cs.IndexOf('\\') >= 0) throw new DmException("The file uses several character sets. Only plain letters can be written");
                    if (!h.KnownCharset || (enc.CodePage == 28591 && !cs.EndsWith("IR 100", StringComparison.Ordinal))) throw new DmException("The character set " + cs + " is not known. Only plain letters can be written");
                    if (cs.EndsWith("IR 87", StringComparison.Ordinal) || cs.EndsWith("IR 149", StringComparison.Ordinal)) throw new DmException("The character set " + cs + " needs codes between the letters. Only plain letters can be written");
                }
                foreach (Change c in ch)
                {
                    byte[] b = enc.GetBytes(c.New); if (enc.GetString(b) != c.New || c.New.IndexOf('\uFFFD') >= 0 || (cs.EndsWith("IR 13", StringComparison.Ordinal) && b.Length != c.New.Length)) throw new DmException("The " + c.New.Length + " characters for " + Tags.Show(c.Tag) + " " + Tags.Name(c.Tag) + (none ? " do not fit ISO 8859-1" : " do not fit the character set of the file"));
                }
            }
            Dictionary<uint, byte[]> raw = null; List<Change> all = ch; if (ch.Exists(delegate(Change c) { return c.Raw != null; })) { raw = new Dictionary<uint, byte[]>(); foreach (Change c in ch) if (c.Raw != null) raw[c.Tag] = c.Raw; ch = ch.FindAll(delegate(Change c) { return c.Raw == null; }); }
            SortedDictionary<uint, string> add = new SortedDictionary<uint, string>(); Dictionary<uint, string> put = new Dictionary<uint, string>(); HashSet<uint> gone = new HashSet<uint>(); foreach (Change c in ch) if (c.Gone) gone.Add(c.Tag); else put[c.Tag] = c.New; if (setCs != null) put[0x00080005] = setCs;
            HashSet<uint> groups = new HashSet<uint>(); foreach (KeyValuePair<uint, string> k in put) { groups.Add(k.Key >> 16); if (h.Find(k.Key) < 0) add[k.Key] = k.Value; } foreach (uint t in gone) groups.Add(t >> 16); if (raw != null) foreach (uint t in raw.Keys) groups.Add(t >> 16); int end = BodyStart(h); HashSet<uint> done = new HashSet<uint>();
            using (MemoryStream s = new MemoryStream(end + 512))
            {
                int from = 0; if (!h.Deflated && h.DataStart > 0 && IsAnon(all)) { byte[] m = Meta2(h.B, h.HasMeta ? 132 : 0, h.DataStart); s.Write(m, 0, m.Length); from = h.DataStart; }
                for (int i = 0; i < h.Count; i++)
                {
                    El e = h.E[i]; if (e.Tag >> 16 < 8 && e.Pos < h.DataStart) continue; if (e.Pos >= end) break;
                    while (add.Count > 0) { uint t = add.Keys.First(); if (t >= e.Tag) break; s.Write(h.B, from, e.Pos - from); from = e.Pos; New(s, h, t, add[t], enc); add.Remove(t); }
                    string v; if (((e.Tag & 0xFFFF) == 0 && groups.Contains(e.Tag >> 16)) || e.Tag == 0x00080001) { s.Write(h.B, from, e.Pos - from); from = e.End; }   // the old length of the group is no longer right and is optional
                    else if (gone.Contains(e.Tag)) { s.Write(h.B, from, e.Pos - from); from = e.End; }
                    else if (raw != null && raw.ContainsKey(e.Tag)) { s.Write(h.B, from, e.Pos - from); from = e.End; if (done.Add(e.Tag)) s.Write(raw[e.Tag], 0, raw[e.Tag].Length); }
                    else if (put.TryGetValue(e.Tag, out v)) { s.Write(h.B, from, e.Pos - from); from = e.End; if (done.Add(e.Tag)) { string vr = h.VrOf(i); if (vr == "UN") vr = "LO"; WriteEl(s, e.Tag, vr, Bytes(v, vr, enc), h.Explicit, h.Big); } }   // a tag that is there twice is written once
                }
                s.Write(h.B, from, end - from); foreach (KeyValuePair<uint, string> k in add) New(s, h, k.Key, k.Value, enc); return s.ToArray();
            }
        }
        // An anonymised file gets an empty beginning, and a file header without what programs may have written there themselves. Gives how much of the old file is done
        static bool IsAnon(List<Change> ch) { return ch != null && ch.Exists(delegate(Change c) { return c.By != null && c.By.Set == "anon"; }); }
        static byte[] Meta2(byte[] b, int top, int end)
        {
            MemoryStream m = new MemoryStream(); int len = -1, p = top;
            while (p + 8 <= end) { int e = b[p + 2] | b[p + 3] << 8; string vr = Encoding.ASCII.GetString(b, p + 4, 2); bool wide = vr == "OB" || vr == "UN" || vr == "OW" || vr == "SQ" || vr == "UT"; long n = wide ? 12L + BitConverter.ToUInt32(b, p + 8) : 8L + BitConverter.ToUInt16(b, p + 6); if (p + n > end) throw new DmException("The file header is damaged"); if (e == 0 && n == 12) len = (int)m.Length + 8; if (e < 4 || e == 0x10 || e == 0x12) m.Write(b, p, (int)n); p += (int)n; }
            byte[] o = m.ToArray(); if (len >= 0) { uint n = (uint)(o.Length - len - 4); for (int i = 0; i < 4; i++) o[len + i] = (byte)(n >> 8 * i); } byte[] all = new byte[top + o.Length]; if (top > 0) Buffer.BlockCopy(b, 128, all, 128, 4); Buffer.BlockCopy(o, 0, all, top, o.Length); return all;
        }
        static void New(Stream s, Head h, uint t, string v, Encoding enc) { string vr = Tags.Vr(t); if (vr == "UN") vr = "LO"; WriteEl(s, t, vr, Bytes(v, vr, enc), h.Explicit, h.Big); }
        public static int BodyStart(Head h) { return h.Count > 0 && h.E[h.Count - 1].Tag >> 16 == 0x7FE0 ? h.E[h.Count - 1].Pos : (h.Count > 0 ? h.E[h.Count - 1].End : h.DataStart); }
        // Header for a file that has none
        public static byte[] MetaHeader(Head h)
        {
            MemoryStream m = new MemoryStream(); WriteEl(m, 0x00020001, "OB", new byte[] { 0, 1 }, true, false); WriteEl(m, 0x00020002, "UI", Bytes(h.Str(0x00080016), "UI", Encoding.ASCII), true, false); WriteEl(m, 0x00020003, "UI", Bytes(h.Str(0x00080018), "UI", Encoding.ASCII), true, false); WriteEl(m, 0x00020010, "UI", Bytes(h.Ts, "UI", Encoding.ASCII), true, false); WriteEl(m, 0x00020012, "UI", Bytes("1.2.826.0.1.3680043.10.1457.1", "UI", Encoding.ASCII), true, false);
            byte[] b = m.ToArray(); MemoryStream o = new MemoryStream(); o.Write(new byte[128], 0, 128); o.Write(Encoding.ASCII.GetBytes("DICM"), 0, 4); WriteEl(o, 0x00020000, "UL", BitConverter.GetBytes((uint)b.Length), true, false); o.Write(b, 0, b.Length); return o.ToArray();
        }
        // Deflated files: the whole data is unpacked, changed and packed again. want = the data that must come out when it is read back
        internal static byte[] Pack(SafeFileHandle src, Head h, byte[] head, long body, bool anon, out byte[] want)
        {
            long len = Win.Size(src); if (len > 256 << 20) throw new DmException("The compressed file is too large to change"); byte[] raw = new byte[len]; Win.Seek(src, 0); if (Win.Read(src, raw, 0, raw.Length) != raw.Length) throw new DmException("The file is cut off");
            int p = raw.Length > 132 && raw[128] == 0x44 && raw[129] == 0x49 && raw[130] == 0x43 && raw[131] == 0x4D ? 132 : 0;
            while (p + 12 <= raw.Length && raw[p] == 2 && raw[p + 1] == 0) { string vr = Encoding.ASCII.GetString(raw, p + 4, 2); long n = vr == "OB" || vr == "UN" || vr == "OW" || vr == "SQ" || vr == "UT" ? 12L + BitConverter.ToUInt32(raw, p + 8) : 8L + BitConverter.ToUInt16(raw, p + 6); if (p + n > raw.Length) throw new DmException("The file header is damaged"); p += (int)n; }
            MemoryStream all = new MemoryStream(); all.Write(head, 0, head.Length); byte[] b = new byte[1 << 16]; long at = 0; int g;
            using (DeflateStream d = new DeflateStream(new MemoryStream(raw, p, raw.Length - p), CompressionMode.Decompress)) while ((g = d.Read(b, 0, b.Length)) > 0) { for (int i = 0; i < g && at + i < h.N && at + i < body; i++) if (b[i] != h.B[at + i]) throw new DmException("The compressed file cannot be changed"); int skip = (int)Math.Max(0, Math.Min(g, body - at)); all.Write(b, skip, g - skip); at += g; if (all.Length > 1 << 30) throw new DmException("The compressed file is too large to change"); }
            want = all.ToArray(); MemoryStream o = new MemoryStream(); if (anon && p > 0) { byte[] m = Meta2(raw, raw[0] == 2 && raw[1] == 0 && !(raw[128] == 0x44 && raw[129] == 0x49 && raw[130] == 0x43 && raw[131] == 0x4D) ? 0 : 132, p); o.Write(m, 0, m.Length); } else o.Write(raw, 0, p); using (DeflateStream d = new DeflateStream(o, CompressionMode.Compress, true)) d.Write(want, 0, want.Length); if ((o.Length & 1) == 1) o.WriteByte(0); return o.ToArray();
        }
        // Head + the rest of the source from body, to a new file that has no name yet. Then it is read back and checked
        internal static void Fill(NewFile n, SafeFileHandle src, Head h, byte[] head, long body, List<Change> check, Tray w)
        {
            byte[] buf = w.Buf; int k = 0; byte[] want = null, all = head; long end = Win.Size(src); bool packed = h.Deflated; if (packed) { all = Pack(src, h, head, body, IsAnon(check), out want); body = end; }
            if (all.Length < buf.Length) { Buffer.BlockCopy(all, 0, buf, 0, all.Length); k = all.Length; } else n.Write(all, all.Length);
            if (!packed && body < h.N) { int c = (int)Math.Min(h.N - body, buf.Length - k); Buffer.BlockCopy(h.B, (int)body, buf, k, c); k += c; body += c; }   // already read together with the tags
            if (body < end) { Win.Seek(src, body); while (body < end) { int c = Win.Read(src, buf, k, (int)Math.Min(buf.Length - k, end - body)); if (c == 0) throw new DmException("The file was changed by another program"); k += c; body += c; if (k == buf.Length) { n.Write(buf, k); k = 0; } } }
            if (k > 0) n.Write(buf, k); if (Win.Size(n.H) != n.Size) throw new DmException("The copy is not complete");
            Head x = w.Chk; Win.Seek(n.H, 0); if (x.Load(n.H) != Kind.Ok) throw new DmException("The check of the new file failed: " + x.Why); byte[] got = packed ? want : head;
            if (packed ? x.N > want.Length || !x.Deflated : x.N < head.Length) throw new DmException("The check of the new file failed"); for (int i = 0, m = Math.Min(x.N, got.Length); i < m; i++) if (x.B[i] != got[i]) throw new DmException("The check of the new file failed");
            if (x.PixelPos >= 0 != h.PixelPos >= 0 || x.PixelLen != h.PixelLen || !Scanner.SopOf(x).Equals(Scanner.SopOf(h))) throw new DmException("The check of the new file failed");
            if (check != null) foreach (Change c in check) { int hits = 0; for (int i = 0; i < x.Count; i++) if (x.E[i].Tag == c.Tag) hits++; if (c.Gone ? hits != 0 : hits != 1 || c.Raw == null && x.Str(c.Tag) != c.New.Trim(' ')) throw new DmException("The check of the new file failed: " + Tags.Show(c.Tag)); }
        }
        // Writes head + the rest of the source from bodyAt to a new file, then checks it. The target appears first when it is complete
        public static void WriteFile(string src, string dst, byte[] head, long bodyAt, byte[] buf, List<Change> check)
        {
            Win.MakeDir(Win.Parent(dst)); int err; using (Tray w = new Tray()) using (SafeFileHandle a = Win.OpenRead(src, out err)) { if (a.IsInvalid) throw new DmException(Win.Text(err)); if (w.H.Load(a) != Kind.Ok) throw new DmException(w.H.Why); using (NewFile n = new NewFile(Fs.Tmp(dst, ".dmtmp"), head.Length + w.H.FileLen - bodyAt)) { Fill(n, a, w.H, head, bodyAt, check, w); n.Name(dst, true); } }
        }

        // ---- saved originals. The first one has the same name as the file, later ones for other images get .v2.dmorig and so on
        internal static string Version(string saved, int nr) { return nr == 1 ? saved : saved + ".v" + nr + ".dmorig"; }
        internal static string Unversion(string p) { if (!p.EndsWith(".dmorig", StringComparison.Ordinal)) return p; int i = p.LastIndexOf(".v", p.Length - 7, StringComparison.Ordinal); return i < 0 ? p : p.Substring(0, i); }
        // True when both are the same image: same ID and exactly the same image data. Only the tags may differ
        internal static bool SameImage(SafeFileHandle a, Head h, SafeFileHandle b, Head x, Tray w)
        {
            if (h.Count == 0 || x.Count == 0) return false; Key k = Scanner.SopOf(h); if (k.A == 0 || !k.Equals(Scanner.SopOf(x)) || h.Deflated != x.Deflated) return false; int p = BodyStart(h), q = BodyStart(x);
            if (h.Deflated) { if (h.N != h.FileLen || x.N != x.FileLen || h.N - p != x.N - q) return false; for (int i = 0; i < h.N - p; i++) if (h.B[p + i] != x.B[q + i]) return false; return true; }
            return h.FileLen - p == x.FileLen - q && Fs.Equal(a, p, b, q, h.FileLen - p, w.Buf);
        }
        // The original has another name for sure: a link or a copy that was made here, or a file with a number of its own
        internal static void Backup(string p, SafeFileHandle src, Info was, Head h, string saved, Tray w, Room room)
        {
            Win.MakeDir(Win.Parent(saved));
            for (int nr = 1; nr < 1000; nr++)
            {
                string to = Version(saved, nr); int e; Info t;
                if (!Win.Exists(to))
                {
                    e = was.Numbered ? Fs.Link(to, p) : 17;   // without file numbers it cannot be proven what a link points to, so the original is copied
                    if (e == 0) { if (Fs.Stat(to, out t) == 0 && t.Same(was) && t.Unchanged(was)) return; if (t.Links > 1) Win.Delete(to); throw new DmException("The file was changed by another program"); }   // same disk: the saved name points to the original itself, so nothing has to be copied
                    if (e != 80 && e != 183) { room.Take(h.FileLen); if (Fs.CopyFile(p, to, false, true, false, w)) return; }
                }
                using (SafeFileHandle b = Win.OpenRead(to, out e))
                {
                    if (b.IsInvalid) throw new DmException(Win.Text(e) + ": " + to); if (!Fs.Get(b, out t)) throw new DmException("The saved original cannot be read: " + to);
                    if (t.Same(was)) { string x = Win.Real(p), y = Win.Real(to); if (t.Links > 1 && x.Length > 0 && y.Length > 0 && !x.Equals(y, StringComparison.OrdinalIgnoreCase)) return; throw new DmException("The original would be overwritten"); }
                    if (!was.Numbered && Fs.Equal(src, b, w.Buf)) continue;   // it could be the original itself under another name
                    Kind k = w.Chk.Load(b); if (k == Kind.Ok && SameImage(src, h, b, w.Chk, w)) return;   // an original that is already saved is never replaced
                }
            }
            throw new DmException("The original could not be saved");
        }
        // Overwrites p. The new file is complete and on the disk, then the original is saved, then the new file takes the name in one step
        internal static ulong Overwrite(string p, SafeFileHandle src, Head h, byte[] head, long body, List<Change> check, string saved, Tray w, Room here, Room there)
        {
            Info was, now; if (!Fs.Get(src, out was)) throw new DmException("The file cannot be read"); if (string.Equals(p, saved, StringComparison.OrdinalIgnoreCase)) throw new DmException("The original would be overwritten"); here.Take(head.Length + h.FileLen - body);
            using (NewFile n = new NewFile(Fs.Tmp(p, ".dmnew"), head.Length + h.FileLen - body))
            {
                n.Hash = new Hash64(); Fill(n, src, h, head, body, check, w); n.Basic(was, false); Win.Flush(n.H); Backup(p, src, was, h, saved, w, there); src.Dispose();
                if (Fs.Stat(p, out now) != 0 || now.Numbered != was.Numbered || (was.Numbered && !now.Same(was)) || !now.Unchanged(was)) throw new DmException("The file was changed by another program"); n.Name(p, true); return n.Hash.Value;
            }
        }
    }

    // Remembers in the folder with saved originals which folder they came from, so they are never put into another archive
    static class Origin
    {
        internal const string Name = ".dmroot";
        static bool Is(string a, string b) { a = a.TrimEnd('\\'); b = b.TrimEnd('\\'); if (a.Equals(b, StringComparison.OrdinalIgnoreCase) || Win.Unc(a).Equals(Win.Unc(b), StringComparison.OrdinalIgnoreCase)) return true; Info x, y; return Fs.Stat(Win.Real(a), out x) == 0 && Fs.Stat(Win.Real(b), out y) == 0 && x.Same(y); }
        // 0 = nothing is written there, 1 = they came from root, 2 = from another folder
        internal static int Check(string saved, string root, out string from)
        {
            from = ""; string f = Win.Join(saved, Name); int e; using (SafeFileHandle h = Win.OpenRead(f, out e)) { if (h.IsInvalid) { if (e == 2 || e == 3) return 0; throw new DmException(Win.Text(e) + ": " + f); } byte[] b = new byte[65536]; int n = Win.Read(h, b, 0, b.Length); string[] l = Encoding.UTF8.GetString(b, 0, n).Split('\n'); if (l.Length < 3 || l[0] != "1" || l[1].Length < 2) return 0; from = l[1]; for (int i = 1; i < l.Length - 1; i++) if (l[i].Length > 1 && Is(l[i], root)) return 1; return 2; }
        }
        internal static void Set(string saved, string root, Job job)
        {
            string from; int k = Check(saved, root, out from); if (k == 1) return; bool any = false; int e = Win.List(saved, delegate(FindData x) { if (x.Name != Name && x.Name != Name + ".dmtmp" && x.Name != "." && x.Name != "..") any = true; }); if (e != 0) throw new DmException(Win.Text(e) + ": " + saved);
            if (any && k == 2) throw new DmException("Originals from another folder are saved here: " + from + ". Put them back first, or choose another folder");
            if (any) { job.Log.Enqueue("warn|It is not known which folder the older originals came from. They are only put back on files with the same ID: " + saved); return; }
            byte[] b = Encoding.UTF8.GetBytes("1\n" + root + "\n" + Win.Unc(root) + "\n" + Win.Real(root) + "\n"); string f = Win.Join(saved, Name); using (NewFile n = new NewFile(f + ".dmtmp", 0)) { n.Write(b, b.Length); Win.Flush(n.H); n.Name(f, true); }
        }
    }

    // What was typed for one image. Part: the copy also has changes by hand that were never saved, so it cannot be made again. Signs: the runs whose values are in here
    sealed class Values
    {
        public bool Part; public readonly List<string> Signs = new List<string>(); public readonly List<Rule> Rules = new List<Rule>();
        public static Values Parse(string s)
        {
            Values v = new Values(); v.Part = s[0] == 'p'; int p = 1; while (s[p] != '|') { v.Signs.Add(s.Substring(p, 8)); p += 8; } p++;
            while (p < s.Length) { uint tag = Convert.ToUInt32(s.Substring(p, 8), 16); int c = s.IndexOf(':', p + 8), n = int.Parse(s.Substring(p + 8, c - p - 8), System.Globalization.CultureInfo.InvariantCulture); v.Rules.Add(Rule.Make(tag, "set", "", s.Substring(c + 1, n))); p = c + 1 + n; } return v;
        }
        public override string ToString() { StringBuilder b = new StringBuilder(Part ? "p" : "w"); foreach (string x in Signs) b.Append(x); b.Append('|'); foreach (Rule r in Rules) b.Append(r.Tag.ToString("x8")).Append(r.Value.Length).Append(':').Append(r.Value); return b.ToString(); }
        public void Remove(List<Rule> l) { Rules.RemoveAll(delegate(Rule x) { return l.Exists(delegate(Rule n) { return n.Tag == x.Tag; }); }); }
        public void Add(List<Rule> l, string sign) { foreach (Rule n in l) { Rule r = n; Rules.RemoveAll(delegate(Rule x) { return x.Tag == r.Tag; }); Rules.Add(Rule.Make(r.Tag, "set", "", r.How == "empty" ? "" : r.Value ?? "")); } if (!Signs.Contains(sign)) { Signs.Add(sign); if (Signs.Count > 8) Signs.RemoveAt(0); } }
    }

    // The values that were typed in the tag editor, one list for each image. They are on the disk before the copy is made, so a copy can always be made again from the original
    public sealed class TypedList
    {
        readonly Journal j; readonly object gate = new object(); readonly KeyMap map = new KeyMap(true); readonly List<string> texts = new List<string>(); readonly Dictionary<string, int> ids = new Dictionary<string, int>(StringComparer.Ordinal); readonly HashSet<Key> former = new HashSet<Key>(); Key id; int count; bool gone;
        internal TypedList(string file)
        {
            j = new Journal(file); try
            {
                long lines = 0; j.Read(delegate(char op, Key k, string text, string path, long at, long n, long m) { lines++; if (op == 'V') { if (n == 1) { if (id.A != 0) former.Add(id); id = k; } else former.Add(k); } else if (op == 'N') Keep(k, text); });
                if (!j.Damaged && lines > 2L * map.Count + 100000) try { Renew(); } catch (Exception) { }   // without room for a shorter file the old one is used as it is
            }
            catch (Exception) { j.Dispose(); throw; }
        }
        static bool Full(string s) { return s.IndexOf(':') >= 0; }
        void Keep(Key k, string s) { long o; if (map.Get(k, out o) && Full(texts[(int)o])) count--; int i; if (!ids.TryGetValue(s, out i)) { ids[s] = i = texts.Count; texts.Add(s); } map.Set(k, i); if (Full(s)) count++; }
        void Renew() { Key old = id, fresh = id.A == 0 ? id : New(); j.Renew(delegate(Journal.Putter put) { foreach (Key k in former) put('V', k, "", "", 0, 0); if (old.A != 0) { put('V', old, "", "", 0, 0); put('V', fresh, "", "", 1, 0); } foreach (KeyValuePair<Key, long> k in map.All()) put('N', k.Key, texts[(int)k.Value], "", 0, 0); }); if (old.A != 0) former.Add(old); id = fresh; }
        static Key New() { int p = 0; Key k = Pen.GetKey(Guid.NewGuid().ToByteArray(), ref p); if (k.A == 0) k.A = 1; return k; }
        // Images with typed values
        public int Count { get { lock (gate) return count; } }
        public bool Has(Key k) { long i; lock (gate) return map.Get(k, out i) && Full(texts[(int)i]); }
        internal string Text(Key k) { long i; lock (gate) return map.Get(k, out i) ? texts[(int)i] : ""; }
        internal Values Get(Key k) { string s = Text(k); return s.Length == 0 ? null : Values.Parse(s); }
        internal void Set(Key k, string s) { lock (gate) { if (Text(k) == s) return; if (id.A == 0) { id = New(); j.Add('V', id, "", "", 1, true); } Keep(k, s); j.Add('N', k, s, "", 0, true); } }
        internal Key Id { get { lock (gate) return id; } } internal long OnDisk { get { return j.OnDisk; } }
        internal bool Write(bool hard) { return j.Write(hard); }
        // Is this the list that the list of corrections knows, and is it as long as it was?
        internal void Known(Key k, long n) { if (k.A != 0) gone = !(k.Equals(id) ? j.Length >= n : former.Contains(k)); }
        internal bool Broken { get { return gone || j.Damaged; } }
        internal string Problem { get { return gone ? "The list of typed values (typed.dat) is missing or not complete, so some values from the tag editor may be forgotten" : j.Damaged ? "The list of typed values is damaged (typed.dat), so some values from the tag editor may be forgotten" : j.Problem; } }
        // Go on with what could be read. Nobody knows if that is the newest, so no copy is made again from it alone: the copies that are there are kept
        internal void Accept() { lock (gate) { if (!j.Write(true)) throw new DmException(j.Problem); if (j.Damaged) j.Aside(); List<Key> l = new List<Key>(); foreach (KeyValuePair<Key, long> k in map.All()) l.Add(k.Key); foreach (Key k in l) Keep(k, "p" + Text(k).Substring(1)); if (id.A == 0) id = New(); Renew(); gone = false; } }
        internal void Dispose() { j.Dispose(); }
    }

    // Changes tags in many files. Copies to another folder, or overwrites after the original has been saved.
    // Before the work starts every image that may have to be changed is marked with State.Need. The mark goes away when the copy is safely on the disk
    // or the image is proven right, so a stop, a crash or an error never lets the uncorrected original be sent
    public sealed class EditJob : FileJob
    {
        public readonly ConcurrentQueue<Change> Sample = new ConcurrentQueue<Change>(); readonly List<Rec> files; readonly List<Rule> common; readonly Dictionary<string, List<Rule>> by = new Dictionary<string, List<Rule>>(StringComparer.Ordinal); readonly string root, target; readonly bool over, dry; bool ask; public long Changed, Need, Already; public readonly ConcurrentQueue<Rec> Edited = new ConcurrentQueue<Rec>(); readonly State state; readonly ConcurrentDictionary<string, bool> dirs = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase); readonly ConcurrentDictionary<Meta, bool> right = new ConcurrentDictionary<Meta, bool>(); readonly string hash; string sign { get { return (Typed ? " @" : " #") + hash; } } volatile string broken = ""; Room here, there;
        // True: an image that already has a changed copy is changed from that copy, so earlier corrections are kept.
        // False = start over from the originals: images that no rule matches lose their earlier copy
        public bool KeepEarlier = true;
        // True when the rules are all corrections that are saved. Then every copy is made from the original with them and the typed values, never from an earlier copy, and the marks of earlier corrections that were not finished go away too
        public bool AllRules;
        // True: every copy is read completely and compared, for "Check the result". Otherwise that is done for images that had an unfinished correction
        public bool CheckAll;
        const int Had = 1 << 23;   // mark in Rec during the job: a correction was not finished before it began
        public const string NeedText = "A correction is not finished";
        // What a test run found out about every rule. null for the clinic names, which are counted together
        public readonly Dictionary<Rule, RuleSum> Sums = new Dictionary<Rule, RuleSum>(); public readonly RuleSum Names = new RuleSum(null);
        // Rules that are done after the typed values: an anonymised image stays anonymised when something is typed in it
        public List<Rule> Last;
        // From Prep. All images are marked when it is used, so from then on only finished copies can be sent
        public string Hide;
        // Every change is written here with the old and the new value
        public ChangeBook Book; internal string Root { get { return root; } }
        // target: where copies go, or where originals are saved when over = true
        public EditJob(List<Rec> files, List<Rule> common, Dictionary<string, string> clinic, string root, string target, bool over, bool dry, State state)
        {
            this.files = files; this.common = common; this.root = root; this.target = target; this.over = over; this.dry = dry; this.state = state; Total = files.Count; Title = dry ? "Test run" : (over ? "Overwriting files" : "Saving copies"); StringBuilder s = new StringBuilder();
            foreach (Rule r in common) { s.Append(r.Id); if (dry) Sums[r] = new RuleSum(r); }
            if (clinic != null) foreach (string k in clinic.Keys.OrderBy(delegate(string x) { return x; }, StringComparer.Ordinal)) { List<Rule> l = new List<Rule>(); Rule c = Rule.Make(0x00080080, "set", "", clinic[k]); c.Named = true; l.Add(c); if (dry) Sums[c] = Names; l.AddRange(common); by[k] = l; s.Append(k).Append('=').Append(clinic[k]).Append('\n'); }
            byte[] b = Encoding.UTF8.GetBytes(s.ToString()); Key id = Key.New(); id.Add(b, 0, b.Length); hash = (id.B & 0xFFFFFFFF).ToString("x8");
        }
        // After a scan: marks the images that match the rules and are neither changed nor already right, so they are not sent before they are corrected.
        // Nothing is written to the images. Changed = how many need it
        public static EditJob FindNeed(List<Rec> files, List<Rule> rules, Dictionary<string, string> clinic, string root, State state) { if (state == null) throw new ArgumentNullException("state"); EditJob j = new EditJob(files, rules, clinic, root, "", false, true, state); j.ask = true; j.Title = "Looking for images to correct"; return j; }
        // The files that are new or different since an earlier scan
        public static List<Rec> NewSince(Catalog before, List<Rec> files) { if (before == null) return files; HashSet<Key> old = new HashSet<Key>(); foreach (Rec r in before.Files) old.Add(Print(r)); return files.FindAll(delegate(Rec r) { return !old.Contains(Print(r)); }); }
        static Key Print(Rec r) { byte[] b = Encoding.Unicode.GetBytes(r.Path.ToUpperInvariant() + "|" + r.Size + "|" + r.Time); Key k = Key.New(); k.Add(b, 0, b.Length); return k; }
        public static string Rel(string root, string path) { string r = root.TrimEnd('\\') + "\\"; return path.StartsWith(r, StringComparison.OrdinalIgnoreCase) ? path.Substring(r.Length) : path.Substring(path.StartsWith(@"\\") ? 2 : 3); }
        // The same files, with the records of the scan where there are any. Only those can be registered for sending
        public static List<Rec> Scanned(Catalog c, List<Rec> files)
        {
            if (c == null) return files; HashSet<string> dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (Rec r in files) dirs.Add(r.Dir); Dictionary<string, Rec> by = new Dictionary<string, Rec>(StringComparer.OrdinalIgnoreCase); foreach (Rec r in c.Files) if (r.Ok && dirs.Contains(r.Dir)) by[r.Path] = r;
            return files.ConvertAll(delegate(Rec r) { Rec x; return by.TryGetValue(r.Path, out x) ? x : r; });
        }
        List<Rule> Rules(Rec r) { List<Rule> l; return by.Count > 0 && r.M != null && by.TryGetValue(r.M.Place, out l) ? l : common; }
        // Files that were not scanned are never sent. A duplicate never changes what is known about the image with the same ID
        bool Known(Rec r) { return state != null && r.Ok && r.Sop.A != 0 && !r.Dup; }
        // True when the values from the scan already show that no rule changes the image, so it does not have to be marked first
        bool Right(Rec r, List<Rule> l)
        {
            if (r.Changed || r.M == null) return false; bool ok; if (right.TryGetValue(r.M, out ok)) return ok; string[] v = r.M.V; bool miss = false; Func<uint, string> at = delegate(uint t) { int k = Array.IndexOf(Meta.T, t); if (k < 0) { miss = true; return ""; } return v[k] ?? ""; }; ok = true;
            foreach (Rule x in l) { int i = Array.IndexOf(Meta.T, x.Tag); if (i < 0 || x.How == "trim" || x.How == "strip" || x.Apply(v[i] ?? "", at) != (v[i] ?? "") || miss) { ok = false; break; } } right[r.M] = ok; return ok;
        }
        // The rules are values that were typed for these images. They are saved for each image before it is touched, and win over the rules from then on
        public bool Typed;
        // Forgets the typed values of these images. Only when the user has chosen that
        public bool DropTyped;
        // Copies without a checksum, from an older version, that had to be trusted
        public long Unproven;
        bool Keeps { get { return KeepEarlier && !DropTyped; } }
        static readonly System.Text.RegularExpressions.Regex marks = new System.Text.RegularExpressions.Regex(" [#@][0-9a-f]{8}(?= |$)"), hands = new System.Text.RegularExpressions.Regex(" @([0-9a-f]{8})(?= |$)");
        // The reason why an image waits, without the marks that are only for the program
        public static string Plain(string why) { return marks.Replace(why ?? "", ""); }
        // Images whose copy was changed by hand before typed values were saved. They cannot be made again without losing that, so the user has to choose
        public static List<Rec> Unsaved(State state, List<Rec> files) { return files.FindAll(delegate(Rec r) { return r.Ok && !r.Dup && r.Changed && Lone(state, r, state.Typed.Get(r.Sop)); }); }
        static bool Lone(State state, Rec r, Values t) { return r.Changed && (t == null || t.Part) && state.ByHand(r); }
        // What was typed for the image, null = nothing is known
        Values Of(Rec r) { if (DropTyped) return null; Values t = state.Typed.Get(r.Sop); if (dry && Typed && !over) { if (t == null) t = new Values(); t.Add(common, sign.Substring(2)); } return t; }
        List<Rule> All(Rec r, Values t)
        {
            List<Rule> l = Rules(r); if (t == null || t.Rules.Count == 0) return l; if (Typed) { if (Last == null || Last.Count == 0) return t.Rules; l = new List<Rule>(t.Rules); l.AddRange(Last); return l; }
            List<Rule> o = l.FindAll(delegate(Rule x) { return x.Set != "anon"; }); o.AddRange(t.Rules); o.AddRange(l.FindAll(delegate(Rule x) { return x.Set == "anon"; })); return o;
        }
        // Saves the typed values, or that there are none. before: what to go back to when a value does not fit in the image
        readonly Dictionary<Key, string> before = new Dictionary<Key, string>();
        void SaveTyped()
        {
            if (Typed) foreach (Rule x in common) if (x.How != "set" && x.How != "empty") throw new DmException("Only whole values can be typed");
            if (!Typed && Keeps) return; foreach (Rec r in files)
            {
                if (Stop) break; if (!Known(r)) continue; string old = state.Typed.Text(r.Sop); Values t = old.Length > 0 && !DropTyped ? Values.Parse(old) : new Values(); if (!Keeps) t.Part = false; else if (old.Length == 0) t.Part = r.Changed && state.ByHand(r);
                if (Typed && over) { if (old.Length == 0) continue; t.Remove(common); } else if (Typed) t.Add(common, sign.Substring(2)); else if (old.Length == 0 && !r.Changed) continue; if (Typed && !over) before[r.Sop] = old; state.Typed.Set(r.Sop, t.ToString());
            }
        }
        void Begin(Rec r) { string w = state.WhyNeed(r) ?? ""; r.Change(Had, w.Length > 0 ? Had : 0); if (w.IndexOf(sign, StringComparison.Ordinal) < 0) state.Need(r, (w.Length == 0 ? NeedText : w) + sign); }
        // What is left when these rules are done. "" = nothing
        string Left(string w) { if (w.Length == 0 || (!Typed && (AllRules || !Keeps))) return ""; w = Typed ? hands.Replace(w, "") : w.Replace(sign, ""); return w == NeedText ? "" : w; }
        void Finish(Rec r) { if (!Known(r)) return; string w = state.WhyNeed(r) ?? "", x = Left(w); if (w.Length == 0 || x == w) return; if (x.Length == 0) state.NeedDone(r); else state.Need(r, x); }
        protected override void Run()
        {
            if (Typed && AllRules) throw new DmException("Typed values are never all corrections");
            if (!dry)
            {
                if (over) Allow("Overwriting originals"); else Outside(root, target); Win.ForgetFolders(); Win.MakeDir(target); if (Fs.SameFolder(root, target)) throw new DmException("Choose another folder. The files are in this one."); if (over) Origin.Set(target, root, this); here = new Room(this, root); there = new Room(this, target); Watch(root, target);
            }
            if (state != null && (!dry || ask))
            {
                foreach (Rec r in files) { if (Stop) break; if (!Known(r) || (ask && r.Changed)) continue; Values t = Of(r); bool more = Typed || (t != null && t.Rules.Count > 0); List<Rule> l = Rules(r); if (more || (l.Count > 0 ? !Right(r, l) : r.Changed && (AllRules || !Keeps) && !Empty(t))) Begin(r); } string no = "Nothing was changed, because the list of corrections cannot be saved. "; if (!state.Safe()) throw new DmException(no + state.Problem);
                if (!ask) { SaveTyped(); if (!state.Safe()) throw new DmException(no + state.Problem); if (Hide != null && AllRules && !over && !Stop) { state.Hide(Hide.Length > 0 ? 2 : 0, Hide); state.Cover(files); } }
            }
            try { using (saved = dry && !ask && Book == null && !common.Exists(Deep) ? SavedTags.Open(Saved, files) : null) Each(files, dry ? Speed.Max : Math.Min(Speed.Max, 32), delegate() { return Interlocked.Read(ref Done); }, One, Settle); } finally { if (Book != null) Book.End(this); } if (broken.Length > 0) throw new DmException(broken); if (state != null && (!dry || ask) && !state.Safe()) throw new DmException("The list of corrections cannot be saved. " + state.Problem);
        }
        // No rules at all, although the image has a copy: more likely that the list of rules could not be read than that nothing is wanted, so the copy is left as it is
        bool Empty(Values t) { return Keeps && common.Count == 0 && by.Count == 0 && (t == null || t.Rules.Count == 0); }
        // No rule changes the image. drop: nothing is wanted any more, so the original is sent and not the copy
        // Back: images that no rule changes any more, so the original is sent again and not the copy
        public long Back; void Same(Rec r, bool none, bool drop) { if (drop && !ask && Known(r) && r.Changed) Interlocked.Increment(ref Back); if (dry && !ask) return; if (drop && !ask && Known(r) && r.Changed) state.Unedited(r); if (!none || AllRules || Typed) Finish(r); }
        // A test run may use the tags that were saved by the scan. Then the files are not read. Not when images are anonymised: that looks at all of the file
        public TagAsk Saved; SavedTags saved; static bool Deep(Rule x) { return x.Set == "anon" || x.How == "strip"; }
        // Compares all of an open file with its checksum. A place that the disk cannot read is damage, but a server that is away is not
        static bool Whole(SafeFileHandle h, ulong sum, byte[] buf) { try { return Fs.Hash(h, buf) == sum; } catch (DmException e) { if (e.Code == 23 || e.Code == 27 || e.Code == 1117 || e.Code == 1392 || e.Code == 1393) return false; throw; } }
        static DmException Refuse(string why, bool lone) { return new DmException(why + (lone ? ". It has, or may have, changes by hand that are not among the saved corrections, so it is not made again without them. Find the copy, or start over from the originals" : ". Finish corrections makes it again from the original")); }
        void One(Rec r, Tray w)
        {
            bool known = Known(r); if (ask && (!known || r.Changed)) return; Values t = known ? Of(r) : null; List<Rule> l = All(r, t); bool lone = known && Keeps && Lone(state, r, t), fresh = known && !over && !lone && (!r.Changed || AllRules || !Keeps);   // fresh: made from the original with everything that is saved
            if (known && AllRules && Keeps && !dry) foreach (System.Text.RegularExpressions.Match m in hands.Matches(state.WhyNeed(r) ?? "")) if (t == null || !t.Signs.Contains(m.Groups[1].Value)) throw new DmException("A change from the tag editor was stopped before it was saved. Make it once more in the tag editor");
            if (l.Count == 0 && fresh && !dry && r.Changed && Empty(t) && state.WhyNeed(r).Length > 0) throw new DmException("The corrected copy waits to be made again, but there are no saved corrections. Start over from the originals");
            if (l.Count == 0) { Same(r, true, fresh && !Empty(t)); return; } if ((ask || dry && Sums.Count > 0) && (t == null || t.Rules.Count == 0) && Right(r, l)) return; string p = r.Path, dst = ask ? "" : Win.Join(target, Rel(root, p)), from = p; Head h = w.H; int err; if (over && known && r.Changed) throw new DmException("The image has a changed copy, and that one is sent. Save a copy instead of overwriting");
            bool hand = Typed || (t != null && t.Rules.Count > 0) || lone; ulong sum = known && !ask ? state.SumOf(r) : 0; string at = "";   // at: where the registered copy is
            if (known && r.Changed && !ask) { try { at = state.PathOf(r, root); } catch (DmException e) { if (!fresh) throw Refuse(e.Message, lone); } if (!fresh) from = at; } else if (!known && KeepEarlier && !over && !ask && (r.Changed || r.Sop.A == 0) && Win.Exists(dst)) from = dst;
            if (saved != null && from == p && !l.Exists(Deep) && saved.Load(r, h, l.SelectMany(delegate(Rule x) { return new uint[] { x.Tag, x.From, x.IfTag }; }))) { string no; List<Change> c = Editor.Plan(h, l, out no); if (no.Length > 0) throw new DmException(no); if (c.Count == 0) { Same(r, false, fresh); return; } if (w.Again == 0) Note(r, c); Interlocked.Increment(ref Changed); Interlocked.Add(ref Need, r.Size); return; }
            SafeFileHandle src = null, copy = null; long counted = -1;
            try
            {
                src = Win.OpenRead(from, out err); if (src.IsInvalid) throw new DmException(Win.Text(err)); Kind kind = h.Load(src); if (kind != Kind.Ok) throw from != p ? known ? Refuse("The corrected copy is damaged", lone) : new DmException("The changed copy is damaged. Start over from the originals: " + h.Why) : new DmException(h.Why);
                if (from == p && known && !r.Changed && sum != 0 && !dry) { if (!Whole(src, sum, w.Buf)) throw new DmException("The file was damaged after it was overwritten. Put the original back"); }
                Key sop = Scanner.SopOf(h); if (r.Sop.A != 0 && !sop.Equals(r.Sop)) { if (from != p && sum != 0 && !Whole(src, sum, w.Buf)) throw Refuse("The corrected copy is damaged", lone); throw new DmException(from != p ? "Another image has the same name in " + Win.Parent(from) : "The file has changed since the scan"); }
                string bad; List<Change> ch = Editor.Plan(h, l, out bad); if (bad.Length == 0 && !ask && l.Exists(delegate(Rule x) { return x.How == "strip"; })) bad = Wash.Tail(src, h); if (bad.Length > 0) { if (Typed) Undo(r); throw new DmException(bad); } if (ch.Count == 0 && (from == p || dry)) { Same(r, false, fresh); return; }
                byte[] head; try { head = Editor.Build(h, ch); } catch (DmException) { if (Typed) Undo(r); throw; } long len = Win.Size(src), body = Editor.BodyStart(h); bool all = CheckAll || !known || r.Is(Had), same = r.Changed && known && sum != 0 && string.Equals(at, dst, StringComparison.OrdinalIgnoreCase) && hand == state.ByHand(r);   // same: the registered copy is where the new one goes
                if (from != p && !dry)
                {
                    // Tags are taken from a copy only when all of it is proven right. The image always comes from the original
                    if (sum != 0) { if ((ch.Count > 0 || all) && !Whole(src, sum, w.Buf)) throw Refuse("The corrected copy is damaged", lone); } else Interlocked.Increment(ref Unproven);
                    copy = src; long place = body, rest = h.FileLen - body; string ts = h.Ts; uint pix = h.PixelLen; bool z = h.Deflated; src = Win.OpenRead(p, out err); if (src.IsInvalid) throw new DmException(Win.Text(err)); if (h.Load(src) != Kind.Ok) throw new DmException(h.Why); body = Editor.BodyStart(h); len = Win.Size(src);
                    if (!Scanner.SopOf(h).Equals(sop) || h.Ts != ts || h.PixelLen != pix || h.Deflated != z || (!z && h.FileLen - body != rest)) throw new DmException("The original has changed since the copy was made. Start over from the originals");
                    if (ch.Count == 0)
                    {
                        bool good = z || (all ? sum != 0 || Fs.Equal(src, body, copy, place, rest, w.Buf) : Fs.Sample(src, body, copy, place, rest, w.Buf)); if (good) { Interlocked.Increment(ref Already); Same(r, false, false); return; } if (sum != 0) throw Refuse("The corrected copy is damaged", lone);
                    }
                    copy.Dispose(); copy = null;
                }
                if (dry && !ask && w.Again == 0) Note(r, ch);
                // The copy that is there already. A quick look is enough when nothing says that something is wrong: the sender compares all of it before the PACS may keep it
                if (fresh && same && !all && !h.Deflated && Quick(src, h, head, body, dst, w)) { Interlocked.Increment(ref Already); Same(r, false, false); return; }
                Interlocked.Increment(ref Changed); Interlocked.Add(ref Need, len); counted = len; if (w.Again == 0 && !dry) { if (Sample.Count < 300) foreach (Change c in ch) { c.File = Rel(root, r.Path); Sample.Enqueue(c); } } if (dry) return; bool there1; ulong old;
                if (over) { sum = Editor.Overwrite(p, src, h, head, body, ch, dst, w, here, there); if (Book != null) Book.Add(r, ch); Edited.Enqueue(r); Info now; if (state != null && r.Sop.A != 0 && Fs.Stat(p, out now) == 0) { string x = known ? Left(state.WhyNeed(r) ?? "") : ""; state.Overwritten(r, now.Size, now.Written, sum); if (x.Length > 0) state.Need(r, x); } }
                else if (Old(r, src, h, head, body, dst, w, r.Changed && known && string.Equals(at, dst, StringComparison.OrdinalIgnoreCase) ? sum : 0, out there1, out old)) { Interlocked.Increment(ref Already); Uncount(ref counted); if (same && old == sum) Same(r, false, false); else Mark(r, dst, old, hand); }
                else
                {
                    there.Take(len + head.Length); NewFile n = new NewFile(Fs.Tmp(dst, ".dmtmp"), h.Deflated ? 0 : head.Length + len - body); bool keep = false; n.Hash = new Hash64(); n.ByHand = hand; n.Ch = Book == null ? null : ch;
                    try
                    {
                        Editor.Fill(n, src, h, head, body, ch, w); src.Dispose(); if (h.Deflated && same && n.Hash.Value == sum && Right(dst, sum, w)) { Interlocked.Increment(ref Already); Uncount(ref counted); Same(r, false, false); return; }
                        if (there1) Win.Flush(n.H); n.Name(dst, true); w.Held.Add(new KeyValuePair<Rec, NewFile>(r, n)); w.HeldBytes += n.Size; keep = true;
                    }
                    finally { if (!keep) n.Dispose(); }   // a good copy is only replaced by one that is already on the disk
                    if (w.Held.Count >= 64 || w.HeldBytes > 64 << 20) Settle(w);
                }
                Interlocked.Add(ref Bytes, len);
            }
            catch (Exception) { Uncount(ref counted); throw; }
            finally { if (src != null) src.Dispose(); if (copy != null) copy.Dispose(); }
        }
        // The patient IDs that a test run found, for rules that look at tags that the scan has not read. Images that keep their ID, or cannot be read, count with the one they have
        Dictionary<Meta, Dictionary<string, int>> ids; internal void Ask() { ids = new Dictionary<Meta, Dictionary<string, int>>(); }
        internal Dictionary<Meta, HashSet<string>> NewIds()
        {
            Dictionary<Meta, int> left = new Dictionary<Meta, int>(); foreach (Rec r in files) if (r.M != null && ids.ContainsKey(r.M)) { int n; left.TryGetValue(r.M, out n); left[r.M] = n + 1; }
            Dictionary<Meta, HashSet<string>> o = new Dictionary<Meta, HashSet<string>>(); foreach (KeyValuePair<Meta, Dictionary<string, int>> k in ids) { HashSet<string> s = new HashSet<string>(k.Value.Keys, StringComparer.Ordinal); if (k.Value.Values.Sum() < left[k.Key]) s.Add(k.Key.PatientId); o[k.Key] = s; } return o;
        }
        // Counts for every rule, and keeps examples of all of them, each value once
        void Note(Rec r, List<Change> ch)
        {
            if (ids != null && r.M != null) foreach (Change c in ch) if (c.Tag == 0x00100020 && c.By != null && Sums.ContainsKey(c.By)) { string v = c.Gone ? "" : (c.New ?? "").Trim(); lock (ids) { Dictionary<string, int> d; if (!ids.TryGetValue(r.M, out d)) ids[r.M] = d = new Dictionary<string, int>(StringComparer.Ordinal); int n; d.TryGetValue(v, out n); d[v] = n + 1; } }
            HashSet<RuleSum> did = new HashSet<RuleSum>(); foreach (Change c in ch)
            {
                RuleSum s; if (c.By == null || !Sums.TryGetValue(c.By, out s)) s = Hand; if (did.Add(s)) Interlocked.Increment(ref s.Files); if (c.By != null && c.By.Map != null && s.Used.Count < 1000000) s.Used.TryAdd(c.In ?? "", true);
                if (s.Seen.Count >= s.Most || !s.Seen.TryAdd(c.Tag + "|" + c.Old + "|" + c.New, true)) continue; c.File = Rel(root, r.Path); c.Sum = s; Sample.Enqueue(c);
            }
        }
        // Values that were typed in the tag editor
        public readonly RuleSum Hand = new RuleSum(null);
        // Changed and Need only count what really is changed
        void Uncount(ref long len) { if (len < 0) return; Interlocked.Decrement(ref Changed); Interlocked.Add(ref Need, -len); len = -1; }
        // The typed value cannot be saved in this image, so it is as if it had never been typed
        void Undo(Rec r) { string s; if (dry || !before.TryGetValue(r.Sop, out s)) return; state.Typed.Set(r.Sop, s.Length > 0 ? s : Lone(state, r, null) ? "p|" : "w|"); string w = state.WhyNeed(r) ?? "", x = w.Replace(sign, ""); if (x == w) return; if (x == NeedText && !r.Is(Had)) state.NeedDone(r); else state.Need(r, x); }
        static bool Right(string p, ulong sum, Tray w) { int e; using (SafeFileHandle d = Win.OpenRead(p, out e)) return !d.IsInvalid && Whole(d, sum, w.Buf); }
        static bool Quick(SafeFileHandle src, Head h, byte[] head, long body, string dst, Tray w)
        {
            int e; Head x = w.Chk; using (SafeFileHandle d = Win.OpenRead(dst, out e)) { if (d.IsInvalid || x.Load(d) != Kind.Ok || x.FileLen != head.Length + h.FileLen - body || x.N < head.Length) return false; for (int i = 0; i < head.Length; i++) if (x.B[i] != head[i]) return false; return Fs.Sample(src, body, d, head.Length, h.FileLen - body, w.Buf); }
        }
        void Mark(Rec r, string copy, ulong sum, bool hand) { if (!Known(r)) return; string x = Left(state.WhyNeed(r) ?? ""); state.Edited(r, target, copy, sum, hand); if (x.Length > 0) state.Need(r, x); }
        // Copies count as changed first when they and the list of corrections are on the disk. Many files share one wait for the disk
        void Settle(Tray w)
        {
            if (w.Held.Count == 0) return; bool[] ok = Fs.FlushAll(w.Held); for (int i = 0; i < w.Held.Count; i++) { Rec r = w.Held[i].Key; w.Held[i].Value.Dispose(); if (ok[i]) { Mark(r, Win.Join(target, Rel(root, r.Path)), w.Held[i].Value.Hash.Value, w.Held[i].Value.ByHand); if (Book != null) Book.Add(r, w.Held[i].Value.Ch); } else { Interlocked.Decrement(ref Changed); Fail(r.Path, "The copy could not be written to the disk"); } }
            if (state != null && !state.Safe()) { broken = "Stopped, because the list of corrections cannot be saved. " + state.Problem; Stop = true; for (int i = 0; i < w.Held.Count; i++) { if (!ok[i]) continue; Rec r = w.Held[i].Key; if (Known(r)) state.Need(r, NeedText + sign); Interlocked.Decrement(ref Changed); Fail(r.Path, "The list of corrections cannot be saved"); } } w.Held.Clear(); w.HeldBytes = 0;
        }
        // True when the right copy is there from an earlier run. Another image is never replaced. there: a file has the name now
        // mine: the checksum that the copy with this name should have, 0 = not known. If it is damaged so badly that it looks like another file, it is moved aside and not deleted
        bool Old(Rec r, SafeFileHandle src, Head h, byte[] head, long body, string dst, Tray w, ulong mine, out bool there, out ulong sum)
        {
            there = false; sum = 0; string dir = Win.Parent(dst); bool fresh; if (!dirs.TryGetValue(dir, out fresh)) { fresh = Fs.MakeNew(dir); if (!dirs.TryAdd(dir, fresh)) dirs.TryGetValue(dir, out fresh); } if (fresh) return false; int e; Info a, b; bool aside = false;
            using (SafeFileHandle d = Win.OpenRead(dst, out e))
            {
                if (d.IsInvalid) { if (e == 2 || e == 3) return false; throw new DmException(Win.Text(e) + ": " + dst); } there = true; if (!Fs.Get(src, out a) || !Fs.Get(d, out b)) throw new DmException("The file cannot be read: " + dst); if (a.Same(b) || ((!a.Numbered || !b.Numbered) && Fs.Equal(src, d, w.Buf))) throw new DmException("The original would be overwritten"); Head x = w.Chk; Kind k = x.Load(d);
                if (x.Count > 0) { if (!Scanner.SopOf(x).Equals(Scanner.SopOf(h))) { if (mine == 0 || Whole(d, mine, w.Buf)) throw new DmException("Another image has the same name in " + dir); aside = true; } }
                else if (k != Kind.Empty) { Win.Seek(d, 0); int n = Win.Read(d, w.Buf, 0, 4096); for (int i = 0; i < n; i++) if (w.Buf[i] != 0) { if (mine == 0 || Whole(d, mine, w.Buf)) throw new DmException("Another file has the same name in " + dir); aside = true; break; } }   // only zeros: left over after a power failure
                if (aside) { } else if (k != Kind.Ok || h.Deflated || x.FileLen != head.Length + h.FileLen - body || x.N < head.Length || b.Written < a.Written) return false;
                else { for (int i = 0; i < head.Length; i++) if (x.B[i] != head[i]) return false; if (!Fs.Equal(src, body, d, head.Length, h.FileLen - body, w.Buf)) return false; if (Known(r)) sum = Fs.Hash(d, w.Buf); return true; }   // a copy is only used again when every byte is right
            }
            for (int nr = 1; ; nr++) { string to = dst + ".damaged" + (nr > 1 ? "-" + nr : ""); e = Fs.Move(dst, to, false); if (e == 0) { Log.Enqueue("warn|The damaged copy was moved aside: " + to); there = false; return false; } if (e != 80 && e != 183 || nr > 99) throw new DmException(Win.Text(e) + ": " + dst); }
        }
    }

    // Puts saved originals back
    public sealed class RestoreJob : FileJob
    {
        // Set when the user says that the archive has got another name or place since the originals were saved
        public bool OtherPlace;
        readonly string saved, root; bool sure; Room room; public RestoreJob(string saved, string root) { this.saved = saved.TrimEnd('\\'); this.root = root; Title = "Putting originals back"; }
        protected override void Run()
        {
            Allow("Putting originals back"); Win.ForgetFolders(); if (Fs.SameFolder(root, saved)) throw new DmException("The originals are saved in the same folder"); string f; int o = Origin.Check(saved, root, out f); if (o == 2 && !OtherPlace) throw new DmException("These originals came from another folder: " + f); sure = o == 1; room = new Room(this, root); Watch(root, saved);
            using (Walk walk = new Walk(saved, delegate() { return Stop; }, null))
            {
                Threads = Math.Min(16, Speed.Max); All(Threads, delegate(int i)
                {
                    using (Tray w = new Tray()) { Lot l; while (Hold() && walk.Next(out l)) { Interlocked.Add(ref Total, l.Names.Count); foreach (string n in l.Names) { if (!Hold()) return; string p = Win.Join(l.Dir, n); if (n == Origin.Name || n.EndsWith(".dmtmp", StringComparison.Ordinal) || n.EndsWith(".dmnew", StringComparison.Ordinal)) { Interlocked.Decrement(ref Total); continue; } if (i == 0) Now = l.Dir; if (Try(p, w, delegate() { One(p, w); })) Interlocked.Increment(ref Done); } } }
                }); string x; while (walk.Errors.TryDequeue(out x)) Fail(x, "The folder cannot be read");   // counted as failed, so the saved originals are kept
            }
        }
        void One(string p, Tray w)
        {
            string first = Editor.Unversion(p), to = Win.Join(root, EditJob.Rel(saved, first)); int e; Info a, b; bool many = first != p || Win.Exists(Editor.Version(first, 2)), there = true;
            using (SafeFileHandle s = Win.OpenRead(p, out e))
            {
                if (s.IsInvalid) throw new DmException(Win.Text(e)); if (!Fs.Get(s, out a)) throw new DmException("The file cannot be read"); Kind k = w.H.Load(s);
                using (SafeFileHandle d = Win.OpenRead(to, out e))
                {
                    if (d.IsInvalid) { if (e != 2 && e != 3) throw new DmException(Win.Text(e) + ": " + to); there = false; if (!sure) throw new DmException("The file is not in this folder, and it is not certain that the original came from here. It is kept here: " + to); if (first != p) throw new DmException("Another original was saved with the same name. It is kept here"); }
                    else
                    {
                        if (Fs.Get(d, out b) && a.Same(b)) return;   // the file was never overwritten
                        if (k != Kind.Ok) throw new DmException("The saved original is damaged: " + w.H.Why); w.Chk.Load(d);
                        if (!sure && Scanner.SopOf(w.H).A == 0) throw new DmException("The original has no ID, and it is not certain that it came from here. It is kept here"); if ((w.Chk.Count > 0 || !sure) && !Scanner.SopOf(w.H).Equals(Scanner.SopOf(w.Chk))) throw new DmException("Another image has taken the place of the file. The original is kept here"); if (many && !Editor.SameImage(s, w.H, d, w.Chk, w)) throw new DmException("Several originals were saved with the same name and this one does not belong to the file. It is kept here");
                    }
                }
            }
            Win.MakeDir(Win.Parent(to)); e = Fs.Move(p, to, there); if (e == 0) { Interlocked.Add(ref Bytes, a.Size); return; } if (e != 17) throw new DmException(Win.Text(e) + ": " + to);
            room.Take(a.Size); if (!Fs.CopyFile(p, to, there, true, false, w)) throw new DmException("The file already exists: " + to); Win.Delete(p); Interlocked.Add(ref Bytes, a.Size);
        }
    }
}
