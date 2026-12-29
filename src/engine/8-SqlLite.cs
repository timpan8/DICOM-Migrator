namespace Dm
{
    using System.Data;

    // The built-in database: one file on this computer. It uses winsqlite3.dll, which is a part of Windows
    static class LiteError
    {
        public static DmException New(int code, string more) { return new DmException(Text(code, more), code); }
        static string Text(int c, string more) { switch (c & 255) { case 5: case 6: return "The database file is used by another program"; case 8: return "The database file can only be read"; case 10: return "The database file cannot be read or written"; case 11: case 26: return "The database file is damaged"; case 13: return "The disk is full"; case 14: return "The database file cannot be opened"; case 7: return "There is not enough memory for the database"; } return "The database says (" + c + "): " + more; }
    }
    static class Lite
    {
        const string D = "winsqlite3.dll";
        [DllImport(D)] public static extern IntPtr sqlite3_libversion();
        [DllImport(D)] public static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(D)] public static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(D)] public static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(D)] public static extern int sqlite3_extended_result_codes(IntPtr db, int on);
        [DllImport(D)] public static extern IntPtr sqlite3_errmsg16(IntPtr db);
        [DllImport(D)] public static extern int sqlite3_changes(IntPtr db);
        [DllImport(D)] public static extern long sqlite3_last_insert_rowid(IntPtr db);
        [DllImport(D, CharSet = CharSet.Unicode)] public static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int bytes, out IntPtr s, IntPtr tail);
        [DllImport(D)] public static extern int sqlite3_finalize(IntPtr s);
        [DllImport(D)] public static extern int sqlite3_step(IntPtr s);
        [DllImport(D)] public static extern int sqlite3_reset(IntPtr s);
        [DllImport(D)] public static extern int sqlite3_clear_bindings(IntPtr s);
        [DllImport(D)] public static extern int sqlite3_bind_null(IntPtr s, int i);
        [DllImport(D)] public static extern int sqlite3_bind_int64(IntPtr s, int i, long v);
        [DllImport(D, CharSet = CharSet.Unicode)] public static extern int sqlite3_bind_text16(IntPtr s, int i, string v, int bytes, IntPtr free);
        [DllImport(D)] public static extern int sqlite3_bind_blob(IntPtr s, int i, byte[] v, int n, IntPtr free);
        [DllImport(D)] public static extern int sqlite3_bind_zeroblob(IntPtr s, int i, int n);
        [DllImport(D)] public static extern int sqlite3_column_count(IntPtr s);
        [DllImport(D)] public static extern int sqlite3_column_type(IntPtr s, int i);
        [DllImport(D)] public static extern long sqlite3_column_int64(IntPtr s, int i);
        [DllImport(D)] public static extern double sqlite3_column_double(IntPtr s, int i);
        [DllImport(D)] public static extern IntPtr sqlite3_column_text16(IntPtr s, int i);
        [DllImport(D)] public static extern int sqlite3_column_bytes16(IntPtr s, int i);
        [DllImport(D)] public static extern IntPtr sqlite3_column_blob(IntPtr s, int i);
        [DllImport(D)] public static extern int sqlite3_column_bytes(IntPtr s, int i);
        static readonly IntPtr copy = new IntPtr(-1);
        public static string Version() { return Marshal.PtrToStringAnsi(sqlite3_libversion()); }
        public static void Bind(IntPtr s, int i, object v)
        {
            int e; string t = v as string; byte[] b = v as byte[];
            if (t != null) { t = SqlOdd.To(t); e = sqlite3_bind_text16(s, i, t, t.Length * 2, copy); } else if (b != null) e = b.Length == 0 ? sqlite3_bind_zeroblob(s, i, 0) : sqlite3_bind_blob(s, i, b, b.Length, copy); else if (v == null || v is DBNull) e = sqlite3_bind_null(s, i);
            else if (v is DateTime) { t = ((DateTime)v).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); e = sqlite3_bind_text16(s, i, t, t.Length * 2, copy); } else e = sqlite3_bind_int64(s, i, v is bool ? (bool)v ? 1 : 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture)); if (e != 0) throw LiteError.New(e, "bind");
        }
        static byte[] Blob(IntPtr s, int i) { IntPtr p = sqlite3_column_blob(s, i); int n = sqlite3_column_bytes(s, i); byte[] b = new byte[n]; if (n > 0) Marshal.Copy(p, b, 0, n); return b; }
        // The type is null: whatever is there
        public static object Get(IntPtr s, int i, Type t)
        {
            int k = sqlite3_column_type(s, i); if (k == 5) return null; if (t == null) t = k == 1 ? typeof(long) : k == 2 ? typeof(double) : k == 4 ? typeof(byte[]) : typeof(string);
            if (t == typeof(string)) { IntPtr p = sqlite3_column_text16(s, i); return p == IntPtr.Zero ? "" : SqlOdd.From(Marshal.PtrToStringUni(p, sqlite3_column_bytes16(s, i) / 2)); } if (t == typeof(byte[])) return Blob(s, i); if (t == typeof(double)) return sqlite3_column_double(s, i);
            if (t == typeof(DateTime)) return DateTime.ParseExact(Marshal.PtrToStringUni(sqlite3_column_text16(s, i), sqlite3_column_bytes16(s, i) / 2), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); long n = sqlite3_column_int64(s, i); if (t == typeof(bool)) return n != 0; if (t == typeof(int)) return (int)n; if (t == typeof(byte)) return (byte)n; return n;
        }
    }

    public sealed class SqlLite : SqlStore
    {
        // A database that is closed by one thread while another one is in it would destroy the memory of the program. So every question holds the gate from Start to End, and closing waits for it. The one who closes it while he gets rows (deep) closes it after the last one
        readonly object gate = new object(); int deep; bool leave; readonly SqlAt at; IntPtr db; readonly Dictionary<string, IntPtr> made = new Dictionary<string, IntPtr>(StringComparer.Ordinal); public static int Busy = 30000;
        public override int Batch { get { return 50000; } }   // nobody else waits for this file, and each batch writes the pages of the index it touches once
        public SqlLite(SqlAt at) { this.at = at; }
        // "" when this computer has it. Otherwise why not
        public static string Missing() { try { string v = Lite.Version(); Version x; if (!System.Version.TryParse(v, out x) || x < new Version(3, 8, 3)) return "The database in this Windows is too old (" + v + ")"; return ""; } catch (DllNotFoundException) { return "This Windows has no built-in database (winsqlite3.dll). It is a part of Windows 10, Windows Server 2016 and later"; } catch (Exception e) { return "The built-in database of Windows cannot be used: " + e.Message; } }
        public static string Release() { return Missing().Length > 0 ? "" : Lite.Version(); }
        // "" when the file may be there. A network folder does not lock files well enough, and a database that two computers write in at once is damaged
        public static string Place(string file)
        {
            if (file.Trim().Length == 0) return "Choose a file."; string p; try { p = Path.GetFullPath(file); } catch (Exception) { return "The file name cannot be used."; }
            try { string u = Win.Real(Path.GetDirectoryName(p)); if (u.Length == 0) u = p; if (u.StartsWith(@"\\", StringComparison.Ordinal) && !u.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(Path.GetPathRoot(p)).DriveType == DriveType.Network) return "The database must be on a disk in this computer. In a network folder it can be damaged. Several computers need SQL Server."; } catch (ArgumentException) { return "The file name cannot be used."; }
            return "";
        }
        // The file and what belongs to it while it is open
        public static long SizeOf(string file) { long n = 0; foreach (string s in new string[] { "", "-wal", "-shm" }) try { FileInfo f = new FileInfo(file + s); if (f.Exists) n += f.Length; } catch (Exception) { } return n; }

        void Fail(int e) { string m = db == IntPtr.Zero ? "" : Marshal.PtrToStringUni(Lite.sqlite3_errmsg16(db)); throw LiteError.New(e, m); }
        IntPtr Ready(string sql) { IntPtr s; if (db == IntPtr.Zero) throw new DmException("The database is closed"); if (made.TryGetValue(sql, out s)) return s; int e = Lite.sqlite3_prepare16_v2(db, sql, -1, out s, IntPtr.Zero); if (e != 0) Fail(e); made[sql] = s; return s; }
        // Statements are used again. ? = the values in their order
        IntPtr Start(string sql, object[] p) { Monitor.Enter(gate); try { IntPtr s = Ready(sql); for (int i = 0; i < p.Length; i++) Lite.Bind(s, i + 1, p[i]); deep++; return s; } catch (Exception) { Monitor.Exit(gate); throw; } }
        bool Step(IntPtr s) { int e = Lite.sqlite3_step(s); if (e == 100) return true; if (e == 101) return false; string m = Marshal.PtrToStringUni(Lite.sqlite3_errmsg16(db)); Lite.sqlite3_reset(s); throw LiteError.New(e, m); }
        void Free(IntPtr s) { Lite.sqlite3_reset(s); Lite.sqlite3_clear_bindings(s); }
        void End(IntPtr s) { try { Free(s); } finally { Out(); Monitor.Exit(gate); } }
        void Out() { if (--deep == 0 && leave) Close(); }
        int Do(string sql, params object[] p) { IntPtr s = Start(sql, p); try { while (Step(s)) { } return Lite.sqlite3_changes(db); } finally { End(s); } }
        object One(string sql, params object[] p) { IntPtr s = Start(sql, p); try { return Step(s) ? Lite.Get(s, 0, null) : null; } finally { End(s); } }
        long Num(string sql, params object[] p) { object o = One(sql, p); return o == null ? 0 : Convert.ToInt64(o, CultureInfo.InvariantCulture); }
        // For the tests and for questions about the whole database
        public List<object[]> Ask(string sql, params object[] p) { List<object[]> l = new List<object[]>(); IntPtr s = Start(sql, p); try { int n = Lite.sqlite3_column_count(s); while (Step(s)) { object[] v = new object[n]; for (int i = 0; i < n; i++) v[i] = Lite.Get(s, i, null); l.Add(v); } } finally { End(s); } return l; }
        void Whole(Action a) { lock (gate) { deep++; try { Do("BEGIN IMMEDIATE"); try { a(); Do("COMMIT"); } catch (Exception) { try { Do("ROLLBACK"); } catch (Exception) { } throw; } } finally { Out(); } } }

        public void Reach()
        {
            string w = Missing(); if (w.Length > 0) throw new DmException(w); w = Place(at.File); if (w.Length > 0) throw new DmException(w.TrimEnd('.')); Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(at.File)));
            lock (gate)
            {
                int e = Lite.sqlite3_open_v2(Encoding.UTF8.GetBytes(Path.GetFullPath(at.File) + "\0"), out db, 2 | 4 | 0x10000, IntPtr.Zero); if (e != 0) { IntPtr d = db; db = IntPtr.Zero; if (d != IntPtr.Zero) Lite.sqlite3_close_v2(d); throw LiteError.New(e, ""); }   // read, write, make, with a lock of its own
                Lite.sqlite3_extended_result_codes(db, 1); Lite.sqlite3_busy_timeout(db, Busy); One("PRAGMA page_size = 8192"); One("PRAGMA journal_mode = WAL"); One("PRAGMA synchronous = NORMAL"); One("PRAGMA cache_size = -65536"); One("PRAGMA temp_store = 2"); One("PRAGMA journal_size_limit = 67108864"); One("PRAGMA wal_autocheckpoint = 8000");
            }
        }
        public override void Open() { if (db == IntPtr.Zero) Reach(); if (!Known()) Whole(delegate() { if (Num("SELECT COUNT(*) FROM sqlite_master WHERE name = 'Info'") > 0) return; if (Num("SELECT COUNT(*) FROM sqlite_master") > 0) throw new DmException("The file is a database that belongs to something else. Choose another file"); foreach (string s in Schema()) Do(s); }); Known(); }
        bool Known() { if (Num("SELECT COUNT(*) FROM sqlite_master WHERE name = 'Info'") == 0) return false; object v = One("SELECT Version FROM Info"); if (v == null) throw new DmException("The file is a database that belongs to something else. Choose another file"); if (Convert.ToInt32(v, CultureInfo.InvariantCulture) > SqlText.Version) throw new DmException("The database was made by a newer version of DICOM Migrator. Update this one first"); return true; }
        static string Type(string t) { return t.StartsWith("nvarchar", StringComparison.Ordinal) || t.StartsWith("datetime", StringComparison.Ordinal) ? "TEXT" : t.StartsWith("binary", StringComparison.Ordinal) || t.StartsWith("varbinary", StringComparison.Ordinal) ? "BLOB" : "INTEGER"; }
        public static List<string> Schema()
        {
            List<string> l = new List<string>(); l.Add("CREATE TABLE Info (One INTEGER PRIMARY KEY CHECK (One = 1), Id TEXT NOT NULL, Version INTEGER NOT NULL, MadeAt TEXT NOT NULL, Change INTEGER NOT NULL)");
            l.Add("CREATE TABLE Computers (ComputerNo INTEGER PRIMARY KEY, Id TEXT NOT NULL UNIQUE, Name TEXT NOT NULL, UserName TEXT NOT NULL, SeenAt TEXT NOT NULL)");
            l.Add("CREATE TABLE Archives (ArchiveNo INTEGER PRIMARY KEY, Id TEXT NOT NULL UNIQUE, RootKey BLOB NOT NULL UNIQUE, Root TEXT NOT NULL, OwnerNo INTEGER NOT NULL, HolderNo INTEGER, Since TEXT, Beat TEXT, Scanned INTEGER NOT NULL DEFAULT 0, FullCheck INTEGER NOT NULL DEFAULT 0, Files INTEGER NOT NULL DEFAULT 0, Images INTEGER NOT NULL DEFAULT 0, Bytes INTEGER NOT NULL DEFAULT 0)");
            l.Add("CREATE TABLE Pacs (PacsNo INTEGER PRIMARY KEY, K BLOB NOT NULL UNIQUE, Name TEXT NOT NULL, Address TEXT NOT NULL)"); l.Add("CREATE TABLE ArchivePacs (ArchiveNo INTEGER NOT NULL, PacsNo INTEGER NOT NULL, PRIMARY KEY (ArchiveNo, PacsNo))");
            l.Add("CREATE TABLE Cursors (ArchiveNo INTEGER NOT NULL, ComputerNo INTEGER NOT NULL, Name TEXT NOT NULL, Pos INTEGER NOT NULL, Mark TEXT NOT NULL, PRIMARY KEY (ArchiveNo, ComputerNo, Name))");
            foreach (SqlTab t in SqlTab.All) { StringBuilder b = new StringBuilder("CREATE TABLE " + t.Name + " (ArchiveNo INTEGER NOT NULL, " + (t.Pacs ? "PacsNo INTEGER NOT NULL, " : "") + "K BLOB NOT NULL"); for (int i = 0; i < t.Cols.Length; i++) b.Append(", [" + t.Cols[i] + "] " + Type(t.Types[i])); l.Add(b.Append(", H INTEGER NOT NULL, ByNo INTEGER NOT NULL, Rv INTEGER NOT NULL, PRIMARY KEY (ArchiveNo, " + (t.Pacs ? "PacsNo, " : "") + "K))").ToString()); }
            foreach (string s in SqlText.Views()) l.Add(Own(s)); l.Add("INSERT INTO Info (One, Id, Version, MadeAt, Change) VALUES (1, '" + Guid.NewGuid().ToString("D") + "', " + SqlText.Version + ", '" + Now2(0) + "', 1)"); return l;
        }
        // The views are written for SQL Server. These are the words that differ
        public static string Own(string s)
        {
            return s.Replace("dicom.", "").Replace("DATEADD(SECOND, CAST(f.Written / 10000000 % 86400 AS int), DATEADD(DAY, CAST(f.Written / 864000000000 AS int), CAST('16010101' AS datetime2(0))))", "datetime(f.Written / 10000000 - 11644473600, 'unixepoch')").Replace("a.Root + N'\\' + d.Path", "a.Root || '\\' || d.Path").Replace("COUNT_BIG(", "COUNT(").Replace("CAST(SentAt AS date)", "date(SentAt)").Replace("N'", "'");
        }

        static string Now2(int plus) { return DateTime.UtcNow.AddSeconds(plus).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }
        public override int Computer(string id, string name, string user) { if (Do("UPDATE Computers SET Name = ?, UserName = ?, SeenAt = ? WHERE Id = ?", name, user, Now2(0), id) == 0) Do("INSERT OR IGNORE INTO Computers (Id, Name, UserName, SeenAt) VALUES (?, ?, ?, ?)", id, name, user, Now2(0)); return (int)Num("SELECT ComputerNo FROM Computers WHERE Id = ?", id); }
        List<SqlArchive> Look(string where, params object[] p)
        {
            List<SqlArchive> l = new List<SqlArchive>(); IntPtr s = Start("SELECT a.ArchiveNo, a.Id, a.Root, a.HolderNo, h.Name, h.UserName, a.Since, a.Beat, a.Scanned, a.FullCheck, a.Files, a.Images, a.Bytes FROM Archives AS a LEFT JOIN Computers AS h ON h.ComputerNo = a.HolderNo " + where, p);
            try
            {
                while (Step(s))
                {
                    SqlArchive a = new SqlArchive(); a.No = (int)Lite.sqlite3_column_int64(s, 0); a.Id = (string)Lite.Get(s, 1, typeof(string)); a.Root = (string)Lite.Get(s, 2, typeof(string)); a.HolderNo = (int)Lite.sqlite3_column_int64(s, 3); object t = Lite.Get(s, 7, typeof(DateTime)); double q = t == null ? int.MaxValue : (DateTime.UtcNow - (DateTime)t).TotalSeconds; a.Quiet = (int)Math.Max(0, Math.Min(int.MaxValue, q)); a.Holder = a.HolderNo == 0 || a.Quiet > Expire ? "" : Lite.Get(s, 4, typeof(string)) as string ?? ""; a.User = Lite.Get(s, 5, typeof(string)) as string ?? "";
                    t = Lite.Get(s, 6, typeof(DateTime)); if (t != null) a.Since = DateTime.SpecifyKind((DateTime)t, DateTimeKind.Utc); a.Scanned = Lite.sqlite3_column_int64(s, 8); a.Full = Lite.sqlite3_column_int64(s, 9) != 0; a.Files = Lite.sqlite3_column_int64(s, 10); a.Images = Lite.sqlite3_column_int64(s, 11); a.Bytes = Lite.sqlite3_column_int64(s, 12); l.Add(a);
                }
            }
            finally { End(s); } return l;
        }
        public override SqlArchive Archive(string id, Key root, string path, int me) { List<SqlArchive> l = id.Length > 0 ? Look("WHERE a.Id = ?", id) : new List<SqlArchive>(); if (l.Count > 0) return l[0]; byte[] k = SqlTab.Bytes(root); Do("INSERT OR IGNORE INTO Archives (Id, RootKey, Root, OwnerNo) VALUES (?, ?, ?, ?)", Guid.NewGuid().ToString("N"), k, path, me); return Look("WHERE a.RootKey = ?", k)[0]; }
        public override List<SqlArchive> Archives() { return Look("ORDER BY a.Beat DESC, a.ArchiveNo"); }
        public override int Pacs(int archive, Key k, string name, string address) { byte[] b = SqlTab.Bytes(k); if (Do("UPDATE Pacs SET Name = ? WHERE K = ?", name, b) == 0) Do("INSERT OR IGNORE INTO Pacs (K, Name, Address) VALUES (?, ?, ?)", b, name, address); int no = (int)Num("SELECT PacsNo FROM Pacs WHERE K = ?", b); Do("INSERT OR IGNORE INTO ArchivePacs (ArchiveNo, PacsNo) VALUES (?, ?)", archive, no); return no; }
        public override bool Take(int archive, int me, bool force, out SqlArchive has) { string n = Now2(0); int c = Do("UPDATE Archives SET Since = CASE WHEN HolderNo = ? THEN Since ELSE ? END, HolderNo = ?, Beat = ? WHERE ArchiveNo = ? AND (HolderNo IS NULL OR HolderNo = ? OR ? = 1 OR Beat IS NULL OR Beat < ?)", me, n, me, n, archive, me, force ? 1 : 0, Now2(-Expire)); has = Look("WHERE a.ArchiveNo = ?", archive)[0]; return c > 0; }
        public override void Leave(int archive, int me) { Do("UPDATE Archives SET HolderNo = NULL WHERE ArchiveNo = ? AND HolderNo = ?", archive, me); }
        public override Dictionary<string, SqlCursor> Cursors(int archive, int me) { Dictionary<string, SqlCursor> d = new Dictionary<string, SqlCursor>(StringComparer.Ordinal); foreach (object[] r in Ask("SELECT Name, Pos, Mark FROM Cursors WHERE ArchiveNo = ? AND ComputerNo = ?", archive, me)) { SqlCursor x = new SqlCursor(); x.Pos = (long)r[1]; x.Mark = (string)r[2]; d[(string)r[0]] = x; } return d; }
        public override long Now() { return Num("SELECT Change FROM Info"); }
        static string Where(SqlTab t) { return " WHERE ArchiveNo = ?" + (t.Pacs ? " AND PacsNo = ?" : ""); }
        static object[] Args(SqlTab t, int archive, int pacs, params object[] more) { List<object> l = new List<object>(); l.Add(archive); if (t.Pacs) l.Add(pacs); l.AddRange(more); return l.ToArray(); }
        public override void Keys(SqlTab t, int archive, int pacs, Action<Key, long> on) { IntPtr s = Start("SELECT K, H FROM " + t.Name + Where(t), Args(t, archive, pacs)); byte[] b = new byte[16]; try { while (Step(s)) { IntPtr k = Lite.sqlite3_column_blob(s, 0); if (Lite.sqlite3_column_bytes(s, 0) == 16) Marshal.Copy(k, b, 0, 16); else Array.Clear(b, 0, 16); on(SqlTab.KeyOf(b), Lite.sqlite3_column_int64(s, 1)); } } finally { End(s); } }
        static string List(SqlTab t) { return "[" + string.Join("], [", t.Cols) + "]"; }
        static SqlRow Row(SqlTab t, IntPtr s) { int n = t.Cols.Length; SqlRow r = new SqlRow(); r.K = SqlTab.KeyOf((byte[])Lite.Get(s, 0, typeof(byte[]))); r.V = new object[n]; for (int i = 0; i < n; i++) r.V[i] = Lite.Get(s, i + 1, t.Net(i)); r.H = Lite.sqlite3_column_int64(s, n + 1); return r; }
        public override void Read(SqlTab t, int archive, int pacs, long after, int notBy, Action<SqlRow> on) { IntPtr s = Start("SELECT K, " + List(t) + ", H FROM " + t.Name + Where(t) + " AND Rv > ? AND ByNo <> ?", Args(t, archive, pacs, after, notBy)); try { while (Step(s)) on(Row(t, s)); } finally { End(s); } }
        public override void Get(SqlTab t, int archive, int pacs, IList<Key> keys, Action<SqlRow> on) { foreach (Key k in keys) { IntPtr s = Start("SELECT K, " + List(t) + ", H FROM " + t.Name + Where(t) + " AND K = ?", Args(t, archive, pacs, SqlTab.Bytes(k))); SqlRow r = null; try { if (Step(s)) r = Row(t, s); } finally { End(s); } if (r != null) on(r); } }
        void Mine(int archive, int me) { if (Do("UPDATE Archives SET Beat = ? WHERE ArchiveNo = ? AND HolderNo = ?", Now2(0), archive, me) == 0) throw new SqlLost(); }
        // The keys are spread at random. In order, a batch touches each page of the index once instead of many times
        public override void Write(SqlTab t, int archive, int pacs, int me, List<SqlRow> rows, List<Key> gone, string cursor, SqlCursor to)
        {
            Whole(delegate()
            {
                Mine(archive, me); Do("UPDATE Info SET Change = Change + 1"); long rv = Now(); int n = t.Cols.Length, p = t.Pacs ? 1 : 0;
                if (rows != null && rows.Count > 0)
                {
                    ulong[] by = new ulong[rows.Count]; SqlRow[] sorted = rows.ToArray(); for (int i = 0; i < by.Length; i++) by[i] = Turn(sorted[i].K.A); Array.Sort(by, sorted);
                    StringBuilder a = new StringBuilder(), b = new StringBuilder(); for (int i = 0; i < n; i++) { a.Append("?, "); b.Append("[" + t.Cols[i] + "] = " + (t.Late(i) ? "COALESCE(?, [" + t.Cols[i] + "])" : "?") + ", "); }
                    IntPtr add = Ready("INSERT OR IGNORE INTO " + t.Name + " (" + List(t) + ", H, ByNo, Rv, ArchiveNo, " + (t.Pacs ? "PacsNo, " : "") + "K) VALUES (" + a + "?, ?, ?, ?, " + (t.Pacs ? "?, " : "") + "?)"), set = Ready("UPDATE " + t.Name + " SET " + b + "H = ?, ByNo = ?, Rv = ?" + Where(t) + " AND K = ? AND H <> ?");
                    try
                    {
                        foreach (SqlRow r in sorted) for (int k = 0; k < 2; k++)
                            { IntPtr s = k == 0 ? add : set; for (int i = 0; i < n; i++) Lite.Bind(s, i + 1, r.V[i]); Lite.sqlite3_bind_int64(s, n + 1, r.H); Lite.sqlite3_bind_int64(s, n + 2, me); Lite.sqlite3_bind_int64(s, n + 3, rv); Lite.sqlite3_bind_int64(s, n + 4, archive); if (p > 0) Lite.sqlite3_bind_int64(s, n + 5, pacs); Lite.Bind(s, n + p + 5, SqlTab.Bytes(r.K)); if (k == 1) Lite.sqlite3_bind_int64(s, n + p + 6, r.H); Step(s); int c = Lite.sqlite3_changes(db); Lite.sqlite3_reset(s); if (c > 0) break; }
                    }
                    finally { Free(add); Free(set); }
                }
                if (gone != null) foreach (Key k in gone) Do("DELETE FROM " + t.Name + Where(t) + " AND K = ?", Args(t, archive, pacs, SqlTab.Bytes(k)));
                if (cursor != null) Do("INSERT OR REPLACE INTO Cursors (ArchiveNo, ComputerNo, Name, Pos, Mark) VALUES (?, ?, ?, ?, ?)", archive, me, cursor, to.Pos, to.Mark);
            });
        }
        public override void Stamp(int archive, int me, long scanned, bool full, long files, long images, long bytes) { if (Do("UPDATE Archives SET Scanned = ?, FullCheck = ?, Files = ?, Images = ?, Bytes = ?, Beat = ? WHERE ArchiveNo = ? AND HolderNo = ?", scanned, full, files, images, bytes, Now2(0), archive, me) == 0) throw new SqlLost(); }
        public override List<SqlHit> Find(string[] words, int archive, int most) { List<object> v = new List<object>(); string q = SqlFind.Sql(words, archive, most, true, v); List<SqlHit> l = Ask(Marks(q), v.ToArray()).Select(delegate(object[] r) { return SqlFind.Hit(r); }).ToList(); return l; }
        static string Marks(string q) { return System.Text.RegularExpressions.Regex.Replace(q, "@w([0-9]+)", delegate(System.Text.RegularExpressions.Match m) { return "?" + (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + 1); }); }
        public override void Dispose() { lock (gate) { if (deep > 0) leave = true; else Close(); } }
        void Close() { leave = false; if (db == IntPtr.Zero) return; foreach (IntPtr s in made.Values) Lite.sqlite3_finalize(s); made.Clear(); Lite.sqlite3_close_v2(db); db = IntPtr.Zero; }
    }
}
