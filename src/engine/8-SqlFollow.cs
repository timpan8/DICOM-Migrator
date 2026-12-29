namespace Dm
{
    // What SQL Server needs to know about the status, and what it may tell
    public sealed partial class State
    {
        const string Both = "It was corrected on two computers. Look at the values and correct it again";
        internal const string Forgotten = "The database knew a correction of this image that this computer had forgotten. Look at the values and correct it again";
        internal const string Broken = "What another computer says about this image is damaged in the database. Look at the values and correct it again"; internal const string Away = "A correction on another computer is not finished"; internal int Torn;   // rows that are not what was written
        internal long LogLength { get { return log.Length; } }
        // 0 nothing, 1 sent, 2 the PACS had it already, 3 the PACS kept its old version, 4 must be sent again
        internal SqlRow StatusRow(Key k, string answer, object at)
        {
            long v, h, i; int s = 0; long m = 0; string e = null; lock (gate) { bool y = kept.Get(k, out h); if (y && h == 1) s = 3; else if (sent.Get(k, out v)) { s = y ? 2 : 1; m = v; } else if (resent.Has(k)) s = 4; if (bad.Get(k, out i)) e = texts[(int)i]; }
            return SqlTab.Status.Row(k, (byte)s, m, e, string.IsNullOrEmpty(answer) ? null : answer, s == 1 || s == 2 ? at : null);
        }
        // State: 1 = a corrected copy, 2 = the original was overwritten
        // What waits on another computer has words of its own here, so "Send them as they are" never lets it through. In the database it is the same text
        static string Theirs(string w) { return w.StartsWith(EditJob.NeedText, StringComparison.Ordinal) ? Away + w.Substring(EditJob.NeedText.Length) : w; }
        internal SqlRow FixRow(Key k, string path)
        {
            long e = 0, c = 0, o = 0, p = 0, i; bool a, b; string root = null, why = null; lock (gate) { a = edited.Get(k, out e, out c); b = overs.Get(k, out o, out p); if (a) root = roots[(int)((ulong)e >> 48)]; if (needs.Get(k, out i)) why = texts[(int)i]; } if (why != null && why.StartsWith(Away, StringComparison.Ordinal)) why = EditJob.NeedText + why.Substring(Away.Length);
            return SqlTab.Corrections.Row(k, (byte)((a ? 1 : 0) | (b ? 2 : 0)), a ? e & 0xFFFFFFFFFFFF : 0, a ? c : 0, root, a && !string.IsNullOrEmpty(path) ? path : null, a ? Mark(e) : 0, b ? o : 0, b ? p : 0, why);
        }
        // A correction made on another computer. mine: this computer has changed the same image and the database does not know it yet. True when something here was changed
        internal bool TakeFix(SqlRow r, bool mine)
        {
            Key k = r.K; int st = (int)r.Num(0); string why = r.Text(8); bool any = st != 0 || why.Length > 0;
            lock (gate)
            {
                if (closed) return false; SqlRow l = FixRow(k, null); long at; if (l.H == r.H) { if (mine || why.Length == 0 || Theirs(why) == why || !needs.Get(k, out at) || texts[(int)at] != why) return false; Need(k, Theirs(why)); return true; } if (!SqlTab.Corrections.Whole(r)) { Torn++; if (needs.Has(k)) return false; Need(k, Broken); return true; } if (mine) { if (!any || l.Num(0) == r.Num(0) && l.Num(1) == r.Num(1) || needs.Has(k)) return false; Need(k, Both); return true; } why = Theirs(why);
                if ((st & 1) != 0) { long n = r.Num(1), sum = r.Num(2); if (l.Num(0) % 2 == 0 || l.Num(1) != n || l.Num(2) != sum || l.Text(3) != r.Text(3)) { Begin(); Do('G', k, r.Text(3), n, sum); elog.Add('G', k, r.Text(3), r.Text(4), n, sum, true); paths = null; } }
                else if (edited.Has(k)) { Do('O', k, "", 0); elog.Add('O', k, "", "", 0, true); paths = null; }
                if ((st & 2) != 0 && (l.Num(6) != r.Num(6) || l.Num(7) != r.Num(7))) { Begin(); Do('W', k, "", r.Num(6), r.Num(7)); elog.Add('W', k, "", "", r.Num(6), r.Num(7), true); }
                long i; bool had = needs.Get(k, out i); if (why.Length > 0) { if (!had || texts[(int)i] != why) Need(k, why); } else if (had) { Do('Q', k, "", 0); elog.Add('Q', k, "", "", 0, true); }
                long v, e; if (sent.Get(k, out v) && v != 0 && edited.Get(k, out e) && v != Mark(e)) { Do('R', k, "", 0); log.Add('R', k, "", "", 0, true); } return true;
            }
        }
        void Need(Key k, string why) { why = Line(why); Begin(); Do('N', k, why, 0); elog.Add('N', k, why, "", 0, true); }
        // The database has a correction, but the list here does not know it. The image is held until somebody has looked
        internal bool HoldFix(Key k) { return HoldFix(k, Forgotten); } internal bool HoldFix(Key k, string why) { lock (gate) { if (closed || needs.Has(k)) return false; Need(k, why); return true; } }
        // An answer from a PACS to another computer. Sent only with the same proof as here. When both know something else the image is sent once more
        internal bool TakeStatus(SqlRow r, bool mine)
        {
            Key k = r.K; int s = (int)r.Num(0); long m = r.Num(1); string why = Line(r.Text(2)); bool theirs = s == 1 || s == 2;
            lock (gate)
            {
                if (closed) return false; SqlRow l = StatusRow(k, null, null); if (l.H == r.H) return false; int now = (int)l.Num(0); bool here = now == 1 || now == 2;
                if (!SqlTab.Status.Whole(r)) { Torn++; if (!here) return false; Do('R', k, "", 0); log.Add('R', k, "", "", 0, true); return true; }   // nobody knows what the other one said, so it is not called sent
                if (mine) { if (!here || theirs || (s == 0 && why.Length > 0)) return false; Do('R', k, "", 0); log.Add('R', k, "", "", 0, true); return true; }
                if (theirs) { if (m == 0) return false; char op = s == 1 ? 'D' : 'K'; Do(op, k, "", m); log.Add(op, k, "", "", m, false); return true; }
                if (now != s || here) { char op = s == 3 ? 'B' : s == 4 ? 'R' : 'U'; Do(op, k, "", 0); log.Add(op, k, "", "", 0, true); }
                long i; bool had = bad.Get(k, out i); if (why.Length > 0) { if (!had || texts[(int)i] != why) { Do('E', k, why, 0); log.Add('E', k, why, "", 0, false); } } else if (had) { Do('X', k, "", 0); log.Add('X', k, "", "", 0, false); } return true;
            }
        }
        // Answers of a comparison do not count for images that were changed somewhere else
        internal void Uncheck(Catalog c, KeyMap changed) { List<Rec> l = c.Files; for (int i = 0; i < l.Count; i++) { Rec r = l[i]; if (r.Is(Rec.Checks) && changed.Has(r.Sop)) Uncheck(r); } }
        internal static long ProofOf(Rec r) { return Print(r); }
    }

    // Reads the end of a journal while somebody else writes in it
    sealed class SqlTail
    {
        public delegate void Line(char op, Key k, string text, string path, long at); public readonly string File; readonly Dictionary<int, string> texts = new Dictionary<int, string>(); public long Pos, Length; string first = "", last = ""; bool ready;
        public SqlTail(string file) { File = file; }
        FileStream Open() { return new FileStream(File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16); }
        static string Head(FileStream f, long at) { byte[] b = new byte[16]; f.Position = at; int n = 0, k; while (n < 16 && (k = f.Read(b, n, 16 - n)) > 0) n += k; return n < 16 ? "" : BitConverter.ToString(b).Replace("-", ""); }
        // Pos: how far. Mark: the beginning of the file and the last block, so a file that was written again is noticed
        public SqlCursor Cursor { get { SqlCursor c = new SqlCursor(); c.Pos = Pos; c.Mark = first + ":" + last; return c; } }
        // Goes to where the database was. False: it is not the same file any more, and everything is read from the beginning
        public bool Begin(SqlCursor c)
        {
            ready = true; Pos = 0; texts.Clear(); first = last = ""; if (c == null || c.Pos == 0) return true; string[] p = c.Mark.Split(':'); long at; if (!System.IO.File.Exists(File)) return false;
            using (FileStream f = Open()) { if (p.Length != 3 || !long.TryParse(p[1], out at) || f.Length < c.Pos || Head(f, 0) != p[0] || Head(f, at) != p[2]) return false; Go(f, c.Pos, int.MaxValue, null); if (Pos != c.Pos) { Pos = 0; texts.Clear(); first = last = ""; return false; } } return true;
        }
        // Up to about max bytes. True when there was something
        public bool Read(long max, Line on) { if (!ready) Begin(null); if (!System.IO.File.Exists(File)) return false; using (FileStream f = Open()) { Length = f.Length; if (Length <= Pos) return false; long was = Pos; Go(f, long.MaxValue, max, on); return Pos > was; } }
        void Go(FileStream f, long to, long max, Line on)
        {
            byte[] b = null; int n; long from = Pos; f.Position = Pos;
            while (f.Position < Math.Min(to, f.Length) && Pos - from < max)
            {
                long at = f.Position; if (!Pen.Next(f, ref b, out n)) { if (!Pen.Find(f, at + 1)) break; Pos = f.Position; continue; }   // not whole yet, or a damaged place with more after it
                for (int p = 0; p < n; )
                {
                    char op = (char)b[p++]; if (op == 'T') { int id = (int)Pen.GetVar(b, ref p); texts[id] = Pack.Get(b, p); p = Pack.Next(b, p); continue; } if (op == 'I') continue; if ("SDKBRUECMONQGWVZXY".IndexOf(op) < 0) break;
                    Key k = Pen.GetKey(b, ref p); string s = "", path = ""; if ("SECDMNG".IndexOf(op) >= 0) { if (!texts.TryGetValue((int)Pen.GetVar(b, ref p), out s)) s = ""; } if ("DKMGWVZY".IndexOf(op) >= 0) { num = BitConverter.ToInt64(b, p); p += 8; } if (op == 'G' || op == 'W') p += 8; if (op == 'C' || op == 'M' || op == 'G') { if (on != null) path = Pack.Get(b, p); p = Pack.Next(b, p); } if (on != null) on(op, k, s, path, at);
                }
                if (first.Length == 0) first = Head(f, 0); last = at + ":" + Head(f, at); Pos = at + 16 + n; f.Position = Pos;
            }
        }
        public long num;   // the number of the line that is told now
    }

    // When a status file had which length, so every answer from a PACS gets its time also when the server was away. 16 bytes per second while something is sent
    sealed class SqlTimes
    {
        readonly string file; readonly List<long> at = new List<long>(), len = new List<long>(); readonly object gate = new object();
        public SqlTimes(string file) { this.file = file; try { if (File.Exists(file)) { byte[] b = File.ReadAllBytes(file); for (int i = 0; i + 16 <= b.Length; i += 16) { at.Add(BitConverter.ToInt64(b, i)); len.Add(BitConverter.ToInt64(b, i + 8)); } } } catch (Exception) { } }
        public void Beat(long length) { lock (gate) { long l = len.Count > 0 ? len[len.Count - 1] : -1; if (length == l) return; try { bool fresh = length < l || l < 0; if (fresh) { at.Clear(); len.Clear(); } byte[] b = new byte[16]; long now = DateTime.UtcNow.Ticks; BitConverter.GetBytes(now).CopyTo(b, 0); BitConverter.GetBytes(length).CopyTo(b, 8); using (FileStream f = new FileStream(file, fresh ? FileMode.Create : FileMode.Append, FileAccess.Write, FileShare.Read)) f.Write(b, 0, 16); at.Add(now); len.Add(length); } catch (Exception) { } } }
        // The time of what lies at pos. null = from before SQL Server was turned on
        public object Of(long pos) { lock (gate) { int a = 0, b = len.Count; while (a < b) { int m = a + b >> 1; if (len[m] > pos) b = m; else a = m + 1; } return a == 0 ? null : (object)Sec(a < at.Count ? at[a] : DateTime.UtcNow.Ticks); } }
        public static DateTime Sec(long ticks) { return new DateTime(ticks - ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified); }
    }

    // The PACS that belongs to a status file
    public sealed class SqlPacs { public string Id = "", Name = "", At = ""; public static string FileOf(string id) { StringBuilder s = new StringBuilder("status-"); foreach (char c in id) s.Append(char.IsLetterOrDigit(c) || c == '-' ? c : '_'); return s.Append(".dat").ToString(); } }

    // Closes it without making the window wait
    // Tries a database for Wait-For in the window. Text: "" when it can be used
    public sealed class SqlTry { public volatile bool Ready; public string Text = ""; readonly Thread t; public SqlTry(SqlAt at) { t = new Thread(delegate() { SqlTest j = new SqlTest(at); j.Start(); j.Join(60000); if (!j.Ok) { Step b = j.Steps.FirstOrDefault(delegate(Step x) { return x.State == "bad"; }); Text = b == null ? "It did not answer." : b.Detail; } Ready = true; }); t.IsBackground = true; t.Start(); } public bool Wait(int ms) { return t.Join(ms); } }
    public sealed class SqlBye { public volatile bool Ready; public string Text = ""; readonly Thread t; public SqlBye(SqlFollow f) { t = new Thread(delegate() { try { f.Dispose(); } catch (Exception) { } Ready = true; }); t.IsBackground = true; t.Start(); } public bool Wait(int ms) { return t.Join(ms); } }

    // Follows one archive. Works in the background, so nobody waits for the server
    public sealed class SqlFollow : IDisposable
    {
        public delegate SqlStore Maker(); readonly Maker make; readonly string home, data; readonly State state; readonly List<SqlPacs> pacs; readonly Thread work; readonly Timer beat; readonly SqlTimes times; readonly string statusFile, archFile; readonly ManualResetEvent wake = new ManualResetEvent(false); readonly object gate = new object();
        volatile bool quit, force; volatile Catalog cat; SqlStore db; int me, arch; readonly Dictionary<string, int> nos = new Dictionary<string, int>(StringComparer.Ordinal); int here; string archId = "", homeId = "";
        public readonly string Root; public readonly ConcurrentQueue<string> Log = new ConcurrentQueue<string>(); public static int Every = 2000, Beats = 15000, Retry = 5000, Slowest = 60000; public static bool Fill = true;
        // What the window shows. Phase: start, wait (another computer has it), pull, copy, follow, down, end
        public volatile string Phase = "start", Problem = "", Holder = "", Machine = Environment.MachineName; public DateTime DownSince; public long Done, Total, Waiting, Pushed; public volatile bool Idle, LostIt; public DateTime Last;
        // What the database told that the window has to take over: names and rules. The names here are not sent before the window has done that
        Dictionary<string, string> gotLinks, gotAes; HashSet<string> gotOff; public volatile string GotRules; volatile bool got, hold = true; public volatile int Changed;
        Dictionary<string, string> links, aes; HashSet<string> off; string rules, splits, splitDone; bool placed; public volatile string GotSplits; int listV, listDone = -1;
        public SqlFollow(SqlAt at, string data, string home, string root, State state, Catalog cat, List<SqlPacs> pacs) : this(delegate() { return SqlStore.Make(at); }, data, home, root, state, cat, pacs, null) { }
        public SqlFollow(Maker make, string data, string home, string root, State state, Catalog cat, List<SqlPacs> pacs, string machine)
        {
            if (machine != null) Machine = machine; this.make = make; this.data = data; this.home = home; this.state = state; this.cat = cat; this.pacs = pacs; Root = root; fresh = SqlHolds.IsFresh(home); statusFile = Win.Join(home, SqlPacs.FileOf(state.Target)); archFile = Win.Join(home, "sql-home.txt"); times = new SqlTimes(Win.Join(home, "sql-times-" + SqlPacs.FileOf(state.Target).Substring(7)));
            tagLog = new TagLog(Win.Join(home, "sql-tags.dat")); coder.Later = true; coder.OnBase = delegate(Key k, byte[] b) { tagLog.Add((char)66, k, new Key(), 0, 0, b); }; Scanner.OnId = Keep; beat = new Timer(delegate(object o) { try { times.Beat(state.LogLength); SaveIds(); } catch (Exception) { } }, null, 0, 1000); work = new Thread(Work); work.IsBackground = true; work.Priority = ThreadPriority.BelowNormal; work.Name = "SQL"; work.Start();
        }
        public Catalog Cat { get { return cat; } set { if (cat != value) { cat = value; catTry = false; wake.Set(); } } }
        volatile bool catTry;   // this list of files has been compared
        // The window has changed the names, the AE titles or the rules
        public void Lists(Dictionary<string, string> links, Dictionary<string, string> aes, IEnumerable<string> off, string rules) { Lists(links, aes, off, rules, new Splits().Pack()); }
        // splits: Splits.Pack(). It is always saved, also when no name is split, so that a list that is missing is seen
        public void Lists(Dictionary<string, string> links, Dictionary<string, string> aes, IEnumerable<string> off, string rules, string splits) { lock (gate) { this.splits = splits; this.links = links; this.aes = aes; this.off = new HashSet<string>(off, StringComparer.Ordinal); this.rules = rules; listV++; } }
        // True once when the database had names that the window should take over
        public bool Took(out Dictionary<string, string> links, out Dictionary<string, string> aes, out HashSet<string> off) { lock (gate) { links = gotLinks; aes = gotAes; off = gotOff; bool y = got; got = false; gotLinks = gotAes = null; gotOff = null; return y; } }
        public void Release() { hold = false; wake.Set(); }
        public void TryNow() { wake.Set(); }
        // Take the archive from the computer that has it
        public void TakeOver() { force = true; LostIt = false; wake.Set(); }
        public static string IdOf(string home) { string f = Win.Join(home, "sql-home.txt"); if (!File.Exists(f)) return ""; string[] p = File.ReadAllText(f).Split('\t'); return p.Length > 2 ? p[2].Trim() : ""; }
        // Has the archive been in a database, and has nobody said yes to go on without it? A list that cannot be read counts as yes
        public static bool Shares(string home) { string f = Win.Join(home, "sql-home.txt"); if (!File.Exists(f) || SqlHolds.IsAlone(home)) return false; string[] p = File.ReadAllText(f).Split('\t'); return p.Length < 3 || p[2].Trim().Length > 0; }
        // Something from another computer is not known here, and the database is not used any more or is changed for another one. Nothing is sent until it has been read there, or the user says yes
        public static void Keep(string home) { SqlHolds.Fresh(home, IdOf(home)); }
        // Holds from another computer are read but not used yet. The archive must be opened again
        public static bool Waits(string home) { return SqlHolds.Waiting(home).Length > 0; }
        // Everything is read, but the stop stays: something was damaged, or it belongs to another database
        public bool Unread { get { string p = Phase; return fresh && !GotHolds && (p == "copy" || p == "follow"); } }
        // What is damaged in the database, so nothing may be sent and nothing there is replaced before the user has said yes
        public volatile string Harm = ""; bool badHolds; void Hurt(string what) { Harm = what; SqlHolds.Fresh(home, archId); fresh = true; Stops++; Say("error", what + ". Nothing is sent"); }
        // Grows when a sending that runs must stop: another computer has the archive, or has sent, held or changed something
        public volatile int Stops;
        // News that the window has not taken yet
        public bool HasNews { get { return got; } }
        // "" = sending may start. wait: only for a moment. held: another computer has the archive
        public string MaySend(out bool held) { held = false; string p = Phase; if (p == "wait" || (p == "down" || p == "start") && Holder.Length > 0) { held = true; return Holder; } if (p == "start" && Problem.Length == 0 || p == "pull" || got || GotHolds || fresh) return "wait"; return ""; }
        // Another computer holds something that is not known here. The window opens the archive again, and it is taken over then
        public volatile bool GotHolds; volatile bool fresh, heldDone; string heldKey = ""; long heldAt, heldWait; public static bool IsFresh(string home) { return SqlHolds.IsFresh(home); }
        // The user goes on without the first reading. f: the one that runs, or null. If the database comes back everything is read as usual
        public static void Alone(string home, SqlFollow f) { SqlHolds.Alone(home); SqlHolds.Ready(home); if (SqlHolds.IsFresh(home)) throw new IOException("The file cannot be deleted: sql-first.txt"); if (f != null) { f.fresh = false; f.Harm = ""; f.wake.Set(); } }
        void Say(string level, string s) { Log.Enqueue(level + "|Database: " + s); }

        // ---- the thread
        void Work()
        {
            int wait = Retry; bool told = false;
            while (!quit)
            {
                try
                {
                    if (db == null) { Connect(); if (Problem.Length > 0 && told) Say("info", "it answers again. The rest is copied now"); Problem = ""; told = false; wait = Retry; }
                    if (Phase == "wait" || Phase == "start") { SqlArchive a; if (!db.Take(arch, me, force, out a)) { string h = a.Holder.Length > 0 ? a.Holder : "another computer"; if (Holder != h) Say("warn", h + " works with this archive. Nothing is saved from here until it is done"); if (Holder != h) Stops++; Holder = h; Phase = "wait"; Rest(Beats); continue; } force = false; Holder = ""; LostIt = false; Pull(); }
                    bool more = Step(); Last = DateTime.UtcNow; Idle = !more; if (!more) { Phase = "follow"; Waiting = 0; if (!Filler()) Rest(Every); if (clock.ElapsedMilliseconds > Beats) { SqlArchive a; if (!db.Take(arch, me, false, out a)) throw new SqlLost(); clock.Restart(); } }
                }
                catch (SqlLost) { LostIt = true; Stops++; Phase = "start"; Say("warn", "another computer has taken over this archive"); }
                catch (Exception e)
                {
                    if (quit) break; Drop(); Idle = false; string s = SqlNet.Say(e); if (SqlNet.Number(e) == -2 || e is TimeoutException) size = Math.Max(200, size / 4); if (Problem.Length == 0) DownSince = DateTime.Now; Problem = s; if (Phase != "wait") Phase = "down"; if (!told) { told = true; Say("warn", s + ". The work goes on, and the rest is copied when it answers"); if (SqlNet.Number(e) == 0) Say("info", e.GetType().Name + " " + e.StackTrace); }
                    Rest(wait); wait = Math.Min(Slowest, wait * 2);
                }
            }
            try { if (db != null && arch > 0 && Phase != "wait") { DateTime end = DateTime.UtcNow.AddSeconds(2); while (DateTime.UtcNow < end && Step()) { } db.Leave(arch, me); } } catch (Exception) { } Drop(); Phase = "end";
        }
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        void Rest(int ms) { if (!quit) wake.WaitOne(ms); wake.Reset(); }
        void Drop() { SqlStore d = db; db = null; tails.Clear(); walk = null; catTry = false; listDone = -1; deedsDone = ""; if (d != null) try { d.Dispose(); } catch (Exception) { } }
        // At most 3 seconds. What is not copied is copied the next time the program is open
        public void Dispose() { if (quit) return; if (Scanner.OnId == (Action<Rec, Head>)Keep) Scanner.OnId = null; beat.Dispose(); SaveIds(); quit = true; wake.Set(); if (!work.Join(3000)) { SqlStore d = db; if (d != null) ThreadPool.QueueUserWorkItem(delegate(object o) { try { d.Dispose(); } catch (Exception) { } }); } }

        // ---- who is who
        void Identity()
        {
            if (homeId.Length > 0) return; if (File.Exists(archFile)) { string[] p = File.ReadAllText(archFile).Split('\t'); if (p.Length > 2) { archId = p[2]; if (p[1] == Machine && p[0].Length > 0) homeId = p[0]; } } if (homeId.Length == 0) homeId = Guid.NewGuid().ToString("N"); SaveIdentity();
        }
        void SaveIdentity() { Saver.Write(archFile, homeId + "\t" + Machine + "\t" + archId); }
        // The same folder has the same key on all computers that reach it over the network. A local disk belongs to one computer
        public static Key RootKey(string root, string machine) { string p = ""; try { p = Win.Real(root); if (p.Length == 0) p = Win.Unc(root); } catch (Exception) { } if (p.Length == 0) p = root; p = p.TrimEnd('\\').ToLowerInvariant(); return SqlTab.KeyOf(p.StartsWith(@"\\", StringComparison.Ordinal) ? "" : machine.ToLowerInvariant(), p); }
        public static void Join(string home, string archive) { Directory.CreateDirectory(home); string f = Win.Join(home, "sql-home.txt"); if (File.Exists(f)) { string[] p = File.ReadAllText(f).Split('\t'); if (p.Length > 2 && p[2] == archive) return; } Saver.Write(f, "\t\t" + archive); }
        static Key PacsKey(string at, string machine) { string s = at.Trim().ToLowerInvariant(); bool local = s.StartsWith("127.", StringComparison.Ordinal) || s.StartsWith("localhost", StringComparison.Ordinal) || s.StartsWith("[::1]", StringComparison.Ordinal) || s.StartsWith("::1", StringComparison.Ordinal); return SqlTab.KeyOf(local ? machine.ToLowerInvariant() : "", s); }
        void Connect()
        {
            Phase = "start"; Identity(); SqlStore d = make(); try { d.Open(); me = d.Computer(homeId, Machine, Environment.UserName); SqlArchive a = d.Archive(archId, RootKey(Root, Machine), Root, me); arch = a.No; if (a.Id != archId) { archId = a.Id; SaveIdentity(); } } catch (Exception) { d.Dispose(); throw; } db = d; if (size < d.Batch) size = d.Batch; clock.Restart();
        }
        int PacsNo(string id) { int n; if (nos.TryGetValue(id, out n)) return n; SqlPacs p = pacs.Find(delegate(SqlPacs x) { return x.Id == id; }); string at = p == null || p.At.Length == 0 ? id : p.At; n = db.Pacs(arch, PacsKey(at, Machine), p == null || p.Name.Length == 0 ? id : p.Name, at); return nos[id] = n; }

        // ---- what others have done since this computer was here
        readonly Dictionary<string, SqlTail> tails = new Dictionary<string, SqlTail>(StringComparer.Ordinal); Dictionary<string, SqlCursor> cursors; bool oldFix, oldStatus; KeyMap fromFix = new KeyMap(true), fromStatus = new KeyMap(true);
        SqlCursor Get(string name) { SqlCursor c; return cursors.TryGetValue(name, out c) ? c : null; }
        SqlTail Tail(string name, string file, out bool same) { SqlTail t = new SqlTail(file); same = t.Begin(Get(name)); tails[name] = t; return t; }
        // Images that were changed here and are not in the database yet
        KeyMap Pending(string file, SqlCursor from) { KeyMap m = new KeyMap(false); SqlTail t = new SqlTail(file); t.Begin(from); while (t.Read(8 << 20, delegate(char op, Key k, string a, string b, long at) { if ("VZY".IndexOf(op) < 0) m.Set(k, 0); })) { } return m; }
        void Pull()
        {
            Phase = "pull"; SqlHolds.Together(home); Harm = ""; badHolds = false; state.Torn = 0; bool torn = false; int lost = 0; nos.Clear(); if (state.Problem.Length > 0) throw new DmException(state.Problem.TrimEnd('.')); state.Safe(); cursors = db.Cursors(arch, me); here = PacsNo(state.Target); string edited = Win.Join(home, "edited.dat"), typed = Win.Join(home, "typed.dat"), st = "status:" + here;
            KeyMap changed = new KeyMap(false); long n = 0, now = db.Now(); KeyMap mine = Pending(edited, Get("edited")); fromFix = new KeyMap(true); fromStatus = new KeyMap(true);
            Dictionary<string, string> gl = new Dictionary<string, string>(StringComparer.Ordinal), ga = new Dictionary<string, string>(StringComparer.Ordinal); HashSet<string> go = new HashSet<string>(StringComparer.Ordinal); string gr = null; bool any = false;
            db.Read(SqlTab.Typed, arch, 0, Since("Typed"), me, delegate(SqlRow r) { if (!SqlTab.Typed.Whole(r)) { if (state.Typed.Text(r.K) == r.Text(0)) return; lost++; if (state.HoldFix(r.K, State.Broken)) { changed.Set(r.K, 0); n++; } return; } if (!mine.Has(r.K) || state.Typed.Text(r.K).Length == 0) state.Typed.Set(r.K, r.Text(0)); });
            db.Read(SqlTab.Corrections, arch, 0, Since("Corrections"), me, delegate(SqlRow r) { bool own = mine.Has(r.K); if (state.TakeFix(r, own)) { changed.Set(r.K, 0); n++; } if (!own) fromFix.Set(r.K, r.H); if (quit) throw new DmException("Stopped"); });
            mine = Pending(statusFile, Get(st)); db.Read(SqlTab.Status, arch, here, Since("Status" + here), me, delegate(SqlRow r) { bool own = mine.Has(r.K); if (state.TakeStatus(r, own)) { changed.Set(r.K, 0); n++; } if (!own) fromStatus.Set(r.K, r.H); Done = n; if (quit) throw new DmException("Stopped"); });
            db.Read(SqlTab.Clinics, arch, 0, Since("Clinics"), me, delegate(SqlRow r) { if (!SqlTab.KeyOf(r.Text(0)).Equals(r.K) || !SqlTab.Clinics.Whole(r)) { torn = true; return; } gl[r.Text(0)] = r.Text(1); any = true; });
            db.Read(SqlTab.Aes, arch, here, Since("Aes" + here), me, delegate(SqlRow r) { if (!SqlTab.KeyOf(r.Text(0)).Equals(r.K) || !SqlTab.Aes.Whole(r)) { torn = true; return; } ga[r.Text(0)] = r.Text(1); if (r.Num(2) != 0) go.Add(r.Text(0)); any = true; }); db.Read(SqlTab.Rules, arch, 0, Since("Clinics"), me, delegate(SqlRow r) { if (!SqlTab.Rules.Whole(r)) { torn = true; return; } gr = r.Text(0); any = true; }); string gs = null; db.Read(SqlTab.Splits, arch, 0, Since("Clinics"), me, delegate(SqlRow r) { if (!SqlTab.Splits.Whole(r)) { torn = true; return; } gs = r.Text(0); any = true; });
            if (!state.Safe()) throw new DmException("What was read could not be saved here: " + state.Problem); foreach (string s in new string[] { "Typed", "Corrections", "Status" + here }) SetSince(s, now);
            lost += state.Torn; if (lost > 0) Say("warn", lost.ToString("N0", CultureInfo.InvariantCulture) + (lost == 1 ? " row" : " rows") + " about images from another computer are damaged in the database. A correction that cannot be read holds its image, and an image is not called sent"); if (torn) Hurt("Clinic links, AE titles or corrections from another computer are damaged in the database");
            if (changed.Count > 0 || any) Stops++; if (changed.Count > 0) { Catalog c = cat; if (c != null) { state.Uncheck(c, changed); state.Apply(c); } Changed++; Say("info", changed.Count.ToString("N0", CultureInfo.InvariantCulture) + (changed.Count == 1 ? " image was" : " images were") + " sent or corrected on another computer. That is known here now"); }
            if (any) { hold = true; lock (gate) { gotLinks = gl; gotAes = ga; gotOff = go; if (!string.IsNullOrEmpty(gr)) GotRules = gr; if (gs != null) GotSplits = gs; got = true; } } else hold = false; pulled = now; tails.Clear(); bool same; Tail("edited", edited, out same); oldFix = !same; Tail("typed", typed, out same); Tail(st, statusFile, out same); oldStatus = !same; Tail("ids", Win.Join(home, "sql-ids.dat"), out same);
            others = null; walk = null; catTry = false; listDone = -1; splitDone = null; placed = false; deedsDone = ""; idsKnown = null; tagsKnown = null; idCat = null; settingsDone = null; Held(); Phase = "copy";
        }
        void Held()
        {
            heldDone = false; heldKey = ""; long h = 0; if (GotHolds) return; string old = SqlHolds.Waiting(home); if (old.Length > 0 && old != archId) { GotHolds = true; return; } bool any = Server(SqlTab.Holds, 0).Get(SqlHolds.K, out h); if (any) { string own = HoldSet.Of(home, state.Fixes).Text(Root); string[] was = SqlHolds.Known(home, archId); if (SqlHolds.Row(own).H == h) SqlHolds.Know(home, archId, h, h.ToString("x")); else if (was == null || was[1] != h.ToString("x")) { SqlRow r = null; bool mine = false; db.Read(SqlTab.Holds, arch, 0, 0, me, delegate(SqlRow x) { r = x; }); if (r == null) { mine = true; db.Read(SqlTab.Holds, arch, 0, 0, 0, delegate(SqlRow x) { r = x; }); } if (r != null) { try { HoldSet.Read(SqlHolds.Open(r), Root); } catch (DmException) { badHolds = true; Hurt("What another computer holds back is damaged in the database"); return; } SqlHolds.Wait(home, archId, Root, r, mine); GotHolds = true; Stops++; Say("info", "another computer holds images or has made choices that are not known here. They are used from now on"); return; } } }
            if (fresh && Harm.Length == 0) { SqlHolds.Ready(home, archId); fresh = SqlHolds.IsFresh(home); }
        }
        static string Stamp(string f) { Info i; return Fs.Stat(f, out i) == 0 ? i.Size + "|" + i.Written : "-"; }
        // True when there may be more. A long list of repairs is not written again and again while they are made
        bool Holds()
        {
            if (Harm.Length > 0) return false; long now = Environment.TickCount; if (heldDone && Math.Abs(now - heldAt) < heldWait && !quit) return false; string k = state.Hiding + "|" + Stamp(Win.Join(home, State.HideName)) + "|" + Stamp(Win.Join(home, Choices.Name)) + "|" + state.Fixes.Ver; if (heldDone && k == heldKey) return false; System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            SqlRow r = SqlHolds.Row(HoldSet.Of(home, state.Fixes).Text(Root)); long h; string[] was = SqlHolds.Known(home, archId); bool any = Server(SqlTab.Holds, 0).Get(SqlHolds.K, out h); if (!any || badHolds || was == null || was[2] != r.H.ToString("x")) { if (!any || h != r.H) { List<SqlRow> l = new List<SqlRow>(); l.Add(r); Write(SqlTab.Holds, 0, l, null, null, null); } SqlHolds.Know(home, archId, r.H, r.H.ToString("x")); }
            heldKey = k; heldDone = true; heldAt = Environment.TickCount; heldWait = Math.Max(500, w.ElapsedMilliseconds * 20); return true;
        }
        long pulled; long Since(string t) { SqlCursor c = Get("pull:" + t); return c == null ? 0 : c.Pos; } void SetSince(string t, long n) { SqlCursor c = new SqlCursor(); c.Pos = n; db.Write(SqlTab.Rules, arch, 0, me, null, null, "pull:" + t, c); cursors["pull:" + t] = c; }

        // ---- from here to the database
        public volatile bool Behind;   // what a scan has found is not saved yet
        int size = 5000; List<KeyValuePair<string, SqlPacs>> others; IEnumerator<bool> walk; string deedsDone = ""; long deedsAt;
        void Write(SqlTab t, int p, List<SqlRow> rows, List<Key> gone, string cursor, SqlCursor c)
        {
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); if (rows != null && rows.Count > size && cursor == null) { for (int i = 0; i < rows.Count; i += size) db.Write(t, arch, p, me, rows.GetRange(i, Math.Min(size, rows.Count - i)), null, null, null); } else db.Write(t, arch, p, me, rows, gone, cursor, c);
            long ms = w.ElapsedMilliseconds; if (rows != null && rows.Count >= size && ms < 1500) size = Math.Min(50000, size * 2); else if (ms > 8000) size = Math.Max(200, size / 2); if (rows != null) Interlocked.Add(ref Pushed, rows.Count); if (cursor != null) cursors[cursor] = c; clock.Restart();
        }
        // Copies a little of everything, so what is sent now is there soon also when millions of files are being copied. False when there is nothing left
        bool Step()
        {
            if (state.Problem.Length > 0) { Rest(1000); return true; } bool more = Fixes(); more |= TypedOnes(); more |= Statuses(); if (GotHolds) return more; more |= Holds(); if (quit) return more; more |= Others(); more |= Lists(); more |= Deeds(); more |= Own(); if (Scanner.Scans > 0) { Behind = true; return more | Lines(); } bool found = Ids(); more |= Move(); found |= Tags(); Behind = found; more |= found; more |= Files(); return more;   // Move before Tags: what the scan has read now is newer. While a scan runs, what it finds waits in files here, so the scan has the processors and the disk for itself
        }
        bool Fixes()
        {
            SqlTail t = tails["edited"]; Dictionary<Key, string> l = new Dictionary<Key, string>(); bool y = t.Read(Math.Max(64 << 10, size * 60L), delegate(char op, Key k, string a, string path, long at) { if ("VZY".IndexOf(op) >= 0) return; string p; if (!l.TryGetValue(k, out p) || path.Length > 0) l[k] = path; });
            if (y) { List<SqlRow> r = new List<SqlRow>(l.Count); foreach (KeyValuePair<Key, string> k in l) { SqlRow x = state.FixRow(k.Key, k.Value); long h; if (x.Text(8) == State.Broken) continue; /* only this computer needs to look at it */ if (!fromFix.Get(k.Key, out h) || h != x.H) r.Add(x); } Write(SqlTab.Corrections, 0, r, null, "edited", t.Cursor); return true; }
            // The list was written again since the last time. What the database has and the list does not know is held
            if (oldFix) { KeyMap known = Server(SqlTab.Corrections, 0), lost = new KeyMap(false); long none = SqlTab.Corrections.Row(new Key(), (byte)0, 0L, 0L, null, null, 0L, 0L, 0L, null).H; int n = 0; foreach (KeyValuePair<Key, long> k in known.All()) if (k.Value != none && state.FixRow(k.Key, null).H == none) lost.Set(k.Key, 0); if (lost.Count > 0) db.Read(SqlTab.Corrections, arch, 0, 0, 0, delegate(SqlRow r) { if (lost.Has(r.K) && state.TakeFix(r, false)) { state.HoldFix(r.K); n++; } }); oldFix = false; if (n > 0) { Catalog c = cat; if (c != null) state.Apply(c); Changed++; Say("warn", n.ToString("N0", CultureInfo.InvariantCulture) + " images are held, because the database has corrections that this computer does not know"); return true; } }
            return false;
        }
        bool TypedOnes() { SqlTail t = tails["typed"]; Dictionary<Key, bool> l = new Dictionary<Key, bool>(); if (!t.Read(1 << 20, delegate(char op, Key k, string a, string p, long at) { if (op == 'N') l[k] = true; })) return false; List<SqlRow> r = new List<SqlRow>(); foreach (Key k in l.Keys) r.Add(SqlTab.Typed.Row(k, state.Typed.Text(k))); Write(SqlTab.Typed, 0, r, null, "typed", t.Cursor); return true; }
        sealed class Said { public string Text; public long At; }
        bool Statuses()
        {
            string name = "status:" + here; SqlTail t = tails[name]; Dictionary<Key, Said> l = new Dictionary<Key, Said>(); bool y = t.Read(Math.Max(64 << 10, size * 30L), delegate(char op, Key k, string a, string p, long at) { if (op == 'Z') return; Said s; if (!l.TryGetValue(k, out s)) l[k] = s = new Said(); if (op == 'S' || op == 'D' || op == 'K') { s.Text = op == 'K' ? "The PACS already had it" : a; s.At = at; } }); Waiting = Math.Max(0, t.Length - t.Pos) / 30;
            if (y) { List<SqlRow> r = new List<SqlRow>(l.Count); foreach (KeyValuePair<Key, Said> k in l) { SqlRow x = state.StatusRow(k.Key, k.Value.Text, k.Value.Text == null ? null : times.Of(k.Value.At)); long h; if (!fromStatus.Get(k.Key, out h) || h != x.H) r.Add(x); } Write(SqlTab.Status, here, r, null, name, t.Cursor); return true; }
            if (oldStatus) { KeyMap known = Server(SqlTab.Status, here); List<SqlRow> r = new List<SqlRow>(); foreach (KeyValuePair<Key, long> k in known.All()) { SqlRow x = state.StatusRow(k.Key, null, null); if (x.H != k.Value) r.Add(x); } if (r.Count > 0) Write(SqlTab.Status, here, r, null, null, null); oldStatus = false; }
            return false;
        }
        KeyMap Server(SqlTab t, int p) { KeyMap m = new KeyMap(true); db.Keys(t, arch, p, delegate(Key k, long h) { m.Set(k, h); if (quit) throw new DmException("Stopped"); }); return m; }
        // What was sent from this folder to other PACS. Those lists do not change now
        bool Others()
        {
            if (others == null) { others = new List<KeyValuePair<string, SqlPacs>>(); foreach (string f in Directory.GetFiles(home, "status-*.dat")) { if (string.Equals(f, statusFile, StringComparison.OrdinalIgnoreCase)) continue; SqlPacs p = pacs.Find(delegate(SqlPacs x) { return string.Equals(SqlPacs.FileOf(x.Id), Path.GetFileName(f), StringComparison.OrdinalIgnoreCase); }); if (p != null) others.Add(new KeyValuePair<string, SqlPacs>(f, p)); } }
            if (others.Count == 0) return false; KeyValuePair<string, SqlPacs> o = others[0]; int no = PacsNo(o.Value.Id); string name = "status:" + no; if (no == here) { others.RemoveAt(0); return true; } SqlTail t = new SqlTail(o.Key); SqlCursor c = Get(name); if (t.Begin(c) && c != null && new FileInfo(o.Key).Length <= c.Pos) { others.RemoveAt(0); return true; }
            KeyMap st = new KeyMap(true, true), bad = new KeyMap(true); List<string> why = new List<string>(); Dictionary<string, int> ids = new Dictionary<string, int>(StringComparer.Ordinal); t.Begin(null);
            while (t.Read(8 << 20, delegate(char op, Key k, string a, string p, long at) { long m = 0; if (op == 'S') st.Set(k, 1, 0); else if (op == 'D') st.Set(k, 1, t.num); else if (op == 'K') st.Set(k, 2, t.num); else if (op == 'B') st.Set(k, 3, 0); else if (op == 'R') st.Set(k, 4, 0); else if (op == 'U') st.Set(k, 0, 0); else if (op == 'E') { int i; if (!ids.TryGetValue(a, out i)) { ids[a] = i = why.Count; why.Add(a); } bad.Set(k, i); if (!st.Get(k, out m)) st.Set(k, 0, 0); return; } else if (op != 'X') return; bad.Remove(k); })) { }
            KeyMap known = Server(SqlTab.Status, no); List<SqlRow> r = new List<SqlRow>(); foreach (KeyValuePair<Key, long> k in st.All()) { long v, m, i, h; st.Get(k.Key, out v, out m); SqlRow x = SqlTab.Status.Row(k.Key, (byte)v, m, bad.Get(k.Key, out i) ? why[(int)i] : null, null, null); if (known.Get(k.Key, out h) && h == x.H) continue; r.Add(x); if (r.Count >= size) { Write(SqlTab.Status, no, r, null, null, null); r.Clear(); if (quit) return true; } } Write(SqlTab.Status, no, r, null, name, t.Cursor); others.RemoveAt(0); return true;
        }
        bool Lists()
        {
            Dictionary<string, string> l, a; HashSet<string> o; string f, p; int v; lock (gate) { l = links; a = aes; o = off; f = rules; p = splits; v = listV; } if (hold || Harm.Length > 0 || l == null || v == listDone) return false; List<SqlRow> r = new List<SqlRow>(); if (p != splitDone) { r.Add(SqlTab.Splits.Row(SqlTab.KeyOf("splits"), p)); All(SqlTab.Splits, 0, r, null); splitDone = p; placed = false; r = new List<SqlRow>(); } foreach (KeyValuePair<string, string> k in l) if (k.Value.Length > 0) r.Add(SqlTab.Clinics.Row(SqlTab.KeyOf(k.Key), k.Key, k.Value)); All(SqlTab.Clinics, 0, r, delegate(Key k, SqlRow was) { return SqlTab.Clinics.Row(k, was.Text(0), ""); });
            r = new List<SqlRow>(); HashSet<string> names = new HashSet<string>(a.Keys, StringComparer.Ordinal); names.UnionWith(o); foreach (string n in names) { string t; if (!a.TryGetValue(n, out t)) t = ""; r.Add(SqlTab.Aes.Row(SqlTab.KeyOf(n), n, t, o.Contains(n))); } All(SqlTab.Aes, here, r, delegate(Key k, SqlRow was) { return SqlTab.Aes.Row(k, was.Text(0), "", false); });
            if (!string.IsNullOrEmpty(f)) { r = new List<SqlRow>(); r.Add(SqlTab.Rules.Row(SqlTab.KeyOf("rules"), f)); All(SqlTab.Rules, 0, r, null); } SetSince("Clinics", pulled); SetSince("Aes" + here, pulled); listDone = v; return true;
        }
        // Makes a small table equal to the rows. What is gone becomes an empty row, so other computers learn that it is gone
        void All(SqlTab t, int p, List<SqlRow> rows, Func<Key, SqlRow, SqlRow> none)
        {
            KeyMap known = Server(t, p); List<SqlRow> w = new List<SqlRow>(); HashSet<Key> all = new HashSet<Key>(); foreach (SqlRow r in rows) { long h; all.Add(r.K); if (!known.Get(r.K, out h) || h != r.H) w.Add(r); }
            if (none != null) { bool gone = false; foreach (KeyValuePair<Key, long> k in known.All()) if (!all.Contains(k.Key)) { gone = true; break; } if (gone) db.Read(t, arch, p, 0, 0, delegate(SqlRow r) { if (all.Contains(r.K)) return; SqlRow x = none(r.K, r); if (x.H != r.H) w.Add(x); }); } if (w.Count > 0) Write(t, p, w, null, null, null);
        }
        bool Deeds()
        {
            Report p = state.Rep as Report; long ms = Environment.TickCount; if (p == null || deedsDone.Length > 0 && Math.Abs(ms - deedsAt) < 5000) return false; deedsAt = ms; List<SqlRow> r = new List<SqlRow>(); StringBuilder all = new StringBuilder("-");
            foreach (Deed d in p.Deeds()) { long[] n = d.N; r.Add(SqlTab.Jobs.Row(SqlTab.KeyOf(homeId, state.Target, d.Id.ToString(CultureInfo.InvariantCulture), d.At.Ticks.ToString(CultureInfo.InvariantCulture)), d.What, d.Title, d.Note, (byte)d.How, SqlTimes.Sec(d.At.Ticks), (int)Math.Min(int.MaxValue, d.Seconds), n[0], n[1], n[2], n[3], n[4], n[5])); all.Append(r[r.Count - 1].H.ToString("x")); } string now = all.ToString(); if (now == deedsDone) return false;
            KeyMap known = Server(SqlTab.Jobs, here); r.RemoveAll(delegate(SqlRow x) { long h; return known.Get(x.K, out h) && h == x.H; }); if (r.Count > 0) Write(SqlTab.Jobs, here, r, null, null, null); deedsDone = now; return false;
        }
        // Lines of the log. Only from now on: the older ones are about other archives too
        readonly ConcurrentQueue<SqlRow> events = new ConcurrentQueue<SqlRow>(); long eventNo; readonly string run = Guid.NewGuid().ToString("N");
        public void Event(string level, string text) { if (events.Count > 20000) return; events.Enqueue(SqlTab.Events.Row(SqlTab.KeyOf(run, Interlocked.Increment(ref eventNo).ToString(CultureInfo.InvariantCulture)), SqlTimes.Sec(DateTime.Now.Ticks), level, Environment.UserName, text)); }
        bool Lines() { if (events.IsEmpty) return false; List<SqlRow> r = new List<SqlRow>(); foreach (SqlRow x in events) { r.Add(x); if (r.Count >= size) break; } Write(SqlTab.Events, 0, r, null, null, null); SqlRow o; for (int i = 0; i < r.Count; i++) events.TryDequeue(out o); return true; }

        // ---- the list of files
        // A name was split or put together: the clinic of each set of tags is another one now
        bool Places(Catalog c)
        {
            if (placed || c == null || listDone < 0) return false; placed = true; KeyMap known = Server(SqlTab.Sets, 0); List<SqlRow> r = new List<SqlRow>(); KeyMap twice = Twice(c), seen = new KeyMap(false); foreach (Meta m in c.Metas.ToArray()) { SqlRow x = SetRow(m, twice); if (seen.Has(x.K)) continue; seen.Set(x.K, 0); if (known.Has(x.K) && !Same(known, x)) r.Add(x); if (r.Count >= size) { Write(SqlTab.Sets, 0, r, null, null, null); r = new List<SqlRow>(); } } if (r.Count > 0) Write(SqlTab.Sets, 0, r, null, null, null); return true;
        }
        bool Files() { bool e = Lines(); Catalog c = cat; if (walk == null) { if (listDone < 0 || !heldDone) return e; if (Places(c)) return true; if (c == null || catTry) return e; catTry = true; walk = Copy(c).GetEnumerator(); } if (walk.MoveNext()) return true; walk = null; return cat != c; }
        static string Inside(string root, string path, out bool outside) { outside = false; if (path.Length == root.Length && path == root) return ""; string r = root.EndsWith("\\", StringComparison.Ordinal) ? root : root + "\\"; if (path.StartsWith(r, StringComparison.Ordinal)) return path.Substring(r.Length); outside = true; return path; }
        // A repair or a copy with a new ID can make a set that is the same as another one. It is one row with the files of both. Only those that are there more than once are in the answer
        static KeyMap Twice(Catalog c) { KeyMap all = new KeyMap(false), two = new KeyMap(false); foreach (Meta m in c.Metas.ToArray()) { Key k = SetRow(m).K; long n; if (!all.Get(k, out n)) { all.Set(k, m.Files); continue; } all.Set(k, n + m.Files); two.Set(k, n + m.Files); } return two; }
        static SqlRow SetRow(Meta m, KeyMap twice) { SqlRow r = SetRow(m); long n; return twice.Get(r.K, out n) ? SetRow(m, (int)n) : r; }
        internal static SqlRow SetRow(Meta m) { return SetRow(m, m.Files); }
        static SqlRow SetRow(Meta m, int count) { string place = m.Place; string[] v = m.V; string[] n = new string[v.Length]; bool cut = false; for (int i = 0; i < n.Length; i++) { n[i] = v[i] ?? ""; if (n[i].Length > 400 || SqlOdd.Is(n[i])) cut = true; } Key k = SqlTab.KeyOf(n); object[] o = new object[v.Length + 4]; o[v.Length + 3] = count; o[0] = SqlTab.Bytes(SqlTab.KeyOf(place)); o[v.Length + 2] = Splits.Text(place); for (int i = 0; i < n.Length; i++) o[i + 1] = n[i]; if (cut) { int z = 0; foreach (string s in n) z += Pack.Size(s); byte[] b = new byte[z]; z = 0; foreach (string s in n) z = Pack.Put(b, z, s); o[v.Length + 1] = b; } return SqlTab.Sets.Row(k, o); }
        static Key FileKey(string folder, string name) { return SqlTab.KeyOf(folder, name); }
        IEnumerable<bool> Copy(Catalog c)
        {
            List<Rec> files = c.Files; long stamp = c.Scanned.ToUniversalTime().Ticks; SqlArchive a; if (!db.Take(arch, me, false, out a)) throw new SqlLost(); long ni = 0, nb = 0; foreach (Rec q in files) if (q.Kind == Kind.Ok && !q.Dup) { ni++; nb += q.Size; } bool other = copied != null && copied != c; copied = c; if (!other && a.Scanned == stamp && a.Files == files.Count && a.Images == ni && a.Bytes == nb) yield break;
            if (a.Scanned > stamp) { Say("info", "the list of files in the database is newer than the one here, so it is kept. Scan here to replace it"); yield break; }
            Total = files.Count; Done = 0; if (Phase == "follow") Phase = "copy"; Say("info", "copies the list of " + Total.ToString("N0", CultureInfo.InvariantCulture) + " files"); System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); List<SqlRow> rows = new List<SqlRow>(); KeyMap known = Server(SqlTab.Sets, 0); yield return true; Dictionary<Meta, byte[]> sets = new Dictionary<Meta, byte[]>(); KeyMap seen = new KeyMap(false); int i = 0;
            KeyMap twice = Twice(c); foreach (Meta m in c.Metas) { SqlRow r = SetRow(m, twice); sets[m] = SqlTab.Bytes(r.K); if (seen.Has(r.K)) continue; seen.Set(r.K, 0); if (!Same(known, r)) rows.Add(r); if (rows.Count >= size) { Write(SqlTab.Sets, 0, rows, null, null, null); rows = new List<SqlRow>(); yield return true; } }
            if (rows.Count > 0) Write(SqlTab.Sets, 0, rows, null, null, null); rows = new List<SqlRow>(); List<Key> oldSets = Left(known, seen); yield return true;
            known = Server(SqlTab.Folders, 0); seen = new KeyMap(false); Folder last = null; bool far; Dictionary<string, string> rel = new Dictionary<string, string>(StringComparer.Ordinal);
            for (i = 0; i < files.Count; i++) { Folder d = files[i].D; if (d == last) continue; last = d; string p = Inside(c.Root, d.Path, out far); Key k = SqlTab.KeyOf(p); if (seen.Has(k)) continue; seen.Set(k, 0); SqlRow r = SqlTab.Folders.Row(k, p, far); if (!Same(known, r)) rows.Add(r); if (rows.Count >= size) { Write(SqlTab.Folders, 0, rows, null, null, null); rows = new List<SqlRow>(); yield return true; } }
            if (rows.Count > 0) Write(SqlTab.Folders, 0, rows, null, null, null); rows = new List<SqlRow>(); List<Key> oldFolders = Left(known, seen); yield return true;
            known = Server(SqlTab.Files, 0); yield return true; seen = new KeyMap(false); last = null; string at = ""; byte[] fk = null; Meta lm = null; byte[] sk = null; long images = 0, bytes = 0; HashSet<Key> now = new HashSet<Key>();
            // The first time the files go in the order of their keys, so the database only grows at its end. In any other order a large part of it is written again for each batch
            int[] order = null; if (files.Count > 20000 && known.Count < files.Count / 2)
            {
                ulong[] by = new ulong[files.Count]; order = new int[files.Count]; for (i = 0; i < by.Length; i++) { Rec f = files[i]; if (f.D != last) { last = f.D; at = Inside(c.Root, last.Path, out far); } by[i] = SqlStore.Turn(FileKey(at, f.Name).A); order[i] = i; if (i % 200000 == 199999) yield return true; }
                Array.Sort(by, order); last = null; yield return true;
            }
            for (i = 0; i < files.Count; i++)
            {
                Rec f = files[order == null ? i : order[i]]; if (f.D != last) { last = f.D; at = Inside(c.Root, last.Path, out far); fk = SqlTab.Bytes(SqlTab.KeyOf(at)); } if (f.M != lm) { lm = f.M; sk = null; if (lm != null && !sets.TryGetValue(lm, out sk)) sk = SqlTab.Bytes(SetRow(lm).K); } string name = f.Name; Kind kind = f.Kind; if (kind == Kind.Ok && !f.Dup) { images++; bytes += f.Size; }
                SqlRow r = SqlTab.Files.Row(FileKey(at, name), fk, lm == null ? null : sk, f.Sop.A == 0 ? null : SqlTab.Bytes(f.Sop), name, f.Size, f.Time, (byte)kind, (byte)((f.Dup ? 1 : 0) | (f.NoMeta ? 2 : 0) | (f.FullyRead ? 4 : 0) | (f.Is(Rec.Same) ? 8 : 0) | (f.Is(Rec.Flawed) ? 16 : 0) | (f.Is(Rec.Past) ? 32 : 0) | (f.Is(Rec.Late) ? 64 : 0)), f.Why, State.ProofOf(f)); long h; if (known.Get(r.K, out h)) { known.Remove(r.K); if (h == r.H) { Done = i + 1; if (i % 50000 == 0) yield return true; continue; } }
                if (!now.Add(r.K)) continue; rows.Add(r); if (rows.Count >= size) { Write(SqlTab.Files, 0, rows, null, null, null); rows = new List<SqlRow>(); now.Clear(); Done = i + 1; yield return true; }
            }
            if (rows.Count > 0) Write(SqlTab.Files, 0, rows, null, null, null); yield return true; List<Key> gone = new List<Key>(); foreach (KeyValuePair<Key, long> k in known.All()) gone.Add(k.Key); known = null; seen = null;
            for (i = 0; i < gone.Count; i += 20000) { List<Key> part = gone.GetRange(i, Math.Min(20000, gone.Count - i)); Write(SqlTab.Files, 0, null, part, null, null); yield return true; Write(SqlTab.Tags, 0, null, part, null, null); yield return true; } if (oldFolders.Count > 0) Write(SqlTab.Folders, 0, null, oldFolders, null, null); yield return true; if (oldSets.Count > 0) Write(SqlTab.Sets, 0, null, oldSets, null, null);
            db.Stamp(arch, me, stamp, c.Full, files.Count, images, bytes); Done = Total; Say("info", "the list of files is copied, in " + Meter.Text(w.Elapsed.TotalSeconds));
        }
        Catalog copied;   // the list that was compared last. A repair or a choice makes a new one with the same time
        static bool Same(KeyMap known, SqlRow r) { long h; return known.Get(r.K, out h) && h == r.H; }
        static List<Key> Left(KeyMap known, KeyMap seen) { List<Key> l = new List<Key>(); foreach (KeyValuePair<Key, long> k in known.All()) if (!seen.Has(k.Key)) l.Add(k.Key); return l; }

        // ---- the text of the image IDs. The list here only has a number for each. The scan tells the text on its way, and for files that were scanned before the headers are read when nothing else is done
        readonly ConcurrentQueue<KeyValuePair<Key, string>> newIds = new ConcurrentQueue<KeyValuePair<Key, string>>(); readonly object idIo = new object(); KeyMap idsKnown; int idAt; public volatile bool Busy = true; public bool IdsDone { get; private set; }
        void Keep(Rec r, Head h) { if (r.Sop.A != 0) newIds.Enqueue(new KeyValuePair<Key, string>(r.Sop, h.Str(0x00080018))); if (AllTags) { Key of; byte[] b = null; try { b = coder.Pack(h, out of); if (b != null) tagLog.Add((char)65, KeyOf(Root, r), of, r.Size, r.Time, b); } catch (Exception) { } } }
        // All tags of every image, when that is chosen. The scan tells them on its way. Files that were scanned before are read when nothing else is done
        public volatile bool AllTags; public string Settings; string settingsDone; readonly TagCoder coder = new TagCoder(); readonly TagLog tagLog; public long TagsAt, TagsOf;
        public static Key KeyOf(string root, Rec r) { bool far; return FileKey(Inside(root, r.D.Path, out far), r.Name); }
        static long Mark(long size, long time) { return size * 1000003 ^ time; }
        static SqlRow TagRow(Key k, Key of, long size, long time, byte[] b) { SqlRow r = new SqlRow(); r.K = k; r.V = new object[] { SqlTab.Bytes(of), size, time, b }; r.H = Mark(size, time); return r; }
        static SqlRow BaseRow(Key k, byte[] b) { SqlRow r = new SqlRow(); r.K = k; r.V = new object[] { b }; r.H = (long)k.A; return r; }
        bool Tags()
        {
            SqlCursor c = Get("tags"); long at = c == null ? 0 : c.Pos; Dictionary<Key, SqlRow> a = new Dictionary<Key, SqlRow>(), b = new Dictionary<Key, SqlRow>(); long to = tagLog.Read(at, Math.Min(size, 5000), delegate(char kind, Key k, Key of, long z, long t, byte[] d) { if (kind == (char)66) b[k] = BaseRow(k, TagCoder.Press(d)); else a[k] = TagRow(k, of, z, t, TagCoder.Press(d)); }); SqlCursor n = new SqlCursor();
            if (to < 0) { tagLog.Clear(long.MaxValue); Write(SqlTab.Tags, 0, null, null, "tags", n); return true; } if (to == at) { if (at > 0 && tagLog.Clear(at)) Write(SqlTab.Tags, 0, null, null, "tags", n); return false; }
            if (b.Count > 0) Write(SqlTab.TagBases, 0, b.Values.ToList(), null, null, null); n.Pos = to; Write(SqlTab.Tags, 0, a.Values.ToList(), null, "tags", n); return true;
        }
        bool Own() { string s = Settings; if (s == null || s == settingsDone) return false; List<SqlRow> r = new List<SqlRow>(); r.Add(SqlTab.Settings.Row(SqlTab.KeyOf(homeId), Machine, SqlTimes.Sec(DateTime.Now.Ticks), s)); Write(SqlTab.Settings, 0, r, null, null, null); settingsDone = s; return false; }
        void SaveIds() { tagLog.Save(); lock (idIo) while (!newIds.IsEmpty) { Pen p = new Pen(); KeyValuePair<Key, string> x; int id = 0; while (p.N < 4 << 20 && newIds.TryDequeue(out x)) { p.Byte('T'); p.Var((ulong)id); p.Str(x.Value); p.Byte('N'); p.Key(x.Key); p.Var((ulong)id++); } p.Close(); try { using (FileStream f = new FileStream(Win.Join(home, "sql-ids.dat"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) f.Write(p.B, 0, p.N); } catch (Exception) { } } }
        bool Ids()
        {
            SqlTail t = tails["ids"]; Dictionary<Key, string> l = new Dictionary<Key, string>(); if (!t.Read(Math.Max(64 << 10, size * 100L), delegate(char op, Key k, string s, string p, long at) { if (op == 'N') l[k] = s; })) { string f = t.File; if (t.Pos > 0) lock (idIo) { try { if (newIds.IsEmpty && File.Exists(f) && new FileInfo(f).Length <= t.Pos) { File.Delete(f); SqlCursor z = new SqlCursor(); db.Write(SqlTab.ImageIds, arch, 0, me, null, null, "ids", z); cursors["ids"] = z; t.Begin(null); } } catch (IOException) { } } return false; }
            List<SqlRow> r = new List<SqlRow>(l.Count); foreach (KeyValuePair<Key, string> k in l) { r.Add(SqlTab.ImageIds.Row(k.Key, k.Value)); if (idsKnown != null) idsKnown.Set(k.Key, 0); } Write(SqlTab.ImageIds, 0, r, null, "ids", t.Cursor); return true;
        }
        // False when there is nothing to do
        bool Filler()
        {
            Catalog c = cat; bool all = AllTags; if (!Fill || Busy || c == null || IdsDone && idCat == c && tagsDone == all || quit) return false; if (idsKnown == null) { idsKnown = new KeyMap(false); db.Keys(SqlTab.ImageIds, arch, 0, delegate(Key k, long h) { idsKnown.Set(k, 0); }); } if (all && tagsKnown == null) tagsKnown = Server(SqlTab.Tags, 0); if (idCat != c || tagsDone != all) { if (idCat != c && idCat != null && all) tagsKnown = Server(SqlTab.Tags, 0); idCat = c; tagsDone = all; idAt = 0; IdsDone = false; TagsOf = c.Files.Count; }
            List<SqlRow> r = new List<SqlRow>(), t = new List<SqlRow>(), b = new List<SqlRow>(); if (fill == null) { fill = new Head(); fillCoder = new TagCoder(); } Head d = fill; fillCoder.OnBase = delegate(Key k, byte[] x) { b.Add(BaseRow(k, x)); }; HashSet<Key> now = new HashSet<Key>(); System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); List<Rec> l = c.Files;
            while (idAt < l.Count && w.ElapsedMilliseconds < 1000 && r.Count < size && t.Count < size && !Busy && !quit)
            {
                Rec f = l[idAt++]; if (f.Sop.A == 0) continue; bool id = !idsKnown.Has(f.Sop); Key fk = new Key(); long h; bool tag = false; if (all && (f.Kind == Kind.Ok || f.Kind == Kind.Held)) { fk = KeyOf(Root, f); tag = !tagsKnown.Get(fk, out h) || h != Mark(f.Size, f.Time); } if (!id && !tag) continue;
                try { if (d.Load(f.Path) != Kind.Ok || !Scanner.SopOf(d).Equals(f.Sop) || d.FileLen != f.Size) continue; if (id && now.Add(f.Sop)) { r.Add(SqlTab.ImageIds.Row(f.Sop, d.Str(0x00080018))); idsKnown.Set(f.Sop, 0); } Key of; byte[] x; if (tag && now.Add(fk) && (x = fillCoder.Pack(d, out of)) != null) { t.Add(TagRow(fk, of, f.Size, f.Time, x)); tagsKnown.Set(fk, Mark(f.Size, f.Time)); } } catch (Exception) { }
            }
            TagsAt = idAt; if (b.Count > 0) Write(SqlTab.TagBases, 0, b, null, null, null); if (t.Count > 0) Write(SqlTab.Tags, 0, t, null, null, null); if (r.Count > 0) Write(SqlTab.ImageIds, 0, r, null, null, null); if (idAt >= l.Count) IdsDone = true; return true;
        }
        Head fill; TagCoder fillCoder; KeyMap tagsKnown; bool tagsDone;
        // Another database was used before. Its tags are taken over, so the files are not read once more
        public SqlAt From;
        bool Move()
        {
            SqlAt o = From; if (o == null || !AllTags) return false; From = null; try
            {
                using (SqlStore s = SqlStore.Make(o))
                {
                    s.Open(); SqlArchive a = s.Archives().Find(delegate(SqlArchive x) { return string.Equals(x.Root, Root, StringComparison.OrdinalIgnoreCase); }); if (a == null) return false; Say("info", "takes over the tags from the database that was used before");
                    foreach (SqlTab t in new SqlTab[] { SqlTab.TagBases, SqlTab.Tags }) { List<SqlRow> l = new List<SqlRow>(); s.Read(t, a.No, 0, 0, 0, delegate(SqlRow r) { if (quit) throw new DmException("Stopped"); l.Add(r); if (l.Count >= 2000) { Write(t, 0, l, null, null, null); l = new List<SqlRow>(); } }); if (l.Count > 0) Write(t, 0, l, null, null, null); }
                }
            }
            catch (SqlLost) { throw; } catch (Exception e) { if (quit) return false; Say("warn", "the tags could not be taken over, so they are read from the files again. " + SqlNet.Say(e)); } tagsKnown = null; return true;
        }
        Catalog idCat;
    }

    // Gets the list of files of an archive from the database, so nothing has to be scanned again. What has been sent and corrected comes when it is opened
    public sealed class SqlFetch : Job
    {
        readonly SqlFollow.Maker make; readonly string id, home, root; public SqlArchive Found; public string Rules = "", Settings = "", SettingsOf = ""; public long Checked, Wrong; public bool Kept, Blind, Away; public static bool Sample = true;
        public SqlFetch(SqlAt at, string id, string home, string root) : this(delegate() { return SqlStore.Make(at); }, id, home, root) { }
        public SqlFetch(SqlFollow.Maker make, string id, string home, string root) { this.make = make; this.id = id; this.home = home; this.root = root.Length > 3 ? root.TrimEnd('\\') : root; Title = "Opening the archive from the database"; }
        protected override void Run()
        {
            try { Go(); } catch (DmException) { throw; } catch (Exception e) { if (SqlNet.Number(e) != 0) throw new DmException(SqlNet.Say(e)); throw; }
        }
        void Go()
        {
            int e = Win.Look(root); if (e != 0 && !Blind) throw new DmException(Win.Text(e) + ": " + root, e); Away = e != 0;
            using (SqlStore d = make())
            {
                d.Open(); Found = d.Archives().Find(delegate(SqlArchive x) { return x.Id == id; }); if (Found == null) throw new DmException("The archive is not in the database any more"); int a = Found.No; if (Found.Scanned == 0) throw new DmException("The list of files of this archive is not complete in the database yet"); string sp = null; d.Read(SqlTab.Splits, a, 0, 0, 0, delegate(SqlRow r) { sp = SqlTab.Splits.Whole(r) ? r.Text(0) : "?"; }); if (sp == null) throw new DmException("The split clinic names of this archive are missing in the database. Without them images could get the wrong clinic, so the archive is not opened. Open it once on the computer that has it, then try again"); Splits parts; try { parts = Splits.Parse(home, sp, ""); } catch (DmException) { throw new DmException("The split clinic names of this archive are damaged in the database. Without them images could get the wrong clinic, so the archive is not opened. Open it once on the computer that has it, then try again"); }
                SqlRow held = null; d.Read(SqlTab.Holds, a, 0, 0, 0, delegate(SqlRow r) { held = r; }); if (held == null) throw new DmException("What is held in this archive is missing in the database. Without it images could be sent that must wait, so the archive is not opened. Open it once on the computer that has it, then try again"); try { HoldSet.Read(SqlHolds.Open(held), root); } catch (DmException) { throw new DmException("What is held in this archive is damaged in the database. Without it images could be sent that must wait, so the archive is not opened. Open it once on the computer that has it, then try again"); }
                if (SqlFollow.IdOf(home) == id) SqlHolds.Wait(home, id, root, held, false);   // it was open here before, so this counts also when the user stops now
                Directory.CreateDirectory(home); Catalog old = Catalog.Load(home); long was = old == null ? 0 : old.Scanned.ToUniversalTime().Ticks; if (was > Found.Scanned || was == Found.Scanned && old.Files.Count == Found.Files && old.Images == Found.Images) { SqlHolds.Fresh(home, id); SqlHolds.Wait(home, id, root, held, false); Kept = true; SqlFollow.Join(home, id); return; } old = null;
                Total = Found.Files; Now = "Reading the list of files"; Dictionary<Key, Folder> folders = new Dictionary<Key, Folder>(); Dictionary<Key, string> paths = new Dictionary<Key, string>(); Dictionary<Key, Meta> sets = new Dictionary<Key, Meta>(); Catalog c = new Catalog(); c.Root = root; c.Home = home; c.Scanned = new DateTime(Found.Scanned, DateTimeKind.Utc).ToLocalTime(); c.Full = Found.Full; long bad = 0;
                d.Read(SqlTab.Folders, a, 0, 0, 0, delegate(SqlRow r) { string p = r.Text(0); if (!SqlTab.KeyOf(p).Equals(r.K) || !SqlTab.Folders.Whole(r)) { bad++; return; } paths[r.K] = p; folders[r.K] = new Folder(p.Length == 0 ? root : r.Num(1) != 0 ? p : Win.Join(root, p)); });
                d.Read(SqlTab.Sets, a, 0, 0, 0, delegate(SqlRow r) { string[] v = new string[19]; byte[] full = r[20] as byte[]; int p = 0; for (int i = 0; i < 19; i++) if (full != null) { v[i] = Pack.Get(full, p); p = Pack.Next(full, p); } else v[i] = r.Text(i + 1); if (!SqlTab.KeyOf(v).Equals(r.K)) { bad++; return; } Meta m = new Meta(); m.V = v; sets[r.K] = m; c.Metas.Add(m); });
                d.Read(SqlTab.Files, a, 0, 0, 0, delegate(SqlRow r)
                {
                    if (Stop) throw new DmException("Stopped"); Done++; Key fk = r.KeyAt(0); Folder f; string p, name = r.Text(3); Meta m = null; Kind k = (Kind)r.Num(6); if (!folders.TryGetValue(fk, out f) || !paths.TryGetValue(fk, out p) || !SqlTab.KeyOf(p, name).Equals(r.K) || !SqlTab.Files.Whole(r)) { bad++; return; } if (r[1] != null && !sets.TryGetValue(r.KeyAt(1), out m)) { bad++; return; } if (m == null && (k == Kind.Ok || k == Kind.Clash || k == Kind.Held)) { bad++; return; }
                    Rec x = new Rec(); x.D = f; x.Name = name; x.M = m; x.Sop = r.KeyAt(2); x.Size = r.Num(4); x.Time = r.Num(5); int g = (int)r.Num(7); x.Kind = k; x.F = (byte)((g & 1) != 0 ? 2 : 0); if ((g & 2) != 0) x.Set(1, true); if ((g & 4) != 0) x.Change(Rec.Whole, Rec.Whole); if ((g & 8) != 0) x.Change(Rec.Same, Rec.Same); if ((g & 16) != 0) x.Change(Rec.Flawed, Rec.Flawed); if ((g & 32) != 0) x.Change(Rec.Past, Rec.Past); if ((g & 64) != 0) x.Change(Rec.Late, Rec.Late); if (r[8] != null) x.Why = r.Text(8); c.Files.Add(x);
                });
                Now = "Comparing with the folder"; if (!Away) Look(c); if (Stop) return; Catalog.Sort(c.Files); c.Count(); if (bad > 0) c.Scanned = c.Scanned.AddTicks(-1); SqlHolds.Fresh(home, id); SqlHolds.Wait(home, id, root, held, false); parts.Save(); c.Save(); SqlFollow.Join(home, id); if (bad > 0) Log.Enqueue("warn|Database: " + bad.ToString("N0", CultureInfo.InvariantCulture) + " rows were not whole and are left out. The next scan finds those files"); d.Read(SqlTab.Rules, a, 0, 0, 0, delegate(SqlRow r) { Rules = r.Text(0); }); DateTime last = DateTime.MinValue; d.Read(SqlTab.Settings, a, 0, 0, 0, delegate(SqlRow r) { if (!SqlTab.Settings.Whole(r)) return; DateTime t = r[1] is DateTime ? (DateTime)r[1] : DateTime.MinValue; if (t >= last) { last = t; SettingsOf = r.Text(0); Settings = r.Text(2); } });
            }
        }
        // Are these the same files? A sample is enough: a file that is not the same is never called sent, because its size and time are part of the proof
        void Look(Catalog c)
        {
            if (c.Files.Count == 0 || !Sample) return; Random n = new Random(1); int most = Math.Min(60, c.Files.Count); for (int i = 0; i < most && !Stop; i++) { Rec r = c.Files[c.Files.Count <= 60 ? i : n.Next(c.Files.Count)]; Info x; Checked++; if (Fs.Stat(r.Path, out x) != 0 || x.Size != r.Size || x.Written != r.Time) Wrong++; }
            if (Wrong * 2 > Checked) throw new DmException("The files in " + root + " are not the ones in the database. " + Wrong + " of " + Checked + " that were compared are missing or different. Choose the folder that has the same files");
        }
    }

    // The list of archives in the database, for the page
    public sealed class SqlList : Job { readonly SqlAt at; public List<SqlArchive> Rows = new List<SqlArchive>(); public SqlList(SqlAt at) { this.at = at; Title = "Reading the database"; } protected override void Run() { try { using (SqlStore s = SqlStore.Make(at)) { s.Open(); Rows = s.Archives(); } } catch (Exception e) { throw new DmException(SqlNet.Say(e)); } } }
}
