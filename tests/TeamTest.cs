// Help for Team.Tests.ps1
namespace Dm
{
    public static class TeamTest
    {
        [DllImport("ntdll")] static extern int NtSuspendProcess(IntPtr h); [DllImport("ntdll")] static extern int NtResumeProcess(IntPtr h);
        // A computer that hangs and comes back
        public static int Freeze(System.Diagnostics.Process p, bool on) { return on ? NtSuspendProcess(p.Handle) : NtResumeProcess(p.Handle); }
        // Who sent what according to the saved status. Returns "studies with several senders|name=images,..."
        public static string Who(string home, string target, Catalog c)
        {
            Dictionary<Key, string> by = new Dictionary<Key, string>(); using (Journal j = new Journal(Win.Join(home, "status-" + target + ".dat"))) j.Read(delegate(char op, Key k, string text, string path, long at, long z, long z2) { if (op == 'S' || op == 'D') by[k] = text; });
            Dictionary<string, HashSet<string>> st = new Dictionary<string, HashSet<string>>(); SortedDictionary<string, int> n = new SortedDictionary<string, int>(StringComparer.Ordinal); foreach (Rec r in c.Files) { string w; if (!r.Ok || r.Dup || !by.TryGetValue(r.Sop, out w)) continue; HashSet<string> h; if (!st.TryGetValue(r.M.Study, out h)) st[r.M.Study] = h = new HashSet<string>(); h.Add(w); int x; n.TryGetValue(w, out x); n[w] = x + 1; }
            return st.Values.Count(delegate(HashSet<string> h) { return h.Count > 1; }) + "|" + string.Join(",", n.Select(delegate(KeyValuePair<string, int> k) { return k.Key + "=" + k.Value; }));
        }
        // Writes down who got each batch, and why it was given back or cut. Before the start
        public static ConcurrentQueue<string> Watch(TeamSend j) { ConcurrentQueue<string> q = new ConcurrentQueue<string>(); long at = Wire.Ms; j.Trace = delegate(string s) { q.Enqueue(((Wire.Ms - at) / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " " + s); }; return q; }
        // The studies that were sent by more than one computer
        public static string[] Split(string home, string target, Catalog c)
        {
            Dictionary<Key, string> by = new Dictionary<Key, string>(); using (Journal j = new Journal(Win.Join(home, "status-" + target + ".dat"))) j.Read(delegate(char op, Key k, string text, string path, long at, long z, long z2) { if (op == 'S' || op == 'D') by[k] = text; });
            return c.Files.Where(delegate(Rec r) { return r.Ok && !r.Dup && by.ContainsKey(r.Sop); }).GroupBy(delegate(Rec r) { return r.M.Study; }).Where(delegate(IGrouping<string, Rec> g) { return g.Select(delegate(Rec r) { return by[r.Sop]; }).Distinct().Count() > 1; }).Select(delegate(IGrouping<string, Rec> g) { return g.Key; }).ToArray();
        }
        public static int AskBack(TeamSend j) { return j.AskBack(); }
        public static void Most(int images) { Wire.MostImages = images; }
        // Corrected copies with a checksum. The text makes a second correction different from the first
        // Had the lost computer begun to send corrected images of this batch? Before the first one leaves, the Sender writes a mark on its own disk
        public static bool Began(string at, string id)
        {
            bool r = false; string d = Directory.GetDirectories(at, id, SearchOption.AllDirectories).FirstOrDefault(); if (d == null) return false; string c = Path.Combine(at, "look.dat"); File.Copy(Path.Combine(d, "status-x.dat"), c, true);
            using (Journal j = new Journal(c)) j.Read(delegate(char op, Key k, string text, string path, long a, long z, long z2) { if (text == "Corrected images are being sent") r = true; }); File.Delete(c); return r;
        }
        // The original itself was corrected and has now this content
        public static void Over(State st, Rec r) { Hash64 h = new Hash64(); byte[] b = File.ReadAllBytes(r.Path); h.Add(b, 0, b.Length); st.Overwritten(r, r.Size, r.Time, h.Value); }
        public static void Correct(State st, Rec r, string from, string copies, string text)
        {
            string to = copies + r.Path.Substring(from.Length); Directory.CreateDirectory(Path.GetDirectoryName(to)); byte[] b = File.ReadAllBytes(r.Path); for (int i = 0; i < text.Length; i++) b[b.Length - 200 + i] = (byte)text[i]; File.WriteAllBytes(to, b); Hash64 h = new Hash64(); h.Add(b, 0, b.Length); st.Edited(r, copies, to, h.Value, false);
        }
        // A computer that was lost tells that it had sent the image. The place in the batch is not known here, so all are tried. Only the right one is believed
        public static void Proof(string file, string version, string jobName, State st, Rec r)
        {
            Key job = Key.New(); job.Add(jobName.ToUpperInvariant()); string id = Path.GetFileName(file); Pen p = Wire.Begin('R', version); p.Key(job); p.Str(id.Substring(2, id.Length - 6)); for (int i = 0; i < 2000; i++) { p.Byte('S'); p.Var((ulong)i); p.Key(r.Sop); p.Var((ulong)r.Size); p.Long((ulong)r.Time); p.Byte(1); p.Long(st.SumOf(r)); }
            p.Close(); using (FileStream f = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) f.Write(p.B, 0, p.N);
        }
        // What the answers in the shared folder say is sent: image|computer
        public static string[] Told(string folder)
        {
            List<string> l = new List<string>(); int er; foreach (string d in Directory.GetDirectories(Path.Combine(folder, Wire.Sub), "c-*"))
            {
                Slip me = Wire.Fetch(Path.Combine(d, "me.dat"), 'C', 1 << 20, out er); if (me == null) continue; string name = me.Str(200);
                foreach (string f in Directory.GetFiles(d, "r-*.dat")) { long at = 0, was; do { was = at; foreach (Slip s in Wire.More(f, 'R', ref at, out er)) { s.Key(); s.Str(18); while (s.More) { char w = (char)s.Byte(); if (w == 'E') continue; s.Int(2000000); if (w == 'R') continue; Key k = s.Key(); s.Num(long.MaxValue); s.Long(); s.Byte(); s.Long(); if (w == 'S') l.Add(k + "|" + name); else if (w != 'K' && w != 'P') s.Str(4000); } } } while (at != was); }
            }
            return l.ToArray();
        }
        // How many of them the status says that somebody else sent, or nobody
        public static int NotUsed(string home, string target, string[] told)
        {
            Dictionary<string, string> by = new Dictionary<string, string>(); using (Journal j = new Journal(Win.Join(home, "status-" + target + ".dat"))) j.Read(delegate(char op, Key k, string text, string path, long at, long z, long z2) { if (op == 'S' || op == 'D') by[k.ToString()] = text; });
            return told.Count(delegate(string s) { int i = s.IndexOf('|'); string w; return !by.TryGetValue(s.Substring(0, i), out w) || w != s.Substring(i + 1); });
        }
        public static int Sent(Catalog c) { int n = 0; foreach (Rec r in c.Files) if (r.Ok && !r.Dup && r.Sent) n++; return n; }
        // Messages that the program would never write itself. The check numbers are right, so only the content can be refused
        public static void Hostile(string file, string how, string version, string epoch, Catalog c, string jobName)
        {
            Key job = Key.New(); job.Add(jobName.ToUpperInvariant()); string id = Path.GetFileName(file); id = id.Length > 8 ? id.Substring(2, id.Length - 6) : ""; Rec r = c.Files.First(delegate(Rec x) { return x.Ok; }); string dir = "", name = r.Name; int n = 1;
            if (how == "dots") dir = "..\\..\\secret"; if (how == "drive") dir = "C:\\Windows"; if (how == "slash") name = "..\\x.dcm"; if (how == "share") dir = "\\\\other\\share"; if (how == "stream") name = "a.dcm:x"; if (how == "many") n = 1999999999;
            Pen p = Wire.Begin(how.StartsWith("r-") ? 'R' : 'B', version); p.Key(job); p.Str(id);
            if (how == "r-lie") { p.Byte('S'); p.Var(1UL << 40); } else if (how == "r-index") { p.Byte('S'); p.Var(1999999); p.Key(r.Sop); p.Var((ulong)r.Size); p.Long((ulong)r.Time); p.Byte(0); p.Long(0); } else if (how == "r-other") { p.Byte('S'); p.Var(0); Key k = r.Sop; k.A ^= 5; p.Key(k); p.Var(1); p.Long(1); p.Byte(0); p.Long(0); }
            // the right image, but another corrected copy than the one that was asked for
            else if (how == "r-copy") { for (int i = 0; i < 40; i++) foreach (Rec y in c.Files.Take(200)) { p.Byte('S'); p.Var((ulong)i); p.Key(y.Sop); p.Var((ulong)y.Size); p.Long((ulong)y.Time); p.Byte(1); p.Long(77); } }
            else { p.Byte(0); p.Var(1); p.Byte(how == "root" ? 7 : 0); p.Str(dir); p.Var(1); p.Str("X"); p.Str("1.2"); p.Str("1.2.3"); p.Str("1.2.840.10008.1.2.1"); p.Var((ulong)n); p.Byte(1); p.Var(0); p.Var(0); p.Str(name); p.Key(r.Sop); p.Var((ulong)r.Size); p.Long((ulong)r.Time); }
            p.Close(); File.WriteAllBytes(file, p.B.Take(p.N).ToArray());
        }
        // Would the reader take it? "" or what it says
        public static string Reads(string file) { int er; Slip s = Wire.Fetch(file, 'B', 64 << 20, out er); if (s == null) return "damaged"; try { Sheet.Read(s, 2); return ""; } catch (Exception e) { return e.GetType().Name; } }
        public static bool Name(string dir, string name) { return Wire.GoodDir(dir) && Wire.GoodName(name); }
        // What the main computer has allowed at each moment: the sum of what everybody may use
        public static string Allowed(Team t) { lock (t.Gate) { double r = 0; int c = 0; foreach (Computer x in t.Computers) if (!x.Lost) { r += x.Most(delegate(Grant g) { return g.Rate; }); c += (int)Math.Min(1e6, x.Most(delegate(Grant g) { return g.Conn.Length > 0 ? g.Conn[0] : 0; })); } return r.ToString("0.0", CultureInfo.InvariantCulture) + "|" + c; } }
    }
}
