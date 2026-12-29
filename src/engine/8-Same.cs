namespace Dm
{
    // ---------------------------------------------------------------- files with the same image ID and different content: what the user has chosen
    // What a file of such a group is. Given to the catalogue every time it is counted
    sealed class Role
    {
        public int What; public string Why; public bool Copied;   // What: 0 has the ID, 1 is the same file as that one, 2 is not used
        public void Give(Rec r)
        {
            if (What == 2) { r.Change(15 << 8 | 2 | Rec.Counted | Rec.Skips | Rec.Copied, (int)Kind.Clash << 8 | Rec.Counted | Rec.Skips | (Copied ? Rec.Copied : 0)); r.Why = Why; return; }
            if (r.Kind == Kind.Clash) { r.Why = null; r.Kind = Kind.Ok; } if (What == 1) r.Change(2 | Rec.Same | Rec.Counted, 2 | Rec.Same | Rec.Counted); else r.Change(2 | Rec.Same | Rec.Counted | Rec.Twins | Rec.Chosen, Rec.Counted | Rec.Twins | Rec.Chosen);
        }
    }
    // One file as it was when the user chose. Copy: its copy with the new ID Uid
    sealed class PickFile { public string Path = "", Uid = "", Copy = ""; public long Size, Time; public ulong Sum; public Key New { get { return Choices.KeyOf(Uid); } } }
    // How: one, all or none. Main: the number of the file that has the ID
    sealed class SameId { public Key K; public string How; public int Main; public readonly List<PickFile> Files = new List<PickFile>(); }

    public static class SameWhy {
        // Does this file wait for a choice? Also when a choice was made for files that are not the same any more
        public static bool Waits(Rec r) { return r.Kind == Kind.Clash && (!r.Decided || r.Why == NewWhy || r.Why == LostWhy || r.Why == CopyWhy || r.Why == GoneWhy); }
        public const string NoneWhy = "You chose to send none of the images with this ID", OtherWhy = "Another content has already been sent with this ID. Choose which one to send", NewWhy = "This file is new or changed since you chose. Choose again", LostWhy = "The file that you chose is missing or changed. Choose again", CopyWhy = "The copy with a new image ID is missing. Choose again", GoneWhy = "The file that this copy was made from is missing or changed. Choose again"; }
    // The choices, saved beside the catalogue. A file that is new or changed since the choice is never sent: the user is asked again.
    // It is written twice, so a damaged list can be read from its copy (.bak). Without any list the catalogue still knows what was held, and no copy with a new ID is used
    sealed class Choices
    {
        internal const string Name = "same-id.txt";
        public readonly Dictionary<Key, SameId> All = new Dictionary<Key, SameId>(); public string Folder = "", Problem = ""; string home = "";
        Dictionary<string, PickFile> copies; readonly object gate = new object();
        public static Key KeyOf(string uid) { if (uid.Length == 0) return new Key(); byte[] b = Encoding.ASCII.GetBytes(uid); Key k = Key.New(); k.Add(b, 0, b.Length); return k; }
        public static Choices Load(string home)
        {
            Choices c = new Choices(); c.home = home ?? ""; if (c.home.Length == 0) return c; string f = Win.Join(home, Name); bool one = File.Exists(f), two = File.Exists(f + ".bak"); if (!one && !two) return c;
            if (one && c.Read(f)) return c; c.Clear(); if (two && c.Read(f + ".bak")) { c.Problem = "The list of choices for images with the same ID was damaged. Its copy is used"; return c; }
            c.Clear(); c.Problem = "The choices for images with the same ID could not be read. Choose again"; return c;
        }
        void Clear() { All.Clear(); Folder = ""; copies = null; }
        static string Sum(string s) { byte[] b = Encoding.UTF8.GetBytes(s); Hash64 h = new Hash64(); h.Add(b, 0, b.Length); return h.Value.ToString("x16"); }
        // A name in Windows never has a tab or a new line, so the lines are simple
        bool Read(string file)
        {
            try
            {
                string s = File.ReadAllText(file, Encoding.UTF8); int at = s.LastIndexOf("end\t", StringComparison.Ordinal); if (at < 0 || s.Substring(at).Trim() != "end\t" + Sum(s.Substring(0, at))) return false; SameId p = null;
                foreach (string l in s.Substring(0, at).Split('\n'))
                {
                    string[] v = l.Split('\t'); if (v[0] == "folder") Folder = v[1]; else if (v[0] == "id") { p = new SameId(); p.K = Key.Parse(v[1]); p.How = v[2]; p.Main = int.Parse(v[3], CultureInfo.InvariantCulture); All[p.K] = p; }
                    else if (v[0] == "file") { PickFile x = new PickFile(); x.Size = long.Parse(v[1], CultureInfo.InvariantCulture); x.Time = long.Parse(v[2], CultureInfo.InvariantCulture); x.Sum = ulong.Parse(v[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture); x.Path = v[4]; x.Uid = v[5]; x.Copy = v[6]; p.Files.Add(x); }
                }
                return true;
            }
            catch (Exception) { return false; }
        }
        public void Save()
        {
            StringBuilder s = new StringBuilder("DICOM Migrator, images with the same ID\n"); s.Append("folder\t").Append(Folder).Append('\n');
            foreach (SameId p in All.Values) { s.Append("id\t").Append(p.K.ToString()).Append('\t').Append(p.How).Append('\t').Append(p.Main).Append('\n'); foreach (PickFile x in p.Files) s.Append("file\t").Append(x.Size).Append('\t').Append(x.Time).Append('\t').Append(x.Sum.ToString("x16")).Append('\t').Append(x.Path).Append('\t').Append(x.Uid).Append('\t').Append(x.Copy).Append('\n'); }
            string t = s.ToString(), f = Win.Join(home, Name); byte[] b = Encoding.UTF8.GetBytes(t + "end\t" + Sum(t) + "\n"); foreach (string to in new string[] { f, f + ".bak" }) { using (FileStream o = new FileStream(to + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None)) { o.Write(b, 0, b.Length); o.Flush(true); } Win.Move(to + ".tmp", to, true); } copies = null;
        }
        internal static void Put(string home, string folder, List<SameId> l) { Choices c = new Choices(); c.home = home; c.Folder = folder; foreach (SameId p in l) c.All[p.K] = p; c.Save(); }
        // ---- the copies with new IDs
        Dictionary<string, PickFile> Copies { get { lock (gate) { if (copies == null) { Dictionary<string, PickFile> d = new Dictionary<string, PickFile>(StringComparer.OrdinalIgnoreCase); foreach (SameId p in All.Values) foreach (PickFile x in p.Files) if (x.Copy.Length > 0) d[x.Copy] = x; copies = d; } return copies; } } }
        public bool Inside(string dir) { return Folder.Length > 0 && (string.Equals(dir, Folder, StringComparison.OrdinalIgnoreCase) || Win.Inside(dir, Folder)); }
        public bool Uses(string path) { return Copies.ContainsKey(path); }
        // Copies that are on the disk but not in the catalogue, for example after a crash
        public List<Rec> Missing(Catalog c)
        {
            List<Rec> o = new List<Rec>(); if (Copies.Count == 0) return o; HashSet<Key> have = new HashSet<Key>(); Dictionary<string, Rec> of = new Dictionary<string, Rec>(StringComparer.OrdinalIgnoreCase); foreach (Rec r in c.Files) { if (!r.Image) continue; if (All.ContainsKey(r.Sop)) of[r.Path] = r; have.Add(r.Sop); }
            HashSet<Key> did = new HashSet<Key>(); foreach (SameId p in All.Values) foreach (PickFile x in p.Files)
            {
                if (x.Copy.Length == 0 || have.Contains(x.New) || !did.Add(x.New)) continue; Info i; Rec a; if (!of.TryGetValue(x.Path, out a) || a.M == null || Fs.Stat(x.Copy, out i) != 0) continue; Head h = new Head(); if (h.Load(x.Copy) != Kind.Ok || !Scanner.SopOf(h).Equals(x.New)) continue;
                Rec n = new Rec(); n.Dir = Win.Parent(x.Copy); n.Name = x.Copy.Substring(x.Copy.LastIndexOf('\\') + 1); n.Size = i.Size; n.Time = i.Written; n.M = a.M; n.Sop = x.New; n.F = (byte)(a.F & 1); n.Kind = Kind.Ok; n.Change(Rec.Whole, Rec.Whole); o.Add(n);
            }
            return o;
        }
        // The files of every group. Files that only have a new place are known by their size and time
        PickFile Of(SameId p, Rec r, State st)
        {
            string path = r.Path; PickFile same = null; foreach (PickFile x in p.Files) if (string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)) { if (x.Size == r.Size && x.Time == r.Time || st != null && st.Wrote(r)) return x; if (r.Mend) break; return null; } else if (x.Size == r.Size && x.Time == r.Time) { if (same != null && same.Sum != x.Sum) return null; same = x; }
            // Repaired since the choice, and only the header or the name is new: it is still the same image. A repair that changed tags or the picture is asked about again
            string from; long print; if (same == null && st != null && r.Mend && !r.Is(Rec.Altered) && st.Fixes.Source(r, out from, out print)) foreach (PickFile x in p.Files) if (string.Equals(x.Path, from, StringComparison.OrdinalIgnoreCase) && State.Print(x.Size, x.Time) == print) return x; return same;
        }
        public Dictionary<Rec, Role> Roles(Catalog c, State st)
        {
            if (Folder.Length > 0) { Folder last = null; bool mine = false; int n = 0; foreach (Rec r in c.Files) { if (r.D != last) { last = r.D; mine = Inside(last.Path); } if (mine && !Uses(r.Path)) n++; } if (n > 0) c.Files = c.Files.FindAll(delegate(Rec r) { return !Inside(r.Dir) || Uses(r.Path); }); }
            if (All.Count == 0) return null; Dictionary<Key, List<Rec>> by = new Dictionary<Key, List<Rec>>(); HashSet<Key> want = new HashSet<Key>(), have = new HashSet<Key>(); foreach (PickFile x in Copies.Values) want.Add(x.New); List<Rec> made = new List<Rec>(); HashSet<Key> live = new HashSet<Key>();
            foreach (Rec r in c.Files) { if (!r.Image) continue; if (All.ContainsKey(r.Sop)) { List<Rec> l; if (!by.TryGetValue(r.Sop, out l)) by[r.Sop] = l = new List<Rec>(); l.Add(r); } else if (want.Contains(r.Sop)) { have.Add(r.Sop); if (r.Mend || Uses(r.Path)) made.Add(r); } }
            Dictionary<Rec, Role> o = new Dictionary<Rec, Role>(); foreach (KeyValuePair<Key, List<Rec>> g in by)
            {
                SameId p = All[g.Key]; foreach (Rec r in g.Value) { PickFile y = Of(p, r, st); if (y != null && y.Copy.Length > 0) live.Add(y.New); } PickFile main = p.Main >= 0 && p.Main < p.Files.Count ? p.Files[p.Main] : null; Rec best = null; PickFile[] f = new PickFile[g.Value.Count]; for (int i = 0; i < f.Length; i++) { f[i] = Of(p, g.Value[i], st); if (p.How == "none" || main == null || f[i] == null || f[i] != main && (main.Sum == 0 || f[i].Sum != main.Sum)) continue; if (best == null || f[i] == main) best = g.Value[i]; }
                for (int i = 0; i < f.Length; i++)
                {
                    Rec r = g.Value[i]; Role x = new Role(); o[r] = x; if (r == best) continue; x.What = 2; if (p.How == "none") x.Why = SameWhy.NoneWhy; else if (f[i] == null) x.Why = SameWhy.NewWhy; else if (best == null) x.Why = SameWhy.LostWhy; else if (f[i] == main || main.Sum != 0 && f[i].Sum == main.Sum) x.What = 1;
                    else if (p.How == "one") x.Why = "You chose to send another image with this ID: " + best.Path; else if (f[i].Copy.Length > 0 && have.Contains(f[i].New)) { x.Why = "Is sent as a copy with a new image ID: " + f[i].Copy; x.Copied = true; } else x.Why = SameWhy.CopyWhy;
                }
            }
            // A copy whose file is not there any more, for example because its repair was taken back, is not sent. One that is in the PACS already stays as it is
            foreach (Rec r in made) if (!live.Contains(r.Sop) && !(st != null && st.SentAs(r))) { Role x = new Role(); x.What = 2; x.Why = SameWhy.GoneWhy; o[r] = x; }
            return o;
        }
    }

    // What the user wants for one group. How: one, all, none or undo. Main: the file that has the ID, or null and a rule: new, old, big, tags, sent
    public sealed class Want { public Key K; public string How = "one", Rule = "sent"; public Rec Main; public Want() { } public Want(Rec any, string how, Rec main, string rule) { K = any.Sop; How = how; Main = main; Rule = rule; }
        // One rule for all ticked groups. fresh: without the groups that already have an image in the PACS
        public static List<Want> Many(PickList l, State st, string how, string rule, bool fresh) { List<Want> o = new List<Want>(); foreach (FileGroup g in l.ChosenGroups()) { bool sent = false; if (fresh && st != null) for (int i = g.From; i < g.From + g.N && !sent; i++) sent = st.SentAs(l.Files[i]); if (!sent) o.Add(new Want(l.Files[g.From], how, null, rule)); } return o; } }

    // Carries out the choices. Originals are only read. Copies with new IDs are complete and on the disk before anything else is changed
    public sealed class PickJob : FileJob
    {
        readonly Catalog c; readonly State st; readonly List<Want> want; string folder; readonly Fixes f; public Catalog Result; public int Groups, Copies, Waits;
        // folder: where copies with new IDs are saved. f: the saved corrections, or null
        public PickJob(Catalog c, State st, List<Want> want, string folder, Fixes f) { this.c = c; this.st = st; this.want = want; this.folder = folder; this.f = f; Title = "Images with the same ID"; }
        sealed class Look { public Rec R; public ulong Sum; public byte[] Sha; public int Tags; public string Bad = "", Sop = ""; }
        protected override void Run()
        {
            Choices now = Choices.Load(c.Home); if (now.Folder.Length > 0 && now.All.Values.Any(delegate(SameId p) { return p.Files.Exists(delegate(PickFile x) { return x.Copy.Length > 0; }); })) folder = now.Folder; Outside(c.Root, folder); Win.ForgetFolders(); Dictionary<Key, List<Look>> by = new Dictionary<Key, List<Look>>(); foreach (Want w in want) by[w.K] = new List<Look>(); foreach (Rec r in c.Files) { List<Look> l; if (r.Image && by.TryGetValue(r.Sop, out l)) { Look x = new Look(); x.R = r; l.Add(x); } }
            List<Look> all = new List<Look>(); foreach (Want w in want) if (w.How != "undo" && w.How != "none") all.AddRange(by[w.K]); Total = all.Count + want.Count; Now = "Reading the files"; Watch(c.Root); Room room = new Room(this, folder); int next = -1;
            All(Math.Min(8, Speed.Max), delegate(int i) { using (Tray t = new Tray()) while (Hold()) { int k = Interlocked.Increment(ref next); if (k >= all.Count) return; Look x = all[k]; if (Try(x.R.Path, t, delegate() { Read(x, t); })) Interlocked.Increment(ref Done); if (x.Sum == 0 && x.Bad.Length == 0) x.Bad = "it could not be read"; } }); if (Stop) return;
            List<string> gone = new List<string>(); List<SameId> made = new List<SameId>(); List<Rec> hold = new List<Rec>(), swap = new List<Rec>(); List<Key> undo = new List<Key>();
            HashSet<Key> taken = new HashSet<Key>(); foreach (Rec r in c.Files) if (r.Image) taken.Add(r.Sop); Dictionary<Key, string> mine = new Dictionary<Key, string>(); foreach (SameId p in now.All.Values) foreach (PickFile x in p.Files) if (x.Copy.Length > 0) mine[x.New] = x.Copy;
            using (Tray t = new Tray()) foreach (Want w in want)
            {
                if (!Hold()) return; List<Look> l = by[w.K]; SameId was; now.All.TryGetValue(w.K, out was); SameId p = null; bool ok = l.Count > 0; string name = l.Count > 0 ? l[0].R.Path : "";
                if (ok && !Try(name, t, delegate() { p = w.How == "undo" ? null : Make(w, l, t, room, taken, mine); ok = true; })) return; if (w.How != "undo" && p == null) { Done++; continue; }
                Rec before = null; foreach (Look x in l) if (x.R.Ok && !x.R.Dup) before = x.R;
                if (p == null) undo.Add(w.K); else { made.Add(p); Rec main = p.Main < 0 ? null : l[p.Main].R; if (main != null && !Known(was, before, p, l)) swap.Add(before ?? main); else if (main != null && before == null) swap.Add(main); }
                if (was != null) foreach (PickFile x in was.Files) if (x.Copy.Length > 0 && (p == null || !p.Files.Exists(delegate(PickFile y) { return string.Equals(y.Copy, x.Copy, StringComparison.OrdinalIgnoreCase); }))) gone.Add(x.Copy); Groups++; Done++;
            }
            if (made.Count == 0 && undo.Count == 0) return; Now = "Saving"; string no = "Nothing was changed, because the list of corrections cannot be saved. ";
            foreach (Rec r in swap) st.Hold(r); if (!st.Safe()) throw new DmException(no + st.Problem); foreach (Rec r in swap) st.Swap(r); if (!st.Safe()) throw new DmException(no + st.Problem);
            foreach (SameId p in made) now.All[p.K] = p; foreach (Key k in undo) now.All.Remove(k); now.Folder = folder; now.Save();
            // From here on the choice counts, also after a crash
            HashSet<Key> un = new HashSet<Key>(undo); foreach (Rec r in c.Files) if (un.Contains(r.Sop) && r.Kind == Kind.Clash) r.Why = "";
            c.Picks = now; List<Rec> more = now.Missing(c); Result = c.With(null, more, st); List<Rec> look = new List<Rec>(more); Now = "Checking corrections";
            HashSet<Key> turned = new HashSet<Key>(); foreach (Rec r in swap) turned.Add(r.Sop); foreach (Rec r in Result.Files) if (r.Ok && !r.Dup && turned.Contains(r.Sop)) look.Add(r);
            Dictionary<string, ulong> sums = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase); foreach (SameId p in made) foreach (PickFile x in p.Files) if (x.Copy.Length > 0) sums[x.Copy] = 0; foreach (Rec r in Result.Files) if (r.Ok && sums.ContainsKey(r.Path) && st.SumOf(r) == 0) { int e; ulong s; using (SafeFileHandle h = Win.OpenRead(r.Path, out e)) s = h.IsInvalid ? 0 : Fs.Hash(h, new byte[1 << 18]); if (s != 0) st.Overwritten(r, r.Size, r.Time, s); }
            if (f != null && look.Count > 0) Inner.Run(this, EditJob.FindNeed(look, f.Rules, f.Clinic, c.Root, st)); if (Error.Length == 0) foreach (Rec r in look) st.Free(r); foreach (Rec r in look) if (r.Need) Waits++;
            if (!st.Safe()) throw new DmException("The list of corrections cannot be saved. " + st.Problem);
            // Copies that nobody uses any more. The originals are still there, so they can be made again
            foreach (string g in gone) if (Win.Inside(g, folder) && !now.Uses(g)) Win.Delete(g); Copies = made.Sum(delegate(SameId p) { return p.Files.Count(delegate(PickFile x) { return x.Copy.Length > 0; }); });
        }
        // Did the file that gets the ID have it already, with the same content?
        static bool Known(SameId was, Rec before, SameId p, List<Look> l)
        {
            if (before == null) return was != null && was.How != "none" && was.Main >= 0 && was.Files[was.Main].Sum == p.Files[p.Main].Sum; foreach (Look x in l) if (x.R == before) return x.Sum != 0 && x.Sum == p.Files[p.Main].Sum; return false;
        }
        void Read(Look x, Tray t)
        {
            int e; using (SafeFileHandle s = Win.OpenRead(x.R.Path, out e)) using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                if (s.IsInvalid) throw new DmException(Win.Text(e)); Info i; if (!Fs.Get(s, out i) || i.Size != x.R.Size || i.Written != x.R.Time) { x.Bad = "it has changed since the scan"; throw new DmException("The file has changed since the scan"); } Head h = t.H; if (h.Load(s) != Kind.Ok) throw new DmException(h.Why); if (!Scanner.SopOf(h).Equals(x.R.Sop)) throw new DmException("The file has changed since the scan"); x.Tags = h.Count; x.Sop = h.Str(0x00080018);
                Hash64 a = new Hash64(); Win.Seek(s, 0); int n; while ((n = Win.Read(s, t.Buf, 0, t.Buf.Length)) > 0) { if (Stop) throw new Halt(); a.Add(t.Buf, 0, n); sha.TransformBlock(t.Buf, 0, n, null, 0); Interlocked.Add(ref Bytes, n); } sha.TransformFinalBlock(new byte[0], 0, 0); x.Sha = sha.Hash; x.Sum = a.Value;
            }
        }
        // The file that the rule points to. The first one wins when several are alike
        int Best(Want w, List<Look> l)
        {
            if (w.Main != null) return l.FindIndex(delegate(Look x) { return x.R == w.Main; }); int b = -1; for (int i = 0; i < l.Count; i++) { if (l[i].Sum == 0) continue; if (b < 0) { b = i; continue; } Rec r = l[i].R, o = l[b].R; if (w.Rule == "new" ? r.Time > o.Time : w.Rule == "old" ? r.Time < o.Time : w.Rule == "big" ? r.Size > o.Size : w.Rule == "tags" ? l[i].Tags > l[b].Tags : r.Ok && !r.Dup && !(o.Ok && !o.Dup)) b = i; }
            if (w.Rule == "sent") for (int i = 0; i < l.Count; i++) if (l[i].Sum != 0 && l[i].R.Ok && l[i].R.Sent && !l[i].R.Dup) return i; return b;
        }
        SameId Make(Want w, List<Look> l, Tray t, Room room, HashSet<Key> taken, Dictionary<Key, string> mine)
        {
            SameId p = new SameId(); p.K = w.K; p.How = w.How; p.Main = w.How == "none" ? -1 : Best(w, l); if (w.How != "none") { if (p.Main < 0 || l[p.Main].Sum == 0) throw new DmException("Nothing was chosen for this ID, because the file cannot be read"); }
            if (w.How == "all") foreach (Look x in l) if (x.Sum == 0) throw new DmException("Nothing was chosen for this ID, because " + x.Bad + ": " + x.R.Path);
            foreach (Look x in l) { PickFile n = new PickFile(); n.Path = x.R.Path; n.Size = x.R.Size; n.Time = x.R.Time; n.Sum = x.Sum; p.Files.Add(n); } if (w.How != "all") return p;
            for (int i = 0; i < l.Count; i++)
            {
                if (l[i].Sum == l[p.Main].Sum) continue; int twin = p.Files.FindIndex(delegate(PickFile y) { return y.Sum == p.Files[i].Sum; }); if (twin < i) { p.Files[i].Uid = p.Files[twin].Uid; p.Files[i].Copy = p.Files[twin].Copy; continue; }
                string uid = NewUid(l[i].Sop, l[i].Sha); Key k = Choices.KeyOf(uid); if (taken.Contains(k) && !mine.ContainsKey(k)) throw new DmException("Another file already has the new ID " + uid); p.Files[i].Uid = uid; p.Files[i].Copy = Copy(l[i], uid, t, room); taken.Add(k); mine[k] = p.Files[i].Copy;
            }
            return p;
        }
        // The same file always gets the same new ID, so a PACS never gets it twice
        public static string NewUid(string sop, byte[] sha)
        {
            byte[] a = Encoding.ASCII.GetBytes(sop + "|"), b = new byte[a.Length + sha.Length]; a.CopyTo(b, 0); sha.CopyTo(b, a.Length); byte[] h; using (System.Security.Cryptography.SHA256 s = System.Security.Cryptography.SHA256.Create()) h = s.ComputeHash(b); h[6] = (byte)(h[6] & 15 | 0x80); h[8] = (byte)(h[8] & 63 | 0x80);
            StringBuilder o = new StringBuilder(); uint[] d = new uint[4]; for (int i = 0; i < 4; i++) d[i] = (uint)(h[4 * i] << 24 | h[4 * i + 1] << 16 | h[4 * i + 2] << 8 | h[4 * i + 3]); while ((d[0] | d[1] | d[2] | d[3]) != 0) { ulong rest = 0; for (int i = 0; i < 4; i++) { ulong v = rest << 32 | d[i]; d[i] = (uint)(v / 10); rest = v % 10; } o.Insert(0, (char)('0' + (int)rest)); } return "2.25." + o;
        }
        // The header with another ID. Everything else in it is copied as it is. A header without the ID gets it, because the standard says that it must be there
        static byte[] Header(Head h, string uid)
        {
            MemoryStream o = new MemoryStream(); byte[] v = Encoding.ASCII.GetBytes(uid + (uid.Length % 2 == 1 ? "\0" : "")), id = new byte[] { 2, 0, 3, 0, 85, 73, (byte)v.Length, 0 }.Concat(v).ToArray(); bool put = false; int first = h.DataStart;
            for (int i = 0; i < h.Count && h.E[i].Pos < h.DataStart; i++) { El e = h.E[i]; if (e.Pos < first) first = e.Pos; if (e.Tag == 0x00020000) continue; if (e.Tag >= 0x00020003 && !put) { put = true; o.Write(id, 0, id.Length); } if (e.Tag != 0x00020003) o.Write(h.B, e.Pos, e.End - e.Pos); } if (!put && o.Length > 0) o.Write(id, 0, id.Length);
            MemoryStream a = new MemoryStream(); a.Write(h.B, 0, first); if (o.Length > 0) { a.Write(new byte[] { 2, 0, 0, 0, 85, 76, 4, 0 }, 0, 8); a.Write(BitConverter.GetBytes((uint)o.Length), 0, 4); o.WriteTo(a); } return a.ToArray();
        }
        string Copy(Look x, string uid, Tray t, Room room)
        {
            int e; string dst = Win.Join(folder, EditJob.Rel(c.Root, x.R.Path)); Head h = t.H; Info i; using (SafeFileHandle s = Win.OpenRead(x.R.Path, out e))
            {
                if (s.IsInvalid) throw new DmException(Win.Text(e)); if (h.Load(s) != Kind.Ok) throw new DmException(h.Why); if (h.Deflated) throw new DmException("The whole file is compressed, so it cannot get a new ID. Choose one of the images instead"); if (!Fs.Get(s, out i) || i.Size != x.R.Size || i.Written != x.R.Time) throw new DmException("The file has changed since the scan");
                List<Change> ch = new List<Change>(); Change n = new Change(); n.Tag = 0x00080018; n.Old = x.Sop; n.New = uid; ch.Add(n); byte[] head = Editor.Build(h, ch), top = Header(h, uid); long body = Editor.BodyStart(h), size = top.Length + head.Length - h.DataStart + h.FileLen - body; room.Take(size); Win.MakeDir(Win.Parent(dst));
                using (NewFile w = new NewFile(Fs.Tmp(dst, ".dmtmp"), size))
                {
                    w.Hash = new Hash64(); w.Write(top, top.Length); byte[] rest = new byte[head.Length - h.DataStart]; Buffer.BlockCopy(head, h.DataStart, rest, 0, rest.Length); w.Write(rest, rest.Length); Win.Seek(s, body); long at = body; while (at < h.FileLen) { int k = Win.Read(s, t.Buf, 0, (int)Math.Min(t.Buf.Length, h.FileLen - at)); if (k == 0) throw new DmException("The file was changed by another program"); w.Write(t.Buf, k); at += k; }
                    // Read back: the new ID is there, everything else is as it was, and the image is the same
                    Head q = t.Chk; Win.Seek(w.H, 0); if (Win.Size(w.H) != size || q.Load(w.H) != Kind.Ok || q.CheckEnd(w.H) != Kind.Ok) throw new DmException("The check of the new file failed"); if (!Scanner.SopOf(q).Equals(Choices.KeyOf(uid)) || h.HasMeta && q.Str(0x00020003) != uid || q.Ts != h.Ts || q.PixelLen != h.PixelLen || q.Str(0x0020000D) != h.Str(0x0020000D) || q.Str(0x0020000E) != h.Str(0x0020000E) || Fs.Hash(w.H, t.Buf) != w.Hash.Value || !Fs.Equal(s, body, w.H, size - (h.FileLen - body), h.FileLen - body, t.Buf)) throw new DmException("The check of the new file failed");
                    w.Basic(i, true); Win.Flush(w.H); for (int nr = 1; ; nr++) { string to = Fs.NumberedPath(dst, nr); if (w.TryName(to, false)) return to; using (SafeFileHandle o = Win.OpenRead(to, out e)) if (!o.IsInvalid && Fs.Equal(w.H, o, t.Buf)) return to; }
                }
            }
        }
    }
}