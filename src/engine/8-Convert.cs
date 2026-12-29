namespace Dm
{
    // What the user chose on the page "DICOM to image/video"
    public sealed class ConvertOptions
    {
        public string Image = "jpg", Film = "mp4", Layout = "tree"; public int Max; public bool Burn, Csv; public uint[] Tags = new uint[0]; public int Quality = 90;   // Film: mp4 or frames. Layout: tree, patient or one. Max: longest side, 0 = as the original
        internal string Stamp(bool films) { return "2|" + Image + "|" + (films ? Film : "frames") + "|" + Layout + "|" + Max + "|" + Burn + "|" + Csv + "|" + Quality + "|" + (Burn || Csv ? string.Join(",", Tags) : ""); }
    }

    // ---------------------------------------------------------------- from a DICOM file to grey or colour points

    // A picture as a screen shows it: one byte per point, or blue, green, red
    public sealed class Pic { public int W, H; public bool Rgb; public byte[] D; public int Stride { get { return Rgb ? 3 * W : W; } } }

    // Reads the frames of one file, one at a time
    sealed class Pixels
    {
        readonly Head h; readonly SafeFileHandle f; public int W, H, N, Alloc, Bits, Shift, Frames; public bool Signed, Planar, One, Pal, Ybr, Half; string photo; readonly string ts; bool packed; long size; List<long[]>[] parts; byte[] raw = new byte[0]; int len; readonly Frame fr;
        readonly List<int[]> per = new List<int[]>(); int[] shared;
        public static bool Has(Head h) { return h.PixelPos > 0 && (h.Find(0x7FE00010) >= 0) && h.Str(0x00280010).Length > 0; }
        int Num(uint tag, int none) { string s = h.Str(tag).Split('\\')[0].Trim(); double v; return s.Length > 0 && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && Math.Abs(v) < int.MaxValue ? (int)v : none; }
        public Pixels(Head h, SafeFileHandle f, Frame work)
        {
            this.h = h; this.f = f; fr = work; ts = h.Ts; H = Num(0x00280010, 0); W = Num(0x00280011, 0); N = Num(0x00280002, 1); Alloc = Num(0x00280100, 0); Bits = Num(0x00280101, Alloc); int high = Num(0x00280102, Bits - 1); Signed = Num(0x00280103, 0) == 1; Planar = Num(0x00280006, 0) == 1; Frames = Math.Max(1, Num(0x00280008, 1)); photo = h.Str(0x00280004).ToUpperInvariant();
            if (W < 1 || H < 1) throw Unreadable.Bad("the size is not valid"); if ((long)W * H * N > 1 << 29) throw Unreadable.No("The image is too large"); if (photo.Length == 0) photo = N == 3 ? "RGB" : "MONOCHROME2";
            bool grey = photo == "MONOCHROME1" || photo == "MONOCHROME2"; One = photo == "MONOCHROME1"; Pal = photo == "PALETTE COLOR"; Ybr = photo.StartsWith("YBR_", StringComparison.Ordinal); Half = photo == "YBR_FULL_422"; if (!grey && !Pal && photo != "RGB" && photo != "YBR_FULL" && !Half && photo != "YBR_RCT" && photo != "YBR_ICT") throw Unreadable.No("The colours are stored in a way that is not supported (" + photo + ")"); if (N != (grey || Pal ? 1 : 3)) throw Unreadable.Bad("the number of colours does not match " + photo);
            if (Alloc != 8 && Alloc != 16) throw Unreadable.No("Images with " + Alloc + " bits per value are not supported"); if (Bits < 1 || Bits > Alloc || high < Bits - 1 || high >= Alloc) throw Unreadable.Bad("the number of bits is not valid"); Shift = high - Bits + 1; if (N == 3 && (Signed || Bits < 8)) throw Unreadable.No("Colours with a sign or fewer than 8 bits are not supported");
            packed = h.PixelLen == 0xFFFFFFFF; bool native = ts == "1.2.840.10008.1.2" || ts == "1.2.840.10008.1.2.1" || ts == "1.2.840.10008.1.2.2" || ts == "1.2.840.10008.1.2.1.99"; if (!native && ts.StartsWith("1.2.840.10008.1.2.4.1", StringComparison.Ordinal) && ts.Length == 23) throw Unreadable.No("The film is already video (MPEG) and is not converted");
            if (packed)
            {
                int k = Coder(); if (native || k == 0) throw Unreadable.No("The compression is not supported (" + ts + ")"); if (Shift != 0) throw Unreadable.No("This order of the bits is not supported in compressed images"); Index(k);
            }
            else
            {
                if (!native && Coder() != 0) throw Unreadable.Bad("the file says that the image is compressed, but it is not"); if (!native) throw Unreadable.No("The format is not supported (" + ts + ")"); if (photo == "YBR_RCT" || photo == "YBR_ICT") throw Unreadable.Bad("the colours do not match the format"); if (Half && (W & 1) == 1) throw Unreadable.Bad("the width does not match the colours");
                size = (long)W * H * (Half ? 2 : N) * (Alloc / 8); if (Half && Alloc != 8) throw Unreadable.No("The colours are stored in a way that is not supported (" + photo + ")"); long all = size * Frames, extra = h.PixelLen - all; if (extra < 0) throw Unreadable.Cut(); if (extra > Math.Max(size / 4, 4096)) throw Unreadable.Bad("there is more data than the picture needs"); if (h.PixelPos + all > h.FileLen) throw Unreadable.Cut();
            }
            Groups();
        }
        // 1 RLE, 2 JPEG, 3 JPEG-LS, 4 JPEG 2000, 0 not known
        int Coder()
        {
            switch (ts)
            {
                case "1.2.840.10008.1.2.5": return 1; case "1.2.840.10008.1.2.4.80": case "1.2.840.10008.1.2.4.81": return 3; case "1.2.840.10008.1.2.4.90": case "1.2.840.10008.1.2.4.91": return 4; case "1.2.840.10008.1.2.4.201": case "1.2.840.10008.1.2.4.202": case "1.2.840.10008.1.2.4.203": throw Unreadable.No("High throughput JPEG 2000 is not supported");
            }
            int n; return ts.StartsWith("1.2.840.10008.1.2.4.", StringComparison.Ordinal) && int.TryParse(ts.Substring(20), NumberStyles.None, CultureInfo.InvariantCulture, out n) && n >= 50 && n <= 70 ? 2 : 0;
        }

        // ---- the data
        byte[] near = new byte[0]; long nearAt; int nearN;
        void Read(long at, byte[] b, int off, int n)
        {
            if (at < 0 || at + n > h.FileLen) throw Unreadable.Cut(); if (at + n <= h.N) { Buffer.BlockCopy(h.B, (int)at, b, off, n); return; } if (f == null) throw Unreadable.Cut();
            Win.Seek(f, at); int got = 0; while (got < n) { int k = Win.Read(f, b, off + got, n - got); if (k <= 0) throw Unreadable.Cut(); got += k; }
        }
        // A few bytes, read ahead because the next ones are often close
        void Peek(long at, byte[] b, int n) { if (at >= nearAt && at + n <= nearAt + nearN) { Buffer.BlockCopy(near, (int)(at - nearAt), b, 0, n); return; } if (near.Length == 0) near = new byte[4096]; int k = (int)Math.Min(near.Length, h.FileLen - at); if (k < n) throw Unreadable.Cut(); Read(at, near, 0, k); nearAt = at; nearN = k; Buffer.BlockCopy(near, 0, b, 0, n); }
        // Finds the parts of every frame
        void Index(int kind)
        {
            byte[] t = new byte[8]; List<long[]> all = new List<long[]>(); long p = h.PixelPos; byte[] bot = null; long first = 0; while (true)
            {
                Peek(p, t, 8); uint tag = (uint)(t[0] | t[1] << 8) << 16 | (uint)(t[2] | t[3] << 8); long n = BitConverter.ToUInt32(t, 4); if (tag == 0xFFFEE0DD) break; if (tag != 0xFFFEE000 || n > int.MaxValue) throw Unreadable.Bad("a part is not valid"); if (p + 8 + n > h.FileLen) throw Unreadable.Cut(); if (bot == null) { if (n > 64 << 20) throw Unreadable.Bad("a part is not valid"); bot = new byte[(int)n]; Read(p + 8, bot, 0, (int)n); first = p + 8 + n; } else all.Add(new long[] { p + 8, n, p - first }); p += 8 + n;
            }
            if (all.Count == 0) throw Unreadable.Cut(); parts = new List<long[]>[Frames]; for (int i = 0; i < Frames; i++) parts[i] = new List<long[]>(); if (Frames == 1) { if (kind == 1 && all.Count > 1) throw Unreadable.Bad("a part is not valid"); parts[0] = all; return; } if (all.Count == Frames) { for (int i = 0; i < Frames; i++) parts[i].Add(all[i]); return; } if (all.Count < Frames) throw Unreadable.Bad("frames are missing"); if (kind == 1) throw Unreadable.Bad("the number of frames does not match");
            long[] start = null; int x = h.Find(0x7FE00001); if (x >= 0 && h.E[x].Len == 8L * Frames) { start = new long[Frames]; for (int i = 0; i < Frames; i++) start[i] = BitConverter.ToInt64(h.B, h.E[x].Val + 8 * i); } else if (bot.Length == 4L * Frames) { start = new long[Frames]; for (int i = 0; i < Frames; i++) start[i] = BitConverter.ToUInt32(bot, 4 * i); }
            int f0 = -1; foreach (long[] a in all) { bool begin; if (start != null) begin = f0 + 1 < Frames && a[2] == start[f0 + 1]; else { if (a[1] < 4) begin = false; else { Peek(a[0], t, 4); begin = t[0] == 255 && (kind == 4 ? t[1] == 0x4F && t[2] == 255 && t[3] == 0x51 : t[1] == 0xD8 && t[2] == 255); } } if (begin) f0++; if (f0 < 0 || f0 >= Frames) throw Unreadable.Bad("the number of frames does not match"); parts[f0].Add(a); } if (f0 != Frames - 1) throw Unreadable.Bad("the number of frames does not match");
        }
        void Need(long n) { if (n > int.MaxValue - 64) throw Unreadable.No("The image is too large"); if (raw.Length < n) raw = new byte[Math.Min(int.MaxValue - 64, n + n / 8)]; len = (int)n; }
        // One frame as it is stored. rgb: the colours are red, green, blue
        public Frame Get(int i, out bool rgb)
        {
            rgb = photo == "RGB"; int count = W * H * N;
            if (!packed)
            {
                Need(size); Read(h.PixelPos + size * i, raw, 0, (int)size); fr.Size(W, H, N, Alloc); ushort[] d = fr.D; int px = W * H; byte[] r = raw; if (Alloc == 8 && h.Big && h.VrOf(h.Find(0x7FE00010)) == "OW") for (int k = 0; k + 1 < len; k += 2) { byte t = r[k]; r[k] = r[k + 1]; r[k + 1] = t; }
                if (Half) { for (int k = 0, s = 0, o = 0; k < px; k += 2, s += 4, o += 6) { d[o] = r[s]; d[o + 3] = r[s + 1]; d[o + 1] = d[o + 4] = r[s + 2]; d[o + 2] = d[o + 5] = r[s + 3]; } return fr; }
                if (Alloc == 8) { if (N == 3 && Planar) for (int k = 0, o = 0; k < px; k++, o += 3) { d[o] = r[k]; d[o + 1] = r[k + px]; d[o + 2] = r[k + 2 * px]; } else for (int k = 0; k < count; k++) d[k] = r[k]; return fr; }
                if (h.Big) for (int k = 0; k + 1 < len; k += 2) { byte t = r[k]; r[k] = r[k + 1]; r[k + 1] = t; } if (N == 3 && Planar) for (int c = 0; c < 3; c++) for (int k = 0, o = c, s = 2 * c * px; k < px; k++, o += 3, s += 2) d[o] = (ushort)(r[s] | r[s + 1] << 8); else Buffer.BlockCopy(r, 0, d, 0, count * 2); return fr;
            }
            long n = 0; foreach (long[] a in parts[i]) n += a[1]; Need(n); int at = 0; foreach (long[] a in parts[i]) { Read(a[0], raw, at, (int)a[1]); at += (int)a[1]; } int kind = Coder();
            if (kind == 1) Rle.Decode(raw, 0, len, fr, W, H, N, Alloc / 8); else if (kind == 2) Jpg.Decode(raw, 0, len, fr); else if (kind == 3) Jls.Decode(raw, 0, len, fr); else J2k.Decode(raw, 0, len, fr);
            if (fr.W != W || fr.H != H || fr.N != N) throw Unreadable.Bad("the size is " + fr.W + " x " + fr.H + " and not " + W + " x " + H); if (fr.P > Alloc) throw Unreadable.Bad("the number of bits does not match"); if (fr.Signed && !Signed || Signed && !fr.Signed && fr.P != Bits && fr.P != Alloc) throw Unreadable.Bad("the sign of the values does not match"); if (!Signed && fr.P > Bits) { int most = 0; ushort[] d = fr.D; for (int k = 0; k < count; k++) most |= d[k]; if (most >> Bits != 0) throw Unreadable.Bad("the values are larger than the file says"); }
            if (N == 3)
            {
                if (fr.Color != 0) rgb = fr.Color == 2; else if (photo == "YBR_RCT" || photo == "YBR_ICT") throw Unreadable.Bad("the colours do not match the format"); if (fr.P != Bits) { if (fr.P < 8) throw Unreadable.No("Colours with fewer than 8 bits are not supported"); Bits = fr.P; }
            }
            return fr;
        }
        public byte[] Raw { get { return raw; } set { raw = value; } }

        // ---- tags inside sequences
        int U16(int p) { return h.Big ? h.B[p] << 8 | h.B[p + 1] : h.B[p] | h.B[p + 1] << 8; } uint U32(int p) { return h.Big ? (uint)(U16(p) << 16 | U16(p + 2)) : (uint)(U16(p) | U16(p + 2) << 16); }
        // Reads tags from p. Stops at end, or at the mark that ends an item. Gives the place after them
        int Walk(int p, int end, List<El> o, int depth)
        {
            if (depth > 20) throw Unreadable.Bad("the tags are not valid"); while (p < end)
            {
                if (p + 8 > end) throw Unreadable.Bad("the tags are not valid"); El e = new El(); e.Pos = p; e.Tag = (uint)U16(p) << 16 | (uint)U16(p + 2); if (e.Tag == 0xFFFEE00D) return p + 8; bool x = h.Explicit; if (x) { e.Vr = (ushort)(h.B[p + 4] << 8 | h.B[p + 5]); string v = "" + (char)h.B[p + 4] + (char)h.B[p + 5]; if ("OB OD OF OL OV OW SQ SV UC UN UR UT UV".IndexOf(v, StringComparison.Ordinal) >= 0) { if (p + 12 > end) throw Unreadable.Bad("the tags are not valid"); e.Len = U32(p + 8); e.Val = p + 12; } else { e.Len = (uint)U16(p + 6); e.Val = p + 8; } } else { e.Len = U32(p + 4); e.Val = p + 8; }
                if (e.Len == 0xFFFFFFFF) e.End = Items(e.Val, end, null, depth + 1); else { if (e.Val + (long)e.Len > end) throw Unreadable.Bad("the tags are not valid"); e.End = e.Val + (int)e.Len; } if (o != null) o.Add(e); p = e.End;
            }
            return p;
        }
        // The places of the items of a sequence
        int Items(int p, int end, List<int[]> o, int depth)
        {
            while (p < end) { if (p + 8 > end) throw Unreadable.Bad("the tags are not valid"); uint tag = (uint)U16(p) << 16 | (uint)U16(p + 2), n = U32(p + 4); p += 8; if (tag == 0xFFFEE0DD) return p; if (tag != 0xFFFEE000) throw Unreadable.Bad("the tags are not valid"); int from = p; if (n == 0xFFFFFFFF) { p = Walk(p, end, null, depth); if (o != null) o.Add(new int[] { from, p - 8 }); } else { if (p + (long)n > end) throw Unreadable.Bad("the tags are not valid"); p += (int)n; if (o != null) o.Add(new int[] { from, p }); } } return p;
        }
        int[] First(El e) { List<int[]> l = new List<int[]>(); Items(e.Val, e.End, l, 0); return l.Count == 0 ? null : l[0]; }
        bool In(int[] item, uint tag, out El e) { e = new El(); if (item == null) return false; List<El> l = new List<El>(); Walk(item[0], item[1], l, 0); foreach (El x in l) if (x.Tag == tag) { e = x; return true; } return false; }
        void Groups() { int i = h.Find(0x52009229); if (i >= 0) shared = First(h.E[i]); i = h.Find(0x52009230); if (i >= 0) { Items(h.E[i].Val, h.E[i].End, per, 0); if (per.Count != Frames) per.Clear(); } }
        // The first item of a sequence: of this frame, of all frames, or of the file itself
        int[] Seq(int frame, uint group, uint tag) { El a, b; if (frame < per.Count && In(per[frame], group, out a)) { if (tag == 0) return First(a); if (In(First(a), tag, out b)) return First(b); } if (In(shared, group, out a)) { if (tag == 0) return First(a); if (In(First(a), tag, out b)) return First(b); } int i = tag == 0 ? -1 : h.Find(tag); return i < 0 ? null : First(h.E[i]); }
        string Text(int frame, uint group, uint tag) { El e; int[] s = Seq(frame, group, 0); if (s != null && In(s, tag, out e)) return Encoding.ASCII.GetString(h.B, e.Val, e.End - e.Val).Trim(' ', '\0'); return h.Str(tag); }
        static bool Dbl(string s, int i, out double v) { string[] p = s.Split('\\'); v = 0; return i < p.Length && double.TryParse(p[i].Trim(' ', '\0'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v); }

        // ---- brightness and contrast
        sealed class Lut { public int First, Count, Bits; public double[] V; }
        Lut Table(int[] item, bool signed)
        {
            El d, v; if (!In(item, 0x00283002, out d) || !In(item, 0x00283006, out v) || d.End - d.Val < 6) return null; Lut l = new Lut(); l.Count = U16(d.Val); if (l.Count == 0) l.Count = 65536; l.First = signed ? (short)U16(d.Val + 2) : U16(d.Val + 2); l.Bits = U16(d.Val + 4); int n = v.End - v.Val; if (l.Bits < 1 || l.Bits > 16) throw Unreadable.Bad("a table is not valid"); l.V = new double[l.Count];
            if (n >= 2 * l.Count) for (int i = 0; i < l.Count; i++) l.V[i] = U16(v.Val + 2 * i); else if (n >= l.Count && l.Bits <= 8) for (int i = 0; i < l.Count; i++) l.V[i] = h.B[v.Val + (h.Big ? i ^ 1 : i)]; else throw Unreadable.Bad("a table is cut off"); return l;
        }
        static double At(Lut l, double x) { int i = (int)Math.Floor(x) - l.First; return l.V[i < 0 ? 0 : (i >= l.Count ? l.Count - 1 : i)]; }
        readonly byte[] map = new byte[65536]; int[] hist; int mapped = -1;
        // Does every frame have the same settings?
        public bool Same { get { return per.Count == 0; } }
        int Value(int i) { return Signed && (i >> (Bits - 1) & 1) == 1 ? i - (1 << Bits) : i; }
        bool pad; int pad0, pad1; bool padRead;
        void Padding() { if (padRead) return; padRead = true; int i = h.Find(0x00280120); if (i < 0 || h.E[i].Len < 2) return; int a = U16(h.E[i].Val); pad = true; pad0 = pad1 = Value(a & (1 << Bits) - 1); i = h.Find(0x00280121); if (i >= 0 && h.E[i].Len >= 2) { int b = Value(U16(h.E[i].Val) & (1 << Bits) - 1); pad0 = Math.Min(pad0, b); pad1 = Math.Max(pad1, b); } }
        void Count(Frame r) { int mask = (1 << Bits) - 1; ushort[] d = r.D; int n = W * H, s = Shift; for (int i = 0; i < n; i++) hist[d[i] >> s & mask]++; }
        // Makes the table from stored values to grey for this frame
        void Map(int frame, Frame r)
        {
            int size1 = 1 << Bits; Padding(); double slope, cut; if (!Dbl(Text(frame, 0x00289145, 0x00281053), 0, out slope) || slope == 0) slope = 1; if (!Dbl(Text(frame, 0x00289145, 0x00281052), 0, out cut)) cut = 0; int[] it = Seq(frame, 0x00289145, 0x00283000); if (it == null) { int k = h.Find(0x00283000); if (k >= 0) it = First(h.E[k]); } Lut mod = it == null ? null : Table(it, Signed); double[] m = new double[size1]; for (int i = 0; i < size1; i++) { int v = Value(i); m[i] = mod != null ? At(mod, v) : v * slope + cut; }
            if (hist == null || hist.Length < size1) hist = new int[Math.Max(256, size1)]; else Array.Clear(hist, 0, hist.Length); Count(r); double lo = double.MaxValue, hi = double.MinValue; long all = 0; for (int i = 0; i < size1; i++) if (hist[i] > 0 && !Pad(i)) { all += hist[i]; lo = Math.Min(lo, m[i]); hi = Math.Max(hi, m[i]); }
            int q = h.Find(0x00283010); Lut voi = null; int[] vi = Seq(frame, 0x00289132, 0x00283010); if (vi == null && q >= 0) vi = First(h.E[q]); if (vi != null) voi = Table(vi, mod == null && (Signed || cut < 0 || slope < 0)); double c, w; bool win = Dbl(Text(frame, 0x00289132, 0x00281050), 0, out c) & Dbl(Text(frame, 0x00289132, 0x00281051), 0, out w); string how = Text(frame, 0x00289132, 0x00281056).ToUpperInvariant();
            if (win && (how == "LINEAR_EXACT" || how == "SIGMOID" ? w <= 0 : w < 1)) win = false; if (win && all > 0 && how != "SIGMOID" && (c + w / 2 < lo || c - w / 2 > hi)) win = false;   // the picture would be only black or only white
            bool plain = voi == null && !win && Bits == 8 && !Signed && mod == null && all > 0;
            if (voi == null && !win && !plain && all > 0)
            {
                // Computed: nearly all values fit, and a few extreme ones do not count. In a film some frames from all of it are used, so the brightness does not change
                if (Frames > 1 && Same) { bool x; for (int k = 1; k < 5; k++) { int z = (int)((long)(Frames - 1) * k / 4); if (z != frame) Count(Get(z, out x)); } Get(frame, out x); all = 0; for (int i = 0; i < size1; i++) if (!Pad(i)) all += hist[i]; }
                int[] o = Enumerable.Range(0, size1).Where(delegate(int i) { return hist[i] > 0 && !Pad(i); }).ToArray(); double[] key = new double[o.Length]; for (int i = 0; i < o.Length; i++) key[i] = m[o[i]]; Array.Sort(key, o); long sum = 0, skip = all / 1000; lo = key[0]; hi = key[key.Length - 1]; for (int i = 0; i < o.Length; i++) { sum += hist[o[i]]; if (sum > skip) { lo = key[i]; break; } } sum = 0; for (int i = o.Length - 1; i >= 0; i--) { sum += hist[o[i]]; if (sum > skip) { hi = key[i]; break; } } if (hi <= lo) { lo = key[0]; hi = key[key.Length - 1]; } if (hi <= lo) hi = lo + 1;
            }
            double top = voi == null ? 0 : Math.Max(1, (1 << voi.Bits) - 1); for (int i = 0; i < size1; i++)
            {
                double x = m[i], y; if (Pad(i)) { map[i] = 0; continue; } if (voi != null) y = At(voi, x) / top; else if (win) { if (how == "SIGMOID") y = 1 / (1 + Math.Exp(-4 * (x - c) / w)); else if (how == "LINEAR_EXACT") y = (x - c) / w + 0.5; else y = w <= 1 ? (x <= c - 0.5 ? 0 : 1) : (x - (c - 0.5)) / (w - 1) + 0.5; } else if (plain) y = x / 255; else y = (x - lo) / (hi - lo);
                y = plain ? Value(i) : y * 255; int g = y <= 0 ? 0 : (y >= 255 ? 255 : (int)(y + 0.5)); map[i] = (byte)(One ? 255 - g : g);
            }
        }
        bool Pad(int i) { if (!pad) return false; int v = Value(i); return v >= pad0 && v <= pad1; }

        // ---- to the screen
        byte[][] pal;
        void Palette()
        {
            pal = new byte[3][]; for (int c = 0; c < 3; c++)
            {
                if (h.Find(0x00281221u + (uint)c) >= 0) throw Unreadable.No("The colours are stored in a way that is not supported (segmented palette)"); int d = h.Find(0x00281101u + (uint)c), v = h.Find(0x00281201u + (uint)c); if (d < 0 || v < 0 || h.E[d].Len < 6) throw Unreadable.Bad("the palette is missing"); int p = h.E[d].Val, n = U16(p), bits = U16(p + 4), a = h.E[v].Val, l = (int)h.E[v].Len; if (n == 0) n = 65536; int from = Signed ? (short)U16(p + 2) : U16(p + 2); bool wide = l >= 2 * n; if (!wide && l < n || bits != 8 && bits != 16) throw Unreadable.Bad("the palette is cut off");
                int shift = 8; if (wide) { int most = 0; for (int i = 0; i < n; i++) most |= U16(a + 2 * i); if (bits == 8 && most < 256) shift = 0; } else shift = 0; byte[] t = new byte[1 << Bits]; for (int i = 0; i < t.Length; i++) { int k = Math.Max(0, Math.Min(n - 1, Value(i) - from)); t[i] = (byte)(wide ? U16(a + 2 * k) >> shift : h.B[a + (h.Big ? k ^ 1 : k)]); } pal[c] = t;
            }
        }
        static byte Cl(double v) { return v <= 0 ? (byte)0 : (v >= 255 ? (byte)255 : (byte)(v + 0.5)); }
        public void Show(int i, Pic o)
        {
            try
            {
                bool rgb; Frame r = Get(i, out rgb); int n = W * H, s = Shift, mask = (1 << Bits) - 1; ushort[] d = r.D; o.W = W; o.H = H; o.Rgb = N == 3 || Pal; int size = o.Rgb ? 3 * n : n; if (o.D == null || o.D.Length < size || o.D.Length > 4L * size + (1 << 20)) o.D = new byte[size]; byte[] b = o.D;
                if (Pal) { if (pal == null) Palette(); byte[] x = pal[0], y = pal[1], z = pal[2]; for (int k = 0, q = 0; k < n; k++, q += 3) { int v = d[k] >> s & mask; b[q] = z[v]; b[q + 1] = y[v]; b[q + 2] = x[v]; } return; }
                if (N == 1) { if (mapped < 0 || !Same) { Map(i, r); mapped = i; d = r.D; } byte[] t = map; for (int k = 0; k < n; k++) b[k] = t[d[k] >> s & mask]; return; }
                int e = Bits - 8 + s; mask = 255; if (rgb) { for (int k = 0, q = 0; k < n; k++, q += 3) { b[q] = (byte)(d[q + 2] >> e & 255); b[q + 1] = (byte)(d[q + 1] >> e & 255); b[q + 2] = (byte)(d[q] >> e & 255); } return; }
                for (int k = 0, q = 0; k < n; k++, q += 3) { int y = d[q] >> e & 255, u = (d[q + 1] >> e & 255) - 128, v = (d[q + 2] >> e & 255) - 128; int g = (y << 16) + 32768; int r1 = g + 91881 * v >> 16, g1 = g - 22554 * u - 46802 * v >> 16, b1 = g + 116130 * u >> 16; b[q] = (byte)(b1 < 0 ? 0 : (b1 > 255 ? 255 : b1)); b[q + 1] = (byte)(g1 < 0 ? 0 : (g1 > 255 ? 255 : g1)); b[q + 2] = (byte)(r1 < 0 ? 0 : (r1 > 255 ? 255 : r1)); }
            }
            catch (IndexOutOfRangeException) { throw Unreadable.Bad("it cannot be understood"); } catch (ArgumentException) { throw Unreadable.Bad("it cannot be understood"); } catch (OverflowException) { throw Unreadable.Bad("it cannot be understood"); } catch (NullReferenceException) { throw Unreadable.Bad("it cannot be understood"); }
            catch (OutOfMemoryException) { throw Unreadable.No("There is not enough memory for this image"); }
        }

        // ---- shape, speed
        // How many times higher than wide a point is
        public double Tall()
        {
            double a = 0, b = 0; if (!(Dbl(h.Str(0x00280034), 0, out a) && Dbl(h.Str(0x00280034), 1, out b)) || a <= 0 || b <= 0) { string s = Text(0, 0x00289110, 0x00280030); if (s.Length == 0) s = h.Str(0x00181164); if (s.Length == 0) s = h.Str(0x00182010); if (!(Dbl(s, 0, out a) && Dbl(s, 1, out b)) || a <= 0 || b <= 0) return 1; } double r = a / b; return Math.Abs(r - 1) < 0.005 || r > 20 || r < 0.05 ? 1 : r;
        }
        // Frames per second
        public double Rate()
        {
            double v; if (Dbl(h.Str(0x00082144), 0, out v) && v > 0) return Fit(v); if (Dbl(h.Str(0x00181063), 0, out v) && v > 0) return Fit(1000 / v); if (Dbl(h.Str(0x00180040), 0, out v) && v > 0) return Fit(v); string[] p = h.Str(0x00181065).Split('\\'); double sum = 0; int n = 0; foreach (string s in p) if (Dbl(s, 0, out v) && v > 0) { sum += v; n++; } return n > 0 && sum > 0 ? Fit(1000 * n / sum) : 15;
        }
        static double Fit(double v) { return Math.Max(0.5, Math.Min(120, v)); }
    }

    // Makes a picture smaller or larger. Every point of the old picture counts when it gets smaller
    static class Scale
    {
        public static void Size(int w, int h, double tall, int max, out int nw, out int nh) { double a = tall < 1 ? w / tall : w, b = tall > 1 ? h * tall : h; double k = max > 0 ? Math.Min(1, max / Math.Max(a, b)) : Math.Min(1, 30000 / Math.Max(a, b)); if (max == 0 && tall == 1) k = 1; nw = Math.Max(1, (int)Math.Round(a * k)); nh = Math.Max(1, (int)Math.Round(b * k)); }
        // For every new place: the first old place and the weights
        static void Weigh(int from, int to, out int[] at, out float[][] w)
        {
            at = new int[to]; w = new float[to][]; double s = from / (double)to; for (int i = 0; i < to; i++) { if (s > 1) { double a = i * s, b = Math.Min(from, a + s); int x = (int)a, y = Math.Min(from, (int)Math.Ceiling(b - 1e-9)); float[] f = new float[Math.Max(1, y - x)]; for (int k = 0; k < f.Length; k++) f[k] = (float)((Math.Min(b, x + k + 1) - Math.Max(a, x + k)) / (b - a)); at[i] = x; w[i] = f; } else { double c = (i + 0.5) * s - 0.5; int x = (int)Math.Floor(c); double p = c - x; if (x < 0) { x = 0; p = 0; } if (x >= from - 1) { at[i] = from - 1; w[i] = new float[] { 1 }; } else { at[i] = x; w[i] = new float[] { (float)(1 - p), (float)p }; } } }
        }
        public static Pic To(Pic p, int nw, int nh, Pic o)
        {
            if (nw == p.W && nh == p.H) return p; int c = p.Rgb ? 3 : 1; o.W = nw; o.H = nh; o.Rgb = p.Rgb; if (o.D == null || o.D.Length < nw * nh * c) o.D = new byte[nw * nh * c]; int[] ax, ay; float[][] wx, wy; Weigh(p.W, nw, out ax, out wx); Weigh(p.H, nh, out ay, out wy); int row = nw * c, st = p.Stride; Dictionary<int, float[]> have = new Dictionary<int, float[]>(); Stack<float[]> free = new Stack<float[]>(); float[] sum = new float[row]; int done = 0;
            for (int y = 0; y < nh; y++)
            {
                Array.Clear(sum, 0, row); while (done < ay[y]) { float[] z; if (have.TryGetValue(done, out z)) { have.Remove(done); free.Push(z); } done++; }
                for (int k = 0; k < wy[y].Length; k++)
                {
                    int sy = ay[y] + k; float[] l; if (!have.TryGetValue(sy, out l)) { l = free.Count > 0 ? free.Pop() : new float[row]; int b = sy * st; for (int x = 0; x < nw; x++) { float[] f = wx[x]; int a = b + ax[x] * c; for (int j = 0; j < c; j++) { float v = 0; for (int i = 0, q = a + j; i < f.Length; i++, q += c) v += f[i] * p.D[q]; l[x * c + j] = v; } } have[sy] = l; }
                    float g = wy[y][k]; for (int x = 0; x < row; x++) sum[x] += g * l[x];
                }
                int d = y * row; for (int x = 0; x < row; x++) o.D[d + x] = (byte)(sum[x] + 0.5f);
            }
            return o;
        }
    }

    // ---------------------------------------------------------------- Windows' own parts: text, JPG, PNG and MP4

    // White text with a dark edge, so it can be read on every picture
    static class Label
    {
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
        [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr d); [DllImport("gdi32")] static extern bool DeleteDC(IntPtr d); [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr d, IntPtr o); [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o); [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr d, byte[] info, uint use, out IntPtr bits, IntPtr s, uint o); [DllImport("gdi32")] static extern uint SetTextColor(IntPtr d, uint c); [DllImport("gdi32")] static extern int SetBkMode(IntPtr d, int m); [DllImport("gdi32")] static extern bool GdiFlush();
        [DllImport("gdi32", CharSet = CharSet.Unicode)] static extern IntPtr CreateFontW(int h, int w, int e, int o, int weight, uint i, uint u, uint s, uint cs, uint op, uint cp, uint q, uint pf, string name); [DllImport("user32", CharSet = CharSet.Unicode)] static extern int DrawTextW(IntPtr d, string s, int n, ref Rect r, uint f);
        // The text as one byte per point, 255 = the letters
        public static byte[] Mask(string text, int maxW, int maxH, int height, out int w, out int h)
        {
            w = h = 0; IntPtr dc = CreateCompatibleDC(IntPtr.Zero), font = CreateFontW(-height, 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 4, 0, "Segoe UI"), bmp = IntPtr.Zero, f0 = IntPtr.Zero, b0 = IntPtr.Zero; if (dc == IntPtr.Zero || font == IntPtr.Zero) throw new DmException("The text cannot be drawn");
            try
            {
                f0 = SelectObject(dc, font); Rect r = new Rect(); r.R = maxW; r.B = maxH; uint how = 0x800 | 0x8000; Rect c = r; DrawTextW(dc, text, text.Length, ref c, how | 0x400); w = Math.Min(maxW, c.R); h = Math.Min(maxH, c.B); if (w < 1 || h < 1) return null; r.R = w; r.B = h; byte[] bi = new byte[40]; bi[0] = 40; BitConverter.GetBytes(w).CopyTo(bi, 4); BitConverter.GetBytes(-h).CopyTo(bi, 8); bi[12] = 1; bi[14] = 32; IntPtr bits; bmp = CreateDIBSection(dc, bi, 0, out bits, IntPtr.Zero, 0); if (bmp == IntPtr.Zero) throw new DmException("The text cannot be drawn"); b0 = SelectObject(dc, bmp);
                SetTextColor(dc, 0xFFFFFF); SetBkMode(dc, 1); DrawTextW(dc, text, text.Length, ref r, how); GdiFlush(); byte[] all = new byte[w * h * 4], m = new byte[w * h]; Marshal.Copy(bits, all, 0, all.Length); for (int i = 0; i < m.Length; i++) m[i] = all[4 * i + 1]; return m;
            }
            finally { if (b0 != IntPtr.Zero) SelectObject(dc, b0); if (f0 != IntPtr.Zero) SelectObject(dc, f0); if (bmp != IntPtr.Zero) DeleteObject(bmp); DeleteObject(font); DeleteDC(dc); }
        }
        public static void Draw(Pic p, string[] lines) { Mark m = Make(p.W, p.H, lines); if (m != null) m.On(p); }
        public sealed class Mark { public byte[] M, E; public int W, H, At; public void On(Pic p) { int c = p.Rgb ? 3 : 1; for (int y = 0; y < H && y + At < p.H; y++) for (int x = 0; x < W && x + At < p.W; x++) { int e = E[y * W + x]; if (e == 0) continue; int m = M[y * W + x], o = ((y + At) * p.W + x + At) * c; for (int k = 0; k < c; k++) p.D[o + k] = (byte)Math.Max(m, p.D[o + k] * (255 - e) / 255); } } }
        public static Mark Make(int pw, int ph, string[] lines)
        {
            if (lines == null || lines.Length == 0) return null; int size = Math.Max(11, Math.Min(64, Math.Min(pw / 26, ph / 26))), edge = Math.Max(1, size / 12), at = Math.Max(2, size / 3), w, h; if (pw < 40 || ph < 20) return null; byte[] m = Mask(string.Join("\n", lines), pw - 2 * at - 2 * edge, ph - 2 * at - 2 * edge, size, out w, out h); if (m == null) return null; Mark o = new Mark(); o.W = w + 2 * edge; o.H = h + 2 * edge; o.At = at; o.M = new byte[o.W * o.H]; o.E = new byte[o.W * o.H]; for (int y = 0; y < h; y++) Buffer.BlockCopy(m, y * w, o.M, (y + edge) * o.W + edge, w);
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { byte v = m[y * w + x]; if (v == 0) continue; for (int b = 0; b <= 2 * edge; b++) for (int a = 0; a <= 2 * edge; a++) { int i = (y + b) * o.W + x + a; if (o.E[i] < v) o.E[i] = v; } } return o;
        }
    }

    // A stream that Windows writes to: memory, or a new file
    sealed class Sink : System.Runtime.InteropServices.ComTypes.IStream
    {
        public byte[] B = new byte[1 << 16]; public long Len, Pos; readonly SafeFileHandle h; public string Bad = ""; public Sink() { } public Sink(SafeFileHandle h) { this.h = h; }
        public void Clear() { Len = Pos = 0; if (B.Length > 32 << 20) B = new byte[1 << 16]; }
        public void Write(byte[] b, int n, IntPtr did) { lock (this) { try { if (h != null) { Win.Seek(h, Pos); Win.Write(h, b, 0, n); } else { if (Pos + n > B.Length) Array.Resize(ref B, (int)Math.Min(int.MaxValue - 64, Math.Max(Pos + n, 2L * B.Length))); Buffer.BlockCopy(b, 0, B, (int)Pos, n); } } catch (Exception e) { if (Bad.Length == 0) Bad = e.Message; throw new COMException(e.Message, unchecked((int)0x80030070)); } Pos += n; if (Pos > Len) Len = Pos; if (did != IntPtr.Zero) Marshal.WriteInt32(did, n); } }
        public void Read(byte[] b, int n, IntPtr did) { lock (this) { n = (int)Math.Max(0, Math.Min(n, Len - Pos)); if (n > 0) { if (h != null) { Win.Seek(h, Pos); n = Win.Read(h, b, 0, n); } else Buffer.BlockCopy(B, (int)Pos, b, 0, n); } Pos += n; if (did != IntPtr.Zero) Marshal.WriteInt32(did, n); } }
        public void Seek(long to, int from, IntPtr at) { lock (this) { Pos = from == 0 ? to : (from == 1 ? Pos + to : Len + to); if (at != IntPtr.Zero) Marshal.WriteInt64(at, Pos); } }
        public void SetSize(long n) { lock (this) { if (h == null && n > B.Length) Array.Resize(ref B, (int)n); if (n > Len || h == null) Len = n; } }
        public void Stat(out System.Runtime.InteropServices.ComTypes.STATSTG s, int f) { s = new System.Runtime.InteropServices.ComTypes.STATSTG(); s.type = 2; s.cbSize = Len; s.grfMode = 2; }
        public void Commit(int f) { } public void Revert() { } public void LockRegion(long a, long n, int t) { } public void UnlockRegion(long a, long n, int t) { } public void CopyTo(System.Runtime.InteropServices.ComTypes.IStream s, long n, IntPtr a, IntPtr b) { throw new NotSupportedException(); } public void Clone(out System.Runtime.InteropServices.ComTypes.IStream s) { throw new NotSupportedException(); }
    }

    // Windows Imaging Component writes JPG and PNG
    sealed class Coder : IDisposable
    {
        [ComImport, Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IFactory { void a(); void b(); void c(); void d(); void e(); void CreateEncoder(ref Guid kind, IntPtr vendor, out IEncoder e); }
        [ComImport, Guid("00000103-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IEncoder { void Initialize(System.Runtime.InteropServices.ComTypes.IStream s, int cache); void a(); void b(); void c(); void d(); void e(); void f(); void CreateNewFrame(out IFrame f, out IBag b); void Commit(); }
        [ComImport, Guid("00000105-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IFrame { void Initialize(IBag b); void SetSize(uint w, uint h); void SetResolution(double x, double y); void SetPixelFormat(ref Guid g); void a(); void b(); void c(); void WritePixels(uint lines, uint stride, uint size, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] b); void d(); void Commit(); }
        [StructLayout(LayoutKind.Sequential)] struct Prop { public uint Type; public ushort Vt, Cf; public uint Hint; [MarshalAs(UnmanagedType.LPWStr)] public string Name; public Guid Id; }
        [ComImport, Guid("22F55882-280B-11d0-A8A9-00A0C90C2004"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IBag { void a(); void Write(uint n, ref Prop p, [In, MarshalAs(UnmanagedType.Struct)] ref object v); }
        static Guid jpg = new Guid("19e4a5aa-5662-4fc5-a0c0-1758028e1057"), png = new Guid("1b7cfaf4-713f-473c-bbcd-6137425faeaf"); IFactory fac; public readonly Sink Out = new Sink();
        static void Set(IBag b, string name, ushort vt, object v) { Prop p = new Prop(); p.Type = 1; p.Vt = vt; p.Name = name; b.Write(1, ref p, ref v); }
        // The whole file ends up in Out
        public void Write(Pic p, bool asPng, int quality)
        {
            if (fac == null) fac = (IFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("cacaf262-9370-4615-a13b-9f5539da4c0a"))); if (!asPng && (p.W > 65500 || p.H > 65500)) throw Unreadable.No("The image is too large for JPG"); Out.Clear(); Guid kind = asPng ? png : jpg; IEncoder e = null; IFrame f = null; IBag b = null;
            try { fac.CreateEncoder(ref kind, IntPtr.Zero, out e); e.Initialize(Out, 2); e.CreateNewFrame(out f, out b); if (!asPng) { Set(b, "ImageQuality", 4, quality / 100f); if (p.Rgb) Set(b, "JpegYCrCbSubsampling", 17, (byte)3); } f.Initialize(b); f.SetSize((uint)p.W, (uint)p.H); Guid want = new Guid(p.Rgb ? "6fddc324-4e03-4bfe-b185-3d77768dc90c" : "6fddc324-4e03-4bfe-b185-3d77768dc908"), got = want; f.SetPixelFormat(ref got); if (got != want) throw new DmException("Windows cannot write this kind of picture"); f.WritePixels((uint)p.H, (uint)p.Stride, (uint)(p.Stride * p.H), p.D); f.Commit(); e.Commit(); }
            catch (COMException x) { throw new DmException("Windows could not write the picture: " + x.Message); }
            finally { if (b != null) Marshal.ReleaseComObject(b); if (f != null) Marshal.ReleaseComObject(f); if (e != null) Marshal.ReleaseComObject(e); }
        }
        public void Dispose() { if (fac != null) Marshal.ReleaseComObject(fac); fac = null; }
    }

    // Media Foundation writes MP4 with H.264. Some Windows editions (N, some servers) do not have it
    public sealed class Mp4 : IDisposable
    {
        [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAttr { void a0(); void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void b0(); void b1(); void b2(); void b3(); void b4(); void b5(); void b6(); void b7(); void SetUINT32(ref Guid k, uint v); void SetUINT64(ref Guid k, ulong v); void b8(); void SetGUID(ref Guid k, ref Guid v); }
        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISample { void a0(); void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void b0(); void b1(); void b2(); void b3(); void b4(); void b5(); void b6(); void b7(); void b8(); void b9(); void c0(); void c1(); void c2(); void c3(); void c4(); void c5(); void c6(); void c7(); void c8(); void c9(); void d0(); void d1(); void d2(); void SetSampleTime(long t); void d3(); void SetSampleDuration(long t); void d4(); void d5(); void d6(); void AddBuffer(IBuffer b); }
        [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IBuffer { void Lock(out IntPtr p, out int max, out int now); void Unlock(); void a(); void SetCurrentLength(int n); }
        [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IWriter { void AddStream([MarshalAs(UnmanagedType.IUnknown)] object type, out int i); void SetInputMediaType(int i, [MarshalAs(UnmanagedType.IUnknown)] object type, IntPtr a); void BeginWriting(); void WriteSample(int i, ISample s); void a(); void b(); void c(); void d(); void Finish(); }
        [DllImport("mfplat")] static extern int MFStartup(int v, int f); [DllImport("mfplat", PreserveSig = false)] static extern void MFCreateAttributes(out IAttr a, int n); [DllImport("mfplat", PreserveSig = false)] static extern void MFCreateMediaType([MarshalAs(UnmanagedType.IUnknown)] out object t); [DllImport("mfplat", PreserveSig = false)] static extern void MFCreateSample(out ISample s); [DllImport("mfplat", PreserveSig = false)] static extern void MFCreateMemoryBuffer(int n, out IBuffer b); [DllImport("mfplat", PreserveSig = false)] static extern void MFCreateMFByteStreamOnStream(System.Runtime.InteropServices.ComTypes.IStream s, [MarshalAs(UnmanagedType.IUnknown)] out object b); [DllImport("mfreadwrite", PreserveSig = false)] static extern void MFCreateSinkWriterFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, [MarshalAs(UnmanagedType.IUnknown)] object stream, IAttr a, out IWriter w);
        const string Kind = "-0000-0010-8000-00aa00389b71"; static readonly Guid mKind = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), mSub = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), video = new Guid("73646976" + Kind), h264 = new Guid("34363248" + Kind), nv12 = new Guid("3231564e" + Kind), bits = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), lace = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"), area = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), rate = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"), par = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), prof = new Guid("ad76a80b-2d5c-4e0b-b375-64e520137036"), range = new Guid("c21b8ee5-b956-4071-8daf-325edf5cab11"), matrix = new Guid("3e23d450-2c75-4d25-a00e-b91670d12327"), box = new Guid("150ff23f-4abc-478b-ac4f-e1916fba1cca"), mpeg4 = new Guid("dc6cd05d-b9d0-40ef-bd35-fa622c1ab28a");
        static void Num(object a, Guid k, uint v) { ((IAttr)a).SetUINT32(ref k, v); } static void Two(object a, Guid k, uint x, uint y) { ((IAttr)a).SetUINT64(ref k, (ulong)x << 32 | y); } static void Id(object a, Guid k, Guid v) { ((IAttr)a).SetGUID(ref k, ref v); }
        public static bool TestMissing; static int works; static readonly object gate = new object();
        // Really makes a small film once, so nothing is promised that this computer cannot do. "" or what is missing
        public static string Missing()
        {
            lock (gate)
            {
                if (TestMissing) return Why; if (works == 0) { try { Sink s = new Sink(); using (Mp4 m = new Mp4(s, 64, 64, 15)) { Pic p = new Pic(); p.W = p.H = 64; p.D = new byte[4096]; for (int i = 0; i < 3; i++) m.Add(p); m.Finish(); } works = s.Len > 500 ? 1 : 2; } catch (Exception) { works = 2; } } return works == 1 ? "" : Why;
            }
        }
        const string Why = "This Windows cannot make MP4 (the Media Feature Pack is missing). Films are saved as pictures, one per frame.";
        public const int MaxW = 4096, MaxH = 2304; readonly IWriter w; readonly object stream; readonly int cw, ch, stream0; readonly double fps; long n; readonly bool hd; byte[] nv; bool open;
        // w, h: the size of the pictures. The film gets even numbers and at least 64 x 64
        internal Mp4(Sink to, int pw, int ph, double fps)
        {
            lock (gate) { int e = MFStartup(0x20070, 1); if (e < 0) Marshal.ThrowExceptionForHR(e); } this.fps = fps; cw = Math.Max(64, pw + 1 & ~1); ch = Math.Max(64, ph + 1 & ~1); hd = ch >= 720; uint num = (uint)Math.Round(fps * 1000), den = 1000; IAttr a = null; object o = null, i = null;
            try
            {
                MFCreateMFByteStreamOnStream(to, out stream); MFCreateAttributes(out a, 1); Id(a, box, mpeg4); MFCreateSinkWriterFromURL(null, stream, a, out w); MFCreateMediaType(out o); Id(o, mKind, video); Id(o, mSub, h264); Num(o, bits, (uint)Math.Max(2e6, Math.Min(4e7, cw * (double)ch * fps * 0.2))); Num(o, lace, 2); Two(o, area, (uint)cw, (uint)ch); Two(o, rate, num, den); Two(o, par, 1, 1); Num(o, prof, 100); Num(o, range, 2); Num(o, matrix, hd ? 1u : 2u); w.AddStream(o, out stream0);
                MFCreateMediaType(out i); Id(i, mKind, video); Id(i, mSub, nv12); Num(i, lace, 2); Two(i, area, (uint)cw, (uint)ch); Two(i, rate, num, den); Two(i, par, 1, 1); Num(i, range, 2); Num(i, matrix, hd ? 1u : 2u); w.SetInputMediaType(stream0, i, IntPtr.Zero); w.BeginWriting(); open = true;
            }
            catch { Dispose(); throw; } finally { if (a != null) Marshal.ReleaseComObject(a); if (o != null) Marshal.ReleaseComObject(o); if (i != null) Marshal.ReleaseComObject(i); }
        }
        void Turn(Pic p)
        {
            int size = cw * ch * 3 / 2; if (nv == null) nv = new byte[size]; for (int i = 0; i < cw * ch; i++) nv[i] = 16; for (int i = cw * ch; i < size; i++) nv[i] = 128; int x0 = cw - p.W >> 2 << 1, y0 = ch - p.H >> 2 << 1; if (cw - p.W < 2) x0 = 0; if (ch - p.H < 2) y0 = 0; int ew = Math.Min(cw - x0, p.W + 1 & ~1), eh = Math.Min(ch - y0, p.H + 1 & ~1);   // an odd edge is repeated
            if (!p.Rgb) { for (int y = 0; y < eh; y++) { int s = Math.Min(y, p.H - 1) * p.W, d = (y0 + y) * cw + x0; for (int x = 0; x < ew; x++) nv[d + x] = (byte)(16 + (p.D[s + (x < p.W ? x : p.W - 1)] * 219 + 127) / 255); } return; }
            int yr = hd ? 11966 : 16829, yg = hd ? 40254 : 33039, yb = hd ? 4064 : 6416, ur = hd ? -6596 : -9714, ug = hd ? -22189 : -19070, vg = hd ? -26145 : -24103, vb = hd ? -2639 : -4681, big = 28784;
            for (int y = 0; y < eh; y += 2) for (int x = 0; x < ew; x += 2) { int r = 0, g = 0, b = 0; for (int k = 0; k < 4; k++) { int xx = Math.Min(x + (k & 1), p.W - 1), yy = Math.Min(y + (k >> 1), p.H - 1), s = (yy * p.W + xx) * 3, B = p.D[s], G = p.D[s + 1], R = p.D[s + 2]; r += R; g += G; b += B; nv[(y0 + y + (k >> 1)) * cw + x0 + x + (k & 1)] = (byte)(16 + (yr * R + yg * G + yb * B + 32768 >> 16)); } int c = cw * ch + (y0 + y) / 2 * cw + x0 + x; nv[c] = (byte)(128 + (ur * r + ug * g + big * b + 131072 >> 18)); nv[c + 1] = (byte)(128 + (big * r + vg * g + vb * b + 131072 >> 18)); }
        }
        public void Add(Pic p)
        {
            Turn(p); IBuffer b = null; ISample s = null; try { MFCreateMemoryBuffer(nv.Length, out b); IntPtr to; int m, c; b.Lock(out to, out m, out c); Marshal.Copy(nv, 0, to, nv.Length); b.Unlock(); b.SetCurrentLength(nv.Length); MFCreateSample(out s); s.AddBuffer(b); long t = (long)(n * 1e7 / fps), u = (long)((n + 1) * 1e7 / fps); s.SetSampleTime(t); s.SetSampleDuration(u - t); w.WriteSample(stream0, s); n++; } finally { if (s != null) Marshal.ReleaseComObject(s); if (b != null) Marshal.ReleaseComObject(b); }
        }
        public void Finish() { open = false; w.Finish(); }
        public void Dispose() { if (w != null) Marshal.ReleaseComObject(w); if (stream != null) Marshal.ReleaseComObject(stream); }
    }

    // ---------------------------------------------------------------- the work

    // Memory for large pictures, shared by all threads. Small ones never wait
    sealed class Memory
    {
        [StructLayout(LayoutKind.Sequential)] struct Status { public uint Len, Load; public ulong Total, Avail, A, B, C, D, E; } [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Status s);
        long free; readonly long all; public Memory() { Status s = new Status(); s.Len = 64; long a = 2L << 30; if (GlobalMemoryStatusEx(ref s)) a = (long)Math.Min(s.Total / 4, s.Avail / 2); if (IntPtr.Size == 4) a = Math.Min(a, 500L << 20); all = free = Math.Max(256L << 20, a); }
        public long Take(long n, Func<bool> stop) { n = Math.Min(n, all); lock (this) { while (free < n) { if (stop()) throw new Halt(); Monitor.Wait(this, 200); } free -= n; } return n; }
        public void Give(long n) { lock (this) { free += n; Monitor.PulseAll(this); } }
    }

    // What has been made, so a job that is started again goes on where it was. In blocks with a check number, like the other files of the program
    sealed class Made : IDisposable
    {
        FileStream f; readonly FileStream r; readonly Pen p = new Pen(); readonly KeyMap map = new KeyMap(true); readonly List<KeyValuePair<Key, int>> wait = new List<KeyValuePair<Key, int>>(); readonly bool temp; readonly string file; long at, sure; DateTime wrote = DateTime.UtcNow; readonly Dictionary<string, ulong> lists = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase); public volatile string Problem = "";   // sure: what is after this place was written just before the last stop
        public Made(string file, bool temp)
        {
            this.file = file; this.temp = temp; Win.MakeDir(Win.Parent(file)); f = new FileStream(file, temp ? FileMode.CreateNew : FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite, 4096); byte[] b = null; int n; List<KeyValuePair<long, long>> times = new List<KeyValuePair<long, long>>();
            while (Pen.Next(f, ref b, out n)) { long from = at + 16; int q = 0; try { long t = (long)Pen.Get(b, ref q); times.Add(new KeyValuePair<long, long>(from, t)); while (q < n) { int op = b[q++]; if (op == 1) { Key k = Pen.GetKey(b, ref q); map.Set(k, from + q); Pen.GetVar(b, ref q); Skip(b, ref q); Skip(b, ref q); } else if (op == 2) { string s = Pack.Get(b, q); q = Pack.Next(b, q); lists[s] = Pen.Get(b, ref q); } else break; } } catch (Exception) { break; } at = f.Position; }
            sure = at; if (times.Count > 0) { long end = times[times.Count - 1].Value - TimeSpan.TicksPerMinute * 2; sure = at; for (int i = times.Count - 1; i >= 0 && times[i].Value >= end; i--) sure = times[i].Key; } f.SetLength(at); f.Position = at; r = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
        }
        static void Skip(byte[] b, ref int q) { q = Pack.Next(b, q); }
        public bool Get(Key k, out long where) { lock (this) return map.Get(k, out where); }
        public void Drop(Key k) { lock (this) map.Remove(k); } public bool Fresh(long where) { return where >= sure; }
        byte[] one = new byte[2048];
        // path: in the target folder. row: for tags.csv
        public void Entry(long where, out string path, out long size, out string row) { lock (this) { if (where > at) Write(); r.Position = where; int n = r.Read(one, 0, one.Length), q = 0; while (true) { try { q = 0; size = (long)Pen.GetVar(one, ref q); path = Pack.Get(one, q); q = Pack.Next(one, q); row = Pack.Get(one, q); if (Pack.Next(one, q) > n) throw new InvalidDataException(); return; } catch (Exception) { if (n < one.Length) throw new DmException("The list of finished pictures is damaged"); Array.Resize(ref one, one.Length * 2); r.Position = where; n = r.Read(one, 0, one.Length); } } } }
        public void Add(Key k, long size, string path, string row) { lock (this) { if (p.Empty) p.Long((ulong)DateTime.UtcNow.Ticks); p.Byte(1); p.Key(k); wait.Add(new KeyValuePair<Key, int>(k, p.N)); p.Var((ulong)size); p.Str(path); p.Str(row); if (p.N > 1 << 18 || (DateTime.UtcNow - wrote).TotalSeconds > 1) Write(); } }
        public void List(string path, ulong sum) { lock (this) { if (p.Empty) p.Long((ulong)DateTime.UtcNow.Ticks); p.Byte(2); p.Str(path); p.Long(sum); lists[path] = sum; } }
        public bool WasList(string path, out ulong sum) { lock (this) return lists.TryGetValue(path, out sum); }
        public void Write() { lock (this) { if (p.Empty) return; p.Close(); f.Position = at; f.Write(p.B, 0, p.N); f.Flush(); foreach (KeyValuePair<Key, int> x in wait) map.Set(x.Key, at + x.Value); wait.Clear(); at += p.N; p.Clear(); wrote = DateTime.UtcNow; } }
        public void Dispose() { try { Write(); } finally { r.Dispose(); f.Dispose(); if (temp) Win.Delete(file); } }
    }

    // What one thread needs to make pictures
    sealed class Bench : IDisposable
    {
        public readonly Head H = new Head(); public readonly Frame F = new Frame(); public readonly Pic A = new Pic(), B = new Pic(); public readonly Coder C = new Coder(); public byte[] Raw = new byte[0], Buf = new byte[1 << 16];
        public void Dispose() { C.Dispose(); }
        // Large buffers are not kept
        public void Tidy() { const int most = 32 << 20; if (Raw.Length > most) Raw = new byte[0]; if (F.D.Length > most / 2) F.D = new ushort[0]; if (A.D != null && A.D.Length > most) A.D = null; if (B.D != null && B.D.Length > most) B.D = null; }
        // The picture in the size and with the text that the user wants. mark: kept for the frames of one film
        public Pic Make(Pixels p, int i, int w, int h, ref Label.Mark mark, string[] text) { p.Show(i, A); Pic o = Scale.To(A, w, h, B); if (text != null && mark == null) mark = Label.Make(o.W, o.H, text); if (mark != null) mark.On(o); return o; }
    }

    public static class PicText
    {
        // A tag as people write it
        public static string Nice(string v, string vr)
        {
            v = v.Replace("\r", " ").Replace("\n", " ").Replace("\0", ""); if (vr == "PN") { v = v.Split('=').FirstOrDefault(delegate(string s) { return s.Trim('^', ' ').Length > 0; }) ?? ""; string[] p = v.Split('^'); v = string.Join(" ", p.Select(delegate(string s) { return s.Trim(); }).Where(delegate(string s) { return s.Length > 0; })); } else if (vr == "DA" && v.Length == 8 && v.All(char.IsDigit)) v = v.Substring(0, 4) + "-" + v.Substring(4, 2) + "-" + v.Substring(6, 2); else if (vr == "TM" && v.Length >= 4 && v.Substring(0, 4).All(char.IsDigit)) v = v.Substring(0, 2) + ":" + v.Substring(2, 2); return v.Trim();
        }
        public static string Of(Head h, uint tag) { int i = h.Find(tag); return i < 0 ? "" : Nice(h.At(i), h.VrOf(i)); }
        public static string Name(uint t) { string n = Tags.Name(t); return n.Length == 0 || n == "Private tag" ? Tags.Show(t) : n; }
        internal static string[] Lines(Head h, uint[] tags) { List<string> l = new List<string>(); foreach (uint t in tags) { string v = Of(h, t); if (v.Length > 120) v = v.Substring(0, 120) + "..."; if (v.Length > 0) l.Add(Name(t) + ": " + v); } return l.ToArray(); }
        static string Cell(string s) { if (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '@' || s[0] == '\t' || (s[0] == '-' && s.Length > 1 && !char.IsDigit(s[1])))) s = "'" + s; return s.IndexOfAny(new char[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s; }   // text that looks like a formula is never run by Excel
        internal static string Row(IEnumerable<string> v) { return string.Join(";", v.Select(Cell)); }
    }

    public sealed class ConvertJob : FileJob
    {
        readonly Catalog cat; readonly State st; readonly string root, target, memo, dicom; readonly ConvertOptions o; List<Rec> files; Room room; Memory mem; Made made; bool films, ids; string stamp, from; public string Only = ""; public List<string> Pick; readonly ThreadLocal<Bench> bench = new ThreadLocal<Bench>(delegate() { return new Bench(); }, true);
        public long Pictures, Films, Kept, Held, Other, NoPicture, Lists; public string Mp4Missing = ""; public readonly ConcurrentDictionary<string, int> Reasons = new ConcurrentDictionary<string, int>();   // Kept: were made before. Held: wait for a correction. Other: not DICOM. NoPicture: DICOM without an image. Only: a folder inside the scanned one, when not all of it is wanted. Pick: only these files, in root
        // cat: the scanned folder, or null when root is another folder. dicom: the DICOM folder that is never written in. memo: the folder where it is remembered what is done, or ""
        public ConvertJob(Catalog cat, State st, string root, string target, string dicom, string memo, ConvertOptions o) { this.cat = cat; this.st = st; this.root = root.Length > 3 ? root.TrimEnd('\\') : root; this.target = target; this.dicom = dicom ?? ""; this.memo = memo ?? ""; this.o = o; Title = "Making pictures"; Now = "Finding the files"; }
        // The files. The same for the preview and for the work
        internal static List<Rec> Find(Catalog cat, State st, string root, string only, List<string> pick, ref long held, Func<bool> stop)
        {
            if (pick != null) return Picked(cat, st, pick, ref held);
            List<Rec> l = new List<Rec>(); if (cat != null) { foreach (string s in new string[] { "", "clash" }) foreach (Rec r in cat.Where(s)) if (r.Dup || only.Length > 0 && !Win.Join(r.Dir, "").StartsWith(Win.Join(only, ""), StringComparison.OrdinalIgnoreCase)) continue; else if (r.Need || st != null && st.Exposed(r)) held++; else l.Add(r); return l; }
            Rec last = null; foreach (string p in Files.Tree(root, stop)) { string d = Win.Parent(p); Rec r = new Rec(); r.Dir = last != null && last.Dir == d ? last.Dir : d; r.Name = p.Substring(p.LastIndexOf('\\') + 1); r.Size = -1; l.Add(r); last = r; } return l;
        }
        // Single files. What the scan knows about them is used, so a corrected copy is found
        static List<Rec> Picked(Catalog cat, State st, List<string> pick, ref long held)
        {
            List<Rec> l = new List<Rec>(); HashSet<string> left = new HashSet<string>(pick, StringComparer.OrdinalIgnoreCase), dirs = new HashSet<string>(pick.Select(Win.Parent), StringComparer.OrdinalIgnoreCase); string last = null; bool yes = false;
            if (cat != null) foreach (Rec r in cat.Files) { string d = r.Dir; if (d != last) { last = d; yes = dirs.Contains(d); } if (!yes || !left.Contains(r.Path)) continue; if (r.Need || st != null && st.Exposed(r)) { left.Remove(r.Path); held++; } else if (r.Image) { left.Remove(r.Path); l.Add(r); } }
            foreach (string p in pick) if (left.Remove(p)) { if (st != null && st.Hiding != 0) { held++; continue; } Rec r = new Rec(); r.Dir = Win.Parent(p); r.Name = p.Substring(p.LastIndexOf('\\') + 1); r.Size = -1; l.Add(r); } return l;
        }
        protected override void Run()
        {
            if (o.Image != "jpg" && o.Image != "png") throw new DmException("Choose JPG or PNG"); MayOverwrite = false; Outside(root, target); Outside(dicom, target); if (Files.In(root, target)) throw new DmException("Choose a folder that does not contain the originals"); Win.ForgetFolders(); Win.MakeDir(target); Watch(root, target); room = new Room(this, target); mem = new Memory();
            films = o.Film == "mp4"; if (films) { Mp4Missing = Mp4.Missing(); if (Mp4Missing.Length > 0) { films = false; Log.Enqueue("warn|" + Mp4Missing); } } ids = ByIds(st); stamp = o.Stamp(films) + (ids ? "|ids" : ""); from = Only.Length > 0 ? Only : root; files = Find(cat, st, root, Only, Pick, ref Held, delegate() { return Stop; }); if (Stop) return; Total = files.Count; if (Held > 0) Log.Enqueue("warn|" + Held + " images wait for a correction and are skipped");
            string mark = "pictures-" + Id(target) + ".dat"; made = memo.Length > 0 ? new Made(Win.Join(memo, mark), false) : new Made(Win.Join(target, ".dm-" + Guid.NewGuid().ToString("N") + ".dmtmp"), true);
            try
            {
                Each(files, Math.Max(1, Math.Min(Speed.Max, 2 * Environment.ProcessorCount)), delegate() { return Interlocked.Read(ref Bytes) / 1e5 + Interlocked.Read(ref Done); }, delegate(Rec r, Tray w) { One(r, w); }, null);
                if (!Stop && o.Csv) { Now = "Writing tags.csv"; Csv(); } else if (o.Csv) Log.Enqueue("info|tags.csv is written when all pictures are done"); foreach (KeyValuePair<string, int> k in Reasons.OrderByDescending(delegate(KeyValuePair<string, int> x) { return x.Value; }).Take(20)) Log.Enqueue("warn|" + k.Value + " not converted: " + k.Key);
            }
            finally { made.Dispose(); foreach (Bench b in bench.Values) b.Dispose(); }
        }
        internal static string Id(string p) { Key k = Key.New(); k.Add(Win.Unc(p).TrimEnd('\\').ToUpperInvariant()); return k.ToString().Substring(0, 16); }
        internal static string Rel(string root, string path) { string r = Win.Join(root, ""); return path.StartsWith(r, StringComparison.OrdinalIgnoreCase) ? path.Substring(r.Length) : path.Substring(path.LastIndexOf('\\') + 1); }
        static string Bare(string n) { foreach (string e in new string[] { ".dcm", ".dicom", ".ima" }) if (n.Length > e.Length && n.EndsWith(e, StringComparison.OrdinalIgnoreCase)) return n.Substring(0, n.Length - e.Length); return n; }
        // The path of the new picture in the target folder, without its ending. ids: the images are anonymised, so no name of a file or folder is used, only the IDs of the study and the image
        internal static string Place(Head h, string rel, string layout, bool ids)
        {
            if (ids) rel = (layout == "tree" ? SortJob.Safe(Uid(h, 0x0020000D, "Study")) + "\\" : "") + SortJob.Safe(Uid(h, 0x00080018, "Image"));
            int i = rel.LastIndexOf('\\'); string dir = i < 0 ? "" : rel.Substring(0, i), name = Bare(rel.Substring(i + 1)); if (layout == "tree") { string n = SortJob.Safe(name, 200); return dir.Length == 0 ? n : dir + "\\" + n; }
            string flat = SortJob.Safe((dir.Length == 0 ? "" : dir.Replace("\\", " - ") + " - ") + name, 180); if (layout == "one") return flat; string who = SortJob.Safe((PicText.Of(h, 0x00100010) + " " + PicText.Of(h, 0x00100020)).Trim()); return (who.Length == 0 ? "Unknown patient" : who) + "\\" + flat;
        }
        internal static string Uid(Head h, uint t, string none) { string s = h.Str(t); return s.Length > 0 ? s : none; }
        internal static bool ByIds(State st) { return st != null && st.Hiding != 0; }
        static bool Zeros(byte[] b, int n) { for (int i = 0; i < n; i++) if (b[i] != 0) return false; return true; }
        // Is a picture from before still there? careful: it was written just before the last stop, so a power failure may have left it empty
        static bool There(string path, long size, bool careful)
        {
            Info i; if (Fs.Stat(path, out i) != 0 || i.Size != size) return false; if (!careful) return true; int e; using (SafeFileHandle h = Win.OpenRead(path, out e)) { if (h.IsInvalid || size < 32) return false; byte[] a = new byte[16], b = new byte[16]; if (Win.Read(h, a, 0, 16) < 16) return false; Win.Seek(h, size - 16); if (Win.Read(h, b, 0, 16) < 16 || Zeros(a, 16)) return false; if (a[0] == 255 && a[1] == 0xD8) return b[14] == 255 && b[15] == 0xD9; if (a[0] == 0x89 && a[1] == 0x50) return b[12] == 0xAE && b[13] == 0x42; return !Zeros(b, 16); }
        }
        void No(string path, Unreadable u) { string m = u.Format ? u.Message : (u.Message.IndexOf(':') > 0 ? "The image data is damaged" : u.Message); Reasons.AddOrUpdate(m, 1, delegate(string k, int v) { return v + 1; }); Fail(path, u.Message); }
        // What a picture is remembered by: the file, its size and time, and the settings
        Key Mark(Rec r, string path) { long size = r.Size, time = r.Time; if (size < 0 || path != r.Path) { Info i; int e = Fs.Stat(path, out i); if (e != 0) throw new DmException(Win.Text(e)); size = i.Size; time = i.Written; if (path == r.Path) { r.Size = size; r.Time = time; } } Key k = Key.New(); k.Add(Rel(from, r.Path).ToUpperInvariant()); k.Add(size.ToString()); k.Add(time.ToString()); k.Add(stamp); return k; }
        void One(Rec r, Tray w)
        {
            string path = st == null ? r.Path : st.PathOf(r, root); Key k = Mark(r, path); long where; string was, row; long len; if (made.Get(k, out where)) { made.Entry(where, out was, out len, out row); if (There(Win.Join(target, was), len, made.Fresh(where))) { Interlocked.Increment(ref Kept); return; } made.Drop(k); }
            Bench b = bench.Value; try { Convert1(path, Rel(from, r.Path), k, b, w); } catch (Unreadable u) { No(r.Path, u); } finally { b.Tidy(); }
        }
        void Convert1(string path, string rel, Key k, Bench b, Tray w)
        {
            int e; using (SafeFileHandle f = Win.OpenRead(path, out e))
            {
                if (f.IsInvalid) throw new DmException(Win.Text(e)); Head h = b.H; Kind kind = h.Load(f); if (cat == null && (kind == Kind.NotDicom || kind == Kind.Empty || kind == Kind.Zip)) { Interlocked.Increment(ref Other); return; } if (kind != Kind.Ok) throw new Unreadable(h.Why, false); if (!Pixels.Has(h)) { Interlocked.Increment(ref NoPicture); return; } if (h.CheckEnd(f) != Kind.Ok) throw new Unreadable(h.Why, false);
                long held = 0; try
                {
                    long est = 10L * Big(h, 0x00280010) * Big(h, 0x00280011) * Math.Max(1, Big(h, 0x00280002)); if (est > 32 << 20) held = mem.Take(est, delegate() { return Stop; }); Pixels p; try { p = new Pixels(h, h.Deflated ? null : f, b.F); } catch (IndexOutOfRangeException) { throw Unreadable.Bad("it cannot be understood"); } p.Raw = b.Raw; string place = Place(h, rel, o.Layout, ids); string[] text = o.Burn ? PicText.Lines(h, o.Tags) : null; Label.Mark mark = null; int nw, nh; double tall = p.Tall(); string first; long size;
                    if (p.Frames > 1 && films) first = Film(p, b, w, k, place, text, tall, out size);
                    else
                    {
                        first = ""; size = 0; Scale.Size(p.W, p.H, tall, o.Max, out nw, out nh); int digits = Math.Max(4, p.Frames.ToString().Length); for (int i = 0; i < p.Frames; i++) { if (i > 0 && !Hold()) throw new Halt(); Pic x = b.Make(p, i, nw, nh, ref mark, text); b.C.Write(x, o.Image == "png", o.Quality); Interlocked.Add(ref Bytes, (long)p.W * p.H * p.N * p.Alloc / 8); string n = Save(b.C.Out, place + (p.Frames > 1 ? " frame " + (i + 1).ToString("D" + digits) : "") + "." + o.Image, k, w); if (i == 0) { first = n; size = b.C.Out.Len; } Interlocked.Increment(ref Pictures); }
                    }
                    b.Raw = p.Raw; string row = ""; if (o.Csv) { List<string> v = new List<string>(); v.Add(first.Substring(first.LastIndexOf('\\') + 1)); v.Add(ids ? Uid(h, 0x00080018, "") : rel); v.Add(p.Frames.ToString()); foreach (uint t in o.Tags) v.Add(PicText.Of(h, t)); row = PicText.Row(v); } made.Add(k, size, first, row);
                }
                finally { if (held > 0) mem.Give(held); }
            }
        }
        static long Big(Head h, uint t) { long v; return long.TryParse(h.Str(t).Split('\\')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0; }
        // Gives the file its name, or the next free one. Gives the name in the target folder
        string Free(NewFile n, string rel, Tray w)
        {
            string to = Win.Join(target, rel); for (int nr = 1; ; nr++) { string c = Fs.NumberedPath(to, nr); try { if (!Win.Exists(c) && n.TryName(c, false)) return Rel(target, c); } catch (DmException) { if (!Win.Exists(c)) throw; } int e;   // Windows also says "access denied" when somebody reads the file that has the name
                using (SafeFileHandle x = Win.OpenRead(c, out e)) if (!x.IsInvalid && Fs.Equal(n.H, x, w.Buf)) return Rel(target, c); }
        }
        // A temporary name of its own for every DICOM file, because two of them may want the same picture name at the same time. The same next time, so nothing is left after a power failure
        static string Tmp(string to, Key k) { return Win.Join(Win.Parent(to), ".dm-" + k.ToString().Substring(0, 24) + ".dmtmp"); }
        string Save(Sink s, string rel, Key k, Tray w)
        {
            string to = Win.Join(target, rel); room.Take(s.Len); Win.MakeDir(Win.Parent(to)); using (NewFile n = new NewFile(Tmp(to, k), s.Len)) { n.Write(s.B, (int)s.Len); return Free(n, rel, w); }
        }
        string Film(Pixels p, Bench b, Tray w, Key k0, string place, string[] text, double tall, out long size)
        {
            int nw, nh; Scale.Size(p.W, p.H, tall, o.Max, out nw, out nh); if (nw > Mp4.MaxW || nh > Mp4.MaxH) { double k = Math.Min(Mp4.MaxW / (double)nw, Mp4.MaxH / (double)nh); nw = Math.Max(1, (int)(nw * k)); nh = Math.Max(1, (int)(nh * k)); } string rel = place + ".mp4", to = Win.Join(target, rel); Win.MakeDir(Win.Parent(to)); room.Take(1 << 20); Label.Mark mark = null;
            using (NewFile n = new NewFile(Tmp(to, k0), 0))
            {
                Sink s = new Sink(n.H); long told = 0; try { using (Mp4 m = new Mp4(s, nw, nh, p.Rate())) { for (int i = 0; i < p.Frames; i++) { if (i > 0 && !Hold()) throw new Halt(); m.Add(b.Make(p, i, nw, nh, ref mark, text)); Interlocked.Add(ref Bytes, (long)p.W * p.H * p.N * p.Alloc / 8); if (s.Len - told > 8 << 20) { room.Take(s.Len - told); told = s.Len; } } m.Finish(); } }
                catch (COMException x) { throw new DmException(s.Bad.Length > 0 ? s.Bad : "Windows could not make the film: " + x.Message); } if (s.Bad.Length > 0) throw new DmException(s.Bad); size = s.Len; if (size < 100 || Win.Size(n.H) != size) throw new DmException("Windows could not make the film"); Win.Flush(n.H); string r = Free(n, rel, w); Interlocked.Increment(ref Films); return r;
            }
        }
        // One list per folder. The rows are in the same order as the files
        void Csv()
        {
            made.Write(); Dictionary<string, List<long>> by = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase); string path, row; long size; for (int i = 0; i < files.Count; i++) { long at; try { if (!made.Get(Mark(files[i], st == null ? files[i].Path : st.PathOf(files[i], root)), out at)) continue; } catch (DmException) { continue; } made.Entry(at, out path, out size, out row); int s = path.LastIndexOf('\\'); string d = s < 0 ? "" : path.Substring(0, s); List<long> l; if (!by.TryGetValue(d, out l)) by[d] = l = new List<long>(); l.Add(at); if ((i & 1023) == 0 && !Hold()) return; }
            string head = PicText.Row(new string[] { "Picture", "DICOM file", "Frames" }.Concat(o.Tags.Select(PicText.Name))) + "\r\n"; using (Tray w = new Tray()) foreach (KeyValuePair<string, List<long>> k in by) { if (!Hold()) return; string rel = k.Key.Length == 0 ? "tags.csv" : k.Key + "\\tags.csv"; Try(Win.Join(target, rel), w, delegate() { List1(rel, head, k.Value, w); }); }
        }
        void List1(string rel, string head, List<long> at, Tray w)
        {
            string to = Win.Join(target, rel); ulong sum = 14695981039346656037UL; using (NewFile n = new NewFile(Fs.Tmp(to, ".dmtmp"), 0))
            {
                StringBuilder s = new StringBuilder("\uFEFF" + head); long told = 0; for (int i = 0; i <= at.Count; i++) { if (i < at.Count) { string path, row; long size; made.Entry(at[i], out path, out size, out row); s.Append(row).Append("\r\n"); } if (s.Length > 1 << 18 || i == at.Count) { byte[] b = Encoding.UTF8.GetBytes(s.ToString()); room.Take(b.Length); n.Write(b, b.Length); told += b.Length; foreach (byte x in b) sum = (sum ^ x) * 1099511628211UL; s.Clear(); } }
                // The list from the last time is replaced only when nobody has changed it
                ulong old; if (made.WasList(rel, out old) && Sum(to, w.Buf) == old) n.Name(to, true); else rel = Free(n, rel, w); made.List(rel, sum); Interlocked.Increment(ref Lists);
            }
        }
        static ulong Sum(string p, byte[] buf) { int e; using (SafeFileHandle h = Win.OpenRead(p, out e)) { if (h.IsInvalid) return 0; ulong s = 14695981039346656037UL; int n; while ((n = Win.Read(h, buf, 0, buf.Length)) > 0) for (int i = 0; i < n; i++) s = (s ^ buf[i]) * 1099511628211UL; return s; } }
    }

    // An example for the page, and how much room the pictures need. Writes nothing. Turn: 0 = the first example, 1 and up = another one
    public sealed class ConvertLook : Job
    {
        readonly Catalog cat; readonly State st; readonly string root; readonly ConvertOptions o; public Pic Example; public string From = "", Why = ""; public int Frames = 1; public long Count, Held; public string Only = ""; public List<string> Pick; public int Turn; public double Need = -1; public string Result = "", Mp4Missing = "";
        public ConvertLook(Catalog cat, State st, string root, ConvertOptions o) { this.cat = cat; this.st = st; this.root = root; this.o = o; Title = "Making an example"; }
        protected override void Run()
        {
            if (o.Film == "mp4") Mp4Missing = Mp4.Missing(); List<Rec> l = ConvertJob.Find(cat, st, root, Only, Pick, ref Held, delegate() { return Stop; }); Count = l.Count; if (l.Count == 0 || Stop) return; double sum = 0; int good = 0, tried = 0; System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew();
            using (Bench b = new Bench()) for (int i = 0; i < 12 + 40 && good < 12 && t.ElapsedMilliseconds < 6000 && !Stop; i++)
            {
                int at = i < 12 ? (int)((long)(l.Count - 1) * i / 11) : i - 11; if (at >= l.Count || i < 12 && i > 0 && at == (int)((long)(l.Count - 1) * (i - 1) / 11)) continue; if (i >= 12 && good > 0) break; if (Turn > 0) at = (int)((at + Turn * 7919L) % l.Count); Rec r = l[at]; tried++;
                try
                {
                    string path = st == null ? r.Path : st.PathOf(r, root); int e; using (SafeFileHandle f = Win.OpenRead(path, out e))
                    {
                        if (f.IsInvalid) { Why = Win.Text(e); continue; } Head h = b.H; Kind k = h.Load(f); if (k != Kind.Ok || !Pixels.Has(h) || h.CheckEnd(f) != Kind.Ok) { if (k != Kind.Ok && k != Kind.NotDicom && Why.Length == 0) Why = h.Why; if (k == Kind.NotDicom || k == Kind.Ok) { good += cat == null ? 0 : 1; } continue; } Pixels p = new Pixels(h, h.Deflated ? null : f, b.F); int nw, nh; Scale.Size(p.W, p.H, p.Tall(), o.Max, out nw, out nh); Label.Mark mark = null; Pic x = b.Make(p, p.Frames / 2, nw, nh, ref mark, o.Burn ? PicText.Lines(h, o.Tags) : null); b.C.Write(x, o.Image == "png", o.Quality); good++;
                        sum += p.Frames > 1 && o.Film == "mp4" && Mp4Missing.Length == 0 ? Math.Max(2e6, Math.Min(4e7, nw * (double)nh * p.Rate() * 0.2)) / 8 * p.Frames / p.Rate() : (double)b.C.Out.Len * p.Frames;
                        if (Example == null) { Pic c = new Pic(); c.W = x.W; c.H = x.H; c.Rgb = x.Rgb; c.D = new byte[x.Stride * x.H]; Buffer.BlockCopy(x.D, 0, c.D, 0, c.D.Length); Example = c; From = ConvertJob.Rel(Only.Length > 0 ? Only : root, r.Path); Result = ConvertJob.Place(h, From, o.Layout, ConvertJob.ByIds(st)) + (p.Frames > 1 && o.Film == "mp4" && Mp4Missing.Length == 0 ? ".mp4" : (p.Frames > 1 ? " frame 0001." : ".") + o.Image); Frames = p.Frames; }
                    }
                }
                catch (Unreadable u) { if (Why.Length == 0) Why = u.Message; } catch (DmException u) { if (Why.Length == 0) Why = u.Message; } finally { b.Tidy(); }
            }
            if (good > 0) Need = sum / good * l.Count;
        }
    }

    // How many pictures and films there will be. The scan does not know how many frames a file has, so the beginning of the files is read
    public sealed class ConvertCount : Job
    {
        readonly Catalog cat; readonly State st; readonly string root; public string Only = ""; public List<string> Pick; public long Files, Stills, Films, Frames, None, Held; public bool About;   // Frames: in all films. None: no image. About: not all files were read
        public ConvertCount(Catalog cat, State st, string root) { this.cat = cat; this.st = st; this.root = root; Title = "Counting pictures"; }
        static readonly HashSet<string> one = new HashSet<string>(new string[] { "1", "1.1", "1.1.1", "1.2", "1.2.1", "1.3", "1.3.1", "2", "4", "6", "6.1", "7", "128" }); const string Images = "1.2.840.10008.5.1.4.1.1.";
        protected override void Run()
        {
            List<Rec> l = ConvertJob.Find(cat, st, root, Only, Pick, ref Held, delegate() { return Stop; }), read = l; Files = l.Count; if (Stop || l.Count == 0) return;
            if (l.Count > 20000) { read = new List<Rec>(); foreach (Rec r in l) if (r.M != null && r.M.Sop.StartsWith(Images, StringComparison.Ordinal) && one.Contains(r.M.Sop.Substring(Images.Length))) Stills++; else read.Add(r); }   // kinds of images that never are films
            int n = read.Count, next = -1; if (n == 0) return; long step = 1000003; while (n % step == 0) step += 2; long stills = 0, films = 0, frames = 0, none = 0, seen = 0; System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew();
            All(Math.Min(Math.Min(16, Speed.Max), n), delegate(int x)
            {
                Head h = new Head(); int q; while (!Stop && t.ElapsedMilliseconds < 5000 && (q = Interlocked.Increment(ref next)) < n)
                {
                    Rec r = read[(int)(q * step % n)]; int f = 0; try { string p = st == null ? r.Path : st.PathOf(r, root); if (h.Load(p) == Kind.Ok && Pixels.Has(h) && (!int.TryParse(h.Str(0x00280008).Split('\\')[0].Trim(), out f) || f < 1)) f = 1; } catch (DmException) { }
                    if (f == 0) Interlocked.Increment(ref none); else if (f == 1) Interlocked.Increment(ref stills); else { Interlocked.Increment(ref films); Interlocked.Add(ref frames, f); } Interlocked.Increment(ref seen);
                }
            });
            if (seen == 0) { About = true; Stills += n; return; } double k = (double)n / seen; About = seen < n; Stills += (long)(stills * k); Films = (long)(films * k); Frames = (long)(frames * k); None = (long)(none * k);
        }
    }
}
