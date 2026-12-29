namespace Dm
{
    // All tags of an image, small. Images of a series have nearly the same tags, so the first one is kept whole and the others only have what differs from it.
    // The bytes are the ones of the file, so what reads a file can read this too. Never the image itself, and long values are cut
    public sealed class TagCoder
    {
        public const int Long = 1024, LongSeq = 32768;
        public sealed class Base { public Key K; public byte[] B; public uint[] Tag; public int[] At; }   // At: where each element starts, and the end
        readonly Dictionary<Key, Base> bases = new Dictionary<Key, Base>(); readonly object gate = new object(); [ThreadStatic] static byte[] buf; [ThreadStatic] static byte[] outBuf;
        // Called once for each new base, before anything uses it
        public Action<Key, byte[]> OnBase;

        static bool Text(ushort vr) { switch (vr) { case 0x4145: case 0x4153: case 0x4353: case 0x4441: case 0x4453: case 0x4454: case 0x4953: case 0x4C4F: case 0x4C54: case 0x504E: case 0x5348: case 0x5354: case 0x544D: case 0x5543: case 0x5549: case 0x5552: case 0x5554: return true; } return false; }
        static void Need(ref byte[] b, int n) { if (b == null) b = new byte[Math.Max(65536, n)]; else if (b.Length < n) Array.Resize(ref b, Math.Max(n, b.Length * 2)); }
        // The elements one after another, with long values cut. Elements: tag and start of each
        static int Plain(Head h, List<uint> tags, List<int> at, List<KeyValuePair<uint, long>> cut)
        {
            int n = 0; for (int i = 0; i < h.Count; i++)
            {
                El e = h.E[i]; if (e.Tag >= 0x7FE00000) break; tags.Add(e.Tag); at.Add(n); int all = e.End - e.Pos, len = e.End - e.Val; bool seq = e.Vr == 0x5351 || e.Len == 0xFFFFFFFF;
                if (len <= Long || seq && len <= LongSeq) { Need(ref buf, n + all); Buffer.BlockCopy(h.B, e.Pos, buf, n, all); n += all; continue; }
                int head = e.Val - e.Pos, keep = Text(e.Vr) ? Long : 0; cut.Add(new KeyValuePair<uint, long>(e.Tag, len)); Need(ref buf, n + head + keep); Buffer.BlockCopy(h.B, e.Pos, buf, n, head + keep);
                int l = head == 12 ? n + 8 : head == 8 && h.Explicit || e.Tag >> 16 == 2 ? n + 6 : n + 4, w = l == n + 6 ? 2 : 4; for (int k = 0; k < w; k++) buf[l + (h.Big ? w - 1 - k : k)] = (byte)(keep >> 8 * k); n += head + keep;
            }
            at.Add(n); return n;
        }
        static void Var(byte[] b, ref int p, uint v) { while (v > 127) { b[p++] = (byte)(v | 128); v >>= 7; } b[p++] = (byte)v; }
        static uint Var(byte[] b, ref int p) { uint v = 0; for (int s = 0; ; s += 7) { if (p >= b.Length || s > 28) throw new DmException("The saved tags are damaged"); byte x = b[p++]; v |= (uint)(x & 127) << s; if (x < 128) return v; } }
        // The first byte: 0 = as it is, 1 = compressed. To start a compressor costs more than all the rest, so small ones are left as they are
        public static byte[] Raw(byte[] b, int n) { byte[] r = new byte[n + 1]; Buffer.BlockCopy(b, 0, r, 1, n); return r; }
        // What the scan left as it was is compressed on its way to the database
        public static byte[] Press(byte[] b) { if (b.Length < 129 || b[0] != 0) return b; byte[] r = new byte[b.Length - 1]; Buffer.BlockCopy(b, 1, r, 0, r.Length); return Zip(r, r.Length); }
        public bool Later;   // the scan does not wait for the compressor
        public static byte[] Zip(byte[] b, int n) { if (n < 128) return Raw(b, n); using (MemoryStream m = new MemoryStream(n / 2 + 64)) { m.WriteByte(1); using (DeflateStream d = new DeflateStream(m, CompressionLevel.Fastest, true)) d.Write(b, 0, n); if (m.Length < n + 1) return m.ToArray(); } return Raw(b, n); }
        public static byte[] Unzip(byte[] b) { if (b == null || b.Length == 0) return new byte[0]; if (b[0] == 0) { byte[] r = new byte[b.Length - 1]; Buffer.BlockCopy(b, 1, r, 0, r.Length); return r; } using (MemoryStream m = new MemoryStream(b, 1, b.Length - 1)) using (DeflateStream d = new DeflateStream(m, CompressionMode.Decompress)) using (MemoryStream o = new MemoryStream()) { d.CopyTo(o); return o.ToArray(); } }

        // null when the tags cannot be kept: compressed as a whole, or not understood
        public byte[] Pack(Head h, out Key of)
        {
            of = new Key(); if (h.Deflated || h.Count == 0 || h.Unordered || h.Guessed) return null; List<uint> tags = new List<uint>(h.Count); List<int> at = new List<int>(h.Count + 1); List<KeyValuePair<uint, long>> cut = new List<KeyValuePair<uint, long>>(); int n = Plain(h, tags, at, cut); if (n == 0) return null;
            Key s = SqlTab.KeyOf(h.Str(0x0020000E), h.Str(0x0020000D), h.Ts, h.HasMeta ? "1" : "0", h.Explicit ? "1" : "0"); Base b;
            lock (gate)
            {
                if (!bases.TryGetValue(s, out b)) { b = new Base(); b.B = new byte[n]; Buffer.BlockCopy(buf, 0, b.B, 0, n); b.Tag = tags.ToArray(); b.At = at.ToArray(); b.K = Key.New(); b.K.Add(b.B, 0, n); if (OnBase != null) OnBase(b.K, Later ? Raw(b.B, n) : Zip(b.B, n)); if (bases.Count >= 1000) bases.Clear(); bases[s] = b; }
            }
            of = b.K; Need(ref outBuf, n + tags.Count * 15 + cut.Count * 12 + 64); byte[] o = outBuf; int p = 0; o[p++] = (byte)(h.HasMeta ? 1 : 0); Var(o, ref p, (uint)cut.Count); foreach (KeyValuePair<uint, long> c in cut) { Var(o, ref p, c.Key); Var(o, ref p, (uint)c.Value); }
            // Again and again: take so many bytes of the base, jump over so many, then so many new bytes
            int i = 0, j = 0, done = 0; while (i < tags.Count || j < b.Tag.Length)
            {
                int from = b.At[j]; while (i < tags.Count && j < b.Tag.Length && tags[i] == b.Tag[j] && Same(buf, at[i], at[i + 1], b.B, b.At[j], b.At[j + 1])) { i++; j++; }
                int take = b.At[j] - from, jump = b.At[j], fresh = i < tags.Count ? at[i] : n; while (i < tags.Count || j < b.Tag.Length)
                {
                    if (i < tags.Count && j < b.Tag.Length && tags[i] == b.Tag[j]) { if (Same(buf, at[i], at[i + 1], b.B, b.At[j], b.At[j + 1])) break; i++; j++; } else if (j >= b.Tag.Length || i < tags.Count && tags[i] < b.Tag[j]) i++; else j++;
                }
                int more = (i < tags.Count ? at[i] : n) - fresh; Var(o, ref p, (uint)take); Var(o, ref p, (uint)(b.At[j] - jump)); Var(o, ref p, (uint)more); Need(ref outBuf, p + more + 64 + (tags.Count - i) * 15 + n - fresh); o = outBuf; Buffer.BlockCopy(buf, fresh, o, p, more); p += more; done++;
            }
            return Later ? Raw(o, p) : Zip(o, p);
        }
        static bool Same(byte[] a, int p, int e, byte[] b, int q, int f) { if (e - p != f - q) return false; for (; p < e; p++, q++) if (a[p] != b[q]) return false; return true; }

        // Back to bytes that Head can load. cut: tags with values that are not whole, and how long they were
        public static byte[] Open(byte[] whole, byte[] body, Dictionary<uint, long> cut)
        {
            byte[] d = Unzip(body); int p = 0; if (d.Length < 2) throw new DmException("The saved tags are damaged"); bool meta = (d[p++] & 1) != 0; uint n = Var(d, ref p); while (n-- > 0) { uint t = Var(d, ref p), l = Var(d, ref p); if (cut != null) cut[t] = l; }
            using (MemoryStream o = new MemoryStream(whole.Length + 256)) { if (meta) { o.Write(new byte[128], 0, 128); o.WriteByte(0x44); o.WriteByte(0x49); o.WriteByte(0x43); o.WriteByte(0x4D); } int q = 0; while (p < d.Length) { int take = (int)Var(d, ref p), jump = (int)Var(d, ref p), more = (int)Var(d, ref p); if (take < 0 || jump < 0 || more < 0 || take > whole.Length - q || jump > whole.Length - q - take || more > d.Length - p) throw new DmException("The saved tags are damaged"); o.Write(whole, q, take); q += take + jump; o.Write(d, p, more); p += more; } return o.ToArray(); }
        }
    }

    // What the scan tells, on its way to the database. A file, so nothing waits and nothing is lost. The parts: length, sum, kind, key, base, size, time, body
    public sealed class TagLog
    {
        public readonly string File; readonly object io = new object(); readonly ConcurrentQueue<byte[]> q = new ConcurrentQueue<byte[]>(); long waiting; public long Lost; public TagLog(string file) { File = file; }
        static uint Sum(byte[] b, int p, int n) { uint h = 2166136261; for (int i = p; i < p + n; i++) h = (h ^ b[i]) * 16777619; return h; }
        static void Put(byte[] b, int p, ulong v, int n) { for (int i = 0; i < n; i++) b[p + i] = (byte)(v >> 8 * i); }
        public void Add(char kind, Key k, Key of, long size, long time, byte[] body) { byte[] b = new byte[57 + body.Length]; Put(b, 0, (ulong)b.Length, 4); b[8] = (byte)kind; Put(b, 9, k.A, 8); Put(b, 17, k.B, 8); Put(b, 25, of.A, 8); Put(b, 33, of.B, 8); Put(b, 41, (ulong)size, 8); Put(b, 49, (ulong)time, 8); Buffer.BlockCopy(body, 0, b, 57, body.Length); Put(b, 4, Sum(b, 8, b.Length - 8), 4); q.Enqueue(b); if (Interlocked.Add(ref waiting, b.Length) > 32 << 20) Save(); }
        public void Save() { if (q.IsEmpty) return; lock (io) { try { using (FileStream f = new FileStream(File, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 1 << 20)) { byte[] b; while (q.TryDequeue(out b)) { Interlocked.Add(ref waiting, -b.Length); f.Write(b, 0, b.Length); } } } catch (Exception) { byte[] b; while (q.TryDequeue(out b)) { Interlocked.Add(ref waiting, -b.Length); Lost++; } } } }   // what is lost here is read from the files later
        public delegate void Part(char kind, Key k, Key of, long size, long time, byte[] body);
        // The place after the last part that was read. -1: the rest cannot be understood
        public long Read(long from, int parts, Part on)
        {
            if (!System.IO.File.Exists(File)) return from; using (FileStream f = new FileStream(File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20))
            {
                if (from > f.Length) return -1; f.Position = from; byte[] h = new byte[8]; long all = 0; while (parts > 0 && all < 16 << 20) { if (Get(f, h, 8) < 8) break; int n = BitConverter.ToInt32(h, 0); if (n < 57 || n > 256 << 20) return -1; if (from + n > f.Length) break; byte[] b = new byte[n]; Buffer.BlockCopy(h, 0, b, 0, 8); Fill(f, b); if (Sum(b, 8, n - 8) != BitConverter.ToUInt32(b, 4)) return -1; Key k, o; k.A = BitConverter.ToUInt64(b, 9); k.B = BitConverter.ToUInt64(b, 17); o.A = BitConverter.ToUInt64(b, 25); o.B = BitConverter.ToUInt64(b, 33); byte[] d = new byte[n - 57]; Buffer.BlockCopy(b, 57, d, 0, d.Length); on((char)b[8], k, o, BitConverter.ToInt64(b, 41), BitConverter.ToInt64(b, 49), d); from += n; all += n; parts--; } return from;
            }
        }
        static int Get(Stream f, byte[] b, int n) { int a = 0, k; while (a < n && (k = f.Read(b, a, n - a)) > 0) a += k; return a; } static void Fill(Stream f, byte[] b) { int a = 8, k; while (a < b.Length && (k = f.Read(b, a, b.Length - a)) > 0) a += k; }
        // Everything is in the database: the file starts again from nothing
        public bool Clear(long read) { lock (io) { try { if (!q.IsEmpty || !System.IO.File.Exists(File) || new FileInfo(File).Length > read) return false; System.IO.File.Delete(File); return true; } catch (IOException) { return false; } } }
    }

    // Reads the saved tags of images. An image whose file has another size or date than when the tags were read is left out
    public sealed class TagReader : IDisposable
    {
        readonly SqlStore db; readonly int arch; readonly string root; readonly Dictionary<Key, byte[]> bases = new Dictionary<Key, byte[]>(); readonly Head h = new Head(); public bool Any;
        // null when the archive is not in the database, or has no tags there
        public static TagReader Of(SqlAt at, string home, string root)
        {
            string f = Win.Join(home, "sql-home.txt"); if (!File.Exists(f)) return null; string[] p = File.ReadAllText(f).Split('\t'); if (p.Length < 3) return null; SqlStore s = SqlStore.Make(at); try { s.Open(); SqlArchive a = s.Archives().Find(delegate(SqlArchive x) { return x.Id == p[2]; }); if (a != null) return new TagReader(s, a.No, root); s.Dispose(); return null; } catch (Exception) { s.Dispose(); throw; }
        }
        public TagReader(SqlStore db, int arch, string root) { this.db = db; this.arch = arch; this.root = root; }
        public delegate void Found(Rec r, Head h, Dictionary<uint, long> cut);
        // The same Head is used for every image. Returns those that were not there, and those that could not be read
        public List<Rec> Read(IList<Rec> files, Found on)
        {
            List<Rec> no = new List<Rec>(); for (int at = 0; at < files.Count; at += 200)
            {
                int n = Math.Min(200, files.Count - at); List<Key> keys = new List<Key>(n); Dictionary<Key, SqlRow> got = new Dictionary<Key, SqlRow>(); Key[] own = new Key[n]; for (int i = 0; i < n; i++) keys.Add(own[i] = SqlFollow.KeyOf(root, files[at + i])); db.Get(SqlTab.Tags, arch, 0, keys, delegate(SqlRow r) { got[r.K] = r; });
                HashSet<Key> need = new HashSet<Key>(); foreach (SqlRow r in got.Values) { Key b = r.KeyAt(0); if (!bases.ContainsKey(b)) need.Add(b); } if (need.Count > 0) { if (bases.Count > 2000) { bases.Clear(); need.Clear(); foreach (SqlRow r in got.Values) need.Add(r.KeyAt(0)); } db.Get(SqlTab.TagBases, arch, 0, need.ToList(), delegate(SqlRow r) { bases[r.K] = TagCoder.Unzip(r[0] as byte[]); }); }
                for (int i = 0; i < n; i++) { Rec f = files[at + i]; SqlRow r; byte[] b; if (!got.TryGetValue(own[i], out r) || r.Num(1) != f.Size || r.Num(2) != f.Time || !bases.TryGetValue(r.KeyAt(0), out b)) { no.Add(f); continue; } Dictionary<uint, long> cut = new Dictionary<uint, long>(); try { byte[] x = TagCoder.Open(b, r[3] as byte[], cut); if (h.Load(x, x.Length) != Kind.Ok) { no.Add(f); continue; } } catch (DmException) { no.Add(f); continue; } on(f, h, cut); }
            } return no;
        }
        public void Dispose() { db.Dispose(); }
    }

    // Where the saved tags of an archive are. The one who reads them opens the database on its own thread
    public sealed class TagAsk
    {
        readonly SqlAt at; readonly string home, root; public TagAsk(SqlAt at, string home, string root) { this.at = at; this.home = home; this.root = root; }
        // null when there is nothing to read. Then the files are read
        public TagReader Open() { try { return TagReader.Of(at, home, root); } catch (Exception) { return null; } }
    }
    // The saved tags of a long list, for a job with many threads. They are fetched some hundred at a time, in the order of the list
    public sealed class SavedTags : IDisposable
    {
        readonly TagReader db; readonly IList<Rec> files; readonly Dictionary<Rec, SavedTag> had = new Dictionary<Rec, SavedTag>(); int next; bool gone; public long Used;
        sealed class SavedTag { public byte[] B; public Dictionary<uint, long> Cut; }
        SavedTags(TagReader db, IList<Rec> files) { this.db = db; this.files = files; }
        public static SavedTags Open(TagAsk a, IList<Rec> files) { TagReader r = a == null || files == null ? null : a.Open(); return r == null ? null : new SavedTags(r, files); }
        // False: read the file. That is so when nothing is saved, when the file is another one now, and when one of these tags was too long to save
        public bool Load(Rec r, Head h, IEnumerable<uint> need)
        {
            SavedTag t; lock (had) { if (gone) return false; try { for (int i = 0; i < 8 && !had.ContainsKey(r) && next < files.Count; i++) { if (had.Count > 20000) had.Clear(); List<Rec> l = new List<Rec>(); while (next < files.Count && l.Count < 400) l.Add(files[next++]); Fetch(l); } if (!had.ContainsKey(r)) { List<Rec> one = new List<Rec>(); one.Add(r); Fetch(one); } } catch (Exception) { gone = true; had.Clear(); return false; } t = had[r]; had.Remove(r); }
            if (t.B == null) return false; foreach (uint x in need) if (t.Cut.ContainsKey(x)) return false; if (h.Load(t.B, t.B.Length) != Kind.Ok) return false; Interlocked.Increment(ref Used); return true;
        }
        void Fetch(List<Rec> l) { foreach (Rec r in l) had[r] = new SavedTag(); db.Read(l, delegate(Rec r, Head h, Dictionary<uint, long> cut) { SavedTag t = had[r]; t.B = new byte[h.N]; Buffer.BlockCopy(h.B, 0, t.B, 0, h.N); t.Cut = cut; }); }
        public void Dispose() { lock (had) { gone = true; db.Dispose(); } }
    }

    // One study that was found in the database
    public sealed class SqlHit { public int ArchiveNo; public string Archive { get; set; } public string Patient { get; set; } public string PatientId { get; set; } public string Date { get; set; } public string Modality { get; set; } public string Study { get; set; } public string Clinic { get; set; } public string StudyUid { get; set; } public string Accession { get; set; } public long Images { get; set; } }
    // Searches in names, numbers, dates, clinics and descriptions of all archives in the database. Every word must be there, in any order. Capitals do not matter
    public static class SqlFind
    {
        static readonly string[] fields = { "PatientName", "PatientId", "AccessionNumber", "StudyDate", "Modality", "Institution", "StudyDescription", "SeriesDescription", "StudyUid" };
        public static string[] Words(string text) { return text.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Take(8).ToArray(); }
        static string Like(string w) { return "%" + w.Replace("~", "~~").Replace("%", "~%").Replace("_", "~_").Replace("[", "~[") + "%"; }
        // values gets what belongs to the marks @w0, @w1 and so on
        public static string Sql(string[] words, int archive, int most, bool lite, List<object> values)
        {
            string d = lite ? "" : "dicom.", plus = lite ? " || ' ' || " : " + N' ' + ", t = string.Join(plus, fields.Select(delegate(string f) { return "s." + f; })) + plus + "COALESCE(c.Clinic, '')" + plus + "COALESCE(s.Place, '')"; if (!lite) t = "(" + t + ") COLLATE Latin1_General_100_CI_AI"; else t = "(" + t + ")";
            StringBuilder b = new StringBuilder("SELECT " + (lite ? "" : "TOP (" + most + ") ") + "s.ArchiveNo, MIN(a.Root), MIN(s.PatientName), MIN(s.PatientId), MIN(s.StudyDate), MIN(s.Modality), MIN(s.StudyDescription), MIN(COALESCE(NULLIF(c.Clinic, ''), s.Place)), s.StudyUid, MIN(s.AccessionNumber), SUM(s.Images) FROM " + d + "Sets AS s INNER JOIN " + d + "Archives AS a ON a.ArchiveNo = s.ArchiveNo LEFT JOIN " + d + "ClinicNames AS c ON c.ArchiveNo = s.ArchiveNo AND c.K = s.ClinicKey WHERE s.StudyUid <> '' AND s.Images > 0");
            if (archive > 0) b.Append(" AND s.ArchiveNo = " + archive);
            foreach (string w in words) { string[] l = lite ? new string[] { w, w.ToUpperInvariant(), w.ToLowerInvariant() }.Distinct().ToArray() : new string[] { w }; b.Append(" AND ("); for (int i = 0; i < l.Length; i++) { b.Append((i > 0 ? " OR " : "") + t + " LIKE @w" + values.Count + " ESCAPE '~'"); values.Add(Like(l[i])); } b.Append(")"); }
            return b.Append(" GROUP BY s.ArchiveNo, s.StudyUid ORDER BY MIN(s.StudyDate) DESC, s.StudyUid" + (lite ? " LIMIT " + most : "")).ToString();
        }
        public static SqlHit Hit(object[] v) { SqlHit h = new SqlHit(); h.ArchiveNo = Convert.ToInt32(v[0], CultureInfo.InvariantCulture); h.Archive = v[1] as string ?? ""; h.Patient = v[2] as string ?? ""; h.PatientId = v[3] as string ?? ""; h.Date = v[4] as string ?? ""; h.Modality = v[5] as string ?? ""; h.Study = v[6] as string ?? ""; h.Clinic = v[7] as string ?? ""; h.StudyUid = v[8] as string ?? ""; h.Accession = v[9] as string ?? ""; h.Images = Convert.ToInt64(v[10], CultureInfo.InvariantCulture); return h; }
    }
    // Search for the window: Rows, newest study first. Text: words. Archive 0 = all archives in the database
    public sealed class SqlFindJob : Job { readonly SqlAt at; readonly string text; readonly int archive, most; public List<SqlHit> Rows = new List<SqlHit>(); public SqlFindJob(SqlAt at, string text, int archive, int most) { this.at = at; this.text = text; this.archive = archive; this.most = most; Title = "Searching the database"; } protected override void Run() { string[] w = SqlFind.Words(text); if (w.Length == 0) return; try { using (SqlStore s = SqlStore.Make(at)) { s.Open(); Rows = s.Find(w, archive, most); } } catch (DmException) { throw; } catch (Exception e) { throw new DmException(SqlNet.Say(e)); } } }
}
