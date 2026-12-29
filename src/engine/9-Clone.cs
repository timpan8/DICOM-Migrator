namespace Dm
{
    // Copies a whole archive in batches that fit the disk: fetch, check, change, upload, confirm, remove. The source is only read.
    // What has happened to every file is written down before the next step is taken, so a stop at any moment continues where it was.

    // For the tests only. The program never changes them
    public static class CloneHooks { public static long Free = -1, Total = -1; public static Action<string> At; internal static void Hit(string s) { Action<string> a = At; if (a != null) a(s); } }

    // The source. This class can list and open for reading, and nothing else in the clone knows how to reach the source
    sealed class SourceFolder
    {
        readonly string root; public SourceFolder(string root) { this.root = root; }
        string Full(string rel) { return rel.Length == 0 ? root : Win.Join(root, rel); }
        public bool There { get { return Win.Look(root) == 0; } }
        public int List(string rel, OnEntry on) { return Win.Each(Full(rel), on); }
        public SafeFileHandle Open(string rel, out int err) { return Win.OpenRead(Full(rel), out err); }
        // A link that leads to a folder in the source itself: what is there is listed in its real place
        public bool Own(string rel) { string to = Win.Real(Full(rel)), all = Win.Real(root); return to.Length > 0 && all.Length > 0 && Win.Inside(to, all); }
    }
    // The only way for the clone to write or remove something. It refuses every path that is not in the clone's own folders, and these are never in the source
    sealed class Ground
    {
        readonly string source; readonly List<string> mine = new List<string>(); readonly ConcurrentDictionary<string, int> seen = new ConcurrentDictionary<string, int>(StringComparer.Ordinal); public Ground(string source) { this.source = source; }
        public void Add(string dir)
        {
            if (source.Length > 0 && (Files.In(dir, source) || Files.In(source, dir))) throw new DmException("The server that is backed up is only read. Choose a folder that is not in it: " + dir); lock (mine) if (!mine.Contains(dir)) mine.Add(dir);
        }
        // A name says nothing about where a folder really is: a link in the folders of the clone can lead into the source. So every folder on the way down is looked at, and again after half a second
        void Straight(string dir, string root)
        {
            dir = dir.TrimEnd('\\'); int t; if (seen.TryGetValue(dir, out t) && unchecked((uint)(Environment.TickCount - t)) < 500) return; if (dir.Length <= root.Length) { if (source.Length > 0 && (Files.In(root, source) || Files.In(source, root))) throw new DmException("This folder leads to the server that is backed up, which is only read. Nothing is changed there: " + root); dir = root; }
            else { Straight(Win.Parent(dir), root); if (Win.IsLink(dir)) throw new DmException("This folder is a link to another place, so nothing is changed there. Remove the link or choose another folder: " + dir); if (!Win.Exists(dir)) return; } if (seen.Count > 20000) seen.Clear(); seen[dir] = Environment.TickCount;
        }
        // The file is a link to another file, so it is no copy. Files that the server has packed (deduplication) look like links but are not
        public static bool Linked(string p) { if (!Win.IsLink(p)) return false; string a = Win.Real(p), d = Win.Real(Win.Parent(p)); return a.Length == 0 || d.Length == 0 || !string.Equals(a, Win.Join(d, p.Substring(p.LastIndexOf('\\') + 1)), StringComparison.OrdinalIgnoreCase); }
        void Check(string p) { Check(p, false); }
        void Check(string p, bool itself) { string at = null; bool ok = false; lock (mine) foreach (string m in mine) if (Win.Inside(p, m)) { ok = true; if (at == null || m.Length < at.Length) at = m; } if (!ok || ("\\" + p + "\\").IndexOf("\\..\\", StringComparison.Ordinal) >= 0 || source.Length > 0 && Win.Inside(p, source)) throw new DmException("This is not a folder of the backup, so nothing is changed there: " + p); Straight(itself ? p : Win.Parent(p), at.TrimEnd('\\')); }
        public NewFile New(string tmp, long size) { Check(tmp); return new NewFile(tmp, size); }
        public void Folder(string p) { Check(p, true); Win.MakeDir(p); }
        public int Remove(string p) { Check(p); return Win.Delete(p); }
        // Only folders without files disappear
        public bool RemoveEmpty(string dir) { Check(Win.Join(dir, "x")); bool empty = true; List<string> sub = new List<string>(); if (Win.Each(dir, delegate(byte[] b, int at, int n, uint attr, uint tag, long size, long time) { if ((attr & 0x410) == 16) sub.Add(Win.Str(b, at, n)); else empty = false; return true; }) != 0) return false; foreach (string s in sub) if (!RemoveEmpty(Win.Join(dir, s))) empty = false; return empty && Win.DeleteDir(dir) == 0; }
    }

    // A file that is only added to. Several threads can wait for the same write to reach the disk
    sealed class Ledger : IDisposable
    {
        readonly FileStream f; Pen now = new Pen(), busy = new Pen(); long end, added, sure, part, saved; readonly object gate = new object(), io = new object(); public volatile string Problem = ""; public bool Damaged; public readonly string File;
        public Ledger(string file) { File = file; f = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 4096); end = f.Length; }
        // Everything that is whole. A block that was cut off by a power failure is taken away, damage in the middle is passed over
        public void Read(Func<byte[], int, bool> on)
        {
            lock (io)
            {
                byte[] b = null; int n; f.Position = 0; while (f.Position < end) { long at = f.Position; if (Pen.Next(f, ref b, out n)) { long back = f.Position; if (!on(b, n)) Damaged = true; f.Position = back; continue; } if (!Pen.Find(f, at + 1)) { if (Written(f, at)) Damaged = true; f.SetLength(at); end = at; break; } Damaged = true; }
            }
        }
        // The end is not whole. A power failure leaves zeros or a few bytes there. Everything else was written once and has been damaged later
        static bool Written(FileStream f, long at) { byte[] h = new byte[16]; f.Position = at; int n = 0, k; while (n < 16 && (k = f.Read(h, n, 16 - n)) > 0) n += k; if (n < 16) return false; foreach (byte x in h) if (x != 0) return true; return false; }
        public void Add(Action<Pen> w) { lock (gate) { w(now); added++; } }
        // Writes what is waiting. hard: it is on the disk itself afterwards. Never throws, what could not be written is tried again
        public bool Write(bool hard)
        {
            long my; lock (gate) my = added; lock (io)
            {
                if (hard && sure >= my) return true; try
                {
                    while (true)
                    {
                        if (busy.Empty) lock (gate) { Pen x = busy; busy = now; now = x; part = added; } if (busy.Empty) { saved = part; break; }
                        busy.Close(); f.Position = end; try { f.Write(busy.B, 0, busy.N); f.Flush(); } catch (Exception) { try { f.SetLength(end); } catch (Exception) { } throw; } end += busy.N; busy.Clear(); saved = part; if (saved >= my) break;
                    }
                    if (hard) { f.Flush(true); sure = saved; } Problem = ""; return true;
                }
                catch (Exception e) { Problem = "What has been done cannot be saved: " + e.Message; return false; }
            }
        }
        public void Dispose() { Write(true); f.Dispose(); }
    }

    // What the user has chosen
    public sealed class ClonePlan
    {
        public string From = "folder", Folder = "", To = "none", ToFolder = "", Space = "", Levels = "Patient ID;Study date;Study", PacsName = ""; internal string Id = ""; public int Share = 50; public bool Auto, Same = true; public Source Server = new Source();
        // From: folder or pacs. To: none, folder or pacs. Space: where the batches are put. Same: the same folders as on the server, otherwise Levels
        static string E(string s) { return Uri.EscapeDataString(s ?? ""); }
        public void Save(string file)
        {
            StringBuilder b = new StringBuilder(); string[] v = { "from", From, "folder", Folder, "to", To, "tofolder", ToFolder, "space", Space, "levels", Levels, "pacs", PacsName, "share", Share.ToString(CultureInfo.InvariantCulture), "auto", Auto ? "1" : "0", "same", Same ? "1" : "0", "host", Server.Host, "port", Server.Port.ToString(CultureInfo.InvariantCulture), "called", Server.Called, "calling", Server.Calling, "listen", Server.Listen.ToString(CultureInfo.InvariantCulture), "get", Server.Get ? "1" : "0", "also", Server.Also, "tls", Server.Tls ? "1" : "0", "thumb", Server.Thumb, "id", Id };
            for (int i = 0; i < v.Length; i += 2) b.Append(v[i] + "\t" + E(v[i + 1]) + "\r\n"); Saver.Write(file, b.ToString());
        }
        public static ClonePlan Load(string file)
        {
            ClonePlan p = new ClonePlan(); Dictionary<string, string> d = new Dictionary<string, string>(); foreach (string l in System.IO.File.ReadAllLines(file)) { int t = l.IndexOf('\t'); if (t > 0) d[l.Substring(0, t)] = Uri.UnescapeDataString(l.Substring(t + 1)); } Func<string, string, string> S = delegate(string k, string n) { string v; return d.TryGetValue(k, out v) ? v : n; }; Func<string, int, int> I = delegate(string k, int n) { int v; return int.TryParse(S(k, ""), out v) ? v : n; };
            p.From = S("from", p.From); p.Folder = S("folder", ""); p.To = S("to", p.To); p.ToFolder = S("tofolder", ""); p.Space = S("space", ""); p.Levels = S("levels", p.Levels); p.PacsName = S("pacs", ""); p.Share = Math.Max(10, Math.Min(90, I("share", 50))); p.Auto = S("auto", "0") == "1"; p.Same = S("same", "1") == "1"; p.Server.Host = S("host", ""); p.Server.Port = I("port", 104); p.Server.Called = S("called", ""); p.Server.Calling = S("calling", ""); p.Server.Listen = I("listen", 11112); p.Server.Get = S("get", "0") == "1"; p.Server.Also = S("also", ""); p.Server.Tls = S("tls", "0") == "1"; p.Server.Thumb = S("thumb", ""); p.Id = S("id", ""); return p;
        }
        public bool Dicom { get { return From == "pacs"; } } public string Source { get { return Dicom ? Server.Name : Folder; } } public string Target { get { return To == "folder" ? ToFolder : (To == "pacs" ? PacsName : ""); } }
    }

    public enum Phase : byte { Fetching = 0, Ready = 1, Uploading = 2, Rest = 3, Done = 4 }   // Rest: everything has been tried, but some files are still on this computer
    // One thing in the list: a file, or a study in a PACS
    sealed class CloneItem { public long Nr, Size, Time; public string Rel = ""; public PacsStudy Study; }
    // One file on this computer, and what has happened to it
    sealed class CFile
    {
        public const byte Fetched = 1, Asked = 2, Changed = 4, Uploaded = 8, Confirmed = 16, Removed = 32, Lost = 64, Fixed = 128; public int N; public long Item, Size, Time; public string Rel, Sop = "", Alt = "", Why = ""; public Key Sum; public byte F; public Kind Kind; public long NowSize, NowTime; public Key AskKey, UpKey;   // Fixed: it is or has been corrected. Now: size and time of the file here when it was uploaded. AskKey: the PACS had no image with this ID before this version was sent. UpKey: the version that is confirmed
       
        // One version of a file: where it is, how large it is and when it was changed
        public static Key Version(string path, long size, long time) { Key k = Key.New(); k.Add(path.ToLowerInvariant()); k.A ^= (ulong)size * 0x9E3779B97F4A7C15UL; k.B ^= (ulong)time * 0xD6E8FEB86659FD93UL; return k; }
        public static Key Version(string path) { Info i; return Fs.Stat(path, out i) == 0 ? Version(path, i.Size, i.Written) : new Key(); }
        public bool Is(byte b) { return (F & b) != 0; } public bool Here { get { return (F & (Removed | Lost)) == 0; } }
    }
    public sealed class CloneBatch
    {
        public int Nr; public long First, Last; internal long[] Some; public Phase Phase; public long Files, Bytes;   // Files, Bytes: what is planned. Some: only these, when files are fetched again
        public long Got, GotBytes, Up, UpBytes, Left, LeftBytes, Failed, Changed, Held; public bool Approved; public string Note = "", Waits = "";   // Waits: why the last upload left the whole batch here
          // Got: fetched and checked. Up: confirmed in the new place. Left: still on this computer
        internal List<CFile> L; internal Ledger Log; internal HashSet<string> Taken; internal HashSet<long> Ready; internal bool Own;   // Own: the status file says that it is of this batch in this backup
          // Ready: things in the list that are done with
        public string Folder { get { return "Batch " + Nr; } }
    }
    // A row for the window
    public sealed class BatchRow : Row
    {
        public int Nr { get; set; } string[] v = new string[7]; public string Name { get { return v[0]; } } public string State { get { return v[1]; } } public string Files { get { return v[2]; } } public string Size { get { return v[3]; } } public string Fetched { get { return v[4]; } } public string Uploaded { get { return v[5]; } } public string Left { get { return v[6]; } }
        static readonly string[] names = { "Name", "State", "Files", "Size", "Fetched", "Uploaded", "Left" }; public void Set(params string[] n) { for (int i = 0; i < n.Length; i++) if (v[i] != n[i]) { v[i] = n[i]; P(names[i]); } }
    }
    public sealed class MissRow { public string Path { get; set; } public string Why { get; set; } public string What { get; set; } internal long Item; }

    // One clone and everything that is known about it. Kept in its own folder
    public sealed class Clone : IDisposable
    {
        sealed class Block { public long At, First, N, Bytes, Files; }
        public readonly string Home; public ClonePlan Plan; Ledger main; readonly List<Block> blocks = new List<Block>(); readonly object gate = new object(); long listEnd; internal readonly List<CloneBatch> All = new List<CloneBatch>(); readonly Dictionary<long, List<MissRow>> misses = new Dictionary<long, List<MissRow>>(); readonly List<string> badDirs = new List<string>(); internal KeyMap Sops;   // Sops: IDs that have been copied and what they contained
        public long Items, Files, Bytes, Next, Added; public int Round; public double Guess; public bool Listed; public DateTime ListedAt; public string Problem { get { return main.Problem.Length > 0 ? main.Problem : ""; } } public string Damage = "";   // Damage: told once when the clone is opened
        // Guess: seconds that fetching will take, from a short measurement. Round: how many times the server has been listed. Added: new files in the last list
        string ListFile { get { return Win.Join(Home, "list.dat"); } }
        public Clone(string home, ClonePlan plan)
        {
            Home = home; string pf = Win.Join(home, "plan.txt"); Plan = plan ?? ClonePlan.Load(pf); Apart(); Directory.CreateDirectory(home);  main = new Ledger(Win.Join(home, "clone.dat")); try { Load(plan == null ? Plan.Id : ""); } catch (Exception) { main.Dispose(); throw; }
        }
        public static bool Exists(string home) { return System.IO.File.Exists(Win.Join(home, "plan.txt")); }
        // Nothing is saved in the server that is cloned, not even the status
        void Apart() { if (!Plan.Dicom && Plan.Folder.Length > 0 && Dm.Files.In(Home, Plan.Folder)) throw new DmException("The server that is backed up is only read, but the status of the backup would be saved in it: " + Home); }
        public void SavePlan() { Apart(); Plan.Id = Id.ToString(); Plan.Save(Win.Join(Home, "plan.txt")); }

        // ---- who the server (F) and the new place (T) are. Half a clone in one PACS and half in another would look complete, so what has been used is remembered
        // folder and path, or pacs, AE title, addresses, and then each clinic and its AE title
        readonly Dictionary<char, string[]> who = new Dictionary<char, string[]>();
        internal void Meet(char q, string[] now)
        {
            lock (who)
            {
                string[] was; if (who.TryGetValue(q, out was) && was[0] == now[0] && now[0] == "pacs") { List<string> l = new List<string>(now); for (int i = 3; i + 1 < was.Length; i += 2) if (Ae(now, was[i]) == null) { l.Add(was[i]); l.Add(was[i + 1]); } now = l.ToArray(); }   // clinics that are not in this batch are remembered
                if (was != null && was.SequenceEqual(now)) return; who[q] = now; Who(q, now);
            }
            Sure(null);
        }
        void Who(char q, string[] now) { main.Add(delegate(Pen p) { p.Byte('W'); p.Byte((byte)q); p.Var((ulong)now.Length); foreach (string s in now) p.Str(s); }); }
        static string Ae(string[] w, string clinic) { for (int i = 3; i + 1 < w.Length; i += 2) if (w[i] == clinic) return w[i + 1]; return null; }
        static string Name(string[] w) { return w[0] == "folder" ? w[1] : w[1] + " at " + w[2].Replace(" ", ", "); }
        // "" or why this may be another one. A PACS can get or lose an address, but one has to be the same. A new clinic is no difference
        internal string Other(char q, string[] now)
        {
            string[] was; lock (who) who.TryGetValue(q, out was); string what = now[0] == "folder" ? "folder" : "PACS", end = q == 'F' ? " than the one that this backup is made from" : " than the one that this backup uploads to"; if (was == null) return q == 'T' ? Sum("Up") == 0 ? "" : "It is not known where this backup has uploaded, because its status was damaged. This may be another " + what + ": " + Name(now) : Listed ? "It is not known what this backup was made from, because its status was damaged. This may be another " + what + ": " + Name(now) : "";
            bool same = was[0] == now[0] && string.Equals(was[1], now[1], now[0] == "folder" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal); if (same && now[0] == "pacs") { same = was[2].Split(' ').Intersect(now[2].Split(' ')).Any(); for (int i = 3; same && i + 1 < now.Length; i += 2) { string a = Ae(was, now[i]); if (a != null && a != now[i + 1]) return "The AE title of " + now[i] + " was " + a + " and is now " + now[i + 1] + ". This may be another PACS" + end; } }
            return same ? "" : "This may be another " + what + end + ". Before: " + Name(was) + ". Now: " + Name(now);
        }
        internal string[] From() { return Plan.Dicom ? new string[] { "pacs", Plan.Server.Called, (Plan.Server.Host + ":" + Plan.Server.Port.ToString(CultureInfo.InvariantCulture)).ToLowerInvariant() } : new string[] { "folder", Plan.Folder.TrimEnd('\\') }; }
        internal const string Ask = ". Nothing has been done. Confirm that it is the same one, or start a new backup";

        // ---- the list
        internal Key Id;   // of this backup, in all its files
        void Foreign(string file) { throw new DmException("This file belongs to another backup: " + file + ". Put the right file back, or remove the backup here and start it again"); }
        void Load(string said)
        {
            main.Read(delegate(byte[] b, int n)
            {
                for (int p = 0; p < n; ) switch ((char)b[p++])
                    {
                        case 'I': Round = (int)Pen.GetVar(b, ref p); listEnd = (long)Pen.GetVar(b, ref p); Added = (long)Pen.GetVar(b, ref p); Guess = Pen.GetVar(b, ref p); ListedAt = DateTime.FromBinary((long)Pen.Get(b, ref p)); Listed = true; badDirs.Clear(); break;
                        case 'N': Id = Pen.GetKey(b, ref p); break;
                        case 'D': badDirs.Add(Str(b, ref p)); break;
                        case 'B': { CloneBatch x = new CloneBatch(); x.Nr = (int)Pen.GetVar(b, ref p); x.First = (long)Pen.GetVar(b, ref p); x.Last = (long)Pen.GetVar(b, ref p); x.Files = (long)Pen.GetVar(b, ref p); x.Bytes = (long)Pen.GetVar(b, ref p); int k = (int)Pen.GetVar(b, ref p); if (k > 0) { x.Some = new long[k - 1]; for (int i = 0; i < k - 1; i++) x.Some[i] = (long)Pen.GetVar(b, ref p); } else Next = Math.Max(Next, x.Last); All.Add(x); break; }
                        case 'E': { int nr = (int)Pen.GetVar(b, ref p); long last = (long)Pen.GetVar(b, ref p), files = (long)Pen.GetVar(b, ref p), bytes = (long)Pen.GetVar(b, ref p); CloneBatch x = Of(nr); if (x == null) return false; x.Last = last; x.Files = files; x.Bytes = bytes; Next = last; break; }
                        case 'P': { CloneBatch x = Of((int)Pen.GetVar(b, ref p)) ?? new CloneBatch(); x.Phase = (Phase)b[p++]; x.Got = (long)Pen.GetVar(b, ref p); x.GotBytes = (long)Pen.GetVar(b, ref p); x.Up = (long)Pen.GetVar(b, ref p); x.UpBytes = (long)Pen.GetVar(b, ref p); x.Left = (long)Pen.GetVar(b, ref p); x.LeftBytes = (long)Pen.GetVar(b, ref p); x.Changed = (long)Pen.GetVar(b, ref p); x.Approved = b[p++] == 1; break; }
                        case 'X': { MissRow m = new MissRow(); m.Item = (long)Pen.GetVar(b, ref p); m.What = Str(b, ref p); m.Path = Str(b, ref p); m.Why = Str(b, ref p); Put(m); break; }
                        case 'G': Drop((long)Pen.GetVar(b, ref p)); break;
                        case 'W': { char q = (char)b[p++]; string[] s = new string[(int)Pen.GetVar(b, ref p)]; for (int i = 0; i < s.Length; i++) s[i] = Str(b, ref p); who[q] = s; break; }
                        case 'H': main.Damaged = false; break;   // the damage before this has been dealt with
                        default: return false;
                    }
                return true;
            });
            Key none = new Key(); if (said.Length > 0 && !Id.Equals(none) && Id.ToString() != said) Foreign(main.File); if (Id.Equals(none) && said.Length == 32) { Id.A = Convert.ToUInt64(said.Substring(0, 16), 16); Id.B = Convert.ToUInt64(said.Substring(16), 16); if (Id.ToString() != said) Id = none; }
            if (Id.Equals(none)) { if (Listed || All.Count > 0) Foreign(main.File); Id = Key.New(); Id.Add(Guid.NewGuid().ToString("N")); main.Add(delegate(Pen p) { p.Byte('N'); p.Key(Id); }); main.Write(true); } SavePlan();
            if (!Listed) { listEnd = 0; Next = 0; } else if (main.Damaged) More(); Index(); if (!Listed && All.Count > 0) Lost(); if (main.Damaged) foreach (CloneBatch b in All) if (b.Some == null ? b.Last > Items : b.Some.Length > 0 && b.Some.Max() >= Items) Lost(); foreach (CloneBatch b in All) if (b.Phase != Phase.Done) Open(b); if (main.Damaged) { Damage = Hurt; Audit(); if (Listed) { Added = Math.Max(1, Added); main.Add(delegate(Pen p) { PutList(p); p.Byte('H'); }); main.Write(true); } }
        }
        const string Hurt = "The status of the backup was damaged. What is not certain is fetched and uploaded again. Files that are already in the new place are recognized and not copied twice.";
        // The status does not say for certain how long the list is. Every whole part that follows belongs to it: what is there twice or too early does no harm, but what is cut off would be forgotten
        void More() { if (!System.IO.File.Exists(ListFile)) return; using (FileStream f = new FileStream(ListFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096)) { byte[] b = null; int n; f.Position = listEnd; while (f.Position < f.Length && Pen.Next(f, ref b, out n)) listEnd = f.Position; } }
        // The status has a hole. Everything in the list that no batch knows about is put on the list of files to fetch again
        void Audit()
        {
            System.Collections.BitArray ok = new System.Collections.BitArray((int)Math.Min(int.MaxValue, Items)); Dictionary<long, int> images = new Dictionary<long, int>(); foreach (CloneBatch b in All)
            {
                if (b.Phase == Phase.Fetching) { if (b.Some != null) foreach (long i in b.Some) ok[(int)i] = true; else for (long i = b.First; i < b.Last && i < Items; i++) ok[(int)i] = true; continue; }
                List<CFile> l = b.L; if (l == null) { string file = FileOf(b); if (!System.IO.File.Exists(file)) continue; CloneBatch t = new CloneBatch(); t.L = new List<CFile>(); t.Ready = new HashSet<long>(); t.Nr = b.Nr; using (Ledger x = new Ledger(file)) ReadOne(t, x, null); if (!t.Own) continue; l = t.L; }
                foreach (CFile f in l) if (f != null && !f.Is(CFile.Lost) && f.Item < Items) { if (!Plan.Dicom) { ok[(int)f.Item] = true; continue; } int n; images.TryGetValue(f.Item, out n); images[f.Item] = n + 1; }
            }
            foreach (long i in misses.Keys) if (i < Items) ok[(int)i] = true; foreach (CloneItem x in Read(0, Math.Min(Next, Items))) { if (ok[(int)x.Nr]) continue; int n; if (x.Study != null && images.TryGetValue(x.Nr, out n) && x.Study.Images > 0 && n >= x.Study.Images) continue; Miss(x.Nr, "Not certain", x.Rel, "The status was damaged, so it is not known whether this was copied", true); }
        }
        internal static string Str(byte[] b, ref int p) { string s = Pack.Get(b, p); p = Pack.Next(b, p); return s; }
        CloneBatch Of(int nr) { return All.Find(delegate(CloneBatch b) { return b.Nr == nr; }); }
        // Where each part of the list begins. The list itself stays on the disk
        void Index()
        {
            blocks.Clear(); Items = Files = Bytes = 0; if (!System.IO.File.Exists(ListFile)) { if (listEnd > 0) Lost(); return; }
            using (FileStream f = new FileStream(ListFile, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 4096)) { if (f.Length < listEnd) { Lost(); return; } if (f.Length > listEnd) f.SetLength(listEnd); byte[] h = new byte[40]; for (long at = 0; at < listEnd; ) { f.Position = at; if (f.Read(h, 0, 40) < 40) { Lost(); return; } Note(at, BitConverter.ToInt64(h, 16), BitConverter.ToInt64(h, 24), BitConverter.ToInt64(h, 32)); at += 16 + (uint)BitConverter.ToInt32(h, 4); } }
        }
        void Lost() { throw new DmException("The list of the backup is damaged: " + ListFile + ". Remove the backup here and start it again. Files that are already in the new place are recognized and not copied twice"); }
        void Note(long at, long n, long bytes, long files) { Block b = new Block(); b.At = at; b.First = Items; b.N = n; b.Bytes = bytes; b.Files = files; blocks.Add(b); Items += n; Bytes += bytes; Files += files; }
        // Adds to the list. Every part begins with how much there is in it
        internal sealed class Writer : IDisposable
        {
            readonly Clone c; readonly FileStream f; long end; public readonly long Start; public Writer(Clone c) { this.c = c; Start = c.listEnd; f = new FileStream(c.ListFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 4096); f.SetLength(c.listEnd); end = c.listEnd; }
            public Pen Begin() { Pen p = new Pen(); p.Long(0); p.Long(0); p.Long(0); p.Byte(4); p.Key(c.Id); return p; }
            public void Put(Pen p, long n, long bytes, long files) { if (n == 0) return; BitConverter.GetBytes(n).CopyTo(p.B, 16); BitConverter.GetBytes(bytes).CopyTo(p.B, 24); BitConverter.GetBytes(files).CopyTo(p.B, 32); p.Close(); lock (f) { f.Position = end; f.Write(p.B, 0, p.N); lock (c.gate) c.Note(end, n, bytes, files); end += p.N; } }
            public void Flush() { lock (f) { f.Flush(true); c.listEnd = end; } } public void Dispose() { f.Dispose(); }
        }
        // A new list has been made and is complete
        internal void SaveList(int round, long added, double guess, List<string> bad) { Round = round; Added = added; Guess = guess; Listed = true; ListedAt = DateTime.Now; lock (gate) { badDirs.Clear(); badDirs.AddRange(bad); } main.Add(PutList); Sure(null); }
        void PutList(Pen p) { p.Byte('I'); p.Var((ulong)Round); p.Var((ulong)listEnd); p.Var((ulong)Added); p.Var((ulong)Math.Max(0, Guess)); p.Long((ulong)ListedAt.ToBinary()); foreach (string s in badDirs) { p.Byte('D'); p.Str(s); } }
        internal void Undo(long end) { lock (gate) { listEnd = end; Index(); } }
        internal IEnumerable<CloneItem> Read(long from, long to)
        {
            if (from >= to) yield break; byte[] b = null; int n; int i; lock (gate) { int a = 0, z = blocks.Count - 1; while (a < z) { int m = (a + z + 1) / 2; if (blocks[m].First <= from) a = m; else z = m - 1; } i = a; }
            using (FileStream f = new FileStream(ListFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096))
                for (; ; i++)
                {
                    Block k; lock (gate) { if (i >= blocks.Count) yield break; k = blocks[i]; } if (k.First >= to) yield break; f.Position = k.At; if (!Pen.Next(f, ref b, out n)) Lost(); bool own = false; string dir = ""; long nr = k.First;
                    for (int p = 24; p < n; )
                    {
                        byte op = b[p++]; if (op == 4) { own = Pen.GetKey(b, ref p).Equals(Id); continue; } if (!own) Foreign(ListFile); if (op == 1) { dir = Str(b, ref p); continue; } CloneItem x = new CloneItem(); x.Nr = nr++; bool use = x.Nr >= from; if (x.Nr >= to) yield break;
                        if (op == 2) { if (use) { string s = Pack.Get(b, p); x.Rel = dir.Length == 0 ? s : dir + "\\" + s; } p = Pack.Next(b, p); x.Size = (long)Pen.GetVar(b, ref p); x.Time = (long)Pen.Get(b, ref p); } else { PacsStudy s = new PacsStudy(); s.Uid = Str(b, ref p); s.Date = Str(b, ref p); s.Modality = Str(b, ref p); s.Images = (int)Pen.GetVar(b, ref p); x.Study = s; x.Rel = s.Uid; } if (use) yield return x;
                    }
                }
        }
        internal IEnumerable<CloneItem> Read(CloneBatch b) { if (b.Some == null) { foreach (CloneItem x in Read(b.First, b.Last)) yield return x; yield break; } foreach (long i in b.Some) foreach (CloneItem x in Read(i, i + 1)) yield return x; }
        internal static Key KeyOf(string dir, string name, long size, long time) { Key k = Key.New(); k.Add(dir); k.Add(name); k.A ^= (ulong)size * 0x9E3779B97F4A7C15UL; k.B ^= (ulong)time * 0xD6E8FEB86659FD93UL; if (k.A == 0 && k.B == 0) k.A = 1; return k; }
        internal KeyMap Known() { KeyMap m = new KeyMap(Plan.Dicom); foreach (CloneItem x in Read(0, Items)) { if (x.Study != null) { m.Set(KeyOf("", x.Study.Uid, x.Study.Images, 0), x.Nr); continue; } int i = x.Rel.LastIndexOf('\\'); m.Set(KeyOf(i < 0 ? "" : x.Rel.Substring(0, i), x.Rel.Substring(i + 1), x.Size, x.Time), 0); } return m; }

        // ---- batches
        internal CloneBatch New(long first, long last, long[] some, long files, long bytes)
        {
            CloneBatch b = new CloneBatch(); lock (gate) { b.Nr = 1; foreach (CloneBatch x in All) b.Nr = Math.Max(b.Nr, x.Nr + 1); b.First = first; b.Last = last; b.Some = some; b.Files = files; b.Bytes = bytes; if (some == null) Next = last; } b.L = new List<CFile>(); b.Taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase); b.Ready = new HashSet<long>();
            main.Add(delegate(Pen p) { p.Byte('B'); p.Var((ulong)b.Nr); p.Var((ulong)first); p.Var((ulong)last); p.Var((ulong)files); p.Var((ulong)bytes); if (some == null) p.Var(0); else { p.Var((ulong)some.Length + 1); foreach (long x in some) p.Var((ulong)x); } }); string file = FileOf(b); if (System.IO.File.Exists(file)) System.IO.File.Delete(file); lock (who) foreach (KeyValuePair<char, string[]> w in who) Who(w.Key, w.Value); b.Log = Fresh(b); lock (gate) All.Add(b); return b;   // once more for each batch, so that damage in one place does not make it unknown
       
        }
        Ledger Fresh(CloneBatch b) { Ledger l = new Ledger(FileOf(b)); l.Add(delegate(Pen p) { p.Byte('N'); p.Key(Id); p.Var((ulong)b.Nr); }); return l; }
        string FileOf(CloneBatch b) { return Win.Join(Home, "batch-" + b.Nr.ToString("000000") + ".dat"); }
        internal void EndAt(CloneBatch b, long last, long files, long bytes) { lock (gate) { b.Last = last; b.Files = files; b.Bytes = bytes; Next = last; } main.Add(delegate(Pen p) { p.Byte('E'); p.Var((ulong)b.Nr); p.Var((ulong)last); p.Var((ulong)files); p.Var((ulong)bytes); }); }
        internal void Save(CloneBatch b) { main.Add(delegate(Pen p) { p.Byte('P'); p.Var((ulong)b.Nr); p.Byte((byte)b.Phase); foreach (long v in new long[] { b.Got, b.GotBytes, b.Up, b.UpBytes, b.Left, b.LeftBytes, b.Changed }) p.Var((ulong)Math.Max(0, v)); p.Byte(b.Approved ? 1 : 0); }); }
        // The user has said that this batch may be uploaded
        public void Approve(int nr) { CloneBatch b = Of(nr); if (b != null) { b.Approved = true; Save(b); main.Write(true); } }
        internal bool Sure(CloneBatch b) { bool ok = b == null || b.Log == null || b.Log.Write(true); return main.Write(true) && ok; }
        internal bool Beat() { bool ok = main.Write(false); CloneBatch[] l; lock (gate) l = All.ToArray(); foreach (CloneBatch b in l) { Ledger x = b.Log; if (x != null) try { ok &= x.Write(false); } catch (ObjectDisposedException) { } } return ok; }
        // N whose status this is, F fetched and checked, C changed, O not changed after all, A the PACS did not have it before, U uploaded, K which version, Q this version is not uploaded after all, V confirmed, R removed, Z not here any more, W why it stays, S one thing in the list is done with
        void ReadOne(CloneBatch b, Ledger log, Action<CFile> first)
        {
            b.Own = false; log.Read(delegate(byte[] d, int n)
            {
                for (int p = 0; p < n; )
                {
                    char op = (char)d[p++]; if (op == 'S') { b.Ready.Add((long)Pen.GetVar(d, ref p)); continue; } if (op == 'N') { Key id = Pen.GetKey(d, ref p); b.Own = Pen.GetVar(d, ref p) == (ulong)b.Nr && id.Equals(Id); if (!b.Own) return true; continue; } int k = (int)Pen.GetVar(d, ref p);
                    if (op == 'F') { CFile f = new CFile(); f.N = k; f.Item = (long)Pen.GetVar(d, ref p); f.Size = (long)Pen.GetVar(d, ref p); f.Time = (long)Pen.Get(d, ref p); f.Sum = Pen.GetKey(d, ref p); f.Kind = (Kind)d[p++]; f.Rel = Str(d, ref p); f.Sop = Str(d, ref p); f.F = CFile.Fetched; f.NowSize = f.Size; f.NowTime = f.Time; while (b.L.Count <= k) b.L.Add(null); b.L[k] = f; if (first != null) first(f); continue; }
                    CFile x = k < b.L.Count ? b.L[k] : null; string s = "CUW".IndexOf(op) >= 0 ? Str(d, ref p) : ""; if (x == null) { if ("CAK".IndexOf(op) >= 0) Pen.GetKey(d, ref p); continue; }
                    switch (op) { case 'C': { Key t = Pen.GetKey(d, ref p); x.F |= CFile.Changed | CFile.Fixed; if (s.Length > 0) x.Alt = s; else { x.NowSize = (long)t.A; x.NowTime = (long)t.B; } break; } case 'A': x.AskKey = Pen.GetKey(d, ref p); x.F |= CFile.Asked; break; case 'K': x.UpKey = Pen.GetKey(d, ref p); break; case 'Q': x.F &= 255 - CFile.Uploaded - CFile.Confirmed; break; case 'O': x.F &= 255 - CFile.Changed; x.Alt = ""; x.NowSize = x.Size; x.NowTime = x.Time; break; case 'U': x.F |= CFile.Uploaded; break; case 'V': x.F |= CFile.Confirmed; x.Why = ""; break; case 'R': x.F |= CFile.Removed; break; case 'Z': x.F |= CFile.Lost; break; case 'W': x.Why = s; break; default: return false; }
                }
                return true;
            });
        }
        internal void Open(CloneBatch b)
        {
            b.L = new List<CFile>(); b.Ready = new HashSet<long>(); b.Taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase); b.Log = new Ledger(FileOf(b)); ReadOne(b, b.Log, null);
            // The status of another backup or another batch says nothing about these files. It is put aside, and everything in the batch begins again
            if (!b.Own) { bool hurt = b.Log.Damaged; b.Log.Dispose(); string file = FileOf(b); if (new FileInfo(file).Length > 0) { System.IO.File.Move(file, file + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".other"); Damage = Hurt; } else { if (hurt || b.Got > 0) Damage = Hurt; System.IO.File.Delete(file); } b.L.Clear(); b.Ready.Clear(); b.Got = 0; b.Log = Fresh(b); b.Phase = Phase.Fetching; b.Approved = false; Save(b); } b.L.RemoveAll(delegate(CFile f) { return f == null; }); long said = b.Got; Count(b); foreach (CFile f in b.L) if (!f.Is(CFile.Lost)) b.Taken.Add(f.Rel);
            if (b.Log.Damaged || b.Phase != Phase.Fetching && b.Got < said) { b.Phase = Phase.Fetching; b.Approved = false; b.Ready.Clear(); Damage = Hurt; Save(b); }   // what is missing in the status is fetched again, the rest is kept
        }
        internal void Count(CloneBatch b) { long g = 0, gb = 0, u = 0, ub = 0, l = 0, lb = 0, c = 0; lock (b) { foreach (CFile f in b.L) { if (f.Is(CFile.Lost)) continue; g++; gb += f.Size; if (f.Is(CFile.Confirmed)) { u++; ub += f.Size; } if (f.Here) { l++; lb += f.Size; } if (f.Is(CFile.Changed)) c++; } b.Got = g; b.GotBytes = gb; b.Up = u; b.UpBytes = ub; b.Left = l; b.LeftBytes = lb; b.Changed = c; } }
        internal void Close(CloneBatch b) { Ledger x = b.Log; b.Log = null; if (x != null) x.Dispose(); b.L = null; b.Taken = null; b.Ready = null; }
        internal int Top(CloneBatch b) { int m = -1; foreach (CFile f in b.L) m = Math.Max(m, f.N); return m + 1; }
        internal static void Fetched(CloneBatch b, CFile f) { f.F = CFile.Fetched; f.NowSize = f.Size; f.NowTime = f.Time; lock (b) { b.L.Add(f); b.Got++; b.GotBytes += f.Size; b.Left++; b.LeftBytes += f.Size; } b.Log.Add(delegate(Pen p) { p.Byte('F'); p.Var((ulong)f.N); p.Var((ulong)f.Item); p.Var((ulong)f.Size); p.Long((ulong)f.Time); p.Key(f.Sum); p.Byte((byte)f.Kind); p.Str(f.Rel); p.Str(f.Sop); }); }
        internal static void Mark(CloneBatch b, CFile f, char op, string s, Key k)
        {
            lock (b) switch (op) { case 'C': if (!f.Is(CFile.Changed)) b.Changed++; f.F |= CFile.Changed | CFile.Fixed; if (s.Length > 0) f.Alt = s; else { f.NowSize = (long)k.A; f.NowTime = (long)k.B; } break; case 'A': f.AskKey = k; f.F |= CFile.Asked; break; case 'K': f.UpKey = k; break; case 'Q': if (f.Is(CFile.Confirmed)) { b.Up--; b.UpBytes -= f.Size; } f.F &= 255 - CFile.Uploaded - CFile.Confirmed; break; case 'O': if (f.Is(CFile.Changed)) b.Changed--; f.F &= 255 - CFile.Changed; f.Alt = ""; f.NowSize = f.Size; f.NowTime = f.Time; break; case 'U': f.F |= CFile.Uploaded; break; case 'V': if (!f.Is(CFile.Confirmed)) { b.Up++; b.UpBytes += f.Size; } f.F |= CFile.Confirmed; f.Why = ""; break; case 'R': if (f.Here) { b.Left--; b.LeftBytes -= f.Size; } f.F |= CFile.Removed; break; case 'Z': if (!f.Is(CFile.Lost)) { b.Got--; b.GotBytes -= f.Size; if (f.Here) { b.Left--; b.LeftBytes -= f.Size; } } f.F |= CFile.Lost; break; case 'W': if (f.Why == s) return; f.Why = s; break; }
            b.Log.Add(delegate(Pen p) { p.Byte(op); p.Var((ulong)f.N); if ("CUW".IndexOf(op) >= 0) p.Str(s); if ("CAK".IndexOf(op) >= 0) p.Key(k); });
        }
        internal static void Finished(CloneBatch b, long item) { lock (b) b.Ready.Add(item); b.Log.Add(delegate(Pen p) { p.Byte('S'); p.Var((ulong)item); }); }
        // The IDs of everything that has been copied: what a PACS already has from us, and what has been fetched from a PACS
        internal void LoadSops() { if (Sops != null) return; KeyMap m = new KeyMap(true); CloneBatch[] l; lock (gate) l = All.ToArray(); foreach (CloneBatch b in l) { if (b.L != null) { foreach (CFile f in b.L) Learn(m, f); continue; } string file = FileOf(b); if (!System.IO.File.Exists(file)) continue; CloneBatch t = new CloneBatch(); t.L = new List<CFile>(); t.Ready = new HashSet<long>(); t.Nr = b.Nr; using (Ledger x = new Ledger(file)) ReadOne(t, x, null); if (!t.Own) continue; foreach (CFile f in t.L) if (f != null) Learn(m, f); } Sops = m; }
        void Learn(KeyMap m, CFile f) { if (f.Sop.Length > 0 && !f.Is(CFile.Lost) && (Plan.Dicom || f.Is(CFile.Confirmed))) m.Set(Fetcher.KeyOf(f.Sop), (long)f.Sum.A); }

        // ---- what did not work
        void Put(MissRow m) { List<MissRow> l; if (!misses.TryGetValue(m.Item, out l)) misses[m.Item] = l = new List<MissRow>(1); l.RemoveAll(delegate(MissRow x) { return x.Path == m.Path; }); l.Add(m); }
        void Drop(long item) { misses.Remove(item); }
        internal void Miss(long item, string what, string path, string why) { Miss(item, what, path, why, false); }
        void Miss(long item, string what, string path, string why, bool many) { MissRow m = new MissRow(); m.Item = item; m.What = what; m.Path = path; m.Why = why; lock (gate) { Put(m); if (!many && misses.Count > 200000) throw new DmException("More than 200,000 files could not be read. Check the access to the server before the backup goes on. The last answer was: " + why); } main.Add(delegate(Pen p) { p.Byte('X'); p.Var((ulong)item); p.Str(what); p.Str(path); p.Str(why); }); }
        internal void Found(long item) { lock (gate) { if (!misses.ContainsKey(item)) return; Drop(item); } main.Add(delegate(Pen p) { p.Byte('G'); p.Var((ulong)item); }); }
        internal bool Missed(long item) { lock (gate) return misses.ContainsKey(item); }
        internal long[] MissItems() { lock (gate) return misses.Keys.OrderBy(delegate(long x) { return x; }).ToArray(); }
        public int MissCount { get { lock (gate) { int n = 0; foreach (List<MissRow> l in misses.Values) n += l.Count; return n; } } } public int BadFolders { get { lock (gate) return badDirs.Count; } }
        // Everything that is not copied, with the reason. The list can be long, so at most max rows
        public List<MissRow> Problems(int max)
        {
            List<MissRow> o = new List<MissRow>(); lock (gate)
            {
                foreach (string s in badDirs) { if (o.Count >= max) return o; int t = s.LastIndexOf('|'); MissRow m = new MissRow(); m.What = "Not listed"; m.Path = s.Substring(0, t); m.Why = s.Substring(t + 1); o.Add(m); } foreach (List<MissRow> l in misses.Values) foreach (MissRow m in l) { if (o.Count >= max) return o; o.Add(m); }
                foreach (CloneBatch b in All) if (b.L != null && b.Phase == Phase.Rest) lock (b) foreach (CFile f in b.L) if (f.Here && f.Why.Length > 0) { if (o.Count >= max) return o; MissRow m = new MissRow(); m.What = "Not uploaded"; m.Path = Win.Join(b.Folder, f.Rel); m.Why = f.Why; o.Add(m); }
            }
            return o;
        }
        public int SaveProblems(string file) { List<MissRow> l = Problems(int.MaxValue); StringBuilder b = new StringBuilder("What\tFile\tReason\r\n"); foreach (MissRow m in l) b.Append(m.What + "\t" + m.Path + "\t" + m.Why.Replace('\t', ' ') + "\r\n"); Saver.Write(file, b.ToString()); return l.Count; }

        // ---- numbers for the window
        public CloneBatch[] Batches { get { lock (gate) return All.ToArray(); } }
        public long Sum(string what) { long n = 0; foreach (CloneBatch b in Batches) switch (what) { case "Got": n += b.Got; break; case "GotBytes": n += b.GotBytes; break; case "Up": n += b.Up; break; case "UpBytes": n += b.UpBytes; break; case "Left": n += b.Left; break; case "LeftBytes": n += b.LeftBytes; break; } return n; }
        public CloneBatch Open2 { get { foreach (CloneBatch b in Batches) if (b.Phase == Phase.Fetching) return b; return null; } }
        public CloneBatch Waiting { get { CloneBatch held = null; foreach (CloneBatch b in Batches) if (b.Phase == Phase.Ready || b.Phase == Phase.Uploading) { if (b.Waits.Length == 0) return b; if (held == null) held = b; } return held; } }
        public CloneBatch HeldBack { get { foreach (CloneBatch b in Batches) if (b.Waits.Length > 0 && b.Phase != Phase.Done) return b; return null; } }
        public CloneBatch Resting { get { foreach (CloneBatch b in Batches) if (b.Phase == Phase.Rest) return b; return null; } }
        // How large a batch becomes with this share of the disk. When two batches overlap each gets half
        public long BatchSize(long free) { return (long)((free + Sum("LeftBytes")) * (Plan.Share / 100.0) / (Plan.Auto && Plan.To != "none" ? 2 : 1)); }
        public long Expect(long free) { long s = Math.Max(1, BatchSize(free)), left = 0; foreach (Block b in blocks) if (b.First + b.N > Next) left += b.First >= Next ? b.Bytes : b.Bytes * (b.First + b.N - Next) / Math.Max(1, b.N); return Batches.Length + (left + s - 1) / s + (left == 0 && Next < Items ? 1 : 0); }
        // done, more (there is more to do), problems (everything is tried, but something is missing) or new (the last look for new files is left)
        public string Verdict { get { if (!Listed) return "list"; if (Next < Items || Open2 != null) return "more"; foreach (CloneBatch b in Batches) if (Plan.To != "none" && (b.Phase == Phase.Ready || b.Phase == Phase.Uploading)) return "more"; if (Round < 2 || Added > 0) return "new"; if (MissCount > 0 || BadFolders > 0 || Resting != null) return "problems"; return "done"; } }
        public void Dispose() { foreach (CloneBatch b in Batches) { Ledger x = b.Log; b.Log = null; if (x != null) x.Dispose(); } main.Dispose(); }
    }

    // Opens a clone without freezing the window
    public sealed class CloneOpen : Job { readonly string home; public Clone C; public CloneOpen(string home) { this.home = home; Title = "Opening the backup"; } protected override void Run() { C = new Clone(home, null); } }
    // Makes the list of everything the server has, or looks for what is new. Nothing is fetched
    public sealed class CloneList : Job
    {
        readonly Clone c; readonly SourceFolder o; Clone.Writer w; KeyMap known; readonly object gate = new object(); long files, added, links; readonly List<string> bad = new List<string>(); public long Found { get { return Done; } }
        // "" or why this may be another server than before. Accept: the user says that it is the same
        public bool Accept; public string Other() { return c.Other('F', c.From()); }
        public CloneList(Clone c) { this.c = c; o = new SourceFolder(c.Plan.Folder); Title = c.Listed ? "Looking for new files on the server" : "Making a list of the server"; }
        bool Go() { while (Paused && !Stop) Thread.Sleep(40); return !Stop; }
        protected override void Run()
        {
            string other = Other(); if (other.Length > 0 && !Accept) throw new DmException(other + Clone.Ask); string[] from = c.From(); if (other.Length > 0) c.Meet('F', from);
            bool ok = false, first = !c.Listed; using (w = new Clone.Writer(c)) try { if (c.Listed) known = c.Known(); if (c.Plan.Dicom) Server(); else Folders(); if (!Stop) { w.Flush(); ok = true; } } finally { if (!ok) { w.Dispose(); c.Undo(w.Start); } }
            CloneHooks.Hit("list"); if (ok) { c.Meet('F', from); Now = "Measuring the speed"; double g = c.Plan.Dicom || !first ? c.Guess : Measure(); if (links > 0) Log.Enqueue("warn|" + links + " links to other folders are not followed"); c.SaveList(c.Round + 1, added, g, bad); if (bad.Count > 0) Log.Enqueue("error|" + bad.Count + " places could not be listed. What is there is not copied"); Log.Enqueue("info|" + (c.Round == 1 ? "The list has " + c.Items.ToString("N0", CultureInfo.InvariantCulture) + (c.Plan.Dicom ? " studies" : " files") : added.ToString("N0", CultureInfo.InvariantCulture) + " new since the last list")); }
        }
        void Server()
        {
            using (Fetcher f = new Fetcher(c.Plan.Server, delegate() { return Stop; }))
            {
                Pen p = w.Begin(); long n = 0, b = 0, im = 0; try
                {
                    Action<PacsStudy> put = null; List<KeyValuePair<PacsStudy, long>> look = new List<KeyValuePair<PacsStudy, long>>();
                    put = delegate(PacsStudy s) { int k = s.Images > 0 ? s.Images : 100; p.Byte(3); p.Str(s.Uid); p.Str(s.Date); p.Str(s.Modality); p.Var((ulong)s.Images); n++; im += k; b += (long)(k * CloneJob.Typical(s.Modality)); added++; Done++; Interlocked.Add(ref Bytes, (long)(k * CloneJob.Typical(s.Modality))); if (p.N > 1 << 18) { w.Put(p, n, b, im); p = w.Begin(); n = b = im = 0; } };
                    f.Studies(delegate(PacsStudy s) { Go(); long nr; if (known != null && known.Get(Clone.KeyOf("", s.Uid, s.Images, 0), out nr)) { Done++; if (s.Images == 0) look.Add(new KeyValuePair<PacsStudy, long>(s, nr)); return; } put(s); }, delegate(string s) { Now = s; });
                    // The server does not say how many images these have, so a new image is only seen in the list of images
                    if (look.Count > 0 && !Stop)
                    {
                        Now = "new images in studies that are fetched"; c.LoadSops(); int next = -1; ServerAway away = null; All(Math.Min(8, look.Count), delegate(int i)
                        {
                            int q; while (Go() && away == null && (q = Interlocked.Increment(ref next)) < look.Count) try
                                {
                                    PacsStudy s = look[q].Key; if (c.Missed(look[q].Value)) continue; bool whole, fresh = false; List<Picture> l = f.Pictures(s, out whole); lock (c.Sops) foreach (Picture x in l) if (!c.Sops.Has(Fetcher.KeyOf(x.Sop))) { fresh = true; break; }
                                    if (fresh) lock (gate) put(s); else if (!whole) lock (bad) bad.Add("Study " + s.Uid + "|The server does not list all images, so it is not known whether new ones have come");
                                }
                                catch (ServerAway e) { away = e; }
                        }); if (away != null) throw away;
                    }
                }
                catch (ServerAway e) { throw new DmException("The server does not answer. " + e.Message + ". Try again when it can be reached"); } w.Put(p, n, b, im); foreach (string s in f.Cut) bad.Add(s + "|The server limits its answers"); foreach (string s in f.Odd) bad.Add(s + "|The study has no valid ID"); string t; while (f.Log.TryDequeue(out t)) Log.Enqueue(t);
            }
        }
        // Folders are listed by several threads. A folder with millions of files is written to the list while it is read, so memory stays flat
        void Folders()
        {
            if (!o.There) throw new DmException("The folder cannot be reached: " + c.Plan.Folder); ConcurrentStack<string> dirs = new ConcurrentStack<string>(); dirs.Push(""); int open = 1;
            All(Math.Min(8, Speed.Max), delegate(int i)
            {
                Pen p = w.Begin(); long n = 0, b = 0; string dir; Action flush = delegate() { w.Put(p, n, b, n); p = w.Begin(); n = b = 0; };
                while (Go())
                {
                    if (!dirs.TryPop(out dir)) { if (Volatile.Read(ref open) == 0) break; Thread.Sleep(5); continue; } string d = dir; Now = d;
                    for (int tries = 0; ; tries++)
                    {
                        int mine = 0; bool head = false; List<string> sub = new List<string>(), far = new List<string>(); KeyMap k = known; int e = o.List(d, delegate(byte[] u, int at, int chars, uint attr, uint tag, long size, long time)
                        {
                            if ((attr & 16) != 0) { string s = Win.Str(u, at, chars); (((attr & 0x400) != 0 && (tag == 0xA000000C || tag == 0xA0000003)) ? far : sub).Add(d.Length == 0 ? s : d + "\\" + s); return !Stop; }
                            string name = Win.Str(u, at, chars); Interlocked.Increment(ref Done); Interlocked.Add(ref Bytes, size); if (k != null) { Key x = Clone.KeyOf(d, name, size, time); lock (k) { if (k.Has(x)) return !Stop; k.Set(x, 0); } }
                            if (!head) { p.Byte(1); p.Str(d); head = true; } p.Byte(2); p.Str(name); p.Var((ulong)size); p.Long((ulong)time); n++; b += size; mine++; Interlocked.Increment(ref added); if (p.N > 1 << 18) { flush(); head = false; } return !Stop && Go();
                        });
                        if (e == 0) { foreach (string s in sub) { Interlocked.Increment(ref open); dirs.Push(s); } Links(far); break; } if (Stop) break;
                        if (!o.There) { Wait = "The server cannot be reached. Continues when it is back."; while (!Stop && !o.There) Thread.Sleep(300); Wait = ""; tries = 0; } else if (tries >= 2 || e == 5) { lock (bad) bad.Add((d.Length == 0 ? c.Plan.Folder : d) + "|" + Win.Text(e)); Failed++; Links(far); foreach (string s in sub) { Interlocked.Increment(ref open); dirs.Push(s); } break; } else Thread.Sleep(300);
                        if (mine > 0) lock (gate) { flush(); if (known == null) { w.Flush(); known = c.Known(); } }   // the names that are in the list already are not put there twice
                    }
                    Interlocked.Decrement(ref open);
                }
                flush();
            });
        }
        // Links are not followed, because they can lead anywhere and in circles. What is behind them is not copied, and that is said
        void Links(List<string> l) { foreach (string s in l) { Interlocked.Increment(ref links); if (!o.Own(s)) lock (bad) bad.Add(s + "|This is a link to another place. What is there is not copied"); } }
        // Reads some files from all over the list for a few seconds, without saving anything
        double Measure()
        {
            if (c.Items == 0) return 0; long n = 0; int next = -1, take = (int)Math.Min(400, c.Items); System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); long bytes = 0; List<CloneItem> l = new List<CloneItem>(); for (int i = 0; i < take && sw.ElapsedMilliseconds < 1000 && !Stop; i += 20) { long from = c.Items / take * i; foreach (CloneItem x in c.Read(from, Math.Min(c.Items, from + 20))) l.Add(x); } sw.Restart();
            All(Math.Min(8, Speed.Max), delegate(int i) { byte[] b = new byte[1 << 20]; int k; while (!Stop && sw.ElapsedMilliseconds < 3000 && (k = Interlocked.Increment(ref next)) < l.Count) { int e; using (SafeFileHandle h = o.Open(l[k].Rel, out e)) { if (h.IsInvalid) continue; try { int g; while (sw.ElapsedMilliseconds < 5000 && (g = Win.Read(h, b, 0, b.Length)) > 0) Interlocked.Add(ref bytes, g); } catch (DmException) { } } Interlocked.Increment(ref n); } });
            double s = Math.Max(0.001, sw.Elapsed.TotalSeconds); return n == 0 ? 0 : Math.Max(c.Items * s / n * 0.5 + (bytes > 0 ? c.Bytes * s / bytes * 0.5 : 0), 1);
        }
    }

    // Fetches, uploads and cleans. By itself: until everything is done, with two batches at the same time. Otherwise: what the user has asked for, and then it stops
    public sealed class CloneJob : Job
    {
        readonly Clone c; readonly ClonePlan plan; readonly SourceFolder origin; Ground ground; readonly string space; string floorOf; long floor;
        // Fetch: the next batch. Again: files that could not be fetched before. Release: a batch whose files the user wants to remove without an upload
        public bool Fetch, Again; public int Release; public Target Pacs; public Dictionary<string, string> Ae = new Dictionary<string, string>(), Clinic = new Dictionary<string, string>(), Aes = new Dictionary<string, string>(); public string DefaultAe = "", Homes = "", StateName = ""; public State Shared; public string SharedRoot = ""; public SqlFollow Sql; public FetchPace Pace = new FetchPace();   // Shared: the status that the window has open, for the folder SharedRoot
        public volatile string FetchSay = "", UpSay = "", FetchWait = "", UpWait = ""; public long InFiles, InBytes, OutFiles, OutBytes; public readonly Meter In = new Meter(), Out = new Meter(); public CloneBatch FetchAt, UpAt; volatile bool fetching; public long TotalBytes; public int Part;   // Part: a new number when the job begins to count something else
        public CloneJob(Clone c) { this.c = c; plan = c.Plan; origin = new SourceFolder(plan.Folder); space = plan.Space; Title = "Backing up"; }
        bool Off() { return Stop; }
        bool Go() { while (Paused && !Stop) Thread.Sleep(40); return !Stop; }
        // Waits with a reason until ok says yes. False = stopped
        bool Until(bool fetch, string why, Func<bool> ok) { bool said = false; try { while (!ok()) { if (Stop) return false; if (fetch) FetchWait = why; else UpWait = why; if (!said) Log.Enqueue("warn|" + why); said = true; for (int i = 0; i < 10 && !Stop; i++) Thread.Sleep(50); } return Go(); } finally { if (said) { if (fetch) FetchWait = ""; else UpWait = ""; } } }
        static readonly string Closed = "Outside the hours that are set under Speed. Continues by itself.";
        bool Hours(bool fetch) { return !Pace.Shut || Until(fetch, Closed, delegate() { return !Pace.Shut; }); }
        // Bytes in one image, before anything has been measured
        internal static double Typical(string m) { switch ((m ?? "").Split('\\')[0]) { case "CT": case "PT": return 0.53e6; case "MR": return 0.35e6; case "CR": case "DX": case "RG": case "DR": return 12e6; case "MG": return 30e6; case "US": return 1e6; case "XA": case "RF": return 8e6; case "SR": case "PR": case "KO": return 2e4; default: return 2e6; } }

        // ---- the disk
        readonly object room = new object(); long used, free, cap; int freeAt; bool freeKnown;
        long FreeNow() { return CloneHooks.Free >= 0 ? CloneHooks.Free - used : Win.Free(space); }
        long Total2() { if (CloneHooks.Total >= 0) return CloneHooks.Total; try { string r = Win.Real(space); return r.Length > 1 && r[1] == ':' ? new DriveInfo(r.Substring(0, 1)).TotalSize : 0; } catch (Exception) { return 0; } }
        void Refresh() { if (freeKnown && Math.Abs(Environment.TickCount - freeAt) < 500) return; free = FreeNow(); if (free < 0) free = 0; freeAt = Environment.TickCount; freeKnown = true; }
        long Allowed { get { return Math.Max(cap, (long)((Math.Max(0, free) + used) * (plan.Share / 100.0))); } }
        // 0 = taken, 1 = the share of the disk is used, 2 = the disk is almost full
        int Try(long n) { lock (room) { Refresh(); if (free - n < floor) return 2; if (used > 0 && used + n > Allowed) return 1; used += n; free -= n; return 0; } }
        void Give(long n) { lock (room) { used -= n; free += n; } }
        const string Full = "The disk is almost full. Fetching is paused and continues when there is room.", Shared2 = "Waits for room: earlier batches are still on this computer.";
        bool Take(long n, Action before) { int r = Try(n); if (r == 0) return true; if (before != null) before(); while (r != 0) { int was = r; if (!Until(true, r == 2 ? Full : Shared2, delegate() { r = Try(n); return r != was; })) { if (r == 0) Give(n); return false; } } return true; }

        // "" or why the server or the new place may be another one than before. Accept: the user says that they are the same
        public bool Accept; string[] To()
        {
            if (plan.To == "folder") return new string[] { "folder", plan.ToFolder.TrimEnd('\\') }; List<string> l = new List<string>(); l.Add("pacs"); l.Add(DefaultAe); l.Add(string.Join(" ", Pacs.Nodes.Select(delegate(Node n) { return (n.Host + ":" + n.Port.ToString(CultureInfo.InvariantCulture)).ToLowerInvariant(); }).Distinct().ToArray())); foreach (KeyValuePair<string, string> a in Ae.OrderBy(delegate(KeyValuePair<string, string> a) { return a.Key; }, StringComparer.Ordinal)) if (a.Value.Length > 0) { l.Add(a.Key); l.Add(a.Value); } return l.ToArray();
        }
        bool Aims { get { return Release == 0 && (plan.To == "folder" || plan.To == "pacs" && Pacs != null); } }
        public string Other() { string s = Release == 0 && (Fetch || Again) ? c.Other('F', c.From()) : ""; return s.Length == 0 && Aims ? c.Other('T', To()) : s; }
        protected override void Run()
        {
            if (!c.Listed) throw new DmException("Make a list of the server first"); string other = Other(); if (other.Length > 0) { if (!Accept) throw new DmException(other + Clone.Ask); if (Fetch || Again) c.Meet('F', c.From()); if (Aims) c.Meet('T', To()); } if (space.Length < 3) throw new DmException("Choose where the batches are put"); if (!plan.Dicom && Homes.Length > 0 && Files.In(Homes, plan.Folder)) throw new DmException("The server that is backed up is only read, but the status would be saved in it: " + Homes); ground = new Ground(plan.Dicom ? "" : plan.Folder); ground.Add(space); if (plan.To == "folder") { if (plan.ToFolder.Length < 3) throw new DmException("Choose where the files are uploaded"); if (Files.In(plan.ToFolder, space) || Files.In(space, plan.ToFolder)) throw new DmException("The batches and the new place cannot be in each other"); ground.Add(plan.ToFolder); }
            Win.ForgetFolders(); ground.Folder(space); if (plan.To == "folder" && !Win.Exists(plan.ToFolder)) Win.MakeDir(plan.ToFolder); used = c.Sum("LeftBytes"); floor = Math.Max(TestHooks.DiskFloor, Total2() / 20); if (plan.Dicom || plan.To == "pacs") { Now = "Reading what has been copied"; c.LoadSops(); Now = ""; }
            using (new Timer(Tick, null, 300, 300))
            {
                try
                {
                    if (Release > 0) { CloneBatch b = c.Batches.First(delegate(CloneBatch x) { return x.Nr == Release; }); Drop(b); return; }
                    if (plan.Auto && plan.To != "none" && !Again) { Exception bad = null; Thread t = new Thread(delegate() { try { UpLane(); } catch (Exception e) { bad = e; Stop = true; } }); t.IsBackground = true; fetching = true; t.Start(); try { FetchLane(); } finally { fetching = false; t.Join(); } if (bad != null) throw bad is DmException ? bad : new DmException(bad.GetType().Name + ": " + bad.Message + " " + bad.StackTrace); Tell(); return; }
                    foreach (CloneBatch b in c.Batches) if (b.Approved && b.Phase != Phase.Done && b.Phase != Phase.Fetching && Go()) Upload(b); if (Fetch || Again) FetchLane(); Tell();
                }
                finally { Until2(); Tick(null); Interlocked.Exchange(ref ticking, 1); }
            }
        }
        // Everything that has happened is on the disk before the job is done
        void Until2() { foreach (CloneBatch b in c.Batches) if (b.Phase != Phase.Done) c.Save(b); for (int i = 0; i < 100; i++) { bool ok = c.Beat(); foreach (CloneBatch b in c.Batches) if (b.Log != null) ok &= c.Sure(b); if (ok && c.Sure(null)) return; Thread.Sleep(100); } Log.Enqueue("error|" + c.Problem); }
        int ticking; int beat;
        void Tick(object o)
        {
            if (Interlocked.Exchange(ref ticking, 1) == 1) return; try
            {
                if (++beat % 3 == 0 && !c.Beat()) { if (Wait.Length == 0) Wait = c.Problem; } else { string w = FetchWait.Length > 0 && UpWait.Length > 0 || FetchWait.Length > 0 && UpAt == null ? FetchWait : (UpWait.Length > 0 && FetchAt == null ? UpWait : ""); if (Pace.Why.Length > 0 && w.Length == 0) w = Pace.Why; if (Wait != w) Wait = w; }
                CloneBatch f = FetchAt, u = UpAt; In.Add(Paused || FetchWait.Length > 0 || f == null, Interlocked.Read(ref InFiles), Interlocked.Read(ref InBytes)); Out.Add(Paused || UpWait.Length > 0 || u == null, Interlocked.Read(ref OutFiles), Interlocked.Read(ref OutBytes));
                if (f != null) { Title = "Fetching batch " + f.Nr; Total = Math.Max(f.Files, f.Got); TotalBytes = Math.Max(f.Bytes, f.GotBytes); Done = f.Got; Bytes = f.GotBytes; Now = u != null ? "Uploading batch " + u.Nr + ": " + u.Up.ToString("N0", CultureInfo.InvariantCulture) + " of " + u.Got.ToString("N0", CultureInfo.InvariantCulture) + (UpWait.Length > 0 ? ". " + UpWait : "") : FetchSay; Part = f.Nr * 2; }
                else if (u != null) { Title = "Uploading batch " + u.Nr; Total = u.Got; TotalBytes = u.GotBytes; Done = u.Up; Bytes = u.UpBytes; Now = UpSay; Part = u.Nr * 2 + 1; }
            }
            finally { Interlocked.Exchange(ref ticking, 0); }
        }

        // ---- fetching
        void FetchLane()
        {
            fetching = true; while (Go())
            {
                CloneBatch b = c.Open2; if (b == null) { if (Again) { if (!OpenAgain()) return; } else if (!OpenNext()) { if (!plan.Auto || !LastRound()) return; continue; } b = c.Open2; if (b == null) return; } else Resume(b);
                FetchAt = b; CloneHooks.Hit("open"); long bad = c.MissCount; ground.Folder(Win.Join(space, b.Folder)); try { if (plan.Dicom) FromServer(b); else FromFolder(b); } finally { FetchAt = null; FetchSay = ""; }
                if (Stop) return; c.Count(b); b.Failed = Math.Max(0, c.MissCount - bad); if (b.Got == 0) { b.Phase = Phase.Done; ground.RemoveEmpty(Win.Join(space, b.Folder)); } else { b.Phase = Phase.Ready; if (plan.Auto && plan.To != "none") b.Approved = true; } if (plan.Dicom && b.Some == null && c.Next == b.Last) c.EndAt(b, b.Last, b.Got + b.Failed, b.GotBytes); c.Save(b); c.Sure(b); if (b.Phase == Phase.Done) c.Close(b); CloneHooks.Hit("phase"); Log.Enqueue("info|Batch " + b.Nr + ": " + b.Got.ToString("N0", CultureInfo.InvariantCulture) + " files are fetched and checked"); if (!plan.Auto || Again) return;
            }
        }
        bool LastRound()
        {
            if (c.Round >= 2 && c.Added == 0 || Stop) return false; int was = c.Round; FetchSay = "Looking for new files on the server"; CloneList l = new CloneList(c); l.Start(); string t; while (true) { bool on = l.Running; l.Paused = Paused; if (Stop) l.Stop = true; while (l.Log.TryDequeue(out t)) Log.Enqueue(t); if (!on) break; Thread.Sleep(50); } FetchSay = ""; if (l.Error.Length > 0) throw new DmException(l.Error); return c.Round > was && c.Added > 0;
        }
        void Plan2() { lock (room) { freeKnown = false; Refresh(); cap = (long)((Math.Max(0, free) + used) * (plan.Share / 100.0)); } }
        bool OpenNext()
        {
            if (c.Next >= c.Items) return false; Plan2(); bool two = plan.Auto && plan.To != "none"; Func<long> size = delegate() { lock (room) { Refresh(); return two ? Math.Min(cap / 2, free - floor + used) : Math.Min(cap - used, free - floor); } }; long want = size(); if (want <= 0) { if (!Until(true, two || used == 0 ? Full : Shared2, delegate() { Plan2(); want = size(); return want > 0; })) return false; } long n = 0, bytes = 0, last = c.Next, files = 0; double learn = Learned();
            foreach (CloneItem x in c.Read(c.Next, c.Items)) { long s = x.Study == null ? x.Size : Est(x.Study, learn); if (n > 0 && bytes + s > want) break; n++; bytes += s; files += x.Study == null ? 1 : Math.Max(1, x.Study.Images); last = x.Nr + 1; if (files >= 300000) break; }
            if (!two && bytes > free - floor) { long need = bytes; if (!Until(true, "There is not enough room for the next batch on the disk. Continues when there is room.", delegate() { lock (room) { freeKnown = false; Refresh(); return free - floor >= need; } })) return false; } c.New(c.Next, last, null, files, bytes); return true;
        }
        bool OpenAgain() { long[] l = c.MissItems(); if (l.Length == 0) return false; if (l.Length > 300000) Array.Resize(ref l, 300000); Plan2(); long bytes = 0; CloneBatch t = new CloneBatch(); t.Some = l; List<long> take = new List<long>(); double learn = Learned(); foreach (CloneItem x in c.Read(t)) { long s = x.Study == null ? x.Size : Est(x.Study, learn); if (take.Count > 0 && bytes + s > cap - used) break; bytes += s; take.Add(x.Nr); } c.New(0, 0, take.ToArray(), take.Count, bytes); return true; }
        // How much larger or smaller the images have been than expected
        double Learned() { double real = 0, guess = 0; foreach (CloneBatch b in c.Batches) if (b.Phase != Phase.Fetching && b.Some == null && b.GotBytes > 0) { real += b.GotBytes; foreach (CloneItem x in c.Read(b.First, Math.Min(b.Last, b.First + 5000))) if (x.Study != null) guess += Est(x.Study, 1); if (b.Last - b.First > 5000) guess *= (b.Last - b.First) / 5000.0; } return real > 0 && guess > 0 ? Math.Max(0.01, Math.Min(100, real / guess)) : 1; }
        static long Est(PacsStudy s, double learn) { return (long)(Math.Max(1, s.Images > 0 ? s.Images : 100) * Typical(s.Modality) * learn); }
        // After a stop: files that are in the status but not on the disk are fetched again
        void Resume(CloneBatch b)
        {
            Plan2(); FetchSay = "Checking what is here already"; string root = Win.Join(space, b.Folder); foreach (CFile f in b.L.ToArray()) { if (!f.Here) continue; Info i; int e = Fs.Stat(Win.Join(root, f.Rel), out i); if (e != 0 || i.Size != f.Size) { if (e != 0 && e != 2 && e != 3) throw new DmException(Win.Text(e) + ": " + Win.Join(root, f.Rel)); Forget(b, f); lock (b) { b.Taken.Remove(f.Rel); b.Ready.Remove(f.Item); } } } FetchSay = "";
            // A half file from before
            Sweep(Win.Join(root, ".in"));
        }
        // Only the half files of this backup, in its own folder for them
        void Sweep(string dir) { if (!Win.Exists(dir)) return; List<string> l = new List<string>(); Win.List(dir, delegate(FindData d) { if (d.Name.EndsWith(".dmtmp", StringComparison.Ordinal)) l.Add(Win.Join(dir, d.Name)); }); foreach (string p in l) for (int i = 0; i < 20; i++) { int e = ground.Remove(p); if (e != 32 && e != 5) break; Thread.Sleep(100); } Win.ForgetFolders(); if (!ground.RemoveEmpty(dir)) Win.ForgetFolders(); }
        string half = "";

        sealed class Pend { public CloneItem I; public CFile F; public NewFile N; public string To, Path; public Key Sum; public bool Named; }
        void FromFolder(CloneBatch b)
        {
            HashSet<long> have = new HashSet<long>(); foreach (CFile f in b.L) if (!f.Is(CFile.Lost)) have.Add(f.Item); foreach (long x in b.Ready) have.Add(x); IEnumerator<CloneItem> it = c.Read(b).GetEnumerator(); int nr = c.Top(b) - 1; string root = Win.Join(space, b.Folder); done = false; ground.Folder(Win.Join(root, ".in"));
            using (Tuner tune = Speed.Tune(delegate() { return Interlocked.Read(ref InBytes) + Interlocked.Read(ref InFiles) * 20000.0; })) All(Speed.Max, delegate(int i)
            {
                using (Tray w = new Tray())
                {
                    Summer sum = new Summer(); List<Pend> g = new List<Pend>(); long held = 0; int since = 0; Action flush = delegate() { if (g.Count > 0) Settle(b, root, g, ref nr, w); g.Clear(); held = 0; }; try
                    {
                        while (Go() && Hours(true))
                        {
                            if (i >= tune.Target) { flush(); if (done) break; Thread.Sleep(30); continue; } CloneItem x = null; lock (it) { while (!done) { if (!it.MoveNext()) { done = true; break; } if (!have.Contains(it.Current.Nr)) { x = it.Current; break; } } } if (x == null) break;
                            Pend p = One(b, root, x, w, sum, flush); if (p != null) { if (g.Count == 0) since = Environment.TickCount; g.Add(p); held += p.F.Size; } if (g.Count >= 64 || held > 32 << 20 || g.Count > 0 && Environment.TickCount - since > 1500) flush(); if (!Pace.Take(x.Size, Off)) break;
                        }
                        flush();
                    }
                    finally { foreach (Pend p in g) { p.N.Dispose(); if (!p.Named) Give(p.F.Size); } }
                }
            }); it.Dispose(); if (!Stop) Sweep(Win.Join(root, ".in"));
        }
        volatile bool done;
        static bool Changing(Info a, Info b) { return a.Size != b.Size || a.WtLow != b.WtLow || a.WtHigh != b.WtHigh; }
        void Missed(CloneBatch b, CloneItem x, string why) { Interlocked.Increment(ref Failed); if (Failed <= 1000) Log.Enqueue("error|" + x.Rel + ": " + why); c.Miss(x.Nr, "Not fetched", x.Rel, why); }
        static bool NoRoom(DmException e) { return e.Code == 112 || e.Code == 39 || e.Message.StartsWith(Win.Text(112), StringComparison.Ordinal); }
        // Copies one file under a temporary name. null = it could not be read, and that is noted
        Pend One(CloneBatch b, string root, CloneItem x, Tray w, Summer sum, Action before)
        {
            for (int tries = 0; ; tries++)
            {
                if (!Go()) return null; int e; string why; using (SafeFileHandle h = origin.Open(x.Rel, out e))
                {
                    if (h.IsInvalid) { if (e != 5 && !origin.There) { before(); if (!Until(true, "The server cannot be reached. Continues when it is back.", delegate() { return origin.There; })) return null; tries = -1; continue; } why = e == 2 || e == 3 ? "It is no longer on the server" : Win.Text(e); if (e == 2 || e == 3 || e == 5 || tries >= 3) { Missed(b, x, why); return null; } Thread.Sleep(200 << tries); continue; }
                    Info was, now; if (!Fs.Get(h, out was)) { if (tries >= 3) { Missed(b, x, "The file cannot be read"); return null; } continue; } if (!Take(was.Size, before)) return null; bool keep = false; NewFile n = null; Pend p = new Pend(); p.I = x; p.F = new CFile(); p.F.Item = x.Nr; p.F.Size = was.Size; p.F.Time = was.Written; p.F.Rel = x.Rel;
                    try
                    {
                        n = ground.New(Win.Join(Win.Join(root, ".in"), Guid.NewGuid().ToString("N") + ".dmtmp"), was.Size); sum.Clear(); CloneHooks.Hit("fetch");
                        while (true) { int got; try { got = Win.Read(h, w.Buf, 0, w.Buf.Length); } catch (DmException ex) { throw new IOException(ex.Message, ex); } if (got > 0) { sum.Add(w.Buf, got); n.Write(w.Buf, got); } if (got < w.Buf.Length || Stop) break; } if (Stop) return null;
                        if (n.Size != was.Size || !Fs.Get(h, out now) || Changing(was, now)) { if (tries >= 3) { Missed(b, x, "The file was changed on the server while it was read"); return null; } Thread.Sleep(200 << tries); continue; }
                        p.Sum = p.F.Sum = sum.End(); n.Basic(was, true); Win.Seek(n.H, 0); Kind k = w.H.Load(n.H); p.F.Kind = k; if (k == Kind.Ok) { p.F.Sop = w.H.Str(0x00080018); if (!plan.Same) p.F.Rel = Sorted(w.H, x.Rel); } else if (!plan.Same) p.F.Rel = "Other files\\" + x.Rel; p.N = n; keep = true; return p;
                    }
                    catch (IOException ex) { why = ex.Message; if (!origin.There) { if (n != null) { n.Dispose(); n = null; Give(was.Size); keep = true; } before(); if (!Until(true, "The server cannot be reached. Continues when it is back.", delegate() { return origin.There; })) return null; tries = -1; continue; } if (tries >= 3) { Missed(b, x, why); return null; } Thread.Sleep(200 << tries); }
                    catch (DmException ex) { if (NoRoom(ex)) { if (n != null) { n.Dispose(); n = null; } Give(was.Size); keep = true; before(); lock (room) freeKnown = false; if (!Until(true, Full, delegate() { lock (room) { Refresh(); return free > floor + was.Size; } })) return null; tries--; continue; } if (!Win.Exists(space)) { if (n != null) { n.Dispose(); n = null; } Give(was.Size); keep = true; if (!Until(true, "The disk for the batches cannot be reached. Continues when it is back.", delegate() { return Win.Exists(space); })) return null; Win.ForgetFolders(); tries = -1; continue; } if (tries >= 3) { Missed(b, x, ex.Message); return null; } Thread.Sleep(200 << tries); }
                    finally { if (!keep) { if (n != null) n.Dispose(); Give(was.Size); } }
                }
            }
        }
        string Sorted(Head h, string rel) { string n = rel.Substring(rel.LastIndexOf('\\') + 1); string d = FolderOf(h, rel); return d.Length == 0 ? n : d + "\\" + n; }
        // Names that are split under Clinics, in this archive or another one. The link that the whole name had before is not used: it would put images in the wrong clinic
        HashSet<string> split; Splits parts; Dictionary<string, string> whole; readonly Dictionary<string, Func<Head, string>> folders = new Dictionary<string, Func<Head, string>>(StringComparer.Ordinal); readonly HashSet<string> told = new HashSet<string>(StringComparer.Ordinal);
        void Know()
        {
            lock (folders)
            {
                if (split != null) return; HashSet<string> s = Splits.Everywhere(Homes.Length == 0 ? Win.Join(c.Home, "state") : Homes); s.UnionWith(Apart); if (!plan.Dicom) parts = Splits.Load(HomeOf(plan.Folder)); whole = new Dictionary<string, string>(StringComparer.Ordinal); foreach (KeyValuePair<string, string> k in Clinic) if (!s.Contains(k.Key)) whole[k.Key] = k.Value; if (!OneAe) Apart.UnionWith(s); split = s;
            }
        }
        // rel: where the file is on the server, null when it comes from a PACS
        string FolderOf(Head h, string rel)
        {
            Know(); string name = (h.Str(0x00080080) ?? "").Trim(), to = ""; if (split.Count > 0 && split.Contains(name.Replace(Splits.Sep, ' '))) { string k = name.Replace(Splits.Sep, ' '); if (rel != null) to = parts.ClinicOf(h, k, rel) ?? ""; if (to.Length == 0 && ((plan.Levels ?? "").Contains("Clinic") || (plan.Levels ?? "").Contains("AE title"))) lock (told) if (told.Add(k)) Log.Enqueue("warn|The clinic name " + (k.Length == 0 ? "(empty)" : k) + " is split under Clinics, and it is not known which clinic all its images belong to. They get the folder of the name in the file, not of a clinic"); }
            Func<Head, string> f; lock (folders) if (!folders.TryGetValue(to.Length == 0 ? "" : name + "\n" + to, out f)) { Dictionary<string, string> d = whole; if (to.Length > 0) { d = new Dictionary<string, string>(whole, StringComparer.Ordinal); d[name] = to; } folders[to.Length == 0 ? "" : name + "\n" + to] = f = SortJob.Folders2(plan.Levels, d, Aes, DefaultAe); } return f(h);
        }
        // Many files at once: first all of them are on the disk itself, then they get their names, then it is written down
        void Settle(CloneBatch b, string root, List<Pend> g, ref int nr, Tray w)
        {
            bool[] ok = Fs.FlushAll(g.Select(delegate(Pend p) { return new KeyValuePair<Rec, NewFile>(null, p.N); }).ToList());
            for (int i = 0; i < g.Count; i++)
            {
                Pend p = g[i]; try
                {
                    if (!ok[i]) throw new DmException("The file could not be saved on the disk"); string rel = p.F.Rel; for (int k = 1; ; k++) { string r = Fs.NumberedPath(rel, k); lock (b) if (!b.Taken.Add(r)) continue; string to = Win.Join(root, r); ground.Folder(Win.Parent(to)); if (p.N.TryName(to, false) || !Ground.Linked(to) && SumOf(to, w).Equals(p.Sum) && new FileInfo2(to).Size == p.F.Size) { p.F.Rel = r; break; } }   // the same file from before a stop
                    p.Named = true; p.F.N = Interlocked.Increment(ref nr); Clone.Fetched(b, p.F); c.Found(p.I.Nr); Interlocked.Increment(ref InFiles); Interlocked.Add(ref InBytes, p.F.Size); if (p.F.Kind == Kind.CutOff || p.F.Kind == Kind.Damaged) Log.Enqueue("warn|This file is damaged on the server. It is copied as it is: " + p.I.Rel);
                }
                catch (DmException e) { p.Named = true; Give(p.F.Size); Missed(b, p.I, e.Message); }
                finally { p.N.Dispose(); }
            }
            CloneHooks.Hit("fetched");
        }
        struct FileInfo2 { public readonly long Size; public FileInfo2(string p) { Info i; Size = Fs.Stat(p, out i) == 0 ? i.Size : -1; } }
        [DllImport("kernel32", SetLastError = true)] static extern bool ReadFile(SafeFileHandle h, IntPtr b, int n, out int got, IntPtr o);
        // The checksum of what is on the disk itself, not of what Windows remembers
        internal static Key SumOf(string p, Tray w)
        {
            int e; SafeFileHandle h = Fs.Open(p, 0x80000000, 7, 3, 0x28000000, out e); if (h.IsInvalid) { h.Dispose(); h = Win.OpenRead(p, out e); } Summer s = new Summer(); using (h) { if (h.IsInvalid) throw new DmException(Win.Text(e), e); IntPtr m = w.Aligned(); while (true) { int got; if (!ReadFile(h, m, Tray.Block, out got, IntPtr.Zero)) { e = Marshal.GetLastWin32Error(); if (e == 38) break; throw new DmException(Win.Text(e), e); } if (got == 0) break; s.Add(m, got); if (got < Tray.Block) break; } } return s.End();
        }

        // Several studies at the same time. A study is never split between two batches
        void FromServer(CloneBatch b)
        {
            string root = Win.Join(space, b.Folder); int nr = c.Top(b) - 1; Dictionary<string, long> item = new Dictionary<string, long>(StringComparer.Ordinal); Adopt(b, root, ref nr); int top = nr;
            using (Fetcher f = new Fetcher(plan.Server, Off))
            {
                f.Pace = Pace; Know(); f.Place = delegate(Head h) { string d = FolderOf(h, null); return (d.Length == 0 ? "" : d + "\\") + SortJob.Safe(h.Str(0x00080018)) + ".dcm"; };
                f.Known = delegate(string sop) { long v; lock (c.Sops) return c.Sops.Get(Fetcher.KeyOf(sop), out v); }; f.Room = delegate(long n) { int r = 1; while (true) { lock (room) { Refresh(); r = free - n < floor ? 2 : 0; } if (r == 0) return Go(); if (!Until(true, Full, delegate() { lock (room) { Refresh(); return free - n >= floor; } })) return false; } };
                f.Saved = delegate(Order o, Got g) { CFile x = new CFile(); x.N = Interlocked.Increment(ref top); lock (item) x.Item = item[g.Study]; x.Size = g.Size; x.Time = g.Time; x.Sum = g.Sum; x.Sop = g.Sop; x.Rel = g.Path; lock (room) { used += g.Size; free -= g.Size; } Clone.Fetched(b, x); lock (c.Sops) c.Sops.Set(Fetcher.KeyOf(g.Sop), (long)g.Sum.A); Interlocked.Increment(ref InFiles); Interlocked.Add(ref InBytes, g.Size); CloneHooks.Hit("fetched"); };
                f.Folder = ground.Folder; f.Begin(root); if (!plan.Server.Get) Log.Enqueue("info|Listens on port " + plan.Server.Listen + " while images are fetched"); IEnumerator<CloneItem> it = c.Read(b).GetEnumerator(); bool end = false; double learn = Learned(); long begun = 0, planned = 0, imgs = 0; bool cut = false;
                try
                {
                    All(Math.Max(1, Math.Min(16, plan.Server.Connections)), delegate(int i)
                    {
                        while (Go() && Hours(true))
                        {
                            CloneItem x = null; lock (it) while (!end)
                                {
                                    if (!it.MoveNext()) { end = true; break; } CloneItem y = it.Current; bool ready; lock (b) ready = b.Ready.Contains(y.Nr); imgs += Math.Max(1, y.Study.Images); if (ready) { begun++; continue; } long s = Est(y.Study, learn); bool over; lock (room) { Refresh(); over = used + s > Allowed || free - s < floor; }
                                    // The images were larger than expected: the batch ends here, between two studies
                                    if (over && begun > 0 && b.Some == null && c.Next == b.Last) { end = cut = true; c.EndAt(b, y.Nr, imgs - Math.Max(1, y.Study.Images), planned); break; } begun++; planned += s; x = y; break;
                                }
                            if (x == null) break; lock (item) item[x.Study.Uid] = x.Nr; Order o = null;
                            while (o == null) { CloneHooks.Hit("fetch"); try { o = f.Fetch(x.Study); } catch (ServerAway e) { string why = "The server does not answer: " + e.Message.TrimEnd('.') + ". Tries again."; int n = 0; if (!Until(true, why, delegate() { return ++n > 6; })) break; } string t; while (f.Log.TryDequeue(out t)) Log.Enqueue(t); }
                            if (o == null || Stop) break; if (f.Setup.Length > 0 && o.Came == 0) throw new DmException(f.Setup); c.Found(x.Nr); foreach (KeyValuePair<string, string> m in o.Missing) { Interlocked.Increment(ref Failed); c.Miss(x.Nr, "Not fetched", "Image " + m.Key + " in study " + x.Study.Uid, m.Value); } if (o.Error.Length > 0) { Interlocked.Increment(ref Failed); c.Miss(x.Nr, "Not fetched", "Study " + x.Study.Uid, o.Error); } if (o.Missing.Count > 0 || o.Error.Length > 0) Log.Enqueue("error|Study " + x.Study.Uid + ": " + (o.Error.Length > 0 ? o.Error : o.Missing.Count + " images did not come. " + o.Missing[0].Value)); Clone.Finished(b, x.Nr);
                        }
                    }); if (cut) Log.Enqueue("info|The images were larger than expected, so batch " + b.Nr + " ends earlier");
                }
                finally { it.Dispose(); string t; while (f.Log.TryDequeue(out t)) Log.Enqueue(t); }
            } if (!Stop) Sweep(Win.Join(root, ".in"));
        }
        // Whole images that were saved just before a stop but not written down
        void Adopt(CloneBatch b, string root, ref int nr)
        {
            HashSet<string> known = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (CFile f in b.L) if (f.Here) known.Add(f.Rel); Dictionary<string, long> item = null; Stack<string> dirs = new Stack<string>(); dirs.Push(""); using (Tray w = new Tray()) while (dirs.Count > 0)
                {
                    string d = dirs.Pop(); if (d == ".in") continue; List<string> names = new List<string>(); Win.List(d.Length == 0 ? root : Win.Join(root, d), delegate(FindData x) { string r = d.Length == 0 ? x.Name : d + "\\" + x.Name; if ((x.Attr & 16) != 0) { if ((x.Attr & 0x400) == 0) dirs.Push(r); } else if (!known.Contains(r)) names.Add(r); });
                    foreach (string r in names) { string p = Win.Join(root, r); int e; long size; using (SafeFileHandle h = Win.OpenRead(p, out e)) { if (h.IsInvalid || w.H.Load(h) != Kind.Ok || w.H.CheckEnd(h) != Kind.Ok) continue; size = Win.Size(h); } if (item == null) { item = new Dictionary<string, long>(StringComparer.Ordinal); foreach (CloneItem x in c.Read(b)) item[x.Study.Uid] = x.Nr; } long i, v; string sop = w.H.Str(0x00080018); if (!item.TryGetValue(w.H.Str(0x0020000D), out i) || c.Sops.Get(Fetcher.KeyOf(sop), out v)) continue; Info s; if (Fs.Stat(p, out s) != 0) continue; CFile f = new CFile(); f.N = ++nr; f.Item = i; f.Rel = r; f.Size = size; f.Time = s.Written; f.Sop = sop; f.Sum = SumOf(p, w); Clone.Fetched(b, f); lock (room) used += size; c.Sops.Set(Fetcher.KeyOf(sop), (long)f.Sum.A); }
                }
        }

        // ---- uploading
        void UpLane() { while (!Stop) { bool more = fetching; CloneBatch b = null; foreach (CloneBatch x in c.Batches) if ((x.Phase == Phase.Ready || x.Phase == Phase.Uploading) && x.Approved && !skip.Contains(x)) { b = x; break; } if (b != null) { if (!Go()) return; Upload(b); continue; } if (!more) return; Thread.Sleep(100); } }
        // Can images be sent to a PACS by this job?
        public bool Sends { get { return Release == 0 && plan.To == "pacs" && (plan.Auto && !Again || c.Batches.Any(delegate(CloneBatch b) { return b.Approved && b.Phase != Phase.Done && b.Phase != Phase.Fetching; })); } }
        // Nothing is sent while something that another computer has sent, held or changed is not known here, for the batch itself or for the archive that is open: its clinic links and AE titles are used too
        void Known(CloneBatch b, string home)
        {
            if (plan.To != "pacs") return; string root = Win.Join(space, b.Folder); bool follows = Sql != null && Same(SharedRoot, root) && Same(Sql.Root, root);   // only the archive that is open hears what other computers do
            if (!follows && SqlFollow.Shares(home)) { SqlFollow.Keep(home); throw new BatchWaits(b.Folder + WaitText); } if (SqlHolds.IsFresh(home) || SqlFollow.Waits(home)) throw new BatchWaits(b.Folder + WaitText);
            if (SharedRoot.Length > 0) { string open = HomeOf(SharedRoot); if (SqlHolds.IsFresh(open) || SqlFollow.Waits(open)) throw new DmException("Nothing is uploaded: what other computers have sent or hold in the open archive has not been read from the database. See Settings, Index database"); }
            SqlFollow f = Sql; if (f == null) return; if (f.Harm.Length > 0) throw new DmException("Nothing is uploaded: " + f.Harm); bool held; string who = f.MaySend(out held); if (who.Length > 0) throw new DmException(held ? "Nothing is uploaded: " + who + " works with the open archive now" : "Nothing is uploaded: the program is reading from the database what other computers have sent. Try again in a moment");
        }
        const string WaitText = " is not uploaded: what other computers have sent or hold in it has not been read from the database. Open it with Work with this batch, and look at Send"; static bool Same(string a, string b) { return string.Equals(a.TrimEnd('\\'), b, StringComparison.OrdinalIgnoreCase); }
        // Only this batch has to wait. The others go on, and the job tells about it when it is done
        sealed class BatchWaits : Exception { public BatchWaits(string s) : base(s) { } } readonly HashSet<CloneBatch> skip = new HashSet<CloneBatch>();
        void Upload(CloneBatch b) { try { Upload2(b); } catch (BatchWaits e) { skip.Add(b); b.Waits = e.Message; if (!plan.Auto) { b.Approved = false; c.Save(b); } Log.Enqueue("warn|" + e.Message); } }
        public string WaitSay = ""; void Tell() { if (skip.Count == 0) return; List<CloneBatch> l = skip.OrderBy(delegate(CloneBatch b) { return b.Nr; }).ToList(); WaitSay = l[0].Waits + (l.Count > 1 ? ". The same for " + string.Join(", ", l.Skip(1).Select(delegate(CloneBatch b) { return b.Folder; }).ToArray()) : ""); }
        void Upload2(CloneBatch b)
        {
            if (plan.To == "none") return; Known(b, HomeOf(Win.Join(space, b.Folder))); Abroad(b); b.Waits = ""; b.Phase = Phase.Uploading; c.Save(b); c.Sure(b); CloneHooks.Hit("phase"); UpAt = b; string root = Win.Join(space, b.Folder); State own = null; try
            {
                UpSay = "Looking for changes"; State st = null; string home = HomeOf(root); if (Shared != null && string.Equals(SharedRoot.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase)) st = Shared; else if (plan.To == "pacs" || Directory.Exists(home) && (System.IO.File.Exists(Win.Join(home, "edited.dat")) || System.IO.File.Exists(Win.Join(home, State.HideName)) || Directory.GetFiles(home, "status-*.dat").Length > 0)) st = own = new State(home, StateName.Length > 0 ? StateName : "clone"); if (st != null && st.Problem.Length > 0) throw new DmException(st.Problem);
                List<CFile> l; lock (b) l = b.L.Where(delegate(CFile f) { return f.Here; }).ToList(); Catalog cat = null; Dictionary<string, Rec> recs = new Dictionary<string, Rec>(StringComparer.OrdinalIgnoreCase);
                if (st != null && l.Count > 0) { Scanner s = new Scanner(root, home, false, null); s.St = st; Sub(s, false); if (Stop) return; cat = s.Result; foreach (Rec r in cat.Files) if (Win.Inside(r.Path, root)) recs[r.Path.Substring(root.Length + 1)] = r; }
                UpSay = ""; List<CFile> go = new List<CFile>(), sure = new List<CFile>(), same = new List<CFile>(); Dictionary<Key, CFile> fixd = new Dictionary<Key, CFile>(); b.Held = 0; HashSet<Key> over = new HashSet<Key>(); foreach (CFile f in l) { Rec r; if (recs.TryGetValue(f.Rel, out r) && (r.Size != f.Size || r.Time != f.Time)) over.Add(r.Sop); }
                int cover = Cover(st); string hide = Hidden(root, st); if (hide.Length > 0) Log.Enqueue("warn|" + b.Folder + ": " + hide);
                foreach (CFile f in l)
                {
                    if (hide.Length > 0)
                    {
                        Rec x; string no = hide; if (st != null && recs.TryGetValue(f.Rel, out x)) { if (x.Ok && x.Dup && x.Changed && !st.Holds(x)) no = ""; else if (x.Ok && !x.Dup && x.Changed && !x.Need && st.Hiding == 2) { try { if (!Bare(st.PathOf(x, root), st)) no = ""; else { no = State.BareWhy; st.Need(x, no); } } catch (DmException e) { no = e.Message; } } else if (x.Need && st.Reason(x).Length > 0) no = EditJob.Plain(st.Reason(x)); else if (x.Kind != Kind.Clash && !x.Ok) no = "Anonymise is on, and this is not an image that can be anonymised"; }
                        if (no.Length > 0) { b.Held++; Clone.Mark(b, f, 'W', no, new Key()); continue; }
                    }
                    Rec r; if (recs.TryGetValue(f.Rel, out r))
                    {
                        if (r.Need) { b.Held++; Clone.Mark(b, f, 'W', "It needs a correction first: " + st.WhyNeed(r), new Key()); continue; }
                        if ((r.Dup || r.Kind == Kind.Clash) && over.Contains(r.Sop) && r.Size == f.Size && r.Time == f.Time) { Stay(b, f, "Another file with the same image has been changed, and this one has not"); continue; }
                        if (r.Changed && r.Ok && r.Dup) { same.Add(f); continue; }   // the image it is a copy of is corrected, so that one is uploaded and not this
                        if (r.Changed && r.Ok) try { string p = st.PathOf(r, root); if (!string.Equals(p, r.Path, StringComparison.OrdinalIgnoreCase)) { fixd[r.Sop] = f; if (!string.Equals(p, f.Alt, StringComparison.OrdinalIgnoreCase)) Clone.Mark(b, f, 'C', p, new Key()); } else if (f.Alt.Length > 0) Clone.Mark(b, f, 'O', "", new Key()); } catch (DmException e) { Clone.Mark(b, f, 'W', e.Message, new Key()); continue; }
                        else if (f.Alt.Length > 0) Clone.Mark(b, f, 'O', "", new Key());
                    }
                    if (f.Is(CFile.Confirmed)) { string p = f.Alt.Length > 0 ? f.Alt : Win.Join(root, f.Rel); if (!Win.Exists(Win.Join(root, f.Rel)) || CFile.Version(p).Equals(f.UpKey)) { sure.Add(f); continue; } Clone.Mark(b, f, 'Q', "", new Key()); if (c.Sops != null && !plan.Dicom && f.Sop.Length > 0) lock (c.Sops) c.Sops.Remove(Fetcher.KeyOf(f.Sop)); }   // another version than the one that is confirmed
                    if (r != null && plan.To == "pacs") { string no = Elsewhere(r, root); if (no.Length > 0) { b.Held++; Clone.Mark(b, f, 'W', no, new Key()); continue; } }
                    go.Add(f);
                }
                Remove(b, root, sure); if (plan.To == "folder") ToFolder(b, root, go, st, cover); else ToPacs(b, root, go, recs, cat, st); if (Stop) return;
                if (same.Count > 0) { List<CFile> gone = new List<CFile>(); Twins(b, root, same, fixd, gone); Remove(b, root, gone); foreach (CFile f in same) if (!f.Is(CFile.Confirmed)) Stay(b, f, "It is a copy of an image that is corrected, but the corrected one is not confirmed in the new place"); } if (Stop) return; c.Count(b); b.Approved = false; if (b.Left == 0) { b.Phase = Phase.Done; ground.RemoveEmpty(root); } else b.Phase = Phase.Rest; c.Save(b); c.Sure(b); CloneHooks.Hit("phase"); Log.Enqueue((b.Left == 0 ? "info|Batch " : "warn|Batch ") + b.Nr + ": " + b.Up.ToString("N0", CultureInfo.InvariantCulture) + " files are confirmed in the new place" + (b.Left > 0 ? ". " + b.Left.ToString("N0", CultureInfo.InvariantCulture) + " are not, and stay on this computer" : " and removed from this computer")); if (b.Phase == Phase.Done) c.Close(b);
            }
            finally { if (own != null) own.Dispose(); UpAt = null; UpSay = ""; }
        }
        // What is held or corrected in the other DICOM folders of this computer. Only for a PACS: a copy to a disk is a backup, and has everything
        readonly HoldBook book = new HoldBook(); OpenWaits waits = new OpenWaits(""); string sharedOf = "";
        bool OpenIs(string root) { return Shared != null && string.Equals(SharedRoot.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase); }
        HashSet<string> Mates() { HashSet<string> l = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (CloneBatch x in c.Batches) l.Add(HomeOf(Win.Join(plan.Space, x.Folder))); return l; }
        void Abroad(CloneBatch b)
        {
            if (plan.To != "pacs") return; string root = Win.Join(space, b.Folder); HashSet<string> skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase); skip.Add(HomeOf(root)); bool open = Shared != null && SharedRoot.Length > 0; if (open) skip.Add(HomeOf(SharedRoot)); waits = new OpenWaits(open && !OpenIs(root) && Homes.Length > 0 ? HomeOf(SharedRoot) : "");
            try { book.Read(Homes, skip, Mates(), Off); } catch (Exception e) { if (!(e is DmException || e is IOException || e is UnauthorizedAccessException)) throw; throw new BatchWaits(b.Folder + " is not uploaded: " + e.Message.TrimEnd('.')); }
            string l = string.Join(", ", book.Others.ToArray()); if (l != sharedOf && l.Length > 0) Log.Enqueue("warn|What other computers have held or corrected in these DICOM folders since they were open here is not known, and is not looked at: " + l); sharedOf = l;
        }
        // "" or why this image waits. One that is corrected in the batch goes, unless it is held somewhere else
        string Elsewhere(Rec r, string root)
        {
            bool mine = r.Changed; ulong known = 0; Func<ulong> sum = delegate() { if (known != 0) return known; int e; using (SafeFileHandle h = Win.OpenRead(r.Path, out e)) known = h.IsInvalid ? 1 : Fs.Hash(h, new byte[1 << 18]); return known; }; string s;
            if (Shared != null && !OpenIs(root)) { bool wait, same; s = Shared.Bars(r.Sop, 0, out wait, out same); if (s.Length > 0 && !wait) s = mine ? "" : Shared.Bars(r.Sop, sum(), out wait, out same); if (s.Length > 0) return "The DICOM folder that is open (" + SharedRoot + ") has this image too. " + s; s = waits.Why(r.Sop); if (s.Length > 0) return s; }
            return book.Why(r.Sop, mine, sum);
        }
        // Anonymise is on in a DICOM folder that has nothing to do with this backup
        string Veiled() { string m; if (plan.To != "pacs" || Homes.Length == 0 || !Directory.Exists(Homes)) return ""; HashSet<string> no = Mates(); if (Shared != null && SharedRoot.Length > 0) no.Add(HomeOf(SharedRoot)); foreach (string d in Directory.GetDirectories(Homes)) if (!no.Contains(d) && State.HidingAt(d, out m) > 0) return "Anonymise is on in another DICOM folder on this computer: " + FolderHolds.NameOf(d) + ". Open that folder and switch Anonymise off under Change tags"; return ""; }
        // Is anonymising on for the batch, for another batch of this backup, or in the window? Then a file goes on only as a copy that is anonymised with the choices of its own batch
        const string OpenHides = "Anonymise is on under Change tags. Open the batch there and save anonymised copies, or switch Anonymise off";
        // Has Anonymise been switched on, or its choices changed, since the files of the batch were looked at? was: Cover at that time
        int Cover(State st) { return (st == null ? 0 : st.Hiding) * 4 + (Shared == null ? 0 : Shared.Hiding); }
        bool Covered(State st, int was) { int n = Cover(st); return n != was && n != 0; }
        string Hidden(string root, State st)
        {
            if (st != null && st.Hiding > 0) return State.HideWhy; if (Shared != null && Shared.Hiding > 0) return OpenHides;
            if (Plain) return ""; int nr = Sibling(); return nr > 0 ? Other1(nr) : Veiled();
        }
        // Plain: the user has said yes to upload this as it is, although another batch is anonymised
        public bool Plain; static string Other1(int nr) { return "Anonymise is on for batch " + nr + ". Open this batch too under Change tags and save anonymised copies"; }
        int Sibling() { string m; foreach (CloneBatch x in c.Batches) if (State.HidingAt(HomeOf(Win.Join(space, x.Folder)), out m) > 0) return x.Nr; return 0; }
        // For the question before the upload: "" or why the files of the batch will be held. ask: only because of another batch, so Plain is possible
        public string HideText(int nr, out bool ask)
        {
            ask = false; string root = ""; foreach (CloneBatch x in c.Batches) if (x.Nr == nr) root = Win.Join(plan.Space, x.Folder); bool open = root.Length > 0 && Shared != null && string.Equals(SharedRoot.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase); string m; int h = root.Length == 0 ? 0 : open ? Shared.Hiding : State.HidingAt(HomeOf(root), out m);
            if (h == 1) return "Anonymise is on for this batch, but the anonymised copies are not saved. Nothing is uploaded before that"; if (h == 2) return ""; if (Shared != null && Shared.Hiding > 0) return "Anonymise is on under Change tags, so these files are not uploaded as they are. Open the batch there and save anonymised copies, or switch Anonymise off"; int s = Sibling(); string v = s > 0 ? Other1(s) : Veiled(); ask = v.Length > 0; return v;
        }
        static bool Bare(string p, State st) { Head h = new Head(); return st.Hiding != 2 || st.Veil.Length == 0 || h.Load(p) != Kind.Ok || h.Str(0x00120063) != st.Veil; }
        string HomeOf(string root) { if (Homes.Length == 0) return Win.Join(Win.Join(c.Home, "state"), root.Substring(root.LastIndexOf('\\') + 1)); using (System.Security.Cryptography.SHA256 h = System.Security.Cryptography.SHA256.Create()) return Win.Join(Homes, BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(root.ToLowerInvariant()))).Replace("-", "").Substring(0, 12)); }
        void Sub(Job j, bool count) { j.Start(); long f = 0, by = 0; string t; while (true) { bool on = j.Running; j.Paused = Paused || count && Pace.Shut; if (Stop) j.Stop = true; UpWait = count && Pace.Shut ? Closed : j.Wait; while (j.Log.TryDequeue(out t)) Log.Enqueue(t); if (count) { long d = j.Done, x = j.Bytes; Interlocked.Add(ref OutFiles, d - f); Interlocked.Add(ref OutBytes, x - by); f = d; by = x; UpSay = "Sent " + d.ToString("N0", CultureInfo.InvariantCulture) + " of " + j.Total.ToString("N0", CultureInfo.InvariantCulture); } if (!on) break; Thread.Sleep(50); } UpWait = ""; if (!string.IsNullOrEmpty(j.Error)) throw new DmException(j.Error); }
        void Stay(CloneBatch b, CFile f, string why) { Clone.Mark(b, f, 'W', why, new Key()); Interlocked.Increment(ref Failed); if (Failed <= 1000) Log.Enqueue("error|" + Win.Join(b.Folder, f.Rel) + " is not uploaded: " + why); }
        // Gone from this computer, or not what was fetched: it has to be fetched again
        void Forget(CloneBatch b, CFile f) { Clone.Mark(b, f, 'Z', "", new Key()); Give(f.Size); if (c.Sops != null && f.Sop.Length > 0) lock (c.Sops) c.Sops.Remove(Fetcher.KeyOf(f.Sop)); }
        void Refetch(CloneBatch b, CFile f, string why) { Forget(b, f); c.Miss(f.Item, "Fetch again", f.Rel, why); Interlocked.Increment(ref Failed); Log.Enqueue("error|" + Win.Join(b.Folder, f.Rel) + ": " + why); }
        // Is it still the file that was fetched, or one that the user has changed? false = it cannot be used
        bool Same(CloneBatch b, string root, CFile f, out string path)
        {
            path = Win.Join(root, f.Rel); if (f.Alt.Length > 0) { Info o; if (Fs.Stat(path, out o) == 0 && (o.Size != f.NowSize || o.Written != f.NowTime)) { Key v; v.A = (ulong)o.Size; v.B = (ulong)o.Written; Clone.Mark(b, f, 'C', "", v); } path = f.Alt; return true; } Info i; int e = Fs.Stat(path, out i); if (e == 2 || e == 3) { if (!Win.Exists(space)) throw new DmException("The disk for the batches cannot be reached"); Refetch(b, f, "The file is not on this computer any more"); return false; } if (e != 0) throw new DmException(Win.Text(e), e);
            if (i.Size != f.NowSize || i.Written != f.NowTime) { Key k; k.A = (ulong)i.Size; k.B = (ulong)i.Written; Clone.Mark(b, f, 'C', "", k); } return true;
        }

        sealed class Lift { public CFile F; public NewFile N; public string Tmp, To, From; public Key Sum; public Info Was; public bool Ok; }
        void ToFolder(CloneBatch b, string root, List<CFile> l, State st, int cover)
        {
            string target = plan.ToFolder; Key hk = Key.New(); hk.Add(c.Home + "|" + Environment.MachineName); half = Win.Join(target, ".dm-" + hk.ToString().Substring(0, 12)); Sweep(half); if (l.Count > 0) { c.Meet('T', To()); long need = 0; foreach (CFile f in l) need += f.Size; long have = Win.Free(target); if (have >= 0 && have - TestHooks.DiskFloor < need) Log.Enqueue("warn|The new place has less room than this batch needs: " + target); } int next = -1;
            using (Tuner tune = Speed.Tune(delegate() { return Interlocked.Read(ref OutBytes) + Interlocked.Read(ref OutFiles) * 20000.0; })) All(Speed.Max, delegate(int i)
            {
                using (Tray w = new Tray())
                {
                    Summer sum = new Summer(); List<Lift> g = new List<Lift>(); long held = 0; int since = 0; Action<CFile> hold = delegate(CFile f) { Interlocked.Increment(ref b.Held); Clone.Mark(b, f, 'W', st != null && st.Hiding > 0 ? State.HideWhy : OpenHides, new Key()); }; Func<CFile, bool> veil = delegate(CFile f) { if (!Covered(st, cover)) return false; hold(f); return true; }; Action flush = delegate() { if (g.Count > 0) Land(b, root, g, w, veil); g.Clear(); held = 0; }; try
                    {
                        while (Go() && Hours(false)) { if (i >= tune.Target) { flush(); if (Volatile.Read(ref next) >= l.Count) break; Thread.Sleep(30); continue; } int k = Interlocked.Increment(ref next); if (k >= l.Count) break; if (veil(l[k])) continue; Lift x = Send(b, root, target, l[k], w, sum, flush); if (x != null) { if (g.Count == 0) since = Environment.TickCount; g.Add(x); held += x.F.Size; } if (g.Count >= 64 || held > 32 << 20 || g.Count > 0 && Environment.TickCount - since > 1500) flush(); }
                        flush();
                    }
                    finally { foreach (Lift x in g) x.N.Dispose(); }
                }
            }); if (!Stop) Sweep(half);
        }
        bool TargetBack(Action before) { before(); return Until(false, "The new place cannot be reached. Continues when it is back.", delegate() { if (Win.Look(plan.ToFolder) != 0) return false; Win.ForgetFolders(); return true; }); }
        // The server is asked once a second, not for every file
        long targetFree; int targetAt; bool targetKnown; readonly object targetGate = new object(); bool TargetRoom(long n) { lock (targetGate) { if (!targetKnown || Math.Abs(Environment.TickCount - targetAt) > 1000) { targetFree = Win.Free(plan.ToFolder); if (targetFree < 0) targetFree = long.MaxValue / 2; targetAt = Environment.TickCount; targetKnown = true; } if (targetFree - n < TestHooks.DiskFloor) return false; targetFree -= n; return true; } }
        // Copies one file to the new place under a temporary name
        Lift Send(CloneBatch b, string root, string target, CFile f, Tray w, Summer sum, Action before)
        {
            for (int tries = 0; ; tries++)
            {
                if (!Go()) return null; Lift x = new Lift(); x.F = f; bool keep = false; try
                {
                    if (!Same(b, root, f, out x.From)) return null; int e; using (SafeFileHandle h = Win.OpenRead(x.From, out e))
                    {
                        if (h.IsInvalid) throw new DmException(Win.Text(e), e); if (!Fs.Get(h, out x.Was)) throw new DmException("The file cannot be read"); long size = x.Was.Size; if (!TargetRoom(size)) { before(); if (!Until(false, "The disk in the new place is almost full. Uploading is paused and continues when there is room.", delegate() { return TargetRoom(size); })) return null; }
                        x.To = Win.Join(target, f.Rel); ground.Folder(half); x.Tmp = Win.Join(half, Guid.NewGuid().ToString("N") + ".dmtmp"); x.N = ground.New(x.Tmp, size); CloneHooks.Hit("upload"); sum.Clear(); int got; while ((got = Win.Read(h, w.Buf, 0, w.Buf.Length)) > 0) { sum.Add(w.Buf, got); x.N.Write(w.Buf, got); if (got < w.Buf.Length || Stop) break; } if (Stop) return null; Info now; if (x.N.Size != size || !Fs.Get(h, out now) || Changing(x.Was, now)) throw new DmException("The file was changed while it was read"); if (f.Is(CFile.Changed) && (f.Kind == Kind.Ok || size == 0 && f.Size > 0)) { Win.Seek(h, 0); if (w.H.Load(h) != Kind.Ok || w.H.CheckEnd(h) != Kind.Ok) { if (f.Alt.Length > 0) Stay(b, f, "The corrected copy is not a whole image: " + f.Alt); else Refetch(b, f, "The file has been changed on this computer and is not a whole image any more. It is left where it is"); return null; } if (Anon.Stale(w.H.Str(0x00120063))) { Stay(b, f, State.OldWhy); return null; } }
                        x.Sum = sum.End(); if (!f.Is(CFile.Changed) && !x.Sum.Equals(f.Sum)) { Refetch(b, f, "The file has been damaged on this computer. It is left where it is"); return null; } x.N.Basic(x.Was, true); keep = true; return x;
                    }
                }
                catch (DmException e)
                {
                    if (x.N != null) { x.N.Dispose(); x.N = null; } if (Win.Look(target) != 0) { if (!TargetBack(before)) return null; tries = -1; continue; } if (NoRoom(e)) { before(); if (!Until(false, "The disk in the new place is almost full. Uploading is paused and continues when there is room.", delegate() { return TargetRoom(f.Size); })) return null; tries--; continue; } if (tries >= 3) { Stay(b, f, e.Message); return null; } Thread.Sleep(200 << tries);
                }
                finally { if (!keep && x.N != null) x.N.Dispose(); }
            }
        }
        // On the disk, read back and compared, given its name, written down, and only then removed here
        // Uploaded just before a stop or a correction, so nothing says that it is ours. The clone removes nothing in the new place, and two versions there would be a trap
        static bool OtherVersion(string mine, string there, Tray w) { if (w.H.Load(mine) != Kind.Ok) return false; string sop = w.H.Str(0x00080018); return sop.Length > 0 && w.H.Load(there) == Kind.Ok && w.H.Str(0x00080018) == sop; }
        // veil: asked before a file gets its name. True = Anonymise has been switched on, the file waits and is written down
        void Land(CloneBatch b, string root, List<Lift> g, Tray w, Func<CFile, bool> veil)
        {
            bool[] ok = Fs.FlushAll(g.Select(delegate(Lift p) { return new KeyValuePair<Rec, NewFile>(null, p.N); }).ToList()); List<Lift> named = new List<Lift>();
            for (int i = 0; i < g.Count; i++)
            {
                Lift x = g[i]; if (veil(x.F)) { x.N.Dispose(); continue; } try
                {
                    if (!ok[i]) throw new DmException("The file could not be saved in the new place"); if (Win.Size(x.N.H) != x.Was.Size || !SumOf(x.Tmp, w).Equals(x.Sum)) throw new DmException("The copy in the new place is not the same as the file here");
                    ground.Folder(Win.Parent(x.To)); for (int k = 1; ; k++) { string to = Fs.NumberedPath(x.To, k); if (x.N.TryName(to, false)) { if (k > 1) Log.Enqueue("warn|Another file has this name in the new place. Both are kept: " + to); x.To = to; named.Add(x); break; } if (!Ground.Linked(to) && new FileInfo2(to).Size == x.Was.Size && SumOf(to, w).Equals(x.Sum)) { Fs.FlushPath(to); x.To = to; x.Ok = true; break; } if (x.F.Is(CFile.Fixed) && OtherVersion(x.From, to, w)) throw new DmException("The new place already has another version of this image, from before the correction. Remove it there, then upload again: " + to); }
                }
                catch (DmException e) { x.N.Dispose(); if (Win.Look(plan.ToFolder) != 0) { if (!TargetBack(delegate() { })) return; Lift y = Send(b, root, plan.ToFolder, x.F, w, new Summer(), delegate() { }); if (y != null) { List<Lift> one = new List<Lift>(); one.Add(y); Land(b, root, one, w, veil); } } else Stay(b, x.F, e.Message); }
            }
            CloneHooks.Hit("uploaded"); if (named.Count > 0) { ok = Fs.FlushAll(named.Select(delegate(Lift p) { return new KeyValuePair<Rec, NewFile>(null, p.N); }).ToList()); for (int i = 0; i < named.Count; i++) if (ok[i]) named[i].Ok = true; else Stay(b, named[i].F, "The file could not be saved in the new place"); }
            List<CFile> gone = new List<CFile>(); foreach (Lift x in g) { x.N.Dispose(); if (!x.Ok) continue; Clone.Mark(b, x.F, 'U', x.To.Substring(Win.Join(plan.ToFolder, "").Length), new Key()); Clone.Mark(b, x.F, 'K', "", CFile.Version(x.From, x.Was.Size, x.Was.Written)); Clone.Mark(b, x.F, 'V', "", new Key()); Interlocked.Increment(ref OutFiles); Interlocked.Add(ref OutBytes, x.Was.Size); Info i; if (Fs.Stat(x.From, out i) == 0 && !Changing(i, x.Was)) gone.Add(x.F); else Clone.Mark(b, x.F, 'W', "It was changed here after it was uploaded", new Key()); } if (gone.Count > 0) Remove(b, root, gone);
        }

        // Clinic names that are split. Their images wait until it is known which clinic they belong to: the batch has a list of its own when it has been opened and split
        public readonly HashSet<string> Apart = new HashSet<string>(StringComparer.Ordinal); public bool OneAe;
        Dictionary<string, string> Parts(string home, Catalog cat)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(Ae, StringComparer.Ordinal); if (OneAe || cat == null) return d; Know(); foreach (string k in Apart) d.Remove(k); Splits s = Splits.Load(home); if (s.By.Count == 0) return d; s.Read(cat, new NameJob(cat, null)); s.Apply(cat); foreach (string k in s.By.Keys) { Apart.Add(k); d.Remove(k); }
            foreach (KeyValuePair<string, string> k in s.Links) { string a; if (k.Value.Length > 0) d[k.Key] = Aes.TryGetValue(k.Value, out a) && a.Length > 0 ? a : DefaultAe; } return d;
        }
        // Accepted by the PACS, and found there afterwards
        void ToPacs(CloneBatch b, string root, List<CFile> l, Dictionary<string, Rec> recs, Catalog cat, State st)
        {
            if (Pacs == null) throw new DmException("Choose the PACS under Send first"); List<Rec> send = new List<Rec>(); Dictionary<Rec, Key> src = new Dictionary<Rec, Key>(); Dictionary<Rec, CFile> of = new Dictionary<Rec, CFile>(); Dictionary<Key, CFile> first = new Dictionary<Key, CFile>(); List<CFile> twins = new List<CFile>(); Dictionary<string, string> aes = Parts(HomeOf(root), cat);
            foreach (CFile f in l)
            {
                string p; Rec r; if (!Same(b, root, f, out p)) continue; Key ver = CFile.Version(p); if (!recs.TryGetValue(f.Rel, out r)) { Stay(b, f, "The file cannot be read"); continue; } if (r.Kind == Kind.Clash) { Stay(b, f, r.HasCopy ? "It has a copy with a new image ID, and Back up PACS does not upload that copy. Send it from the Send page" : r.Decided ? r.Why : "Another image has the same ID but other content. Only one of them can be in a PACS"); continue; } if (!r.Ok) { Stay(b, f, r.Kind == Kind.NotDicom || r.Kind == Kind.Empty || r.Kind == Kind.Zip ? "This is not an image, so it cannot be sent to a PACS" : "The image is damaged: " + r.Why); continue; }
                long v; if (r.Dup) { twins.Add(f); continue; } if (Apart.Contains(r.M.Named) && !aes.ContainsKey(r.M.Place)) { Stay(b, f, "The clinic name " + Splits.Text(r.M.Place) + " is split under Clinics, and it is not known which AE title this image needs. Open the batch, split the name there too and link the parts to clinics. Or put the name together again where it is split"); continue; } if (c.Sops.Get(r.Sop, out v) && v != (long)f.Sum.A && !(plan.Dicom)) { Stay(b, f, "Another image with the same ID but other content is already copied"); continue; } of[r] = f; src[r] = ver; first[r.Sop] = f; send.Add(r);
            }
            // The files on this computer are compared with what was fetched before they are sent
            UpSay = "Checking the files"; int next = -1; HashSet<Rec> no = new HashSet<Rec>(); All(Math.Min(8, Speed.Max), delegate(int t) { using (Tray w = new Tray()) { int k; while (Go() && (k = Interlocked.Increment(ref next)) < send.Count) { CFile f = of[send[k]]; if (f.Is(CFile.Changed)) continue; if (!SumOf(Win.Join(root, f.Rel), w).Equals(f.Sum)) { Refetch(b, f, "The file has been damaged on this computer. It is left where it is"); lock (no) no.Add(send[k]); } } } }); if (Stop) return; send.RemoveAll(delegate(Rec r) { return no.Contains(r); });
            // A search only proves that there is an image with this ID, not that it is ours. So the PACS is asked before anything is sent, and the answer is on the disk first
            Func<Rec, string> aeOf = delegate(Rec r) { string a; return aes.TryGetValue(r.M.Place, out a) && a.Length > 0 ? a : DefaultAe; }; List<Rec> ask = send.FindAll(delegate(Rec r) { long v; CFile f = of[r]; return !(f.Is(CFile.Asked) && f.AskKey.Equals(src[r])) && (plan.Dicom || f.Is(CFile.Changed) || !c.Sops.Get(r.Sop, out v)); });
            if (ask.Count > 0)
            {
                UpSay = "Asking what the PACS has already"; foreach (IGrouping<string, Rec> ae in ask.GroupBy(aeOf).ToList()) AskPacs(ae.Key, Groups(ae), of, true, delegate(List<Rec> l2, HashSet<Key> have) { foreach (Rec r in l2) if (have.Contains(r.Sop)) { Stay(b, of[r], r.Sent || of[r].Is(CFile.Asked) ? "An image with this ID has been sent before, and it is not known whether the PACS has this version. Compare them in the PACS" : "The PACS already has an image with this ID. It is not known whether it is the same image, so this one is not sent"); no.Add(r); } else { c.Meet('T', To()); Clone.Mark(b, of[r], 'A', "", src[r]); } },
                    delegate(List<Rec> l2, string why) { foreach (Rec r in l2) { Stay(b, of[r], "The PACS cannot be asked which images it has, so this one is not sent. " + why); no.Add(r); } }); if (Stop) return; send.RemoveAll(delegate(Rec r) { return no.Contains(r); }); while (!c.Sure(null) || !c.Sure(b)) if (!Until(false, c.Problem, delegate() { return c.Sure(null) && c.Sure(b); })) return;
            }
            if (!Hours(false)) return; CloneHooks.Hit("upload"); Known(b, HomeOf(root)); Dictionary<Rec, string> late = new Dictionary<Rec, string>(); Sender s = new Sender(Pacs, send, aes, DefaultAe, root, st); s.Bar = delegate(Rec r) { string w = Shared != null && Shared.Hiding > 0 && st.Hiding == 0 ? OpenHides : Elsewhere(r, root); if (w.Length > 0) lock (late) late[r] = w; return w; }; if (send.Exists(delegate(Rec r) { return !r.Sent; })) Sub(s, true); st.Safe(); if (Stop) return; CloneHooks.Hit("uploaded"); foreach (Rec r in send) if (r.Sent) Clone.Mark(b, of[r], 'U', r.Kept ? "The PACS had it already" : "Accepted by the PACS", new Key()); else if (late.ContainsKey(r)) { b.Held++; Clone.Mark(b, of[r], 'W', late[r], new Key()); } else { string why = st.WhyBad(r); Stay(b, of[r], why.Length > 0 ? why : (r.Kept ? State.KeptWhy : "The PACS did not take it")); }
            UpSay = "Checking that the PACS has the images"; List<CFile> gone = new List<CFile>(); foreach (IGrouping<string, Rec> ae in send.Where(delegate(Rec r) { return r.Sent; }).GroupBy(aeOf).ToList())
            {
                // All studies are asked about once. Some PACS need a moment before a new image can be found, so what is missing is asked for again a little later
                List<List<Rec>> todo = Groups(ae); for (int pass = 0; todo.Count > 0 && pass < 5 && Go(); pass++)
                {
                    for (int w = 0; pass > 0 && w < 20 << pass && !Stop; w++) Thread.Sleep(50); List<List<Rec>> again = new List<List<Rec>>();
                    AskPacs(ae.Key, todo, of, false, delegate(List<Rec> left, HashSet<Key> have)
                    {
                        foreach (Rec r in left) if (have.Contains(r.Sop)) { CFile x = of[r]; Clone.Mark(b, x, 'K', "", src[r]); Clone.Mark(b, x, 'V', "", new Key()); lock (c.Sops) c.Sops.Set(r.Sop, (long)x.Sum.A); gone.Add(x); } left.RemoveAll(delegate(Rec r) { return have.Contains(r.Sop); }); if (left.Count > 0) again.Add(left); if (gone.Count >= 500) { Twins(b, root, twins, first, gone); Remove(b, root, gone); gone.Clear(); }
                    }, delegate(List<Rec> left, string why) { foreach (Rec r in left) Stay(b, of[r], "It is sent, but the PACS cannot be asked whether it has it. " + why); }); todo = again;
                }
                if (!Stop) foreach (List<Rec> l2 in todo) foreach (Rec r in l2) { st.Unsent(r); Stay(b, of[r], "The PACS accepted the image, but it cannot be found there"); }
            }
            Twins(b, root, twins, first, gone); Remove(b, root, gone); if (!Stop) foreach (CFile f in twins) if (!f.Is(CFile.Confirmed)) Stay(b, f, "It is a copy of an image that is not confirmed in the PACS");
        }
        static List<List<Rec>> Groups(IEnumerable<Rec> l) { return l.GroupBy(delegate(Rec r) { return r.M.Study; }).Select(delegate(IGrouping<string, Rec> g) { return g.ToList(); }).ToList(); }
        // Which of these images does the PACS have? Several studies are asked about at a time, the answers come one by one. no: it cannot be asked
        void AskPacs(string called, List<List<Rec>> todo, Dictionary<Rec, CFile> of, bool before, Action<List<Rec>, HashSet<Key>> on, Action<List<Rec>, string> no)
        {
            object one = new object(); ConcurrentQueue<List<Rec>> line = new ConcurrentQueue<List<Rec>>(todo); All(Math.Min(4, todo.Count), delegate(int i)
            {
                int tries = i; Fetcher f = null; List<Rec> left; try
                {
                    while (Go() && line.TryDequeue(out left)) while (!Stop) try
                            {
                                if (f == null) { Node n = Pacs.Nodes[tries % Pacs.Nodes.Count]; Source q = new Source(); q.Called = called; q.Calling = Pacs.Calling; q.Tls = Pacs.Tls; q.Thumb = Pacs.Thumb; q.Timeout = Pacs.Timeout; q.Host = n.Host; q.Port = n.Port; f = new Fetcher(q, Off); }
                                HashSet<Key> have = new HashSet<Key>(); foreach (string u in f.Has(left[0].M.Study, left.Select(delegate(Rec r) { return of[r].Sop; }).ToList(), before)) have.Add(Fetcher.KeyOf(u)); if (Stop) return; lock (one) on(left, have); break;
                            }
                            catch (ServerAway e) { if (f != null) f.Dispose(); f = null; tries++; int n2 = 0; if (!Until(false, "The PACS does not answer: " + e.Message.TrimEnd('.') + ". Tries again.", delegate() { return ++n2 > (tries < Pacs.Nodes.Count ? 1 : 8); })) return; }
                            catch (DmException e) { lock (one) no(left, e.Message); break; }
                }
                finally { if (f != null) f.Dispose(); }
            });
        }
        // An exact copy of an image that is confirmed
        void Twins(CloneBatch b, string root, List<CFile> twins, Dictionary<Key, CFile> first, List<CFile> gone) { foreach (CFile t in twins) { CFile f; if (t.Is(CFile.Confirmed) || !first.TryGetValue(Fetcher.KeyOf(t.Sop), out f) || !f.Is(CFile.Confirmed) || !f.Sum.Equals(t.Sum)) continue; Clone.Mark(b, t, 'U', "The same as " + f.Rel, new Key()); Clone.Mark(b, t, 'K', "", CFile.Version(Win.Join(root, t.Rel))); Clone.Mark(b, t, 'V', "", new Key()); gone.Add(t); } }

        // The folder is, holds or lies in the new place, whatever it is called
        readonly ConcurrentDictionary<string, bool> inNew = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool InNew(string dir) { bool y; if (plan.To != "folder") return false; if (!inNew.TryGetValue(dir, out y)) inNew[dir] = y = Files.In(dir, plan.ToFolder) || Files.In(plan.ToFolder, dir); return y; }

        // ---- cleaning. Only what is confirmed, and only when the proof is on the disk itself
        void Remove(CloneBatch b, string root, List<CFile> l)
        {
            if (l.Count == 0) return; CloneHooks.Hit("confirmed"); while (!c.Sure(b)) { if (!Until(false, c.Problem, delegate() { return c.Sure(b); })) return; }
            foreach (CFile f in l)
            {
                if (!f.Is(CFile.Confirmed) || !f.Here) continue; string p = Win.Join(root, f.Rel); Info i; int e = Fs.Stat(p, out i); if (e == 0 && (i.Size != f.NowSize || i.Written != f.NowTime || !CFile.Version(f.Alt.Length > 0 ? f.Alt : p).Equals(f.UpKey))) { Clone.Mark(b, f, 'W', "It was changed here after it was uploaded", new Key()); continue; } if (e == 0) try { e = ground.Remove(p); } catch (DmException x) { Clone.Mark(b, f, 'W', x.Message, new Key()); continue; } if (e != 0 && e != 2 && e != 3) { Clone.Mark(b, f, 'W', "It is confirmed in the new place but could not be removed here: " + Win.Text(e), new Key()); continue; }
                if (f.Alt.Length > 0) { try { string dir = f.Alt.Length > f.Rel.Length && f.Alt.EndsWith("\\" + f.Rel, StringComparison.OrdinalIgnoreCase) ? f.Alt.Substring(0, f.Alt.Length - f.Rel.Length - 1) : Win.Parent(f.Alt); if (!InNew(dir)) { ground.Add(dir); ground.Remove(f.Alt); } } catch (DmException x) { Log.Enqueue("warn|" + x.Message); } } Clone.Mark(b, f, 'R', "", new Key()); Give(f.Size); CloneHooks.Hit("removed");
            }
        }
        // The user has said that these files may be removed although they have not been uploaded
        void Drop(CloneBatch b)
        {
            if (plan.To != "none") throw new DmException("Files that should be uploaded are only removed when they are confirmed in the new place"); if (b.Phase == Phase.Done || b.Phase == Phase.Fetching) return; UpAt = b; try { string root = Win.Join(space, b.Folder); UpSay = "Removing"; List<CFile> l; lock (b) l = b.L.Where(delegate(CFile f) { return f.Here; }).ToList(); foreach (CFile f in l) { if (!Go()) return; int e = ground.Remove(Win.Join(root, f.Rel)); if (e != 0 && e != 2 && e != 3) { Clone.Mark(b, f, 'W', Win.Text(e), new Key()); continue; } Clone.Mark(b, f, 'R', "", new Key()); Give(f.Size); } Log.Enqueue("warn|Batch " + b.Nr + " was removed from this computer without an upload, as the user asked"); c.Count(b); b.Phase = b.Left == 0 ? Phase.Done : Phase.Rest; if (b.Left == 0) ground.RemoveEmpty(root); c.Save(b); c.Sure(b); if (b.Left == 0) c.Close(b); } finally { UpAt = null; UpSay = ""; }
        }

        // ---- time left, from the slowest part
        public double LeftSeconds
        {
            get
            {
                double inB = Math.Max(0, c.Bytes - c.Sum("GotBytes")), outB = plan.To == "none" ? 0 : Math.Max(0, c.Bytes - c.Sum("UpBytes")), inF = Math.Max(0, c.Files - c.Sum("Got")), outF = plan.To == "none" ? 0 : Math.Max(0, c.Files - c.Sum("Up")); double a = In.Left(inF, inB), b = outF > 0 ? Out.Left(outF, outB) : 0; if (inF == 0) a = 0; if (a < 0 && b <= 0 || a <= 0 && b < 0) return -1; return plan.Auto ? Math.Max(a, b) : Math.Max(0, a) + Math.Max(0, b);
            }
        }
    }
}
