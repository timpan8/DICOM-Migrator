namespace Dm
{
    // What a decoder gave
    public sealed class PicGot { public int W, H, N, P, Color; public bool Signed; public int[] D; }

    // Encoders for the tests of "Convert to images". They follow the text of the standards step by step and are slow on purpose
    public static class Enc
    {
        public static PicGot Read(string kind, byte[] b, int len) { Frame f = new Frame(); if (kind == "jpg") Jpg.Decode(b, 0, len, f); else if (kind == "jls") Jls.Decode(b, 0, len, f); else J2k.Decode(b, 0, len, f); return Give(f); }
        public static PicGot Read(string kind, byte[] b) { return Read(kind, b, b.Length); }
        public static PicGot ReadRle(byte[] b, int len, int w, int h, int n, int bytes) { Frame f = new Frame(); Rle.Decode(b, 0, len, f, w, h, n, bytes); return Give(f); }
        static PicGot Give(Frame f) { PicGot g = new PicGot(); g.W = f.W; g.H = f.H; g.N = f.N; g.P = f.P; g.Color = f.Color; g.Signed = f.Signed; g.D = new int[f.W * f.H * f.N]; for (int i = 0; i < g.D.Length; i++) g.D[i] = f.Signed ? (int)(short)f.D[i] : f.D[i]; return g; }
        public static int Diff(int[] a, int[] b) { if (a.Length != b.Length) return int.MaxValue; int m = 0; for (int i = 0; i < a.Length; i++) m = Math.Max(m, Math.Abs(a[i] - b[i])); return m; }
        public static double Mean(int[] a, int[] b) { if (a.Length != b.Length) return 1e9; double m = 0; for (int i = 0; i < a.Length; i++) m += Math.Abs(a[i] - b[i]); return m / a.Length; }
        public static byte[] Hex(string s) { s = s.Replace(" ", ""); byte[] b = new byte[s.Length / 2]; for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(2 * i, 2), 16); return b; }
        // kind: 0 soft curves, 1 noise, 2 flat areas with edges, 3 the largest and smallest values
        public static int[] Picture(int w, int h, int n, int bits, int kind, int seed)
        {
            Random r = new Random(seed); int max = (1 << bits) - 1; int[] d = new int[w * h * n]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) for (int c = 0; c < n; c++)
            {
                double v; if (kind == 0) v = (0.5 + 0.35 * Math.Sin(x / (9.0 + c * 4)) * Math.Cos(y / (13.0 - c * 2)) + 0.1 * x / w) * max; else if (kind == 1) v = r.Next(max + 1); else if (kind == 2) v = ((x / 11 + y / 7 + c) % 3 == 0 ? 0.8 : ((x / 5) % 4 == 1 && y % 9 == 0 ? 0.35 : 0.2)) * max; else v = ((x ^ y ^ c) & 1) == 0 ? 0 : max; d[(y * w + x) * n + c] = Math.Max(0, Math.Min(max, (int)v));
            }
            return d;
        }

        // ---- RLE
        public static byte[] RleEnc(int[] d, int w, int h, int n, int bytes)
        {
            List<byte[]> parts = new List<byte[]>(); for (int c = 0; c < n; c++) for (int k = bytes - 1; k >= 0; k--)
            {
                List<byte> o = new List<byte>(); for (int y = 0; y < h; y++) { byte[] s = new byte[w]; for (int x = 0; x < w; x++) s[x] = (byte)(d[(y * w + x) * n + c] >> 8 * k); int i = 0; while (i < w) { int j = i; while (j < w && s[j] == s[i] && j - i < 128) j++; if (j - i > 1) { o.Add((byte)(sbyte)(1 - (j - i))); o.Add(s[i]); i = j; } else { j = i; while (j < w && j - i < 128 && (j + 1 >= w || s[j] != s[j + 1])) j++; o.Add((byte)(j - i - 1)); while (i < j) o.Add(s[i++]); } } } if (o.Count % 2 == 1) o.Add(0); parts.Add(o.ToArray());
            }
            MemoryStream m = new MemoryStream(); byte[] head = new byte[64]; head[0] = (byte)parts.Count; int at = 64; for (int i = 0; i < parts.Count; i++) { BitConverter.GetBytes(at).CopyTo(head, 4 + 4 * i); at += parts[i].Length; } m.Write(head, 0, 64); foreach (byte[] p in parts) m.Write(p, 0, p.Length); return m.ToArray();
        }

        // ---- JPEG
        sealed class Tok { public int T, S, V, N; }   // table, symbol, extra bits
        sealed class Out { public readonly MemoryStream M = new MemoryStream(); long acc; int n; public void Put(int v, int k) { for (int i = k - 1; i >= 0; i--) { acc = acc << 1 | (uint)(v >> i & 1); if (++n == 8) { M.WriteByte((byte)acc); if ((byte)acc == 255) M.WriteByte(0); acc = 0; n = 0; } } } public void End() { while (n > 0) Put(1, 1); } public void Raw(params int[] b) { foreach (int x in b) M.WriteByte((byte)x); } public void W(int v) { Raw(v >> 8, v & 255); } }
        static byte[] Lens(int[] f, out byte[] vals)
        {
            // Annex K.2, with one code kept free
            long[] q = new long[257]; for (int i = 0; i < 256; i++) q[i] = f[i]; q[256] = 1; int[] size = new int[257], oth = new int[257]; for (int i = 0; i < 257; i++) oth[i] = -1;
            while (true) { int a = -1, b = -1; for (int i = 0; i < 257; i++) if (q[i] > 0 && (a < 0 || q[i] <= q[a])) a = i; for (int i = 0; i < 257; i++) if (q[i] > 0 && i != a && (b < 0 || q[i] <= q[b])) b = i; if (b < 0) break; q[a] += q[b]; q[b] = 0; size[a]++; while (oth[a] >= 0) { a = oth[a]; size[a]++; } oth[a] = b; size[b]++; while (oth[b] >= 0) { b = oth[b]; size[b]++; } }
            int[] bits = new int[260]; for (int i = 0; i < 257; i++) if (size[i] > 0) bits[size[i]]++; for (int i = 259; i > 16; i--) while (bits[i] > 0) { int j = i - 2; while (bits[j] == 0) j--; bits[i] -= 2; bits[i - 1]++; bits[j + 1] += 2; bits[j]--; } int k = 16; while (bits[k] == 0) k--; bits[k]--; byte[] l = new byte[16]; for (int i = 1; i <= 16; i++) l[i - 1] = (byte)bits[i]; List<byte> v = new List<byte>(); for (int i = 1; i < 260; i++) for (int j = 0; j < 256; j++) if (size[j] == i) v.Add((byte)j); vals = v.ToArray(); return l;
        }
        static void Emit(Out o, List<Tok> t, byte[] sos)
        {
            foreach (int id in t.Where(delegate(Tok x) { return x.T >= 0; }).Select(delegate(Tok x) { return x.T; }).Distinct().OrderBy(delegate(int x) { return x; }).ToArray()) { int[] f = new int[256]; foreach (Tok x in t) if (x.T == id) f[x.S]++; byte[] v, l = Lens(f, out v); o.Raw(255, 0xC4); o.W(19 + v.Length); o.Raw(id); foreach (byte b in l) o.Raw(b); foreach (byte b in v) o.Raw(b); int c = 0, k = 0; int[] code = new int[256], len = new int[256]; for (int i = 0; i < 16; i++) { for (int j = 0; j < l[i]; j++) { code[v[k]] = c++; len[v[k++]] = i + 1; } c <<= 1; } tabs[id] = new int[][] { code, len }; }
            o.Raw(255, 0xDA); o.W(sos.Length + 2); foreach (byte b in sos) o.Raw(b); foreach (Tok x in t) { if (x.T == -2) { o.End(); o.Raw(255, 0xD0 + x.S); continue; } if (x.T >= 0) o.Put(tabs[x.T][0][x.S], tabs[x.T][1][x.S]); o.Put(x.V, x.N); } o.End();
        }
        [ThreadStatic] static int[][][] tabs;
        static Tok Num(int t, int run, int v) { int a = Math.Abs(v), n = 0; while (a >> n != 0) n++; Tok k = new Tok(); k.T = t; k.S = run << 4 | n; k.N = n; k.V = v < 0 ? v + (1 << n) - 1 : v; return k; }
        static Tok Sym(int t, int s, int v, int n) { Tok k = new Tok(); k.T = t; k.S = s; k.V = v; k.N = n; return k; }
        static readonly int[] zz = { 0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28, 35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63 };
        // head: 0 none, 1 JFIF, 2 Adobe RGB, 3 Adobe YCbCr. hs, vs: how many times smaller the second and third colour are
        public static byte[] JpgEnc(int[] d, int w, int h, int n, int bits, int q, int hs, int vs, int ri, bool prog, int head)
        {
            tabs = new int[32][][]; Out o = new Out(); o.Raw(255, 0xD8); if (head == 1) { o.Raw(255, 0xE0); o.W(16); o.Raw(0x4A, 0x46, 0x49, 0x46, 0, 1, 1, 0, 0, 1, 0, 1, 0, 0); } if (head > 1) { o.Raw(255, 0xEE); o.W(14); o.Raw(0x41, 0x64, 0x6F, 0x62, 0x65, 0, 100, 0, 0, 0, 0, head == 2 ? 0 : 1); }
            o.Raw(255, 0xDB); o.W(67); o.Raw(0); for (int i = 0; i < 64; i++) o.Raw(Math.Min(255, Math.Max(1, q * (4 + i) / 8))); if (ri > 0) { o.Raw(255, 0xDD); o.W(4); o.W(ri); }
            o.Raw(255, prog ? 0xC2 : (bits == 8 ? 0xC0 : 0xC1)); o.W(8 + 3 * n); o.Raw(bits); o.W(h); o.W(w); o.Raw(n); for (int c = 0; c < n; c++) o.Raw(c + 1, c == 0 && n > 1 ? hs << 4 | vs : 0x11, 0); int H = n > 1 ? hs : 1, V = n > 1 ? vs : 1, mw = (w + 8 * H - 1) / (8 * H), mh = (h + 8 * V - 1) / (8 * V); int[][][] co = new int[n][][]; int[] bw = new int[n], cw = new int[n], ch = new int[n];
            for (int c = 0; c < n; c++)
            {
                int fx = c == 0 ? 1 : H, fy = c == 0 ? 1 : V, pw = mw * 8 * H / fx, ph = mh * 8 * V / fy; bw[c] = pw / 8; cw[c] = (w + fx - 1) / fx; ch[c] = (h + fy - 1) / fy; double[] p = new double[pw * ph]; for (int y = 0; y < ph; y++) for (int x = 0; x < pw; x++) { double s = 0; for (int v = 0; v < fy; v++) for (int u = 0; u < fx; u++) s += d[(Math.Min(h - 1, y * fy + v) * w + Math.Min(w - 1, x * fx + u)) * n + c]; p[y * pw + x] = s / (fx * fy) - (1 << bits - 1); }
                co[c] = new int[pw / 8 * (ph / 8)][]; for (int k = 0; k < co[c].Length; k++) { int[] z = new int[64]; int bx = k % bw[c] * 8, by = k / bw[c] * 8; double[] t = new double[64]; for (int y = 0; y < 8; y++) for (int u = 0; u < 8; u++) { double s = 0; for (int x = 0; x < 8; x++) s += p[(by + y) * pw + bx + x] * Math.Cos((2 * x + 1) * u * Math.PI / 16); t[y * 8 + u] = s * (u == 0 ? Math.Sqrt(0.125) : 0.5); } for (int u = 0; u < 8; u++) for (int v = 0; v < 8; v++) { double s = 0; for (int y = 0; y < 8; y++) s += t[y * 8 + u] * Math.Cos((2 * y + 1) * v * Math.PI / 16); t2[v * 8 + u] = s * (v == 0 ? Math.Sqrt(0.125) : 0.5); } for (int i = 0; i < 64; i++) z[i] = (int)Math.Round(t2[zz[i]] / Math.Min(255, Math.Max(1, q * (4 + i) / 8))); co[c][k] = z; }
            }
            if (!prog) ScanAll(o, co, bw, cw, ch, n, H, V, mw, mh, ri, 0, 63, 0, 0, -1);
            else { ScanAll(o, co, bw, cw, ch, n, H, V, mw, mh, ri, 0, 0, 0, 1, -1); for (int c = 0; c < n; c++) { ScanAll(o, co, bw, cw, ch, n, H, V, mw, mh, ri, 1, 5, 0, 2, c); ScanAll(o, co, bw, cw, ch, n, H, V, mw, mh, ri, 6, 63, 0, 2, c); ScanAll(o, co, bw, cw, ch, n, H, V, mw, mh, ri, 1, 63, 2, 1, c); } ScanAll(o, co, bw, cw, ch, n, H, V, mw, mh, ri, 0, 0, 1, 0, -1); for (int c = 0; c < n; c++) ScanAll(o, co, bw, cw, ch, n, H, V, mw, mh, ri, 1, 63, 1, 0, c); }
            o.Raw(255, 0xD9); return o.M.ToArray();
        }
        [ThreadStatic] static double[] t2x; static double[] t2 { get { return t2x ?? (t2x = new double[64]); } }
        static void ScanAll(Out o, int[][][] co, int[] bw, int[] cw, int[] ch, int n, int H, int V, int mw, int mh, int ri, int ss, int se, int ah, int al, int only)
        {
            List<Tok> t = new List<Tok>(); int k = only >= 0 ? 1 : n; List<byte> sos = new List<byte>(); sos.Add((byte)k); for (int i = 0; i < k; i++) { sos.Add((byte)((only >= 0 ? only : i) + 1)); sos.Add(0); } sos.Add((byte)ss); sos.Add((byte)se); sos.Add((byte)(ah << 4 | al));
            bool one = k == 1; int c0 = only >= 0 ? only : 0, uw = one ? (cw[c0] + 7) / 8 : mw, uh = one ? (ch[c0] + 7) / 8 : mh, cnt = 0, rst = 0, run = 0; int[] pred = new int[n]; List<int> held = new List<int>(); Action flush = delegate { if (run > 0) { int e = 0; while (run >> e + 1 != 0) e++; t.Add(Sym(16, e << 4, run & (1 << e) - 1, e)); run = 0; } foreach (int b in held) t.Add(Sym(-1, 0, b, 1)); held.Clear(); };
            for (int m = 0; m < uw * uh; m++)
            {
                if (ri > 0 && cnt == ri) { flush(); t.Add(Sym(-2, rst++ & 7, 0, 0)); cnt = 0; Array.Clear(pred, 0, n); } cnt++; for (int i = 0; i < k; i++) { int c = one ? c0 : i, hh = one || c > 0 ? 1 : H, vv = one || c > 0 ? 1 : V; for (int v = 0; v < vv; v++) for (int u = 0; u < hh; u++)
                {
                    int[] z = co[c][(m / uw * vv + v) * bw[c] + m % uw * hh + u]; if (ss == 0) { if (ah > 0) { t.Add(Sym(-1, 0, z[0] >> al & 1, 1)); } else { int x = z[0] >> al; t.Add(Num(0, 0, x - pred[c])); pred[c] = x; } } if (se == 0) continue;
                    if (ah == 0) { int r = 0; for (int j = Math.Max(1, ss); j <= se; j++) { int x = z[j] < 0 ? -(-z[j] >> al) : z[j] >> al; if (x == 0) { r++; continue; } flush(); while (r > 15) { t.Add(Sym(16, 0xF0, 0, 0)); r -= 16; } t.Add(Num(16, r, x)); r = 0; } if (r > 0) { if (ss == 0) t.Add(Sym(16, 0, 0, 0)); else { run++; if (run == 0x7FFF) flush(); } } continue; }
                    int last = 0; for (int j = ss; j <= se; j++) if (Math.Abs(z[j]) >> al == 1) last = j; int rr = 0; List<int> own = new List<int>(); for (int j = ss; j <= se; j++) { int x = Math.Abs(z[j]) >> al; if (x == 0) { rr++; continue; } while (rr > 15 && j <= last) { flush(); t.Add(Sym(16, 0xF0, 0, 0)); rr -= 16; foreach (int b in own) t.Add(Sym(-1, 0, b, 1)); own.Clear(); } if (x > 1) { own.Add(x & 1); continue; } flush(); t.Add(Sym(16, rr << 4 | 1, z[j] < 0 ? 0 : 1, 1)); foreach (int b in own) t.Add(Sym(-1, 0, b, 1)); own.Clear(); rr = 0; }
                    if (rr > 0 || own.Count > 0) { run++; held.AddRange(own); if (run == 0x7FFF || held.Count > 900) flush(); }
                } }
            }
            flush(); Emit(o, t, sos.ToArray());
        }
        public static byte[] LossEnc(int[] d, int w, int h, int n, int bits, int sel, int pt, int lines, bool apart)
        {
            tabs = new int[32][][]; Out o = new Out(); o.Raw(255, 0xD8, 255, 0xC3); o.W(8 + 3 * n); o.Raw(bits); o.W(h); o.W(w); o.Raw(n); for (int c = 0; c < n; c++) o.Raw(c + 1, 0x11, 0); if (lines > 0) { o.Raw(255, 0xDD); o.W(4); o.W(lines * w); }
            for (int s = 0; s < (apart ? n : 1); s++) { List<Tok> t = new List<Tok>(); int rst = 0; for (int y = 0; y < h; y++) { bool top = y == 0; if (lines > 0 && y > 0 && y % lines == 0) { top = true; t.Add(Sym(-2, rst++ & 7, 0, 0)); } for (int x = 0; x < w; x++) for (int c = apart ? s : 0; c < (apart ? s + 1 : n); c++) { Func<int, int, int> g = delegate(int xx, int yy) { return d[(yy * w + xx) * n + c] >> pt; }; int p; if (x == 0) p = top ? 1 << bits - pt - 1 : g(0, y - 1); else if (top || sel == 1) p = g(x - 1, y); else { int a = g(x - 1, y), b = g(x, y - 1), e = g(x - 1, y - 1); p = sel == 2 ? b : (sel == 3 ? e : (sel == 4 ? a + b - e : (sel == 5 ? a + (b - e >> 1) : (sel == 6 ? b + (a - e >> 1) : a + b >> 1)))); } int v = (short)(g(x, y) - p); t.Add(v == -32768 ? Sym(0, 16, 0, 0) : Num(0, 0, v)); } } byte[] sos = apart ? new byte[] { 1, (byte)(s + 1), 0, (byte)sel, 0, (byte)pt } : new byte[] { (byte)n }.Concat(Enumerable.Range(1, n).SelectMany(delegate(int i) { return new byte[] { (byte)i, 0 }; })).Concat(new byte[] { (byte)sel, 0, (byte)pt }).ToArray(); Emit(o, t, sos); }
            o.Raw(255, 0xD9); return o.M.ToArray();
        }

        // ---- JPEG-LS, annex A of T.87
        sealed class Ls
        {
            public MemoryStream M = new MemoryStream(); int acc, n, room = 8; public int Near, Max, T1, T2, T3, Reset, Range, Qb, Lim; readonly int[] A = new int[367], B = new int[365], C = new int[365], N = new int[367], Nn = new int[2]; static readonly int[] J = { 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 9, 10, 11, 12, 13, 14, 15 };
            public void Put(int v, int k) { for (int i = k - 1; i >= 0; i--) { acc = acc << 1 | (v >> i & 1); if (++n == room) { M.WriteByte((byte)acc); room = acc == 255 ? 7 : 8; acc = 0; n = 0; } } } public void End() { while (n > 0) Put(0, 1); if (room == 7) Put(0, 7); }
            public void Init(int bits) { Range = (Max + 2 * Near) / (2 * Near + 1) + 1; Qb = (int)Math.Ceiling(Math.Log(Range, 2) - 1e-9); int bpp = Math.Max(2, (int)Math.Ceiling(Math.Log(Max + 1, 2) - 1e-9)); Lim = 2 * (bpp + Math.Max(8, bpp)); for (int i = 0; i < 367; i++) { A[i] = Math.Max(2, (Range + 32) / 64); N[i] = 1; } }
            int Q(int d) { return d <= -T3 ? -4 : d <= -T2 ? -3 : d <= -T1 ? -2 : d < -Near ? -1 : d <= Near ? 0 : d < T1 ? 1 : d < T2 ? 2 : d < T3 ? 3 : 4; }
            void Gol(int v, int k, int lim) { if (v >> k < lim - Qb - 1) { for (int i = 0; i < v >> k; i++) Put(0, 1); Put(1, 1); Put(v & (1 << k) - 1, k); } else { for (int i = 0; i < lim - Qb - 1; i++) Put(0, 1); Put(1, 1); Put(v - 1, Qb); } }
            int Qe(int e) { return Near == 0 ? e : (e > 0 ? (e + Near) / (2 * Near + 1) : -(Near - e) / (2 * Near + 1)); } int Mod(int e) { if (e < 0) e += Range; if (e >= (Range + 1) / 2) e -= Range; return e; } int Clip(int v) { return Math.Max(0, Math.Min(Max, v)); }
            public int Ctx(int a, int b, int c, int d) { return 81 * Q(d - b) + 9 * Q(b - c) + Q(c - a); }
            public int Reg(int q, int a, int b, int c, int x)
            {
                int s = q < 0 ? -1 : 1; q = Math.Abs(q); int p = c >= Math.Max(a, b) ? Math.Min(a, b) : c <= Math.Min(a, b) ? Math.Max(a, b) : a + b - c; p = Clip(p + s * C[q]); int e = Qe(s * (x - p)); int rx = Near == 0 ? x : Clip(p + s * e * (2 * Near + 1)); e = Mod(e); int k = 0; while (N[q] << k < A[q]) k++;
                int m = Near == 0 && k == 0 && 2 * B[q] <= -N[q] ? (e >= 0 ? 2 * e + 1 : -2 * (e + 1)) : (e >= 0 ? 2 * e : -2 * e - 1); Gol(m, k, Lim); B[q] += e * (2 * Near + 1); A[q] += Math.Abs(e); if (N[q] == Reset) { A[q] >>= 1; B[q] = B[q] >= 0 ? B[q] >> 1 : -(1 - B[q] >> 1); N[q] >>= 1; } N[q]++; if (B[q] <= -N[q]) { B[q] += N[q]; if (C[q] > -128) C[q]--; if (B[q] <= -N[q]) B[q] = -N[q] + 1; } else if (B[q] > 0) { B[q] -= N[q]; if (C[q] < 127) C[q]++; if (B[q] > 0) B[q] = 0; } return rx;
            }
            public void Run(int len, bool eol, ref int ri) { while (len >= 1 << J[ri]) { Put(1, 1); len -= 1 << J[ri]; if (ri < 31) ri++; } if (!eol) { Put(0, 1); Put(len, J[ri]); } else if (len > 0) Put(1, 1); }
            public int Stop(int a, int b, int x, bool any, int ri)
            {
                int t = any && Math.Abs(a - b) <= Near ? 1 : 0, p = t == 1 ? a : b, s = t == 0 && a > b ? -1 : 1, e = Qe(s * (x - p)), rx = Near == 0 ? x : Clip(p + s * e * (2 * Near + 1)); e = Mod(e); int q = 365 + t, T = t == 0 ? A[q] : A[q] + (N[q] >> 1), k = 0; while (N[q] << k < T) k++; int map = k == 0 && e > 0 && 2 * Nn[t] < N[q] || e < 0 && 2 * Nn[t] >= N[q] || e < 0 && k != 0 ? 1 : 0, m = 2 * Math.Abs(e) - t - map; Gol(m, k, Lim - J[ri] - 1); if (e < 0) Nn[t]++; A[q] += m + 1 - t >> 1; if (N[q] == Reset) { A[q] >>= 1; N[q] >>= 1; Nn[t] >>= 1; } N[q]++; return rx;
            }
        }
        // ilv: 0 one colour at a time, 1 by line, 2 by pixel. t: own limits or null. Returns the bytes; back holds what a decoder must give
        public static byte[] LsEnc(int[] d, int w, int h, int n, int bits, int near, int ilv, int[] t, out int[] back)
        {
            Out o = new Out(); o.Raw(255, 0xD8, 255, 0xF7); o.W(8 + 3 * n); o.Raw(bits); o.W(h); o.W(w); o.Raw(n); for (int c = 0; c < n; c++) o.Raw(c + 1, 0x11, 0); int max = (1 << bits) - 1; if (t != null) { o.Raw(255, 0xF8); o.W(13); o.Raw(1); o.W(max); o.W(t[0]); o.W(t[1]); o.W(t[2]); o.W(t[3]); }
            back = new int[d.Length]; int f = max >= 128 ? (Math.Min(max, 4095) + 128) / 256 : 256 / (max + 1); int t1 = max >= 128 ? f * 1 + 2 + 3 * near : Math.Max(2, 3 / f + 3 * near), t2 = max >= 128 ? f * 4 + 3 + 5 * near : Math.Max(3, 7 / f + 5 * near), t3 = max >= 128 ? f * 17 + 4 + 7 * near : Math.Max(4, 21 / f + 7 * near); if (t1 > max || t1 < near + 1) t1 = near + 1; if (t2 > max || t2 < t1) t2 = t1; if (t3 > max || t3 < t2) t3 = t2;
            int scans = ilv == 0 ? n : 1, k = ilv == 0 ? 1 : n; for (int s = 0; s < scans; s++)
            {
                o.Raw(255, 0xDA); o.W(6 + 2 * k); o.Raw(k); for (int i = 0; i < k; i++) o.Raw(s + i + 1, 0); o.Raw(near, ilv, 0); Ls l = new Ls(); l.Near = near; l.Max = max; l.T1 = t == null ? t1 : t[0]; l.T2 = t == null ? t2 : t[1]; l.T3 = t == null ? t3 : t[2]; l.Reset = t == null ? 64 : t[3]; l.Init(bits); int[] ri = new int[n]; int[][] pr = new int[n][], cu = new int[n][]; for (int c = 0; c < n; c++) { pr[c] = new int[w + 2]; cu[c] = new int[w + 2]; }
                for (int y = 0; y < h; y++)
                {
                    for (int c = s; c < s + k; c++) { pr[c][w + 1] = pr[c][w]; cu[c][0] = pr[c][1]; }
                    if (ilv < 2) for (int c = s; c < s + k; c++) { int[] p = pr[c], u = cu[c]; int x = 1; while (x <= w) { int a = u[x - 1], q = l.Ctx(a, p[x], p[x - 1], p[x + 1]), v = d[(y * w + x - 1) * n + c]; if (q != 0) { u[x] = l.Reg(q, a, p[x], p[x - 1], v); x++; continue; } int len = 0; while (x <= w && Math.Abs(d[(y * w + x - 1) * n + c] - a) <= near) { u[x++] = a; len++; } l.Run(len, x > w, ref ri[c]); if (x > w) break; u[x] = l.Stop(a, p[x], d[(y * w + x - 1) * n + c], true, ri[c]); if (ri[c] > 0) ri[c]--; x++; } }
                    else { int x = 1; while (x <= w) { bool flat = true; int[] q = new int[n]; for (int c = 0; c < n; c++) { q[c] = l.Ctx(cu[c][x - 1], pr[c][x], pr[c][x - 1], pr[c][x + 1]); if (q[c] != 0) flat = false; } if (!flat) { for (int c = 0; c < n; c++) cu[c][x] = l.Reg(q[c], cu[c][x - 1], pr[c][x], pr[c][x - 1], d[(y * w + x - 1) * n + c]); x++; continue; } int len = 0; int[] a = new int[n]; for (int c = 0; c < n; c++) a[c] = cu[c][x - 1]; while (x <= w) { bool same = true; for (int c = 0; c < n; c++) if (Math.Abs(d[(y * w + x - 1) * n + c] - a[c]) > near) same = false; if (!same) break; for (int c = 0; c < n; c++) cu[c][x] = a[c]; x++; len++; } l.Run(len, x > w, ref ri[0]); if (x > w) break; for (int c = 0; c < n; c++) cu[c][x] = l.Stop(a[c], pr[c][x], d[(y * w + x - 1) * n + c], false, ri[0]); if (ri[0] > 0) ri[0]--; x++; } }
                    for (int c = s; c < s + k; c++) { for (int x = 1; x <= w; x++) back[(y * w + x - 1) * n + c] = cu[c][x]; int[] z = pr[c]; pr[c] = cu[c]; cu[c] = z; }
                }
                l.End(); byte[] b = l.M.ToArray(); o.M.Write(b, 0, b.Length);
            }
            o.Raw(255, 0xD9); return o.M.ToArray();
        }

        // ---- JPEG 2000
        public sealed class J2 { public int Levels = 3, Cw = 5, Ch = 5, Style, Prog, Layers = 1, Tw, Th, X0, Y0, Prec, Guard = 2, Parts = 1; public bool Rev = true, Mct, Sop, Eph, Signed; public double Q = 1.0 / 64; }   // Prec: 0 or the size of precincts as a power of two
        sealed class Mq   // annex C
        {
            static readonly int[] qe = { 0x5601, 0x3401, 0x1801, 0x0AC1, 0x0521, 0x0221, 0x5601, 0x5401, 0x4801, 0x3801, 0x3001, 0x2401, 0x1C01, 0x1601, 0x5601, 0x5401, 0x5101, 0x4801, 0x3801, 0x3401, 0x3001, 0x2801, 0x2401, 0x2201, 0x1C01, 0x1801, 0x1601, 0x1401, 0x1201, 0x1101, 0x0AC1, 0x09C1, 0x08A1, 0x0521, 0x0441, 0x02A1, 0x0221, 0x0141, 0x0111, 0x0085, 0x0049, 0x0025, 0x0015, 0x0009, 0x0005, 0x0001, 0x5601 }, nm = { 1, 2, 3, 4, 5, 38, 7, 8, 9, 10, 11, 12, 13, 29, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 45, 46 }, nl = { 1, 6, 9, 12, 29, 33, 6, 14, 14, 14, 17, 18, 20, 21, 14, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 46 };
            public int[] I = new int[19], M = new int[19]; public List<byte> O = new List<byte>(); uint a, c; int ct, b; bool first;
            public void Start() { a = 0x8000; c = 0; ct = 12; b = 0; first = true; O = new List<byte>(); } public void Reset() { Array.Clear(I, 0, 19); Array.Clear(M, 0, 19); I[0] = 4; I[17] = 3; I[18] = 46; }
            void Next(int v) { if (!first) O.Add((byte)b); first = false; b = v; }
            void ByteOut() { if (b == 255 && !first) { Next((int)(c >> 20)); c &= 0xFFFFF; ct = 7; } else { if ((c & 0x8000000) != 0 && !first) { b++; if (b == 255) { c &= 0x7FFFFFF; Next((int)(c >> 20)); c &= 0xFFFFF; ct = 7; return; } } Next((int)(c >> 19) & 255); c &= 0x7FFFF; ct = 8; } }
            void Norm() { do { a <<= 1; c <<= 1; if (--ct == 0) ByteOut(); } while ((a & 0x8000) == 0); }
            public void Code(int x, int d) { uint q = (uint)qe[I[x]]; a -= q; if (d == M[x]) { if ((a & 0x8000) == 0) { if (a < q) a = q; else c += q; I[x] = nm[I[x]]; Norm(); } else c += q; } else { if (a < q) c += q; else a = q; if (I[x] == 0 || I[x] == 6 || I[x] == 14) M[x] = 1 - M[x]; I[x] = nl[I[x]]; Norm(); } }
            public byte[] Flush() { uint t = c + a; c |= 0xFFFF; if (c >= t) c -= 0x8000; c <<= ct; ByteOut(); c <<= ct; ByteOut(); if (b != 255) O.Add((byte)b); return O.ToArray(); }
        }
        // All ones and zeros through one context, as in annex C and H.2 of the JBIG2 text
        public static byte[] MqAll(byte[] src) { Mq m = new Mq(); m.Start(); foreach (byte s in src) for (int i = 7; i >= 0; i--) m.Code(1, s >> i & 1); return m.Flush(); }
        sealed class Blk { public int X0, Y0, X1, Y1, Planes, Zero; public List<byte[]> Segs = new List<byte[]>(); public List<int> Np = new List<int>(); public int Total, Lb = 3, Done; public int First = -1; }
        // Codes one block of whole numbers with the three passes of annex D
        static void Block(int[] v, int w, int h, int kind, int style, Blk o)
        {
            int max = 0; foreach (int x in v) max = Math.Max(max, Math.Abs(x)); int planes = 0; while (max >> planes != 0) planes++; o.Planes = planes; if (planes == 0) return; bool[] sig = new bool[w * h], vis = new bool[w * h], refd = new bool[w * h]; Mq m = new Mq(); m.Reset(); m.Start(); int pass = 2, bit = planes - 1, nr = 0, count = 0; bool raw = false; List<byte> ro = new List<byte>(); int ra = 0, rn = 0, room = 8;
            Action<int> rput = delegate(int b) { ra = ra << 1 | b; if (++rn == room) { ro.Add((byte)ra); room = ra == 255 ? 7 : 8; ra = 0; rn = 0; } };
            Func<int, int, int, int> S = delegate(int x, int y, int y0) { return x >= 0 && y >= 0 && x < w && y < h && !((style & 8) != 0 && y >= y0 + 4) && sig[y * w + x] ? 1 : 0; }; Func<int, int, int, int> G = delegate(int x, int y, int y0) { return S(x, y, y0) == 0 ? 0 : (v[y * w + x] < 0 ? -1 : 1); };
            Func<int, int, int, int> zero = delegate(int x, int y, int y0) { int H = S(x - 1, y, y0) + S(x + 1, y, y0), V = S(x, y - 1, y0) + S(x, y + 1, y0), D = S(x - 1, y - 1, y0) + S(x + 1, y - 1, y0) + S(x - 1, y + 1, y0) + S(x + 1, y + 1, y0); if (kind == 3) { if (D >= 3) return 8; if (D == 2) return H + V > 0 ? 7 : 6; if (D == 1) return H + V > 1 ? 5 : 3 + H + V; return Math.Min(2, H + V); } if (kind == 1) { int t = H; H = V; V = t; } if (H == 2) return 8; if (H == 1) return V > 0 ? 7 : (D > 0 ? 6 : 5); if (V == 2) return 4; if (V == 1) return 3; return Math.Min(2, D); };
            Action<int, int, int> sign = delegate(int x, int y, int y0) { int H = Math.Max(-1, Math.Min(1, G(x - 1, y, y0) + G(x + 1, y, y0))), V = Math.Max(-1, Math.Min(1, G(x, y - 1, y0) + G(x, y + 1, y0))), c, f = 0; if (H == 1) c = V == 1 ? 13 : (V == 0 ? 12 : 11); else if (H == 0) { c = V == 0 ? 9 : 10; if (V < 0) f = 1; } else { c = V == 1 ? 11 : (V == 0 ? 12 : 13); f = 1; } int s = v[y * w + x] < 0 ? 1 : 0; if (raw) rput(s); else m.Code(c, s ^ f); };
            while (bit >= 0)
            {
                for (int y0 = 0; y0 < h; y0 += 4) for (int x = 0; x < w; x++)
                {
                    int y = y0, ye = Math.Min(h, y0 + 4); if (pass == 2 && ye - y0 == 4) { bool quiet = true; for (int k = y0; k < ye; k++) if (sig[k * w + x] || vis[k * w + x] || zero(x, k, y0) != 0) quiet = false; if (quiet) { int k = 0; while (k < 4 && (Math.Abs(v[(y0 + k) * w + x]) >> bit & 1) == 0) k++; if (k == 4) { m.Code(17, 0); continue; } m.Code(17, 1); m.Code(18, k >> 1); m.Code(18, k & 1); sign(x, y0 + k, y0); sig[(y0 + k) * w + x] = true; y = y0 + k + 1; } }
                    for (; y < ye; y++) { int i = y * w + x, b = Math.Abs(v[i]) >> bit & 1; if (pass == 0) { int z = zero(x, y, y0); if (sig[i] || z == 0) continue; if (raw) rput(b); else m.Code(z, b); if (b == 1) { sign(x, y, y0); sig[i] = true; } vis[i] = true; } else if (pass == 1) { if (!sig[i] || vis[i]) continue; if (raw) rput(b); else m.Code(refd[i] ? 16 : (zero(x, y, y0) != 0 ? 15 : 14), b); refd[i] = true; } else { if (sig[i] || vis[i]) continue; m.Code(zero(x, y, y0), b); if (b == 1) { sign(x, y, y0); sig[i] = true; } } }
                }
                if (pass == 2) { Array.Clear(vis, 0, vis.Length); if ((style & 32) != 0) { m.Code(18, 1); m.Code(18, 0); m.Code(18, 1); m.Code(18, 0); } } count++; nr++; pass = (pass + 1) % 3; if (pass == 0) bit--; if ((style & 2) != 0) m.Reset(); bool nextRaw = (style & 1) != 0 && nr >= 10 && pass != 2, lazyEnd = (style & 1) != 0 && nr >= 10 && (pass == 0 || pass == 2);
                if (bit < 0 || (style & 4) != 0 || lazyEnd) { byte[] s; if (raw) { int f = 0; while (rn > 0) { rput(f); f ^= 1; } if (ro.Count > 0 && ro[ro.Count - 1] == 255) ro.RemoveAt(ro.Count - 1); s = ro.ToArray(); ro.Clear(); ra = 0; rn = 0; room = 8; } else s = m.Flush(); o.Segs.Add(s); o.Np.Add(count); count = 0; m.Start(); raw = nextRaw; }
            }
            o.Total = nr;
        }
        sealed class HOut { public List<byte> O = new List<byte>(); int a, n, room = 8; public void Put(int v, int k) { for (int i = k - 1; i >= 0; i--) { a = a << 1 | (v >> i & 1); if (++n == room) { O.Add((byte)a); room = a == 255 ? 7 : 8; a = 0; n = 0; } } } public void End() { while (n > 0) Put(0, 1); if (room == 7) { O.Add(0); room = 8; } } }
        sealed class TT { int[] val, low; bool[] known; List<int> W = new List<int>(), F = new List<int>(); public TT(int w, int h, int[] leaf) { int n = 0, a = w, b = h; while (true) { W.Add(a); F.Add(n); n += a * b; if (a * b <= 1) break; a = (a + 1) / 2; b = (b + 1) / 2; } val = Enumerable.Repeat(int.MaxValue, n).ToArray(); low = new int[n]; known = new bool[n]; for (int i = 0; i < w * h; i++) for (int k = 0; k < W.Count; k++) { int j = F[k] + (i / w >> k) * W[k] + (i % w >> k); val[j] = Math.Min(val[j], leaf[i]); } } public void Code(HOut o, int x, int y, int t) { int l = 0; for (int k = W.Count - 1; k >= 0; k--) { int j = F[k] + (y >> k) * W[k] + (x >> k); if (l > low[j]) low[j] = l; else l = low[j]; while (l < t) { if (l >= val[j]) { if (!known[j]) { o.Put(1, 1); known[j] = true; } break; } o.Put(0, 1); l++; } low[j] = l; } } }
        sealed class Pc { public List<Blk>[] B; public int[] Nw, Nh; public TT[] In, Ze; } sealed class Rs { public int X0, Y0, X1, Y1, Np, Nq, P, Lev; public Pc[] Pcs; }
        static int Up(int a, int b) { return (int)Math.Ceiling(a / (double)b); }
        static void Fwd(double[] t, int i0, int n, bool rev)
        {
            if (n == 1) { if ((i0 & 1) == 1) t[0] *= 2; return; } Func<int, int> mir = delegate(int i) { int m = 2 * (n - 1); i = (i % m + m) % m; return i < n ? i : m - i; };
            Action<int, Func<double, double>> lift = delegate(int odd, Func<double, double> f) { for (int i = 0; i < n; i++) if ((i + i0 & 1) == odd) t[i] += f(t[mir(i - 1)] + t[mir(i + 1)]); };
            if (rev) { lift(1, delegate(double s) { return -Math.Floor(s / 2); }); lift(0, delegate(double s) { return Math.Floor((s + 2) / 4); }); } else { lift(1, delegate(double s) { return -1.586134342059924 * s; }); lift(0, delegate(double s) { return -0.052980118572961 * s; }); lift(1, delegate(double s) { return 0.882911075530934 * s; }); lift(0, delegate(double s) { return 0.443506852043971 * s; }); for (int i = 0; i < n; i++) t[i] *= (i + i0 & 1) == 0 ? 1 / 1.230174104914001 : 1.230174104914001; }
            double[] o = new double[n]; int k = 0; for (int p = 0; p < 2; p++) for (int i = 0; i < n; i++) if ((i + i0 & 1) == p) o[k++] = t[i]; Array.Copy(o, t, n);
        }
        public static byte[] J2Enc(int[] d, int w, int h, int n, int bits, J2 s)
        {
            Out o = new Out(); Action<int> L = delegate(int v) { o.W(v >> 16 & 0xFFFF); o.W(v & 0xFFFF); }; int X1 = s.X0 + w, Y1 = s.Y0 + h, tw = s.Tw > 0 ? s.Tw : X1, th = s.Th > 0 ? s.Th : Y1; o.Raw(255, 0x4F, 255, 0x51); o.W(38 + 3 * n); o.W(0); L(X1); L(Y1); L(s.X0); L(s.Y0); L(tw); L(th); L(0); L(0); o.W(n); for (int c = 0; c < n; c++) o.Raw(bits - 1 | (s.Signed ? 128 : 0), 1, 1);
            o.Raw(255, 0x52); o.W(12 + (s.Prec > 0 ? s.Levels + 1 : 0)); o.Raw((s.Prec > 0 ? 1 : 0) | (s.Sop ? 2 : 0) | (s.Eph ? 4 : 0), s.Prog); o.W(s.Layers); o.Raw(s.Mct ? 1 : 0, s.Levels, s.Cw - 2, s.Ch - 2, s.Style, s.Rev ? 1 : 0); if (s.Prec > 0) for (int i = 0; i <= s.Levels; i++) o.Raw(s.Prec << 4 | s.Prec);
            int nb = 3 * s.Levels + 1; int[] ex = new int[nb], mu = new int[nb]; double[] step = new double[nb]; for (int i = 0; i < nb; i++) { int kind = i == 0 ? 0 : (i - 1) % 3 + 1, gain = (kind & 1) + (kind >> 1); if (s.Rev) { ex[i] = bits + gain + (s.Mct ? 1 : 0); step[i] = 1; } else { double st = s.Q * (1 << bits) / 64 * (i == 0 ? 0.7 : 1); int e = 0; double r = Math.Pow(2, bits + gain); while (r / Math.Pow(2, e) > st) e++; mu[i] = (int)((st * Math.Pow(2, e) / r - 1) * 2048); mu[i] = Math.Max(0, Math.Min(2047, mu[i])); ex[i] = e; step[i] = r / Math.Pow(2, e) * (1 + mu[i] / 2048.0); } }
            o.Raw(255, 0x5C); if (s.Rev) { o.W(3 + nb); o.Raw(s.Guard << 5); foreach (int e in ex) o.Raw(e << 3); } else { o.W(3 + 2 * nb); o.Raw(s.Guard << 5 | 2); for (int i = 0; i < nb; i++) o.W(ex[i] << 11 | mu[i]); }
            int cols = Up(X1, tw), rows = Up(Y1, th); for (int t = 0; t < cols * rows; t++)
            {
                int ax = Math.Max(s.X0, t % cols * tw), ay = Math.Max(s.Y0, t / cols * th), bx = Math.Min(X1, (t % cols + 1) * tw), by = Math.Min(Y1, (t / cols + 1) * th), W = bx - ax, H = by - ay; double[][] v = new double[n][]; for (int c = 0; c < n; c++) { v[c] = new double[W * H]; for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) v[c][y * W + x] = d[((ay - s.Y0 + y) * w + ax - s.X0 + x) * n + c] - (s.Signed ? 0 : 1 << bits - 1); }
                if (s.Mct) for (int i = 0; i < W * H; i++) { double r = v[0][i], g = v[1][i], b = v[2][i]; if (s.Rev) { v[0][i] = Math.Floor((r + 2 * g + b) / 4); v[1][i] = b - g; v[2][i] = r - g; } else { v[0][i] = 0.299 * r + 0.587 * g + 0.114 * b; v[1][i] = -0.168736 * r - 0.331264 * g + 0.5 * b; v[2][i] = 0.5 * r - 0.418688 * g - 0.081312 * b; } }
                Rs[][] all = new Rs[n][]; for (int c = 0; c < n; c++)
                {
                    int[][] sub = new int[nb][], box = new int[nb][]; double[] cur = v[c]; int cx0 = ax, cy0 = ay, cw = W, chh = H; for (int l = 0; l < s.Levels; l++)
                    {
                        double[] line = new double[chh]; for (int x = 0; x < cw; x++) { for (int y = 0; y < chh; y++) line[y] = cur[y * cw + x]; if (chh > 0) Fwd(line, cy0, chh, s.Rev); for (int y = 0; y < chh; y++) cur[y * cw + x] = line[y]; } line = new double[cw]; for (int y = 0; y < chh; y++) { Array.Copy(cur, y * cw, line, 0, cw); if (cw > 0) Fwd(line, cx0, cw, s.Rev); Array.Copy(line, 0, cur, y * cw, cw); }
                        int nx = Up(cx0, 2), ny = Up(cy0, 2), lw = Up(cx0 + cw, 2) - nx, lh = Up(cy0 + chh, 2) - ny; for (int k = 1; k < 4; k++) { int b = 3 * (s.Levels - 1 - l) + k, xo = k & 1, yo = k >> 1, sx = xo == 1 ? lw : 0, sy = yo == 1 ? lh : 0, sw = xo == 1 ? cw - lw : lw, sh = yo == 1 ? chh - lh : lh; sub[b] = Cut(cur, cw, sx, sy, sw, sh, step[b], s.Rev); box[b] = new int[] { xo == 1 ? cx0 / 2 : nx, yo == 1 ? cy0 / 2 : ny, sw, sh }; } double[] low = new double[lw * lh]; for (int y = 0; y < lh; y++) Array.Copy(cur, y * cw, low, y * lw, lw); cur = low; cx0 = nx; cy0 = ny; cw = lw; chh = lh;
                    }
                    sub[0] = Cut(cur, cw, 0, 0, cw, chh, step[0], s.Rev); box[0] = new int[] { cx0, cy0, cw, chh }; all[c] = new Rs[s.Levels + 1];
                    for (int r = 0; r <= s.Levels; r++)
                    {
                        Rs z = new Rs(); int lev = s.Levels - r, P = s.Prec > 0 ? s.Prec : 15; z.Lev = lev; z.P = P; z.X0 = Up(ax, 1 << lev); z.Y0 = Up(ay, 1 << lev); z.X1 = Up(bx, 1 << lev); z.Y1 = Up(by, 1 << lev); z.Np = z.X1 > z.X0 ? Up(z.X1, 1 << P) - z.X0 / (1 << P) : 0; z.Nq = z.Y1 > z.Y0 ? Up(z.Y1, 1 << P) - z.Y0 / (1 << P) : 0; z.Pcs = new Pc[z.Np * z.Nq]; int bands = r == 0 ? 1 : 3, sp = r == 0 ? P : P - 1, bw = Math.Min(sp, s.Cw), bh = Math.Min(sp, s.Ch);
                        for (int p = 0; p < z.Pcs.Length; p++)
                        {
                            Pc q = new Pc(); q.B = new List<Blk>[bands]; q.Nw = new int[bands]; q.Nh = new int[bands]; q.In = new TT[bands]; q.Ze = new TT[bands]; for (int i = 0; i < bands; i++)
                            {
                                int id = r == 0 ? 0 : 3 * (r - 1) + 1 + i; int[] g = box[id]; q.B[i] = new List<Blk>(); int px = (z.X0 / (1 << P) + p % z.Np) << sp, py = (z.Y0 / (1 << P) + p / z.Np) << sp, x0 = Math.Max(px, g[0]), y0 = Math.Max(py, g[1]), x1 = Math.Min(px + (1 << sp), g[0] + g[2]), y1 = Math.Min(py + (1 << sp), g[1] + g[3]); if (x1 <= x0 || y1 <= y0) continue; int gx = x0 >> bw, gy = y0 >> bh; q.Nw[i] = Up(x1, 1 << bw) - gx; q.Nh[i] = Up(y1, 1 << bh) - gy;
                                for (int j = 0; j < q.Nw[i] * q.Nh[i]; j++) { Blk b = new Blk(); int ux = gx + j % q.Nw[i], uy = gy + j / q.Nw[i]; b.X0 = Math.Max(x0, ux << bw); b.Y0 = Math.Max(y0, uy << bh); b.X1 = Math.Min(x1, ux + 1 << bw); b.Y1 = Math.Min(y1, uy + 1 << bh); int kw = b.X1 - b.X0, kh = b.Y1 - b.Y0; int[] data = new int[kw * kh]; for (int y = 0; y < kh; y++) Array.Copy(sub[id], (b.Y0 - g[1] + y) * g[2] + b.X0 - g[0], data, y * kw, kw); Block(data, kw, kh, r == 0 ? 0 : i + 1, s.Style, b); b.Zero = s.Guard + ex[id] - 1 - b.Planes; if (b.Zero < 0) throw new Exception("too few guard bits"); b.First = b.Total == 0 ? 99 : (s.Layers > 1 ? j % s.Layers : 0); q.B[i].Add(b); }
                                q.In[i] = new TT(q.Nw[i], q.Nh[i], q.B[i].Select(delegate(Blk b) { return b.First; }).ToArray()); q.Ze[i] = new TT(q.Nw[i], q.Nh[i], q.B[i].Select(delegate(Blk b) { return b.Zero; }).ToArray());
                            }
                            z.Pcs[p] = q;
                        }
                        all[c][r] = z;
                    }
                }
                // The packets, with the loops of annex B.12
                List<byte> body = new List<byte>(); List<int> ends = new List<int>(); int nr = 0; Action<int, int, int, int> put = delegate(int l, int r, int c, int p) { ends.Add(body.Count); Packet(body, all[c][r].Pcs[p], l, s, nr++); }; int R = s.Levels + 1; Func<int, int, int, int, int> at = delegate(int c, int r, int x, int y) { Rs z = all[c][r]; if (z.Pcs.Length == 0) return -1; int sz = 1 << Math.Min(30, z.P + z.Lev); if (!(y % sz == 0 || y == ay && (z.Y0 << z.Lev) % sz != 0) || !(x % sz == 0 || x == ax && (z.X0 << z.Lev) % sz != 0)) return -1; return (Up(y, 1 << z.Lev) >> z.P) * z.Np - (z.Y0 >> z.P) * z.Np + (Up(x, 1 << z.Lev) >> z.P) - (z.X0 >> z.P); };
                if (s.Prog == 0) { for (int l = 0; l < s.Layers; l++) for (int r = 0; r < R; r++) for (int c = 0; c < n; c++) for (int p = 0; p < all[c][r].Pcs.Length; p++) put(l, r, c, p); } else if (s.Prog == 1) { for (int r = 0; r < R; r++) for (int l = 0; l < s.Layers; l++) for (int c = 0; c < n; c++) for (int p = 0; p < all[c][r].Pcs.Length; p++) put(l, r, c, p); }
                else if (s.Prog == 2) { for (int r = 0; r < R; r++) for (int y = ay; y < by; y++) for (int x = ax; x < bx; x++) for (int c = 0; c < n; c++) { int p = at(c, r, x, y); if (p >= 0) for (int l = 0; l < s.Layers; l++) put(l, r, c, p); } } else if (s.Prog == 3) { for (int y = ay; y < by; y++) for (int x = ax; x < bx; x++) for (int c = 0; c < n; c++) for (int r = 0; r < R; r++) { int p = at(c, r, x, y); if (p >= 0) for (int l = 0; l < s.Layers; l++) put(l, r, c, p); } } else { for (int c = 0; c < n; c++) for (int y = ay; y < by; y++) for (int x = ax; x < bx; x++) for (int r = 0; r < R; r++) { int p = at(c, r, x, y); if (p >= 0) for (int l = 0; l < s.Layers; l++) put(l, r, c, p); } }
                byte[] all2 = body.ToArray(); int off = 0; for (int k = 0; k < s.Parts; k++) { int len = k == s.Parts - 1 ? all2.Length - off : ends[Math.Min(ends.Count - 1, (k + 1) * ends.Count / s.Parts)] - off; o.Raw(255, 0x90); o.W(10); o.W(t); L(len + 14); o.Raw(k, s.Parts, 255, 0x93); o.M.Write(all2, off, len); off += len; }
            }
            o.Raw(255, 0xD9); return o.M.ToArray();
        }
        static int[] Cut(double[] a, int stride, int x0, int y0, int w, int h, double step, bool rev) { int[] o = new int[w * h]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { double v = a[(y0 + y) * stride + x0 + x]; o[y * w + x] = rev ? (int)v : (int)(Math.Sign(v) * Math.Floor(Math.Abs(v) / step)); } return o; }
        static void Packet(List<byte> o, Pc q, int l, J2 s, int nr)
        {
            if (s.Sop) o.AddRange(new byte[] { 255, 0x91, 0, 4, (byte)(nr >> 8), (byte)nr }); HOut h = new HOut(); List<byte> data = new List<byte>(); h.Put(1, 1); for (int i = 0; i < q.B.Length; i++) for (int j = 0; j < q.B[i].Count; j++)
            {
                Blk b = q.B[i][j]; int x = j % q.Nw[i], y = j / q.Nw[i], take = l < b.First ? 0 : (l == s.Layers - 1 ? b.Total - b.Done : Math.Min(b.Total - b.Done, 1 + (j + l) % 5)); if (b.Done == 0) q.In[i].Code(h, x, y, l + 1); else h.Put(take > 0 ? 1 : 0, 1); if (take == 0) { if (b.Done == 0 && l >= b.First) throw new Exception("empty"); continue; } if (b.Done == 0) q.Ze[i].Code(h, x, y, b.Zero + 1);
                if (take == 1) h.Put(0, 1); else if (take == 2) h.Put(2, 2); else if (take < 6) h.Put(12 | take - 3, 4); else if (take < 37) h.Put(0x1E0 | take - 6, 9); else h.Put(0xFF80 | take - 37, 16);
                // Which parts, and how many bytes of each
                List<int[]> add = new List<int[]>(); int pos = 0, left = take, done = b.Done; for (int k = 0; k < b.Segs.Count && left > 0; k++) { int np = b.Np[k]; if (done >= pos + np) { pos += np; continue; } int inside = done - pos, g = Math.Min(left, np - inside), len = b.Segs[k].Length, from = (int)((long)len * inside / np), to = inside + g == np ? len : (int)((long)len * (inside + g) / np); add.Add(new int[] { g, to - from, k, from }); left -= g; done += g; pos += np; }
                int need = b.Lb; foreach (int[] a in add) { int lg = 0; while (a[0] >> lg + 1 != 0) lg++; int bl = 0; while (a[1] >> bl != 0) bl++; need = Math.Max(need, bl - lg); } h.Put((1 << need - b.Lb + 1) - 2, need - b.Lb + 1); b.Lb = need; foreach (int[] a in add) { int lg = 0; while (a[0] >> lg + 1 != 0) lg++; h.Put(a[1], b.Lb + lg); for (int z = 0; z < a[1]; z++) data.Add(b.Segs[a[2]][a[3] + z]); } b.Done += take;
            }
            h.End(); o.AddRange(h.O); if (s.Eph) o.AddRange(new byte[] { 255, 0x92 }); o.AddRange(data);
        }
    }

    // An invented body: soft ellipses on black, 12 bits
    public static class Body
    {
        public static int[] Slice(int w, int h, double z) { int[] d = new int[w * h]; Random r = new Random(5); for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { double a = (x - w * .5) / (w * .42), b = (y - h * .5) / (h * .36), v = 40; double e = a * a + b * b; if (e < 1) { v = e > .93 ? 1300 : 1050; for (int s = -1; s < 2; s += 2) { double p = (a - s * .42) / (.3 - z * .1), q = b / .62; if (p * p + q * q < 1) v = 260 + 220 * Math.Max(0, Math.Sin(p * 19 + z) * Math.Cos(q * 23)); } double m = a / .13, n = (b - .62) / .2; if (m * m + n * n < 1) v = 2100; m = (a + .12) / .2; n = (b + .12) / (.22 + z * .06); if (m * m + n * n < 1) v = 1240; } d[y * w + x] = Math.Max(0, Math.Min(4095, (int)(v + r.Next(-28, 29)))); } return d; }
        static readonly string[] who = { "Testsson^Rex", "Provsson^Kalle", "Exempel^Maja" };
        static Dc Head(string ts, int p, string mod, string what) { return new Dc(ts).S(0x00100010, "PN", who[p]).S(0x00100020, "LO", "P-100" + p).S(0x00100030, "DA", "20190412").S(0x00080020, "DA", "2024030" + (p + 1)).S(0x00080050, "SH", "A-77" + p).S(0x00080060, "CS", mod).S(0x00080080, "LO", "KLINIK01").S(0x00081030, "LO", what).S(0x0020000D, "UI", "1.2.77." + p).S(0x0020000E, "UI", "1.2.77." + p + ".1"); }
        // ct x 3 slices, cr large pictures, a film in colour with film frames, a damaged file and a report
        public static void Make(string dir, int ct, int cr, int film)
        {
            const string le = "1.2.840.10008.1.2.1"; for (int p = 0; p < 3; p++) for (int i = 0; i < ct; i++) { Dc f = Head(le, p, "CT", "Thorax").S(0x00281050, "DS", "1000").S(0x00281051, "DS", "2000").S(0x00200013, "IS", (i + 1).ToString()).Image(512, 512, 1, "MONOCHROME2", 16, 12, false); Dc.Put(dir + "\\2024\\P-100" + p + "\\CT\\IM" + (i + 1).ToString("D4") + ".dcm", f.File(f.Bytes(Slice(512, 512, i / (double)ct), 16), "OW")); }
            for (int i = 0; i < cr; i++) { Dc f = Head("1.2.840.10008.1.2.4.70", 1, "CR", "Thorax").Image(1200, 1500, 1, "MONOCHROME1", 16, 12, false); int[] v = Slice(1200, 1500, i * .2); for (int k = 0; k < v.Length; k++) v[k] = 4095 - v[k]; Dc.Put(dir + "\\2024\\P-1001\\CR\\IM" + (i + 1) + ".dcm", f.Packed(new byte[][][] { new byte[][] { Enc.LossEnc(v, 1200, 1500, 1, 12, 1, 0, 0, false) } }, 0)); }
            if (film > 0) { MemoryStream m = new MemoryStream(); for (int i = 0; i < film; i++) { int[] v = Slice(320, 240, .5 + .5 * Math.Sin(i * .5)); foreach (int x in v) { int g = Math.Min(255, x / 9); m.WriteByte((byte)g); m.WriteByte((byte)(g * 9 / 10)); m.WriteByte((byte)(g * 7 / 10)); } } Dc f = Head(le, 2, "US", "Heart").S(0x00180040, "IS", "20").S(0x00280008, "IS", film.ToString()).Image(320, 240, 3, "RGB", 8, 8, false); Dc.Put(dir + "\\2024\\P-1002\\US\\FILM1.dcm", f.File(m.ToArray(), "OB")); }
            Dc.Put(dir + "\\2024\\P-1000\\CT\\REPORT.dcm", Head(le, 0, "SR", "Report").S(0x00080016, "UI", "1.2.840.10008.5.1.4.1.1.88.11").S(0x00080018, "UI", "1.2.77.9").Whole(null)); byte[] c = new byte[60000]; Array.Copy(File.ReadAllBytes(dir + "\\2024\\P-1000\\CT\\IM0001.dcm"), c, c.Length); Dc.Put(dir + "\\2024\\P-1000\\CT\\CUT.dcm", c);
        }
    }
    // Writes DICOM files for the tests
    public sealed class Dc
    {
        readonly string ts; readonly bool expl, big; readonly SortedDictionary<uint, byte[]> d = new SortedDictionary<uint, byte[]>(); static readonly Encoding L = Encoding.GetEncoding(28591);
        public Dc(string ts) { this.ts = ts; expl = ts != "1.2.840.10008.1.2"; big = ts == "1.2.840.10008.1.2.2"; }
        static void P(MemoryStream m, int v, int n, bool big) { for (int i = 0; i < n; i++) m.WriteByte((byte)(v >> 8 * (big ? n - 1 - i : i))); }
        static byte[] El(uint tag, string vr, byte[] v, bool expl, bool big, bool open) { MemoryStream m = new MemoryStream(); P(m, (int)(tag >> 16), 2, big); P(m, (int)(tag & 0xFFFF), 2, big); int n = open ? -1 : v.Length + (v.Length & 1); if (expl) { m.WriteByte((byte)vr[0]); m.WriteByte((byte)vr[1]); if ("OB OW OF SQ UN UT OV".IndexOf(vr) >= 0) { P(m, 0, 2, big); P(m, n, 4, big); } else P(m, n, 2, big); } else P(m, n, 4, big); m.Write(v, 0, v.Length); if (!open && (v.Length & 1) == 1) m.WriteByte((byte)(vr == "OB" || vr == "UI" || vr == "OW" ? 0 : 32)); return m.ToArray(); }
        public Dc S(uint tag, string vr, string v) { d[tag] = El(tag, vr, L.GetBytes(v), expl, big, false); return this; }
        public Dc U(uint tag, params int[] v) { return U2(tag, "US", v); } public Dc U2(uint tag, string vr, int[] v) { MemoryStream m = new MemoryStream(); foreach (int x in v) P(m, x, 2, big); d[tag] = El(tag, vr, m.ToArray(), expl, big, false); return this; } public Dc B(uint tag, string vr, byte[] v) { d[tag] = El(tag, vr, v, expl, big, false); return this; }
        byte[] Body() { MemoryStream m = new MemoryStream(); foreach (byte[] b in d.Values) m.Write(b, 0, b.Length); return m.ToArray(); }
        // open: sequence and items without a length
        public Dc Q(uint tag, bool open, params Dc[] items) { MemoryStream m = new MemoryStream(); foreach (Dc i in items) { byte[] b = i.Body(); P(m, 0xFFFE, 2, big); P(m, 0xE000, 2, big); P(m, open ? -1 : b.Length, 4, big); m.Write(b, 0, b.Length); if (open) { P(m, 0xFFFE, 2, big); P(m, 0xE00D, 2, big); P(m, 0, 4, big); } } if (open) { P(m, 0xFFFE, 2, big); P(m, 0xE0DD, 2, big); P(m, 0, 4, big); } d[tag] = El(tag, "SQ", m.ToArray(), expl, big, open); return this; }
        // The usual tags of an image
        public Dc Image(int w, int h, int n, string photo, int alloc, int bits, bool signed) { S(0x00080016, "UI", "1.2.840.10008.5.1.4.1.1.7"); if (!d.ContainsKey(0x00080018)) S(0x00080018, "UI", "1.2.3." + Interlocked.Increment(ref nr)); U(0x00280002, n); S(0x00280004, "CS", photo); if (n > 1 && !d.ContainsKey(0x00280006)) U(0x00280006, 0); U(0x00280010, h); U(0x00280011, w); U(0x00280100, alloc); U(0x00280101, bits); U(0x00280102, bits - 1); U(0x00280103, signed ? 1 : 0); return this; } static int nr;
        // Values as the bytes of an uncompressed image
        public byte[] Bytes(int[] v, int alloc) { MemoryStream m = new MemoryStream(); foreach (int x in v) P(m, x, alloc / 8, big); return m.ToArray(); }
        public byte[] File(byte[] px, string vr) { B(0x7FE00010, vr, px); return Whole(null); }
        // Compressed: the parts of every frame. table: 0 no offsets, 1 with offsets, 2 with the extended table
        public byte[] Packed(byte[][][] frames, int table) { MemoryStream m = new MemoryStream(), bot = new MemoryStream(), ext = new MemoryStream(), all = new MemoryStream(); foreach (byte[][] f in frames) { P(bot, (int)all.Length, 4, false); ext.Write(BitConverter.GetBytes(all.Length), 0, 8); foreach (byte[] p in f) { P(all, 0xFFFE, 2, false); P(all, 0xE000, 2, false); P(all, p.Length + (p.Length & 1), 4, false); all.Write(p, 0, p.Length); if ((p.Length & 1) == 1) all.WriteByte(0); } } if (table == 2) B(0x7FE00001, "OV", ext.ToArray()); P(m, 0xFFFE, 2, false); P(m, 0xE000, 2, false); P(m, table == 1 ? (int)bot.Length : 0, 4, false); if (table == 1) m.Write(bot.ToArray(), 0, (int)bot.Length); m.Write(all.ToArray(), 0, (int)all.Length); P(m, 0xFFFE, 2, false); P(m, 0xE0DD, 2, false); P(m, 0, 4, false); return Whole(El(0x7FE00010, "OB", m.ToArray(), true, false, true)); }
        public byte[] Whole(byte[] tail) { MemoryStream m = new MemoryStream(); m.Write(new byte[128], 0, 128); m.Write(L.GetBytes("DICM"), 0, 4); byte[] t = El(0x00020010, "UI", L.GetBytes(ts), true, false, false), g = El(0x00020000, "UL", BitConverter.GetBytes(t.Length), true, false, false); m.Write(g, 0, g.Length); m.Write(t, 0, t.Length); byte[] b = Body(); if (tail != null) b = b.Concat(tail).ToArray(); if (ts == "1.2.840.10008.1.2.1.99") { MemoryStream z = new MemoryStream(); using (DeflateStream x = new DeflateStream(z, CompressionMode.Compress, true)) x.Write(b, 0, b.Length); b = z.ToArray(); } m.Write(b, 0, b.Length); return m.ToArray(); }
        public static void Put(string p, byte[] b) { Directory.CreateDirectory(Path.GetDirectoryName(p)); System.IO.File.WriteAllBytes(p, b); }
        public static byte[] Eight(int[] v) { return v.Select(delegate(int x) { return (byte)Math.Min(255, x / 9); }).ToArray(); }
        public static int[] Raw(int[] v, int bits) { return v.Select(delegate(int x) { return x & (1 << bits) - 1; }).ToArray(); }
        // What the page would show of a file: the size, then grey values or blue, green, red. frame from 0
        public static Pic Show(byte[] b, int frame) { Head h = new Head(); if (h.Load(b, b.Length) != Kind.Ok) throw new Unreadable(h.Why, false); if (h.CheckEnd(null) != Kind.Ok) throw new Unreadable(h.Why, false); Pixels p = new Pixels(h, null, new Frame()); Pic o = new Pic(); p.Show(frame, o); double t = p.Tall(); int w, k; Scale.Size(p.W, p.H, t, 0, out w, out k); return Scale.To(o, w, k, new Pic()); }
        public static double Fps(byte[] b) { Head h = new Head(); h.Load(b, b.Length); return new Pixels(h, null, new Frame()).Rate(); }
        public static int[] Ints(Pic p) { int[] r = new int[p.Stride * p.H]; for (int i = 0; i < r.Length; i++) r[i] = p.D[i]; return r; }
        // How a damaged file behaves: 1 a picture, 0 a clear message. Anything else is an error in the program and is thrown
        public static int Try(byte[] b) { try { Show(b, 0); return 1; } catch (Unreadable) { return 0; } }
        public static int[] Harm(byte[] file, int from, int times, int seed) { Random r = new Random(seed); int a = 0; for (int i = 0; i < times; i++) { byte[] b = (byte[])file.Clone(); int n = 1 + r.Next(3); for (int k = 0; k < n; k++) b[from + r.Next(b.Length - from)] = (byte)r.Next(256); a += Try(b); } return new int[] { a, times - a }; }
        // Cuts the compressed data at many places. The number of cuts that gave a picture that is not the same as the whole one
        public static int Cuts(string kind, byte[] data, int step) { Frame f = new Frame(); Dec(kind, data, data.Length, f); ushort[] good = new ushort[f.W * f.H * f.N]; Array.Copy(f.D, good, good.Length); int bad = 0; for (int n = 0; n < data.Length; n += step) { try { byte[] part = new byte[n]; Array.Copy(data, part, n); Dec(kind, part, n, f); for (int i = 0; i < good.Length; i++) if (good[i] != f.D[i]) { bad++; break; } } catch (Unreadable) { } } return bad; }
        static void Dec(string kind, byte[] b, int n, Frame f) { try { if (kind == "jpg") Jpg.Decode(b, 0, n, f); else if (kind == "jls") Jls.Decode(b, 0, n, f); else J2k.Decode(b, 0, n, f); } catch (IndexOutOfRangeException) { throw Unreadable.Cut(); } }
    }

    // Reads a film back with Windows
    public sealed class Film
    {
        [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IReader { void a(); void b(); void c(); void GetCurrentMediaType(int s, [MarshalAs(UnmanagedType.IUnknown)] out object t); void SetCurrentMediaType(int s, IntPtr r, [MarshalAs(UnmanagedType.IUnknown)] object t); void d(); void ReadSample(int s, int f, out int i, out int flags, out long time, out ISamp p); }
        [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAt { void a0(); void a1(); void a2(); void a3(); void a4(); void GetUINT64(ref Guid k, out ulong v); void a6(); void a7(); void a8(); void a9(); void b0(); void b1(); void b2(); void b3(); void b4(); void b5(); void b6(); void b7(); void b9(); void c0(); void b8(); void SetGUID(ref Guid k, ref Guid v); }
        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISamp { void a0(); void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void b0(); void b1(); void b2(); void b3(); void b4(); void b5(); void b6(); void b7(); void b8(); void b9(); void c0(); void c1(); void c2(); void c3(); void c4(); void c5(); void c6(); void c7(); void c8(); void c9(); void d0(); void d1(); void d2(); void d3(); void d4(); void d5(); void d6(); void d7(); void ConvertToContiguousBuffer(out IBuf b); }
        [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IBuf { void Lock(out IntPtr p, out int max, out int now); void Unlock(); }
        [DllImport("mfplat")] static extern int MFStartup(int v, int f); [DllImport("mfplat", PreserveSig = false)] static extern void MFCreateMediaType([MarshalAs(UnmanagedType.IUnknown)] out object t); [DllImport("mfreadwrite", PreserveSig = false)] static extern void MFCreateSourceReaderFromURL([MarshalAs(UnmanagedType.LPWStr)] string u, IntPtr a, [MarshalAs(UnmanagedType.IUnknown)] out object r);
        public int W, H, Count; public double Fps; public long Last; public readonly List<long> T = new List<long>(); public readonly List<byte[]> Y = new List<byte[]>(), UV = new List<byte[]>();   // the first rows of the buffer: grey, then the two colours
        public static Film Read(string p)
        {
            MFStartup(0x20070, 1); object o, t; MFCreateSourceReaderFromURL(p, IntPtr.Zero, out o); IReader r = (IReader)o; MFCreateMediaType(out t); Guid a = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), b = new Guid("73646976-0000-0010-8000-00aa00389b71"), c = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), d = new Guid("3231564e-0000-0010-8000-00aa00389b71"), size = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), rate = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"); ((IAt)t).SetGUID(ref a, ref b); ((IAt)t).SetGUID(ref c, ref d); r.SetCurrentMediaType(-4, IntPtr.Zero, t); object now; r.GetCurrentMediaType(-4, out now); ulong v; Film f = new Film(); ((IAt)now).GetUINT64(ref size, out v); f.W = (int)(v >> 32); f.H = (int)(uint)v; ((IAt)now).GetUINT64(ref rate, out v); f.Fps = (v >> 32) / (double)(uint)v;
            while (true) { int i, fl; long time; ISamp s; r.ReadSample(-4, 0, out i, out fl, out time, out s); if (s != null) { f.Count++; f.Last = time; f.T.Add(time); IBuf x; s.ConvertToContiguousBuffer(out x); IntPtr q; int m, n; x.Lock(out q, out m, out n); int st = f.W + 15 & ~15, rows = n * 2 / 3 / st; byte[] y = new byte[f.W * f.H], u = new byte[f.W * f.H / 2]; for (int k = 0; k < f.H; k++) Marshal.Copy(IntPtr.Add(q, k * st), y, k * f.W, f.W); for (int k = 0; k < f.H / 2; k++) Marshal.Copy(IntPtr.Add(q, (rows + k) * st), u, k * f.W, f.W); x.Unlock(); if (f.Count <= 40) { f.Y.Add(y); f.UV.Add(u); } Marshal.ReleaseComObject(x); Marshal.ReleaseComObject(s); } if ((fl & 2) != 0) break; } Marshal.ReleaseComObject(o); return f;
        }
    }
}
