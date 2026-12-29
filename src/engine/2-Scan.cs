namespace Dm
{
    // Text in as few bytes as possible: one byte per character when that is enough, otherwise two. No character is ever changed.
    // First byte 0-253 = number of characters. 254 and 255 are followed by a length of three bytes, 255 = two bytes per character
    public static class Pack
    {
        static bool Thin(string s) { for (int i = 0; i < s.Length; i++) if (s[i] > 255) return false; return true; }
        public static int Size(string s) { return Thin(s) ? (s.Length < 254 ? 1 : 4) + s.Length : 4 + 2 * s.Length; }
        static int Start(byte[] b, int p, int n, bool wide) { if (n > 0xFFFFFF) throw new DmException("The text is too long"); if (!wide && n < 254) { b[p] = (byte)n; return p + 1; } b[p] = (byte)(wide ? 255 : 254); b[p + 1] = (byte)n; b[p + 2] = (byte)(n >> 8); b[p + 3] = (byte)(n >> 16); return p + 4; }
        // Both return the position after the text
        public static int Put(byte[] b, int p, string s)
        {
            bool wide = !Thin(s); p = Start(b, p, s.Length, wide); for (int i = 0; i < s.Length; i++) { b[p++] = (byte)s[i]; if (wide) b[p++] = (byte)(s[i] >> 8); } return p;
        }
        public static int PutRaw(byte[] b, int p, byte[] u, int at, int chars)
        {
            bool wide = false; for (int i = 0; i < chars; i++) if (u[at + 2 * i + 1] != 0) { wide = true; break; }
            p = Start(b, p, chars, wide); if (wide) { Buffer.BlockCopy(u, at, b, p, 2 * chars); return p + 2 * chars; } for (int i = 0; i < chars; i++) b[p++] = u[at + 2 * i]; return p;
        }
        static bool Open(byte[] b, ref int p, out int n) { int k = b[p]; if (k < 254) { n = k; p++; return false; } n = b[p + 1] | b[p + 2] << 8 | b[p + 3] << 16; p += 4; return k == 255; }
        public static int Next(byte[] b, int p) { int n; bool w = Open(b, ref p, out n); return p + (w ? 2 * n : n); }
        public static string Get(byte[] b, int p) { int n; bool w = Open(b, ref p, out n); return n == 0 ? "" : (w ? Win.Str(b, p, n) : Tags.Latin.GetString(b, p, n)); }
        public static int Chars(byte[] b, int p, ref char[] to, int at)
        {
            int n; bool w = Open(b, ref p, out n); if (to.Length < at + n + 1) Array.Resize(ref to, at + n + 260); if (w) Buffer.BlockCopy(b, p, to, 2 * at, 2 * n); else for (int i = 0; i < n; i++) to[at + i] = (char)b[p + i]; return at + n;
        }
        // The same order as string.CompareOrdinal
        public static int Compare(byte[] a, int p, byte[] b, int q)
        {
            int n, m; bool w = Open(a, ref p, out n), v = Open(b, ref q, out m); int l = Math.Min(n, m); for (int i = 0; i < l; i++) { int x = w ? a[p + 2 * i] | a[p + 2 * i + 1] << 8 : a[p + i], y = v ? b[q + 2 * i] | b[q + 2 * i + 1] << 8 : b[q + i]; if (x != y) return x - y; } return n - m;
        }
        public static int CompareRaw(byte[] a, int p, byte[] u, int at, int chars)
        {
            int n; bool w = Open(a, ref p, out n); int l = Math.Min(n, chars); for (int i = 0; i < l; i++) { int x = w ? a[p + 2 * i] | a[p + 2 * i + 1] << 8 : a[p + i], y = u[at + 2 * i] | u[at + 2 * i + 1] << 8; if (x != y) return x - y; } return n - chars;
        }
        // end is written with small letters
        public static bool Ends(byte[] b, int p, string end) { int n; if (Open(b, ref p, out n)) { for (int i = 0; i < end.Length; i++) { int k = p + 2 * (n - end.Length + i); if (n < end.Length || b[k + 1] != 0 || Low(b[k]) != end[i]) return false; } return true; } if (n < end.Length) return false; for (int i = 0; i < end.Length; i++) if (Low(b[p + n - end.Length + i]) != end[i]) return false; return true; }
        public static bool RawEnds(byte[] u, int at, int chars, string end) { if (chars < end.Length) return false; for (int i = 0; i < end.Length; i++) { int k = at + 2 * (chars - end.Length + i); if (u[k] != end[i] || u[k + 1] != 0) return false; } return true; }
        static int Low(byte c) { return c >= 65 && c <= 90 ? c + 32 : c; }
    }

    // One folder and the names of its files, packed after each other. Files only remember where their name begins
    public sealed class Folder
    {
        public readonly string Path; internal byte[] Names; internal int Used, Order; Dictionary<int, string> why; public Folder(string path) { Path = path; }
        void Room(int more) { if (Names == null) Names = new byte[Math.Max(more, 64)]; else if (Used + more > Names.Length) Array.Resize(ref Names, (int)Math.Min(0x7FFFFFC7L, Math.Max((long)Used + more, 2L * Names.Length))); }   // the old array stays valid for those who read it
        internal int Add(string n) { lock (this) { Room(Pack.Size(n)); int at = Used; Used = Pack.Put(Names, at, n); return at; } }
        internal int AddRaw(byte[] u, int from, int chars) { lock (this) { Room(4 + 2 * chars); int at = Used; Used = Pack.PutRaw(Names, at, u, from, chars); return at; } }
        internal int AddMany(byte[] b, int from, int n) { lock (this) { if (Names == null) Names = new byte[n]; else Room(n); int at = Used; Buffer.BlockCopy(b, from, Names, at, n); Used += n; return at; } }
        internal void Trim() { lock (this) if (Names != null && Names.Length - Used > 16 + Used / 8) Array.Resize(ref Names, Used); }
        // Few files have something wrong with them, so the reason is kept here and not in every file
        internal string Why(int at) { lock (this) { string s; return why != null && why.TryGetValue(at, out s) ? s : null; } }
        internal void Why(int at, string s) { lock (this) { if (why == null) why = new Dictionary<int, string>(); if (s == null) why.Remove(at); else why[at] = s; } }
    }

    // Images, sent images and errors of one clinic name. Always up to date, see Rec.Tell
    public sealed class Sum { public string Name = ""; public int Images, Sent, Errors, Waits; }   // Waits: images that are not sent before the user has chosen: the same ID as another one, or not complete

    // Values that many files share. Kept once in memory however many images there are.
    public sealed class Meta
    {
        public int Id = -1; public int Files; internal Sum Sum; object own; string[] common;   // own: packed text of one study or series. common: the same array for all with the same values
        public static readonly uint[] T = { 0x00020010, 0x00080005, 0x00080016, 0x00080020, 0x00080050, 0x00080060, 0x00080070, 0x00080080, 0x00081010, 0x00081030, 0x0008103E, 0x00100010, 0x00100020, 0x00100030, 0x00100040, 0x00102201, 0x00102297, 0x0020000D, 0x0020000E };
        static readonly sbyte[] slot = { 0, 1, 2, -4, -5, 3, 4, 5, 6, 7, 8, -2, -3, -6, 9, 10, -7, -1, -8 }; internal const int Commons = 11, Owns = 8;   // 0 and up: place in common. Below: place in own, -1 = first
        string At(int i)
        {
            string[] raw = own as string[]; if (raw != null) return raw[i] ?? ""; if (own == null) return ""; int s = slot[i]; if (s >= 0) return common[s]; byte[] b = (byte[])own; int p = 0; while (++s < 0) p = Pack.Next(b, p); return Pack.Get(b, p);
        }
        // All values in the order of T
        public string[] V { get { string[] raw = own as string[]; if (raw != null) return raw; raw = new string[T.Length]; for (int i = 0; i < raw.Length; i++) raw[i] = At(i); return raw; } set { own = value; common = null; } }
        internal bool Loose { get { return own is string[]; } }
        internal byte[] Own { get { return (byte[])own; } } internal string[] Common { get { return common; } }
        internal static Meta Of(byte[] own, string[] common) { Meta m = new Meta(); m.own = own; m.common = common; return m; }
        // Packs the values
        internal void Tight(Alike a)
        {
            string[] raw = own as string[]; if (raw == null) return; string[] c = new string[Commons], o = new string[Owns]; for (int i = 0; i < raw.Length; i++) { int s = slot[i]; if (s >= 0) c[s] = raw[i] ?? ""; else o[-1 - s] = raw[i] ?? ""; }
            int n = 0; foreach (string x in o) n += Pack.Size(x); byte[] b = new byte[n]; n = 0; foreach (string x in o) n = Pack.Put(b, n, x); common = a.Of(c); own = b;
        }
        [ThreadStatic] static Meta lastM; [ThreadStatic] static string lastStudy;   // images of one study follow each other
        public string Study { get { if (Loose) return At(17); if (lastM != this) { lastStudy = At(17); lastM = this; } return lastStudy; } }
        internal Key StudyKey { get { return KeyOf(17, 17); } } internal Key PatientKey { get { return KeyOf(12, 11); } }
        Key KeyOf(int i, int j) { Key k = Key.New(); if (Loose) { k.Add(At(i)); if (i != j) k.Add(At(j)); return k; } byte[] b = (byte[])own; foreach (int x in i == j ? new int[] { i } : new int[] { i, j }) { int s = slot[x], p = 0; while (++s < 0) p = Pack.Next(b, p); k.Add(b, p, Pack.Next(b, p) - p); } return k; }
        public string Ts { get { return At(0); } } public string Sop { get { return At(2); } } public string Date { get { return At(3); } } public string Accession { get { return At(4); } } public string Modality { get { return At(5); } }
        public string Institution { get { return At(7); } } internal string place; /* the name of the clinic as the pages know it: Institution, or one device of it when the user has split the name. See Splits */ public string Place { get { return place ?? Named; } } internal string Named { get { string s = At(7); return s.IndexOf(Splits.Sep) < 0 ? s : s.Replace(Splits.Sep, ' '); } }   /* Named: the name in the file without the sign that parts of a name use */ public string Station { get { return At(8); } } public string Description { get { return At(9); } } public string Patient { get { return At(11); } } public string PatientId { get { return At(12); } } public string Series { get { return At(18); } }
        public string Get(uint tag) { int i = Array.IndexOf(T, tag); return i < 0 ? null : At(i); }
    }
    // Makes equal values the same object
    sealed class Alike
    {
        readonly ConcurrentDictionary<Key, string[]> sets = new ConcurrentDictionary<Key, string[]>(); readonly ConcurrentDictionary<string, string> texts = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        public string[] Of(string[] v) { Key k = Key.New(); foreach (string s in v) k.Add(s); string[] o; if (sets.TryGetValue(k, out o)) return o; for (int i = 0; i < v.Length; i++) v[i] = texts.GetOrAdd(v[i], v[i]); return sets.GetOrAdd(k, v); }
    }

    // One file. There can be many millions of these, so they are as small as possible: 72 bytes and the name
    public sealed class Rec
    {
        internal Folder D; public Meta M; public Key Sop; public long Size, Time; internal int At; int bits;   // At: where the name is + 1. bits: 0-7 F, 8-11 Kind, then the marks below
        internal const int HasWhy = 1 << 12, Counted = 1 << 13, Seen = 1 << 14, Whole = 1 << 15, Waits = 1 << 16, Checks = 7 << 17, Needs = 1 << 20, Keeps = 1 << 21, Same = 1 << 22, Twins = 1 << 25, Chosen = 1 << 26, Skips = 1 << 27, Copied = 1 << 28, Mended = 1 << 29, Altered = 1 << 30, Late = 1 << 31, Flawed = 1 << 5, Past = 1 << 6;   // Twins: other files have its ID and other content. Chosen: the user has chosen it. Skips: the user has chosen that it is not used. Copied: a copy of it has a new ID and is used instead. Mended: this file was made by a repair. Altered: its tags or image are not the same as in the original. Flawed: something in the tags can be repaired. Late: made from a damaged file, so an image with the same ID that was whole from the beginning goes before it. Past: read by version 0.9.0, which did not look for tags that can be repaired, so the next scan reads it again. Checks: used by Report. Same: has been compared with the other files that have its ID
        [ThreadStatic] static Folder last;
        public string Dir { get { return D == null ? "" : D.Path; } set { string n = Name; if (last == null || last.Path != value) last = new Folder(value ?? ""); D = last; At = n.Length > 0 ? D.Add(n) + 1 : 0; } }
        public string Name { get { return At == 0 ? "" : Pack.Get(D.Names, At - 1); } set { if (D == null) D = new Folder(""); At = D.Add(value ?? "") + 1; } }
        public string Why { get { return (Volatile.Read(ref bits) & HasWhy) == 0 ? null : D.Why(At); } set { if (value == null && (bits & HasWhy) == 0) return; if (D == null) D = new Folder(""); D.Why(At, value); Change(HasWhy, value == null ? 0 : HasWhy); } }
        public Kind Kind { get { return (Kind)(Volatile.Read(ref bits) >> 8 & 15); } set { Change(15 << 8, (int)value << 8); } }
        public byte F { get { return (byte)Volatile.Read(ref bits); } set { Change(255, value); } }
        public void Set(byte f, bool on) { Change(f, on ? f : 0); }
        internal int Bits { get { return Volatile.Read(ref bits); } } internal bool Is(int bit) { return (Volatile.Read(ref bits) & bit) != 0; }
        internal void Change(int mask, int to)
        {
            while (true) { int o = Volatile.Read(ref bits), n = (o & ~mask) | to; if (n == o) return; if (Interlocked.CompareExchange(ref bits, n, o) == o) { if (((o | n) & Counted) != 0) Tell(o, n); return; } }
        }
        // 1 = an image, 2 = sent, 4 = error
        internal static int Part(int b) { return (b & Counted) == 0 || (b & (15 << 8 | 2)) != 0 ? 0 : 1 | (b & 8) >> 2 | (b & 16) >> 2; }
        // Keeps the numbers of the clinic right
        void Tell(int o, int n) { o = Part(o); n = Part(n); if (o == n || M == null || M.Sum == null) return; Sum s = M.Sum; if (((o ^ n) & 1) != 0) Interlocked.Add(ref s.Images, (n & 1) - (o & 1)); if (((o ^ n) & 2) != 0) Interlocked.Add(ref s.Sent, (n & 2) - (o & 2) >> 1); if (((o ^ n) & 4) != 0) Interlocked.Add(ref s.Errors, (n & 4) - (o & 4) >> 2); }
        public string Path { get { return Win.Join(Dir, Name); } } public string ShownName { get { return Name; } } public long ShownSize { get { return Size; } } public string ShownWhy { get { return Why; } } public override string ToString() { return Path; }
        public bool NoMeta { get { return Is(1); } } public bool Dup { get { return Is(2); } } public bool Changed { get { return Is(4); } } public bool Sent { get { return Is(8); } } public bool Error { get { return Is(16); } }
        // Need: a correction is needed but not done, so it must not be sent. Kept: the PACS already had an image with this ID and kept that one
        public bool Need { get { return Is(Needs); } } public bool Kept { get { return Is(Keeps); } } public bool HasTwins { get { return Is(Twins); } } public bool Decided { get { return Is(Chosen | Skips); } } public bool HasCopy { get { return Is(Copied); } } internal bool Image { get { Kind k = Kind; return k == Kind.Ok || k == Kind.Clash; } }
        // The whole file has been read, not only the beginning
        public bool FullyRead { get { return Is(Whole); } }
        public bool Ok { get { return Kind == Kind.Ok; } } public bool Mend { get { return Is(Mended); } } public bool Flaw { get { return Is(Flawed); } }
        public bool NoExt { get { return Kind == Kind.Ok && At > 0 && !Pack.Ends(D.Names, At - 1, ".dcm") && !Pack.Ends(D.Names, At - 1, ".dicom"); } }
        public string What { get { switch (Kind) { case Kind.NotDicom: return "Not DICOM"; case Kind.CutOff: return "Cut off"; case Kind.Damaged: return "Damaged"; case Kind.NoAccess: return "Cannot be read"; case Kind.Empty: return "Empty"; case Kind.Zip: return "Archive"; case Kind.Clash: return "Same ID, other content"; case Kind.Repaired: return "Repaired"; case Kind.Held: return "Not complete"; } return NoMeta ? "Header missing" : "Ready"; } }
        internal static int ByName(Rec a, Rec b) { return Pack.Compare(a.D.Names, a.At - 1, b.D.Names, b.At - 1); }
    }
    sealed class NameOrder : IComparer<Rec> { public int Compare(Rec a, Rec b) { return Rec.ByName(a, b); } }

    // Builds blocks for the files of the program. A block has a sign, its length and a check number, so one that was cut off by a power failure is noticed
    sealed class Pen
    {
        public byte[] B = new byte[1 << 16]; public int N = 16; const uint Sign = 0x31424D44;
        public void Room(int n) { if (N + n > B.Length) Array.Resize(ref B, (int)Math.Min(0x7FFFFFC7L, Math.Max((long)N + n, 2L * B.Length))); }
        public void Byte(int v) { Room(1); B[N++] = (byte)v; }
        public void Var(ulong v) { Room(10); while (v > 127) { B[N++] = (byte)(v | 128); v >>= 7; } B[N++] = (byte)v; }
        public void Long(ulong v) { Room(8); Put(B, N, v); N += 8; }
        public void Str(string s) { Room(Pack.Size(s)); N = Pack.Put(B, N, s); }
        public void Raw(byte[] b, int at, int n) { Room(n); Buffer.BlockCopy(b, at, B, N, n); N += n; }
        public void Key(Key k) { Room(16); Put(B, N, k.A); Put(B, N + 8, k.B); N += 16; }
        static void Put(byte[] b, int p, ulong v) { uint x = (uint)v, y = (uint)(v >> 32); b[p] = (byte)x; b[p + 1] = (byte)(x >> 8); b[p + 2] = (byte)(x >> 16); b[p + 3] = (byte)(x >> 24); b[p + 4] = (byte)y; b[p + 5] = (byte)(y >> 8); b[p + 6] = (byte)(y >> 16); b[p + 7] = (byte)(y >> 24); }
        public static ulong Get(byte[] b, ref int p) { ulong v = BitConverter.ToUInt64(b, p); p += 8; return v; }
        public static Key GetKey(byte[] b, ref int p) { Key k; k.A = Get(b, ref p); k.B = Get(b, ref p); return k; }
        public static ulong GetVar(byte[] b, ref int p) { ulong v = 0; for (int s = 0; ; s += 7) { byte x = b[p++]; v |= (ulong)(x & 127) << s; if (x < 128) return v; if (s > 63) throw new InvalidDataException(); } }
        static ulong Check(byte[] b, int p, int n)
        {
            ulong x = (ulong)n * 0x9E3779B97F4A7C15UL ^ 0xA5A5A5A5UL; int e = p + n; for (; p + 8 <= e; p += 8) { x = (x ^ BitConverter.ToUInt64(b, p)) * 0xD6E8FEB86659FD93UL; x ^= x >> 32; } for (; p < e; p++) x = (x ^ b[p]) * 1099511628211UL; return x ^ (x >> 29);
        }
        public bool Empty { get { return N == 16; } }
        // Makes what was written a block, from B[0] to N
        public void Close() { int n = N - 16; Put(B, 0, (ulong)(uint)n << 32 | Sign); Put(B, 8, Check(B, 16, n)); }
        public void Clear() { N = 16; if (B.Length > 16 << 20) B = new byte[1 << 16]; }
        static int Fill(Stream s, byte[] b, int at, int n) { int all = 0, k; while (all < n && (k = s.Read(b, at + all, n - all)) > 0) all += k; return all; }
        // The next block, without the 16 bytes before it. False = the end, or a block that is not whole
        public static bool Next(Stream s, ref byte[] b, out int n)
        {
            n = 0; if (b == null) b = new byte[1 << 16]; if (Fill(s, b, 0, 16) < 16) return false; int p = 0; ulong a = Get(b, ref p), c = Get(b, ref p); if ((uint)a != Sign) return false; long l = (long)(a >> 32); if (l > s.Length - s.Position || l > 0x7FFFFFC7L) return false;
            n = (int)l; if (b.Length < n) b = new byte[Math.Min(0x7FFFFFC7L, l + (l >> 2))]; return Fill(s, b, 0, n) == n && Check(b, 0, n) == c;
        }
        // Looks for the next whole block after a damaged place. Rare, so it may be slow
        public static bool Find(Stream s, long from) { byte[] b = new byte[1 << 16], x = null; while (true) { s.Position = from; int n = Fill(s, b, 0, b.Length); if (n < 16) return false; for (int i = 0; i + 4 <= n; i++) if (b[i] == 0x44 && b[i + 1] == 0x4D && b[i + 2] == 0x42 && b[i + 3] == 0x31) { s.Position = from + i; int k; if (Next(s, ref x, out k)) { s.Position = from + i; return true; } } from += n - 3; } }
    }

    // Writes files in the form of the catalogue. Everything is described before it is used, so a file that was cut off can be read up to that point
    sealed class Book : IDisposable
    {
        public const int Version = 6, Before = 5; readonly FileStream f; readonly Pen p = new Pen(); readonly Dictionary<string[], int> sets; int metas; public long Good;   // a string[] is only equal to itself
        public Book(string file) { sets = new Dictionary<string[], int>(); f = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.Read, 4096); f.Write(BitConverter.GetBytes(Version), 0, 4); Good = 4; }
        // Goes on writing after what r has read
        public Book(string file, Reader r) { sets = r.Sets(); metas = r.Metas.Count; f = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.Read, 4096); f.SetLength(r.Good); f.Position = Good = r.Good; }
        public void Head(string root, DateTime at, bool full) { p.Byte(1); p.Str(root); p.Long((ulong)at.ToBinary()); p.Byte(full ? 1 : 0); }
        public void Expect(int files) { p.Byte(6); p.Var((ulong)files); }
        void Define(Meta m)
        {
            int c; if (!sets.TryGetValue(m.Common, out c)) { sets[m.Common] = c = sets.Count; p.Byte(2); foreach (string s in m.Common) p.Str(s); } m.Id = metas++; p.Byte(3); p.Var((ulong)c); p.Var((ulong)m.Own.Length); p.Raw(m.Own, 0, m.Own.Length);
        }
        public void Add(List<Rec> l)
        {
            for (int i = 0; i < l.Count; )
            {
                Folder d = l[i].D; int j = i, size = 0; for (; j < l.Count && j - i < 4096 && l[j].D == d; j++) { Rec r = l[j]; if (r.M != null && r.M.Id < 0) Define(r.M); size += Pack.Next(d.Names, r.At - 1) - r.At + 1; }
                p.Byte(4); p.Str(d.Path); p.Var((ulong)(j - i)); p.Var((ulong)size); p.Room(size); for (int k = i; k < j; k++) { int at = l[k].At - 1; p.Raw(d.Names, at, Pack.Next(d.Names, at) - at); }
                int was = -1; for (; i < j; i++)
                {
                    Rec r = l[i]; string why = r.Why; int m = r.M == null ? -1 : r.M.Id; p.Byte((int)r.Kind | (r.NoMeta ? 16 : 0) | (r.FullyRead ? 32 : 0) | (why != null ? 64 : 0) | (m != was ? 128 : 0)); p.Byte((r.Dup ? 1 : 0) | (r.Is(Rec.Same) ? 2 : 0) | (r.Is(Rec.Mended) ? 4 : 0) | (r.Is(Rec.Altered) ? 8 : 0) | (r.Is(Rec.Flawed) ? 16 : 0) | (r.Is(Rec.Late) ? 32 : 0) | (r.Is(Rec.Past) ? 64 : 0)); if (m != was) { p.Var((ulong)(m + 1)); was = m; } p.Var((ulong)r.Size); p.Long((ulong)r.Time); p.Key(r.Sop); if (why != null) p.Str(why);
                }
                if (p.N > 1 << 20) Emit();
            }
        }
        public void End(int files) { p.Byte(5); p.Var((ulong)files); }
        void Emit() { if (p.Empty) return; p.Close(); f.Write(p.B, 0, p.N); Good += p.N; p.Clear(); }
        public void Flush(bool disk) { Emit(); f.Flush(disk); }
        public void Dispose() { f.Dispose(); }
    }
    sealed class Reader
    {
        public string Root = ""; public DateTime At; public bool Full, Ended, Past; public long Good; long size; public readonly List<Rec> Files = new List<Rec>(); public readonly List<Meta> Metas = new List<Meta>(); readonly List<string[]> sets = new List<string[]>(); readonly Dictionary<string, string> same = new Dictionary<string, string>(StringComparer.Ordinal); Folder last; readonly Dictionary<string, Folder> folders;
        public Reader(bool mixed) { if (mixed) folders = new Dictionary<string, Folder>(StringComparer.Ordinal); }   // mixed: the files of one folder may be in several places
        public Dictionary<string[], int> Sets() { Dictionary<string[], int> d = new Dictionary<string[], int>(); for (int i = 0; i < sets.Count; i++) d[sets[i]] = i; return d; }
        // Reads as far as the file is whole
        public void Read(string file)
        {
            using (FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.SequentialScan))
            {
                byte[] b = new byte[2 << 20]; size = s.Length; if (s.Read(b, 0, 4) < 4 || BitConverter.ToInt32(b, 0) != Book.Version && BitConverter.ToInt32(b, 0) != Book.Before) return; Past = BitConverter.ToInt32(b, 0) == Book.Before; Good = 4; int n; while (!Ended && Pen.Next(s, ref b, out n)) { int files = Files.Count; try { Parse(b, n); } catch (Exception) { Ended = false; Files.RemoveRange(files, Files.Count - files); Good = 0; return; } Good = s.Position; }
            }
        }
        void Parse(byte[] b, int e)
        {
            int p = 0; while (p < e) switch (b[p++])
            {
                case 1: Root = Str(b, ref p); At = DateTime.FromBinary((long)Pen.Get(b, ref p)); Full = b[p++] != 0; break;
                case 2: { string[] v = new string[Meta.Commons]; for (int i = 0; i < v.Length; i++) { string x = Str(b, ref p), o; if (same.TryGetValue(x, out o)) x = o; else same[x] = x; v[i] = x; } sets.Add(v); break; }
                case 3: { string[] c = sets[(int)Pen.GetVar(b, ref p)]; byte[] own = new byte[(int)Pen.GetVar(b, ref p)]; Buffer.BlockCopy(b, p, own, 0, own.Length); p += own.Length; Meta m = Meta.Of(own, c); m.Id = Metas.Count; Metas.Add(m); break; }
                case 4:
                {
                    string path = Str(b, ref p); if (last == null || last.Path != path) { if (folders == null || !folders.TryGetValue(path, out last)) { last = new Folder(path); if (folders != null) folders[path] = last; } } int n = (int)Pen.GetVar(b, ref p), size = (int)Pen.GetVar(b, ref p), at = last.AddMany(b, p, size); p += size; Meta m = null;
                    for (int i = 0; i < n; i++)
                    {
                        int f = b[p++], g = b[p++]; if ((f & 128) != 0) { int k = (int)Pen.GetVar(b, ref p) - 1; m = k < 0 ? null : Metas[k]; } Rec r = new Rec(); r.D = last; r.At = at + 1; at = Pack.Next(last.Names, at); r.M = m; r.Size = (long)Pen.GetVar(b, ref p); r.Time = (long)Pen.Get(b, ref p); r.Sop = Pen.GetKey(b, ref p);
                        r.Change(0xFFFFF | Rec.Same | Rec.Mended | Rec.Altered | Rec.Flawed | Rec.Late, (f & 15) << 8 | (f & 16) >> 4 | ((f & 32) != 0 ? Rec.Whole : 0) | ((g & 1) != 0 ? 2 : 0) | ((g & 2) != 0 ? Rec.Same : 0) | ((g & 4) != 0 ? Rec.Mended : 0) | ((g & 8) != 0 ? Rec.Altered : 0) | ((g & 16) != 0 ? Rec.Flawed : 0) | ((g & 32) != 0 ? Rec.Late : 0) | ((g & 64) != 0 || Past && (f & 15) == (int)Kind.Ok ? Rec.Past : 0)); if ((f & 64) != 0) r.Why = Str(b, ref p); if (r.Image && m == null) throw new InvalidDataException(); Files.Add(r);
                    }
                    break;
                }
                case 5: Ended = (int)Pen.GetVar(b, ref p) == Files.Count; if (!Ended) throw new InvalidDataException(); break;
                case 6: { long n = (long)Pen.GetVar(b, ref p); if (n > 0 && n < size / 20) Files.Capacity = (int)n; break; }   // a list that does not have to grow
                default: throw new InvalidDataException();
            }
        }
        static string Str(byte[] b, ref int p) { string s = Pack.Get(b, p); p = Pack.Next(b, p); return s; }
    }

    // Everything known about one DICOM folder. Saved to disk, so a new scan only reads files that are new or changed.
    public sealed class Catalog
    {
        public string Root = "", Home = ""; public List<Rec> Files = new List<Rec>(); public List<Meta> Metas = new List<Meta>(); public DateTime Scanned; public bool Full;
        public int Images, Studies, Patients, Broken, Zips, Others, NoExt, NoMeta, Dups, Clashes, Undecided, Repaired, Held, Flaws, Past; public long Size; volatile Sum[] sums; internal Choices Picks; public string PicksProblem { get { return Picks == null ? "" : Picks.Problem; } }
        internal const string Name = "catalog.bin", PartName = "scan.part";
        public void Save()
        {
            string t = Win.Join(Home, "catalog.tmp"); foreach (Rec r in Files) if (r.M != null) r.M.Id = -1; Alike a = new Alike(); foreach (Meta m in Metas) m.Tight(a);
            try { using (Book w = new Book(t)) { w.Head(Root, Scanned, Full); w.Expect(Files.Count); w.Add(Files); w.End(Files.Count); w.Flush(true); } Win.Move(t, Win.Join(Home, Name), true); } catch (Exception) { Win.Delete(t); throw; } Waits.Save(this);
        }
        // Which DICOM folder something was saved for. "" = not known
        internal static string RootOf(string home) { try { using (FileStream f = new FileStream(Win.Join(home, Name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { byte[] b = null; int n; f.Position = 4; if (Pen.Next(f, ref b, out n) && b[0] == 1) return Pack.Get(b, 1); } } catch (Exception) { } return ""; }
        public static Catalog Load(string home)
        {
            string p = Win.Join(home, Name); if (!File.Exists(p)) return null; Catalog c = new Catalog(); c.Home = home;
            try
            {
                int v; using (BinaryReader b = new BinaryReader(new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read))) v = b.ReadInt32(); if (v != Book.Version && v != Book.Before) return null;   // from an older version, which called some damaged images good: the folder is scanned again
                {
                    Reader r = new Reader(false); r.Read(p); if (!r.Ended) { string part = Win.Join(home, PartName); if (r.Files.Count > 0 && !File.Exists(part)) Win.Move(p, part, false); return null; }   // damaged: the next scan uses the part that is whole
                    c.Root = r.Root; c.Scanned = r.At; c.Full = r.Full; c.Files = r.Files; c.Metas = r.Metas;
                }
            }
            catch (Exception) { return null; }   // damaged catalog: the folder is simply scanned again
            c.Count(); return c;
        }
        // Counts everything and starts the numbers per clinic from the beginning
        public void Count() { Count(null, null); }
        // Of the files with the same ID one is sent. Those with the same content are duplicates, the others are Kind.Clash. ask: gets the pairs whose content must be compared first
        internal void Count(State st, List<Rec[]> ask)
        {
            if (Picks == null) Picks = Choices.Load(Home); Dictionary<Rec, Role> roles = Picks.Roles(this, st); List<Rec> open = null; Alike a = null; Dictionary<string, Sum> by = new Dictionary<string, Sum>(StringComparer.Ordinal); bool late = false; foreach (Rec r in Files) if (r.Is(Rec.Counted | Rec.Twins | Rec.Chosen | Rec.Skips | Rec.Copied)) r.Change(Rec.Counted | Rec.Twins | Rec.Chosen | Rec.Skips | Rec.Copied, 0);
            foreach (Meta m in Metas) { if (m.Loose) { if (a == null) a = new Alike(); m.Tight(a); } m.Files = 0; Sum s; string n = m.Place; if (!by.TryGetValue(n, out s)) { by[n] = s = new Sum(); s.Name = n; } m.Sum = s; }
            int images = 0, broken = 0, zips = 0, others = 0, noExt = 0, noMeta = 0, dups = 0, clash = 0, wait = 0, mended = 0, held = 0, flaws = 0, past = 0; long size = 0; int bits = 10; while (1L << bits < 2L * Files.Count && bits < 30) bits++; int[] seen = new int[1 << bits]; int mask = seen.Length - 1;   // which file has an ID: far smaller than a HashSet
            for (int pass = 0; pass < (late ? 2 : 1); pass++)   // those that were not the first of their ID the last time come after the others
                for (int i = 0; i < Files.Count; i++)
                {
                    Rec r = Files[i]; Role role; if (roles != null && pass == 0 && r.Image && roles.TryGetValue(r, out role)) { role.Give(r); continue; } if (pass == 0) { if (!r.Image) { r.Change(2, 0); continue; } if (r.Dup || r.Kind == Kind.Clash || r.Is(Rec.Late)) { late = true; continue; } } else if (!r.Image || r.Is(Rec.Counted)) continue;
                    int w = -1; if (r.Sop.A != 0) { int h = (int)((r.Sop.A ^ r.Sop.B) * 0x9E3779B97F4A7C15UL >> 64 - bits); while (seen[h] != 0) { if (Files[seen[h] - 1].Sop.Equals(r.Sop)) { w = h; break; } h = h + 1 & mask; } if (w < 0) seen[h] = i + 1; }
                    if (w < 0 && pass > 0 && r.Kind == Kind.Clash && r.Why == SameWhy.NoneWhy) { r.Change(2 | Rec.Counted | Rec.Skips, Rec.Counted | Rec.Skips); continue; } if (w < 0) { if (pass > 0) First(r); r.Change(2 | Rec.Counted, Rec.Counted); continue; }
                    Rec o = Files[seen[w] - 1]; bool near = r.Size == o.Size && SameNames(r.M, o.M), other = !near || r.Kind == Kind.Clash;
                    if (st != null && st.SentAs(r) && !st.SentAs(o)) { seen[w] = i + 1; First(r); r.Change(2 | Rec.Counted, Rec.Counted); Rec x = o; o = r; r = x; }   // the one that was sent stays the one that counts
                    if (near && !(r.Is(Rec.Same) && o.Is(Rec.Same)) && ask != null) ask.Add(new Rec[] { r, o });
                    if (other) { if (!o.Is(Rec.Twins)) { o.Change(Rec.Twins, Rec.Twins); if (st != null) { if (open == null) open = new List<Rec>(); open.Add(o); } } r.Change(15 << 8 | 2 | Rec.Counted, (int)Kind.Clash << 8 | Rec.Counted); r.Why = (near && !r.Is(Rec.Same) ? "Another image has the same ID, and the two could not be compared: " : "Another image has the same ID, but not the same content: ") + o.Path; } else r.Change(2 | Rec.Counted, 2 | Rec.Counted);
                }
            // Another content has been sent with this ID, and the user has not chosen: nothing more is sent
            if (open != null) foreach (Rec o in open) if (o.Ok && st.SentOther(o)) { o.Change(15 << 8 | 2, (int)Kind.Clash << 8); o.Why = SameWhy.OtherWhy; }
            seen = null; foreach (Rec r in Files)
            {
                Kind k = r.Kind; if (k != Kind.Ok) { if (r.M != null && r.M.Sum != null && (k == Kind.Held || SameWhy.Waits(r))) r.M.Sum.Waits++; if (k == Kind.Zip) zips++; else if (k == Kind.NotDicom) others++; else if (k == Kind.Clash) { clash++; if (SameWhy.Waits(r)) wait++; } else if (k == Kind.Repaired) mended++; else if (k == Kind.Held) held++; else broken++; continue; }
                size += r.Size; r.M.Files++; if (r.Dup) dups++; else images++; if (r.NoExt) noExt++; if (r.NoMeta) noMeta++; if (r.Flaw && !r.Dup) flaws++; if (r.Is(Rec.Past)) past++;
            }
            HashSet<Key> ss = new HashSet<Key>(), pa = new HashSet<Key>(); foreach (Meta m in Metas) if (m.Files > 0) { ss.Add(m.StudyKey); pa.Add(m.PatientKey); }
            Images = images; Broken = broken; Zips = zips; Others = others; NoExt = noExt; NoMeta = noMeta; Dups = dups; Clashes = clash; Undecided = wait; Repaired = mended; Held = held; Flaws = flaws; Past = past; Size = size; Studies = ss.Count; Patients = pa.Count; sums = by.Values.ToArray();
        }
        static void First(Rec r) { if (r.Kind == Kind.Clash) { r.Why = null; r.Kind = Kind.Ok; } r.Change(Rec.Same, 0); }
        static bool SameNames(Meta a, Meta b) { return a == b || (a.PatientId == b.PatientId && a.Patient == b.Patient && a.Study == b.Study && a.Series == b.Series); }
        // Folder by folder, then by name. Folders are compared once and not once per file
        internal static void Sort(List<Rec> l)
        {
            foreach (Rec r in l) r.D.Order = 0; List<Folder> d = new List<Folder>(); foreach (Rec r in l) if (r.D.Order == 0) { d.Add(r.D); r.D.Order = 1; } d.Sort(delegate(Folder x, Folder y) { return string.CompareOrdinal(x.Path, y.Path); });
            int n = 0; for (int i = 0; i < d.Count; i++) { if (i == 0 || d[i].Path != d[i - 1].Path) n++; d[i].Order = n; } int[] at = new int[n + 2]; foreach (Rec r in l) at[r.D.Order + 1]++; for (int i = 1; i < at.Length; i++) at[i] += at[i - 1];
            Rec[] o = new Rec[l.Count]; int[] to = (int[])at.Clone(); foreach (Rec r in l) o[to[r.D.Order]++] = r; NameOrder by = new NameOrder();
            for (int i = 1; i <= n; i++) { int a = at[i], e = at[i + 1]; for (int k = a + 1; k < e; k++) if (Rec.ByName(o[k - 1], o[k]) > 0) { Array.Sort(o, a, e - a, by); break; } } for (int i = 0; i < o.Length; i++) l[i] = o[i];
        }
        // The same catalogue without some files and with some more. The numbers are counted again, and it is saved
        internal Catalog With(HashSet<Rec> gone, List<Rec> more, State st)
        {
            Catalog c = new Catalog(); c.Root = Root; c.Home = Home; c.Scanned = Scanned; c.Full = Full; c.Metas = Metas; c.Picks = Picks; List<Rec> l = gone == null || gone.Count == 0 ? new List<Rec>(Files) : Files.FindAll(delegate(Rec r) { return !gone.Contains(r); }); if (more != null && more.Count > 0) { l.AddRange(more); Sort(l); } c.Files = l;
            c.Count(st, null); if (st != null) st.Apply(c); c.Save(); return c;
        }
        // Names of clinics as they are written in the files, the most common first
        public List<KeyValuePair<string, int>> Names() { Dictionary<string, int> d = new Dictionary<string, int>(StringComparer.Ordinal); foreach (Meta m in Metas) if (m.Files > 0) { int n; d.TryGetValue(m.Place, out n); d[m.Place] = n + m.Files; } return d.OrderByDescending(delegate(KeyValuePair<string, int> x) { return x.Value; }).ToList(); }
        public Dictionary<string, int> By(uint tag) { Dictionary<string, int> d = new Dictionary<string, int>(StringComparer.Ordinal); foreach (Meta m in Metas) if (m.Files > 0) { string v = m.Get(tag) ?? ""; int n; d.TryGetValue(v, out n); d[v] = n + m.Files; } return d; }
        public List<Rec> Where(string what)
        {
            switch (what)
            {
                case "broken": return Files.FindAll(delegate(Rec r) { Kind k = r.Kind; return k == Kind.CutOff || k == Kind.Damaged || k == Kind.NoAccess || k == Kind.Empty; });
                case "zip": return Files.FindAll(delegate(Rec r) { return r.Kind == Kind.Zip; }); case "other": return Files.FindAll(delegate(Rec r) { return r.Kind == Kind.NotDicom; });
                case "ext": return Files.FindAll(delegate(Rec r) { return r.NoExt; }); case "meta": return Files.FindAll(delegate(Rec r) { return r.Ok && r.NoMeta; }); case "dup": return Files.FindAll(delegate(Rec r) { return r.Dup; });
                // clash: those that sorting and converting take along. Not those that the user has chosen away, or that have a copy with a new ID. twin: all of them
                case "clash": return Files.FindAll(delegate(Rec r) { return r.Kind == Kind.Clash && !r.Is(Rec.Skips); }); case "twin": return Files.FindAll(delegate(Rec r) { return r.Kind == Kind.Clash; });
                case "repair": return Files.FindAll(LookJob.Wanted); case "repaired": return Files.FindAll(delegate(Rec r) { return r.Kind == Kind.Repaired; }); case "held": return Files.FindAll(delegate(Rec r) { return r.Kind == Kind.Held; });
                case "error": return Files.FindAll(delegate(Rec r) { return r.Error; });
            }
            List<Rec> l = new List<Rec>(Images + Dups); foreach (Rec r in Files) if (r.Ok) l.Add(r); return l;
        }
        // Images from the clinic names that are chosen. Returns at once: the work is done by the one who goes through them
        public IEnumerable<Rec> For(ICollection<string> names) { return Chosen(Files, new HashSet<string>(names, StringComparer.Ordinal)); }
        static IEnumerable<Rec> Chosen(List<Rec> files, HashSet<string> names) { Meta last = null; bool yes = false; for (int i = 0; i < files.Count; i++) { Rec r = files[i]; if (!r.Ok || r.Dup) continue; if (r.M != last) { last = r.M; yes = names.Contains(last.Place); } if (yes) yield return r; } }
        // Clinic name -> images, sent, errors. The numbers are always ready, so this may be asked often
        public Dictionary<string, int[]> Progress() { if (sums == null) Count(); Dictionary<string, int[]> d = new Dictionary<string, int[]>(StringComparer.Ordinal); foreach (Sum s in sums) { int n = Volatile.Read(ref s.Images); if (n > 0) d[s.Name] = new int[] { n, Volatile.Read(ref s.Sent), Volatile.Read(ref s.Errors) }; } return d; }
        public Dictionary<string, int> Waiting() { if (sums == null) Count(); Dictionary<string, int> d = new Dictionary<string, int>(StringComparer.Ordinal); foreach (Sum s in sums) if (s.Waits > 0) d[s.Name] = s.Waits; return d; }
        // The numbers per clinic from the beginning, after a name has been split. Nothing may be sent or changed meanwhile
        internal void Resum()
        {
            Dictionary<string, Sum> by = new Dictionary<string, Sum>(StringComparer.Ordinal); foreach (Meta m in Metas) { Sum s; if (!by.TryGetValue(m.Place, out s)) { by[m.Place] = s = new Sum(); s.Name = m.Place; } m.Sum = s; }
            foreach (Rec r in Files) { if (r.M == null) continue; if (r.Kind == Kind.Held || SameWhy.Waits(r)) r.M.Sum.Waits++; int p = Rec.Part(r.Bits); if (p == 0) continue; Sum s = r.M.Sum; s.Images += p & 1; s.Sent += (p & 2) >> 1; s.Errors += (p & 4) >> 2; } sums = by.Values.ToArray();
        }
        public List<string> Pairs() { HashSet<string> p = new HashSet<string>(); foreach (Meta m in Metas) if (m.Files > 0) p.Add(m.Sop + "|" + m.Ts); return p.ToList(); }
        public List<Rec> Search(string q, int max)
        {
            List<Rec> o = new List<Rec>(); HashSet<Meta> hit = new HashSet<Meta>(Metas.Where(delegate(Meta m) { return m.Patient.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || m.PatientId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || m.Institution.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || m.Date.StartsWith(q.Replace("-", "")) || m.Accession.Equals(q, StringComparison.OrdinalIgnoreCase); }));
            HashSet<string> st = new HashSet<string>(); foreach (Rec r in Files) if (r.Ok && hit.Contains(r.M) && st.Add(r.M.Study)) { o.Add(r); if (o.Count >= max) break; } return o;
        }
    }

    public sealed class Scanner : Job
    {
        readonly string root; readonly bool full; readonly Catalog old; public Catalog Result; public long Found, Reused; public int Threads; public bool Listed; public string Extra = ""; Choices picks; public bool ForgetExtra;   // ForgetExtra: go on also when the folder Extra is gone, and forget its images
        public State St;   // if set, what has been sent and changed is marked in Result before the job ends
        public long Resumed;   // files that were read by an earlier scan that never finished
        public static int Place = -1; bool place; readonly List<string> outer = new List<string>();   // read files in the order they lie on the disk: 1 = yes, 0 = no, -1 = only on hard disks
        public static int SaveEvery = 10000;   // milliseconds
        public static Action<Rec, Head> OnId;   // set when SQL Server is used: it wants the text of the ID
        readonly ConcurrentDictionary<Key, Meta> metas = new ConcurrentDictionary<Key, Meta>(); readonly Alike alike = new Alike(); readonly List<Rec> all = new List<Rec>(); readonly List<string> missed = new List<string>(); long warned; readonly string home;
        public Scanner(string root, string home, bool full, Catalog old) { this.root = root.Length > 3 ? root.TrimEnd('\\') : root; this.full = full; this.old = old; this.home = home; if (old != null && string.Equals(old.Root, this.root, StringComparison.OrdinalIgnoreCase)) this.root = old.Root; Title = "Scanning"; Result = new Catalog(); Result.Root = this.root; Result.Home = home; Result.Full = full; }
        // ---- numbers that the window shows while the first scan runs. Counted per batch, so they cost nothing
        long nImages, nBroken, nZips, nOthers, nExt; bool first; readonly HashSet<Key> nStudies = new HashSet<Key>(); readonly HashSet<string> nNames = new HashSet<string>(StringComparer.Ordinal);
        public long[] Live() { lock (nStudies) return new long[] { Interlocked.Read(ref nImages), nStudies.Count, nNames.Count, Interlocked.Read(ref nBroken), Interlocked.Read(ref nZips), Interlocked.Read(ref nExt), Interlocked.Read(ref nOthers) }; }
        void Tally(IList<Rec> l, int n, ref Meta last)
        {
            if (!first) return; int im = 0, br = 0, zi = 0, ot = 0, ex = 0;
            for (int i = 0; i < n; i++) { Rec r = l[i]; Kind k = r.Kind; if (k == Kind.Ok || k == Kind.Clash) { im++; if (r.NoExt) ex++; if (r.M != last && r.M != null) { last = r.M; lock (nStudies) { nStudies.Add(last.StudyKey); nNames.Add(last.Institution); } } } else if (k == Kind.Zip) zi++; else if (k == Kind.NotDicom) ot++; else br++; }
            if (im > 0) Interlocked.Add(ref nImages, im); if (br > 0) Interlocked.Add(ref nBroken, br); if (zi > 0) Interlocked.Add(ref nZips, zi); if (ot > 0) Interlocked.Add(ref nOthers, ot); if (ex > 0) Interlocked.Add(ref nExt, ex);
        }
        void Warn(string s) { if (Interlocked.Increment(ref warned) <= 1000) Log.Enqueue("warn|" + s); }

        // ---- the disk or server is away
        readonly object away = new object();
        bool Alive() { return Win.Look(root) == 0; }
        // After an error: true = try again. When the whole folder is away the job waits here until it is back
        bool Again(int err, ref int tries)
        {
            bool net = Win.Gone(err), none = err == 2 || err == 3; if (Stop || (!net && !none) || tries >= 6) return false; tries++;
            if (Alive()) { if (none) return false; for (int i = 0; i < 4 * tries && !Stop; i++) Thread.Sleep(50); return !Stop; }
            lock (away)
            {
                if (Alive()) return !Stop; string why = "The DICOM folder does not answer. Continues when it is back."; Log.Enqueue("warn|" + why); Wait = why;
                try { while (!Stop && !Alive()) for (int i = 0; i < 20 && !Stop; i++) Thread.Sleep(50); } finally { Wait = ""; } if (!Stop) Log.Enqueue("info|The DICOM folder answers again");
            }
            return !Stop;
        }

        // ---- reading files
        Meta Shared(Head h)
        {
            Key k = Key.New(); k.Add(h.Ts); int at = 0;
            for (int i = 1; i < Meta.T.Length; i++) { uint t = Meta.T[i]; if (!h.Unordered) { while (at < h.Count && h.E[at].Tag < t) at++; } else at = h.Find(t); if (at >= 0 && at < h.Count && h.E[at].Tag == t && h.E[at].Len != 0xFFFFFFFF) k.Add(h.B, h.E[at].Val, (int)h.E[at].Len); else k.Add(h.B, 0, 0); if (at < 0) at = 0; }
            Meta m; if (metas.TryGetValue(k, out m)) return m; m = new Meta(); string[] v = new string[Meta.T.Length]; v[0] = h.Ts; for (int i = 1; i < v.Length; i++) v[i] = h.Str(Meta.T[i]); m.V = v; m.Tight(alike); return metas.GetOrAdd(k, m);
        }
        public static Key SopOf(Head h)
        {
            Key k = new Key(); int i = h.Find(0x00080018); if (i < 0) return k; int n = (int)h.E[i].Len, p = h.E[i].Val; while (n > 0 && (h.B[p + n - 1] == 0 || h.B[p + n - 1] == 32)) n--; if (n == 0) return k; k = Key.New(); k.Add(h.B, p, n); return k;
        }
        // What one reading thread uses again and again
        sealed class Desk { public readonly Head H = new Head(); public byte[] Big; public char[] Path = new char[600]; public Folder Dir; public int N; public char[] Of(Rec r) { if (r.D != Dir) { string s = Win.Lp(Win.Join(r.D.Path, "")); if (Path.Length < s.Length + 260) Path = new char[s.Length + 600]; s.CopyTo(0, Path, 0, s.Length); N = s.Length; Dir = r.D; } int e = Pack.Chars(r.D.Names, r.At - 1, ref Path, N); Path[e] = '\0'; return Path; } }
        // One file outside a scan, for Auto send. bench: what one thread uses again and again
        internal object Bench() { return new Desk(); } internal bool Check(Rec r, object bench) { return ReadOne(r, (Desk)bench); }
        // About the file that was looked at last. Hollow: it says how large the image is, but there is no image at all. Listing: the list of contents from a disc (DICOMDIR)
        internal static bool Hollow(object bench) { Head h = ((Desk)bench).H; return h.PixelPos < 0 && Any(h, 0x00280010) && Any(h, 0x00280011); } static bool Any(Head h, uint tag) { int i = h.Find(tag); return i >= 0 && h.E[i].Len >= 2 && (h.B[h.E[i].Val] | h.B[h.E[i].Val + 1]) != 0; } internal static bool Listing(object bench) { return ((Desk)bench).H.Str(0x00020002) == "1.2.840.10008.1.3.10"; }
        // False: the job was stopped before the answer was certain
        bool ReadOne(Rec r, Desk d)
        {
            for (int tries = 0; ; )
            {
                int code; string why = null; Kind k; Head h = d.H; r.M = null; r.Sop = new Key(); byte f = 0; bool flaw = false;
                using (SafeFileHandle s = Win.OpenRead(d.Of(r), full ? 0x08000000u : 0, out code))
                {
                    if (s.IsInvalid) { k = Kind.NoAccess; why = Win.Text(code); }
                    else
                    {
                        try
                        {
                            k = h.Load(s); if (k != Kind.Ok) why = h.Why;
                            else
                            {
                                r.M = Shared(h); r.Sop = SopOf(h); f = h.HasMeta ? (byte)0 : (byte)1; if (r.Sop.A == 0) { k = Kind.Damaged; why = "The image has no ID (SOP Instance UID)"; } else if (h.PixelPos < 0 && h.Find(0x00080060) < 0) { k = Kind.Damaged; why = "The file has neither image nor modality"; }
                                if (full && k == Kind.Ok) { if (d.Big == null) d.Big = new byte[1 << 20]; if (!FullCheck(ref k, ref why, h, s, d.Big)) return false; }
                                else if (k == Kind.Ok) { k = h.CheckEnd(s); if (k != Kind.Ok) why = h.Why; }
                                if (k == Kind.Ok) { if (Medic.Incomplete(h)) { k = Kind.Held; why = Repairs.PartWhy; } else flaw = Medic.Flawed(h) || Medic.Extra(h, s); }
                            }
                        }
                        catch (DmException e) { k = Kind.NoAccess; why = e.Message; code = e.Code; }
                        catch (OutOfMemoryException) { k = Kind.NoAccess; why = "There is not enough memory to read the file"; }
                        catch (Exception) { k = Kind.Damaged; why = Head.Strange; }
                    }
                }
                if (k == Kind.NoAccess) { if (Again(code, ref tries)) continue; if (Stop) return false; }
                if (k != Kind.Ok && k != Kind.Held) r.M = null; else { Action<Rec, Head> on = OnId; if (on != null) on(r, h); } r.F = f; r.Kind = k; r.Change(Rec.Flawed, flaw ? Rec.Flawed : 0); if (why != null) r.Why = why; if (full && k != Kind.NoAccess) r.Change(Rec.Whole, Rec.Whole); return true;
            }
        }
        // Reads the whole file, so bad sectors and cut off compressed images are found. False = stopped on the way
        bool FullCheck(ref Kind kind, ref string why, Head h, SafeFileHandle f, byte[] big)
        {
            if (h.Deflated) return true; Win.Seek(f, 0); long pos = 0, next = h.PixelLen == 0xFFFFFFFF && h.PixelPos > 0 ? h.PixelPos : -1; bool end = next < 0; byte[] hd = new byte[8]; int have = 0;
            while (true)
            {
                if (Stop) return false; int n = Win.Read(f, big, 0, big.Length); if (n == 0) break; Interlocked.Add(ref Bytes, n);
                while (!end && next < pos + n)
                {
                    int p = (int)(next + have - pos); while (have < 8 && p < n) hd[have++] = big[p++]; if (have < 8) break; have = 0; uint tag = (uint)(hd[0] | hd[1] << 8) << 16 | (uint)(hd[2] | hd[3] << 8), len = (uint)(hd[4] | hd[5] << 8 | hd[6] << 16 | hd[7] << 24);
                    if (tag == 0xFFFEE0DD) end = true; else if (tag == 0xFFFEE000 && next + 8 + len <= h.FileLen) next += 8 + (long)len; else { kind = tag == 0xFFFEE000 ? Kind.CutOff : Kind.Damaged; why = tag == 0xFFFEE000 ? "The image is cut off" : "The image data is damaged"; return true; }
                }
                pos += n;
            }
            if (pos < h.FileLen) { kind = Kind.CutOff; why = "The file is cut off"; } else if (!end) { kind = Kind.CutOff; why = "The end of the image is missing"; } return true;
        }

        // Has the pair the same content? All of it is read: samples would miss a difference between them. This is done once for each pair. 1 = yes, 0 = no, -1 = could not be read, -2 = stopped
        int Equal(Rec a, Rec b, Desk d, byte[] x, byte[] y)
        {
            for (int tries = 0; ; )
            {
                int e1, e2 = 0, code = 0; try
                {
                    using (SafeFileHandle p = Win.OpenRead(d.Of(a), 0, out e1)) using (SafeFileHandle q = Win.OpenRead(d.Of(b), 0, out e2))
                    {
                        if (p.IsInvalid) code = e1; else if (q.IsInvalid) code = e2; else
                        {
                            long n = Win.Size(p); if (n != Win.Size(q)) return 0;
                            for (long at = 0; at < n; ) { if (Stop) return -2; int k = (int)Math.Min(x.Length, n - at); if (Win.Read(p, x, 0, k) < k || Win.Read(q, y, 0, k) < k) return -1; for (int i = 0; i < k; i++) if (x[i] != y[i]) return 0; at += k; Interlocked.Add(ref Bytes, k); } return 1;
                        }
                    }
                }
                catch (DmException e) { code = e.Code; }
                if (!Again(code, ref tries)) return Stop ? -2 : -1;
            }
        }
        // Files with the same ID, patient, study, series and size are only duplicates when they also have the same content
        void Compare(List<Rec[]> l, int max)
        {
            Now = "Comparing images with the same ID"; int next = -1; long unread = 0;
            All(Math.Min(max, l.Count), delegate(int t)
            {
                Desk d = new Desk(); byte[] x = new byte[1 << 19], y = new byte[1 << 19]; int i;
                while ((i = Interlocked.Increment(ref next)) < l.Count && Hold())
                {
                    Rec r = l[i][0], o = l[i][1]; int e = Equal(r, o, d, x, y); if (e == -2) return; if (e < 0) { Interlocked.Increment(ref unread); r.Kind = Kind.Clash; continue; }
                    if (e == 1) { r.Kind = Kind.Ok; r.Why = null; } else r.Kind = Kind.Clash; r.Change(Rec.Same, Rec.Same); o.Change(Rec.Same, Rec.Same);
                }
            }); if (unread > 0) Warn(unread.ToString("N0", CultureInfo.InvariantCulture) + " images with the same ID as another could not be compared. They are not sent");
        }

        // ---- what is known from before
        // Files in order, and where each folder begins
        sealed class Known
        {
            public readonly List<Rec> L; readonly Dictionary<string, long> at = new Dictionary<string, long>(StringComparer.Ordinal);
            public Known(List<Rec> files)
            {
                bool sorted = true; for (int i = 0; i < files.Count; i++) { Rec r = files[i]; r.Change(Rec.Seen | Rec.Waits, 0); if (i == 0 || !sorted) continue; Rec q = files[i - 1]; int c = q.D == r.D ? 0 : string.CompareOrdinal(q.D.Path, r.D.Path); if (c > 0 || (c == 0 && Rec.ByName(q, r) > 0)) sorted = false; }
                if (sorted) L = files; else { L = new List<Rec>(files); Catalog.Sort(L); } for (int i = 0; i < L.Count; ) { int a = i; Folder d = L[i].D; while (i < L.Count && (L[i].D == d || L[i].D.Path == d.Path)) i++; at[d.Path] = (long)a << 32 | (uint)(i - a); }
            }
            public bool Folder(string p, out int from, out int n) { long x; bool y = at.TryGetValue(p, out x); from = (int)(x >> 32); n = (int)x; return y; }
            // hint: files usually come in the same order as they are kept here
            public int Look(int from, int n, ref int hint, byte[] u, int c, int chars)
            {
                if (hint < n) { Rec r = L[from + hint]; if (Pack.CompareRaw(r.D.Names, r.At - 1, u, c, chars) == 0) return from + hint++; }
                int a = 0, b = n - 1; while (a <= b) { int m = a + b >> 1; Rec r = L[from + m]; int x = Pack.CompareRaw(r.D.Names, r.At - 1, u, c, chars); if (x == 0) { hint = m + 1; return from + m; } if (x < 0) a = m + 1; else b = m - 1; } return -1;
            }
        }
        sealed class Batch { public Rec[] R, Old; }
        // One thread that lists folders
        sealed class Walk
        {
            readonly Scanner s; readonly Known known; readonly BlockingCollection<Batch> q; readonly BlockingCollection<string> dirs; readonly List<string> subs = new List<string>(); readonly List<Rec> hit = new List<Rec>(), fresh = new List<Rec>(), now = new List<Rec>(64), was = new List<Rec>(64); HashSet<string> done; Meta seen; readonly List<long> ids = new List<long>(); string dir; Folder folder; bool copies; int from, n, hint; readonly OnPlace on;
            public Walk(Scanner s, Known known, BlockingCollection<Batch> q, BlockingCollection<string> dirs) { this.s = s; this.known = known; this.q = q; this.dirs = dirs; on = One; }
            // On a hard disk the files are read in the order they lie there, a folder (or a large part of it) at a time
            void Ordered()
            {
                long[] k = ids.ToArray(); Rec[] a = now.ToArray(), o = was.ToArray(); int[] at = new int[k.Length]; for (int i = 0; i < at.Length; i++) at[i] = i; Array.Sort(k, at); ids.Clear(); now.Clear(); was.Clear(); foreach (int i in at) { now.Add(a[i]); was.Add(o[i]); if (now.Count == 64) Send(); } Send();
            }
            void Send() { if (now.Count == 0) return; Batch b = new Batch(); b.R = now.ToArray(); foreach (Rec r in was) if (r != null) { b.Old = was.ToArray(); break; } Interlocked.Add(ref s.Found, now.Count); q.Add(b); now.Clear(); was.Clear(); }
            bool One(byte[] b, int at, int chars, uint attr, uint tag, long size, long time, long id)
            {
                if (s.Stop) return false;
                // Links could lead in a circle. Folders of DFS, OneDrive and other storage only look like links
                if ((attr & 16) != 0) { if ((attr & 0x400) == 0 || (tag != 0 && tag != 0xA0000003 && tag != 0xA000000C)) subs.Add(Win.Str(b, at, chars)); else s.Warn("A link was not followed: " + Win.Join(dir, Win.Str(b, at, chars))); return true; }
                if (copies && !s.picks.Uses(Win.Join(dir, Win.Str(b, at, chars)))) return true; if (Pack.RawEnds(b, at, chars, ".dmtmp") || Pack.RawEnds(b, at, chars, ".dmnew")) return true;   // left over after a power failure
                if (done != null && done.Contains(Win.Str(b, at, chars))) return true; Rec o = null; if (n > 0) { int k = known.Look(from, n, ref hint, b, at, chars); if (k >= 0) o = known.L[k]; }
                if (o != null) { if (o.Is(Rec.Seen)) return true; if (o.Size == size && o.Time == time && o.Kind != Kind.NoAccess && !o.Is(Rec.Past) && (!s.full || o.FullyRead)) { o.Change(Rec.Seen, Rec.Seen); hit.Add(o); return true; } o.Change(Rec.Waits, Rec.Waits); }
                if (folder == null) folder = n > 0 ? known.L[from].D : new Folder(dir); Rec r = new Rec(); r.D = folder; r.At = folder.AddRaw(b, at, chars) + 1; r.Size = size; r.Time = time; fresh.Add(r); now.Add(r); was.Add(o); if (s.place) { ids.Add(id); if (ids.Count == 65536) Ordered(); } else if (now.Count == 64) Send(); return true;
            }
            // Returns the folders inside
            public List<string> Go(string path)
            {
                dir = path; copies = s.picks.Inside(path); folder = null; hint = 0; done = null; hit.Clear(); fresh.Clear(); if (!known.Folder(dir, out from, out n)) n = 0; int er;
                for (int tries = 0; ; ) { subs.Clear(); hint = 0; er = Win.Each(dir, s.place, on); if (er == 0 || !s.Again(er, ref tries)) break; if (fresh.Count > 0) { done = new HashSet<string>(StringComparer.Ordinal); foreach (Rec r in fresh) done.Add(r.Name); } }
                if (s.place) Ordered(); else Send(); if (folder != null) folder.Trim(); if (hit.Count > 0) { lock (s.all) s.all.AddRange(hit); Interlocked.Add(ref s.Found, hit.Count); Interlocked.Add(ref s.Reused, hit.Count); Interlocked.Add(ref s.Done, hit.Count); s.Tally(hit, hit.Count, ref seen); }
                if (s.Stop) return subs; if (er == 0) { for (int i = from; i < from + n; i++) { Rec r = known.L[i]; if (!r.Is(Rec.Seen | Rec.Waits)) r.Change(Rec.Seen, Rec.Seen); } }   // no longer there
                else if ((er != 2 && er != 3) || (s.Extra.Length > 0 && (dir == s.Extra || Win.Inside(dir, s.Extra)) && Win.Look(s.Extra) != 0) || s.outer.Exists(delegate(string o) { return (dir == o || Win.Inside(dir, o)) && Win.Look(o) != 0; })) { lock (s.missed) s.missed.Add(dir); s.Warn(Win.Text(er) + ": " + dir); } return subs;
            }
        }

        // ---- the scan
        public static int Scans;   // how many scans that run now. The database waits until they are done
        protected override void Run() { Interlocked.Increment(ref Scans); try { Search(); } finally { Interlocked.Decrement(ref Scans); } }
        void Search()
        {
            int e = Win.Look(root); if (e != 0) throw new DmException(Win.Text(e) + ": " + root, e); string partFile = Win.Join(home, Catalog.PartName); Book part = null; List<Rec> before = old == null ? new List<Rec>() : old.Files;
            place = Place < 0 ? Win.Seeks(root) == 1 : Place > 0; Now = "Opening what is known"; first = old == null || old.Files.Count == 0; Directory.CreateDirectory(home);
            try
            {
                if (File.Exists(partFile))
                {
                    Reader r = new Reader(true); r.Read(partFile);
                    if (r.Good > 4 && !r.Past && r.Files.Count > 0 && string.Equals(r.Root, root, StringComparison.OrdinalIgnoreCase)) { Resumed = r.Files.Count; part = new Book(partFile, r); before = Merge(before, r.Files); Log.Enqueue("info|An earlier scan was interrupted. " + Resumed.ToString("N0", CultureInfo.InvariantCulture) + " files do not have to be read again"); }
                }
                if (part == null) { part = new Book(partFile); part.Head(root, DateTime.Now, full); part.Flush(true); }
            }
            catch (Exception x) { if (part != null) part.Dispose(); part = null; Warn("The scan cannot be continued if it is interrupted: " + x.Message); }
            string[] fixedDirs = St == null ? new string[0] : St.Fixes.Roots; foreach (string o in fixedDirs) if (!Win.Inside(o, root) && !(Extra.Length > 0 && (string.Equals(o, Extra, StringComparison.OrdinalIgnoreCase) || Win.Inside(o, Extra)))) outer.Add(o); outer.RemoveAll(delegate(string o) { return outer.Exists(delegate(string z) { return z != o && Win.Inside(o, z); }); });
            foreach (string o in outer) { int away = Win.Look(o); if (away == 0 || ForgetExtra) continue; foreach (Rec r in before) if (string.Equals(r.D.Path, o, StringComparison.OrdinalIgnoreCase) || Win.Inside(r.D.Path, o)) { if (part != null) part.Dispose(); throw new DmException("The folder with repaired files is missing, so its images would be forgotten: " + o + ". Connect the disk or put the folder back, then scan again", away); } }
            bool extra = Extra.Length > 0 && !Win.Inside(Extra, root); int lost = extra ? Win.Look(Extra) : 0; long left = 0; Folder at = null; bool mine2 = false, there = false; picks = Choices.Load(home); bool own = picks.Folder.Length > 0 && !Win.Inside(picks.Folder, root) && !(extra && lost == 0 && Win.Inside(picks.Folder, Extra)) && Win.Look(picks.Folder) == 0; foreach (Rec r in before) { if (r.D != at) { at = r.D; mine2 = at.Path == root || Win.Inside(at.Path, root) || picks.Inside(at.Path) || outer.Exists(delegate(string x) { return string.Equals(at.Path, x, StringComparison.OrdinalIgnoreCase) || Win.Inside(at.Path, x); }); there = extra && !mine2 && (string.Equals(at.Path, Extra, StringComparison.OrdinalIgnoreCase) || Win.Inside(at.Path, Extra)); } if (!mine2 && (!there || lost != 0)) left++; if (there && lost != 0 && !ForgetExtra) { if (part != null) part.Dispose(); throw new DmException("The folder with unpacked files is missing, so its images would be forgotten: " + Extra + ". Connect the disk or put the folder back, then scan again", lost); } }
            if (left > 0) Log.Enqueue("warn|" + left.ToString("N0", CultureInfo.InvariantCulture) + " images outside the DICOM folder are not in the list any more"); extra = extra && lost == 0;
            Known known = new Known(before); all.Capacity = Math.Max(1024, before.Count); Now = ""; object book = new object(); Exception broke = null;
            BlockingCollection<Batch> q = new BlockingCollection<Batch>(4000); BlockingCollection<string> dirs = new BlockingCollection<string>(new ConcurrentStack<string>()); int open = 1; dirs.Add(root); if (extra) { open++; dirs.Add(Extra); } if (own) { open++; dirs.Add(picks.Folder); } foreach (string o in outer) if (Win.Look(o) == 0) { open++; dirs.Add(o); } int max = Speed.Max; int listers = Speed.Low ? 1 : Math.Min(8, Math.Max(2, max / 4)); System.Diagnostics.Stopwatch hard = System.Diagnostics.Stopwatch.StartNew();
            Action<List<Rec>> keep = delegate(List<Rec> l)
            {
                if (l.Count == 0) return; lock (all) all.AddRange(l);
                lock (book) if (part != null) { try { List<Rec> good = l.FindAll(delegate(Rec r) { return r.Kind != Kind.NoAccess; }); part.Add(good); bool disk = hard.ElapsedMilliseconds > 3 * SaveEvery; part.Flush(disk); if (disk) hard.Restart(); } catch (Exception x) { try { part.Dispose(); } catch (Exception) { } part = null; Warn("The scan cannot be continued if it is interrupted: " + x.Message); } }
                l.Clear();
            };
            try
            {
                using (Tuner tune = Speed.Tune(delegate() { return full ? Interlocked.Read(ref Bytes) : Interlocked.Read(ref Done) - Interlocked.Read(ref Reused); }))
                {
                    Thread lt = new Thread(delegate()
                    {
                        try
                        {
                            All(listers, delegate(int i)
                            {
                                Walk w = new Walk(this, known, q, dirs); foreach (string dir in dirs.GetConsumingEnumerable())
                                {
                                    try { if (!Stop) { foreach (string x in w.Go(dir)) { Interlocked.Increment(ref open); dirs.Add(Win.Join(dir, x)); } } }
                                    catch (Exception x) { broke = x; Stop = true; }
                                    finally { if (Interlocked.Decrement(ref open) == 0) dirs.CompleteAdding(); }
                                }
                            });
                        }
                        catch (Exception x) { broke = x; Stop = true; } finally { Listed = true; q.CompleteAdding(); }
                    }); lt.IsBackground = true; lt.Start();
                    All(max, delegate(int i)
                    {
                        Desk d = new Desk(); List<Rec> mine = new List<Rec>(1024); Batch a; System.Diagnostics.Stopwatch since = System.Diagnostics.Stopwatch.StartNew(); bool ok = true; Meta seen = null;
                        while (true)
                        {
                            while (i >= tune.Target && !Stop && !q.IsCompleted) { if (mine.Count > 0) { keep(mine); since.Restart(); } Thread.Sleep(30); } bool got = q.TryTake(out a, 100); if (!got && q.IsCompleted) break;
                            if (got)
                            {
                                if (i == 0 || Now.Length == 0) Now = a.R[0].Dir; Threads = Math.Min(max, tune.Target);
                                int k = 0; for (; ok && k < a.R.Length; k++)
                                {
                                    if (!Hold()) break; try { if (!ReadOne(a.R[k], d)) break; } catch (Exception x) { broke = x; Stop = true; ok = false; break; }
                                    if (a.Old != null && a.Old[k] != null) a.Old[k].Change(Rec.Seen, Rec.Seen); mine.Add(a.R[k]); Interlocked.Increment(ref Done);
                                } Tally(a.R, k, ref seen);
                            }
                            if (mine.Count >= 4000 || (mine.Count > 0 && since.ElapsedMilliseconds > SaveEvery)) { keep(mine); since.Restart(); }
                        }
                        keep(mine);
                    }); lt.Join();
                }
                if (broke != null) throw broke; bool stopped = Stop; Now = "Saving";
                // A folder that could not be read is not the same as a folder that is gone
                if (stopped) { foreach (Rec r in known.L) if (!r.Is(Rec.Seen)) all.Add(r); }
                else if (missed.Count > 0) { HashSet<string> no = new HashSet<string>(missed, StringComparer.Ordinal); Folder last = null; bool under = false; long n = 0; foreach (Rec r in known.L) { if (r.Is(Rec.Seen)) continue; if (r.D != last) { last = r.D; under = false; for (string p = last.Path; p.Length > 0 && !under; ) { under = no.Contains(p); string u = Win.Parent(p); if (u == p) break; p = u; } } if (under) { all.Add(r); n++; } } if (n > 0) Log.Enqueue("warn|" + n.ToString("N0", CultureInfo.InvariantCulture) + " files are kept from the last scan, because their folders could not be read"); }
                Result.Scanned = DateTime.Now; Result.Full = full && !stopped; Total = Done; Finish(all, stopped, max); bool saved = false;
                lock (book) if (part != null) { try { part.Flush(true); } catch (Exception) { } part.Dispose(); part = null; }
                try { Result.Save(); saved = true; } catch (Exception x) { Log.Enqueue("error|The result of the scan could not be saved: " + x.Message); } if (saved) Win.Delete(partFile); if (St != null) St.Apply(Result); Now = "";
            }
            finally { lock (book) if (part != null) { try { part.Dispose(); } catch (Exception) { } part = null; } }
        }
        // Makes the list from all files: which ones have been repaired, which are the same image and how many there are
        internal void Finish(List<Rec> l, bool stopped, int max)
        {
            if (St != null) { Desk d = new Desk(); St.Fixes.Settle(l, ForgetExtra, delegate(Rec r) { r.M = null; if (!ReadOne(r, d)) { r.Kind = Kind.NoAccess; r.Why = "The file was not read again"; } }); }
            Catalog.Sort(l); List<Meta> used = new List<Meta>(); foreach (Rec r in l) if (r.M != null) r.M.Id = -1; foreach (Rec r in l) if (r.M != null && r.M.Id == -1) { r.M.Id = -2; used.Add(r.M); }
            Result.Files = l; Result.Metas = used; List<Rec[]> ask = stopped ? null : new List<Rec[]>(); Result.Count(St, ask); if (ask != null && ask.Count > 0) { Compare(ask, max); Result.Count(St, null); }
        }
        [ThreadStatic] static Desk mine;
        // One new file, read as a scan does it
        internal Rec ReadNew(string p, long size, long time) { Rec r = new Rec(); r.Dir = Win.Parent(p); r.Name = p.Substring(p.LastIndexOf('\\') + 1); r.Size = size; r.Time = time; if (mine == null) mine = new Desk(); if (!ReadOne(r, mine)) { r.Kind = Kind.NoAccess; r.Why = "The file was not read"; } return r; }
        // Files from the interrupted scan are newer than those in the catalogue
        static List<Rec> Merge(List<Rec> old, List<Rec> now)
        {
            List<Rec> l = new List<Rec>(old.Count + now.Count); l.AddRange(now); l.AddRange(old); Catalog.Sort(l); int n = 0; HashSet<Rec> fresh = new HashSet<Rec>(now); for (int i = 0; i < l.Count; i++) { Rec r = l[i]; if (n > 0 && l[n - 1].D.Path == r.D.Path && Rec.ByName(l[n - 1], r) == 0) { if (fresh.Contains(r)) l[n - 1] = r; } else l[n++] = r; } l.RemoveRange(n, l.Count - n); return l;
        }
    }
}
