namespace Dm
{
    using System.Collections;
    using System.Data.Common;

    // A database in memory. Several computers may use the same one
    public sealed class FakeDb
    {
        internal sealed class Cell { public object[] V; public long H, Rv; public int By; } internal readonly Dictionary<string, Dictionary<Key, Cell>> T = new Dictionary<string, Dictionary<Key, Cell>>(StringComparer.Ordinal); internal readonly List<string> Pcs = new List<string>(), PcNames = new List<string>(); internal readonly List<SqlArchive> Arch = new List<SqlArchive>(); internal readonly List<Key> Roots = new List<Key>(), PacsKeys = new List<Key>(); internal readonly Dictionary<string, SqlCursor> Cur = new Dictionary<string, SqlCursor>(StringComparer.Ordinal); internal readonly Dictionary<int, DateTime> Beat = new Dictionary<int, DateTime>(); internal long Rv; public long Writes, Changed;
        public SqlStore New() { return new FakeStore(this); }
        public void Age(int archive, int seconds) { lock (this) Beat[archive] = DateTime.UtcNow.AddSeconds(-seconds); }
    }
    sealed class FakeStore : SqlStore
    {
        readonly FakeDb d; public FakeStore(FakeDb d) { this.d = d; } public override void Open() { } public override void Dispose() { }
        public override int Computer(string id, string name, string user) { lock (d) { int i = d.Pcs.IndexOf(id); if (i < 0) { d.Pcs.Add(id); d.PcNames.Add(name); i = d.Pcs.Count - 1; } return i + 1; } }
        SqlArchive Copy(SqlArchive a) { SqlArchive b = new SqlArchive(); DateTime t; b.No = a.No; b.Id = a.Id; b.Root = a.Root; b.HolderNo = a.HolderNo; b.Quiet = d.Beat.TryGetValue(a.No, out t) ? (int)(DateTime.UtcNow - t).TotalSeconds : int.MaxValue; b.Holder = a.HolderNo > 0 && b.Quiet <= Expire ? d.PcNames[a.HolderNo - 1] : ""; b.Scanned = a.Scanned; b.Full = a.Full; b.Files = a.Files; b.Images = a.Images; b.Bytes = a.Bytes; return b; }
        public override SqlArchive Archive(string id, Key root, string path, int me) { lock (d) { foreach (SqlArchive a in d.Arch) if (a.Id == id) return Copy(a); int i = d.Roots.IndexOf(root); if (i < 0) { SqlArchive a = new SqlArchive(); a.Id = Guid.NewGuid().ToString("N"); a.Root = path; a.No = d.Arch.Count + 1; d.Arch.Add(a); d.Roots.Add(root); i = a.No - 1; } return Copy(d.Arch[i]); } }
        public override List<SqlArchive> Archives() { lock (d) return d.Arch.Select(delegate(SqlArchive a) { return Copy(a); }).ToList(); }
        public override int Pacs(int archive, Key k, string name, string at) { lock (d) { int i = d.PacsKeys.IndexOf(k); if (i < 0) { d.PacsKeys.Add(k); i = d.PacsKeys.Count - 1; } return i + 1; } }
        public override bool Take(int archive, int me, bool force, out SqlArchive has) { lock (d) { SqlArchive a = d.Arch[archive - 1]; DateTime t; bool old = !d.Beat.TryGetValue(archive, out t) || (DateTime.UtcNow - t).TotalSeconds > Expire, y = a.HolderNo == 0 || a.HolderNo == me || force || old; if (y) { a.HolderNo = me; d.Beat[archive] = DateTime.UtcNow; } has = Copy(a); return y; } }
        public override void Leave(int archive, int me) { lock (d) if (d.Arch[archive - 1].HolderNo == me) d.Arch[archive - 1].HolderNo = 0; }
        public override Dictionary<string, SqlCursor> Cursors(int archive, int me) { lock (d) { string s = archive + "|" + me + "|"; Dictionary<string, SqlCursor> o = new Dictionary<string, SqlCursor>(); foreach (KeyValuePair<string, SqlCursor> k in d.Cur) if (k.Key.StartsWith(s)) o[k.Key.Substring(s.Length)] = k.Value; return o; } }
        public override long Now() { lock (d) return d.Rv; }
        static string Name(SqlTab t, int a, int p) { return t.Name + "|" + a + "|" + (t.Pacs ? p : 0); } Dictionary<Key, FakeDb.Cell> Get(SqlTab t, int a, int p) { Dictionary<Key, FakeDb.Cell> x; string n = Name(t, a, p); if (!d.T.TryGetValue(n, out x)) d.T[n] = x = new Dictionary<Key, FakeDb.Cell>(); return x; }
        public override void Keys(SqlTab t, int a, int p, Action<Key, long> on) { KeyValuePair<Key, FakeDb.Cell>[] l; lock (d) l = Get(t, a, p).ToArray(); foreach (KeyValuePair<Key, FakeDb.Cell> k in l) on(k.Key, k.Value.H); }
        public override void Read(SqlTab t, int a, int p, long after, int notBy, Action<SqlRow> on) { List<SqlRow> l = new List<SqlRow>(); lock (d) foreach (KeyValuePair<Key, FakeDb.Cell> k in Get(t, a, p)) if (k.Value.Rv > after && k.Value.By != notBy) { SqlRow r = new SqlRow(); r.K = k.Key; r.V = (object[])k.Value.V.Clone(); r.H = k.Value.H; l.Add(r); } foreach (SqlRow r in l) on(r); }
        public override void Get(SqlTab t, int a, int p, IList<Key> keys, Action<SqlRow> on) { HashSet<Key> k = new HashSet<Key>(keys); Read(t, a, p, 0, 0, delegate(SqlRow r) { if (k.Contains(r.K)) on(r); }); } public override List<SqlHit> Find(string[] words, int archive, int most) { throw new NotSupportedException(); }
        public override void Write(SqlTab t, int a, int p, int me, List<SqlRow> rows, List<Key> gone, string cursor, SqlCursor to)
        {
            lock (d)
            {
                if (d.Arch[a - 1].HolderNo != me) throw new SqlLost(); d.Beat[a] = DateTime.UtcNow; d.Writes++; Dictionary<Key, FakeDb.Cell> x = Get(t, a, p); HashSet<Key> once = new HashSet<Key>(); if (rows != null) foreach (SqlRow r in rows) if (!once.Add(r.K)) throw new InvalidDataException("The same key twice in " + t.Name);
                if (rows != null) foreach (SqlRow r in rows) { if (r.V.Length != t.Cols.Length) throw new InvalidDataException("Columns"); FakeDb.Cell c; if (!x.TryGetValue(r.K, out c)) x[r.K] = c = new FakeDb.Cell(); else if (c.H == r.H) continue; object[] v = (object[])r.V.Clone(); if (c.V != null) for (int i = 0; i < v.Length; i++) if (t.Late(i) && v[i] == null) v[i] = c.V[i]; c.V = v; c.H = r.H; c.By = me; c.Rv = ++d.Rv; d.Changed++; }
                if (gone != null) foreach (Key k in gone) x.Remove(k); if (cursor != null) { SqlCursor n = new SqlCursor(); n.Pos = to.Pos; n.Mark = to.Mark; d.Cur[a + "|" + me + "|" + cursor] = n; }
            }
        }
        public override void Stamp(int archive, int me, long scanned, bool full, long files, long images, long bytes) { lock (d) { SqlArchive a = d.Arch[archive - 1]; if (a.HolderNo != me) throw new SqlLost(); a.Scanned = scanned; a.Full = full; a.Files = files; a.Images = images; a.Bytes = bytes; } }
    }

    // A server that can be slow, away, or lost in the middle. Works on top of the database in memory and of a real server
    public sealed class SqlFault { public volatile bool Gone; public volatile int Slow; public int Before, After; public int Opened, Lost; internal static bool Hit(ref int n) { return n > 0 && Interlocked.Decrement(ref n) == 0; } public SqlStore Wrap(SqlStore s) { return new FaultStore(this, s); } }
    sealed class FaultStore : SqlStore
    {
        readonly SqlFault f; readonly SqlStore s; bool dead; public FaultStore(SqlFault f, SqlStore s) { this.f = f; this.s = s; }
        void Look() { if (dead || f.Gone) { dead = true; throw new IOException("away"); } if (f.Slow > 0) Thread.Sleep(f.Slow); } void Die() { dead = true; Interlocked.Increment(ref f.Lost); s.Dispose(); throw new IOException("lost"); }
        public override void Open() { Look(); Interlocked.Increment(ref f.Opened); s.Open(); } public override void Dispose() { s.Dispose(); } public override int Computer(string id, string name, string user) { Look(); return s.Computer(id, name, user); } public override SqlArchive Archive(string id, Key root, string path, int me) { Look(); return s.Archive(id, root, path, me); } public override List<SqlArchive> Archives() { Look(); return s.Archives(); } public override int Pacs(int a, Key k, string n, string at) { Look(); return s.Pacs(a, k, n, at); } public override bool Take(int a, int me, bool force, out SqlArchive has) { Look(); return s.Take(a, me, force, out has); } public override void Leave(int a, int me) { Look(); s.Leave(a, me); } public override Dictionary<string, SqlCursor> Cursors(int a, int me) { Look(); return s.Cursors(a, me); } public override long Now() { Look(); return s.Now(); } public override void Keys(SqlTab t, int a, int p, Action<Key, long> on) { Look(); s.Keys(t, a, p, on); } public override void Read(SqlTab t, int a, int p, long after, int no, Action<SqlRow> on) { Look(); s.Read(t, a, p, after, no, on); } public override void Stamp(int a, int me, long sc, bool full, long n, long i, long b) { Look(); s.Stamp(a, me, sc, full, n, i, b); }
        public override void Write(SqlTab t, int a, int p, int me, List<SqlRow> rows, List<Key> gone, string cursor, SqlCursor at) { Look(); if (SqlFault.Hit(ref f.Before)) Die(); s.Write(t, a, p, me, rows, gone, cursor, at); if (SqlFault.Hit(ref f.After)) Die(); }
        public override void Get(SqlTab t, int a, int p, IList<Key> keys, Action<SqlRow> on) { Look(); s.Get(t, a, p, keys, on); } public override List<SqlHit> Find(string[] words, int archive, int most) { Look(); return s.Find(words, archive, most); }
    }

    // One computer with its own files, for the tests
    public sealed class SqlPc
    {
        public string Name, Home, Data, Root; public State St; public Catalog Cat; public SqlFollow F; readonly SqlFollow.Maker make; public string Target = "pacs"; public Dictionary<string, string> Links = new Dictionary<string, string>(StringComparer.Ordinal), Aes = new Dictionary<string, string>(StringComparer.Ordinal); public HashSet<string> Off = new HashSet<string>(StringComparer.Ordinal); public string Rules = ""; public Splits Parts = new Splits(); public bool All;
        public List<SqlPacs> Pacs = new List<SqlPacs>(); public SqlPc(string dir, string name, string root, Func<SqlStore> make) { Name = name; Data = Win.Join(dir, name); Home = Win.Join(Data, "data"); Directory.CreateDirectory(Home); Root = root; this.make = delegate() { return make(); }; foreach (string s in new string[] { "pacs", "other" }) { SqlPacs p = new SqlPacs(); p.Id = s; p.Name = "Test " + s; p.At = s + ".example.net|104|TEST"; Pacs.Add(p); } }
        public SqlFollow.Maker Maker { get { return make; } }
        public void Open() { Cat = Catalog.Load(Home); St = new State(Home, Target); if (Cat != null) St.Apply(Cat); }
        public void Follow() { F = new SqlFollow(make, Data, Home, Root, St, Cat, Pacs, Name); F.AllTags = All; F.Lists(new Dictionary<string, string>(Links), new Dictionary<string, string>(Aes), Off, Rules, Parts.Pack()); }
        // What the window does five times a second
        public void Beat() { Dictionary<string, string> l, a; HashSet<string> o; if (F != null && F.Took(out l, out a, out o)) { if (F.GotSplits != null) { Parts = Splits.Parse(Home, F.GotSplits, ""); F.GotSplits = null; Parts.Save(); if (Cat != null) Parts.Apply(Cat); } foreach (KeyValuePair<string, string> k in l) if (k.Value.Length > 0) Links[k.Key] = k.Value; else Links.Remove(k.Key); foreach (KeyValuePair<string, string> k in a) { if (k.Value.Length > 0) Aes[k.Key] = k.Value; else Aes.Remove(k.Key); if (o.Contains(k.Key)) Off.Add(k.Key); else Off.Remove(k.Key); } F.Lists(new Dictionary<string, string>(Links), new Dictionary<string, string>(Aes), Off, Rules, Parts.Pack()); F.Release(); } }
        public bool Until(Func<bool> f, int ms) { System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { Beat(); if (f()) return true; Thread.Sleep(20); } return false; }
        // Everything is copied. Asks twice, because something may just have been written
        public bool Done(int ms) { St.Flush(); int n = 0; long was = -1; return Until(delegate() { if (F.Phase == "follow" && F.Idle && F.Problem.Length == 0) { if (F.Last.Ticks != was) { was = F.Last.Ticks; n++; St.Flush(); } } else n = 0; return n > 3; }, ms); }
        public void Shut() { if (F != null) F.Dispose(); if (St != null) St.Dispose(); F = null; St = null; }
        public string Said() { string s, o = ""; while (F.Log.TryDequeue(out s)) o += s + "\n"; return o; }
        public void Send(int from, int n, string note) { for (int i = from; i < from + n && i < Cat.Files.Count; i++) if (Cat.Files[i].Ok && !Cat.Files[i].Dup) St.Sent(Cat.Files[i], note); }
        // A correction without a real copy on the disk
        public void Fix(int i, string copy) { Rec r = Cat.Files[i]; St.Typed.Set(r.Sop, "h00100010:Test " + i); St.Edited(r, "C:\\Copies of " + Name, copy, (ulong)(i + 77), true); }
    }

    // Where the tests keep their database: in memory, or a server
    public sealed class SqlWorld
    {
        public FakeDb Db; public SqlAt At; public SqlStore New() { return Db != null ? Db.New() : SqlStore.Make(At); } public SqlFollow.Maker Follower(SqlFault f) { return delegate() { return f.Wrap(New()); }; } public Func<SqlStore> Maker(SqlFault f) { return delegate() { return f.Wrap(New()); }; }
        public SqlPc Pc(string dir, string name, string root, SqlFault f) { return new SqlPc(dir, name, root, Maker(f)); } public string Same(SqlPc p) { using (SqlStore s = New()) return SqlCheck.Same(p, s); }
        public SqlArchive Of(SqlPc p) { using (SqlStore s = New()) { s.Open(); string id = File.ReadAllText(Win.Join(p.Home, "sql-home.txt")).Split((char)9)[2].Trim(); return s.Archives().Find(delegate(SqlArchive a) { return a.Id == id; }); } }
        public SqlFetch Fetch(SqlPc from, SqlPc to, string root) { return new SqlFetch(delegate() { return New(); }, Of(from).Id, to.Home, root); }
        // Rows of a question, each value as it is
        public static List<object[]> Ask(SqlAt at, string sql, params string[] split) { using (DbConnection c = SqlNet.New(at, 15)) { c.Open(); return Ask(c, sql); } }
        public static List<object[]> Ask(DbConnection c, string sql) { List<object[]> l = new List<object[]>(); using (DbCommand m = c.CreateCommand()) { m.CommandText = sql; m.CommandTimeout = 300; using (DbDataReader r = m.ExecuteReader()) do while (r.Read()) { object[] v = new object[r.FieldCount]; r.GetValues(v); l.Add(v); } while (r.NextResult()); } return l; }
        public static DbConnection Link(SqlAt at) { DbConnection c = SqlNet.New(at, 15); c.Open(); return c; }
        public bool Leased(SqlPc p) { return Of(p).HolderNo != 0; }
    }
    public static class SqlCheck
    {
        // A list of files that only exists in memory
        public static Catalog Make(string home, string root, int n, int perStudy, int seed)
        {
            Catalog c = new Catalog(); c.Root = root; c.Home = home; c.Scanned = DateTime.Now; string[] clinics = { "Clinic North", "clinic north", "Clinic North ", "V\u00c5RDCENTRAL \u00d6st", "\u65e5\u672c \u75c5\u9662", "O'Brien; DROP TABLE x --", "" }; Folder f = null; Meta m = null; Alike a = new Alike(); c.Files.Capacity = n; string start = root;
            for (int i = 0; i < n; i++)
            {
                if (i % perStudy == 0) { int s = i / perStudy; m = new Meta(); string uid = "1.2.826." + seed + "." + s; m.V = new string[] { "1.2.840.10008.1.2.1", "ISO_IR 192", "1.2.840.10008.5.1.4.1.1.4", "2024" + (1 + s % 12).ToString("00") + (1 + s % 28).ToString("00"), "A" + s, s % 3 == 0 ? "CT" : "MR", "Maker", clinics[s % clinics.Length], "ST" + s % 40, "Study " + s, "Series", "Test^Person " + s, "ID" + s, "19700101", "F", "", "", uid, uid + ".1" }; m.Tight(a); c.Metas.Add(m); f = new Folder(Win.Join(start, "P" + s / 100 + "\\S" + s)); }
                Rec r = new Rec(); r.D = f; r.Name = "IM" + i.ToString("0000000") + (i % 5 == 0 ? "" : ".dcm"); r.M = m; r.Size = 100000 + i % 5000; r.Time = 133500000000000000L + i * 10000000L; r.Sop = SqlTab.KeyOf(seed.ToString(), i.ToString()); r.Kind = Kind.Ok; c.Files.Add(r);
            }
            Catalog.Sort(c.Files); c.Count(); Directory.CreateDirectory(home); c.Save(); return c;
        }
        // Compares the database with what this computer knows. "" = the same
        public static string Same(SqlPc p, SqlStore s)
        {
            StringBuilder b = new StringBuilder(); s.Open(); string id = File.ReadAllText(Win.Join(p.Home, "sql-home.txt")).Split('\t')[2].Trim(); SqlArchive a = s.Archives().Find(delegate(SqlArchive x) { return x.Id == id; }); if (a == null) return "no archive"; SqlPacs q = p.Pacs.Find(delegate(SqlPacs x) { return x.Id == p.Target; }); int no = s.Pacs(a.No, SqlTab.KeyOf("", q.At.ToLowerInvariant()), q.Name, q.At);
            Dictionary<Key, SqlRow> st = Rows(s, SqlTab.Status, a.No, no), fx = Rows(s, SqlTab.Corrections, a.No, 0), fl = Rows(s, SqlTab.Files, a.No, 0); if (fl.Count != p.Cat.Files.Count) b.Append("files " + fl.Count + " <> " + p.Cat.Files.Count + "; "); long none = SqlTab.Status.Row(new Key(), (byte)0, 0L, null, null, null).H, noFix = SqlTab.Corrections.Row(new Key(), (byte)0, 0L, 0L, null, null, 0L, 0L, 0L, null).H; int d1 = 0, d2 = 0, d3 = 0, sent = 0;
            foreach (Rec r in p.Cat.Files) { SqlRow x; long h = p.St.StatusRow(r.Sop, null, null).H, g = p.St.FixRow(r.Sop, null).H; if ((st.TryGetValue(r.Sop, out x) ? x.H : none) != h) d1++; if (x != null && (x.Num(0) == 1 || x.Num(0) == 2)) sent++; if ((fx.TryGetValue(r.Sop, out x) ? x.H : noFix) != g) d2++; string rel = r.Dir.Length == p.Cat.Root.Length ? "" : r.Dir.Substring(p.Cat.Root.Length).TrimStart('\\'); if (!fl.TryGetValue(SqlTab.KeyOf(rel, r.Name), out x) || x.Text(3) != r.Name || x.Num(4) != r.Size || x.Num(5) != r.Time || !x.KeyAt(2).Equals(r.Sop)) d3++; }
            if (d1 > 0) b.Append(d1 + " statuses differ; "); if (d2 > 0) b.Append(d2 + " corrections differ; "); if (d3 > 0) b.Append(d3 + " files differ; "); if (a.Files != p.Cat.Files.Count) b.Append("stamp; "); return b.ToString();
        }
        public static long Proof(Rec r) { return State.ProofOf(r); }
        // Changes the content of a row and leaves its H, as when something else than the program has written in the database
        public static void Harm(SqlWorld w, int arch, SqlTab t, int pacs, Key k, int col, object v) { using (SqlStore s = w.New()) { s.Open(); int me = s.Computer("spoil", "S", "u"); SqlArchive h; s.Take(arch, me, true, out h); SqlRow r = null; s.Read(t, arch, pacs, 0, 0, delegate(SqlRow x) { if (x.K.Equals(k)) r = x; }); if (r == null) throw new Exception("no row in " + t.Name); r.V[col] = v; List<Key> g = new List<Key>(); g.Add(k); List<SqlRow> l = new List<SqlRow>(); l.Add(r); s.Write(t, arch, pacs, me, null, g, null, null); s.Write(t, arch, pacs, me, l, null, null, null); s.Leave(arch, me); } }
        public static void Spoil(SqlWorld w, int arch, bool gone) { using (SqlStore s = w.New()) { s.Open(); int me = s.Computer("spoil", "S", "u"); SqlArchive h; s.Take(arch, me, true, out h); List<Key> k = new List<Key>(); k.Add(SqlTab.KeyOf("splits")); List<SqlRow> r = new List<SqlRow>(); r.Add(SqlTab.Splits.Row(k[0], "split\tX\tstation\r\n")); s.Write(SqlTab.Splits, arch, 0, me, gone ? null : r, gone ? k : null, null, null); s.Leave(arch, me); } }
        // One thread writes and reads, another one closes at any moment
        public static string Closing(SqlWorld w, int times)
        {
            int cut = 0; Random n = new Random(3); for (int i = 0; i < times; i++)
            {
                SqlStore s = w.New(); s.Open(); int me = s.Computer("x", "X", "u"); SqlArchive a = s.Archive("", SqlTab.KeyOf("r"), "r", me), h; s.Take(a.No, me, true, out h); int k = i; Exception e = null;
                Thread t = new Thread(delegate() { try { for (int j = 0; ; j++) { List<SqlRow> l = new List<SqlRow>(); for (int q = 0; q < 300; q++) l.Add(SqlTab.ImageIds.Row(SqlTab.KeyOf("k" + q), "1.2." + k + "." + j + "." + q)); s.Write(SqlTab.ImageIds, a.No, 0, me, l, null, null, null); s.Read(SqlTab.ImageIds, a.No, 0, 0, 0, delegate(SqlRow r) { if (r.Text(0).Length < 5) throw new Exception("wrong"); }); } } catch (Exception x) { e = x; } });
                t.Start(); Thread.Sleep(n.Next(12)); s.Dispose(); t.Join(); if (e is DmException) cut++; else return "stopped by " + e;
            } return cut + " times";
        }
        // Compares the saved tags with the files, byte by byte
        public static string Tags(SqlWorld w, SqlPc p, int arch)
        {
            int same = 0; string bad = ""; SqlStore s = w.New(); s.Open(); using (TagReader t = new TagReader(s, arch, p.Root)) t.Read(p.Cat.Files.Where(delegate(Rec r) { return r.Ok && !r.Dup; }).ToList(), delegate(Rec r, Head h, Dictionary<uint, long> cut)
            {
                Head f = new Head(); f.Load(r.Path); int n = 0; while (n < f.Count && f.E[n].Tag < 0x7FE00000) n++; bool y = n == h.Count && f.Ts == h.Ts; for (int i = 0; i < n && y; i++) { El a = f.E[i], b = h.E[i]; y = a.Tag == b.Tag && a.Vr == b.Vr; if (cut.ContainsKey(a.Tag)) continue; y = y && a.End - a.Pos == b.End - b.Pos; for (int k = 0; y && k < a.End - a.Pos; k++) y = f.B[a.Pos + k] == h.B[b.Pos + k]; } if (y) same++; else if (bad.Length == 0) bad = ", different: " + r.Path + " " + n + " " + h.Count;
            }); return same + " the same" + bad;
        }
        public static Dictionary<Key, SqlRow> Rows(SqlStore s, SqlTab t, int a, int p) { Dictionary<Key, SqlRow> d = new Dictionary<Key, SqlRow>(); s.Read(t, a, p, 0, 0, delegate(SqlRow r) { d.Add(r.K, r); }); return d; }
        public static int Count(SqlStore s, SqlTab t, int a, int p) { s.Open(); int n = 0; s.Keys(t, a, p, delegate(Key k, long h) { n++; }); return n; }
        public static string SameList(Catalog a, Catalog b) { if (a.Files.Count != b.Files.Count) return "count"; int d = 0; for (int i = 0; i < a.Files.Count; i++) { Rec x = a.Files[i], y = b.Files[i]; if (x.Name != y.Name || x.Dir.Substring(a.Root.Length) != y.Dir.Substring(b.Root.Length) || x.Size != y.Size || x.Time != y.Time || !x.Sop.Equals(y.Sop) || x.Kind != y.Kind || x.Dup != y.Dup || x.Why != y.Why || (x.M == null) != (y.M == null) || x.M != null && !x.M.V.SequenceEqual(y.M.V)) d++; } return d == 0 ? "" : d + " differ"; }
        // Times: how long it takes to tell that n images are sent
        public static double Send(SqlPc p, int from, int n) { System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); double worst = 0, last = 0; for (int i = from; i < from + n; i++) { p.St.Sent(p.Cat.Files[i], "ok"); if ((i & 63) == 0) { double t = w.Elapsed.TotalMilliseconds; if (t - last > worst) worst = t - last; last = t; } } Worst = worst; return w.Elapsed.TotalMilliseconds; } public static double Worst;
    }

    // Sits between the program and the server, so the connection can be cut or go silent
    public sealed class SqlRelay : IDisposable
    {
        readonly TcpListener l; readonly string host; readonly int port; readonly List<TcpClient> open = new List<TcpClient>(); public volatile bool Silent, Closed; public long Bytes; public long CutAt = -1; public int Port, Cuts;
        public SqlRelay(string host, int port, int at) { this.host = host; this.port = port; l = new TcpListener(IPAddress.Loopback, at); l.Start(); Port = ((IPEndPoint)l.LocalEndpoint).Port; Thread t = new Thread(delegate() { try { while (true) { TcpClient c = l.AcceptTcpClient(); if (Closed) { c.Close(); continue; } lock (open) open.Add(c); if (host.Length == 0) continue; try { TcpClient s = new TcpClient(); s.Connect(this.host, this.port); s.NoDelay = c.NoDelay = true; lock (open) open.Add(s); Pump(c, s, true); Pump(s, c, false); } catch (Exception) { c.Close(); } } } catch (Exception) { } }); t.IsBackground = true; t.Start(); }
        void Pump(TcpClient a, TcpClient b, bool up) { Thread t = new Thread(delegate() { byte[] x = new byte[65536]; try { NetworkStream r = a.GetStream(), w = b.GetStream(); int n; while ((n = r.Read(x, 0, x.Length)) > 0) { while (Silent) Thread.Sleep(20); if (up && Interlocked.Add(ref Bytes, n) > CutAt && CutAt >= 0) { CutAt = -1; Cut(); return; } w.Write(x, 0, n); } } catch (Exception) { } try { a.Close(); } catch (Exception) { } try { b.Close(); } catch (Exception) { } }); t.IsBackground = true; t.Start(); }
        public void Cut() { Cuts++; lock (open) { foreach (TcpClient c in open) try { c.Client.LingerState = new LingerOption(true, 0); c.Close(); } catch (Exception) { } open.Clear(); } }
        public void Dispose() { Cut(); l.Stop(); }
    }
}
