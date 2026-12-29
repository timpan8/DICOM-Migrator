namespace Dm
{
    // Times in milliseconds. Only the tests change them. Ask: the port that images are fetched from, when it is another one than the PACS has. Step is called at the places where a stop could hurt
    public static class AutoHooks
    {
        public static int Settle = 3000, Look = 15000, Soon = 10000, Grace = 120000, Part = 3600000, Quiet = 120000, Away = 60000, Probe = 30000, Stuck = 30000, Batch = 3000, Deep = 3, Give = 60000, Rounds = 5, Ask;
        public static Action<string> Step; internal static void At(string s) { Action<string> a = Step; if (a != null) a(s); }
    }

    // What the page Send knows about an image counts for another file with the same ID too
    public sealed partial class State
    {
        internal const string Opening = "The list of files is being opened. The files wait";
        // Why nothing at all may be sent now, or ""
        internal string Shuts { get { lock (gate) if (closed) return Opening; if (hiding != 0) return "Anonymise is on. Images in this folder are not anonymised, so they wait"; return Problem.Length > 0 ? "Sending is stopped, because the list of sent or corrected images has a problem. See the page Send" : ""; } }
        // sum: Hash64 of the file. wait: it may be sent later. same: it is the corrected image itself
        internal string Bars(Key sop, ulong sum, out bool wait, out bool same)
        {
            long i, v, w; wait = true; same = false; lock (gate)
            {
                if (closed) return Opening; if (needs.Get(sop, out i)) return "This image is held under Send: " + EditJob.Plain(texts[(int)i]); bool e = edited.Get(sop, out v, out w); if (e || overs.Get(sop, out v, out w)) { if (w != 0 && (ulong)w == sum) { same = true; return ""; } wait = false; return "This image has been corrected in the program, and this file is not the corrected one. The page Send sends the right one"; }
            }
            if (Typed.Has(sop)) return "Values were typed for this image, and this file does not have them. The page Send sends the right one"; return "";
        }
    }

    // One watched folder and where its images go. A new one is made for every change, so it never changes while it is used
    public sealed class AutoSet
    {
        public string Id = "", Folder = "", Handled = "", Problems = "", Work = "", Home = "", PacsId = "", Called = "", Block = ""; public Target Target; public bool Fix; public Fixes Fixes; public int KeepDays; public Hours Hours; public bool Soon; public State Main; public Catalog List; public Fixes Saved; public HashSet<string> Split, Off; public string Homes = "", Open = "";   // Homes: the folder with what is saved about every DICOM folder, Open: the one in it that Main belongs to. Soon: Block goes away by itself. Main, List: what the page Send knows. Saved: the corrections when they are not made on the way. Split: clinic names that stand for several clinics. Off: names of clinics that are not ticked under Send. Block: why nothing may be sent now, for example that the PACS was removed
        internal static bool Alike(HashSet<string> a, HashSet<string> b) { int n = a == null ? 0 : a.Count, m = b == null ? 0 : b.Count; return n == m && (n == 0 || a.SetEquals(b)); }
        internal string Place { get { return PacsId + "|" + Called; } }
        internal bool Same(AutoSet o) { return o != null && string.Equals(Folder, o.Folder, StringComparison.OrdinalIgnoreCase) && Handled == o.Handled && Problems == o.Problems && Place == o.Place && Work == o.Work && Home == o.Home; }
        // The saved corrections together with the clinic names that have been chosen now. A name that belongs to several clinics is left as it is: one file does not say which
        public static Fixes Mix(Fixes saved, Dictionary<string, string> links) { Dictionary<string, string> c = new Dictionary<string, string>(StringComparer.Ordinal); foreach (KeyValuePair<string, string> k in links) if (k.Value.Length > 0 && k.Value != k.Key && !Splits.IsPart(k.Key)) c[k.Key] = k.Value; return Fixes.Add(saved, new List<Rule>(), c, ""); }
        // The same text for the same corrections
        public static string Print(Fixes f) { Key k = Key.New(); foreach (Rule r in f.Rules) { k.Add(r.Tag + "|" + r.How + "|" + r.Find + "|" + r.Value); if (r.Map != null) foreach (KeyValuePair<string, string> m in r.Map) k.Add(m.Key + "=" + m.Value); } foreach (KeyValuePair<string, string> c in f.Clinic) k.Add(c.Key + ">" + c.Value); return f.Rules.Count + " " + f.Clinic.Count + " " + k; }
        // Where the two folders go. Beside the folder, with its name when another folder has taken the simple names
        public static string[] Beside(string folder, string[] taken)
        {
            folder = folder.TrimEnd('\\'); string up = Win.Parent(folder), n = folder.Substring(folder.LastIndexOf('\\') + 1); HashSet<string> no = new HashSet<string>(taken ?? new string[0], StringComparer.OrdinalIgnoreCase);
            foreach (string p in new string[] { "", n + " " }) { string a = Win.Join(up, p + "Handled"), b = Win.Join(up, p + "Problems"); if (!no.Contains(a) && !no.Contains(b) && Free(a) && Free(b)) return new string[] { a, b }; }
            for (int i = 2; ; i++) { string a = Win.Join(up, n + " Handled " + i), b = Win.Join(up, n + " Problems " + i); if (!no.Contains(a) && !no.Contains(b) && Free(a) && Free(b)) return new string[] { a, b }; }
        }
        static bool Free(string p) { if (!Win.Exists(p)) return true; bool any = false; return Win.Each(p, delegate(byte[] b, int at, int chars, uint attr, uint tag, long size, long time) { any = true; return false; }) == 0 && !any; }
    }

    // Looks at a folder before it is chosen. Problem: it cannot be used. Files: how many it has already, at most Most
    public sealed class AutoCheck : Job
    {
        public const int Most = 100000; public string Folder, Problem = ""; public long Files; public bool Many { get { return Files >= 100; } } readonly string[] keep, others;
        // keep: the DICOM folder, the work folder and the like. others: folders that Auto send has already, with Handled and Problems
        public AutoCheck(string folder, string[] keep, string[] others) { Folder = folder; this.keep = keep; this.others = others; Title = "Looking at the folder"; }
        protected override void Run() { Problem = Wrong(Folder, keep, others); if (Problem.Length > 0) return; Stack<string> todo = new Stack<string>(); todo.Push(Folder); while (todo.Count > 0 && Files < Most && !Stop) { string d = todo.Pop(); Win.List(d, delegate(FindData x) { if ((x.Attr & 16) == 0) Files++; else if ((x.Attr & 0x400) == 0) todo.Push(Win.Join(d, x.Name)); }); } }
        public static string Wrong(string folder, string[] keep, string[] others)
        {
            string x = (folder ?? "").TrimEnd('\\'); if (x.Length < 3 || x.StartsWith(@"\\", StringComparison.Ordinal) && x.Substring(2).Split('\\').Length < 3) return "Choose a folder, not a whole disk or share. Handled and Problems are made beside it.";
            if (!Win.Exists(x)) return "The folder is not there."; string no = Dm.Files.MayDelete(x, null); if (no.Length > 0) return no.TrimEnd('.') + ". Everything in the chosen folder is sent and moved, so choose one that is only for this.";
            foreach (string k in keep) if (!string.IsNullOrEmpty(k) && (Dm.Files.In(k, x) || Dm.Files.In(x, k))) return "This folder is used by another part of the program: " + k + ". Choose one of its own, because everything in it is moved when it has been sent.";
            foreach (string k in others) if (!string.IsNullOrEmpty(k) && (Dm.Files.In(k, x) || Dm.Files.In(x, k))) return "Auto send uses this folder already: " + k;
            no = Win.Access(x, true); if (no.Length > 0) return no + ": " + x; no = Win.Access(Win.Parent(x), true); if (no.Length > 0) return "Handled and Problems cannot be made beside the folder. " + no + ": " + Win.Parent(x); return "";
        }
    }

    // What has been sent and what it was. A file that is sent but not moved yet is known again after a stop, and another image with the same ID is noticed.
    // 40 bytes for each line, with a check number, so a line that was cut off by a power failure is left out
    sealed class SeenList : IDisposable
    {
        public const int Open = 1, Yes = 2; const int Size = 40; readonly string file; FileStream f; readonly KeyMap map = new KeyMap(true, true); readonly object gate = new object(); byte[] late = new byte[Size * 64]; int n; long end;
        public SeenList(string file)
        {
            this.file = file; int today = Day; long lines = 0; if (File.Exists(file)) using (FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1))
                {
                    byte[] all = new byte[Size * 16384]; int n0; do
                    {
                        n0 = 0; int g; while (n0 < all.Length && (g = s.Read(all, n0, all.Length - n0)) > 0) n0 += g;
                        for (int p = 0; p + Size <= n0; p += Size) { ulong a = BitConverter.ToUInt64(all, p), b = BitConverter.ToUInt64(all, p + 8), h = BitConverter.ToUInt64(all, p + 16); long w = BitConverter.ToInt64(all, p + 24); if (Sum(a, b, h, w) != BitConverter.ToUInt64(all, p + 32) || (a | b) == 0) continue; Key k = new Key(); k.A = a; k.B = b; map.Set(k, (long)h, w); lines++; }
                    } while (n0 == all.Length);
                }
            if (lines > 3L * map.Count + 10000)
            {
                string t = file + ".tmp"; using (FileStream o = new FileStream(t, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16)) { foreach (KeyValuePair<Key, long> e in map.All()) { long h, w; map.Get(e.Key, out h, out w); if (today - (int)(w >> 2) < 800) { n = 0; Put(e.Key, (ulong)h, w); o.Write(late, 0, n); } } n = 0; o.Flush(true); } File.Replace(t, file, null);
            }
            f = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1); end = f.Length / Size * Size;
        }
        public static int Day { get { return (int)(DateTime.UtcNow - new DateTime(2020, 1, 1)).TotalDays; } }
        static ulong Sum(ulong a, ulong b, ulong h, long w) { unchecked { ulong x = a * 0x9E3779B97F4A7C15UL ^ b; x = (x ^ x >> 29) * 0xBF58476D1CE4E5B9UL ^ h; x = (x ^ x >> 32) * 0x94D049BB133111EBUL ^ (ulong)w; return x ^ x >> 31 ^ 0x5EE4; } }
        void Put(Key k, ulong h, long w) { if (n + Size > late.Length) Array.Resize(ref late, late.Length * 2); BitConverter.GetBytes(k.A).CopyTo(late, n); BitConverter.GetBytes(k.B).CopyTo(late, n + 8); BitConverter.GetBytes(h).CopyTo(late, n + 16); BitConverter.GetBytes(w).CopyTo(late, n + 24); BitConverter.GetBytes(Sum(k.A, k.B, h, w)).CopyTo(late, n + 32); n += Size; }
        public bool Get(Key k, out ulong hash, out int marks, out int day) { long h, w; lock (gate) { bool y = map.Get(k, out h, out w); hash = (ulong)h; marks = (int)(w & 3); day = (int)(w >> 2); return y; } }
        public void Set(Key k, ulong hash, int marks) { long w = (long)Day << 2 | (uint)marks; lock (gate) { map.Set(k, (long)hash, w); Put(k, hash, w); } }
        // The files may be moved first when this has returned
        public void Flush() { lock (gate) { if (n == 0) return; f.Position = end; f.Write(late, 0, n); f.Flush(true); end += n; n = 0; } }
        public void Dispose() { try { Flush(); } catch (Exception) { } f.Dispose(); }
    }

    // One row in the lists on the page
    public sealed class AutoRow
    {
        internal DateTime At; internal string Rel = "", Key = ""; internal List<string> Rels; public long Images, Files; public string Name { get; set; } public string What { get; set; } public string Kind { get; set; }   // Kind: ok, wait, bad
        public string Count { get { return Images > 0 ? Images.ToString("N0", CultureInfo.InvariantCulture) : "-"; } } public string Tip { get { return Name + "\n" + What; } } public string Path { get; set; } public bool Stays { get { return Kind == "wait"; } } public bool Alone { get { return Rels != null && Rels.Count == 1; } }
        public string When { get { return At == default(DateTime) ? "" : (At.Date == DateTime.Today ? At.ToString("HH:mm", CultureInfo.InvariantCulture) : At.ToString("d MMM HH:mm", CultureInfo.InvariantCulture)); } }
    }

    // Watches one folder for as long as the program is open. New files are sent, and moved when the PACS has confirmed them.
    // The files are held open from the first look until they are moved, so what was sent is certainly what is moved
    public sealed class AutoLane : IDisposable
    {
        sealed class Track { public long Size, Time; public DateTime Since, Next; public int Seq, Rounds; public bool Zip, Eager, Held; public string Why = ""; public int No; }
        sealed class Part { public Rec R; public ulong Hash; public string Name, Why = "", Stay = "", Remark = ""; public bool Done, Old, Known, Noted, Refused, Held, Had; public Part First; }
        sealed class Item : IDisposable { public string Rel, Path; public Track T; public SafeFileHandle H; public long Size; public ulong Hash; public bool Zip, Junk, Yes; public readonly List<Part> Parts = new List<Part>(); public int Others; public string Why = "", Stay = "", Skip = ""; public int StayMs; public void Dispose() { if (H != null) H.Dispose(); H = null; } }

        AutoSet set; volatile AutoSet next; volatile bool stop; volatile Job cur; Thread thread; readonly AutoResetEvent wake = new AutoResetEvent(true); readonly object gate = new object(), moving = new object(); FileSystemWatcher watch;
        readonly Dictionary<string, Track> tracks = new Dictionary<string, Track>(StringComparer.Ordinal); readonly HashSet<string> emptied = new HashSet<string>(StringComparer.Ordinal), eager = new HashSet<string>(StringComparer.OrdinalIgnoreCase); List<string> empties = new List<string>(); SeenList seen; int seq, inRow, heldNow; string heldWhy = ""; DateTime lookedAt, changedAt = Mono.Now, probeAt, until, listedAt, soonest; double lookMs; bool away = true, more, turn; string awayWhy = "", blockWhy = "", troubles = "", refusal = "", trouble = ""; DateTime cleaned;
        readonly List<AutoRow> latest = new List<AutoRow>(), issues = new List<AutoRow>(); AutoRow[] stays = new AutoRow[0]; long[] used = new long[0]; DateTime day = DateTime.Today; string busy = "";
        volatile bool paused; public bool Paused { get { return paused; } set { paused = value; Hurry(); } }
        public readonly ConcurrentQueue<string> Log = new ConcurrentQueue<string>(); public long Waiting, Sending, SentNow, HandledImages, HandledFiles, WaitingBytes; public double Rate; public int Problems; public volatile int Version; public volatile string Status = "Starting"; public volatile string Mood = "run"; public volatile string Doing = "";   // Mood: run, wait, pause, bad
        public AutoSet Set { get { return next ?? set; } } public bool Alive { get { return thread != null && thread.IsAlive; } }

        public AutoLane(AutoSet s) { next = s; }
        public AutoLane Start() { thread = new Thread(Loop, 1 << 20); thread.IsBackground = true; thread.Start(); return this; }
        // New settings are used at once. What is being sent is finished or put back first
        public void Change(AutoSet s) { lock (gate) beside = null; next = s; Hurry(); }
        // Places: the most connections now, when something else sends to the same PACS. Others: bytes that something else has sent to it, for the limit per day
        public volatile int Places = int.MaxValue; long[] beside; Seat[] seats = new Seat[0];
        public void Others(long[] bytes) { lock (gate) { if (beside == null || beside.Length != bytes.Length) beside = new long[bytes.Length]; for (int i = 0; i < bytes.Length; i++) beside[i] += bytes[i]; } }
        void Share(Target t, long[] had) { lock (gate) if (beside != null) { for (int i = 0; i < beside.Length && i < t.Nodes.Count; i++) { t.Nodes[i].DayBytes += beside[i]; had[i] += beside[i]; } beside = null; } for (int i = 0; i < seats.Length; i++) { Node x = t.Nodes[i]; int n = seats[i].Hold(x.Open); if (x.Limit != n) x.Limit = n; Places = n; } }
        Seat Sit(Node n, string who) { Seat q = Seats.Join(n.Host, n.Port, who, set.Target.Connections, false); q.Wants = true; return q; }
        // A place for one short connection. It counts like the others, so it waits until something else has closed one. null: stopped meanwhile
        Seat Place(Node n, string who) { Seat q = Sit(n, who); while (!q.Enter()) { if (Break()) { q.Quit(); return null; } Thread.Sleep(20); } return q; }
        public void Look() { lookedAt = default(DateTime); listedAt = default(DateTime); wake.Set(); }
        void Hurry() { Job j = cur; if (j != null && Break()) j.Stop = true; wake.Set(); }
        bool Break() { AutoSet n = next; return stop || paused || n != null && (!n.Same(set) || n.Block.Length > 0 || n.Fix != set.Fix || n.Fixes != set.Fixes || n.Main != set.Main || n.List != set.List || n.Saved != set.Saved || !AutoSet.Alike(n.Off, set.Off) || !AutoSet.Alike(n.Split, set.Split)) || set.Hours != null && !set.Hours.Open(DateTime.UtcNow); }
        // Stops within a moment. What was confirmed is written down, the rest is still in the folder
        public void Stop() { stop = true; Hurry(); } public bool Join(int ms) { return thread == null || thread.Join(ms); }
        public void Dispose() { Stop(); Join(20000); }
        void Tell(string level, string s) { if (Log.Count < 5000) Log.Enqueue(level + "|Auto send: " + s); }
        void Mind(string mood, string text) { if (Status == text && Mood == mood) return; Status = text; Mood = mood; Version++; }

        void Loop()
        {
            int bad = 0; try
            {
                while (!stop)
                {
                    int ms; try { ms = Turn(); bad = 0; }
                    catch (Exception e) { string t = e is DmException ? e.Message : Sender.Clean(e); if (t != troubles) Tell("error", t + (e is DmException ? "" : " " + e)); troubles = t; Mind("bad", t.TrimEnd('.') + ". It is tried again."); ms = Math.Min(60000, 2000 << Math.Min(5, bad++)); }
                    finally { cur = null; Doing = ""; }
                    if (ms > 0 && !stop) { wake.WaitOne(ms); if (!stop) Thread.Sleep(Math.Min(300, AutoHooks.Settle / 4)); double rest = Math.Min(10000, 5 * lookMs - (Mono.Now - lookedAt).TotalMilliseconds); while (rest > 0 && !stop) { Thread.Sleep(50); rest -= 50; } }
                }
            }
            finally { Unwatch(); if (seen != null) seen.Dispose(); try { if (set != null) { Wipe(Mine); Win.DeleteDir(Win.Parent(Mine)); } } catch (Exception) { } if (Status != "") Mind("pause", "Stopped"); }
        }
        // Work can be the folder with the settings, and that has a folder with the name auto for the lists. So this one has another name
        string Mine { get { return Win.Join(Win.Join(set.Work, "Auto send"), set.Id); } }
        string Now1 { get { return Win.Join(set.Home, "now"); } }

        // One round. Returns how long to wait before the next
        int Turn()
        {
            AutoSet n = next; if (n != null) Adopt(n); if (day != DateTime.Today) Midnight(); DateTime now = Mono.Now;
            if (!more || (now - lookedAt).TotalMilliseconds > 5 * lookMs) if (!LookAll()) { Mind("bad", awayWhy); return Math.Min(AutoHooks.Look, 5000); }
            if (listedAt == default(DateTime) || (now - listedAt).TotalSeconds > 60) ListProblems(); Tidy(); Clean();
            string no = ""; int ms = AutoHooks.Look; if (paused) { Mind("pause", "Paused"); return ms; } if (set.Block.Length > 0) { Mind(set.Soon ? "wait" : "bad", set.Block); return ms; } no = Shut(); if (no.Length == 0) no = Elsewhere(); if (no.Length > 0) { Mind("wait", no); return Math.Min(ms, 1000); }
            DateTime utc = DateTime.UtcNow; if (set.Hours != null && !set.Hours.Open(utc)) { Mind("wait", "Outside the send hours. Continues " + set.Hours.Say(set.Hours.Next(utc), utc)); return Math.Min(ms, 5000); }
            if (until > now) { Mind(blockWhy.Length > 0 ? "bad" : "wait", blockWhy); return (int)Math.Min(ms, (until - now).TotalMilliseconds + 1); }
            List<string> due = Due(); if (due.Count > 0) { if (Reach(out no)) { Mind("run", "Running"); Batch(due); troubles = ""; return 0; } Mind("wait", no); return (int)Math.Max(1, Math.Min(ms, (probeAt - Mono.Now).TotalMilliseconds)); }
            more = false; if (Waiting == 0) refusal = ""; if (away && Waiting > 0 && awayWhy.Length > 0) Mind("wait", awayWhy); else if (refusal.Length > 0) Mind("bad", refusal); else if (heldNow > 0) Mind("wait", (heldNow == 1 ? "One file waits. " : heldNow.ToString("N0", CultureInfo.InvariantCulture) + " files wait. ") + heldWhy); else Mind("run", "Running"); if (soonest != DateTime.MaxValue) ms = (int)Math.Max(1, Math.Min(ms, (soonest - Mono.Now).TotalMilliseconds + 20)); return ms;
        }
        void Adopt(AutoSet n)
        {
            twins.Clear(); bool same = seen != null && n.Same(set); if (!same)
            {
                Unwatch(); if (seen != null) { seen.Dispose(); seen = null; } if (set != null) Wipe(Mine); lock (gate) { tracks.Clear(); emptied.Clear(); latest.Clear(); issues.Clear(); } set = n; Directory.CreateDirectory(set.Home); Wipe(Mine); Wipe(Now1); Key k = Key.New(); k.Add(set.Place); seen = new SeenList(Win.Join(set.Home, "seen-" + k.A.ToString("x16") + ".dat"));
                away = true; awayWhy = ""; probeAt = until = default(DateTime); refusal = ""; more = false; lookedAt = listedAt = default(DateTime); changedAt = Mono.Now; Recall();
            }
            else { set = n; foreach (Track t in tracks.Values) if (t.Held) { t.Next = default(DateTime); t.No = 0; } } used = new long[set.Target == null ? 0 : set.Target.Nodes.Count]; until = default(DateTime); blockWhy = ""; probeAt = default(DateTime); cleaned = default(DateTime); Interlocked.CompareExchange(ref next, null, n); Version++;
        }
        void Midnight() { day = DateTime.Today; HandledImages = HandledFiles = 0; if (set.Target != null) foreach (Node x in set.Target.Nodes) x.DayBytes = 0; Version++; }

        // ---- what the page Send would not send, or would ask about, is not sent from here either
        string Shut() { State m = set.Main; string s = m == null ? "" : m.Shuts; return s.Length > 0 ? s.TrimEnd('.') + "." : ""; }
        // The same for the DICOM folders that are not open. "" or why nothing may be sent now
        FolderHolds holds = new FolderHolds(); HashSet<string> splits = new HashSet<string>(); string holdsOf = "", holdsWhy = "", othersOf = "";
        string Elsewhere()
        {
            if (set.Homes.Length == 0) return ""; try
            {
                string open = set.Main == null ? "" : set.Open, print = open + "|" + FolderHolds.Print(set.Homes, open); if (print == holdsOf) return holdsWhy; holdsOf = ""; holds = FolderHolds.Of(set.Homes, open, false, delegate() { return stop; }); if (stop) return "Stopped"; splits = Splits.Everywhere(set.Homes); holdsWhy = holds.Veil.Length > 0 ? "Anonymise is on in another DICOM folder on this computer: " + holds.Veil + ". Images in the watched folder are not anonymised, so they wait. Open that folder and switch Anonymise off under Change tags to send them." : "";
                string l = string.Join(", ", holds.Others); if (l != othersOf && l.Length > 0) Tell("warn", "What other computers have held or corrected in these DICOM folders since they were open here is not known: " + l); othersOf = l; holdsOf = print; foreach (Track t in tracks.Values) if (t.Held) { t.Next = default(DateTime); t.No = 0; } return holdsWhy;
            }
            catch (Exception e) { if (!(e is DmException || e is IOException || e is UnauthorizedAccessException)) throw; holdsOf = ""; return e.Message.TrimEnd('.') + ". The files wait."; }
        }
        void CountHeld() { int n = 0; string why = ""; foreach (Track t in tracks.Values) if (t.Held) { n++; if (why.Length == 0) why = t.Why; } if (n != heldNow || why != heldWhy) Version++; heldNow = n; heldWhy = why; }
        static void Hold(Part p, string why, bool wait) { if (p.Why.Length > 0 || p.Held) return; if (wait) { p.Held = true; p.Stay = why.TrimEnd('.') + "."; } else p.Why = why.TrimEnd('.'); }
        // False = nothing may be sent now. st: the state of this batch
        bool Bar(List<Part> go, List<Item> all, string root, State st)
        {
            Doing = "Checking"; State m = set.Main; HashSet<Part> own = new HashSet<Part>(), yes = new HashSet<Part>(); foreach (Item x in all) if (x.Yes) yes.UnionWith(x.Parts); if (m != null) foreach (Part p in go) { bool wait, same; string s = m.Bars(p.R.Sop, p.Hash, out wait, out same); if (same) own.Add(p); if (s.Length > 0) Hold(p, s, wait); }
            if (holds.Count > 0) foreach (Part p in go) { string s = holds.Why(p.R.Sop); if (s.Length == 0) continue; bool fixedOne = holds.Corrected(p.R.Sop); if (fixedOne && holds.Sum(p.R.Sop) == p.Hash && p.Hash != 0) { own.Add(p); continue; } Hold(p, fixedOne ? s.Replace("This image is corrected", "This file is not the corrected image. It is corrected") : s, !fixedOne); }
            if (set.List != null)
            {
                Dictionary<Key, List<Rec>> had = new Dictionary<Key, List<Rec>>(); foreach (Part p in go) if (p.Why.Length == 0 && !p.Held && !own.Contains(p)) had[p.R.Sop] = null; List<Rec> f = set.List.Files;
                if (had.Count > 0) for (int i = 0; i < f.Count; i++) { Rec r = f[i]; List<Rec> l; if ((i & 0xFFFF) == 0 && Break()) return false; if (r.Sop.A == 0 || !had.TryGetValue(r.Sop, out l)) continue; if (l == null) had[r.Sop] = l = new List<Rec>(); l.Add(r); }
                byte[] buf = new byte[1 << 20]; foreach (Part p in go)
                {
                    List<Rec> l; if (!had.TryGetValue(p.R.Sop, out l) || l == null) continue; if (l.Exists(SameWhy.Waits)) { Hold(p, "The DICOM folder has different images with this ID. Choose which one to send under Problem files, Same ID", true); continue; } if (l.Exists(delegate(Rec r) { return r.Kind == Kind.Held; })) { Hold(p, "The DICOM folder has this image, but it is not complete and waits for your choice under Repair files", true); continue; }
                    Rec main = l.Find(delegate(Rec r) { return r.Ok && !r.Dup; }); if (main == null) { if (l.Exists(delegate(Rec r) { return r.Kind == Kind.Clash; })) Hold(p, SameWhy.NoneWhy, false); continue; } if (yes.Contains(p)) continue; bool same = main.Size == p.R.Size; if (same) { int e; using (SafeFileHandle h = Win.OpenRead(main.Path, out e)) { if (h.IsInvalid) { Hold(p, "The DICOM folder has this image too, and it cannot be compared. " + Win.Text(e), true); continue; } same = Fs.Hash(h, buf) == p.Hash; } }
                    if (!same) Hold(p, "Another image with the same ID but other content is in the DICOM folder", false);
                }
            }
            HashSet<string> part = new HashSet<string>(StringComparer.Ordinal); if (set.Off != null) foreach (string s in set.Off) if (Splits.IsPart(s)) part.Add(Splits.Base(s)); foreach (Part p in go) { Meta m1 = p.R.M; if (m1 == null) continue; if (set.Fix && (set.Split != null && set.Split.Contains(m1.Named) || splits.Contains(m1.Named))) Hold(p, "The clinic name " + m1.Named + " stands for several clinics, and one file does not say which", true); if (set.Off != null && set.Off.Contains(m1.Named)) Hold(p, "The clinic " + m1.Named + " is not ticked under Send", true); if (part.Contains(m1.Named)) Hold(p, "The clinic name " + m1.Named + " stands for several clinics, and one of them is not ticked under Send", true); }
            // Corrections that Send would wait for. A patient ID that would change is held: Send asks when two patients become one, and here is nobody to ask
            List<Rule> rules = set.Fix ? set.Fixes == null ? new List<Rule>() : set.Fixes.Rules.FindAll(delegate(Rule r) { return r.Tag == 0x00100020 && !(r.IfTag == 0 && (r.How == "prefix" || r.How == "suffix")); }) : set.Saved == null ? new List<Rule>() : set.Saved.Rules; Dictionary<string, string> names = set.Fix || set.Saved == null ? new Dictionary<string, string>(StringComparer.Ordinal) : set.Saved.Clinic;
            List<Part> left = go.FindAll(delegate(Part p) { return p.Why.Length == 0 && !p.Held; }); if (left.Count == 0 || rules.Count == 0 && names.Count == 0) return !Break();
            EditJob j = EditJob.FindNeed(left.ConvertAll(delegate(Part p) { return p.R; }), rules, names, root, st); string stuck = Run(j); if (Break()) return false; if (stuck.Length > 0 || j.Error.Length > 0) { until = Mono.Now.AddMilliseconds(2 * AutoHooks.Stuck); blockWhy = "The corrections could not be checked. " + (stuck.Length > 0 ? stuck : j.Error).TrimEnd('.') + "."; Tell("warn", blockWhy); return false; }
            foreach (Part p in left) if (p.R.Need) Hold(p, set.Fix ? "The corrections change its patient ID. Two patients could become one, and that is only asked about under Change tags" : "The saved corrections have not been made in it. Choose Settings, More choices, Correct the images on the way", true); return true;
        }
        // While the images are sent: something was held under Send just now
        bool Watched(List<Part> parts, State st) { State m = set.Main; if (m == null) return true; if (m.Shuts.Length > 0) return false; foreach (Part p in parts) { bool wait, same; if (p.R.Sent || p.Held || p.Why.Length > 0) continue; string s = m.Bars(p.R.Sop, p.Hash, out wait, out same); if (s.Length > 0) { Hold(p, s, true); st.Need(p.R, "It is held"); } } return true; }

        // ---- what is in the folder. Windows tells when something happens, but it can forget, and a server may never tell. So all of it is looked through now and then too
        void Watch() { if (watch != null) return; try { FileSystemWatcher w = new FileSystemWatcher(set.Folder); w.IncludeSubdirectories = true; w.InternalBufferSize = 1 << 16; w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite; FileSystemEventHandler on = delegate(object o, FileSystemEventArgs e) { wake.Set(); }; w.Created += on; w.Changed += on; w.Deleted += on; w.Renamed += delegate(object o, RenamedEventArgs e) { wake.Set(); }; w.Error += delegate(object o, ErrorEventArgs e) { Unwatch(); wake.Set(); }; w.EnableRaisingEvents = true; watch = w; } catch (Exception) { } }
        void Unwatch() { FileSystemWatcher w = Interlocked.Exchange(ref watch, null); if (w != null) try { w.Dispose(); } catch (Exception) { } }
        static bool Partial(string n) { foreach (string s in new string[] { ".part", ".partial", ".crdownload", ".filepart", ".download", ".tmp", ".dmtmp" }) if (n.EndsWith(s, StringComparison.OrdinalIgnoreCase)) return true; return false; }
        static bool Useless(string n) { return n.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase) || n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || n.Equals(".ds_store", StringComparison.OrdinalIgnoreCase) || n.StartsWith("._", StringComparison.Ordinal); }
        // A name that images have: .dcm and the like, only numbers and points, or no extension at all
        static bool Likely(string n)
        {
            int i = n.LastIndexOf('.'); string e = i < 0 ? "" : n.Substring(i + 1).ToLowerInvariant(); if (i < 0) return Array.IndexOf(new string[] { "readme", "license", "licence", "copying", "changelog", "version", "autorun", "lockfile" }, n.ToLowerInvariant()) < 0; if (Array.IndexOf(new string[] { "dcm", "dic", "dicom", "ima", "img", "acr", "dc3" }, e) >= 0) return true; foreach (char c in e) if (c < '0' || c > '9') return false; return true;
        }
        // Another kind of archive, from its first bytes. "" = not one
        static string Archive(byte[] b, int n)
        {
            if (n > 5 && b[0] == 0x37 && b[1] == 0x7A && b[2] == 0xBC && b[3] == 0xAF) return "7z"; if (n > 5 && b[0] == 0x52 && b[1] == 0x61 && b[2] == 0x72 && b[3] == 0x21) return "rar"; if (n > 5 && b[0] == 0x1F && b[1] == 0x8B && b[2] == 8) return "gz"; if (n > 5 && b[0] == 0x42 && b[1] == 0x5A && b[2] == 0x68 && b[3] >= 0x31 && b[3] <= 0x39 && b[4] == 0x31 && b[5] == 0x41) return "bz2"; if (n > 5 && b[0] == 0xFD && b[1] == 0x37 && b[2] == 0x7A && b[3] == 0x58) return "xz"; if (n > 262 && b[257] == 0x75 && b[258] == 0x73 && b[259] == 0x74 && b[260] == 0x61 && b[261] == 0x72) return "tar"; return "";
        }
        const string HollowWhy = "The file has no image in it, only the text about it. It may be cut off", ListWhy = "Not sent: the list of contents from a disc", JunkWhy = "Not sent: not an image";
        static string Last(string p) { return p.Substring(p.LastIndexOf('\\') + 1); }
        bool LookAll()
        {
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); DateTime now = Mono.Now; seq++; bool whole = true; List<string> none = new List<string>(); List<AutoRow> left = new List<AutoRow>(); long bytes = 0; Stack<string> todo = new Stack<string>(); todo.Push("");
            while (todo.Count > 0 && !stop)
            {
                string d = todo.Pop(); int count = 0; int e = Win.Each(d.Length == 0 ? set.Folder : Win.Join(set.Folder, d), delegate(byte[] b, int at, int chars, uint attr, uint tag, long size, long time)
                {
                    count++; string n = Win.Str(b, at, chars), rel = d.Length == 0 ? n : d + "\\" + n; if ((attr & 0x400) != 0 && (tag & 0x20000000) != 0) { if (left.Count < 200) left.Add(Stands(rel, "This is a link to another place. It is not followed.")); return !stop; } if ((attr & 16) != 0) { todo.Push(rel); return !stop; }
                    Track k; if (!tracks.TryGetValue(rel, out k)) { k = new Track(); k.Size = -1; tracks[rel] = k; lock (gate) k.Eager = eager.Remove(rel); } if (k.Size != size || k.Time != time) { k.Size = size; k.Time = time; k.Since = changedAt = now; k.Next = default(DateTime); k.Rounds = k.No = 0; k.Why = ""; k.Zip = k.Held = false; }
                    k.Seq = seq; bytes += size; if (k.Why.Length > 0 && left.Count < 200) left.Add(Stands(rel, k.Why)); return !stop;
                });
                if (e != 0 && d.Length == 0) { Unwatch(); awayWhy = e == 2 || e == 3 ? "The folder is not there: " + set.Folder + ". Continues when it is back." : "The folder cannot be reached: " + set.Folder + ". " + Win.Text(e).TrimEnd('.') + ". Continues when it is back."; lookedAt = Mono.Now; lookMs = 1; return false; }
                if (e != 0 && e != 2 && e != 3) whole = false; else if (count == 0 && d.Length > 0) none.Add(d);
            }
            if (whole && !stop) { List<string> gone = null; foreach (KeyValuePair<string, Track> k in tracks) if (k.Value.Seq != seq) { if (gone == null) gone = new List<string>(); gone.Add(k.Key); } if (gone != null) foreach (string g in gone) tracks.Remove(g); }
            empties = none; stays = left.ToArray(); Waiting = tracks.Count; WaitingBytes = bytes; CountHeld(); Watch(); lookMs = w.Elapsed.TotalMilliseconds; lookedAt = Mono.Now; Version++; return true;
        }
        AutoRow Stands(string rel, string why) { AutoRow r = new AutoRow(); r.Name = rel; r.What = why; r.Kind = "wait"; r.Files = 1; r.Path = Win.Join(set.Folder, rel); return r; }
        // Files that have stood still long enough
        List<string> Due()
        {
            DateTime now = Mono.Now; soonest = DateTime.MaxValue; List<string> l = new List<string>(); foreach (KeyValuePair<string, Track> k in tracks)
            {
                Track t = k.Value; DateTime at = t.Since.AddMilliseconds(Partial(k.Key) ? AutoHooks.Part : AutoHooks.Settle); if (t.Next > at) at = t.Next; if (at <= now) l.Add(k.Key); else if (at < soonest) soonest = at;
            }
            l.Sort(StringComparer.Ordinal); return l;
        }
        // Folders that are empty now, when nothing has happened for a while. Never the watched folder itself, and never a folder with something in it
        void Tidy()
        {
            double still = (Mono.Now - changedAt).TotalMilliseconds; if (still < AutoHooks.Quiet || empties.Count == 0) return; bool all = still > 5.0 * AutoHooks.Quiet; List<string> l = new List<string>(); foreach (string d in empties) for (string x = d; x.Length > 0; x = Win.Parent(x)) if ((all || emptied.Contains(x)) && !l.Contains(x)) l.Add(x); l.Sort(delegate(string a, string b) { return b.Length - a.Length; });
            foreach (string d in l) { string p = Win.Join(set.Folder, d); if (!Win.IsLink(p) && Win.DeleteDir(p) == 0) emptied.Remove(d); } empties = new List<string>();
        }

        // ---- is there a PACS that answers
        bool Reach(out string why)
        {
            why = ""; if (!away) return true; why = awayWhy; if (Mono.Now < probeAt) return false; Doing = "Calling the PACS"; string last = "No PACS is chosen"; bool hard = false; foreach (Node n in set.Target.Nodes)
            {
                Seat q = Place(n, "Auto send, test"); if (q == null) { if (why.Length == 0) why = "Waiting"; return false; }
                try { using (Assoc a = new Assoc(n.Host, n.Port, set.Target.Tls, set.Target.Thumb, set.Target.Calling, set.Called, new string[] { "1.2.840.10008.1.1|" + Assoc.ImplicitVr }, Math.Min(30, set.Target.Timeout) * 1000, 1, 8000)) { if (a.Accepts("1.2.840.10008.1.1|" + Assoc.ImplicitVr)) a.Echo(); a.Release(); } if (awayWhy.Length > 0) Tell("info", "The PACS answers again"); away = false; awayWhy = why = ""; return true; }
                catch (Rejected e) { last = e.Message; hard = e.Permanent; } catch (Exception e) { if (!hard) last = Sender.Clean(e); }
                finally { q.Leave(); q.Quit(); }
            }
            last = last.TrimEnd('.'); if (awayWhy.Length == 0) Tell("warn", last + ". The files stay and wait"); awayWhy = why = hard ? last + ". The files wait. It is tried again every minute." : "The PACS does not answer. The files wait and are sent when it is back. (" + last + ")"; probeAt = Mono.Now.AddMilliseconds(hard ? 2 * AutoHooks.Probe : AutoHooks.Probe); return false;
        }

        // ---- one batch: open, read, correct, send, write down, move
        void Batch(List<string> due)
        {
            List<string> loose = new List<string>(), zips = new List<string>(); foreach (string s in due) if (tracks[s].Zip) zips.Add(s); else loose.Add(s); bool zip = zips.Count > 0 && (loose.Count == 0 || turn); turn = !zip; List<string> from = zip ? zips : loose, pick = new List<string>(); long sum = 0;
            foreach (string s in from) { long z = tracks[s].Size; if (pick.Count > 0 && (sum + z > (zip ? 256L << 20 : 4L << 30) || pick.Count >= (zip ? 50 : AutoHooks.Batch))) break; pick.Add(s); sum += z; }
            more = pick.Count < due.Count; Item[] items = new Item[pick.Count]; Doing = zip ? "Unpacking" : "Reading"; busy = zip ? Last(pick[0]) : ""; State st = null; string copies = Win.Join(Mine, "c"), stage = Win.Join(Mine, "a"), root = zip ? stage : set.Folder; Scanner look = new Scanner(root, set.Home, true, null); cur = look; if (Break()) return;
            try
            {
                Parallel(look, pick.Count, delegate(int i, object bench, byte[] buf) { Item x = Take(pick[i], zip); if (x == null) return; items[i] = x; if (!zip) Read(x, look, bench, buf); else try { x.Hash = Fs.Hash(x.H, buf); } catch (DmException e) { x.Stay = e.Message.TrimEnd('.') + "."; x.StayMs = AutoHooks.Stuck; } });
                List<Item> all = new List<Item>(); foreach (Item x in items) if (x != null) { if (!zip && x.Zip) { x.T.Zip = true; more = true; x.Dispose(); } else all.Add(x); } if (zip) for (int i = 0; i < all.Count && !look.Stop && !Break(); i++) if (all[i].Stay.Length == 0) Unpack(all[i], Win.Join(stage, i.ToString()), look); if (look.Stop || Break() || all.Count == 0) return; AutoHooks.At("read");
                foreach (Item x in all) { ulong h; int m, d; x.Yes = seen.Get(Permit(x.Hash), out h, out m, out d) && (m & SeenList.Yes) != 0; } List<Part> go = Match(all); foreach (Item x in all) if (x.Why.Length == 0 && x.Stay.Length == 0 && Early(x)) foreach (Part p in x.Parts) if (p.Why.Length > 0) { x.Stay = "Not complete yet"; x.StayMs = AutoHooks.Grace; go.RemoveAll(delegate(Part q) { return x.Parts.Contains(q); }); break; }
                foreach (Item x in all) if (x.Stay.Length > 0) { Put(x, "", x.StayMs); }
                if (go.Count > 0)
                {
                    Wipe(Now1); st = new State(Now1, "auto"); Dictionary<Key, Part> by = new Dictionary<Key, Part>(); foreach (Part p in go) by[p.R.Sop] = p; List<Rec> recs = go.ConvertAll(delegate(Part p) { return p.R; }); Sending = recs.Count; SentNow = 0; Version++;
                    if (!Bar(go, all, root, st)) return; go.RemoveAll(delegate(Part p) { return p.Held || p.Why.Length > 0; }); recs = recs.FindAll(delegate(Rec r) { Part p = by[r.Sop]; return !p.Held && p.Why.Length == 0; }); Sending = recs.Count;
                    if (recs.Count > 0 && set.Fix && set.Fixes != null && set.Fixes.Any) { if (!Correct(recs, by, root, copies, st)) return; AutoHooks.At("corrected"); } recs = recs.FindAll(delegate(Rec r) { return by[r.Sop].Why.Length == 0; });
                    foreach (Rec r in recs) { ulong t; Part p = by[r.Sop]; if (twins.TryGetValue(r.Sop, out t) && t == p.Hash) { p.Why = There; p.Had = true; } } recs = recs.FindAll(delegate(Rec r) { return by[r.Sop].Why.Length == 0; });
                    if (recs.Count > 0) Send(recs, go, root, st); foreach (Part p in go) if (p.Why.Length == 0 && (!p.Held || p.R.Sent)) Judge(p, st); Compare(go, root, st); foreach (Part p in go) if (p.Had && (p.Done || p.Why.Length > 0)) twins.Remove(p.R.Sop);
                }
                foreach (Item x in all) foreach (Part p in x.Parts) if (p.First != null) { p.Done = p.First.Done; p.Old = p.First.Old; p.Why = p.First.Why; p.Stay = p.First.Stay; p.Held = p.First.Held; if (p.Done) Note(p); }
                Whole(go); AutoHooks.At("sent"); foreach (Part p in go) if (p.Done) Note(p); seen.Flush(); AutoHooks.At("seen"); Doing = "Moving"; Settle(all); CountHeld();
            }
            finally { Sending = SentNow = 0; Rate = 0; busy = ""; foreach (Item x in items) if (x != null) x.Dispose(); if (st != null) st.Dispose(); Wipe(copies); Wipe(stage); if (!stop) Wipe(Now1); Waiting = tracks.Count; Version++; }
        }
        static Key Permit(ulong hash) { Key k = Key.New(); k.Add("sent anyway " + hash.ToString("x16")); return k; }
        bool Early(Item x) { return !x.T.Eager && (Mono.Now - x.T.Since).TotalMilliseconds < AutoHooks.Grace; }
        static void Parallel(Scanner look, int n, Action<int, object, byte[]> work)
        {
            int at = -1; Exception bad = null; Scanner s = look; Job.All(Math.Min(n, Math.Min(16, Math.Max(2, Math.Min(Speed.Max, 2 * Environment.ProcessorCount)))), delegate(int t) { object bench = s.Bench(); byte[] buf = new byte[1 << 20]; while (!s.Stop && bad == null) { int i = Interlocked.Increment(ref at); if (i >= n) return; try { work(i, bench, buf); } catch (Exception e) { bad = e; } } }); if (bad != null) throw new DmException(bad is DmException ? bad.Message : bad.GetType().Name + ": " + bad.Message);
        }
        // Opens a file so that nobody can write to it or take it away. null = not now
        Item Take(string rel, bool zip)
        {
            Track t = tracks[rel]; string p = Win.Join(set.Folder, rel); int e = 0; SafeFileHandle h = Fs.Open(p, 0x80010000, 1, 3, 0x08000000, out e); if (h.IsInvalid)
            {
                h.Dispose(); if (e == 2 || e == 3) return null; if (e == 32 || e == 33) { t.Rounds++; t.Why = t.Rounds > 20 ? "Used by another program" : ""; t.Next = changedAt = Mono.Now; t.Next = t.Next.AddMilliseconds(Math.Min(30000, (double)AutoHooks.Settle * Math.Min(10, t.Rounds))); return null; }
                t.Why = Win.Text(e).TrimEnd('.') + (e == 5 ? ". The program must be allowed to move files here." : "."); t.Next = Mono.Now.AddMilliseconds(AutoHooks.Stuck); return null;
            }
            Info i; if (!Fs.Get(h, out i) || i.Size != t.Size || i.Written != t.Time) { h.Dispose(); t.Since = Mono.Now; return null; } Item x = new Item(); x.Rel = rel; x.Path = p; x.T = t; x.H = h; x.Size = i.Size; x.Zip = zip; return x;
        }
        static Rec Make(string path, long size, long time) { Rec r = new Rec(); r.Dir = Win.Parent(path); r.Name = Last(path); r.Size = size; r.Time = time; return r; }
        void Read(Item x, Scanner look, object bench, byte[] buf)
        {
            string n = Last(x.Rel); if (x.Size >= 4) { Win.Seek(x.H, 0); Win.Read(x.H, buf, 0, 4); x.Zip = buf[0] == 0x50 && buf[1] == 0x4B && buf[2] == 3 && buf[3] == 4; if (x.Zip) return; } if (Ours(x.Path)) { x.Junk = true; return; }
            Part p = new Part(); try { x.Hash = p.Hash = Fs.Hash(x.H, buf); } catch (DmException e) { x.Stay = e.Message.TrimEnd('.') + "."; x.StayMs = AutoHooks.Stuck; return; }
            p.R = Make(x.Path, x.Size, x.T.Time); p.Name = n; if (!look.Check(p.R, bench)) { x.Stay = " "; return; }
            if (Scanner.Listing(bench) && p.R.Kind != Kind.NotDicom && p.R.Kind != Kind.Empty && p.R.Kind != Kind.NoAccess) { x.Junk = true; x.Skip = ListWhy; return; } bool hollow = p.R.Ok && Scanner.Hollow(bench); if (p.R.Ok && !hollow) { x.Parts.Add(p); return; } string why = hollow ? HollowWhy : p.R.Why ?? p.R.What; if (p.R.Kind == Kind.NoAccess) { x.Stay = why.TrimEnd('.') + "."; x.StayMs = AutoHooks.Stuck; return; }
            // It may be a file that is not completely copied, so it gets some more time
            int grace = p.R.Kind == Kind.NotDicom ? AutoHooks.Soon : AutoHooks.Grace; if (!x.T.Eager && (Mono.Now - x.T.Since).TotalMilliseconds < grace) { x.Stay = " "; x.StayMs = (int)Math.Max(1, grace - (Mono.Now - x.T.Since).TotalMilliseconds); return; } if (Useless(n) && (p.R.Kind == Kind.NotDicom || p.R.Kind == Kind.Empty)) { x.Junk = true; x.Skip = JunkWhy; return; } x.Why = p.R.Kind == Kind.NotDicom ? "Not a DICOM file" : (p.R.Kind == Kind.Empty ? "The file is empty" : why.TrimEnd('.'));
        }

        // ---- archives. They can come from anybody: the names are made safe, and size, depth and room have limits
        void Unpack(Item x, string dir, Scanner look)
        {
            long sum = 0; busy = Last(x.Rel); try { Unpack(x, x.Path, dir, "", 1, look, ref sum); } catch (DmException e) { string t = e.Message.TrimEnd('.'); if (++x.T.Rounds > 3) x.Why = "It could not be unpacked: " + t; else { x.Stay = t + "."; x.StayMs = AutoHooks.Stuck; } return; } if (look.Stop || x.Stay.Length > 0) return;
            if (x.Why.Length > 0) { if (Early(x) && x.Why.IndexOf("password", StringComparison.Ordinal) < 0) { x.Why = ""; x.Stay = " "; x.StayMs = AutoHooks.Grace; } return; } if (x.Parts.Count == 0) x.Why = "No images in the archive"; AutoHooks.At("unpacked");
        }
        void Unpack(Item x, string file, string dir, string name, int depth, Scanner look, ref long sum)
        {
            string say = name.Length > 0 ? name.TrimEnd('\\') + ": " : ""; FixJob j = new FixJob("zip", new List<Rec>(new Rec[] { Make(file, 0, 0) }), Win.Parent(file), dir, false); j.Layout = "source"; string held = Run(j), why = ""; string line; while (j.Log.TryDequeue(out line)) if (line.StartsWith("error|", StringComparison.Ordinal)) { why = line.Substring(6); if (why.StartsWith(file + ": ", StringComparison.OrdinalIgnoreCase)) why = why.Substring(file.Length + 2); }
            if (j.Error.Length > 0) why = j.Error; if (Break()) { look.Stop = true; return; } if (held.Length > 0) { x.Stay = "Waits for room. " + held; x.StayMs = 10 * AutoHooks.Stuck; return; }
            if (j.Failed > 0 || j.Error.Length > 0)
            {
                int k = why.IndexOf(" GB and there is not enough room", StringComparison.Ordinal); if (k > 0) { long gb; string g = why.Substring(0, k); g = g.Substring(g.LastIndexOf(' ') + 1); if (long.TryParse(g, out gb) && gb > (x.Size >> 30) * 100 + 100) { x.Why = say + "The archive claims to hold " + gb.ToString("N0", CultureInfo.InvariantCulture) + " GB, and that is far more than its size"; return; } x.Stay = "Waits for room. " + why.TrimEnd('.') + "."; x.StayMs = 10 * AutoHooks.Stuck; return; }
                if (why.StartsWith(Win.Text(112), StringComparison.Ordinal)) { x.Stay = "Waits for room. The disk is full."; x.StayMs = 10 * AutoHooks.Stuck; return; } x.Why = say + (why.Length > 0 ? why.TrimEnd('.') : "The archive could not be unpacked"); return;
            }
            if (!Win.Exists(dir)) return; List<string> l = Files.Tree(dir, delegate() { return look.Stop; }); Part[] parts = new Part[l.Count]; long[] sizes = new long[l.Count]; Parallel(look, l.Count, delegate(int i, object bench, byte[] buf)
            {
                int e; Info f; string n = Last(l[i]); using (SafeFileHandle h = Win.OpenRead(l[i], out e)) { if (h.IsInvalid || !Fs.Get(h, out f)) throw new DmException(Win.Text(e) + ": " + l[i]); sizes[i] = f.Size; Part p = new Part(); p.Hash = Fs.Hash(h, buf); p.R = Make(l[i], f.Size, f.Written); p.Name = name + EditJob.Rel(dir, l[i]); if (!look.Check(p.R, bench)) return; Kind k = p.R.Kind; if (k == Kind.NoAccess) throw new DmException((p.R.Why ?? "It cannot be read") + ": " + l[i]); if (k == Kind.NotDicom || k == Kind.Empty)
                {
                    if (Useless(n)) return; if (k == Kind.Empty) { if (!Likely(n)) return; p.Why = "The file is empty"; parts[i] = p; return; } int got; string kind; using (SafeFileHandle h2 = Win.OpenRead(l[i], out e)) { if (h2.IsInvalid) throw new DmException(Win.Text(e) + ": " + l[i]); got = Win.Read(h2, buf, 0, 512); } kind = Archive(buf, got); if (kind.Length > 0) p.Why = "An archive of another kind (" + kind + "). Unpack it by hand"; else if (Likely(n)) p.Why = "Not a DICOM file, but it has a name like an image"; else return; parts[i] = p; return;
                }
                if (k != Kind.Zip && Scanner.Listing(bench)) return; if (k != Kind.Ok) p.Why = (p.R.Why ?? p.R.What).TrimEnd('.'); else if (Scanner.Hollow(bench)) p.Why = HollowWhy; parts[i] = p; }
            });
            if (look.Stop) return; for (int i = 0; i < l.Count; i++) sum += sizes[i]; if (sum > x.Size * 1100 + (1 << 20)) { x.Why = "The archive holds far more than an honest one can"; return; }
            for (int i = 0; i < l.Count; i++)
            {
                Part p = parts[i]; if (p == null) { x.Others++; continue; } if (p.R.Kind != Kind.Zip) { x.Parts.Add(p); continue; } if (depth >= AutoHooks.Deep) { x.Why = p.Name + ": Archives lie in archives more than " + AutoHooks.Deep + " deep. Unpack it by hand"; return; }
                Unpack(x, l[i], Win.Join(Win.Parent(dir), Last(dir) + "-" + i), p.Name + "\\", depth + 1, look, ref sum); if (look.Stop || x.Why.Length > 0 || x.Stay.Length > 0) return; Win.Delete(l[i]);
            }
        }
        // Runs a job as a part of the batch. "" or what it waited for in vain
        string Run(Job j)
        {
            Job was = cur; cur = j; j.Start(); System.Diagnostics.Stopwatch w = null; string held = ""; while (j.Running) { if (Break()) j.Stop = true; string s = j.Wait; if (s.Length == 0) w = null; else if (w == null) w = System.Diagnostics.Stopwatch.StartNew(); else if (w.ElapsedMilliseconds > AutoHooks.Stuck && held.Length == 0) { held = s; j.Stop = true; } Thread.Sleep(15); } cur = was; return held;
        }

        // ---- the same image twice, and different images with the same ID. Nothing is sent when it is not certain which one is right
        List<Part> Match(List<Item> all)
        {
            Dictionary<Key, Part> first = new Dictionary<Key, Part>(); Dictionary<Part, Item> of = new Dictionary<Part, Item>(); List<Part> go = new List<Part>(); const string two = "Another image has the same ID but other content. Nobody knows which one is right";
            foreach (Item x in all) if (x.Why.Length == 0 && x.Stay.Length == 0) foreach (Part p in x.Parts)
            {
                of[p] = x; if (p.Why.Length > 0) continue; Part f; if (!first.TryGetValue(p.R.Sop, out f)) { first[p.R.Sop] = p; continue; } if (f.Hash == p.Hash) { p.First = f; continue; }
                Item y = of[f]; if (y != x && x.Yes && y.Yes) { x.Stay = " "; x.StayMs = 1; continue; } if (y != x && x.Yes) { f.Why = two; first[p.R.Sop] = p; continue; } if (y != x && y.Yes) { p.Why = two; continue; } p.Why = f.Why = y == x ? "The archive has two different images with the same ID. Unpack it and keep the right one" : two;
            }
            foreach (Item x in all) if (x.Why.Length == 0 && x.Stay.Length == 0) foreach (Part p in x.Parts)
            {
                if (p.Why.Length > 0 || p.First != null) continue; ulong h; int m, d; if (seen.Get(p.R.Sop, out h, out m, out d))
                {
                    if (h == p.Hash && (m & SeenList.Open) != 0) { p.Done = p.Known = true; continue; }
                    if (h != p.Hash) { if (!x.Yes) { p.Why = "Another image with the same ID but other content was sent " + new DateTime(2020, 1, 1).AddDays(d).ToString("d MMMM yyyy", CultureInfo.InvariantCulture); continue; } p.R.Change(Rec.Twins, Rec.Twins); }
                }
                go.Add(p);
            }
            return go;
        }
        // True = go on. False = nothing may be sent now
        bool Correct(List<Rec> recs, Dictionary<Key, Part> by, string root, string copies, State st)
        {
            Doing = "Correcting"; EditJob e = new EditJob(recs, set.Fixes.Rules, set.Fixes.Clinic, root, copies, false, false, st); e.AllRules = true; string held = Run(e); if (Break()) return false; if (held.Length > 0 || e.Error.Length > 0) { until = Mono.Now.AddMilliseconds(2 * AutoHooks.Stuck); blockWhy = (held.Length > 0 ? held : e.Error).TrimEnd('.') + "."; Tell("warn", "Nothing could be corrected. " + blockWhy); return false; }
            Dictionary<string, string> why = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); string line; while (e.Log.TryDequeue(out line)) { int i = line.IndexOf(": ", 9 < line.Length ? 9 : 0, StringComparison.Ordinal); if (line.StartsWith("error|", StringComparison.Ordinal) && i > 6) why[line.Substring(6, i - 6)] = line.Substring(i + 2); }
            foreach (Rec r in recs) if (r.Need) { string s; by[r.Sop].Why = "It could not be corrected" + (why.TryGetValue(r.Path, out s) ? ": " + s.TrimEnd('.') : ""); } return true;
        }
        static Target Copy(Target a, long[] used) { Target t = new Target(); t.Calling = a.Calling; t.Thumb = a.Thumb; t.Tls = a.Tls; t.Timeout = a.Timeout; t.Retries = a.Retries; t.Connections = a.Connections; t.MaxPerSecond = a.MaxPerSecond; t.Share = a.Share; t.Window = a.Window; t.Press = a.Press; t.PressTs = a.PressTs; t.RetrySeconds = Math.Min(a.RetrySeconds, Math.Max(1, AutoHooks.Probe / 1000)); t.EndMinutes = Math.Min(a.EndMinutes, AutoHooks.Give / 60000.0); foreach (Node n in a.Nodes) t.Nodes.Add(Node.Make(n.Host, n.Port, n.Weight, n.MaxPerSecond, n.MaxGbDay, n.DayBytes)); return t; }
        void Send(List<Rec> recs, List<Part> parts, string root, State st)
        {
            Doing = "Sending"; Target t = Copy(set.Target, null); seats = t.Nodes.ConvertAll(delegate(Node n) { return Sit(n, "Auto send"); }).ToArray(); try { Send(recs, parts, root, st, t); }
            finally { Job j = cur; if (j is Sender && j.Running) { j.Stop = true; j.Join(60000); } foreach (Seat q in seats) { while (q.Open > 0) q.Leave(); q.Quit(); } seats = new Seat[0]; }
        }
        void Send(List<Rec> recs, List<Part> parts, string root, State st, Target t)
        {
            Sender s = new Sender(t, recs, new Dictionary<string, string>(StringComparer.Ordinal), set.Called, root, st); Job was = cur; cur = s; long[] had = t.Nodes.ConvertAll(delegate(Node n) { return n.DayBytes; }).ToArray(); Share(t, had); if (Break()) return; s.Remarks = new ConcurrentDictionary<Rec, KeyValuePair<int, string>>();
            // Asked before every image. Watched, further down, writes the reasons down
            State main = set.Main; if (main != null) { Dictionary<Rec, ulong> sums = new Dictionary<Rec, ulong>(); foreach (Part p in parts) sums[p.R] = p.Hash; s.Bar = delegate(Rec r) { string w = main.Shuts; if (w.Length > 0) return w; ulong h; bool wait, same; sums.TryGetValue(r, out h); return main.Bars(r.Sop, h, out wait, out same); }; } AutoHooks.At("sending"); s.Start(); System.Diagnostics.Stopwatch down = null, note = System.Diagnostics.Stopwatch.StartNew(); string line; bool full = false; System.Diagnostics.Stopwatch eye = System.Diagnostics.Stopwatch.StartNew(); trouble = ""; long had1 = -1; System.Diagnostics.Stopwatch still = null;
            while (s.Running)
            {
                Share(t, had); if (Break()) s.Stop = true; if (eye.ElapsedMilliseconds > 200) { if (!Watched(parts, st)) s.Stop = true; eye = System.Diagnostics.Stopwatch.StartNew(); } SentNow = s.Done; Rate = s.Rate; bool none = t.Nodes.Count > 0, day1 = none; foreach (Node n in t.Nodes) { none &= n.Down; day1 &= n.MaxGbDay > 0 && n.DayBytes >= n.MaxGbDay * 1e9; } if (!none) down = null; else if (down == null) down = System.Diagnostics.Stopwatch.StartNew(); else if (down.ElapsedMilliseconds > AutoHooks.Away) { away = true; awayWhy = "The PACS does not answer. The files wait and are sent when it is back. (" + t.Nodes[0].Message + ")"; probeAt = Mono.Now.AddMilliseconds(AutoHooks.Probe); s.Stop = true; }
                if (day1) { full = true; s.Stop = true; } bool ill = false; foreach (Node n in t.Nodes) ill |= n.Trouble && !n.Down; long good = s.Done - s.Failed; if (!ill || good != had1) { still = null; had1 = good; } else if (still == null) still = System.Diagnostics.Stopwatch.StartNew(); else if (still.ElapsedMilliseconds > 1.5 * AutoHooks.Give) { foreach (Node n in t.Nodes) if (n.Message.Length > 0) trouble = n.Message; s.Stop = true; } if (none) Mind("wait", "The PACS does not answer. It is tried again."); else if (Mood == "wait") Mind("run", "Running");
                // Long batches are written down on the way, so that a stop does not mean that all of it is sent again
                if (note.ElapsedMilliseconds > 5000) { foreach (Part p in parts) if (p.R.Sent && !p.R.Kept) Note(p); seen.Flush(); note = System.Diagnostics.Stopwatch.StartNew(); } while (s.Log.TryDequeue(out line)) Pass(line); Thread.Sleep(20);
            }
            Watched(parts, st); SortedDictionary<int, int> codes = new SortedDictionary<int, int>(); Dictionary<int, string> texts = new Dictionary<int, string>(); foreach (Part p in parts) { KeyValuePair<int, string> k; if (!s.Remarks.TryGetValue(p.R, out k)) continue; p.Remark = k.Key.ToString("X4"); int c0; codes.TryGetValue(k.Key, out c0); codes[k.Key] = c0 + 1; if (!texts.ContainsKey(k.Key) || texts[k.Key].Length == 0) texts[k.Key] = k.Value ?? ""; }
            foreach (KeyValuePair<int, int> c in codes) Tell("warn", "The PACS saved " + c.Value.ToString("N0", CultureInfo.InvariantCulture) + (c.Value == 1 ? " image" : " images") + " with a remark, " + Remark(c.Key) + (texts[c.Key].Length > 0 ? ": " + texts[c.Key] : ""));
            cur = was; while (s.Log.TryDequeue(out line)) Pass(line); for (int i = 0; i < t.Nodes.Count; i++) { long d = t.Nodes[i].DayBytes; long g = d >= had[i] ? d - had[i] : d; lock (gate) { if (i < used.Length) used[i] += g; } if (i < set.Target.Nodes.Count) set.Target.Nodes[i].DayBytes = d; } if (full) { until = Mono.Now.Add(DateTime.Today.AddDays(1) - DateTime.Now); blockWhy = "The limit for today is reached. Continues tomorrow."; }
            if (s.Error.Length > 0 && !s.Stop) { until = Mono.Now.AddMilliseconds(2 * AutoHooks.Stuck); blockWhy = s.Error.TrimEnd('.') + ". The files wait."; }
        }
        // Lines about single images are left out: they are in the list with the reason
        void Pass(string line) { if (line.IndexOf(set.Folder, StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf(Mine, StringComparison.OrdinalIgnoreCase) >= 0) return; int i = line.IndexOf('|'); if (i > 0) Tell(line.Substring(0, i), line.Substring(i + 1)); }
        static string Remark(int code) { return code.ToString("X4") + (code == 0xB000 ? " (it changed some values)" : code == 0xB006 ? " (it left some values out)" : code == 0xB007 ? " (the values do not fit the kind of image)" : ""); }
        // Bytes sent today to each server since the last question, for the limit that all parts of the program share
        public long[] TakeUsed() { lock (gate) { long[] u = used; used = new long[u.Length]; return u; } }
        void Note(Part p) { if (p.Noted || p.Known) return; p.Noted = true; seen.Set(p.R.Sop, p.Hash, SeenList.Open); }
        static bool Closed(string why) { foreach (string s in new string[] { "The PACS does not know the AE title", "The PACS does not accept the AE title", "The PACS does not support this program", "The PACS refused the connection", "The PACS has too many connections", "The PACS is busy" }) if (why.StartsWith(s, StringComparison.Ordinal)) return true; return false; }
        // What the answer means for the file: Done, a problem of the image (Why), or something that has nothing to do with the image (Stay)
        void Judge(Part p, State st)
        {
            Rec r = p.R; string why = st.WhyBad(r); if (r.Kept || State.IsDoubt(why)) { p.Why = There; p.Had = true; twins[r.Sop] = p.Hash; return; } if (r.Sent) { p.Done = true; return; } if (r.Need) { p.Why = "It could not be corrected"; return; }
            if (!r.Error) { p.Stay = " "; return; } if (Closed(why)) { p.Stay = why; if (until < Mono.Now) { until = Mono.Now.AddMilliseconds(2 * AutoHooks.Stuck); blockWhy = why.TrimEnd('.') + ". The files wait. It is tried again."; Tell("warn", blockWhy); } return; }
            if (why.StartsWith("The PACS ", StringComparison.Ordinal)) p.Why = why; else { p.Stay = why.Length > 0 ? why : " "; }
        }
        // 0111 only says that the PACS has an image with this ID, not that it is this one. So it is fetched and compared with what was sent. Only the same content is handled, everything else is a problem
        // twins: what the PACS answered so for, and what could not be compared yet. Next time it is only fetched, not sent again
        readonly Dictionary<Key, ulong> twins = new Dictionary<Key, ulong>();
        const string There = "The PACS already has an image with this ID";
        void Compare(List<Part> go, string root, State st)
        {
            List<Part> l = go.FindAll(delegate(Part p) { return p.Why == There; }); if (l.Count == 0) return; Doing = "Comparing"; string dir = Win.Join(Mine, "b"); byte[] buf = new byte[1 << 20]; Dictionary<string, List<KeyValuePair<Part, Picture>>> by = new Dictionary<string, List<KeyValuePair<Part, Picture>>>(StringComparer.Ordinal);
            foreach (Part p in l)
            {
                Head h = new Head(); string path = st.PathOf(p.R, root); if (path == null || h.Load(path) != Kind.Ok) { p.Why = There + ", and the file could not be read again to compare"; continue; } Picture x = new Picture(); x.Sop = h.Str(0x00080018); x.Cls = h.Str(0x00080016); x.Series = h.Str(0x0020000E); string study = h.Str(0x0020000D), k = study + "|" + x.Series;
                if (study.Length == 0 || x.Series.Length == 0) { p.Why = There + ", and it cannot be fetched to compare: the file has no study or series ID"; continue; } List<KeyValuePair<Part, Picture>> g; if (!by.TryGetValue(k, out g)) by[k] = g = new List<KeyValuePair<Part, Picture>>(); g.Add(new KeyValuePair<Part, Picture>(p, x));
            }
            Target t = set.Target; int node = 0; Fetcher f = null; Seat q = null; try
            {
                foreach (KeyValuePair<string, List<KeyValuePair<Part, Picture>>> g in by) for (int i = 0; i < g.Value.Count; i += 50)
                {
                    List<KeyValuePair<Part, Picture>> some = g.Value.GetRange(i, Math.Min(50, g.Value.Count - i)); Dictionary<string, string> got = new Dictionary<string, string>(StringComparer.Ordinal), no = new Dictionary<string, string>(StringComparer.Ordinal); string away = "", why = "";
                    for (int tries = 0; tries < t.Nodes.Count && !Break(); tries++)
                    {
                        away = ""; try
                        {
                            if (f == null) { Source s = new Source(); Node n = t.Nodes[node]; q = Place(n, "Auto send, compare"); if (q == null) break; s.Host = n.Host; s.Port = AutoHooks.Ask > 0 ? AutoHooks.Ask : n.Port; s.Called = set.Called; s.Calling = t.Calling; s.Tls = t.Tls; s.Thumb = t.Thumb; s.Timeout = t.Timeout; s.Get = true; f = new Fetcher(s, Break); f.Begin(dir); }
                            f.Saved = delegate(Order o, Got x) { lock (got) got[x.Sop] = Win.Join(dir, x.Path); }; foreach (KeyValuePair<string, string> m in f.Only(g.Key.Substring(0, g.Key.IndexOf('|')), some.ConvertAll(delegate(KeyValuePair<Part, Picture> x) { return x.Value; })).Missing) no[m.Key] = m.Value; break;
                        }
                        catch (ServerAway e) { away = e.Message; } catch (DmException e) { why = e.Message; break; } if (f != null) f.Dispose(); f = null; if (q != null) { q.Leave(); q.Quit(); q = null; } node = (node + 1) % t.Nodes.Count;
                    }
                    foreach (KeyValuePair<Part, Picture> x in some)
                    {
                        Part p = x.Key; string path, w; if (got.TryGetValue(x.Value.Sop, out path)) { try { w = Differ(st.PathOf(p.R, root), path, buf); } catch (DmException e) { w = "it could not be compared: " + e.Message.TrimEnd('.'); } if (w.Length == 0) { p.Why = ""; p.Done = p.Old = true; } else p.Why = There + ", and " + w; Win.Delete(path); continue; }
                        if (Break()) { p.Why = ""; p.Stay = " "; continue; } if (away.Length > 0) { p.Why = ""; p.Stay = There + ", and it could not be fetched to compare: " + away.TrimEnd('.') + "."; continue; } if (!no.TryGetValue(x.Value.Sop, out w)) w = why; p.Why = There + ", and it could not be fetched to compare" + (w.Length > 0 ? ": " + w.TrimEnd('.') : "");
                    }
                }
            }
            finally { if (f != null) f.Dispose(); if (q != null) { q.Leave(); q.Quit(); } Wipe(dir); }
        }
        // Values that a PACS may add by itself: where it can be fetched from. Private values may be added too
        static bool Added(uint tag) { return tag == 0x00080054 || tag == 0x00080056 || tag == 0x00080001 || (tag >> 16 & 1) == 1; }
        static string Name(Head h, int i) { string n = Tags.Name(h.E[i].Tag); return n.Length > 0 ? n : Tags.Show(h.E[i].Tag); }
        static int Size(Head h, int i) { int n = h.E[i].Len == 0xFFFFFFFF ? h.E[i].End - h.E[i].Val : (int)h.E[i].Len; return n; }
        static int Trim(Head h, int i) { int n = Size(h, i), a = h.E[i].Val; if (n > 0 && (h.B[a + n - 1] == 0 || h.B[a + n - 1] == 32) && h.VrOf(i) != "SQ") n--; return n; }
        // "" = every value and every pixel of a is in b too, and b says nothing more. Whether the values are written with or without their kind (implicit, explicit) does not matter
        internal static string Differ(string a, string b, byte[] buf)
        {
            Head x = new Head(), y = new Head(); if (x.Load(a) != Kind.Ok || y.Load(b) != Kind.Ok) return "it could not be compared"; const string plain = "|1.2.840.10008.1.2|1.2.840.10008.1.2.1|"; bool form = x.Ts == y.Ts || plain.Contains("|" + x.Ts + "|") && plain.Contains("|" + y.Ts + "|"); if (!form || x.Big != y.Big || x.Deflated != y.Deflated) return "it cannot be compared, because the PACS has it in another form";
            for (int i = 0; i < x.Count; i++)
            {
                uint t = x.E[i].Tag; if (t >> 16 == 2 || (t & 0xFFFF) == 0 || t >> 16 == 0x7FE0) continue; int j = y.Find(t); if (j < 0) { if (Size(x, i) == 0) continue; return "its content is different: " + Name(x, i); } int n = Trim(x, i), m = Trim(y, j); bool same = n == m; for (int k = 0; same && k < n; k++) same = x.B[x.E[i].Val + k] == y.B[y.E[j].Val + k]; if (same) continue;
                if (x.VrOf(i) == "SQ" && x.Explicit != y.Explicit) return "it cannot be compared, because the PACS has it in another form"; return "its content is different: " + Name(x, i);
            }
            for (int j = 0; j < y.Count; j++) { uint t = y.E[j].Tag; if (t >> 16 == 2 || (t & 0xFFFF) == 0 || t >> 16 == 0x7FE0 || Size(y, j) == 0 || Added(t) || x.Find(t) >= 0) continue; return "its content is different: " + Name(y, j); }
            if (x.PixelPos < 0 != y.PixelPos < 0) return "its content is different: the image itself"; if (x.PixelPos < 0) return ""; if (x.PixelLen != y.PixelLen) return "its content is different: the image itself"; int e;
            using (SafeFileHandle p = Win.OpenRead(a, out e)) using (SafeFileHandle q = Win.OpenRead(b, out e))
            {
                if (p.IsInvalid || q.IsInvalid) return "it could not be compared"; long n = x.PixelLen; if (x.Deflated) { if (x.N - x.PixelPos != y.N - y.PixelPos) return "its content is different: the image itself"; for (int i = 0; i < x.N - x.PixelPos; i++) if (x.B[x.PixelPos + i] != y.B[y.PixelPos + i]) return "its content is different: the image itself"; return ""; }
                if (x.PixelLen == 0xFFFFFFFF) { n = Win.Size(p) - x.PixelPos; if (n != Win.Size(q) - y.PixelPos) return "its content is different: the image itself"; } else { n = Math.Min(n, Win.Size(p) - x.PixelPos); if (n > Win.Size(q) - y.PixelPos) return "its content is different: the image itself"; } return Fs.Equal(p, x.PixelPos, q, y.PixelPos, n, buf) ? "" : "its content is different: the image itself";
            }
        }
        // When the PACS refuses everything it is most likely the PACS that has a problem. Then the files wait a few rounds before they are called problems
        void Whole(List<Part> go)
        {
            int ok = 0, no = 0; foreach (Part p in go) if (p.Done) ok++; else if (p.Why.StartsWith("The PACS ", StringComparison.Ordinal) && !p.Had) no++; if (ok > 0) refusal = ""; inRow = ok > 0 ? 0 : inRow + no; string why = trouble; trouble = ""; if (ok > 0 && why.Length == 0 || ok == 0 && (inRow < 20 || no == 0) && why.Length == 0) return;   // inRow: also when the images come a few at a time
            foreach (Part p in go) if (!p.Done && !p.Had && (ok == 0 || p.Why.Length == 0) && (p.Why.Length == 0 || p.Why.StartsWith("The PACS ", StringComparison.Ordinal))) { if (p.Why.Length > 0) why = p.Why; p.Refused = true; p.Stay = p.Why.Length > 0 ? p.Why : why; p.Why = ""; } string old = refusal; refusal = "The PACS refuses the images. They wait and are tried again. (" + why.TrimEnd('.') + ")"; if (old.Length == 0) Tell("warn", refusal);
        }

        // ---- the files are moved
        void Put(Item x, string why, int ms) { x.T.Why = why.Trim(); x.T.Next = Mono.Now.AddMilliseconds(ms); }
        void Settle(List<Item> all)
        {
            string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); List<Item> ok = new List<Item>(), bad = new List<Item>(); List<Part> closed = new List<Part>(); foreach (Item x in all)
            {
                x.T.Held = false; if (x.Stay.Length > 0) { Put(x, x.Stay, Math.Max(1, x.StayMs)); continue; } Part hold = x.Parts.Find(delegate(Part p) { return p.Held && !p.Done; }); if (hold != null) { x.T.Held = true; Put(x, hold.Stay, AutoHooks.Look * new int[] { 1, 4, 20, 80 }[Math.Min(3, x.T.No++)]); continue; } int no = 0; string first = "", stay = null; foreach (Part p in x.Parts) if (!p.Done) { if (p.Why.Length > 0) { if (no++ == 0) first = p.Why; } else stay = p.Stay; }
                if (stay != null && x.Parts.Exists(delegate(Part p) { return p.Refused; })) { if (++x.T.No <= AutoHooks.Rounds) { Put(x, "", AutoHooks.Stuck * new int[] { 2, 10, 30, 60, 120 }[Math.Min(5, x.T.No) - 1]); continue; } stay = null; foreach (Part p in x.Parts) if (p.Refused) { p.Why = p.Stay; if (no++ == 0) first = p.Why; } else if (!p.Done && p.Why.Length == 0) stay = p.Stay; } if (stay != null) { bool own = stay.Trim().Length > 0 && !Closed(stay) && until < Mono.Now; if (own && ++x.T.Rounds > 3) { no++; first = stay.Trim(); foreach (Part p in x.Parts) if (!p.Done && p.Why.Length == 0) p.Why = first; } else { Put(x, own ? stay : "", own ? AutoHooks.Stuck * x.T.Rounds : 0); continue; } }
                if (no > 0) x.Why = x.Zip ? no.ToString("N0", CultureInfo.InvariantCulture) + " of " + x.Parts.Count.ToString("N0", CultureInfo.InvariantCulture) + (x.Parts.Count == 1 ? " image" : " images") + " not sent. " + first : first; string err, to;
                lock (moving)
                {
                    AutoHooks.At("moving"); if (x.Why.Length > 0) { to = Move(x.H, x.Path, set.Problems, x.Rel, out err); if (to.Length > 0) { AutoHooks.At("problem"); WriteWhy(to, x); } } else to = Move(x.H, x.Path, Win.Join(set.Handled, today), x.Rel, out err);
                }
                x.Dispose(); if (to.Length == 0) { Put(x, (x.Why.Length > 0 || x.Junk ? "" : "Sent, but ") + "it cannot be moved. " + err.TrimEnd('.') + ".", AutoHooks.Stuck); continue; } AutoHooks.At("moved");
                tracks.Remove(x.Rel); for (string d = Win.Parent(x.Rel); d.Length > 0; d = Win.Parent(d)) if (!emptied.Add(d)) break; if (x.Why.Length > 0) { bad.Add(x); Trouble(to, x.Why, x.Parts.Count, DateTime.Now); } else { ok.Add(x); foreach (Part p in x.Parts) if (p.First == null) closed.Add(p); }
            }
            foreach (Part p in closed) seen.Set(p.R.Sop, p.Hash, 0); Remember(ok, bad); seen.Flush();
        }
        // Gives the open file its new place. A name that is taken is never used. Returns the new path, "" when it did not work
        static string Move(SafeFileHandle h, string from, string basis, string rel, out string err)
        {
            err = ""; bool forgot = false; for (int g = 1; g < 100; g++)
            {
                string to = Win.Join(g == 1 ? basis : basis + " (" + g + ")", rel); for (int nr = 1; ; nr++)
                {
                    string c = Fs.NumberedPath(to, nr); int e; if (Win.Exists(c)) continue; try { Win.MakeDir(Win.Parent(c)); } catch (DmException x) { e = x.Code; if (e == 3 || e == 267 || e == 183) { Win.ForgetFolders(); if (!forgot) { forgot = true; nr--; continue; } break; } err = x.Message; return ""; }
                    e = TestHooks.FarDisk ? 17 : Fs.RenameWait(h, c, false); if (e == 0) return c; if (e == 80 || e == 183 || e == 5 && Win.Exists(c)) continue; if (e == 3 || e == 267) { Win.ForgetFolders(); if (!forgot) { forgot = true; nr--; continue; } break; } if (e != 17) { err = Win.Text(e); return ""; }
                    try { using (Tray w = new Tray()) if (!Fs.CopyFile(from, c, false, true, false, w)) continue; } catch (DmException x) { err = x.Message; return ""; } e = Eraser.Remove(h); if (e == 0) return c; Win.Delete(c); err = Win.Text(e); return "";
                }
            }
            err = "The folder has a file with the name of a folder"; return "";
        }
        const string Head1 = "DICOM Migrator, Auto send"; static string WhyName(string p) { string n = Last(p); if (n.Length > 240) n = n.Substring(0, 240); return Win.Join(Win.Parent(p), n + ".why.txt"); }
        // The small text file beside a problem. Only a text file that the program made is ever replaced or removed
        static bool Ours(string p) { if (!p.EndsWith(".why.txt", StringComparison.OrdinalIgnoreCase)) return false; string[] l = Top(p); return l.Length > 0 && l[0] == Head1; }
        static string[] Top(string p) { int e; byte[] b = new byte[4096]; using (SafeFileHandle h = Win.OpenRead(p, out e)) { if (h.IsInvalid) return new string[0]; try { int n = Win.Read(h, b, 0, b.Length); return Encoding.UTF8.GetString(b, 0, n).TrimStart('\uFEFF').Split(new string[] { "\r\n" }, StringSplitOptions.None); } catch (DmException) { return new string[0]; } } }
        void WriteWhy(string to, Item x)
        {
            StringBuilder b = new StringBuilder(Head1 + "\r\nReason: " + x.Why.Replace('\r', ' ').Replace('\n', ' ') + ".\r\nImages: " + x.Parts.Count + "\r\nFile: " + Last(to) + "\r\nWhen: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "\r\n\r\nThe file was not changed. Correct what is wrong and choose Try again in the program, or put the file in the folder again.\r\n"); if (x.Zip && x.Parts.Count > 0) { b.Append("Only what has not been sent is sent the next time.\r\n\r\n"); int n = 0; foreach (Part p in x.Parts) if (!p.Done && ++n <= 200) b.Append(p.Name + ": " + p.Why + "\r\n"); if (n > 200) b.Append("and " + (n - 200) + " more\r\n"); }
            string w = WhyName(to); try { if (Win.Exists(w)) { if (!Ours(w)) return; Win.Delete(w); } using (NewFile f = new NewFile(Fs.Tmp(w, ".dmtmp"), 0)) { byte[] t = Encoding.UTF8.GetBytes("\uFEFF" + b); f.Write(t, t.Length); f.TryName(w, false); } } catch (DmException e) { Tell("warn", "The reason could not be saved: " + e.Message); }
        }

        // ---- problems
        void Trouble(string path, string why, long images, DateTime at) { AutoRow r = new AutoRow(); r.Rel = path.Substring(set.Problems.TrimEnd('\\').Length + 1 <= path.Length && Win.Inside(path, set.Problems) ? set.Problems.TrimEnd('\\').Length + 1 : 0); r.What = why.TrimEnd('.'); r.Images = images; r.At = at; r.Path = path; lock (gate) { issues.Add(r); Problems = issues.Count; } Version++; }
        // The list is what is in the folder, also when somebody has put files there or taken them away
        void ListProblems()
        {
            listedAt = Mono.Now; if (!Win.Exists(set.Problems)) { lock (gate) { if (issues.Count > 0) Version++; issues.Clear(); Problems = 0; } return; } System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); lock (moving)
            {
                List<string> l = Files.Tree(set.Problems, delegate() { return stop; }); if (stop) return; HashSet<string> notes = new HashSet<string>(StringComparer.OrdinalIgnoreCase); Dictionary<string, AutoRow> old = new Dictionary<string, AutoRow>(StringComparer.OrdinalIgnoreCase); lock (gate) foreach (AutoRow r in issues) old[r.Path] = r; List<AutoRow> now = new List<AutoRow>(); foreach (string p in l) if (p.EndsWith(".why.txt", StringComparison.OrdinalIgnoreCase) && Ours(p)) notes.Add(p); HashSet<string> need = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string p in l)
                {
                    if (notes.Contains(p) || p.EndsWith(".dmtmp", StringComparison.OrdinalIgnoreCase)) continue; need.Add(WhyName(p)); AutoRow r; if (!old.TryGetValue(p, out r)) { r = new AutoRow(); r.Path = p; r.Rel = EditJob.Rel(set.Problems, p); r.What = "The reason was not saved. Try again"; string n = WhyName(p); if (notes.Contains(n)) foreach (string s in Top(n)) { long c; DateTime d; if (s.StartsWith("Reason: ", StringComparison.Ordinal)) r.What = s.Substring(8).TrimEnd('.'); else if (s.StartsWith("Images: ", StringComparison.Ordinal) && long.TryParse(s.Substring(8), out c)) r.Images = c; else if (s.StartsWith("When: ", StringComparison.Ordinal) && DateTime.TryParseExact(s.Substring(6), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) r.At = d; } } now.Add(r);
                }
                foreach (string n in notes) if (!need.Contains(n)) Win.Delete(n);   // the file it was about has been taken away
                lock (gate) { if (now.Count != issues.Count) Version++; issues.Clear(); issues.AddRange(now); Problems = now.Count; }
            }
            if (w.ElapsedMilliseconds > 1000) listedAt = listedAt.AddSeconds(Math.Min(3600, w.Elapsed.TotalSeconds * 50));
        }
        static string Lead(string rel) { int i = rel.IndexOf('\\'); return i < 0 ? "" : rel.Substring(0, i); }
        // Many files of one folder with the same reason are one row
        public AutoRow[] Issues(int most)
        {
            Dictionary<string, AutoRow> by = new Dictionary<string, AutoRow>(StringComparer.Ordinal); List<AutoRow> o = new List<AutoRow>(); lock (gate) foreach (AutoRow r in issues)
            {
                string lead = Lead(r.Rel), k = lead + "|" + r.What; AutoRow g; if (!by.TryGetValue(k, out g)) { g = new AutoRow(); g.Rel = r.Rel; g.Name = r.Rel; g.What = r.What; g.Kind = "bad"; g.Path = r.Path; g.Rels = new List<string>(); by[k] = g; o.Add(g); } g.Rels.Add(r.Rel); g.Files++; g.Images += r.Images; if (r.At > g.At) g.At = r.At; if (g.Files == 2 && lead.Length > 0) g.Path = Win.Join(set.Problems, lead); if (g.Files > 1) g.Name = (lead.Length > 0 ? lead + ", " : "") + g.Files.ToString("N0", CultureInfo.InvariantCulture) + " files";
            }
            List<AutoRow> all = new List<AutoRow>(); foreach (AutoRow g in o) { if (g.Files > 1 && g.Files <= 5) { lock (gate) foreach (AutoRow r in issues) if (Lead(r.Rel) == Lead(g.Rel) && r.What == g.What) { AutoRow s = new AutoRow(); s.Rel = s.Name = r.Rel; s.What = r.What; s.Kind = "bad"; s.Path = r.Path; s.Images = r.Images; s.Files = 1; s.At = r.At; s.Rels = new List<string>(new string[] { r.Rel }); all.Add(s); } } else all.Add(g); if (all.Count >= most) break; }
            all.Sort(delegate(AutoRow a, AutoRow b) { int c = b.At.CompareTo(a.At); return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name); }); List<AutoRow> top = new List<AutoRow>(stays); top.AddRange(all); if (top.Count > most) top.RemoveRange(most, top.Count - most); return top.ToArray();
        }
        public int Standing { get { return stays.Length; } }
        // Puts problems back in the folder, so they are sent once more. row null = all of them. anyway: also when another image with the same ID has been sent. Run it as a job, never on the thread of the window
        public int Again(AutoRow row, bool anyway)
        {
            List<string> rels = new List<string>(); if (row != null) { if (row.Rels != null) rels.AddRange(row.Rels); } else lock (gate) foreach (AutoRow r in issues) rels.Add(r.Rel); int n = 0; AutoSet s = set; SeenList list = seen; byte[] buf = new byte[1 << 20]; foreach (string rel in rels)
            {
                if (stop) break; lock (moving)
                {
                    string p = Win.Join(s.Problems, rel); if (!Win.Exists(p) || Ours(p)) continue; int e; string to = "", err; using (SafeFileHandle h = Fs.Open(p, 0x80010000, 1, 3, 0, out e))
                    {
                        if (h.IsInvalid) { Tell("warn", Win.Text(e) + ": " + p); continue; } if (anyway) { list.Set(Permit(Fs.Hash(h, buf)), 1, SeenList.Yes); list.Flush(); } AutoHooks.At("again"); string want = Win.Join(s.Folder, rel); lock (gate) eager.Add(rel); to = Move(h, p, s.Folder, rel, out err); if (to.Length == 0) { Tell("warn", err + ": " + p); continue; } if (!string.Equals(to, want, StringComparison.OrdinalIgnoreCase)) lock (gate) { eager.Remove(rel); if (Win.Inside(to, s.Folder)) eager.Add(EditJob.Rel(s.Folder, to)); }
                    }
                    string w = WhyName(p); if (Ours(w)) Win.Delete(w); for (string d = Win.Parent(p); d.Length > s.Problems.TrimEnd('\\').Length && !Win.IsLink(d); d = Win.Parent(d)) if (Win.DeleteDir(d) != 0) break; n++; lock (gate) { issues.RemoveAll(delegate(AutoRow r) { return string.Equals(r.Path, p, StringComparison.OrdinalIgnoreCase); }); Problems = issues.Count; } Version++;
                }
            }
            lock (gate) if (until > default(DateTime) && blockWhy.StartsWith("The PACS", StringComparison.Ordinal)) until = default(DateTime); Look(); return n;
        }

        // ---- what has been handled. The list is saved, so it is there after a restart
        string LatestFile { get { return Win.Join(set.Home, "latest.txt"); } }
        void Recall()
        {
            HandledImages = HandledFiles = 0; day = DateTime.Today; string[] l = new string[0]; try { if (File.Exists(LatestFile)) l = File.ReadAllLines(LatestFile); } catch (Exception) { } foreach (string s in l) { string[] p = s.Split('\t'); DateTime at; long im, fi; if (p.Length != 6 || !DateTime.TryParseExact(p[0], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out at) || !long.TryParse(p[1], out im) || !long.TryParse(p[2], out fi)) continue; Row(at, im, fi, p[3], p[4], p[5]); }
            if (l.Length > 20000) try { string[] keep = new string[5000]; Array.Copy(l, l.Length - 5000, keep, 0, 5000); DateTime t0 = DateTime.Today; List<string> k = new List<string>(); string mark = t0.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); for (int i = 0; i < l.Length - 5000; i++) if (l[i].StartsWith(mark, StringComparison.Ordinal)) k.Add(l[i]); k.AddRange(keep); Saver.Write(LatestFile, string.Join("\r\n", k) + "\r\n"); } catch (Exception) { }
        }
        // Rows of the same folder with the same result become one when they follow each other
        void Row(DateTime at, long images, long files, string kind, string name, string what)
        {
            lock (gate)
            {
                if (kind == "ok" && at.Date == day) { HandledImages += images; HandledFiles += files; } AutoRow r = null; string key = kind + "|" + name + "|" + what; for (int i = latest.Count - 1; i >= 0 && i >= latest.Count - 8; i--) if (latest[i].Key == key && (at - latest[i].At).TotalMinutes < 10 && (name.EndsWith("\\", StringComparison.Ordinal) || name.Length == 0)) { r = latest[i]; latest.RemoveAt(i); break; }
                if (r == null) { r = new AutoRow(); r.Key = key; r.Kind = kind; r.What = what; } r.At = at; r.Images += images; r.Files += files; string n = name.TrimEnd('\\'); r.Name = name.Length == 0 ? r.Files.ToString("N0", CultureInfo.InvariantCulture) + (r.Files == 1 ? " file" : " files") : n; latest.Add(r); if (latest.Count > 1200) latest.RemoveRange(0, 200);
            }
        }
        void Remember(List<Item> ok, List<Item> bad)
        {
            Dictionary<string, long[]> n = new Dictionary<string, long[]>(StringComparer.Ordinal); List<string> order = new List<string>(); int single = 0; foreach (Item x in ok) if (!x.Zip && x.Rel.IndexOf('\\') < 0) single++; int alone = 0; foreach (Item x in bad) if (x.Rel.IndexOf('\\') < 0) alone++;
            foreach (List<Item> l in new List<Item>[] { ok, bad }) foreach (Item x in l)
            {
                if (x.Junk && x.Skip.Length == 0 && x.Why.Length == 0) continue; long old = 0, fixedN = 0, said = 0; string code = ""; foreach (Part p in x.Parts) { if (p.Old) old++; if (p.R.Changed) fixedN++; if (p.Remark.Length > 0) { said++; if (code.IndexOf(p.Remark, StringComparison.Ordinal) < 0) code += (code.Length > 0 ? ", " : "") + p.Remark; } } string what = x.Why.Length > 0 ? x.Why : x.Junk ? x.Skip : (old == x.Parts.Count ? "Already in the PACS" : (fixedN > 0 ? "Sent, corrected" : "Sent") + (old > 0 ? ". " + old.ToString("N0", CultureInfo.InvariantCulture) + " were already in the PACS" : "")) + (x.Others > 0 ? ". " + x.Others.ToString("N0", CultureInfo.InvariantCulture) + (x.Others == 1 ? " other file inside" : " other files inside") : "") + (said > 0 ? ". The PACS had a remark (" + code + ")" : "");
                string name = Lead(x.Rel); name = x.Zip ? x.Rel : (name.Length > 0 ? name + "\\" : ((x.Why.Length > 0 ? alone : single) > 5 ? "" : x.Rel)); string k = (x.Why.Length > 0 ? "bad" : "ok") + "\t" + name.Replace('\t', ' ') + "\t" + what.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); long[] c; if (!n.TryGetValue(k, out c)) { n[k] = c = new long[2]; order.Add(k); } c[0] += x.Parts.Count; c[1]++;
            }
            DateTime at = DateTime.Now; at = new DateTime(at.Year, at.Month, at.Day, at.Hour, at.Minute, at.Second); StringBuilder b = new StringBuilder(); foreach (string k in order) { string[] p = k.Split('\t'); long[] c = n[k]; Row(at, c[0], c[1], p[0], p[1], p[2]); b.Append(at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "\t" + c[0] + "\t" + c[1] + "\t" + k + "\r\n"); }
            if (b.Length > 0) try { File.AppendAllText(LatestFile, b.ToString(), new UTF8Encoding(false)); } catch (Exception) { }
            long im = 0; foreach (Item x in ok) im += x.Parts.Count; int skip = ok.FindAll(delegate(Item x) { return x.Junk && x.Skip.Length > 0; }).Count; if (skip > 0) Tell("info", skip.ToString("N0", CultureInfo.InvariantCulture) + (skip == 1 ? " file that is not an image" : " files that are not images") + " moved to " + set.Handled + " without being sent"); if (im > 0) Tell("info", im.ToString("N0", CultureInfo.InvariantCulture) + (im == 1 ? " image" : " images") + " sent and moved to " + set.Handled); if (bad.Count > 0) Tell("warn", bad.Count.ToString("N0", CultureInfo.InvariantCulture) + (bad.Count == 1 ? " file" : " files") + " moved to " + set.Problems + ". " + bad[0].Why); Version++;
        }
        public AutoRow[] Latest(int most) { lock (gate) { List<AutoRow> l = new List<AutoRow>(); for (int i = latest.Count - 1; i >= 0 && l.Count < most; i--) l.Add(latest[i]); return l.ToArray(); } }
        public string Busy { get { return busy; } }

        // ---- cleaning. Old days in Handled, only when the user has chosen that, and only folders that have the name of a day
        void Clean()
        {
            if (paused || set.KeepDays <= 0 || cleaned != default(DateTime) && (Mono.Now - cleaned).TotalHours < 1) return; cleaned = Mono.Now; if (!Clock()) return; DateTime last = DateTime.Today.AddDays(-set.KeepDays); foreach (string d in Old(set.Handled, last)) { if (stop) return; long n = Count(d); Wipe(d); if (!Win.Exists(d)) Tell("info", "Deleted " + n.ToString("N0", CultureInfo.InvariantCulture) + " handled files older than " + set.KeepDays + " days: " + d); }
        }
        // Is the date of the computer to be trusted? A clock that is wrong would make new files old. After a jump of more than a week nothing is deleted until the next day has come
        bool Clock()
        {
            DateTime today = DateTime.Today, was = today, from = today; string f = Win.Join(set.Home, "clock.txt"); try { if (File.Exists(f)) { string[] l = File.ReadAllText(f).Trim().Split(' '); if (l.Length != 2 || !Day(l[0], out was) || !Day(l[1], out from)) { was = today; from = today.AddDays(1); } } } catch (Exception) { return false; }
            List<string> late = Old(set.Handled, DateTime.MaxValue).FindAll(delegate(string d) { DateTime x; return Day(Last(d).Substring(0, 10), out x) && x > today.AddDays(1); }); bool ok = late.Count == 0; if (Math.Abs((today - was).TotalDays) > 7 || today < was.AddDays(-1) || from > today.AddDays(1)) from = today.AddDays(1); if (today < from) ok = false;
            try { Saver.Write(f, Text(today) + " " + Text(from)); } catch (Exception) { return false; } string say = ok ? "" : late.Count > 0 ? "Handled has a day that has not come yet, " + Last(late[0]) + ". The date of the computer may be wrong, so no old files are deleted" : "The date of the computer has changed much since the last time. No old files are deleted before tomorrow"; if (say.Length > 0 && say != clockWhy) Tell("warn", say); clockWhy = say; return ok;
        }
        string clockWhy = ""; static string Text(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); } static bool Day(string s, out DateTime d) { return DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d); }
        public static List<string> Old(string handled, DateTime before)
        {
            List<string> l = new List<string>(); if (handled.Length < 4 || !Win.Exists(handled)) return l; Win.List(handled, delegate(FindData x) { DateTime d; string n = x.Name; if ((x.Attr & 16) == 0 || (x.Attr & 0x400) != 0 || n.Length < 10 || !DateTime.TryParseExact(n.Substring(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) || n.Length > 10 && !(n.StartsWith(n.Substring(0, 10) + " (", StringComparison.Ordinal) && n.EndsWith(")", StringComparison.Ordinal))) return; if (d < before) l.Add(Win.Join(handled, n)); }); return l;
        }
        static long Count(string dir) { long n = 0; Win.List(dir, delegate(FindData x) { if ((x.Attr & 16) != 0) { if ((x.Attr & 0x400) == 0) n += Count(Win.Join(dir, x.Name)); } else n++; }); return n; }
        // Deletes a folder that belongs to the program. Links are removed, never followed
        static void Wipe(string dir)
        {
            if (!Win.Exists(dir)) return; if (Win.IsLink(dir)) { Win.DeleteDir(dir); return; } List<FindData> l = new List<FindData>(); Win.List(dir, delegate(FindData x) { l.Add(x); }); foreach (FindData x in l) { string p = Win.Join(dir, x.Name); if ((x.Attr & 16) == 0) Win.Delete(p); else if ((x.Attr & 0x400) != 0) Win.DeleteDir(p); else Wipe(p); } for (int i = 0; i < 5; i++) { int e = Win.DeleteDir(dir); if (e != 145 && e != 32 && e != 5) break; Thread.Sleep(20 << i); } Win.ForgetFolders();
        }
    }

    // Copies what was dropped on the page into the watched folder. The originals stay. Every file gets its name first when it is complete, and nothing is overwritten
    public sealed class AutoDrop : Job
    {
        readonly string[] from; readonly string to; public long Files; public AutoDrop(string[] from, string to) { this.from = from; this.to = to; Title = "Copying to the folder"; }
        protected override void Run()
        {
            List<string[]> l = new List<string[]>(); foreach (string p0 in from) { string p = p0.TrimEnd('\\'); if (Dm.Files.In(p, to) || Dm.Files.In(to, p)) throw new DmException("This is in the folder already, or the folder is in it: " + p); if (Directory.Exists(p)) { string n = Fresh(p.Substring(p.LastIndexOf('\\') + 1).Replace(":", "")); foreach (string f in Dm.Files.Tree(p.Length == 2 ? p + "\\" : p, delegate() { return Stop; })) l.Add(new string[] { f, Win.Join(Win.Join(to, n), EditJob.Rel(p, f)) }); } else if (Win.Exists(p)) l.Add(new string[] { p, Win.Join(to, p.Substring(p.LastIndexOf('\\') + 1)) }); }
            Total = l.Count; Room room = new Room(this, to); using (Tray w = new Tray()) foreach (string[] x in l)
            {
                if (Stop) return; Now = x[0]; try { Info i; int e = Fs.Stat(x[0], out i); if (e != 0) throw new DmException(Win.Text(e)); room.Take(i.Size); Win.MakeDir(Win.Parent(x[1])); for (int nr = 1; ; nr++) if (Fs.CopyFile(x[0], Fs.NumberedPath(x[1], nr), false, false, false, w)) break; Files++; Bytes += i.Size; } catch (Halt) { return; } catch (DmException e) { if (Failed++ < 100) Log.Enqueue("error|" + x[0] + ": " + e.Message); if (Error.Length == 0) Error = Win.Exists(to) ? "" : "The folder cannot be reached: " + to; if (Error.Length > 0) return; } Done++;
            }
        }
        // A folder with the same name as before does not mix with the one that is there
        string Fresh(string n) { if (n.Length == 0) n = "Disk"; for (int i = 1; ; i++) { string x = i == 1 ? n : n + "_" + i; if (!Win.Exists(Win.Join(to, x))) return x; } }
    }
    // The list of problems and trying them again, away from the thread of the window
    public sealed class AutoWork : Job
    {
        readonly AutoLane lane; readonly AutoRow row; readonly bool again, anyway; public AutoRow[] Rows = new AutoRow[0]; public int Count;
        public AutoWork(AutoLane lane) { this.lane = lane; Title = "Reading the problems"; } public AutoWork(AutoLane lane, AutoRow row, bool anyway) { this.lane = lane; this.row = row; this.anyway = anyway; again = true; Title = "Trying again"; }
        protected override void Run() { if (again) Count = lane.Again(row, anyway); else Rows = lane.Issues(300); }
    }
}
