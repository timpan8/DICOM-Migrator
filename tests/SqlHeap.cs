namespace Dm
{
    // Tries to destroy the memory of the program through winsqlite3.dll. The one who runs it looks at how the process ended
    public static class SqlHeap
    {
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> Seen = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(); public static long Turns, Works; static volatile bool stop;
        static void Note(Exception e) { string s = e.GetType().Name + ": " + e.Message; if (s.Length > 110) s = s.Substring(0, 110); Seen.AddOrUpdate(s, 1, delegate(string k, int n) { return n + 1; }); }
        public static string Told() { return Turns + " turns, " + Works + " works" + string.Concat(Seen.OrderByDescending(delegate(KeyValuePair<string, int> x) { return x.Value; }).Take(8).Select(delegate(KeyValuePair<string, int> x) { return "\n    " + x.Value + " x " + x.Key; }).ToArray()); }
        static SqlStore New(string file) { SqlAt a = new SqlAt(); a.File = file; return SqlStore.Make(a); }
        static int Arch(SqlStore s, out int me) { me = s.Computer("x", "X", "u"); SqlArchive a = s.Archive("", SqlTab.KeyOf("r"), "r", me), h; s.Take(a.No, me, true, out h); return a.No; }
        static List<SqlRow> Rows(int seed, int n) { List<SqlRow> l = new List<SqlRow>(); for (int q = 0; q < n; q++) l.Add(SqlTab.ImageIds.Row(SqlTab.KeyOf("k" + (q + seed % 7 * 50)), "1.2." + seed + "." + q + new string((char)(0xE5 + q % 3), q % 90))); return l; }
        // One piece of work of the kinds the program does
        static void Work(SqlStore s, int arch, int me, int k)
        {
            Interlocked.Increment(ref Works);
            switch (k % 7)
            {
                case 0: case 1: s.Write(SqlTab.ImageIds, arch, 0, me, Rows(k, 200), null, "c" + k % 3, new SqlCursor { Pos = k, Mark = "m" + k }); break;
                case 2: s.Read(SqlTab.ImageIds, arch, 0, 0, 0, delegate(SqlRow r) { if (r.Text(0).Length < 5) throw new Exception("wrong"); }); break;
                case 3: s.Keys(SqlTab.ImageIds, arch, 0, delegate(Key a, long h) { }); break;
                case 4: s.Get(SqlTab.ImageIds, arch, 0, Rows(k, 40).Select(delegate(SqlRow r) { return r.K; }).ToList(), delegate(SqlRow r) { }); break;
                case 5: s.Archives(); s.Cursors(arch, me); s.Find(new string[] { "test", "7" }, 0, 20); break;
                case 6: s.Write(SqlTab.ImageIds, arch, 0, me, null, Rows(k, 30).Select(delegate(SqlRow r) { return r.K; }).ToList(), null, null); s.Stamp(arch, me, k, true, 1, 1, 1); break;
            }
        }
        static List<Thread> Run(int n, Action<int> a) { List<Thread> l = new List<Thread>(); for (int i = 0; i < n; i++) { int w = i; Thread t = new Thread(delegate() { try { a(w); } catch (Exception e) { Note(e); } }); t.IsBackground = true; t.Start(); l.Add(t); } return l; }
        static void Join(List<Thread> l) { foreach (Thread t in l) if (!t.Join(120000)) throw new Exception("a thread hangs"); }

        public static string Go(string kind, string dir, int seconds, int seed)
        {
            Directory.CreateDirectory(dir); SqlLite.Busy = kind == "busy" ? 5 : 3000; string file = Path.Combine(dir, "a.db"); Random n = new Random(seed); System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            Thread gc = new Thread(delegate() { int k = 0; List<byte[]> junk = new List<byte[]>(); while (!stop) { junk.Add(new byte[90000]); if (junk.Count > 50) junk.Clear(); GC.Collect(k++ % 10 == 0 ? 2 : 0); GC.WaitForPendingFinalizers(); Thread.Sleep(3); } }); gc.IsBackground = true; gc.Start();
            int me0; using (SqlStore s = New(file)) { s.Open(); Arch(s, out me0); }
            while (w.ElapsedMilliseconds < seconds * 1000L)
            {
                Turns++;
                switch (kind)
                {
                    // One thread works, another one closes. As when the program is closed
                    case "close": { SqlStore s = New(file); s.Open(); int me, a = Arch(s, out me); int q = n.Next(1000); List<Thread> l = Run(1, delegate(int i) { for (int k = q; ; k++) Work(s, a, me, k); }); Thread.Sleep(n.Next(15)); s.Dispose(); Join(l); s.Dispose(); break; }
                    // Many threads in one connection, closed twice at once in the middle
                    case "share": { SqlStore s = New(file); s.Open(); int me, a = Arch(s, out me); int q = n.Next(1000); List<Thread> l = Run(5, delegate(int i) { for (int k = q + i * 3; ; k++) Work(s, a, me, k); }); Thread.Sleep(n.Next(60)); Join(Run(2, delegate(int i) { s.Dispose(); })); Join(l); break; }
                    // Many connections to one file, and nobody waits long: used by another program
                    case "busy": { int q = n.Next(1000); Join(Run(6, delegate(int i) { using (SqlStore s = New(file)) { int me = 1, a = 1; for (int k = 0; k < 40; k++) try { if (k % 10 == 0) { s.Open(); a = Arch(s, out me); } Work(s, a, me, q + i + k); } catch (DmException e) { Note(e); } } })); break; }
                    // The disk is full
                    case "full": { SqlLite s = (SqlLite)New(file); s.Open(); int me, a = Arch(s, out me); long pages = Convert.ToInt64(s.Ask("PRAGMA page_count")[0][0]); s.Ask("PRAGMA max_page_count = " + (pages + n.Next(12))); List<Thread> l = Run(2, delegate(int i) { for (int k = 0; k < 60; k++) try { if (k % 3 == 0) s.Write(SqlTab.ImageIds, a, 0, me, Enumerable.Range(0, 500).Select(delegate(int z) { return SqlTab.ImageIds.Row(SqlTab.KeyOf("f" + seed + "." + Turns + "." + k + "." + z), new string('x', 300)); }).ToList(), null, null, null); else Work(s, a, me, k); } catch (DmException e) { Note(e); } }); Thread.Sleep(n.Next(200)); s.Dispose(); Join(l); if (new FileInfo(file).Length > 200000000) { File.Delete(file); using (SqlStore z = New(file)) z.Open(); } break; }
                    // The file is damaged while it is used
                    case "torn":
                        {
                            string f = Path.Combine(dir, "t" + Turns + ".db"); using (SqlStore s = New(f)) { s.Open(); int me, a = Arch(s, out me); for (int k = 0; k < 14; k++) Work(s, a, me, k * 7); }
                            using (FileStream x = new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) for (int k = 0; k < 40; k++) { x.Position = 100 + (long)(n.NextDouble() * (x.Length - 200)); byte[] b = new byte[n.Next(1, 60)]; n.NextBytes(b); x.Write(b, 0, b.Length); }
                            try { using (SqlStore s = New(f)) { int me = 1, a = 1; for (int k = 0; k < 30; k++) try { if (k == 0) { s.Open(); a = Arch(s, out me); } Work(s, a, me, k); } catch (Exception e) { Note(e); } } } catch (Exception e) { Note(e); } foreach (string y in Directory.GetFiles(dir, "t" + Turns + ".*")) try { File.Delete(y); } catch (IOException) { } break;
                        }
                    // Opened by one thread and closed by another
                    case "open": { SqlStore s = New(file); List<Thread> l = Run(1, delegate(int i) { for (int k = 0; k < 6; k++) try { s.Open(); s.Now(); } catch (DmException e) { Note(e); } }); l.AddRange(Run(2, delegate(int i) { for (int k = 0; k < 400; k++) { s.Dispose(); if (k % 16 == i) Thread.Sleep(0); } })); Join(l); s.Dispose(); break; }
                    // Closed by the one who gets the rows, in the middle of them
                    case "inside": { SqlStore s = New(file); s.Open(); int me, a = Arch(s, out me); s.Write(SqlTab.ImageIds, a, 0, me, Rows(0, 200), null, null, null); int at = n.Next(150), k = 0; try { if ((Turns & 1) == 0) s.Read(SqlTab.ImageIds, a, 0, 0, 0, delegate(SqlRow r) { if (k++ == at) s.Dispose(); }); else s.Keys(SqlTab.ImageIds, a, 0, delegate(Key r, long h) { if (k++ == at) s.Dispose(); }); } catch (Exception e) { Note(e); } s.Dispose(); break; }
                    // Keys that are too short in the file: an empty key, never what lies after it in the memory
                    case "keys": { SqlLite s = (SqlLite)New(file); s.Open(); int me, a = Arch(s, out me); s.Write(SqlTab.ImageIds, a, 0, me, Rows(0, 50), null, null, null); s.Ask("UPDATE OR IGNORE ImageIds SET K = CASE Rv % 2 WHEN 0 THEN x'' ELSE x'0102' END WHERE K IN (SELECT K FROM ImageIds WHERE LENGTH(K) = 16 LIMIT 2)"); int odd = 0; s.Keys(SqlTab.ImageIds, a, 0, delegate(Key k, long h) { if (k.Equals(new Key())) odd++; }); s.Dispose(); if (odd == 0) throw new Exception("a short key was read as a whole one"); break; }
                    // The process ends while threads are inside
                    case "exit": { SqlStore s = New(file); s.Open(); int me, a = Arch(s, out me); Run(4, delegate(int i) { for (int k = i; ; k++) Work(s, a, me, k); }); Thread.Sleep(n.Next(200)); return Told(); }
                    default: throw new Exception("kind");
                }
            }
            stop = true; gc.Join(); return Told();
        }
        // Dispose of the follower while it copies, as when an archive is closed. Its work is not over within the 3 seconds it waits
        public static string Follow(SqlWorld w, string dir, int seconds, int seed)
        {
            Random n = new Random(seed); System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew(); SqlFollow.Every = 50; while (t.ElapsedMilliseconds < seconds * 1000L) { string h = Path.Combine(dir, "f" + Turns++); SqlPc p = new SqlPc(h, "A", @"\\files.example.net\x" + Turns, w.Maker(new SqlFault())); SqlCheck.Make(p.Home, p.Root, 30000, 40, 3); p.Open(); p.Follow(); Thread.Sleep(n.Next(900)); p.Send(0, 300, "x"); p.Shut(); } return Told();
        }
    }
}
