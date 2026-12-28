namespace Dm
{
    // The image cannot be shown with certainty. A wrong picture is worse than none, so nothing here ever gives a half one.
    // Format: this way of storing images is not supported. Otherwise the file is damaged
    public sealed class Unreadable : Exception
    {
        public readonly bool Format; public Unreadable(string m, bool format) : base(m) { Format = format; }
        internal static Unreadable No(string m) { return new Unreadable(m, true); }
        internal static Unreadable Bad(string m) { return new Unreadable("The image data is damaged: " + m, false); }
        internal static Unreadable Cut() { return new Unreadable("The image data is cut off", false); }
    }

    // One decoded frame. D has all samples of the first pixel, then of the next. A signed value has its sign in all 16 bits
    sealed class Frame
    {
        public int W, H, N, P; public bool Signed; public int Color; public ushort[] D = new ushort[0];   // P: bits per sample. Color: 0 = as the tags say, 1 = the data itself says YCbCr, 2 = it says RGB
        public void Size(int w, int h, int n, int p) { if (w < 1 || h < 1 || (long)w * h * n > 1 << 29) throw Unreadable.No("The image is too large"); W = w; H = h; N = n; P = p; Signed = false; Color = 0; int k = w * h * n; if (D.Length < k || D.Length > 4L * k + (1 << 20)) D = new ushort[k]; }
    }

    // ---------------------------------------------------------------- RLE (DICOM PS3.5 annex G)
    static class Rle
    {
        // bytes: per sample
        public static void Decode(byte[] b, int at, int end, Frame f, int w, int h, int n, int bytes)
        {
            f.Size(w, h, n, bytes * 8); int size = w * h, segs = n * bytes; if (end - at < 64) throw Unreadable.Cut(); int count = BitConverter.ToInt32(b, at); if (count != segs) throw Unreadable.Bad("RLE has " + count + " parts and not " + segs);
            ushort[] d = f.D; Array.Clear(d, 0, size * n); int[] from = new int[segs + 1]; for (int i = 0; i < segs; i++) { long o = BitConverter.ToUInt32(b, at + 4 + 4 * i); if (o < 64 || o > end - at || (i > 0 && at + o < from[i - 1])) throw Unreadable.Cut(); from[i] = at + (int)o; } from[segs] = end;
            for (int s = 0; s < segs; s++)
            {
                int shift = 8 * (bytes - 1 - s % bytes), q = from[s], stop = from[s + 1], o = s / bytes, x = 0;   // the first part has the high bytes
                while (x < size)
                {
                    if (q >= stop) throw Unreadable.Cut(); int c = (sbyte)b[q++]; if (c == -128) continue;
                    if (c >= 0) { c++; if (q + c > stop) throw Unreadable.Cut(); if (x + c > size) throw Unreadable.Bad("RLE is too long"); for (int i = 0; i < c; i++, o += n) d[o] |= (ushort)(b[q++] << shift); }
                    else { c = 1 - c; if (q >= stop) throw Unreadable.Cut(); if (x + c > size) throw Unreadable.Bad("RLE is too long"); ushort v = (ushort)(b[q++] << shift); for (int i = 0; i < c; i++, o += n) d[o] |= v; }
                    x += c;
                }
                if (stop - q > 16) throw Unreadable.Bad("RLE is too long");
            }
        }
    }

    // ---------------------------------------------------------------- JPEG (ITU-T T.81): baseline, extended 8 and 12 bits, progressive, and lossless
    // The decoder in Windows shows a cut or damaged file as a grey picture without an error, and knows only 8 bits. So this one is used for all of them
    sealed class Huff
    {
        public readonly int[] Look = new int[1024]; readonly int[] max = new int[18], ptr = new int[17]; public readonly byte[] Val; public readonly int Used;
        public Huff(byte[] b, int at, int end)
        {
            if (at + 16 > end) throw Unreadable.Cut(); int sum = 0, next = 0; for (int k = 1; k <= 16; k++) { int c = b[at + k - 1]; ptr[k] = sum - next; sum += c; next += c; if (next > 1 << k) throw Unreadable.Bad("a code table is not valid"); max[k] = c == 0 ? -1 : next - 1; next <<= 1; }
            max[17] = int.MaxValue; if (sum > 256 || at + 16 + sum > end) throw Unreadable.Cut(); Val = new byte[sum]; Buffer.BlockCopy(b, at + 16, Val, 0, sum); Used = 16 + sum;
            for (int i = 0; i < 1024; i++) for (int k = 1; k <= 10; k++) { int v = i >> (10 - k); if (v <= max[k]) { Look[i] = k << 8 | Val[ptr[k] + v]; break; } }
        }
        public int Slow(ulong acc, int n, out int len) { int k = 11; while (k <= 16 && (int)(acc >> (n - k) & ((1u << k) - 1)) > max[k]) k++; if (k > 16) throw Unreadable.Bad("a code does not exist"); len = k; return Val[ptr[k] + (int)(acc >> (n - k) & ((1u << k) - 1))]; }
    }

    // Reads bits up to the next marker. What is read after it is counted, so data that is missing is always noticed
    sealed class BitIn
    {
        readonly byte[] b; readonly int end; public int Q; ulong acc; int n, fake; public BitIn(byte[] b, int at, int end) { this.b = b; Q = at; this.end = end; }
        void Fill()
        {
            while (n <= 48)
            {
                uint v = 0; if (Q < end) { v = b[Q]; if (v != 255) Q++; else if (Q + 1 < end && b[Q + 1] == 0) Q += 2; else { v = 0; fake += 8; } } else fake += 8; acc = acc << 8 | v; n += 8;
            }
        }
        public int Sym(Huff h) { if (n < 16) Fill(); int c = h.Look[(int)(acc >> (n - 10)) & 1023]; if (c != 0) { n -= c >> 8; return c & 255; } int len; c = h.Slow(acc, n, out len); n -= len; return c; }
        public int Bits(int k) { if (k == 0) return 0; if (n < k) Fill(); n -= k; return (int)(acc >> n) & ((1 << k) - 1); }
        public int Bit() { if (n < 1) Fill(); n--; return (int)(acc >> n) & 1; }
        public int Ext(int k) { if (k == 0) return 0; if (n < k) Fill(); n -= k; int v = (int)(acc >> n) & ((1 << k) - 1); return v < 1 << (k - 1) ? v + 1 - (1 << k) : v; }
        public void Check() { if (n < fake) throw Unreadable.Cut(); }
        // All data up to the marker must have been used
        public void Finish() { Check(); if (n - fake > 7 + 16) throw Unreadable.Bad("there is more data than the picture needs"); int left = 0; while (Q < end && !(b[Q] == 255 && Q + 1 < end && b[Q + 1] != 0)) { Q++; if (++left > 2) throw Unreadable.Bad("there is more data than the picture needs"); } acc = 0; n = fake = 0; }
        public void Restart(int nr) { Finish(); while (Q + 1 < end && b[Q] == 255 && b[Q + 1] == 255) Q++; if (Q + 1 >= end) throw Unreadable.Cut(); if (b[Q + 1] != 0xD0 + (nr & 7)) throw Unreadable.Bad("a part is missing"); Q += 2; }
    }

    sealed class Jpg
    {
        sealed class Comp { public int Id, H, V, Tq, W, Hh, Bw, Bh, Pred, Seen; public Huff Dc, Ac; public short[] Coef; public ushort[] Px; public int Stride; public int[] Low; }   // W, Hh: size in samples. Bw, Bh: in blocks, whole MCUs. Low: the lowest bit read for each coefficient
        readonly byte[] b; readonly int end; int q, w, h, p, sof = -1, ri, hmax, vmax, mw, mh; Comp[] cs; readonly int[][] qt = new int[4][]; readonly Huff[] dc = new Huff[4], ac = new Huff[4]; int adobe = -1; bool jfif;
        static readonly int[] zz = { 0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28, 35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63 };
        Jpg(byte[] b, int at, int end) { this.b = b; q = at; this.end = end; }
        public static void Decode(byte[] b, int at, int end, Frame f) { new Jpg(b, at, end).Run(f); }
        int U16(int a) { return b[a] << 8 | b[a + 1]; }
        void Run(Frame f)
        {
            if (end - q < 4 || b[q] != 255 || b[q + 1] != 0xD8) throw Unreadable.Bad("it is not JPEG"); q += 2; while (true)
            {
                if (q + 2 > end) { if (cs != null && sof != 0xC2) break; throw Unreadable.Cut(); }   // only the end marker is missing. The parts are counted below
                if (b[q] != 255) throw Unreadable.Bad("a marker is missing"); int m = b[q + 1]; if (m == 255) { q++; continue; } q += 2; if (m == 0xD9) break; if (m >= 0xD0 && m <= 0xD8 || m == 1) throw Unreadable.Bad("a marker is in the wrong place");
                if (q + 2 > end) throw Unreadable.Cut(); int l = U16(q), a = q + 2, e = q + l; if (l < 2) throw Unreadable.Bad("a marker is not valid"); if (e > end) throw Unreadable.Cut(); q = e;
                switch (m)
                {
                    case 0xC0: case 0xC1: case 0xC2: case 0xC3: Sof(m, a, e, f); break;
                    case 0xC4: while (a < e) { int t = b[a++]; if ((t & 15) > 3 || t >> 4 > 1) throw Unreadable.Bad("a code table is not valid"); Huff x = new Huff(b, a, e); a += x.Used; if (t >> 4 == 0) dc[t & 3] = x; else ac[t & 3] = x; } break;
                    case 0xDB: while (a < e) { int t = b[a++], n = t >> 4 == 0 ? 1 : 2; if ((t & 15) > 3 || t >> 4 > 1 || a + 64 * n > e) throw Unreadable.Bad("a table is not valid"); int[] x = new int[64]; for (int i = 0; i < 64; i++, a += n) x[zz[i]] = n == 1 ? b[a] : U16(a); qt[t & 3] = x; } break;
                    case 0xDD: if (l != 4) throw Unreadable.Bad("a marker is not valid"); ri = U16(a); break;
                    case 0xDA: Scan(a, e, f); break;
                    case 0xE0: if (e - a >= 5 && b[a] == 0x4A && b[a + 1] == 0x46 && b[a + 2] == 0x49 && b[a + 3] == 0x46 && b[a + 4] == 0) jfif = true; break;
                    case 0xEE: if (e - a >= 12 && b[a] == 0x41 && b[a + 1] == 0x64 && b[a + 2] == 0x6F && b[a + 3] == 0x62 && b[a + 4] == 0x65) adobe = b[a + 11]; break;
                    case 0xDC: throw Unreadable.No("This kind of JPEG is not supported (DNL)");
                    default: if (m >= 0xC5 && m <= 0xCF) throw Unreadable.No("This kind of JPEG is not supported (SOF" + (m - 0xC0) + ")"); if (m < 0xE0 && m != 0xDE && m != 0xDF) throw Unreadable.Bad("an unknown marker"); break;
                }
            }
            if (cs == null) throw Unreadable.Cut(); foreach (Comp c in cs) { if (c.Seen == 0) throw Unreadable.Cut(); if (sof == 0xC2) foreach (int x in c.Low) if (x > 0) throw Unreadable.Cut(); }
            if (sof == 0xC2) foreach (Comp c in cs) { int[] t = new int[64]; int[] qq = Quant(c); for (int y = 0; y < c.Bh; y++) for (int x = 0; x < c.Bw; x++) { int o = 64 * (y * c.Bw + x), k = 0; for (int i = 0; i < 64; i++) { int v = c.Coef[o + i]; t[i] = v * qq[i]; k |= v; } Idct(t, c.Px, y * 8 * c.Stride + x * 8, c.Stride); } c.Coef = null; }
            if (sof != 0xC3) Join(f);
            if (cs.Length == 3) { bool names = cs[0].Id == 82 && cs[1].Id == 71 && cs[2].Id == 66, thin = hmax > 1 || vmax > 1; f.Color = sof == 0xC3 ? 0 : (adobe == 0 || names ? 2 : (adobe == 1 || jfif || thin ? 1 : 0)); if (thin && f.Color == 2) throw Unreadable.Bad("the colours are described in two ways"); }
        }
        int[] Quant(Comp c) { int[] x = qt[c.Tq]; if (x == null) throw Unreadable.Bad("a table is missing"); return x; }
        void Sof(int m, int a, int e, Frame f)
        {
            if (cs != null) throw Unreadable.Bad("two pictures in one"); if (e - a < 6) throw Unreadable.Cut(); sof = m; p = b[a]; h = U16(a + 1); w = U16(a + 3); int n = b[a + 5]; if (e - a < 6 + 3 * n || w == 0) throw Unreadable.Bad("the size is not valid"); if (h == 0) throw Unreadable.No("This kind of JPEG is not supported (DNL)");
            if (n != 1 && n != 3) throw Unreadable.No("JPEG with " + n + " colours is not supported"); bool less = m == 0xC3; if (less ? p < 2 || p > 16 : p != 8 && (p != 12 || m == 0xC0)) throw Unreadable.No("JPEG with " + p + " bits is not supported");
            f.Size(w, h, n, p); Comp[] x = new Comp[n]; hmax = vmax = 1; for (int i = 0; i < n; i++) { Comp c = new Comp(); c.Id = b[a + 6 + 3 * i]; c.H = b[a + 7 + 3 * i] >> 4; c.V = b[a + 7 + 3 * i] & 15; c.Tq = b[a + 8 + 3 * i] & 3; if (c.H < 1 || c.H > 4 || c.V < 1 || c.V > 4) throw Unreadable.Bad("the size is not valid"); if (n == 1) c.H = c.V = 1; hmax = Math.Max(hmax, c.H); vmax = Math.Max(vmax, c.V); x[i] = c; for (int j = 0; j < i; j++) if (x[j].Id == c.Id) throw Unreadable.Bad("the size is not valid"); }
            if (less && (hmax > 1 || vmax > 1)) throw Unreadable.No("This kind of lossless JPEG is not supported"); mw = (w + 8 * hmax - 1) / (8 * hmax); mh = (h + 8 * vmax - 1) / (8 * vmax);
            if (!less) foreach (Comp c in x) { if (hmax % c.H != 0 || vmax % c.V != 0) throw Unreadable.No("This kind of JPEG is not supported (colour sampling)"); c.W = (w * c.H + hmax - 1) / hmax; c.Hh = (h * c.V + vmax - 1) / vmax; c.Bw = mw * c.H; c.Bh = mh * c.V; c.Stride = c.Bw * 8; c.Px = new ushort[c.Stride * c.Bh * 8]; if (m == 0xC2) { c.Coef = new short[c.Bw * c.Bh * 64]; c.Low = new int[64]; for (int i = 0; i < 64; i++) c.Low[i] = -1; } }
            cs = x;
        }
        void Scan(int a, int e, Frame f)
        {
            if (cs == null) throw Unreadable.Bad("the size is missing"); int n = b[a]; if (n < 1 || n > cs.Length || e - a != 4 + 2 * n) throw Unreadable.Bad("a marker is not valid"); Comp[] s = new Comp[n]; bool prog = sof == 0xC2; int ss = b[a + 1 + 2 * n], se = b[a + 2 + 2 * n], ah = b[a + 3 + 2 * n] >> 4, al = b[a + 3 + 2 * n] & 15;
            for (int i = 0; i < n; i++) { int id = b[a + 1 + 2 * i], t = b[a + 2 + 2 * i]; foreach (Comp c in cs) if (c.Id == id) s[i] = c; if (s[i] == null || Array.IndexOf(s, s[i]) != i || (t >> 4) > 3 || (t & 15) > 3) throw Unreadable.Bad("a marker is not valid"); s[i].Dc = dc[t >> 4]; s[i].Ac = ac[t & 15]; if (!prog && s[i].Seen++ > 0) throw Unreadable.Bad("a part is there twice"); s[i].Pred = 0; if (!prog && s[i].Dc == null || !prog && sof != 0xC3 && s[i].Ac == null) throw Unreadable.Bad("a code table is missing"); }
            if (sof == 0xC3) { Lossless(s, ss, al, f); return; }
            if (prog)
            {
                if (ss > se || se > 63 || (ss == 0 && se != 0) || (ss > 0 && n != 1) || al > 13 || (ah != 0 && ah != al + 1)) throw Unreadable.Bad("a marker is not valid"); foreach (Comp c in s) { if (ss == 0) c.Seen++; else if (c.Seen == 0) throw Unreadable.Bad("a part is missing"); if (ss == 0 && ah == 0 && c.Dc == null || ss > 0 && c.Ac == null) throw Unreadable.Bad("a code table is missing"); for (int i = ss; i <= se; i++) { if (ah == 0 ? c.Low[i] != -1 : c.Low[i] != ah) throw Unreadable.Bad("a part is missing"); c.Low[i] = al; } }
            }
            else if (ss != 0 || se != 63 || ah != 0 || al != 0) throw Unreadable.Bad("a marker is not valid");
            BitIn r = new BitIn(b, q, end); int[] t64 = new int[64]; int eob = 0, count = 0, rst = 0; bool one = n == 1; int uw = one ? (s[0].W + 7) / 8 : mw, uh = one ? (s[0].Hh + 7) / 8 : mh; int[][] qs = new int[n][]; if (!prog) for (int i = 0; i < n; i++) qs[i] = Quant(s[i]);
            for (int y = 0; y < uh; y++)
            {
                for (int x = 0; x < uw; x++)
                {
                    if (ri > 0 && count == ri) { if (eob > 0) throw Unreadable.Bad("a part is missing"); r.Restart(rst++); count = 0; foreach (Comp c in s) c.Pred = 0; } count++;
                    for (int i = 0; i < n; i++)
                    {
                        Comp c = s[i]; int cw = one ? 1 : c.H, ch = one ? 1 : c.V; for (int v = 0; v < ch; v++) for (int u = 0; u < cw; u++)
                        {
                            int bx = x * cw + u, by = y * ch + v; if (prog) { int o = 64 * (by * c.Bw + bx); if (ss == 0) { if (ah == 0) { int k = r.Sym(c.Dc); if (k > 15) throw Unreadable.Bad("a code is not valid"); c.Pred += r.Ext(k); c.Coef[o] = (short)(c.Pred << al); } else if (r.Bit() == 1) c.Coef[o] |= (short)(1 << al); } else if (ah == 0) First(r, c, o, ss, se, al, ref eob); else Refine(r, c, o, ss, se, al, ref eob); }
                            else { int last = Block(r, c, qs[i], t64); int at = by * 8 * c.Stride + bx * 8; if (last == 0) Flat(t64[0], c.Px, at, c.Stride); else Idct(t64, c.Px, at, c.Stride); }
                        }
                    }
                }
                r.Check();
            }
            if (eob > 0) throw Unreadable.Bad("a part is missing"); r.Finish(); q = r.Q;
        }
        // One block, multiplied with the table. Returns the place of the last value
        int Block(BitIn r, Comp c, int[] qq, int[] t)
        {
            Array.Clear(t, 0, 64); int k = r.Sym(c.Dc); if (k > 15) throw Unreadable.Bad("a code is not valid"); c.Pred += r.Ext(k); if (c.Pred > 65535 || c.Pred < -65535) throw Unreadable.Bad("a value is not valid"); t[0] = c.Pred * qq[0]; int last = 0;
            for (int i = 1; i < 64; i++) { int v = r.Sym(c.Ac), z = v & 15; v >>= 4; if (z == 0) { if (v < 15) { if (v != 0) throw Unreadable.Bad("a code is not valid"); break; } i += 15; if (i > 63) throw Unreadable.Bad("a value is not valid"); continue; } i += v; if (i > 63) throw Unreadable.Bad("a value is not valid"); int o = zz[i]; t[o] = r.Ext(z) * qq[o]; last = i; } return last;
        }
        static void First(BitIn r, Comp c, int o, int ss, int se, int al, ref int eob)
        {
            if (eob > 0) { eob--; return; } for (int i = ss; i <= se; i++) { int v = r.Sym(c.Ac), z = v & 15; v >>= 4; if (z == 0) { if (v < 15) { eob = (1 << v) - 1 + r.Bits(v); return; } i += 15; continue; } i += v; if (i > se) throw Unreadable.Bad("a value is not valid"); c.Coef[o + zz[i]] = (short)(r.Ext(z) << al); }
        }
        static void Refine(BitIn r, Comp c, int o, int ss, int se, int al, ref int eob)
        {
            int p1 = 1 << al, m1 = -1 << al, i = ss; short[] f = c.Coef;
            if (eob == 0)
            {
                for (; i <= se; i++)
                {
                    int v = r.Sym(c.Ac), z = v & 15, s = 0; v >>= 4; if (z > 1) throw Unreadable.Bad("a code is not valid"); if (z == 0) { if (v < 15) { eob = (1 << v) + r.Bits(v); break; } } else s = r.Bit() == 1 ? p1 : m1;
                    for (; i <= se; i++) { int a = o + zz[i]; if (f[a] != 0) { if (r.Bit() == 1 && (f[a] & p1) == 0) f[a] += (short)(f[a] > 0 ? p1 : m1); } else if (--v < 0) break; } if (s != 0) { if (i > se) throw Unreadable.Bad("a value is not valid"); f[o + zz[i]] = (short)s; }
                }
            }
            if (eob > 0) { for (; i <= se; i++) { int a = o + zz[i]; if (f[a] != 0 && r.Bit() == 1 && (f[a] & p1) == 0) f[a] += (short)(f[a] > 0 ? p1 : m1); } eob--; }
        }
        void Flat(int d, ushort[] o, int at, int stride) { int v = Clamp((d + 4 >> 3) + (1 << (p - 1)), (1 << p) - 1); ushort u = (ushort)v; for (int y = 0; y < 8; y++, at += stride) for (int x = 0; x < 8; x++) o[at + x] = u; }
        static int Clamp(int v, int max) { return v < 0 ? 0 : (v > max ? max : v); }
        // The accurate whole number method (Loeffler, Ligtenberg, Moschytz)
        readonly int[] tmp = new int[64];
        void Idct(int[] s, ushort[] o, int at, int stride)
        {
            int[] d = tmp; int pass = p > 8 ? 1 : 2, sh = 13 - pass, rnd = 1 << (sh - 1), max = (1 << p) - 1, mid = 1 << (p - 1);
            for (int i = 0; i < 8; i++)
            {
                if ((s[8 + i] | s[16 + i] | s[24 + i] | s[32 + i] | s[40 + i] | s[48 + i] | s[56 + i]) == 0) { int v = s[i] << pass; d[i] = d[8 + i] = d[16 + i] = d[24 + i] = d[32 + i] = d[40 + i] = d[48 + i] = d[56 + i] = v; continue; }
                int z2 = s[16 + i], z3 = s[48 + i], z1 = (z2 + z3) * 4433, t2 = z1 - z3 * 15137, t3 = z1 + z2 * 6270; z2 = s[i]; z3 = s[32 + i]; int t0 = z2 + z3 << 13, t1 = z2 - z3 << 13, a0 = t0 + t3, a3 = t0 - t3, a1 = t1 + t2, a2 = t1 - t2;
                t0 = s[56 + i]; t1 = s[40 + i]; t2 = s[24 + i]; t3 = s[8 + i]; z1 = t0 + t3; z2 = t1 + t2; z3 = t0 + t2; int z4 = t1 + t3, z5 = (z3 + z4) * 9633; t0 *= 2446; t1 *= 16819; t2 *= 25172; t3 *= 12299; z1 *= -7373; z2 *= -20995; z3 = z3 * -16069 + z5; z4 = z4 * -3196 + z5; t0 += z1 + z3; t1 += z2 + z4; t2 += z2 + z3; t3 += z1 + z4;
                d[i] = a0 + t3 + rnd >> sh; d[56 + i] = a0 - t3 + rnd >> sh; d[8 + i] = a1 + t2 + rnd >> sh; d[48 + i] = a1 - t2 + rnd >> sh; d[16 + i] = a2 + t1 + rnd >> sh; d[40 + i] = a2 - t1 + rnd >> sh; d[24 + i] = a3 + t0 + rnd >> sh; d[32 + i] = a3 - t0 + rnd >> sh;
            }
            sh = 13 + pass + 3; rnd = (1 << (sh - 1)) + (mid << sh);
            for (int k = 0; k < 64; k += 8, at += stride)
            {
                int z2 = d[k + 2], z3 = d[k + 6], z1 = (z2 + z3) * 4433, t2 = z1 - z3 * 15137, t3 = z1 + z2 * 6270; z2 = d[k]; z3 = d[k + 4]; int t0 = z2 + z3 << 13, t1 = z2 - z3 << 13, a0 = t0 + t3, a3 = t0 - t3, a1 = t1 + t2, a2 = t1 - t2;
                t0 = d[k + 7]; t1 = d[k + 5]; t2 = d[k + 3]; t3 = d[k + 1]; z1 = t0 + t3; z2 = t1 + t2; z3 = t0 + t2; int z4 = t1 + t3, z5 = (z3 + z4) * 9633; t0 *= 2446; t1 *= 16819; t2 *= 25172; t3 *= 12299; z1 *= -7373; z2 *= -20995; z3 = z3 * -16069 + z5; z4 = z4 * -3196 + z5; t0 += z1 + z3; t1 += z2 + z4; t2 += z2 + z3; t3 += z1 + z4;
                o[at] = (ushort)Clamp(a0 + t3 + rnd >> sh, max); o[at + 7] = (ushort)Clamp(a0 - t3 + rnd >> sh, max); o[at + 1] = (ushort)Clamp(a1 + t2 + rnd >> sh, max); o[at + 6] = (ushort)Clamp(a1 - t2 + rnd >> sh, max); o[at + 2] = (ushort)Clamp(a2 + t1 + rnd >> sh, max); o[at + 5] = (ushort)Clamp(a2 - t1 + rnd >> sh, max); o[at + 3] = (ushort)Clamp(a3 + t0 + rnd >> sh, max); o[at + 4] = (ushort)Clamp(a3 - t0 + rnd >> sh, max);
            }
        }
        // Puts the colours together. Colours that are stored with fewer points are spread softly over the picture
        void Join(Frame f)
        {
            int n = cs.Length; ushort[] d = f.D; for (int i = 0; i < n; i++)
            {
                Comp c = cs[i]; int fx = hmax / c.H, fy = vmax / c.V; if (fx == 1 && fy == 1) { for (int y = 0; y < h; y++) { int a = y * c.Stride, o = y * w * n + i; if (n == 1) Buffer.BlockCopy(c.Px, a * 2, d, o * 2, w * 2); else for (int x = 0; x < w; x++, o += n) d[o] = c.Px[a + x]; } c.Px = null; continue; }
                bool sx = fx == 2 && c.W > 2, sy = fy == 2 && c.Hh > 1; int[] row = new int[c.W]; ushort[] px = c.Px;
                for (int y = 0; y < h; y++)
                {
                    int cy = y / fy, a = cy * c.Stride, near = sy ? Math.Max(0, Math.Min(c.Hh - 1, (y & 1) == 0 ? cy - 1 : cy + 1)) * c.Stride : a; for (int x = 0; x < c.W; x++) row[x] = 3 * px[a + x] + px[near + x]; int o = y * w * n + i;   // four times the value
                    if (!sx) for (int x = 0; x < w; x++, o += n) d[o] = (ushort)(row[x / fx] + 2 >> 2); else for (int x = 0; x < w; x++, o += n) { int cx = x >> 1, k = Math.Max(0, Math.Min(c.W - 1, (x & 1) == 0 ? cx - 1 : cx + 1)); d[o] = (ushort)(3 * row[cx] + row[k] + ((x & 1) == 0 ? 8 : 7) >> 4); }
                }
                c.Px = null;
            }
        }
        // Process 14, all seven ways to guess the next value
        void Lossless(Comp[] s, int sel, int pt, Frame f)
        {
            if (sel < 1 || sel > 7 || pt >= p) throw Unreadable.Bad("a marker is not valid"); int n = s.Length, all = cs.Length; if (ri > 0 && ri % w != 0) throw Unreadable.No("This kind of lossless JPEG is not supported"); int lines = ri / w, rst = 0, first = 1 << (p - pt - 1), over = 0, lim = ~((1 << (p - pt)) - 1); ushort[] d = f.D; int[] off = new int[n]; for (int i = 0; i < n; i++) { off[i] = Array.IndexOf(cs, s[i]); foreach (byte v in s[i].Dc.Val) if (v > 16) throw Unreadable.Bad("a code table is not valid"); }
            BitIn r = new BitIn(b, q, end); int step = w * all; bool top = true;
            for (int y = 0; y < h; y++)
            {
                if (y > 0) { top = false; if (lines > 0 && y % lines == 0) { r.Restart(rst++); top = true; } } int o = y * step;
                for (int x = 0; x < w; x++, o += all) for (int i = 0; i < n; i++)
                {
                    int z = r.Sym(s[i].Dc), k = o + off[i], v, diff = z == 16 ? 32768 : r.Ext(z);
                    if (x == 0) v = top ? first : d[k - step]; else if (top || sel == 1) v = d[k - all]; else { int ra = d[k - all], rb = d[k - step], rc = d[k - step - all]; switch (sel) { case 2: v = rb; break; case 3: v = rc; break; case 4: v = ra + rb - rc; break; case 5: v = ra + (rb - rc >> 1); break; case 6: v = rb + (ra - rc >> 1); break; default: v = ra + rb >> 1; break; } }
                    v = v + diff & 0xFFFF; over |= v; d[k] = (ushort)v;
                }
                r.Check(); if ((over & lim) != 0) throw Unreadable.Bad("a value is not valid");
            }
            r.Finish(); q = r.Q; if (pt > 0) for (int i = 0; i < n; i++) for (int k = off[i], e = w * h * all; k < e; k += all) d[k] = (ushort)(d[k] << pt);
        }
    }

    // ---------------------------------------------------------------- JPEG-LS (ITU-T T.87), lossless and near lossless
    sealed class Jls
    {
        readonly byte[] b; readonly int end; int q, w, h, p, n, near, maxv, t1, t2, t3, reset, range, qbpp, limit, step; bool any; int lmax, l1, l2, l3, lreset; readonly int[] A = new int[367], B = new int[365], C = new int[365], N = new int[367], Nn = new int[2]; sbyte[] quant; int[] ids; bool[] seen;
        static readonly int[] J = { 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 9, 10, 11, 12, 13, 14, 15 };
        Jls(byte[] b, int at, int end) { this.b = b; q = at; this.end = end; }
        public static void Decode(byte[] b, int at, int end, Frame f) { new Jls(b, at, end).Run(f); }
        int U16(int a) { return b[a] << 8 | b[a + 1]; }
        void Run(Frame f)
        {
            if (end - q < 4 || b[q] != 255 || b[q + 1] != 0xD8) throw Unreadable.Bad("it is not JPEG-LS"); q += 2;
            while (true)
            {
                if (q + 2 > end) { if (any) break; throw Unreadable.Cut(); } if (b[q] != 255) throw Unreadable.Bad("a marker is missing"); int m = b[q + 1]; if (m == 255) { q++; continue; } q += 2; if (m == 0xD9) break; if (q + 2 > end) throw Unreadable.Cut(); int l = U16(q), a = q + 2, e = q + l; if (l < 2) throw Unreadable.Bad("a marker is not valid"); if (e > end) throw Unreadable.Cut(); q = e;
                if (m == 0xF7)
                {
                    if (any || l < 11) throw Unreadable.Bad("the size is not valid"); any = true; p = b[a]; h = U16(a + 1); w = U16(a + 3); n = b[a + 5]; if (l != 8 + 3 * n || p < 2 || p > 16 || w == 0 || h == 0) throw Unreadable.Bad("the size is not valid"); if (n != 1 && n != 3) throw Unreadable.No("JPEG-LS with " + n + " colours is not supported"); ids = new int[n]; seen = new bool[n];
                    for (int i = 0; i < n; i++) { ids[i] = b[a + 6 + 3 * i]; if (b[a + 7 + 3 * i] != 0x11) throw Unreadable.No("This kind of JPEG-LS is not supported (colour sampling)"); } f.Size(w, h, n, p);
                }
                else if (m == 0xF8) { if (l != 13 || b[a] != 1) throw Unreadable.No("This kind of JPEG-LS is not supported (tables)"); lmax = U16(a + 1); l1 = U16(a + 3); l2 = U16(a + 5); l3 = U16(a + 7); lreset = U16(a + 9); }
                else if (m == 0xDA) Scan(a, e, f); else if (m == 0xDD) { if (l != 4 || U16(a) != 0) throw Unreadable.No("This kind of JPEG-LS is not supported (restart)"); }
                else if (m == 0xE8) { if (e - a >= 5 && b[a] == 0x6D && b[a + 1] == 0x72 && b[a + 2] == 0x66 && b[a + 3] == 0x78 && b[a + 4] != 0) throw Unreadable.No("This kind of JPEG-LS is not supported (colour transform)"); }
                else if (m < 0xE0 && m != 0xDE) throw Unreadable.Bad("an unknown marker");
            }
            if (!any) throw Unreadable.Cut(); foreach (bool s in seen) if (!s) throw Unreadable.Cut();
        }
        static int Cl(int v, int low, int max) { return v > max || v < low ? low : v; }
        void Scan(int a, int e, Frame f)
        {
            if (!any) throw Unreadable.Bad("the size is missing"); int k = b[a]; if (k < 1 || k > n || e - a != 4 + 2 * k) throw Unreadable.Bad("a marker is not valid"); int[] at = new int[k]; for (int i = 0; i < k; i++) { at[i] = Array.IndexOf(ids, (int)b[a + 1 + 2 * i]); if (at[i] < 0 || seen[at[i]]) throw Unreadable.Bad("a marker is not valid"); seen[at[i]] = true; if (b[a + 2 + 2 * i] != 0) throw Unreadable.No("This kind of JPEG-LS is not supported (tables)"); }
            near = b[a + 1 + 2 * k]; int ilv = b[a + 2 + 2 * k]; if (b[a + 3 + 2 * k] != 0) throw Unreadable.No("This kind of JPEG-LS is not supported (point transform)"); if (ilv > 2 || (ilv == 0) != (k == 1)) { if (!(k == 1 && ilv <= 2)) throw Unreadable.Bad("a marker is not valid"); ilv = 0; }
            maxv = lmax > 0 ? lmax : (1 << p) - 1; if (maxv > (1 << p) - 1 || near > Math.Min(255, maxv / 2)) throw Unreadable.Bad("a value is not valid"); int d1, d2, d3; if (maxv >= 128) { int x = Math.Min(maxv, 4095) + 128 >> 8; d1 = Cl(x + 2 + 3 * near, near + 1, maxv); d2 = Cl(4 * x + 3 + 5 * near, d1, maxv); d3 = Cl(17 * x + 4 + 7 * near, d2, maxv); } else { int x = 256 / (maxv + 1); d1 = Cl(Math.Max(2, 3 / x + 3 * near), near + 1, maxv); d2 = Cl(Math.Max(3, 7 / x + 5 * near), d1, maxv); d3 = Cl(Math.Max(4, 21 / x + 7 * near), d2, maxv); }
            t1 = l1 > 0 ? l1 : d1; t2 = l2 > 0 ? l2 : d2; t3 = l3 > 0 ? l3 : d3; reset = lreset > 0 ? lreset : 64; if (t1 < near + 1 || t2 < t1 || t3 < t2 || t3 > maxv || reset < 3) throw Unreadable.Bad("a value is not valid");
            step = 2 * near + 1; range = (maxv + 2 * near) / step + 1; qbpp = 0; while (1 << qbpp < range) qbpp++; int bpp = 1; while (1 << bpp < maxv + 1) bpp++; bpp = Math.Max(2, bpp); limit = 2 * (bpp + Math.Max(8, bpp));
            int a0 = Math.Max(2, range + 32 >> 6); for (int i = 0; i < 367; i++) { A[i] = a0; N[i] = 1; } Array.Clear(B, 0, 365); Array.Clear(C, 0, 365); Nn[0] = Nn[1] = 0; if (quant == null || quant.Length != 2 * maxv + 1) quant = new sbyte[2 * maxv + 1]; for (int d = -maxv; d <= maxv; d++) quant[d + maxv] = (sbyte)(d <= -t3 ? -4 : (d <= -t2 ? -3 : (d <= -t1 ? -2 : (d < -near ? -1 : (d <= near ? 0 : (d < t1 ? 1 : (d < t2 ? 2 : (d < t3 ? 3 : 4))))))));
            acc = 0; bits = 0; fake = 0; was = false; int[][] prev = new int[k][], cur = new int[k][]; for (int i = 0; i < k; i++) { prev[i] = new int[w + 2]; cur[i] = new int[w + 2]; } int[] run = new int[k]; ushort[] o = f.D;
            for (int y = 0; y < h; y++)
            {
                for (int i = 0; i < k; i++) { prev[i][w + 1] = prev[i][w]; cur[i][0] = prev[i][1]; }
                if (ilv == 2) Triple(prev, cur, run); else for (int i = 0; i < k; i++) Line(prev[i], cur[i], ref run[i]);
                if (bits < fake) throw Unreadable.Cut(); for (int i = 0; i < k; i++) { int[] c = cur[i]; int z = y * w * n + at[i]; for (int x = 1; x <= w; x++, z += n) o[z] = (ushort)c[x]; int[] t = prev[i]; prev[i] = c; cur[i] = t; }
            }
            // Up to the marker there may only be the last bits
            if (bits - fake > 15) throw Unreadable.Bad("there is more data than the picture needs"); int left = 0; while (q < end && !(b[q] == 255 && q + 1 < end && b[q + 1] >= 128)) { q++; if (++left > 2) throw Unreadable.Bad("there is more data than the picture needs"); }
        }
        ulong acc; int bits, fake; bool was;
        // After a byte with only ones the next has seven bits
        void Fill() { while (bits <= 48) { if (q >= end || b[q] == 255 && (q + 1 >= end || b[q + 1] >= 128)) { acc <<= 8; bits += 8; fake += 8; } else { int v = b[q++], c = was ? 7 : 8; acc = acc << c | (uint)v; bits += c; was = v == 255; } } }
        int Bit() { if (bits < 1) Fill(); bits--; return (int)(acc >> bits) & 1; }
        int Bits(int k) { if (k == 0) return 0; if (bits < k) Fill(); bits -= k; return (int)(acc >> bits) & ((1 << k) - 1); }
        int Golomb(int k, int lim) { int z = 0, most = lim - qbpp - 1; while (Bit() == 0) if (++z > most) throw bits < fake ? Unreadable.Cut() : Unreadable.Bad("a code does not exist"); return z < most ? (z << k) + Bits(k) : Bits(qbpp) + 1; }
        int Fix(int v) { if (v < -near) v += range * step; else if (v > maxv + near) v -= range * step; return v < 0 ? 0 : (v > maxv ? maxv : v); }
        int Regular(int s, int ra, int rb, int rc)
        {
            int sign = 1; if (s < 0) { s = -s; sign = -1; } int px = rc >= Math.Max(ra, rb) ? Math.Min(ra, rb) : (rc <= Math.Min(ra, rb) ? Math.Max(ra, rb) : ra + rb - rc); px += sign * C[s]; px = px < 0 ? 0 : (px > maxv ? maxv : px);
            int k = 0, nn = N[s], aa = A[s]; while (nn << k < aa) k++; int m = Golomb(k, limit), err; if (near == 0 && k == 0 && 2 * B[s] <= -nn) err = (m & 1) == 1 ? m >> 1 : -(m >> 1) - 1; else err = (m & 1) == 0 ? m >> 1 : -(m + 1 >> 1);
            int bb = B[s] + err * step; aa += Math.Abs(err); if (nn == reset) { aa >>= 1; bb = bb >= 0 ? bb >> 1 : -(1 - bb >> 1); nn >>= 1; } nn++; if (bb <= -nn) { bb += nn; if (C[s] > -128) C[s]--; if (bb <= -nn) bb = 1 - nn; } else if (bb > 0) { bb -= nn; if (C[s] < 127) C[s]++; if (bb > 0) bb = 0; } A[s] = aa; B[s] = bb; N[s] = nn; if (aa > 1 << 28) throw Unreadable.Bad("a value is not valid");
            return Fix(px + sign * err * step);
        }
        // The value that ends a run
        int Stop(int ra, int rb, int type, int run)
        {
            int c = 365 + type, t = type == 1 ? A[c] + (N[c] >> 1) : A[c], k = 0; while (N[c] << k < t) k++; int m = Golomb(k, limit - J[run] - 1), x = m + type, map = x & 1, err = x + map >> 1; if ((k != 0 || 2 * Nn[type] >= N[c]) == (map == 1)) err = -err;
            if (err < 0) Nn[type]++; A[c] += m + 1 - type >> 1; if (N[c] == reset) { A[c] >>= 1; N[c] >>= 1; Nn[type] >>= 1; } N[c]++; if (A[c] > 1 << 28) throw Unreadable.Bad("a value is not valid"); return type == 1 ? Fix(ra + err * step) : Fix(rb + err * step * (rb >= ra ? 1 : -1));
        }
        // How many values are the same as the one before. rest: how many are left in the line
        int Run(int rest, ref int run) { int len = 0; while (true) { if (Bit() == 1) { int c = 1 << J[run]; if (c <= rest - len) { len += c; if (run < 31) run++; } else len = rest; if (len == rest) return len; } else { len += Bits(J[run]); if (len >= rest) throw bits < fake ? Unreadable.Cut() : Unreadable.Bad("a value is not valid"); return len; } if (bits < fake) throw Unreadable.Cut(); } }
        void Line(int[] pr, int[] cu, ref int run)
        {
            int m = maxv; for (int x = 1; x <= w; x++)
            {
                int ra = cu[x - 1], rb = pr[x], rc = pr[x - 1], rd = pr[x + 1], s = 81 * quant[rd - rb + m] + 9 * quant[rb - rc + m] + quant[rc - ra + m]; if (s != 0) { cu[x] = Regular(s, ra, rb, rc); continue; }
                int len = Run(w - x + 1, ref run); for (int i = 0; i < len; i++) cu[x++] = ra; if (x > w) break; rb = pr[x]; cu[x] = Stop(ra, rb, Math.Abs(ra - rb) <= near ? 1 : 0, run); if (run > 0) run--;
            }
        }
        void Triple(int[][] pr, int[][] cu, int[] run)
        {
            int m = maxv, k = pr.Length; int[] s = new int[k]; for (int x = 1; x <= w; x++)
            {
                int any = 0; for (int i = 0; i < k; i++) { int[] u = pr[i]; s[i] = 81 * quant[u[x + 1] - u[x] + m] + 9 * quant[u[x] - u[x - 1] + m] + quant[u[x - 1] - cu[i][x - 1] + m]; any |= s[i]; } if (any != 0) { for (int i = 0; i < k; i++) cu[i][x] = Regular(s[i], cu[i][x - 1], pr[i][x], pr[i][x - 1]); continue; }
                int len = Run(w - x + 1, ref run[0]); for (int i = 0; i < k; i++) { int v = cu[i][x - 1]; for (int j = 0; j < len; j++) cu[i][x + j] = v; } x += len; if (x > w) break; for (int i = 0; i < k; i++) cu[i][x] = Stop(cu[i][x - 1], pr[i][x], 0, run[0]); if (run[0] > 0) run[0]--;
            }
        }
    }

    // ---------------------------------------------------------------- JPEG 2000 (ITU-T T.800), lossless and lossy
    sealed class J2k
    {
        sealed class Cod { public bool Sop, Eph, Mct, Rev; public int Prog, Layers, Levels, Cw, Ch, Style; public int[] Pw, Ph; public Cod Copy() { return (Cod)MemberwiseClone(); } }
        sealed class Qnt { public int Style, Guard; public int[] Exp, Man; }
        sealed class Seg { public int Passes, Max, Len; public readonly List<int> At = new List<int>(); }   // At: place and length of each piece
        sealed class Cblk { public int X0, Y0, X1, Y1, Zero, Lb, Passes; public bool In; public List<Seg> Segs; }
        sealed class Tree
        {
            readonly int[] val, low, lw, off; public Tree(int w, int h) { List<int> a = new List<int>(), o = new List<int>(); int n = 0; while (true) { a.Add(w); o.Add(n); n += w * h; if (w * h <= 1) break; w = w + 1 >> 1; h = h + 1 >> 1; } lw = a.ToArray(); off = o.ToArray(); val = new int[n]; low = new int[n]; for (int i = 0; i < n; i++) val[i] = int.MaxValue; }
            // Is the value of this leaf less than t?
            public bool Under(Hdr r, int x, int y, int t) { int l = 0; for (int k = lw.Length - 1; k >= 0; k--) { int i = off[k] + (y >> k) * lw[k] + (x >> k); if (l > low[i]) low[i] = l; else l = low[i]; while (l < t && l < val[i]) if (r.Bit() == 1) val[i] = l; else l++; low[i] = l; } return val[off[0] + y * lw[0] + x] < t; }
        }
        sealed class Hdr { readonly byte[] b; readonly int end; public int Q; int acc, n; bool ff; public Hdr(byte[] b, int q, int end) { this.b = b; Q = q; this.end = end; } public int Bit() { if (n == 0) { if (Q >= end) throw Unreadable.Cut(); acc = b[Q++]; n = ff ? 7 : 8; if (ff && acc > 127) throw Unreadable.Bad("a header is not valid"); ff = acc == 255; } n--; return acc >> n & 1; } public int Bits(int k) { int v = 0; while (k-- > 0) v = v << 1 | Bit(); return v; } public void Align() { n = 0; if (ff) { if (Q >= end) throw Unreadable.Cut(); Q++; ff = false; } } }
        sealed class Band { public int X0, Y0, X1, Y1, Kind, Px, Py, Mb; public float Step; }   // Kind: 0 LL, 1 HL, 2 LH, 3 HH. Px, Py: where it is in the array of the tile
        sealed class Prec { public Cblk[][] Blocks; public int[] Nw, Nh; public Tree[] Inc, Zer; public int Next; }
        sealed class Res { public int X0, Y0, X1, Y1, Np, Nq, Pw, Ph; public Band[] Bands; public Prec[] Precs; }
        sealed class Tile { public int Nr; public bool Any; public Cod[] Cods; public Qnt[] Qs; public bool[] OwnC, OwnQ; public MemoryStream Data = new MemoryStream(); public int Part; }
        struct Step { public Prec P; public Res R; public long A, B; }

        readonly byte[] b; readonly int end; int x1, y1, x0, y0, tw, th, tx, ty, nc; int[] prec; bool[] sgn; Cod[] cods; Qnt[] qs; bool[] ownC, ownQ; bool gotC, gotQ;
        J2k(byte[] b, int at, int end) { this.b = b; this.end = end; q = at; } int q;
        public static void Decode(byte[] b, int at, int end, Frame f) { new J2k(b, at, end).Run(f); }
        int U16(int a) { return b[a] << 8 | b[a + 1]; } int I32(int a) { int v = b[a] << 24 | b[a + 1] << 16 | b[a + 2] << 8 | b[a + 3]; if (v < 0) throw Unreadable.Bad("the size is not valid"); return v; }
        static int Up(int a, int s) { return (int)((long)a + (1L << s) - 1 >> s); } static int Div(int a, int d) { return (int)(((long)a + d - 1) / d); }
        void Run(Frame f)
        {
            if (end - q < 4) throw Unreadable.Cut(); if (b[q] != 255 || b[q + 1] != 0x4F) throw Unreadable.Bad("it is not JPEG 2000"); q += 2; Tile[] tiles = null; Tile t = null; int bodyEnd = 0;
            while (true)
            {
                if (q + 2 > end) { if (t == null && tiles != null && Array.IndexOf(tiles, null) < 0) break; throw Unreadable.Cut(); }   // only the end marker is missing. The packets are counted below
                if (b[q] != 255) throw Unreadable.Bad("a marker is missing"); int m = b[q + 1]; q += 2; if (m == 0xD9) break;
                if (m == 0x93)
                {
                    if (t == null || bodyEnd == 0) throw Unreadable.Bad("a marker is in the wrong place"); if (bodyEnd < 0) { bodyEnd = end; while (bodyEnd > q && b[bodyEnd - 1] == 0) bodyEnd--; bodyEnd -= 2; if (bodyEnd < q || b[bodyEnd] != 255 || b[bodyEnd + 1] != 0xD9) throw Unreadable.Cut(); } if (bodyEnd < q || bodyEnd > end) throw Unreadable.Cut(); t.Data.Write(b, q, bodyEnd - q); q = bodyEnd; t = null; continue;
                }
                if (q + 2 > end) throw Unreadable.Cut(); int l = U16(q), a = q + 2, e = q + l; if (l < 2) throw Unreadable.Bad("a marker is not valid"); if (e > end) throw Unreadable.Cut(); q = e;
                switch (m)
                {
                    case 0x51: Siz(a, e, f); int nt = Div(x1 - tx, tw) * Div(y1 - ty, th); if (nt < 1 || nt > 65535) throw Unreadable.Bad("the size is not valid"); tiles = new Tile[nt]; break;
                    case 0x90:
                        if (tiles == null || !gotC || !gotQ || t != null || l != 10) throw Unreadable.Bad("a marker is in the wrong place"); int nr = U16(a), len = I32(a + 2); if (nr >= tiles.Length) throw Unreadable.Bad("a part is not valid"); t = tiles[nr]; if (t == null) { t = tiles[nr] = new Tile(); t.Nr = nr; t.Cods = (Cod[])cods.Clone(); t.Qs = (Qnt[])qs.Clone(); t.OwnC = new bool[nc]; t.OwnQ = new bool[nc]; } if (b[a + 6] != t.Part) throw Unreadable.Bad("a part is missing"); t.Part++;
                        bodyEnd = len == 0 ? -1 : e - 12 + len; if (len != 0 && (len < 14 || bodyEnd > end)) throw Unreadable.Cut(); break;
                    case 0x52: Need(); Cod c = new Cod(); int s = b[a]; c.Sop = (s & 2) != 0; c.Eph = (s & 4) != 0; c.Prog = b[a + 1]; c.Layers = U16(a + 2); c.Mct = b[a + 4] != 0; if (c.Prog > 4 || c.Layers < 1 || b[a + 4] > 1) throw Unreadable.Bad("a marker is not valid"); Spc(c, a + 5, e, (s & 1) != 0); for (int i = 0; i < nc; i++) if (t == null ? !ownC[i] : !t.OwnC[i]) (t == null ? cods : t.Cods)[i] = c; else { Cod o = (t == null ? cods : t.Cods)[i]; o.Sop = c.Sop; o.Eph = c.Eph; o.Prog = c.Prog; o.Layers = c.Layers; o.Mct = c.Mct; } if (t == null) gotC = true; break;
                    case 0x53: Need(); { int k = nc < 257 ? b[a] : U16(a); a += nc < 257 ? 1 : 2; if (k >= nc) throw Unreadable.Bad("a marker is not valid"); Cod[] to = t == null ? cods : t.Cods; Cod x = to[k] == null ? new Cod() : to[k].Copy(); Spc(x, a + 1, e, (b[a] & 1) != 0); to[k] = x; (t == null ? ownC : t.OwnC)[k] = true; } break;
                    case 0x5C: Need(); { Qnt x = Quant(a, e); for (int i = 0; i < nc; i++) if (t == null ? !ownQ[i] : !t.OwnQ[i]) (t == null ? qs : t.Qs)[i] = x; if (t == null) gotQ = true; } break;
                    case 0x5D: Need(); { int k = nc < 257 ? b[a] : U16(a); a += nc < 257 ? 1 : 2; if (k >= nc) throw Unreadable.Bad("a marker is not valid"); (t == null ? qs : t.Qs)[k] = Quant(a, e); (t == null ? ownQ : t.OwnQ)[k] = true; } break;
                    case 0x55: case 0x57: case 0x58: case 0x63: case 0x64: break;
                    case 0x50: throw Unreadable.No("High throughput JPEG 2000 is not supported"); case 0x5E: throw Unreadable.No("This kind of JPEG 2000 is not supported (RGN)"); case 0x5F: throw Unreadable.No("This kind of JPEG 2000 is not supported (POC)"); case 0x60: case 0x61: throw Unreadable.No("This kind of JPEG 2000 is not supported (packed headers)");
                    default: throw Unreadable.Bad("an unknown marker");
                }
            }
            if (tiles == null || t != null) throw Unreadable.Cut(); foreach (Tile z in tiles) if (z == null) throw Unreadable.Cut(); foreach (Tile z in tiles) { One(z, f); z.Data = null; }
        }
        void Need() { if (nc == 0) throw Unreadable.Bad("the size is missing"); }
        void Siz(int a, int e, Frame f)
        {
            if (nc > 0 || e - a < 39) throw Unreadable.Bad("the size is not valid"); if ((U16(a) & 0xC000) != 0) throw Unreadable.No("This kind of JPEG 2000 is not supported (part 2)"); x1 = I32(a + 2); y1 = I32(a + 6); x0 = I32(a + 10); y0 = I32(a + 14); tw = I32(a + 18); th = I32(a + 22); tx = I32(a + 26); ty = I32(a + 30); nc = U16(a + 34);
            if (e - a != 36 + 3 * nc || x1 <= x0 || y1 <= y0 || tw == 0 || th == 0 || tx > x0 || ty > y0 || (long)tx + tw <= x0 || (long)ty + th <= y0) throw Unreadable.Bad("the size is not valid"); if (nc != 1 && nc != 3) throw Unreadable.No("JPEG 2000 with " + nc + " colours is not supported"); prec = new int[nc]; sgn = new bool[nc]; cods = new Cod[nc]; qs = new Qnt[nc]; ownC = new bool[nc]; ownQ = new bool[nc];
            for (int i = 0; i < nc; i++) { int s = b[a + 36 + 3 * i]; prec[i] = (s & 127) + 1; sgn[i] = s > 127; if (b[a + 37 + 3 * i] != 1 || b[a + 38 + 3 * i] != 1) throw Unreadable.No("This kind of JPEG 2000 is not supported (colour sampling)"); if (prec[i] > 16 || prec[i] != prec[0] || sgn[i] != sgn[0]) throw Unreadable.No("JPEG 2000 with " + prec[i] + " bits is not supported"); } f.Size(x1 - x0, y1 - y0, nc, prec[0]); f.Signed = sgn[0];
        }
        void Spc(Cod c, int a, int e, bool own)
        {
            if (e - a < 5) throw Unreadable.Cut(); c.Levels = b[a]; c.Cw = b[a + 1] + 2; c.Ch = b[a + 2] + 2; c.Style = b[a + 3]; if (b[a + 4] > 1 || c.Levels > 32 || c.Cw > 10 || c.Ch > 10 || c.Cw + c.Ch > 12) throw Unreadable.Bad("a marker is not valid"); if (c.Style > 63) throw Unreadable.No("High throughput JPEG 2000 is not supported"); c.Rev = b[a + 4] == 1; c.Pw = new int[c.Levels + 1]; c.Ph = new int[c.Levels + 1]; if (own && e - a < 6 + c.Levels) throw Unreadable.Cut();
            for (int i = 0; i <= c.Levels; i++) { int v = own ? b[a + 5 + i] : 255; c.Pw[i] = v & 15; c.Ph[i] = v >> 4; if (i > 0 && (c.Pw[i] == 0 || c.Ph[i] == 0)) throw Unreadable.Bad("a marker is not valid"); }
        }
        Qnt Quant(int a, int e) { if (e - a < 2) throw Unreadable.Cut(); Qnt x = new Qnt(); x.Style = b[a] & 31; x.Guard = b[a] >> 5; if (x.Style > 2) throw Unreadable.Bad("a marker is not valid"); int s = x.Style == 0 ? 1 : 2, n = (e - a - 1) / s; if (n < 1) throw Unreadable.Cut(); x.Exp = new int[n]; x.Man = new int[n]; for (int i = 0; i < n; i++) { int v = s == 1 ? b[a + 1 + i] << 8 : U16(a + 1 + 2 * i); x.Exp[i] = v >> 11; x.Man[i] = v & 2047; } return x; }

        void One(Tile t, Frame f)
        {
            int cols = Div(x1 - tx, tw), pc = t.Nr % cols, pr = t.Nr / cols, ax = (int)Math.Max((long)tx + (long)pc * tw, x0), ay = (int)Math.Max((long)ty + (long)pr * th, y0), bx = (int)Math.Min((long)tx + (pc + 1L) * tw, x1), by = (int)Math.Min((long)ty + (pr + 1L) * th, y1), w = bx - ax, h = by - ay; if (w < 1 || h < 1) throw Unreadable.Bad("the size is not valid");
            Res[][] all = new Res[nc][]; for (int c = 0; c < nc; c++) all[c] = Build(t.Cods[c], t.Qs[c], prec[c], ax, ay, bx, by); byte[] d = t.Data.GetBuffer(); int n = (int)t.Data.Length; Packets(t.Cods[0], all, d, n, ax, ay);
            int[][] iv = new int[nc][]; float[][] fv = new float[nc][]; Coder k = new Coder();
            for (int c = 0; c < nc; c++)
            {
                Cod o = t.Cods[c]; bool rev = o.Rev; if (rev) iv[c] = new int[w * h]; else fv[c] = new float[w * h];
                foreach (Res r in all[c]) foreach (Prec p in r.Precs) for (int i = 0; i < r.Bands.Length; i++) foreach (Cblk z in p.Blocks[i]) if (z.Passes > 0)
                {
                    Band g = r.Bands[i]; int cw = z.X1 - z.X0, ch = z.Y1 - z.Y0; k.Decode(d, z.Segs, cw, ch, g.Kind, g.Mb - z.Zero, o.Style); int to = (g.Py + z.Y0 - g.Y0) * w + g.Px + z.X0 - g.X0; for (int y = 0; y < ch; y++) { int s = y * cw, u = to + y * w; if (rev) { int[] v = iv[c]; for (int x = 0; x < cw; x++) { int m = k.Mag[s + x]; v[u + x] = m >= 0 ? m >> 1 : -(-m >> 1); } } else { float[] v = fv[c]; float q2 = g.Step * 0.5f; for (int x = 0; x < cw; x++) v[u + x] = k.Mag[s + x] * q2; } }
                }
                if (rev) Wave.Back(iv[c], w, all[c].Select(delegate(Res r) { return new int[] { r.X0, r.Y0, r.X1, r.Y1 }; }).ToArray()); else Wave.Back(fv[c], w, all[c].Select(delegate(Res r) { return new int[] { r.X0, r.Y0, r.X1, r.Y1 }; }).ToArray()); all[c] = null;
            }
            bool mct = t.Cods[0].Mct; if (mct) { f.Color = 2; if (nc != 3 || t.Cods[1].Rev != t.Cods[0].Rev || t.Cods[2].Rev != t.Cods[0].Rev) throw Unreadable.Bad("the colours are not valid"); }
            int size = w * h; if (mct && iv[0] != null) { int[] y = iv[0], u = iv[1], v = iv[2]; for (int i = 0; i < size; i++) { int g = y[i] - (u[i] + v[i] >> 2), r = v[i] + g, bl = u[i] + g; y[i] = r; u[i] = g; v[i] = bl; } }
            else if (mct) { float[] y = fv[0], u = fv[1], v = fv[2]; for (int i = 0; i < size; i++) { float r = y[i] + 1.402f * v[i], g = y[i] - 0.344136f * u[i] - 0.714136f * v[i], bl = y[i] + 1.772f * u[i]; y[i] = r; u[i] = g; v[i] = bl; } }
            int lo = sgn[0] ? -(1 << (prec[0] - 1)) : 0, hi = sgn[0] ? (1 << (prec[0] - 1)) - 1 : (1 << prec[0]) - 1, dc = sgn[0] ? 0 : 1 << (prec[0] - 1);
            for (int c = 0; c < nc; c++) for (int y = 0; y < h; y++) { int o = ((ay - y0 + y) * f.W + ax - x0) * nc + c, s = y * w; if (iv[c] != null) { int[] a = iv[c]; for (int x = 0; x < w; x++, o += nc) { int v = a[s + x] + dc; f.D[o] = (ushort)(v < lo ? lo : (v > hi ? hi : v)); } } else { float[] a = fv[c]; for (int x = 0; x < w; x++, o += nc) { int v = (int)Math.Floor(a[s + x] + 0.5f) + dc; f.D[o] = (ushort)(v < lo ? lo : (v > hi ? hi : v)); } } }
        }
        static Res[] Build(Cod c, Qnt g, int bits, int ax, int ay, int bx, int by)
        {
            int nl = c.Levels; if (g.Style != 1 && g.Exp.Length < 3 * nl + 1 || (g.Style == 0) != c.Rev) throw Unreadable.Bad("a table is missing"); Res[] all = new Res[nl + 1];
            for (int r = 0; r <= nl; r++)
            {
                int lev = nl - r; Res o = new Res(); o.X0 = Up(ax, lev); o.Y0 = Up(ay, lev); o.X1 = Up(bx, lev); o.Y1 = Up(by, lev); o.Pw = c.Pw[r]; o.Ph = c.Ph[r]; int px = o.X0 >> o.Pw, py = o.Y0 >> o.Ph; o.Np = o.X1 > o.X0 ? Up(o.X1, o.Pw) - px : 0; o.Nq = o.Y1 > o.Y0 ? Up(o.Y1, o.Ph) - py : 0; if ((long)o.Np * o.Nq > 1 << 20) throw Unreadable.No("This kind of JPEG 2000 is not supported (too many parts)");
                int nb = r == 0 ? nl : lev + 1; o.Bands = new Band[r == 0 ? 1 : 3]; for (int i = 0; i < o.Bands.Length; i++)
                {
                    Band d = new Band(); d.Kind = r == 0 ? 0 : i + 1; int xo = d.Kind & 1, yo = d.Kind >> 1; if (r == 0) { d.X0 = o.X0; d.Y0 = o.Y0; d.X1 = o.X1; d.Y1 = o.Y1; } else { long hx = xo == 1 ? 1L << (nb - 1) : 0, hy = yo == 1 ? 1L << (nb - 1) : 0, add = (1L << nb) - 1; d.X0 = (int)(ax - hx + add >> nb); d.X1 = (int)(bx - hx + add >> nb); d.Y0 = (int)(ay - hy + add >> nb); d.Y1 = (int)(by - hy + add >> nb); }
                    if (r > 0) { d.Px = xo == 1 ? all[r - 1].X1 - all[r - 1].X0 : 0; d.Py = yo == 1 ? all[r - 1].Y1 - all[r - 1].Y0 : 0; } int k = r == 0 ? 0 : 3 * (r - 1) + 1 + i, ex = g.Style == 1 ? g.Exp[0] - (r == 0 ? 0 : r - 1) : g.Exp[k], mu = g.Style == 1 ? g.Man[0] : g.Man[k]; d.Mb = g.Guard + ex - 1; if (ex < 0 || d.Mb < 0) throw Unreadable.Bad("a value is not valid"); int gain = xo + yo; d.Step = c.Rev ? 1 : (float)(Math.Pow(2, bits + gain - ex) * (1 + mu / 2048.0)); o.Bands[i] = d;
                }
                o.Precs = new Prec[o.Np * o.Nq]; int sx = r == 0 ? o.Pw : o.Pw - 1, sy = r == 0 ? o.Ph : o.Ph - 1, cw = Math.Min(c.Cw, sx), ch = Math.Min(c.Ch, sy);
                for (int p = 0; p < o.Precs.Length; p++)
                {
                    Prec z = new Prec(); int nb2 = o.Bands.Length; z.Blocks = new Cblk[nb2][]; z.Nw = new int[nb2]; z.Nh = new int[nb2]; z.Inc = new Tree[nb2]; z.Zer = new Tree[nb2]; long ux = (long)(px + p % o.Np) << sx, uy = (long)(py + p / o.Np) << sy;
                    for (int i = 0; i < nb2; i++)
                    {
                        Band d = o.Bands[i]; int qx0 = (int)Math.Max(ux, d.X0), qy0 = (int)Math.Max(uy, d.Y0), qx1 = (int)Math.Min(ux + (1L << sx), d.X1), qy1 = (int)Math.Min(uy + (1L << sy), d.Y1); if (qx1 <= qx0 || qy1 <= qy0) { z.Blocks[i] = new Cblk[0]; continue; }
                        int gx = qx0 >> cw, gy = qy0 >> ch, nw = Up(qx1, cw) - gx, nh = Up(qy1, ch) - gy; z.Nw[i] = nw; z.Nh[i] = nh; Cblk[] l = new Cblk[nw * nh]; for (int j = 0; j < l.Length; j++) { Cblk u = new Cblk(); int cx = gx + j % nw, cy = gy + j / nw; u.X0 = Math.Max(qx0, cx << cw); u.Y0 = Math.Max(qy0, cy << ch); u.X1 = (int)Math.Min(qx1, cx + 1L << cw); u.Y1 = (int)Math.Min(qy1, cy + 1L << ch); u.Lb = 3; l[j] = u; } z.Blocks[i] = l; z.Inc[i] = new Tree(nw, nh); z.Zer[i] = new Tree(nw, nh);
                    }
                    o.Precs[p] = z;
                }
                all[r] = o;
            }
            return all;
        }
        // All packets in the order that the file has them
        void Packets(Cod c, Res[][] all, byte[] d, int n, int ax, int ay)
        {
            List<Step> l = new List<Step>(); for (int k = 0; k < nc; k++) for (int r = 0; r < all[k].Length; r++)
            {
                Res o = all[k][r]; int lev = all[k].Length - 1 - r; for (int p = 0; p < o.Precs.Length; p++)
                {
                    long gx = (long)((o.X0 >> o.Pw) + p % o.Np) << o.Pw, gy = (long)((o.Y0 >> o.Ph) + p / o.Np) << o.Ph; gx = gx < o.X0 ? ax : gx << lev; gy = gy < o.Y0 ? ay : gy << lev; Step s = new Step(); s.P = o.Precs[p]; s.R = o; long at = gy << 32 | gx;
                    if (c.Prog < 2) { s.A = r; s.B = k; } else if (c.Prog == 2) { s.A = (long)r << 40 | gy; s.B = gx << 20 | (uint)k; } else if (c.Prog == 3) { s.A = at; s.B = k << 8 | r; } else { s.A = (long)k << 40 | gy; s.B = gx << 20 | (uint)r; } l.Add(s);
                }
            }
            // The same places keep their order
            Step[] v = l.Select(delegate(Step s, int i) { return new KeyValuePair<int, Step>(i, s); }).OrderBy(delegate(KeyValuePair<int, Step> x) { return x.Value.A; }).ThenBy(delegate(KeyValuePair<int, Step> x) { return x.Value.B; }).ThenBy(delegate(KeyValuePair<int, Step> x) { return x.Key; }).Select(delegate(KeyValuePair<int, Step> x) { return x.Value; }).ToArray();
            int q2 = 0; if (c.Prog == 0) { for (int y = 0; y < c.Layers; y++) foreach (Step s in v) q2 = Packet(c, s, y, d, q2, n); }
            else if (c.Prog == 1) { for (int i = 0; i < v.Length; ) { int j = i; while (j < v.Length && v[j].A == v[i].A) j++; for (int y = 0; y < c.Layers; y++) for (int k = i; k < j; k++) q2 = Packet(c, v[k], y, d, q2, n); i = j; } }
            else foreach (Step s in v) for (int y = 0; y < c.Layers; y++) q2 = Packet(c, s, y, d, q2, n);
            if (n - q2 > 2) throw Unreadable.Bad("there is more data than the picture needs");
        }
        static int Log2(int v) { int n = 0; while ((v >>= 1) > 0) n++; return n; }
        int Packet(Cod c, Step s, int layer, byte[] d, int at, int n)
        {
            if (at + 6 <= n && d[at] == 255 && d[at + 1] == 0x91) at += 6; Hdr r = new Hdr(d, at, n); Prec p = s.P; List<int> todo = new List<int>(); List<Seg> where = new List<Seg>();
            if (r.Bit() == 1) for (int i = 0; i < p.Blocks.Length; i++)
            {
                int nw = p.Nw[i]; for (int j = 0; j < p.Blocks[i].Length; j++)
                {
                    Cblk z = p.Blocks[i][j]; bool on; if (z.In) on = r.Bit() == 1; else on = p.Inc[i].Under(r, j % nw, j / nw, layer + 1); if (!on) continue;
                    if (!z.In) { z.In = true; int k = 1; while (!p.Zer[i].Under(r, j % nw, j / nw, k)) if (++k > 80) throw Unreadable.Bad("a header is not valid"); z.Zero = k - 1; if (z.Zero > s.R.Bands[i].Mb) throw Unreadable.Bad("a header is not valid"); z.Segs = new List<Seg>(); }
                    int np; if (r.Bit() == 0) np = 1; else if (r.Bit() == 0) np = 2; else { int v = r.Bits(2); if (v < 3) np = 3 + v; else { v = r.Bits(5); np = v < 31 ? 6 + v : 37 + r.Bits(7); } } while (r.Bit() == 1) if (++z.Lb > 32) throw Unreadable.Bad("a header is not valid");
                    while (np > 0)
                    {
                        Seg g = z.Segs.Count == 0 ? null : z.Segs[z.Segs.Count - 1]; if (g == null || g.Passes == g.Max) { Seg o = g; g = new Seg(); g.Max = (c.Style & 4) != 0 ? 1 : ((c.Style & 1) != 0 ? (o == null ? 10 : (o.Max == 1 || o.Max == 10 ? 2 : 1)) : 400); z.Segs.Add(g); }
                        int k = Math.Min(np, g.Max - g.Passes), bits = z.Lb + Log2(k), len = r.Bits(Math.Min(bits, 31)); if (bits > 31 || len > n) throw Unreadable.Cut(); g.Passes += k; z.Passes += k; np -= k; todo.Add(len); where.Add(g);
                    }
                    if (z.Passes > 3 * Math.Max(0, s.R.Bands[i].Mb - z.Zero) - 2) throw Unreadable.Bad("a header is not valid");
                }
            }
            r.Align(); at = r.Q; if (at + 2 <= n && d[at] == 255 && d[at + 1] == 0x92) at += 2; else if (c.Eph) throw Unreadable.Bad("a marker is missing"); for (int i = 0; i < todo.Count; i++) { if (todo[i] > n - at) throw Unreadable.Cut(); where[i].At.Add(at); where[i].At.Add(todo[i]); where[i].Len += todo[i]; at += todo[i]; } return at;
        }

        // Decodes one code block: arithmetic decoder and the three passes over the bit planes
        sealed class Coder
        {
            static readonly int[] qe = { 0x5601, 0x3401, 0x1801, 0x0AC1, 0x0521, 0x0221, 0x5601, 0x5401, 0x4801, 0x3801, 0x3001, 0x2401, 0x1C01, 0x1601, 0x5601, 0x5401, 0x5101, 0x4801, 0x3801, 0x3401, 0x3001, 0x2801, 0x2401, 0x2201, 0x1C01, 0x1801, 0x1601, 0x1401, 0x1201, 0x1101, 0x0AC1, 0x09C1, 0x08A1, 0x0521, 0x0441, 0x02A1, 0x0221, 0x0141, 0x0111, 0x0085, 0x0049, 0x0025, 0x0015, 0x0009, 0x0005, 0x0001, 0x5601 };
            static readonly byte[] nm = { 1, 2, 3, 4, 5, 38, 7, 8, 9, 10, 11, 12, 13, 29, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 45, 46 }, nl = { 1, 6, 9, 12, 29, 33, 6, 14, 14, 14, 17, 18, 20, 21, 14, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 46 };
            // Neighbours with a value: 1 above, 2 below, 4 left, 8 right, 16 to 128 the corners. 256 to 2048: those of the first four that are negative. Then: has a value, visited in this plane, has been refined
            const int Nb = 255, Sig = 4096, Vis = 8192, Ref = 16384; const int Below = 2 | 64 | 128 | 512; static readonly byte[][] zc = Zc(); static readonly byte[] sc = Sc();
            static byte[][] Zc()
            {
                byte[][] t = new byte[4][]; for (int k = 0; k < 4; k++) { t[k] = new byte[256]; for (int f = 0; f < 256; f++) { int v = (f & 1) + (f >> 1 & 1), h = (f >> 2 & 1) + (f >> 3 & 1), d = (f >> 4 & 1) + (f >> 5 & 1) + (f >> 6 & 1) + (f >> 7 & 1), c; if (k == 1) { int x = h; h = v; v = x; } if (k == 3) { int hv = h + v; c = d >= 3 ? 8 : (d == 2 ? (hv >= 1 ? 7 : 6) : (d == 1 ? (hv >= 2 ? 5 : 3 + hv) : Math.Min(2, hv))); } else c = h == 2 ? 8 : (h == 1 ? (v >= 1 ? 7 : (d >= 1 ? 6 : 5)) : (v == 2 ? 4 : (v == 1 ? 3 : Math.Min(2, d)))); t[k][f] = (byte)c; } } return t;
            }
            // Index: which of the four neighbours have a value, and which are negative. Answer: context, and 128 when the sign is turned
            static byte[] Sc() { byte[] t = new byte[256]; for (int i = 0; i < 256; i++) { int[] s = new int[4]; for (int j = 0; j < 4; j++) s[j] = (i >> j & 1) == 0 ? 0 : ((i >> j + 4 & 1) == 0 ? 1 : -1); int v = Math.Max(-1, Math.Min(1, s[0] + s[1])), h = Math.Max(-1, Math.Min(1, s[2] + s[3])), x = 0; if (h < 0 || h == 0 && v < 0) { h = -h; v = -v; x = 128; } t[i] = (byte)((h == 1 ? 12 + v : 9 + v) | x); } return t; }
            byte[] b = new byte[4096]; int bp, stop, C, A, ct; readonly int[] I = new int[19]; readonly int[] mps = new int[19]; public int[] Mag = new int[4096]; int[] F = new int[66 * 66]; int w, h, fw; byte[] zt; bool causal, rawOn; int rawN, rawV;
            void Byte() { int v = bp < stop ? b[bp] : 255, u = bp + 1 < stop ? b[bp + 1] : 255; if (v == 255) { if (u > 0x8F) { C += 0xFF00; ct = 8; } else { bp++; C += u << 9; ct = 7; } } else { bp++; C += u << 8; ct = 8; } }
            void Init(int at, int len) { bp = at; stop = at + len; C = (len > 0 ? b[at] : 255) << 16; Byte(); C <<= 7; ct -= 7; A = 0x8000; }
            int Mq(int x)
            {
                int i = I[x], e = qe[i], d = mps[x]; A -= e; if ((C >> 16 & 0xFFFF) < e) { if (A < e) I[x] = nm[i]; else { d = 1 - d; if (i == 0 || i == 6 || i == 14) mps[x] = d; I[x] = nl[i]; } A = e; } else { C -= e << 16; if ((A & 0x8000) != 0) return d; if (A < e) { d = 1 - d; if (i == 0 || i == 6 || i == 14) mps[x] = d; I[x] = nl[i]; } else I[x] = nm[i]; }
                do { if (ct == 0) Byte(); A <<= 1; C <<= 1; ct--; } while ((A & 0x8000) == 0); return d;
            }
            int Raw() { if (rawN == 0) { bool ff = rawV == 255; rawV = bp < stop ? b[bp++] : 255; rawN = ff ? 7 : 8; } rawN--; return rawV >> rawN & 1; }
            void Reset() { Array.Clear(I, 0, 19); Array.Clear(mps, 0, 19); I[0] = 4; I[17] = 3; I[18] = 46; }
            void Set(int f, int s) { int n = s << 8; F[f] |= Sig; F[f - fw] |= 2 | n << 1; F[f + fw] |= 1 | n; F[f - 1] |= 8 | n << 3; F[f + 1] |= 4 | n << 2; F[f - fw - 1] |= 128; F[f - fw + 1] |= 64; F[f + fw - 1] |= 32; F[f + fw + 1] |= 16; }
            int Sign(int v) { int x = sc[(v & 15) | (v >> 4 & 240)]; return Mq(x & 127) ^ x >> 7; }
            public void Decode(byte[] d, List<Seg> segs, int cw, int ch, int kind, int planes, int style)
            {
                w = cw; h = ch; fw = w + 2; int n = w * h; if (Mag.Length < n) Mag = new int[n]; else Array.Clear(Mag, 0, n); int fn = fw * (h + 2); if (F.Length < fn) F = new int[fn]; else Array.Clear(F, 0, fn); if (planes > 30) throw Unreadable.No("JPEG 2000 with this many bits is not supported"); zt = zc[kind]; causal = (style & 8) != 0; Reset(); int pass = 2, bit = planes, nr = 0;   // bit: the plane + 1, because the values have half a step
                foreach (Seg s in segs)
                {
                    if (b.Length < s.Len + 2) b = new byte[s.Len * 2 + 2]; int o = 0; for (int i = 0; i < s.At.Count; i += 2) { Buffer.BlockCopy(d, s.At[i], b, o, s.At[i + 1]); o += s.At[i + 1]; } rawOn = (style & 1) != 0 && nr >= 10 && pass != 2; if (rawOn) { bp = 0; stop = o; rawN = 0; rawV = 0; } else Init(0, o);
                    for (int i = 0; i < s.Passes; i++, nr++) { int one = 1 << bit; if (pass == 0) Spread(one); else if (pass == 1) Refine(one); else { Clean(one); if ((style & 32) != 0 && (Mq(18) << 3 | Mq(18) << 2 | Mq(18) << 1 | Mq(18)) != 10) throw Unreadable.Bad("a check sign is wrong"); } if ((style & 2) != 0) Reset(); if (++pass == 3) { pass = 0; bit--; } }
                }
            }
            void Spread(int one)
            {
                int val = one | one >> 1; for (int y0 = 0; y0 < h; y0 += 4) { int ye = Math.Min(h, y0 + 4); for (int x = 0; x < w; x++) for (int y = y0; y < ye; y++) { int f = (y + 1) * fw + x + 1, v = F[f]; if (causal && y == y0 + 3) v &= ~Below; if ((v & Sig) != 0 || (v & Nb) == 0) continue; if (rawOn) { if (Raw() == 1) { int s = Raw(); Mag[y * w + x] = s == 1 ? -val : val; Set(f, s); } } else if (Mq(zt[v & Nb]) == 1) { int s = Sign(v); Mag[y * w + x] = s == 1 ? -val : val; Set(f, s); } F[f] |= Vis; } }
            }
            void Refine(int one)
            {
                int half = one >> 1; for (int y0 = 0; y0 < h; y0 += 4) { int ye = Math.Min(h, y0 + 4); for (int x = 0; x < w; x++) for (int y = y0; y < ye; y++) { int f = (y + 1) * fw + x + 1, v = F[f]; if ((v & (Sig | Vis)) != Sig) continue; if (causal && y == y0 + 3) v &= ~Below; int bit = rawOn ? Raw() : Mq((v & Ref) != 0 ? 16 : ((v & Nb) != 0 ? 15 : 14)), t = bit == 1 ? half : -half, m = y * w + x; Mag[m] += Mag[m] < 0 ? -t : t; F[f] |= Ref; } }
            }
            void Clean(int one)
            {
                int val = one | one >> 1; for (int y0 = 0; y0 < h; y0 += 4)
                {
                    int ye = Math.Min(h, y0 + 4); for (int x = 0; x < w; x++)
                    {
                        int y = y0, f = (y + 1) * fw + x + 1; bool hit = false; if (ye - y0 == 4 && ((F[f] | F[f + fw] | F[f + 2 * fw] | (causal ? F[f + 3 * fw] & ~Below : F[f + 3 * fw])) & (Sig | Vis | Nb)) == 0) { if (Mq(17) == 0) continue; int k = Mq(18) << 1; k |= Mq(18); y += k; f += k * fw; hit = true; }
                        for (; y < ye; y++, f += fw) { int v = F[f]; if (hit || (v & (Sig | Vis)) == 0) { if (causal && y == y0 + 3) v &= ~Below; if (hit || Mq(zt[v & Nb]) == 1) { int s = Sign(v); Mag[y * w + x] = s == 1 ? -val : val; Set(f, s); } hit = false; } F[f] &= ~Vis; }
                    }
                }
            }
        }
    }

    // The wavelets of JPEG 2000, from many small pictures back to the large one. r: the edges of every size, the smallest first
    static class Wave
    {
        // The nearest place inside, mirrored at the edges
        static int Mir(int i, int n) { if (n == 1) return 0; int m = 2 * (n - 1); i %= m; if (i < 0) i += m; return i < n ? i : m - i; }
        public static void Back(int[] a, int stride, int[][] r)
        {
            int full = r[r.Length - 1][2] - r[r.Length - 1][0]; int[] t = new int[Math.Max(1, full)], big = null;
            for (int l = 1; l < r.Length; l++)
            {
                int w = r[l][2] - r[l][0], h = r[l][3] - r[l][1], lw = r[l - 1][2] - r[l - 1][0], lh = r[l - 1][3] - r[l - 1][1], px = r[l][0] & 1, py = r[l][1] & 1; if (w < 1 || h < 1) continue;
                for (int y = 0; y < h; y++)
                {
                    int o = y * stride; if (w == 1) { if (px == 1) a[o] /= 2; continue; } for (int i = 0, x = px; i < lw; i++, x += 2) t[x] = a[o + i]; for (int i = lw, x = 1 - px; i < w; i++, x += 2) t[x] = a[o + i];
                    for (int x = px; x < w; x += 2) t[x] -= t[x > 0 ? x - 1 : 1] + t[x < w - 1 ? x + 1 : w - 2] + 2 >> 2; for (int x = 1 - px; x < w; x += 2) t[x] += t[x > 0 ? x - 1 : 1] + t[x < w - 1 ? x + 1 : w - 2] >> 1; Buffer.BlockCopy(t, 0, a, o * 4, w * 4);
                }
                if (h == 1) { if (py == 1) for (int x = 0; x < w; x++) a[x] /= 2; continue; } if (big == null) big = new int[full * (r[r.Length - 1][3] - r[r.Length - 1][1])]; for (int i = 0; i < h; i++) { int y = i < lh ? 2 * i + py : 2 * (i - lh) + 1 - py; Buffer.BlockCopy(a, i * stride * 4, big, y * w * 4, w * 4); }
                for (int y = py; y < h; y += 2) { int o = y * w, u = (y > 0 ? y - 1 : 1) * w, d = (y < h - 1 ? y + 1 : h - 2) * w; for (int x = 0; x < w; x++) big[o + x] -= big[u + x] + big[d + x] + 2 >> 2; } for (int y = 1 - py; y < h; y += 2) { int o = y * w, u = (y > 0 ? y - 1 : 1) * w, d = (y < h - 1 ? y + 1 : h - 2) * w; for (int x = 0; x < w; x++) big[o + x] += big[u + x] + big[d + x] >> 1; }
                for (int y = 0; y < h; y++) Buffer.BlockCopy(big, y * w * 4, a, y * stride * 4, w * 4);
            }
        }
        const float K = 1.230174104914001f, Kh = 1 / K; static readonly float[] lift = { 0.443506852043971f, 0.882911075530934f, -0.052980118572961f, -1.586134342059924f };
        public static void Back(float[] a, int stride, int[][] r)
        {
            int full = r[r.Length - 1][2] - r[r.Length - 1][0]; float[] t = new float[Math.Max(1, full)], big = null;
            for (int l = 1; l < r.Length; l++)
            {
                int w = r[l][2] - r[l][0], h = r[l][3] - r[l][1], lw = r[l - 1][2] - r[l - 1][0], lh = r[l - 1][3] - r[l - 1][1], px = r[l][0] & 1, py = r[l][1] & 1; if (w < 1 || h < 1) continue;
                for (int y = 0; y < h; y++)
                {
                    int o = y * stride; if (w == 1) { if (px == 1) a[o] /= 2; continue; } for (int i = 0, x = px; i < lw; i++, x += 2) t[x] = a[o + i] * K; for (int i = lw, x = 1 - px; i < w; i++, x += 2) t[x] = a[o + i] * Kh;
                    for (int s = 0; s < 4; s++) { float c = lift[s]; int x = (s & 1) == 0 ? px : 1 - px; if (x == 0) { t[0] -= c * 2 * t[1]; x = 2; } for (; x < w - 1; x += 2) t[x] -= c * (t[x - 1] + t[x + 1]); if (x == w - 1) t[x] -= c * 2 * t[x - 1]; } Buffer.BlockCopy(t, 0, a, o * 4, w * 4);
                }
                if (h == 1) { if (py == 1) for (int x = 0; x < w; x++) a[x] /= 2; continue; } if (big == null) big = new float[full * (r[r.Length - 1][3] - r[r.Length - 1][1])]; for (int i = 0; i < h; i++) { bool low = i < lh; int y = low ? 2 * i + py : 2 * (i - lh) + 1 - py, o = i * stride, u = y * w; float c = low ? K : Kh; for (int x = 0; x < w; x++) big[u + x] = a[o + x] * c; }
                for (int s = 0; s < 4; s++) { float c = lift[s]; for (int y = (s & 1) == 0 ? py : 1 - py; y < h; y += 2) { int o = y * w, u = Mir(y - 1, h) * w, d = Mir(y + 1, h) * w; for (int x = 0; x < w; x++) big[o + x] -= c * (big[u + x] + big[d + x]); } }
                for (int y = 0; y < h; y++) Buffer.BlockCopy(big, y * w * 4, a, y * stride * 4, w * 4);
            }
        }
    }
}
