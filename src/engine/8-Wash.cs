namespace Dm
{
    // ---------------------------------------------------------------- anonymise: every tag at every depth
    // A sequence that is kept is read item by item, and the same choices apply in it as outside. Everything is written again with the right lengths. What cannot be read safely is taken away whole, and if the image needs it the image is held.
    // Then the names and numbers that were found are looked for in every text that is left, so a name in a tag that nobody expects is found too. docs/anonymise.md has the list of what stays and why
    sealed class Wash
    {
        static Dictionary<uint, string> Kind(string s) { Dictionary<uint, string> d = new Dictionary<uint, string>(); foreach (string p in s.Split('|')) { string[] x = p.Split(' '); for (int i = 1; i < x.Length; i++) d[Convert.ToUInt32(x[i], 16)] = x[0]; } return d; }
        static readonly Dictionary<uint, string> kind = Kind(
            "name 00101001 00101005 00101060|owner 00102297 00102298 00102299 00101040 00102150 00102152 00102154 00102155 001021F0 00101080 00101081|" +
            "id 00101000 00101002 00100021 00100022 00100024 00100026 00101090 00100050 00100101 00100102 00102293 00102294 00102295 00101100|birth 00100032 00100033 00100034 00100035|" +
            "vet 00080092 00080094 00080096 0008009C 0008009D 00081048 00081049 00081050 00081052 00081060 00081062 00081070 00081072 00321032 00321031 00321033 00400006 0040000B 00401010 00401011 00402008|" +
            "acc 00401001 00400253 00402016 00402017 00400009 00080051|note 00104000 001021B0 00102000 00102110 00084000 00184000 00204000 00209158 00284000 00324000 00400280 00401400 00402400 00400310 00081080 00081084|" +
            "desc 00081030 0008103E 0008103F 00082111 00181030 00181400 0018A003 00321060 00400254 00400007 00180010 00180034|clinic 00080080 00080081 00080082 00081010 00081040 00081041 00181000 00181002 00181004 00181005 00181008 00181010 0018700A|" +
            "keep 00100040 00101010 00101020 00101021 00101022 00101030 00102201 00102202 00102203 00102210 00102292 00120062 00120063 00082218 00082220 00082228 00082229 00080005 00080008 00080016 00080018 0020000D 0020000E 00400302 00400306 00400312 00400314 00400316 00400318 00408302|" +
            "other 00080014 00080054 00080055 00080006 00081032 00081110 00081111 00081115 00081120 00081125 00081130 00081140 00081145 00081199 00081250 00082112 0018A001 0018700C|" +
            // names in the standard. A file without types (implicit) does not say that they are names
            "pn 00700084 300E0008 40080102 4008010A 4008010C 40080114 0040A075 0040A123 00404037");
        // These have rules of their own at the top. Inside a sequence they are taken away
        static readonly Dictionary<uint, string> top = Kind("name 00100010|id 00100020|birth 00100030|vet 00080090|acc 00080050 00200010");
        // Texts that the standard has for the machine and the method, not for people
        static readonly HashSet<uint> plain = new HashSet<uint>(Kind("x 00080070 00081090 00080042 00080100 00080102 00080103 00080104 00080119 00080120 00080201 00180024 00180031 00180033 00180085 00181016 00181018 00181019 0018101A 0018101B 00181020 00181022 00181023 00181040 00181160 00181180 00181210 00181250 00181251 00181260 00181261 00181401 00185010 00185020 00187008 00189005 00201040 00281055 00283002 00283003 00541103 00541105 00080005").Keys);
        // Codes. Only needed for files without types
        static readonly HashSet<uint> codes = new HashSet<uint>(Kind("x 00080008 00080060 00080061 00080064 00080068 00080056 00080105 0008010F 00180015 00180020 00180021 00180022 00180023 00180025 00181120 00181140 00181300 00181301 00181302 00181312 00181315 00181500 00181508 00181600 00181700 00185100 00185101 00185104 00187004 00187005 00187030 00187050 00187060 00187062 00187064 00200020 00200060 00200062 00500004 00541000 00541001 00541002 00541004 00541006 00541100 00541102 00540202 20500020 00186031 00280051 00280A02 00280A04 00280301 00280302 00280303 00281040 00281056 00281090 00281350 00282110 00282114 00289108 00289205 " +
            "00189004 00189008 00189009 00189010 00189011 00189012 00189014 00189015 00189016 00189017 00189018 00189020 00189021 00189022 00189024 00189025 00189026 00189027 00189028 00189029 00189032 00189033 00189034 00189036 00189037 00189043 00189044 00189048 00189051 00189054 00189059 00189060 00189061 00189062 00189064 00189065 00189067 00189070 00189075 00189077 00189078 00189080 00189081 00189085 00189094 00189100 00189101 00189147 00189170 00189171 00189172 00189174 00189179 00189180 00189183 00189199 00189200 00189296 00189302 00189315 00189316 00189323 00189360 " +
            "00209071 00209072 00209153 00209155 00209250 00209251 00209254 00209255").Keys);
        // Without these the image is shown in another way or cannot be understood
        static bool Vital(uint t) { uint g = t >> 16; return g == 0x5200 || g == 0x0028 || g == 0x0054 || g == 0x0048 || g == 0x0022 || t == 0x00186011 || t == 0x00209221 || t == 0x00209222; }
        // One of the choices. "keep" = known and harmless, "other" = always taken away, "" = not on any list
        static string About(uint t, bool seq, bool deep)
        {
            uint g = t >> 16; string k; if ((g & 1) == 1) return "private"; if (kind.TryGetValue(t, out k)) return k == "pn" ? "other" : k; if (top.TryGetValue(t, out k)) return deep ? k : "keep";
            if (g == 0x10 || g == 0x12 || g == 0x32 || g == 0x38 || g == 0x40 || g == 0x42 || g == 0x70 || g == 0x88 || g == 0x100 || g == 0x400 || g == 0x4008 || g == 0xFFFA || (g >= 0x5000 && g < 0x5100) || (g >= 0x6000 && g < 0x6100)) return "other"; return seq && g == 8 ? "other" : plain.Contains(t) || codes.Contains(t) ? "keep" : "";
        }
        static bool Text(string v) { switch (v) { case "LO": case "SH": case "ST": case "LT": case "UT": case "UC": case "UR": case "AE": return true; } return false; }

        readonly byte[] b; readonly HashSet<string> k; readonly bool main; bool collect, dirty, many;
        // What was found: whole values, and the words of names
        readonly HashSet<string> whole = new HashSet<string>(StringComparer.OrdinalIgnoreCase); readonly List<byte[]> raw = new List<byte[]>();
        Wash(Head h, IEnumerable<string> kinds) { b = h.B; k = new HashSet<string>(kinds); k.Add("other"); main = h.Big; }
        ushort U16(int p, bool big) { return big ? (ushort)(b[p] << 8 | b[p + 1]) : (ushort)(b[p] | b[p + 1] << 8); }
        uint U32(int p, bool big) { return big ? (uint)(b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3]) : (uint)(b[p] | b[p + 1] << 8 | b[p + 2] << 16 | b[p + 3] << 24); }
        static void W16(Stream s, int v, bool big) { if (big) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); } else { s.WriteByte((byte)v); s.WriteByte((byte)(v >> 8)); } }
        static void W32(Stream s, uint v, bool big) { if (big) { W16(s, (int)(v >> 16), true); W16(s, (int)(v & 0xFFFF), true); } else { W16(s, (int)(v & 0xFFFF), false); W16(s, (int)(v >> 16), false); } }
        static void Tag(Stream s, uint t, bool big) { W16(s, (int)(t >> 16), big); W16(s, (int)(t & 0xFFFF), big); }
        static bool Long(string v) { switch (v) { case "OB": case "OD": case "OF": case "OL": case "OV": case "OW": case "SQ": case "SV": case "UC": case "UN": case "UR": case "UT": case "UV": return true; } return false; }
        static string Clean(string s) { return s.Trim('\0', ' ', '\r', '\n', '\t'); }

        // ---- what to look for
        void Found(string kindOf, string vr, int p, int n, Encoding enc)
        {
            if (n < 2 || kindOf == "note" || kindOf == "desc" || kindOf == "private" || kindOf == "keep") return; if (kindOf == "other" && vr != "PN" || kindOf == "clinic" && vr == "UN") return; if (vr != "PN" && !Text(vr) && vr != "CS" && vr != "DA" && vr != "UN" && !Readable(p, n)) return; if (n > 1 << 16) { many = true; return; }
            bool name = vr == "PN" || kindOf == "name" || kindOf == "owner" || kindOf == "vet"; string s = enc.GetString(b, p, n); foreach (string one in s.Split('\\', '=')) { string v = Clean(one).Trim('^'); if (v.StartsWith(Anon.Front, StringComparison.Ordinal)) continue; Add(v, enc, 2); if (name) { Add(string.Join(" ", v.Split(new char[] { '^', ' ' }, StringSplitOptions.RemoveEmptyEntries)), enc, 2); foreach (string w in v.Split(' ', '^', ',', '.', '(', ')', '/')) Add(w, enc, 3); } }
        }
        // Every name is looked for in every text, so there is a limit. An image with more is held, because a name could be left
        void Add(string v, Encoding enc, int least) { if (v.Length < least) return; bool letter = false; foreach (char c in v) if (char.IsLetterOrDigit(c)) { letter = true; break; } if (!letter || !whole.Add(v)) return; if (whole.Count > 5000) { many = true; return; } if (v.Length < 4) return; byte[] a = enc.GetBytes(v); raw.Add(a); byte[] u = Encoding.UTF8.GetBytes(v); if (u.Length != a.Length) raw.Add(u); }
        static bool Part(char c) { return char.IsLetterOrDigit(c); }
        bool Tells(string s)
        {
            if (s.Length < 2) return false; foreach (string w in whole)
            {
                if (w.Length > s.Length) continue; if (w.Length < 3) { if (Clean(s).Equals(w, StringComparison.OrdinalIgnoreCase)) return true; continue; }
                for (int i = 0; (i = s.IndexOf(w, i, StringComparison.OrdinalIgnoreCase)) >= 0; i++) if ((i == 0 || !Part(s[i - 1]) || !Part(w[0])) && (i + w.Length == s.Length || !Part(s[i + w.Length]) || !Part(w[w.Length - 1]))) return true;
            }
            return false;
        }
        bool Holds(int p, int n) { foreach (byte[] w in raw) { byte f = w[0]; for (int i = p, e = p + n - w.Length; i <= e; i++) { i = Array.IndexOf(b, f, i, e - i + 1); if (i < 0) break; int j = 1; while (j < w.Length && b[i + j] == w[j]) j++; if (j == w.Length) return true; } } return false; }
        // For a tag of unknown type: could a person read it?
        bool Readable(int p, int n) { while (n > 0 && (b[p + n - 1] == 0 || b[p + n - 1] == 32)) n--; if (n < 2) return false; bool letter = false; for (int i = p; i < p + n; i++) { byte c = b[i]; if (c < 32 && c != 9 && c != 10 && c != 12 && c != 13 && c != 27) return false; if (c >= 128 || c >= 65 && c <= 90 || c >= 97 && c <= 122) letter = true; } return letter; }
        // The standard has nearly only numbers and codes here. The codes are on the list, and what looks like a number is kept
        bool Number(uint t, int p, int n, bool big)
        {
            uint g = t >> 16, e = t & 0xFFFF; if (!(g == 0x28 || (g == 0x18 || g == 0x20) && e >= 0x9000 || g == 0x18 && e >= 0x6000 && e < 0x6080)) return false; if (n == 2 || g == 0x28 && n > 1024) return true; bool ascii = true; for (int i = p; i < p + n; i++) if (b[i] >= 128) ascii = false; if (ascii || n % 4 != 0) return false;
            bool four = true, eight = n % 8 == 0; for (int i = 0; i < n; i += 4) { double v = Math.Abs(BitConverter.ToSingle(BitConverter.GetBytes(U32(p + i, big)), 0)); if (!(v == 0 || v > 1e-6 && v < 1e7)) four = false; } for (int i = 0; eight && i < n; i += 8) { ulong a = U32(p + i, big), c = U32(p + i + 4, big); double v = Math.Abs(BitConverter.Int64BitsToDouble((long)(big ? a << 32 | c : c << 32 | a))); if (!(v == 0 || v > 1e-6 && v < 1e7)) eight = false; } return four || eight;
        }

        // Must this value go? vr "UN" = the type is not known
        bool Goes(uint t, string vr, int p, int n, Encoding enc, bool deep, bool big)
        {
            string a = About(t, false, deep); bool calm = a == "keep" || t >> 16 == 0x28; if (k.Contains(a)) return true; if (vr == "PN" && !top.ContainsKey(t) && !kind.ContainsKey(t)) return true; if (!deep && top.ContainsKey(t) || n == 0) return false;
            if (a == "" && Text(vr)) return true; if (a == "" && vr == "UN" && Readable(p, n) && !Number(t, p, n, big)) return true;
            if (!deep && (t == 0x00120062 || t == 0x00120063) || t == 0x00080005 || t == 0x00080016 || t == 0x00080018 || t == 0x0020000D || t == 0x0020000E || whole.Count == 0) return false;
            if (vr == "DS" || vr == "IS" || vr == "DA" || vr == "TM" || vr == "DT" || vr == "AS" || vr == "UI") return (a != "keep" || vr == "UI") && Readable(p, n) && Tells(enc.GetString(b, p, n));
            if (vr == "CS" && calm) return false;   // a code from the standard, like HEAD, is not a name
            if (vr == "CS" || vr == "PN" || Text(vr)) return Tells(enc.GetString(b, p, n)) || Holds(p, n);
            if (calm) return !codes.Contains(t) && Readable(p, n) && !Number(t, p, n, big) && Tells(enc.GetString(b, p, n)); return Holds(p, n) || Readable(p, n) && Tells(enc.GetString(b, p, n));   // a file without types does not say that a harmless tag is a text
        }
        // A type that does not exist says nothing, like UN
        static readonly HashSet<string> types = new HashSet<string>("AE AS AT CS DA DS DT FD FL IS LO LT OB OD OF OL OV OW PN SH SL SQ SS ST SV TM UC UI UL UR US UT UV".Split(' '));
        static string Vr(uint t, string said) { if (types.Contains(said)) return said; string x; return kind.TryGetValue(t, out x) && x == "pn" ? "PN" : Tags.Vr(t); }
        bool Starts(int p, int n) { return n >= 8 && b[p] == 0xFE && b[p + 1] == 0xFF && b[p + 2] == 0 && b[p + 3] == 0xE0; }

        // ---- sequences. Both give the place after what they read, or -1 when it cannot be understood. o = null: only read
        int Items(int p, int lim, bool open, bool expl, bool big, Encoding enc, int depth, MemoryStream o)
        {
            if (depth > 40) return -1; while (true)
            {
                if (!open && p == lim) return p; if (lim - p < 8) return -1; uint t = (uint)U16(p, big) << 16 | U16(p + 2, big), n = U32(p + 4, big); p += 8;
                if (t == 0xFFFEE0DD) { if (!open || n != 0) return -1; if (o != null) { Tag(o, t, big); W32(o, 0, big); } return p; } if (t != 0xFFFEE000) return -1;
                bool loose = n == 0xFFFFFFFF; if (!loose && n > (uint)(lim - p)) return -1; MemoryStream i = o == null ? null : new MemoryStream(); p = Fields(p, loose ? lim : p + (int)n, loose, expl, big, enc, depth, i); if (p < 0) return -1;
                if (o != null) { Tag(o, t, big); W32(o, loose ? 0xFFFFFFFF : (uint)i.Length, big); i.WriteTo(o); if (loose) { Tag(o, 0xFFFEE00D, big); W32(o, 0, big); } }
            }
        }
        int Fields(int p, int lim, bool open, bool expl, bool big, Encoding enc, int depth, MemoryStream o)
        {
            while (true)
            {
                if (!open && p == lim) return p; if (lim - p < 8) return -1; int from = p; uint t = (uint)U16(p, big) << 16 | U16(p + 2, big), n; if (t == 0xFFFEE00D) { if (!open || U32(p + 4, big) != 0) return -1; return p + 8; } if (t >> 16 == 0xFFFE || t >> 16 < 8) return -1;
                string said = ""; if (expl) { if (b[p + 4] < 65 || b[p + 4] > 90 || b[p + 5] < 65 || b[p + 5] > 90) return -1; said = new string(new char[] { (char)b[p + 4], (char)b[p + 5] }); if (Long(said)) { if (lim - p < 12) return -1; n = U32(p + 8, big); p += 12; } else { n = U16(p + 6, big); p += 8; } } else { n = U32(p + 4, big); p += 8; }
                string vr = Vr(t, said); int val = p; bool loose = n == 0xFFFFFFFF; if (!loose && n > (uint)(lim - p)) return -1; if (!loose) p += (int)n;
                if (loose && t == 0x7FE00010) { while (true) { if (lim - p < 8) return -1; uint x = (uint)U16(p, big) << 16 | U16(p + 2, big), m = U32(p + 4, big); p += 8; if (x == 0xFFFEE0DD) break; if (x != 0xFFFEE000 || m > (uint)(lim - p)) return -1; p += (int)m; } if (o != null) o.Write(b, from, p - from); continue; }   // a small picture
                if (loose && said.Length > 0 && said != "SQ" && said != "UN") return -1;
                if (loose || said == "SQ" || said != "SQ" && vr == "SQ" || vr == "UN" && Starts(val, (int)n))
                {
                    bool e2 = expl && said == "SQ", b2 = said == "UN" ? false : big, drop = (t & 0xFFFF) == 0 || k.Contains(About(t, true, true)); if (said == "UN" && big) return -1; MemoryStream i = o == null || drop ? null : new MemoryStream(); int q = Items(val, loose ? lim : p, loose, e2, b2, enc, depth + 1, i);
                    if (q < 0) { if (loose) return -1; if (!drop && Vital(t)) return -1; dirty = true; continue; } if (loose) p = q; if (drop) { dirty = true; continue; } if (o == null) continue;
                    Tag(o, t, big); if (expl) { o.WriteByte((byte)said[0]); o.WriteByte((byte)said[1]); W16(o, 0, big); } W32(o, loose ? 0xFFFFFFFF : (uint)i.Length, big); i.WriteTo(o); continue;
                }
                if (t == 0x00080005 && n < 1024) enc = Tags.Enc(Encoding.ASCII.GetString(b, val, (int)n).Trim(' ', '\0'));
                if (collect) { string a = About(t, false, true); if (k.Contains(a) || vr == "PN" && !top.ContainsKey(t) && !kind.ContainsKey(t)) Found(k.Contains(a) && a != "private" ? a : "other", vr, val, (int)n, enc); continue; }
                if ((t & 0xFFFF) == 0) continue;   // the length of a group is optional, and may not be right any more
                if (Goes(t, vr, val, (int)n, enc, true, big)) { dirty = true; continue; } if (o != null) o.Write(b, from, p - from);
            }
        }
        bool Full(El e) { for (int p = e.Val; p < e.End; p++) if (b[p] != 0 && b[p] != 32) return true; return false; }
        bool Seq(Head h, int i, string vr) { El e = h.E[i]; return e.Len == 0xFFFFFFFF || vr == "SQ" || vr == "UN" && Starts(e.Val, (int)e.Len); }
        int Read(Head h, int i, Encoding enc, MemoryStream o) { El e = h.E[i]; bool un = e.Vr == 0x554E; if (un && main) return -1; int q = Items(e.Val, e.End, e.Len == 0xFFFFFFFF, h.Explicit && !un && e.Vr != 0, main, enc, 0, o); return q == e.End ? q : -1; }

        // Adds what has to be taken away or cleaned to the changes. "" or why the image cannot be anonymised
        public static string Run(Head h, Rule r, List<Change> o)
        {
            Wash w = new Wash(h, r.Value.Split(',')); Encoding enc = h.Charset(); int end = h.PixelPos >= 0 ? h.Count - 1 : h.Count; w.collect = true;
            for (int i = 0; i < end; i++)
            {
                El e = h.E[i]; if (e.Tag >> 16 < 8) continue; string vr = Vr(e.Tag, h.VrOf(i)); if (w.Seq(h, i, vr)) { w.Read(h, i, enc, null); continue; } string a; if (!top.TryGetValue(e.Tag, out a)) a = About(e.Tag, false, false); if (w.k.Contains(a) || vr == "PN" && !top.ContainsKey(e.Tag) && !kind.ContainsKey(e.Tag)) w.Found(w.k.Contains(a) && a != "private" ? a : "other", vr, e.Val, (int)e.Len, enc);
            }
            w.collect = false; if (w.many) return "The file has too many names to look for, so it cannot be anonymised"; HashSet<uint> did = new HashSet<uint>();
            for (int i = 0; i < end; i++)
            {
                El e = h.E[i]; uint t = e.Tag; if (t >> 16 < 8 && e.Pos < h.DataStart) continue; if (t >> 16 < 8 || (t & 0xFFFF) == 0 && e.Len != 4) { Take(h, i, r, o, did); continue; } if ((t & 0xFFFF) == 0) continue; string vr = Vr(t, h.VrOf(i)), own; Change c = o.Find(delegate(Change x) { return x.Tag == t; });
                // A tag with a rule of its own that the rule could not read, or that is there twice. What the rule has changed is written once
                if (top.TryGetValue(t, out own) && w.k.Contains(own)) { if (c != null && (c.Gone || c.Old != c.New)) continue; if (w.Full(e) && (w.Seq(h, i, vr) || h.Find(t) != i || h.At(i).Trim().Length == 0)) { Take(h, i, r, o, did); continue; } }
                if (w.Seq(h, i, vr))
                {
                    if (w.k.Contains(About(t, true, false))) { Take(h, i, r, o, did); continue; } w.dirty = false; MemoryStream s = new MemoryStream(); if (w.Read(h, i, enc, s) < 0) { if (Vital(t)) return "The sequence " + Tags.Show(t) + " cannot be read, and the image needs it. Nobody knows if it has a name in it, so the image cannot be anonymised"; Take(h, i, r, o, did); continue; }
                    if (!w.dirty || c != null && c.Gone) continue; MemoryStream n = new MemoryStream(); Tag(n, t, w.main); if (h.Explicit) { n.WriteByte((byte)(e.Vr >> 8)); n.WriteByte((byte)e.Vr); W16(n, 0, w.main); } W32(n, e.Len == 0xFFFFFFFF ? e.Len : (uint)s.Length, w.main); s.WriteTo(n);
                    if (c == null) { c = new Change(); c.Tag = t; c.Old = "(data)"; o.Add(c); } c.In = c.Old; c.By = r; c.New = "(cleaned)"; c.Raw = n.ToArray(); did.Add(t); continue;
                }
                // A value that a rule has set is the user's own, but it may be a copy of a name
                if (c != null && !c.Gone && c.By != null && c.By.Set != "anon") { if (w.k.Contains(About(t, false, false)) || !top.ContainsKey(t) && w.Tells(c.New)) Take(h, i, r, o, did); continue; }
                if (w.Goes(t, vr, e.Val, (int)e.Len, enc, false, w.main)) Take(h, i, r, o, did);
            }
            o.RemoveAll(delegate(Change x) { return !x.Gone && !did.Contains(x.Tag) && h.Find(x.Tag) < 0 && (w.k.Contains(About(x.Tag, false, false)) || !top.ContainsKey(x.Tag) && w.Tells(x.New)); }); return "";   // and what an earlier rule wanted to add
        }
        static void Take(Head h, int i, Rule r, List<Change> o, HashSet<uint> did)
        {
            uint t = h.E[i].Tag; if (!did.Add(t)) return; string vr = h.VrOf(i); Change c = o.Find(delegate(Change x) { return x.Tag == t; }); if (c == null) { c = new Change(); c.Tag = t; c.Old = vr == "SQ" || vr == "UN" || Tags.MaxLen(vr) == 0 && vr != "UT" ? "(data)" : h.At(i); if (c.Old.Length > 200) c.Old = c.Old.Substring(0, 200) + "..."; o.Add(c); } c.In = c.Old; c.By = r; c.New = ""; c.Gone = true; c.Raw = null;
        }
        // Is there anything after the image? Tags there are not read, so they could hide a name. Padding is fine
        public static string Tail(SafeFileHandle f, Head h)
        {
            const string no = "The file has more tags after the image, and they cannot be cleaned"; if (h.PixelPos < 0) return ""; long p = h.PixelPos, size = h.Deflated ? h.N : h.FileLen; byte[] t = new byte[4096]; Func<long, int, int> get = delegate(long at, int n) { n = (int)Math.Min(n, size - at); if (n <= 0) return 0; if (at + n <= h.N) { Buffer.BlockCopy(h.B, (int)at, t, 0, n); return n; } Win.Seek(f, at); return Win.Read(f, t, 0, n); };
            if (h.PixelLen != 0xFFFFFFFF) p += h.PixelLen; else while (true) { if (get(p, 8) < 8) return "The end of the image is missing"; uint tag = (uint)(t[0] | t[1] << 8) << 16 | (uint)(t[2] | t[3] << 8), n = (uint)(t[4] | t[5] << 8 | t[6] << 16 | t[7] << 24); p += 8; if (tag == 0xFFFEE0DD) break; if (tag != 0xFFFEE000) return "The image data is damaged"; p += n; }
            if (size - p > 1 << 20) return no; int skip = 0, g; if (get(p, 12) >= 8 && (h.Big ? t[0] == 0xFF && t[1] == 0xFC && t[2] == 0xFF && t[3] == 0xFC : t[0] == 0xFC && t[1] == 0xFF && t[2] == 0xFC && t[3] == 0xFF)) skip = h.Explicit ? 12 : 8; p += skip; while ((g = get(p, t.Length)) > 0) { for (int i = 0; i < g; i++) if (t[i] != 0) return no; p += g; } return "";
        }
    }
}
