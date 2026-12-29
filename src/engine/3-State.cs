namespace Dm
{
    // A checksum of 64 bits (XXH64), 32 bytes at a time. The size of the pieces does not matter. Finds damage, is no protection against someone who changes a file on purpose
    public sealed class Hash64
    {
        const ulong P1 = 0x9E3779B185EBCA87UL, P2 = 0xC2B2AE3D27D4EB4FUL, P3 = 0x165667B19E3779F9UL, P4 = 0x85EBCA77C2B2AE63UL, P5 = 0x27D4EB2F165667C5UL;
        ulong a, b, c, d; long all; readonly byte[] rest = new byte[32]; int have; ulong[] words; public static bool Direct = Environment.Version.Major >= 5; public Hash64() { Reset(); }
        public void Reset() { unchecked { a = P1 + P2; b = P2; c = 0; d = 0UL - P1; } all = 0; have = 0; }
        public void Add(byte[] x, int at, int n)
        {
            if (n <= 0) return; all += n; if (have > 0) { int k = Math.Min(n, 32 - have); Buffer.BlockCopy(x, at, rest, have, k); have += k; at += k; n -= k; if (have < 32) return; have = 0; Blocks(rest, 0, 32); }
            int w = n & ~31; if (w > 0) Blocks(x, at, at + w); if (n > w) { Buffer.BlockCopy(x, at + w, rest, 0, n - w); have = n - w; }
        }
        void Blocks(byte[] x, int p, int e)
        {
            if (!Direct)   // .NET Framework reads whole numbers from bytes slowly, but copies them fast
            {
                unchecked
                {
                    if (words == null) words = new ulong[512]; ulong[] u = words; ulong q = a, r = b, s = c, t = d;
                    while (p < e)
                    {
                        int n = Math.Min(4096, e - p); Buffer.BlockCopy(x, p, u, 0, n); p += n; n >>= 3;
                        for (int i = 0; i + 3 < u.Length && i < n; i += 4) { q += u[i] * P2; q = (q << 31 | q >> 33) * P1; r += u[i + 1] * P2; r = (r << 31 | r >> 33) * P1; s += u[i + 2] * P2; s = (s << 31 | s >> 33) * P1; t += u[i + 3] * P2; t = (t << 31 | t >> 33) * P1; }
                    }
                    a = q; b = r; c = s; d = t; return;
                }
            }
            unchecked
            {
                ulong q = a, r = b, s = c, t = d; for (; p < e; p += 32)
                {
                    q += BitConverter.ToUInt64(x, p) * P2; q = (q << 31 | q >> 33) * P1; r += BitConverter.ToUInt64(x, p + 8) * P2; r = (r << 31 | r >> 33) * P1; s += BitConverter.ToUInt64(x, p + 16) * P2; s = (s << 31 | s >> 33) * P1; t += BitConverter.ToUInt64(x, p + 24) * P2; t = (t << 31 | t >> 33) * P1;
                }
                a = q; b = r; c = s; d = t;
            }
        }
        static ulong Turn(ulong v, int n) { return v << n | v >> 64 - n; }
        static ulong Round(ulong h, ulong v) { return unchecked(Turn(h + v * P2, 31) * P1); }
        // Of everything so far. Never 0, which means not known
        public ulong Value
        {
            get
            {
                unchecked
                {
                    ulong h; if (all >= 32) { h = Turn(a, 1) + Turn(b, 7) + Turn(c, 12) + Turn(d, 18); foreach (ulong v in new ulong[] { a, b, c, d }) h = (h ^ Round(0, v)) * P1 + P4; } else h = P5; h += (ulong)all; int p = 0;
                    for (; p + 8 <= have; p += 8) h = Turn(h ^ Round(0, BitConverter.ToUInt64(rest, p)), 27) * P1 + P4; if (p + 4 <= have) { h = Turn(h ^ BitConverter.ToUInt32(rest, p) * P1, 23) * P2 + P3; p += 4; } for (; p < have; p++) h = Turn(h ^ rest[p] * P5, 11) * P1;
                    h = (h ^ h >> 33) * P2; h = (h ^ h >> 29) * P3; h ^= h >> 32; return h == 0 ? 1 : h;
                }
            }
        }
    }

    // Many keys with or without a number, in little memory: about 24 bytes per key, 36 with a number, 47 with two
    sealed class KeyMap
    {
        sealed class Part { public Key[] K = new Key[12]; public long[] V, W; public int N; }
        readonly Part[] parts = new Part[1024]; readonly bool numbers, two; public int Count; public KeyMap(bool numbers) { this.numbers = numbers; } public KeyMap(bool numbers, bool two) { this.numbers = numbers; this.two = two; }
        static ulong Mix(Key k) { ulong x = (k.A ^ k.B * 0x9E3779B97F4A7C15UL) * 0xD6E8FEB86659FD93UL; return x ^ x >> 32; }
        static int Slot(ulong x, int n) { return (int)((x & 0xFFFFFFFF) * (ulong)n >> 32); }
        static bool Free(ref Key k) { return k.A == 0 && k.B == 0; }
        static bool Find(Part p, Key k, ulong x, out int i) { i = Slot(x, p.K.Length); while (!Free(ref p.K[i])) { if (p.K[i].A == k.A && p.K[i].B == k.B) return true; if (++i == p.K.Length) i = 0; } return false; }
        public bool Has(Key k) { long v; return Get(k, out v); }
        public bool Get(Key k, out long v) { v = 0; ulong x = Mix(k); Part p = parts[x >> 54]; int i; if (p == null || !Find(p, k, x, out i)) return false; if (numbers) v = p.V[i]; return true; }
        public bool Get(Key k, out long v, out long w) { v = w = 0; ulong x = Mix(k); Part p = parts[x >> 54]; int i; if (p == null || !Find(p, k, x, out i)) return false; v = p.V[i]; w = p.W[i]; return true; }
        public void Set(Key k, long v) { Set(k, v, 0); }
        public void Set(Key k, long v, long w)
        {
            if (Free(ref k)) return; ulong x = Mix(k); Part p = parts[x >> 54]; if (p == null) { parts[x >> 54] = p = new Part(); if (numbers) p.V = new long[p.K.Length]; if (two) p.W = new long[p.K.Length]; } int i; if (Find(p, k, x, out i)) { if (numbers) p.V[i] = v; if (two) p.W[i] = w; return; }
            if (p.N * 5 >= p.K.Length * 4) { Part b = new Part(); b.K = new Key[p.K.Length + (p.K.Length >> 1)]; if (numbers) b.V = new long[b.K.Length]; if (two) b.W = new long[b.K.Length]; for (int j = 0; j < p.K.Length; j++) if (!Free(ref p.K[j])) { int t; Find(b, p.K[j], Mix(p.K[j]), out t); b.K[t] = p.K[j]; if (numbers) b.V[t] = p.V[j]; if (two) b.W[t] = p.W[j]; } b.N = p.N; parts[x >> 54] = p = b; Find(p, k, x, out i); }
            p.K[i] = k; if (numbers) p.V[i] = v; if (two) p.W[i] = w; p.N++; Count++;
        }
        public void Remove(Key k)
        {
            ulong x = Mix(k); Part p = parts[x >> 54]; int i; if (p == null || !Find(p, k, x, out i)) return; p.N--; Count--; int n = p.K.Length;
            for (int j = i; ; ) { if (++j == n) j = 0; if (Free(ref p.K[j])) break; int h = Slot(Mix(p.K[j]), n); if (i <= j ? h <= i || h > j : h <= i && h > j) { p.K[i] = p.K[j]; if (numbers) p.V[i] = p.V[j]; if (two) p.W[i] = p.W[j]; i = j; } } p.K[i] = new Key(); if (numbers) p.V[i] = 0;
        }
        public IEnumerable<KeyValuePair<Key, long>> All() { foreach (Part p in parts) if (p != null) for (int i = 0; i < p.K.Length; i++) if (p.K[i].A != 0 || p.K[i].B != 0) yield return new KeyValuePair<Key, long>(p.K[i], numbers ? p.V[i] : 0); }
    }

    // A file that is only added to. What is written is kept in memory until it is safely in the file, also when the disk is full
    sealed class Journal : IDisposable
    {
        public delegate void Line(char op, Key k, string text, string path, long at, long n, long m); readonly string file; FileStream f; Pen now = new Pen(), busy = new Pen(); long end; bool must, known; readonly object gate = new object(), io = new object(); readonly Dictionary<string, int> texts = new Dictionary<string, int>(StringComparer.Ordinal); long hardAt; int top, skip; public volatile string Problem = ""; public bool Damaged;   // skip: numbers that are already used in the file. Damaged: something in the file cannot be read, so something is forgotten
        public Journal(string file) { this.file = file; f = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 4096); }
        // S sent, D sent (with what was sent), K the PACS had it already, B the PACS kept its old version, R must be sent again, U not sent, E error, X no error. C corrected, M corrected (with a stamp), G corrected (with a stamp and the checksum of the copy), W the original was overwritten (with its size and time, and its checksum), O not corrected, N needs a correction, Q does not. T a text, I old files are read, V the identity of this list of corrections (1) or of one it was made from (0), Z in the status: this list of corrections exists and has this length, Y in the list of corrections: the same about the list of typed values
        static bool HasText(char op) { return "SECDMNG".IndexOf(op) >= 0; } static bool HasPath(char op) { return op == 'C' || op == 'M' || op == 'G'; } static bool HasNumber(char op) { return "DKMGWVZY".IndexOf(op) >= 0; } static bool HasTwo(char op) { return op == 'G' || op == 'W'; }
        // Goes through everything that is whole. What is not whole is left in the file, so the damage is noticed every time until Renew
        void Each(Line on)
        {
            Dictionary<int, string> t = new Dictionary<int, string>(); byte[] b = null; int n; if (!known) { end = f.Length; known = true; } f.Position = 0;
            while (f.Position < end)
            {
                long at = f.Position; if (!Pen.Next(f, ref b, out n)) { bool more = Pen.Find(f, at + 1); long next = f.Position; if (!more && Zeros(at)) { f.SetLength(at); end = at; break; } Damaged = true; if (!more) break; f.Position = next; continue; }
                for (int p = 0; p < n; )
                {
                    char op = (char)b[p++]; if (op == 'T') { int id = (int)Pen.GetVar(b, ref p); t[id] = Pack.Get(b, p); p = Pack.Next(b, p); if (!texts.ContainsKey(t[id])) texts[t[id]] = id; if (id >= top) top = id + 1; continue; }
                    if (op == 'I') { on(op, new Key(), "", "", 0, 0, 0); continue; } if ("SDKBRUECMONQGWVZXY".IndexOf(op) < 0) { Damaged = true; break; }
                    Key k = Pen.GetKey(b, ref p); string s = "", path = ""; long pos = 0, v = 0, w = 0; if (HasText(op)) { int id = (int)Pen.GetVar(b, ref p); if (!t.TryGetValue(id, out s)) s = ""; if (id >= top) top = id + 1; } if (HasNumber(op)) v = (long)Pen.Get(b, ref p); if (HasTwo(op)) w = (long)Pen.Get(b, ref p); if (HasPath(op)) { pos = at + 16 + p; path = Pack.Get(b, p); p = Pack.Next(b, p); } on(op, k, s, path, pos, v, w);
                }
            }
            if (skip == 0) skip = Math.Max(0, top - texts.Count);
        }
        // Goes through a file that may belong to someone else, and changes nothing. False = something in it cannot be read. length: how far it was read
        internal static bool Look(string file, Line on, out long length)
        {
            length = 0; byte[] b = null; int n; Dictionary<int, string> t = new Dictionary<int, string>(); using (FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16)) while (s.Position < s.Length)
                {
                    long at = s.Position; if (!Pen.Next(s, ref b, out n)) { s.Position = at; byte[] z = new byte[1 << 16]; int k; while ((k = s.Read(z, 0, z.Length)) > 0) for (int i = 0; i < k; i++) if (z[i] != 0) return false; return true; }
                    for (int p = 0; p < n; )
                    {
                        char op = (char)b[p++]; if (op == 'T') { int id = (int)Pen.GetVar(b, ref p); t[id] = Pack.Get(b, p); p = Pack.Next(b, p); continue; } if (op == 'I') { on(op, new Key(), "", "", 0, 0, 0); continue; } if ("SDKBRUECMONQGWVZXY".IndexOf(op) < 0) return false;
                        Key x = Pen.GetKey(b, ref p); string text = ""; if (HasText(op) && !t.TryGetValue((int)Pen.GetVar(b, ref p), out text)) text = ""; long v = HasNumber(op) ? (long)Pen.Get(b, ref p) : 0, w = HasTwo(op) ? (long)Pen.Get(b, ref p) : 0; if (HasPath(op)) p = Pack.Next(b, p); on(op, x, text, "", at, v, w);
                    }
                    length = s.Position;
                }
            return true;
        }
        // The last word of another status file about the list of corrections. Does not change that file
        public static bool Peek(string file, out Key id, out long n)
        {
            id = new Key(); n = 0; bool y = false; using (FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096))
            {
                byte[] b = null; int e; while (s.Position < s.Length)
                {
                    long at = s.Position; if (!Pen.Next(s, ref b, out e)) { if (!Pen.Find(s, at + 1)) break; continue; }
                    for (int p = 0; p < e; ) { char op = (char)b[p++]; if (op == 'I') continue; if (op == 'T') { Pen.GetVar(b, ref p); p = Pack.Next(b, p); continue; } Key k = Pen.GetKey(b, ref p); if (HasText(op)) Pen.GetVar(b, ref p); long v = HasNumber(op) ? (long)Pen.Get(b, ref p) : 0; if (HasTwo(op)) p += 8; if (HasPath(op)) p = Pack.Next(b, p); if (op == 'Z') { id = k; n = v; y = true; } }
                }
            } return y;
        }
        // Room that was given to the file but never written before a power failure. Nobody was told that it was saved
        bool Zeros(long at) { f.Position = at; byte[] b = new byte[1 << 16]; int k; while ((k = f.Read(b, 0, b.Length)) > 0) for (int i = 0; i < k; i++) if (b[i] != 0) return false; return true; }
        public void Read(Line on) { lock (io) Each(on); }
        static void Text(Pen p, Dictionary<string, int> t, int skip, string s, out int id) { if (!t.TryGetValue(s, out id)) { id = t.Count + skip; t[s] = id; p.Byte('T'); p.Var((ulong)id); p.Str(s); } }
        static void Put(Pen p, Dictionary<string, int> t, int skip, char op, Key k, string text, string path, long n, long m) { int id = 0; if (HasText(op)) Text(p, t, skip, text, out id); p.Byte(op); p.Key(k); if (HasText(op)) p.Var((ulong)id); if (HasNumber(op)) p.Long((ulong)n); if (HasTwo(op)) p.Long((ulong)m); if (HasPath(op)) p.Str(path); }
        // safe: must be on the disk itself, soon
        public void Add(char op, Key k, string text, string path, long n, bool safe) { Add(op, k, text, path, n, 0, safe); }
        public void Add(char op, Key k, string text, string path, long n, long m, bool safe) { lock (gate) { Put(now, texts, skip, op, k, text, path, n, m); if (safe) must = true; } }
        // Never throws. What could not be written is tried again the next time
        public bool Write(bool hard)
        {
            lock (io)
            {
                if (f == null) return false; try
                {
                    while (true)
                    {
                        bool safe; if (busy.Empty) lock (gate) { Pen x = busy; busy = now; now = x; safe = must; if (safe) { hard = true; must = false; } } if (busy.Empty) break; busy.Close(); f.Position = end; try { f.Write(busy.B, 0, busy.N); f.Flush(); } catch (Exception) { if (hard) lock (gate) must = true; try { f.SetLength(end); } catch (Exception) { } throw; } end += busy.N; busy.Clear();
                    }
                    long ms = System.Diagnostics.Stopwatch.GetTimestamp() / (System.Diagnostics.Stopwatch.Frequency / 1000); if (dirtyTo < end && (hard || ms - hardAt > 5000)) { try { f.Flush(true); } catch (Exception) { if (hard) lock (gate) must = true; throw; } hardAt = ms; dirtyTo = end; } Problem = ""; return true;
                }
                catch (Exception e) { Problem = e.Message; return false; }
            }
        }
        long dirtyTo; public long OnDisk { get { return Interlocked.Read(ref dirtyTo); } } public long Length { get { return Interlocked.Read(ref end); } }
        public string PathAt(long at)
        {
            lock (io) { byte[] b = new byte[4]; f.Position = at; if (f.Read(b, 0, 4) < 1) return ""; int n = Pack.Next(b, 0); byte[] x = new byte[n]; f.Position = at; int k = 0, r; while (k < n && (r = f.Read(x, k, n - k)) > 0) k += r; return k < n ? "" : Pack.Get(x, 0); }
        }
        // Writes a new and shorter file and puts it in the place of the old one
        public delegate void Putter(char op, Key k, string text, string path, long n, long m);
        public void Renew(Action<Putter> fill)
        {
            string t = file + ".tmp"; Pen p = new Pen(); Dictionary<string, int> x = new Dictionary<string, int>(StringComparer.Ordinal);
            using (FileStream o = new FileStream(t, FileMode.Create, FileAccess.Write, FileShare.None, 4096))
            {
                p.Byte('I'); fill(delegate(char op, Key k, string text, string path, long n, long m) { Put(p, x, 0, op, k, text, path, n, m); if (p.N > 1 << 20) { p.Close(); o.Write(p.B, 0, p.N); p.Clear(); } }); p.Close(); o.Write(p.B, 0, p.N); o.Flush(true);
            }
            f.Dispose(); try { Win.Move(t, file, true); } finally { f = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 4096); } end = dirtyTo = f.Length; texts.Clear(); foreach (KeyValuePair<string, int> k in x) texts[k.Key] = k.Value; skip = top = 0; Damaged = false;
        }
        // Saves the damaged file under another name
        public void Aside() { File.Copy(file, file + ".damaged", true); }
        public void Dispose() { Write(true); lock (io) if (f != null) { f.Dispose(); f = null; } }
    }

    // Report keeps what the PACS answered about each image. State works without it
    public interface INotes : IDisposable { void Beat(); bool Write(bool hard); void Apply(Catalog c); void Uncheck(Rec r); }

    // What has been corrected and sent. Survives a crash, a power failure and a restart. When something is unsure an image is not sent or sent once more, never said to be sent and never sent without its correction
    public sealed partial class State : IDisposable
    {
        readonly Journal log, elog; readonly object gate = new object(), all = new object(); readonly Timer t; readonly List<string> texts = new List<string>(), roots = new List<string>(); readonly Dictionary<string, int> ids = new Dictionary<string, int>(StringComparer.Ordinal), rootIds = new Dictionary<string, int>(StringComparer.Ordinal); bool closed; KeyMap paths; long stamp = DateTime.UtcNow.Ticks;
        // sent: Mark of what was sent, 0 = not known. edited: 16 bits folder, 24 bits the original, 23 bits different for every correction, 1 bit ByHand; and the checksum of the copy. needs, bad: number of the reason. kept: 1 = the PACS kept its old version, 0 = it was already there. resent: was sent, but must be sent again. overs: size and time, and checksum, of an original that was overwritten
        readonly KeyMap sent = new KeyMap(true), edited = new KeyMap(true, true), overs = new KeyMap(true, true), needs = new KeyMap(true), bad = new KeyMap(true), kept = new KeyMap(true), resent = new KeyMap(false); int old, needHere, needVer; Key id, seenId; long told, seenLen; bool gone; readonly HashSet<Key> former = new HashSet<Key>(); public readonly INotes Rep; public readonly TypedList Typed; public readonly Repairs Fixes; Key typedId; long typedLen;   // Typed: values from the tag editor
        // Target: which PACS this is about. OnKept: called after Kept, outside the lock
        public readonly string Target; internal Action<Rec> OnKept;
        public const string KeptWhy = "The PACS kept its old version";
        // The same, but the corrected version may have been sent before without an answer. Not sent either: a comparison only looks at the IDs, so it cannot tell which version the PACS has
        public const string DoubtWhy = "The PACS already had the image. Nobody knows if it has the corrected version or the old one";
        // Several files here have the ID, so nobody knows which of them the PACS has
        public const string TwinWhy = "The PACS already had an image with this ID. Several of your files have the ID, and nobody knows which one the PACS has";
        internal static bool IsDoubt(string why) { return why == DoubtWhy || why == TwinWhy; }
        const int Fixed = 1 << 24;   // mark in Rec: the original itself was corrected. 1 << 23 is used by EditJob
        // Has the image corrected values, in a copy or in the file itself?
        public static bool Corrected(Rec r) { return r.Is(4 | Fixed | Rec.Altered); }
        bool InDoubt(Key k) { long v, i; return kept.Get(k, out v) && v == 1 && bad.Get(k, out i) && (texts[(int)i] == DoubtWhy || texts[(int)i] == TwinWhy); }
        public int SentCount { get { return sent.Count; } } public int ResentCount { get { return resent.Count; } }
        // Images that have a corrected copy
        public int EditedCount { get { return edited.Count; } }
        // Images in the catalogue that wait for a correction. Those whose file is away are remembered, but not counted
        internal int NeedVer { get { return Volatile.Read(ref needVer); } }   // another number when an image has been held or let go
        public int NeedCount { get { return Volatile.Read(ref needHere); } }
        // Corrected images that the PACS did not take because it already had the ID
        public int KeptCount { get { return old; } }
        // Images that have been replaced by another file with the same ID since they were sent. Counted by Apply
        public int ReplacedCount { get; private set; }
        // "" or why the status cannot be trusted or saved. Nothing may be sent then. What could not be saved is kept in memory and tried again every second; damage stays until Accept
        public string Problem
        {
            get
            {
                if (gone) return "The list of corrections (edited.dat) is missing or not complete, so some corrections are forgotten. Make the corrections again before anything is sent";
                if (elog.Damaged) return "The list of corrections is damaged (edited.dat), so some corrections may be forgotten. Make the corrections again before anything is sent"; if (log.Damaged) return "The list of sent images is damaged, so some images may wrongly be shown as sent or not sent";
                string a = log.Problem, b = elog.Problem, c = Typed.Problem; return Typed.Broken ? c : a.Length > 0 ? a : b.Length > 0 ? b : c;
            }
        }
        // The user knows about the damage and wants to go on with what could be read. The damaged files are saved as .damaged
        public void Accept()
        {
            lock (all) lock (gate) { if (closed) return; bool y = Typed.Broken; if (y) Typed.Accept(); if (elog.Damaged || gone) { if (!elog.Write(true)) throw new DmException(elog.Problem); if (elog.Damaged) elog.Aside(); if (gone) former.Add(seenId); RenewEdited(); paths = null; gone = false; Tell(); if (!log.Write(true)) throw new DmException(log.Problem); } if (log.Damaged) { if (!log.Write(true)) throw new DmException(log.Problem); log.Aside(); Renew(); } if (y) { SaveTyped(true); if (!elog.Write(true)) throw new DmException(elog.Problem); } }
        }
        long Id(string s) { int i; if (!ids.TryGetValue(s, out i)) { ids[s] = i = texts.Count; texts.Add(s); } return i; }
        long RootId(string s) { int i; if (!rootIds.TryGetValue(s, out i)) { if (roots.Count > 65535) throw new DmException("The corrected copies are in too many folders"); rootIds[s] = i = roots.Count; roots.Add(s); } return i; }
        static ulong Mix(ulong x) { x = (x ^ x >> 31) * 0x9E3779B97F4A7C15UL; x = (x ^ x >> 29) * 0xD6E8FEB86659FD93UL; return x ^ x >> 32; }
        // Size and time of the original. Never 0
        static long Print(Rec r) { return Print(r.Size, r.Time); } internal static long Print(long size, long time) { long v = (long)Mix(Mix((ulong)size + 1) ^ (ulong)time); return v == 0 ? 1 : v; }
        static long Short(Rec r) { long v = Print(r) & 0xFFFFFF; return v == 0 ? 1 : v; }
        // What is sent now for this image: the original as it is, or this correction of it. Every correction has its own mark, so what was sent before it does not count, also when only one of the two files was saved before a power failure
        static long Mark(long e) { long v = (long)Mix((ulong)(e & 0xFFFFFFFFFFFE) | 1UL << 60); return v == 0 ? 1 : v; }
        long Mark(Rec r) { long e; return edited.Count > 0 && edited.Get(r.Sop, out e) ? Mark(e) : Print(r); }
        // True only when it is known that exactly this file was sent
        public bool SentAs(Rec r) { long v; lock (gate) return sent.Get(r.Sop, out v) && v != 0 && v == Mark(r) && !Foreign(r); }
        // Another content than this one was sent with the ID. False when nobody knows
        internal bool SentOther(Rec r) { long v; lock (gate) return sent.Get(r.Sop, out v) && v != 0 && v != Mark(r) && !edited.Has(r.Sop) && !overs.Has(r.Sop); }
        // Something has been sent with this ID, or the PACS had it already
        public bool SentAny(Rec r) { long v; lock (gate) return sent.Get(r.Sop, out v) || resent.Has(r.Sop) || kept.Has(r.Sop); }
        // The program itself has written the original again, and nobody has changed it since
        internal bool Wrote(Rec r) { long v, w; lock (gate) return overs.Get(r.Sop, out v, out w) && v == Print(r); }
        // ---- another file gets the ID. First Hold and Safe, then Swap and Safe, then the choice is saved, and Free comes last. Whatever happens in between, nothing is sent
        public const string PickText = "Another image was chosen for this ID";
        public void Hold(Rec r) { lock (gate) { if (closed) return; Uncheck(r); Begin(); Do('N', r.Sop, PickText, 0); elog.Add('N', r.Sop, PickText, "", 0, true); needVer++; } }
        // The corrections of the file that had the ID do not belong to the new one. What was sent stays known, so the new one is not taken for it
        internal void Swap(Rec r) { lock (gate) { if (closed) return; if (edited.Has(r.Sop)) { Do('O', r.Sop, "", 0); paths = null; elog.Add('O', r.Sop, "", "", 0, true); } if (Typed.Text(r.Sop).Length > 0) Typed.Set(r.Sop, "w|"); if (bad.Has(r.Sop)) Log('X', r, "", 0, false); } }
        internal void Free(Rec r) { if (WhyNeed(r) == PickText) NeedDone(r); }
        // Two files with the same content, byte for byte: what is known about one is now true for the other. path: where the corrected copy is
        internal void Moved(Rec from, Rec to)
        {
            lock (gate)
            {
                if (closed || Print(from) == Print(to)) return; bool was = SentAs(from); long e, sum; if (edited.Get(from.Sop, out e, out sum)) { string p = Saved(from.Sop), root = roots[(int)((ulong)e >> 48)], why = WhyNeed(from); long n = e & 0xFFFFFF | Short(to) << 24; Do('G', from.Sop, root, n, sum); paths = null; elog.Add('G', from.Sop, root, p, n, sum, true); if (why.Length > 0) { Do('N', from.Sop, why, 0); elog.Add('N', from.Sop, why, "", 0, true); } }
                if (was) Log('D', to, "", Mark(to), false);
            }
        }
        // The correction was made for another file than this one
        bool Foreign(Rec r) { long e; return edited.Get(r.Sop, out e) && (e >> 24 & 0xFFFFFF) != 0 && (e >> 24 & 0xFFFFFF) != Short(r); }
        internal static bool HasSent(Rec r) { return r.Ok && !r.Dup && r.Sent; }
        static bool Skip(Rec r) { return r.Dup || r.Kind == Kind.Clash; }   // another file speaks for this ID
        // ---- anonymise. 0 = off. 1 = it is chosen, but the copies are not saved: no image is sent. 2 = the copies are saved: an image without a copy is not sent, and the sender reads in every copy that it is anonymised with these choices (Veil).
        // It is a file of its own in the folder of the archive, so that everything that sends sees it, also after a crash and for files of a later scan. A file that cannot be understood holds all images
        volatile int hiding; volatile string veil = ""; readonly string hideFile; public const string HideName = "anonymise.txt", HideWhy = "Anonymise is on, and the image has no anonymised copy", BareWhy = "Anonymise is on, and the copy is not anonymised with the choices that are saved", OldWhy = "The anonymised copy was made by an older version, which could leave a name in it";
        public int Hiding { get { return hiding; } } internal string Veil { get { return veil; } set { veil = value ?? ""; } }
        internal static int HidingAt(string home, out string mark) { mark = ""; string[] l; try { string f = Win.Join(home, HideName); if (!Win.Exists(f)) return 0; l = File.ReadAllLines(f); } catch (Exception) { return 1; } if (l.Length != 3 || l[0] != "1" || l[2] != "end" || !l[1].StartsWith("copies\t", StringComparison.Ordinal) || !Anon.Now(l[1].Substring(7))) return 1; mark = l[1].Substring(7); return 2; }   // copies that an older version made are not clean enough, so they have to be saved again
        // It is on in memory before it is on the disk, and off on the disk before it is off in memory. Call Cover afterwards, so the lists show it. mark: Anon.Mark of the choices
        public void Hide(int level, string mark)
        {
            if (level == 2 && string.IsNullOrEmpty(mark)) level = 1; if (level == 1 && hiding != 1) hiding = 1; if (level == 0) { if (Win.Exists(hideFile)) Win.Delete(hideFile); if (Win.Exists(hideFile)) throw new DmException("Anonymise could not be switched off. The file cannot be deleted: " + hideFile); hiding = 0; veil = ""; return; }
            Write(hideFile, level, mark); if (level == 2) { veil = mark; hiding = 2; }
        }
        internal static void Write(string file, int level, string mark) { Saver.Write(file, "1\r\n" + (level == 2 ? "copies\t" + mark : "wait") + "\r\nend\r\n"); }
        // Must the image wait because it is not anonymised? Asked by everything that sends, right before it reads the file
        public bool Holds(Rec r) { int h = hiding; if (h == 0) return false; if (h == 1) return true; lock (gate) return !edited.Has(r.Sop); }
        bool Veiled(Rec r) { return hiding == 1 || hiding == 2 && !edited.Has(r.Sop); }
        // Marks the images again after Hide
        public void Cover(List<Rec> l) { for (int i = 0; i < l.Count; ) lock (gate) for (int e = Math.Min(l.Count, i + 4096); i < e; i++) { Rec r = l[i]; if (r.Ok && !Skip(r)) Wait(r, needs.Has(r.Sop)); } }
        public State(string home, string target)
        {
            Target = target; hideFile = Win.Join(home, HideName); string hm; hiding = HidingAt(home, out hm); veil = hm; StringBuilder s = new StringBuilder(); foreach (char c in target) s.Append(char.IsLetterOrDigit(c) || c == '-' ? c : '_'); string name = Win.Join(home, "status-" + s), ename = Win.Join(home, "edited"); Directory.CreateDirectory(home);
            log = new Journal(name + ".dat"); try { elog = new Journal(ename + ".dat"); } catch (Exception) { log.Dispose(); throw; } try { Typed = new TypedList(Win.Join(home, "typed.dat")); } catch (Exception) { log.Dispose(); elog.Dispose(); throw; } try { Fixes = new Repairs(Win.Join(home, "repaired.dat")); } catch (Exception) { log.Dispose(); elog.Dispose(); Typed.Dispose(); throw; }
            try
            {
                bool had = false; long lines = 0; Journal.Line on = delegate(char op, Key k, string text, string path, long at, long n, long m) { if (op == 'I') had = true; else { lines++; Do(op, k, text, n, m); } };
                string oldText = name + ".log"; bool was = File.Exists(oldText); if (was && !Imported(log)) Old(oldText); log.Read(on); if (!log.Damaged && ((was && !had) || lines > 2L * (sent.Count + bad.Count + resent.Count + kept.Count) + 100000)) had = Try(Renew); if (was && had) Put(oldText);
                had = false; lines = 0; oldText = ename + ".log"; was = File.Exists(oldText); if (was && !Imported(elog)) Old(oldText); elog.Read(on); Typed.Known(typedId, typedLen); Known(home, name + ".dat"); if (!elog.Damaged && !gone && ((was && !had) || lines > 2L * (edited.Count + needs.Count + overs.Count) + 100000)) had = Try(RenewEdited); if (was && had) Put(oldText);
                if (elog.Length > 0 && !gone && !elog.Damaged) { if (id.A == 0) Begin(); else Tell(); }
                if (sent.Count > 0) foreach (KeyValuePair<Key, long> e in edited.All()) { long v; if (sent.Get(e.Key, out v) && v != 0 && v != Mark(e.Value)) { sent.Remove(e.Key); resent.Set(e.Key, 0); } }
                // Older versions counted 0111 as sent for originals that were overwritten
                if (overs.Count > 0 && kept.Count > 0) foreach (KeyValuePair<Key, long> k in kept.All().ToList()) if (k.Value == 0 && sent.Has(k.Key) && overs.Has(k.Key)) { sent.Remove(k.Key); Hold(k.Key, 1); }
                Type rep = typeof(State).Assembly.GetType("Dm.Report"); if (rep != null && typeof(INotes).IsAssignableFrom(rep)) Rep = (INotes)Activator.CreateInstance(rep, home, target);
            }
            catch (Exception) { log.Dispose(); elog.Dispose(); Typed.Dispose(); throw; }
            t = new Timer(delegate(object o) { if (Rep != null) Rep.Beat(); Save(false); }, null, 1000, 1000);   // the report first, so an answer from the PACS never outlives a change
        }
        static bool Imported(Journal j) { bool y = false; j.Read(delegate(char op, Key k, string a, string b, long at, long n, long m) { if (op == 'I') y = true; }); return y; }
        // Without room for a shorter file the old one is simply used as it is
        static bool Try(Action a) { try { a(); return true; } catch (Exception) { return false; } }
        static void Put(string f) { try { Win.Move(f, f + ".old", true); } catch (Exception) { } }
        void Hold(Key k, long v) { long o; if (kept.Get(k, out o) && o == 1) old--; if (v < 0) kept.Remove(k); else { kept.Set(k, v); if (v == 1) old++; } }
        void Do(char op, Key k, string text, long n) { Do(op, k, text, n, 0); }
        void Do(char op, Key k, string text, long n, long m)
        {
            switch (op)
            {
                case 'S': case 'D': sent.Set(k, n); bad.Remove(k); resent.Remove(k); Hold(k, -1); break;
                case 'K': sent.Set(k, n); bad.Remove(k); resent.Remove(k); Hold(k, 0); break;
                case 'B': sent.Remove(k); bad.Remove(k); Hold(k, 1); break;
                case 'R': sent.Remove(k); resent.Set(k, 0); Hold(k, -1); break;
                case 'U': sent.Remove(k); resent.Remove(k); Hold(k, -1); break;
                case 'E': bad.Set(k, Id(text)); break;
                case 'X': bad.Remove(k); break;
                case 'V': if (n == 1) { if (id.A != 0) former.Add(id); id = k; } else former.Add(k); break;
                case 'Z': seenId = k; seenLen = n; break;
                case 'Y': typedId = k; typedLen = n; break;
                case 'W': overs.Set(k, n, m); break;
                case 'C': case 'M': n |= 1; goto case 'G';   // nobody knows if there were changes by hand
                case 'G': edited.Set(k, RootId(text) << 48 | n & 0xFFFFFFFFFFFF, m); needs.Remove(k); break;
                case 'O': edited.Remove(k); break;
                case 'N': needs.Set(k, Id(text)); break;
                case 'Q': needs.Remove(k); break;
            }
        }
        // Is the list of corrections the one that the status knows, and is it as long as it was? A status without that knowledge asks those of other PACS
        void Known(string home, string own)
        {
            if (seenId.A == 0) foreach (string f in Directory.GetFiles(home, "status-*.dat")) { if (string.Equals(Path.GetFileName(f), Path.GetFileName(own), StringComparison.OrdinalIgnoreCase)) continue; Key k; long n; try { if (Journal.Peek(f, out k, out n) && !Right(k, n)) { seenId = k; seenLen = n; } } catch (Exception) { } }
            if (seenId.A != 0) { gone = !Right(seenId, seenLen); told = seenId.Equals(id) ? seenLen : 0; if (gone) log.Add('Z', seenId, "", "", seenLen, false); }
        }
        bool Right(Key k, long n) { return k.Equals(id) ? elog.Length >= n : former.Contains(k); }
        // Before the first correction: the list gets an identity, then the status learns that the list exists. In this order a power failure never gives a false alarm
        void Begin() { if (id.A != 0) return; id = NewId(); elog.Add('V', id, "", "", 1, true); if (gone) return; elog.Write(true); Tell(); log.Write(true); }
        static Key NewId() { int p = 0; Key k = Pen.GetKey(Guid.NewGuid().ToByteArray(), ref p); if (k.A == 0) k.A = 1; return k; }
        // Only what is certainly on the disk is told
        void Tell() { long n = elog.OnDisk; if (gone || elog.Damaged || id.A == 0 || n == 0 || n == told) return; told = seenLen = n; seenId = id; log.Add('Z', id, "", "", n, false); }
        // Text files from version 0.1
        void Old(string f) { foreach (string l in File.ReadLines(f)) { if (l.Length < 34 || "SUECO".IndexOf(l[33]) < 0) continue; Key k; try { k = Key.Parse(l); } catch (Exception) { continue; } Do(l[33], k, l.Length > 35 ? l.Substring(35) : "", 0); } }
        void Renew()
        {
            log.Renew(delegate(Journal.Putter put)
            {
                foreach (KeyValuePair<Key, long> k in sent.All()) put('D', k.Key, "", "", k.Value, 0); foreach (KeyValuePair<Key, long> k in resent.All()) put('R', k.Key, "", "", 0, 0);
                foreach (KeyValuePair<Key, long> k in kept.All()) { long v; if (k.Value == 1) put('B', k.Key, "", "", 0, 0); else if (sent.Get(k.Key, out v)) put('K', k.Key, "", "", v, 0); } foreach (KeyValuePair<Key, long> k in bad.All()) put('E', k.Key, texts[(int)k.Value], "", 0, 0); if (seenId.A != 0) put('Z', seenId, "", "", seenLen, 0);
            });
        }
        // The new file has a new identity and remembers the earlier ones, so every status file still knows it
        void RenewEdited()
        {
            KeyMap last = new KeyMap(true), done = new KeyMap(false); elog.Read(delegate(char op, Key k, string a, string b, long at, long n, long m) { if (HasCopy(op)) last.Set(k, at); }); Key fresh = NewId();
            elog.Renew(delegate(Journal.Putter put)
            {
                foreach (Key k in former) put('V', k, "", "", 0, 0); if (id.A != 0) put('V', id, "", "", 0, 0); put('V', fresh, "", "", 1, 0); if (typedId.A != 0) put('Y', typedId, "", "", typedLen, 0);
                elog.Read(delegate(char op, Key k, string a, string b, long at, long n, long m) { long x, e, c; if (HasCopy(op) && edited.Get(k, out e, out c) && last.Get(k, out x) && x == at) { Copy(put, k, e, c, b); done.Set(k, 0); } });
                foreach (KeyValuePair<Key, long> k in edited.All()) if (!done.Has(k.Key)) { long e, c; edited.Get(k.Key, out e, out c); Copy(put, k.Key, e, c, ""); } foreach (KeyValuePair<Key, long> k in overs.All()) { long e, c; overs.Get(k.Key, out e, out c); put('W', k.Key, "", "", e, c); } foreach (KeyValuePair<Key, long> k in needs.All()) put('N', k.Key, texts[(int)k.Value], "", 0, 0);
            }); if (id.A != 0) former.Add(id); id = fresh; told = 0;
        }
        void Copy(Journal.Putter put, Key k, long e, long sum, string path) { put('G', k, roots[(int)((ulong)e >> 48)], path, e & 0xFFFFFFFFFFFF, sum); }
        const int Bits = 4 | 8 | 16 | Rec.Needs | Rec.Keeps | Fixed;
        // Marks what is known in a catalogue
        public void Apply(Catalog c)
        {
            int replaced = 0, here = 0, ver; lock (gate) ver = needVer; List<Rec> l = c.Files; for (int i = 0; i < l.Count; ) lock (gate) for (int e = Math.Min(l.Count, i + 4096); i < e; i++)
            {
                Rec r = l[i]; if (!r.Ok) { if (r.Kind == Kind.Clash) r.Change(Bits, 0); continue; } int b = 0; long v, w;
                if (edited.Count > 0 && edited.Get(r.Sop, out w)) { b = 4; if (!r.Dup && (w >> 24 & 0xFFFFFF) != 0 && (w >> 24 & 0xFFFFFF) != Short(r) && !needs.Has(r.Sop) && !closed) Ask(r, "The original was changed after it was corrected"); }
                if (sent.Count > 0 && sent.Get(r.Sop, out v)) { if (v == 0 || r.Dup || v == Mark(r) && !(r.HasTwins && Foreign(r))) b |= 8; else replaced++; }
                if ((b & 8) == 0 && bad.Count > 0 && bad.Has(r.Sop) && !InDoubt(r.Sop)) b |= 16; if (overs.Count > 0 && overs.Has(r.Sop)) b |= Fixed; if (needs.Count > 0 && needs.Has(r.Sop) || !Skip(r) && Veiled(r)) { b |= Rec.Needs; if (!r.Dup) here++; } if (kept.Count > 0 && kept.Get(r.Sop, out v) && (v == 1 || (b & 8) != 0)) b |= Rec.Keeps; r.Change(Bits, b);
            }
            lock (gate) { if (ver != needVer) { here = 0; foreach (Rec r in l) if (r.Need && r.Ok && !r.Dup) here++; } needHere = here; } ReplacedCount = replaced; if (Rep != null) Rep.Apply(c);
        }
        void Uncheck(Rec r) { if (Rep != null && r.Is(Rec.Checks)) Rep.Uncheck(r); }
        void Log(char op, Rec r, string text, long n, bool safe) { Do(op, r.Sop, text, n); log.Add(op, r.Sop, text, "", n, safe); }
        void Ask(Rec r, string why) { Begin(); Do('N', r.Sop, why, 0); elog.Add('N', r.Sop, why, "", 0, true); }
        void Want(Rec r, string why) { Ask(r, why); Wait(r, true); }
        // Keeps the number of images that wait
        void Wait(Rec r, bool on) { on |= Veiled(r); needVer++; if (r.Need != on) needHere += on ? 1 : -1; r.Change(Rec.Needs, on ? Rec.Needs : 0); }
        static string Line(string s) { return (s ?? "").Replace('\r', ' ').Replace('\n', ' '); }
        // The PACS has taken the image
        public void Sent(Rec r, string note) { lock (gate) { if (closed || r.Kind == Kind.Clash) return; Uncheck(r); Log('D', r, note ?? "", Mark(r), false); r.Change(8 | 16 | Rec.Keeps, 8); } }
        // The PACS answered 0111: it already had this ID. An image that was sent before with other values, for example a corrected copy that was removed afterwards, is not sent then either. An image with corrected values is then not sent, because the PACS has the old version for all that is known. doubt: this version may have been sent before without an answer
        public void Kept(Rec r) { Kept(r, false); }
        public void Kept(Rec r, bool doubt)
        {
            lock (gate) { if (closed || r.Kind == Kind.Clash) return; Uncheck(r); if (edited.Has(r.Sop) || overs.Has(r.Sop) || resent.Has(r.Sop) || r.HasTwins || r.Is(Rec.Altered)) { doubt |= InDoubt(r.Sop); Log('B', r, "", 0, true); if (r.HasTwins) Log('E', r, TwinWhy, 0, true); else if (doubt) Log('E', r, DoubtWhy, 0, true); r.Change(8 | 16 | Rec.Keeps, Rec.Keeps); } else { Log('K', r, "", Mark(r), false); r.Change(8 | 16 | Rec.Keeps, 8 | Rec.Keeps); } }
            Action<Rec> a = OnKept; if (a != null) a(r);
        }
        // The PACS had an image with this ID already
        public bool WasKept(Rec r) { lock (gate) return kept.Has(r.Sop); }
        public void Unsent(Rec r) { lock (gate) { if (closed || r.Kind == Kind.Clash) return; Uncheck(r); if (InDoubt(r.Sop)) Fine(r); Log('U', r, "", 0, true); r.Change(8 | Rec.Keeps, 0); } }
        public void Bad(Rec r, string why) { lock (gate) { if (closed || r.Kind == Kind.Clash) return; Log('E', r, Line(why), 0, false); r.Set(16, true); } }
        public string WhyBad(Rec r) { long i; lock (gate) return bad.Get(r.Sop, out i) ? texts[(int)i] : kept.Get(r.Sop, out i) && i == 1 ? KeptWhy : ""; }
        // ---- corrections. All of these are in memory at once and on the disk within a second. When Safe has returned true they are certain to be there
        // A correction is needed but not done: the image must not be sent. Mark all images and call Safe before the first file is changed
        public void Need(Rec r, string why) { lock (gate) { if (closed || Skip(r)) return; why = Line(why); long i; if (needs.Get(r.Sop, out i) && texts[(int)i] == why) { Wait(r, true); return; } Want(r, why); } }
        public void NeedDone(Rec r) { lock (gate) { if (closed || Skip(r)) return; if (needs.Has(r.Sop)) { Do('Q', r.Sop, "", 0); elog.Add('Q', r.Sop, "", "", 0, true); } Wait(r, false); } }
        // For an image that comes from a PACS and not from the files (PACS to PACS). "", or why the one here is another version of it
        internal bool Aparts { get { lock (gate) return needs.Count + edited.Count + overs.Count > 0; } }
        internal string Apart(Key sop) { lock (gate) { if (needs.Count > 0 && needs.Has(sop)) return "This image is in the DICOM folder that is open, and it is held there. The one in the old PACS is not corrected"; return edited.Count > 0 && edited.Has(sop) || overs.Count > 0 && overs.Has(sop) ? "This image is in the DICOM folder that is open, and it is corrected there. Send it from there. The one in the old PACS is not corrected" : ""; } }
        public string WhyNeed(Rec r) { string w = Reason(r); return w.Length > 0 || !Holds(r) ? w : HideWhy; }
        // The same without anonymising, which is not kept for each image. For code that writes the reason back
        internal string Reason(Rec r) { long i; lock (gate) return needs.Get(r.Sop, out i) ? texts[(int)i] : ""; }
        public void Edited(Rec r, string root) { Edited(r, root, ""); } public void Edited(Rec r, string root, string copy) { Edited(r, root, copy, 0, true); }
        // The corrected copy is on the disk. copy: its full path, so it is found also when the original gets another name or place. An image that was sent before is sent again, and an error is taken away
        // sum: Hash64 of the whole copy, 0 = not known. byHand: it has, or may have, changes that are not among the saved rules
        public void Edited(Rec r, string root, string copy, ulong sum, bool byHand)
        {
            lock (gate) { if (closed || Skip(r)) return; Uncheck(r); long n = Short(r) << 24 | (Interlocked.Increment(ref stamp) << 1 & 0xFFFFFE) | (byHand ? 1L : 0); Again(r); Fine(r); Begin(); Do('G', r.Sop, root, n, (long)sum); paths = null; elog.Add('G', r.Sop, root, copy ?? "", n, (long)sum, true); r.Set(4, true); Wait(r, false); }
        }
        void Fine(Rec r) { if (bad.Has(r.Sop)) Log('X', r, "", 0, false); r.Set(16, false); }
        // Has the corrected copy changes that are not among the saved rules? Also true when nobody knows
        public bool ByHand(Rec r) { long e; lock (gate) return edited.Get(r.Sop, out e) && (e & 1) != 0; }
        // It was sent, but what was sent is not what should be in the PACS
        void Again(Rec r) { if (InDoubt(r.Sop)) Fine(r); if (sent.Has(r.Sop)) Log('R', r, "", 0, true); else if (kept.Has(r.Sop)) Log('U', r, "", 0, true); r.Change(8 | Rec.Keeps, 0); }
        public void Unedited(Rec r) { lock (gate) { if (closed || Skip(r)) return; if (edited.Has(r.Sop)) { Uncheck(r); Again(r); Do('O', r.Sop, "", 0); paths = null; elog.Add('O', r.Sop, "", "", 0, true); } r.Set(4, false); Wait(r, needs.Has(r.Sop)); } }
        // The original itself was corrected. size, time and sum (Hash64, 0 = not known) are those of the new file
        public void Overwritten(Rec r, long size, long time) { Overwritten(r, size, time, 0); }
        public void Overwritten(Rec r, long size, long time, ulong sum) { if (r.Is(Rec.Mended)) Fixes.Changed(r.Path, Print(size, time), sum); lock (gate) { if (closed) return; r.Size = size; r.Time = time; if (Skip(r)) return; Uncheck(r); Again(r); if (needs.Has(r.Sop)) { Do('Q', r.Sop, "", 0); elog.Add('Q', r.Sop, "", "", 0, true); } Wait(r, false); Fine(r); Begin(); long p = Print(r); overs.Set(r.Sop, p, (long)sum); elog.Add('W', r.Sop, "", "", p, (long)sum, true); r.Change(Fixed, Fixed); } }
        // Hash64 of the whole file that PathOf gives, 0 = not known
        public ulong SumOf(Rec r) { long v, w; lock (gate) { if (r.Kind == Kind.Clash) return 0; if (edited.Get(r.Sop, out v, out w)) return (ulong)w; if (overs.Get(r.Sop, out v, out w) && v == Print(r)) return (ulong)w; } return r.Is(Rec.Mended) ? Fixes.SumOf(r) : 0; }
        // Reads the whole file and compares it: 1 = right, 0 = wrong, -1 = not known. Throws DmException when it cannot be read
        public int CheckFile(Rec r, string path)
        {
            ulong want = SumOf(r); if (want == 0) return -1; int e; Hash64 h = new Hash64(); byte[] b = new byte[1 << 18]; using (SafeFileHandle f = Win.OpenRead(path, out e)) { if (f.IsInvalid) throw new DmException(Win.Text(e) + ": " + path, e); int n; while ((n = Win.Read(f, b, 0, b.Length)) > 0) h.Add(b, 0, n); } return h.Value == want ? 1 : 0;
        }
        // While Anonymise is on, no page may take the original of an image instead of its anonymised copy. Files with the same ID as another image, and duplicates, never have a copy of their own
        public bool Exposed(Rec r) { return hiding != 0 && (r.Need || !r.Changed || r.Kind == Kind.Clash); }
        // The file to send: the corrected copy if there is one. Copies are found by the image ID, so another image with the same ID never gets the copy. Throws DmException when the image was corrected but the copy is away, because the original has the old values
        public string PathOf(Rec r, string root)
        {
            long i; string to; if (r.Kind == Kind.Clash) return r.Path; lock (gate) { if (!edited.Get(r.Sop, out i)) return r.Path; to = roots[(int)((ulong)i >> 48)]; }
            string p = to.Length == 0 ? "" : Win.Join(to, EditJob.Rel(root, r.Path)); if (p.Length > 0 && Win.Exists(p)) return p; string q = Saved(r.Sop); if (q.Length > 0 && q != p && Same(q, r.Sop)) return q;
            if (p.EndsWith(".dcm", StringComparison.OrdinalIgnoreCase) && Same(p.Substring(0, p.Length - 4), r.Sop)) return p.Substring(0, p.Length - 4);   // .dcm was added to the original afterwards
            throw new DmException("The corrected copy is missing: " + (q.Length > 0 ? q : p));
        }
        static bool Same(string p, Key sop) { if (!Win.Exists(p)) return false; Head h = new Head(); return h.Load(p) == Kind.Ok && Scanner.SopOf(h).Equals(sop); }
        // Where the copy was put. Only needed when it is not where it should be, so it is looked up in the file
        string Saved(Key k)
        {
            lock (gate) { if (paths == null) { elog.Write(false); KeyMap to = new KeyMap(true); elog.Read(delegate(char op, Key x, string a, string b, long at, long n, long m) { if (HasCopy(op) && b.Length > 0) to.Set(x, at); else if (HasCopy(op) || op == 'O') to.Remove(x); }); paths = to; } long i; return paths.Get(k, out i) ? elog.PathAt(i) : ""; }
        }
        static bool HasCopy(char op) { return op == 'C' || op == 'M' || op == 'G'; }
        // The typed values first, then their length in the list of corrections, so a power failure never gives a false alarm
        bool SaveTyped(bool hard) { bool y = Typed.Write(hard); long n = Typed.OnDisk; lock (gate) if (!Typed.Broken && n > 0 && (n != typedLen || !Typed.Id.Equals(typedId))) { Begin(); typedId = Typed.Id; typedLen = n; elog.Add('Y', typedId, "", "", n, true); } return y; }
        bool Save(bool hard) { lock (all) { lock (gate) if (closed) return false; bool h = Fixes.Write(hard) & SaveTyped(hard), a = log.Write(hard), b = elog.Write(hard); lock (gate) if (!closed) Tell(); return a && b && h; } }
        public void Flush() { if (Rep != null) Rep.Write(false); Save(false); }
        // True when everything is on the disk itself
        public bool Safe() { bool r = Rep == null || Rep.Write(true); return Save(true) && r; }
        public void Dispose() { t.Dispose(); lock (gate) { if (closed) return; closed = true; } if (Rep != null) Rep.Dispose(); lock (all) { SaveTyped(true); elog.Write(true); lock (gate) Tell(); log.Dispose(); elog.Dispose(); Typed.Dispose(); Fixes.Dispose(); } }
    }
}
