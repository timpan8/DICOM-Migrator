namespace Dm
{
    // Where a value comes from: what the scan remembers, or a file that has been read. C: what the scan says about the clinic, also when a corrected copy is read
    struct Tagged { public Meta M, C; public Head H; public string Get(uint t) { return (H != null ? H.Str(t) : (M == null ? "" : M.Get(t))) ?? ""; } }

    // One folder level, or one part of a file name. Written as a name from the table below, as the number of a tag (0010,2297), or as = and a text
    sealed class Piece
    {
        public readonly string Key; readonly string text, what; readonly uint tag; readonly bool date;
        public bool Who, Clinic, Ae, Number, Day; public uint[] Tags = new uint[0];   // Who: tells patients apart, so two values must never become the same folder. Day: made from the study date
        public Piece(string l)
        {
            Key = l; what = SortPlan.Show(l); if (l.StartsWith("=", StringComparison.Ordinal)) { text = SortPlan.Plain(l.Substring(1)); return; }
            switch (l)
            {
                case "Clinic": Clinic = true; tag = 0x00080080; break; case "AE title": Ae = true; tag = 0x00080080; break; case "Patient ID": Who = true; tag = 0x00100020; break; case "Patient": Who = true; tag = 0x00100020; Tags = new uint[] { 0x00100010, tag }; break;
                case "Owner": Who = true; tag = 0x00102297; break; case "Referring vet": tag = 0x00080090; break; case "Study date": case "Year": case "Year and month": Day = true; tag = 0x00080020; break; case "Modality": tag = 0x00080060; break;
                case "Study": tag = 0x0020000D; break; case "Series": tag = 0x0020000E; break; case "Study description": tag = 0x00081030; break; case "Series description": tag = 0x0008103E; break; case "Station": tag = 0x00081010; break; case "Accession number": tag = 0x00080050; break;
                case "Series number": tag = 0x00200011; break; case "Image number": tag = 0x00200013; break; case "Image ID": tag = 0x00080018; break; case "Number": Number = true; return;
                default: tag = Dm.Tags.Parse(l); if (tag == 0) throw new DmException("Not a folder level: " + l); date = Dm.Tags.Vr(tag) == "DA"; Who = tag >> 16 == 0x0010 && !date; break;
            }
            if (Tags.Length == 0) Tags = new uint[] { tag };
        }
        // Not remembered by the scan
        public bool FromFile { get { foreach (uint t in Tags) if (Array.IndexOf(Meta.T, t) < 0) return true; return false; } }
        static string Iso(string v) { if (v.Length == 10 && v[4] == '.' && v[7] == '.') v = v.Replace(".", ""); foreach (char c in v) if (c < '0' || c > '9') return v; return v.Length == 8 ? v.Substring(0, 4) + "-" + v.Substring(4, 2) + "-" + v.Substring(6, 2) : v; }
        // Bella^Demo is written Bella Demo
        static string Tidy(string v) { return string.Join(" ", v.Split(new char[] { '^', ' ' }, StringSplitOptions.RemoveEmptyEntries)); }
        static string Pad(string v, int n) { int k; return int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out k) ? k.ToString("D" + n) : v; }
        // The value as it is written, "" when the file has none. time: when the file was changed, used when the study date is missing. 0 = not used
        public string Raw(Tagged t, SortPlan p, long time, int nr)
        {
            if (text != null) return text; if (Number) return nr.ToString("D4"); string v = t.Get(tag).Trim();
            if (Clinic || Ae) { string c = p.ClinicOf(t, v); if (!Ae) return c == "(no clinic)" ? v : (Splits.IsPart(c) ? Splits.Text(c) : c);   // the list of clinics has its own words for no name and for a part of a name
                string a; return p.Ae != null && p.Ae.TryGetValue(c, out a) && a.Length > 0 ? a : p.DefaultAe; }
            if (Day) { v = Iso(v); if (v.Length == 0 && time > 0) v = DateTime.FromFileTime(time).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); if (Key == "Year") return v.Length >= 4 ? v.Substring(0, 4) : ""; if (Key == "Year and month") return v.Length >= 7 ? v.Substring(0, 7) : ""; return v; }
            if (p.Tidy && Key == "Owner") return Tidy(v); if (Key == "Patient") { string n = t.Get(0x00100010).Trim(); if (p.Tidy) n = Tidy(n); return n.Length == 0 ? v : (v.Length == 0 ? n + " (no ID)" : n + " " + v); }
            if (Key == "Series number") return Pad(v, 3); if (Key == "Image number") return Pad(v, 4); return date ? Iso(v) : v;
        }
        // The folder for files without the value
        public string None { get { return Ae ? "No AE title" : SortJob.Safe("Unknown " + (Day ? "date" : what)); } }
        // Two patients can have the same name when signs that Windows does not allow are replaced: A/1 and A:1. Then the folder also gets a number made from the whole value.
        // It is the same number every time, so a later run finds the same folder
        public string Dir(Tagged t, SortPlan p, long time)
        {
            string v = Raw(t, p, time, 0), s = SortJob.Safe(v); if (s.Length == 0 && v.Length == 0) return None;
            if (Who) { string id = Key == "Patient" ? t.Get(0x00100020).Trim() : v; if (s != v || Key == "Patient" && id.IndexOf(' ') >= 0 || p.Mixed(id)) s = Mark(s, v); } return s.Length == 0 ? "_" : s;
        }
        static string Mark(string s, string v) { Key k = Dm.Key.New(); k.Add(v); return s + "~" + (k.B & 0xFFFFFFFF).ToString("x8"); }
    }

    // How files are sorted: the folders, the file name, and what to do with files that are the same
    public sealed class SortPlan
    {
        public Dictionary<string, string> Clinic, Ae; public string DefaultAe = "";   // Clinic: name in the file to clinic. Ae: clinic to AE title
        public bool Tidy, FileDate; public int Same;                                        // Tidy: no ^ in names of people. FileDate: without a study date the date of the file is used. Same: 0 = keep one, 1 = keep all, 2 = ask at the first one
        public const int One = 0, All = 1, Ask = 2;
        readonly Piece[] dirs, name; readonly string sep = ""; readonly bool keep, sop; Dictionary<Key, Key> cases; HashSet<Key> mixed;
        public const int MostParts = 6;
        // name: "keep" = the name it has, "sop" = the image ID, or the sign between the parts, a colon and the parts: _:Patient ID;Number
        public SortPlan(string[] levels, string name)
        {
            dirs = levels.Where(delegate(string l) { return !string.IsNullOrEmpty(l); }).Select(delegate(string l) { return new Piece(l); }).ToArray(); if (dirs.Any(delegate(Piece p) { return p.Number; })) throw new DmException("A running number can only be used in the file name"); keep = name == "keep"; sop = name == "sop"; this.name = new Piece[0];
            if (!keep && !sop) { int i = name.IndexOf(':'); if (i < 0) throw new DmException("The file name is not complete"); sep = name.Substring(0, i); this.name = Split(name.Substring(i + 1)).Select(delegate(string l) { return new Piece(l); }).ToArray(); if (this.name.Length == 0) throw new DmException("Choose what the file name is made of"); }
        }
        public static string[] Split(string l) { return (l ?? "").Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries); }
        // A text of the user, as a level. ; is what stands between levels
        public static string Text(string s) { return "=" + s.Trim().Replace("%", "%25").Replace(";", "%3B").Replace("\t", " "); }
        internal static string Plain(string s) { return s.Replace("%3B", ";").Replace("%25", "%"); }
        // False = it cannot be used, for example from a settings file that somebody has edited
        public static bool Good(string level) { try { return !new Piece(level).Number; } catch (DmException) { return false; } }
        public static bool GoodName(string name) { try { new SortPlan(new string[0], name); return true; } catch (DmException) { return false; } }
        // The only place where the clinic of a file is found. says: what the file says, used when the name is not linked to a clinic
        internal string ClinicOf(Tagged t, string says) { Meta m = t.C ?? t.M; string c; return Clinic != null && Clinic.TryGetValue(m != null ? m.Place : says, out c) && c != null ? c : says; }
        // The same choices with other clinics
        internal SortPlan With(Dictionary<string, string> clinic) { SortPlan p = (SortPlan)MemberwiseClone(); p.Clinic = clinic; return p; }
        // As people read it, in the middle of a sentence
        public static string Show(string l) { if (l.StartsWith("=", StringComparison.Ordinal)) return "\"" + Plain(l.Substring(1)) + "\""; uint t = Tags.Parse(l); string n = t == 0 ? l : PicText.Name(t); return n.Length > 1 && char.IsUpper(n[0]) && !char.IsUpper(n[1]) ? char.ToLowerInvariant(n[0]) + n.Substring(1) : n; }
        internal string[] None { get { return dirs.Select(delegate(Piece p) { return p.None; }).Distinct().ToArray(); } } internal bool Own { get { return !keep; } } internal bool DirFile { get { return dirs.Any(delegate(Piece p) { return p.FromFile; }); } } internal bool NameFile { get { return sop || name.Any(delegate(Piece p) { return p.FromFile; }); } }
        internal bool Numbered { get { return name.Any(delegate(Piece p) { return p.Number; }); } } internal bool Dated { get { return FileDate && dirs.Any(delegate(Piece p) { return p.Day; }); } } public int Levels { get { return dirs.Length; } }
        // The folders say who the patient or the owner is
        public static bool PrivateDirs(string[] levels) { return Private(":" + string.Join(";", levels)); }
        // The name says who the patient or the owner is
        public static bool Private(string name) { int i = name.IndexOf(':'); return i >= 0 && Split(name.Substring(i + 1)).Any(delegate(string l) { return l == "Patient" || l == "Owner" || l == "0010,0010" || l == "0010,2297"; }); }
        // Windows does not see the difference between ab1 and AB1, but they are two patients. Looks through the IDs of all files first
        internal void Learn(IEnumerable<Meta> l)
        {
            mixed = new HashSet<Key>(); if (!dirs.Any(delegate(Piece p) { return p.Who && Array.IndexOf(p.Tags, 0x00100020u) >= 0; })) return; cases = new Dictionary<Key, Key>();
            foreach (Meta m in l) { string s = m.PatientId; if (!Letters(s)) continue; Key a = Of(s), low = Of(s.ToUpperInvariant()), b; if (!cases.TryGetValue(low, out b)) cases[low] = a; else if (!a.Equals(b)) mixed.Add(low); } cases = null;
        }
        static bool Letters(string s) { foreach (char c in s) if (char.IsLetter(c)) return true; return false; } static Key Of(string s) { Key k = Key.New(); k.Add(s); return k; }
        internal bool Mixed(string id) { return mixed != null && mixed.Count > 0 && mixed.Contains(Of(id.Trim().ToUpperInvariant())); }
        internal string[] Parts(Tagged t, long time) { string[] o = new string[dirs.Length]; for (int i = 0; i < o.Length; i++) o[i] = dirs[i].Dir(t, this, FileDate ? time : 0); return o; }
        internal string Folder(Tagged t, long time) { return dirs.Length == 1 ? dirs[0].Dir(t, this, FileDate ? time : 0) : string.Join("\\", Parts(t, time)); }
        // now: the name the file has
        internal string FileName(Tagged t, string now, long time, int nr)
        {
            if (keep) return now; string s; if (sop) s = t.Get(0x00080018); else { StringBuilder b = new StringBuilder(); foreach (Piece p in name) { string v = p.Raw(t, this, FileDate ? time : 0, nr); if (v.Length == 0) continue; if (b.Length > 0) b.Append(sep); b.Append(v); } s = b.ToString(); }
            s = SortJob.Safe(s, 120); return (s.Length == 0 ? "image" : s) + ".dcm";
        }
    }

    // Copies or moves files to folders that are built from the tags
    public sealed class SortJob : FileJob
    {
        // One folder in the target and the names in it. Disk = the file was there before
        sealed class Shelf { public string Path; public bool None; public volatile bool Ready; public int Count; public readonly Dictionary<string, Key> Names = new Dictionary<string, Key>(StringComparer.OrdinalIgnoreCase); }
        static readonly Key Disk = new Key { A = ulong.MaxValue, B = ulong.MaxValue };
        readonly List<Rec> files; readonly SortPlan plan; readonly string target; readonly bool move; readonly ConcurrentDictionary<string, Shelf> shelves = new ConcurrentDictionary<string, Shelf>(StringComparer.OrdinalIgnoreCase); readonly ConcurrentDictionary<Meta, Shelf> byMeta = new ConcurrentDictionary<Meta, Shelf>(); volatile bool far; Room room; bool server, readDir, readName, dated; int[] number;
        // Dry: a test run. Everything is looked up and compared in the same way, and nothing is written, moved or removed
        public bool Dry; string[] none;
        // Renamed: got a number because the name was taken. NoValue: files in a folder such as Unknown date
        // Same: identical files that were left where they are. Held: wait for a correction. Root: the folder with the originals, so copies are not put there without permission. St: when it is there, corrected copies are used instead of their originals
        public long Same, Held, Renamed, NoValue; public string Root = ""; public State St; public int Folders { get { return shelves.Count; } }
        // Files with the same ID. They are compared, and every one with a content of its own is kept. Kept: where they can be read
        sealed class Twins { public Rec First; public string FirstAt = ""; public readonly List<string> Kept = new List<string>(); }
        readonly Dictionary<Key, Twins> twins = new Dictionary<Key, Twins>(); int told; readonly object asking = new object();
        // The question that is waiting for an answer, or "". Answer: SortPlan.One or SortPlan.All
        public volatile string Question = ""; volatile int answer = -1; public void Answer(int how) { answer = how; }
        public SortJob(List<Rec> files, string[] levels, string target, bool move, Dictionary<string, string> clinic) : this(files, new SortPlan(levels, "keep") { Clinic = clinic, Same = move ? SortPlan.All : SortPlan.One }, target, move) { }
        public SortJob(List<Rec> files, SortPlan plan, string target, bool move) { this.files = files; this.plan = plan; this.target = target; this.move = move; Total = files.Count; Title = move ? "Moving files" : "Copying files"; }
        static readonly char[] badChars = Path.GetInvalidFileNameChars();
        public static string Safe(string s) { return Safe(s, 80); }
        // A name that Windows can use for a file or a folder. A name that is cut gets a number, so two long names never become the same folder
        internal static string Safe(string s, int max)
        {
            StringBuilder b = new StringBuilder(); s = s.Trim(); for (int i = 0; i < s.Length; i++) { char c = s[i]; bool pair = char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]); if (pair) { b.Append(c).Append(s[++i]); continue; } b.Append(c < 32 || char.IsSurrogate(c) || Array.IndexOf(badChars, c) >= 0 ? '_' : c); }
            string r = b.ToString().TrimEnd('.', ' '); if (r.Length > max) { Key k = Key.New(); byte[] x = Encoding.Unicode.GetBytes(r); k.Add(x, 0, x.Length); int n = max - 7; if (char.IsHighSurrogate(r[n - 1])) n--; r = r.Substring(0, n).TrimEnd('.', ' ') + "~" + (k.B & 0xFFFFFF).ToString("x6"); }
            string u = r.Split('.')[0].TrimEnd(' ').ToUpperInvariant(); return u == "CON" || u == "PRN" || u == "AUX" || u == "NUL" || u == "CONIN$" || u == "CONOUT$" || (u.Length == 4 && (u.StartsWith("COM", StringComparison.Ordinal) || u.StartsWith("LPT", StringComparison.Ordinal)) && (char.IsDigit(u[3]) || u[3] == '\u00B9' || u[3] == '\u00B2' || u[3] == '\u00B3')) ? "_" + r : r;
        }
        public static string Folder(Meta m, string[] levels, Dictionary<string, string> clinic) { SortPlan p = new SortPlan(levels, "keep"); p.Clinic = clinic; Tagged t = new Tagged(); t.M = m; return p.Folder(t, 0); }
        // For a file that has been read, so any tag can be used
        internal static Func<Head, string> Folders2(string levels, Dictionary<string, string> clinic, Dictionary<string, string> ae, string defaultAe) { SortPlan p = new SortPlan(SortPlan.Split(levels), "keep"); p.Clinic = clinic; p.Ae = ae; p.DefaultAe = defaultAe ?? ""; return delegate(Head h) { Tagged t = new Tagged(); t.H = h; return p.Folder(t, 0); }; }

        static Tagged From(Meta m) { Tagged t = new Tagged(); t.M = m; return t; }
        Shelf At(string folder) { Shelf s; return shelves.TryGetValue(folder, out s) ? s : shelves.GetOrAdd(folder, delegate(string x) { Shelf n = new Shelf(); n.Path = x.Length == 0 ? target : Win.Join(target, x); foreach (string p in x.Split('\\')) if (Array.IndexOf(none, p) >= 0) n.None = true; return n; }); }
        Shelf Of(Rec r) { if (dated && r.M.Date.Length == 0) return At(plan.Folder(From(r.M), r.Time)); Shelf s; if (!byMeta.TryGetValue(r.M, out s)) byMeta[r.M] = s = At(plan.Folder(From(r.M), 0)); return s; }
        void Open(Shelf s) { if (!s.Ready) lock (s) if (!s.Ready) { if (Dry || !Fs.MakeNew(s.Path)) { int e = Win.List(s.Path, delegate(FindData d) { s.Names[d.Name] = Disk; }); if (e != 0 && !(Dry && (e == 2 || e == 3))) throw new DmException(Win.Text(e) + ": " + s.Path); } s.Ready = true; } }
        protected override void Run()
        {
            if (Dry) Title = "Test run"; else if (move) Allow("Moving originals"); if (!move) Outside(Root, target); if (plan.Levels == 0) throw new DmException("Choose at least one folder level"); none = plan.None; Win.ForgetFolders(); if (!Dry) { Win.MakeDir(target); room = new Room(this, target); Watch(target); } readDir = plan.DirFile; readName = plan.NameFile; dated = plan.Dated;
            plan.Learn(Metas(files)); if (plan.Same != SortPlan.All) { foreach (Rec r in files) if (r.Dup && r.Sop.A != 0 && !twins.ContainsKey(r.Sop)) twins[r.Sop] = new Twins(); if (twins.Count > 0) foreach (Rec r in files) { Twins t; if (!r.Dup && twins.TryGetValue(r.Sop, out t) && t.First == null) { t.First = r; t.FirstAt = r.Path; } } }
            server = OneServer(files.Count == 0 ? "" : files[0].Dir, target); if (plan.Numbered && !Count()) return;
            Each(files, Math.Min(32, Speed.Max), delegate() { return Interlocked.Read(ref Bytes) + Interlocked.Read(ref Done) * 20000.0; }, One, null);
        }
        internal static IEnumerable<Meta> Metas(List<Rec> l) { Meta last = null; foreach (Rec r in l) if (r.M != null && r.M != last) { last = r.M; yield return last; } }
        static bool OneServer(string a, string b) { a = Win.Unc(a); b = Win.Unc(b); return a.StartsWith(@"\\", StringComparison.Ordinal) && b.StartsWith(@"\\", StringComparison.Ordinal) && string.Equals(a.Split('\\')[2], b.Split('\\')[2], StringComparison.OrdinalIgnoreCase); }
        // Running numbers follow the order of the list and not the order in which the threads happen to be ready, so the same files get the same names next time
        bool Count()
        {
            number = new int[files.Count]; Shelf[] at = new Shelf[files.Count];
            if (readDir || St != null) { string was = Title; Title = "Reading tags"; Each(files, Math.Min(32, Speed.Max), delegate() { return Interlocked.Read(ref Done); }, delegate(Rec r, int i, Tray w) { if (r.M == null || !move && (r.Need || St != null && St.Exposed(r))) return; string p = PathOf(r); if (!readDir && p == r.Path) { at[i] = Of(r); return; } if (Bad(w.H.Load(p))) return; at[i] = At(plan.Folder(Both(r, w.H, p), r.Time)); }, null); if (!Hold()) return false; Failed = 0; Done = 0; Title = was; }
            else for (int i = 0; i < files.Count; i++) if (files[i].M != null) at[i] = Of(files[i]);
            for (int i = 0; i < files.Count; i++) if (at[i] != null) number[i] = ++at[i].Count; return true;
        }
        static bool Bad(Kind k) { return k == Kind.NoAccess || k == Kind.NotDicom || k == Kind.Empty || k == Kind.Zip; }
        string PathOf(Rec r) { return move || St == null ? r.Path : St.PathOf(r, Root); }
        // A corrected copy has values of its own
        static Tagged Both(Rec r, Head h, string p) { Tagged t = new Tagged(); t.H = h; t.C = r.M; if (p == r.Path) t.M = r.M; return t; }
        void One(Rec r, int i, Tray w)
        {
            bool move = this.move && !r.Mend; if (r.M == null) throw new DmException("The tags have not been read"); if (!this.move && (r.Need || St != null && St.Exposed(r))) { Interlocked.Increment(ref Held); return; }
            string p = PathOf(r); bool own = p != r.Path; Tagged t = From(r.M); int e;
            if (own || readName || readDir) using (SafeFileHandle a = Win.OpenRead(p, out e)) { if (a.IsInvalid) throw new DmException(Win.Text(e), e); if (Bad(w.H.Load(a))) throw new DmException(w.H.Why); t = Both(r, w.H, p); }
            Shelf s = own || readDir ? At(plan.Folder(t, r.Time)) : Of(r); Open(s); string name = plan.FileName(t, r.Name, r.Time, number == null ? 0 : number[i]);
            Twins twin; if (twins.Count == 0 || !twins.TryGetValue(r.Sop, out twin)) { Store(r, p, s, name, w); return; }
            lock (twin)
            {
                if (twin.First == r) { string at = Store(r, p, s, name, w); twin.FirstAt = move && !Dry ? at : p; return; }
                string like = twin.FirstAt.Length > 0 && There(p, twin.FirstAt, w) != 0 ? twin.FirstAt : null; if (like == null) foreach (string k in twin.Kept) if (There(p, k, w) != 0) { like = k; break; }
                if (like != null) { if (Dry || plan.Same != SortPlan.Ask || Asked(p, like) == SortPlan.One) { Skip(p, like); return; } }
                else if (twin.First != null || twin.Kept.Count > 0) Log.Enqueue("warn|Two different images have the same ID. Both are kept: " + p);
                string to = Store(r, p, s, name, w); twin.Kept.Add(move && !Dry ? to : p);
            }
        }
        void Skip(string p, string like) { Interlocked.Increment(ref Same); if (!Dry && Interlocked.Increment(ref told) <= 1000) Log.Enqueue("info|The same file as " + like + ". It was left where it is: " + p); }
        // Waits until the user has chosen
        int Asked(string p, string like)
        {
            if (answer >= 0) return answer; lock (asking) { if (answer >= 0) return answer; Question = p + "\n" + like; try { while (answer < 0) { if (Stop) throw new Halt(); Thread.Sleep(50); } } finally { Question = ""; } return answer; }
        }
        // Gives the path the file got
        string Store(Rec r, string p, Shelf s, string want, Tray w)
        {
            bool move = this.move && !r.Mend;   // a repaired file stays where the program looks for it, so it is copied
            for (int nr = 1; ; nr++)
            {
                string name = Fs.Numbered(want, nr), dst = Win.Join(s.Path, name); Key k; bool mine = false; lock (s.Names) if (!s.Names.TryGetValue(name, out k)) { s.Names[name] = r.Sop; mine = true; }
                if (mine)
                {
                    if (nr > 1) Interlocked.Increment(ref Renamed); if (s.None) Interlocked.Increment(ref NoValue); if (Dry) { Interlocked.Add(ref Bytes, r.Size); return dst; }
                    bool ok = false; try { ok = Put(p, dst, r.Size, w, move); } finally { if (!ok) lock (s.Names) s.Names[name] = Disk; } if (!ok) { if (nr > 1) Interlocked.Decrement(ref Renamed); if (s.None) Interlocked.Decrement(ref NoValue); nr--; continue; }   // somebody else made a file with this name just now: it is looked at like any other
                    Interlocked.Add(ref Bytes, r.Size); return dst;
                }
                if (string.Equals(p, dst, StringComparison.OrdinalIgnoreCase)) { lock (s.Names) s.Names[name] = r.Sop; Interlocked.Increment(ref Same); return dst; }   // it is already in the right place
                if (!k.Equals(Disk)) continue; int same = There(p, dst, w); if (same == 0 || same == 3 && move || same == 1 && move && plan.Same == SortPlan.All && r.Dup) continue;
                if (same == 1 && move && !Dry) { Fs.FlushPath(dst); int d = Win.Delete(p); if (d != 0 && d != 2) throw new DmException("The same file is already there, but this one could not be removed: " + Win.Text(d)); }
                lock (s.Names) s.Names[name] = r.Sop; Interlocked.Increment(ref Same); return dst;
            }
        }
        // Compares with a file that was there before. 0 = other content or gone, 1 = an exact copy, 2 = it is the same file, 3 = the same content, but it is not known whether it is the same file
        static int There(string p, string dst, Tray w)
        {
            int e; Info x, y; using (SafeFileHandle a = Win.OpenRead(p, out e)) { if (a.IsInvalid) throw new DmException(Win.Text(e)); using (SafeFileHandle b = Win.OpenRead(dst, out e)) { if (b.IsInvalid || !Fs.Get(a, out x) || !Fs.Get(b, out y)) return 0; if (x.Same(y)) return 2; return !Fs.Equal(a, b, w.Buf) ? 0 : (x.Numbered && y.Numbered ? 1 : 3); } }
        }
        bool Put(string p, string dst, long size, Tray w, bool move)
        {
            if (move && !far) { int e = Fs.Move(p, dst, false); if (e == 0) return true; if (e == 80 || e == 183) return false; if (e != 17) throw new DmException(Win.Text(e) + ": " + dst); far = true; }
            // The original stays when files are copied, so a copy is not forced to the disk one by one. When files are moved the copy is on the disk and has been read back before the original goes
            room.Take(size); if (!Fs.CopyFile(p, dst, false, move, !move, w)) return false; if (!move) return true;
            Info x, y; if (Fs.Stat(p, out x) != 0 || Fs.Stat(dst, out y) != 0 || x.Same(y) || x.Size != y.Size) throw new DmException("The copy could not be checked. The file was left where it is"); int d = Win.Delete(p); if (d != 0 && d != 2) throw new DmException("The file is copied but could not be removed: " + Win.Text(d)); return true;
        }
    }

    // One row of the example tree
    public sealed class SortRow { public int Deep { get; set; } public string Text { get; set; } public bool File { get; set; } public bool First { get; set; } public string More { get; set; } public string Pad { get { return 20 * Deep + ",0,0,0"; } } }

    // What the folders will look like, with real examples, and how many there will be. Changes nothing
    public sealed class SortLook : Job
    {
        sealed class Node { public string Name; public readonly List<Node> Kids = new List<Node>(); public Rec Leaf; public string At; public long Files; }
        readonly Catalog cat; readonly SortPlan plan; readonly string target, root; readonly State st; readonly string[] none;
        public List<SortRow> Rows = new List<SortRow>(); public long Folders = -1, Files, NoDate, Dups, Held; public bool About; public string Shown = "", Why = "";   // Folders: -1 when only the files know. About: there are corrected copies, and only some of them were read. Shown: an example of a file name
        public SortLook(Catalog cat, SortPlan plan, string target, State st, string root) { this.cat = cat; this.plan = plan; this.target = target; this.st = st; this.root = root; none = plan.None; Title = "Making an example"; }
        // How many folders are shown inside a folder at this level
        int Room(int level) { int n = plan.Levels; return n == 1 ? 6 : (n == 2 ? (level == 0 ? 3 : 1) : (level == 0 ? 2 : 1)); }
        bool Unknown(string s) { return Array.IndexOf(none, s) >= 0; }
        // Where the file belongs in the tree. null = there is no room for one more
        Node Find(Node top, string[] parts)
        {
            Node n = top; for (int i = 0; i < parts.Length; i++)
            {
                Node k = null; foreach (Node x in n.Kids) if (string.Equals(x.Name, parts[i], StringComparison.OrdinalIgnoreCase)) { k = x; break; }
                if (k == null) { int room = Room(i) + (i == 0 && Unknown(parts[i]) && plan.Levels > 1 ? 1 : 0), have = 0; foreach (Node x in n.Kids) if (i > 0 || !Unknown(x.Name) || Unknown(parts[i])) have++; if (have >= room) return null; k = new Node(); k.Name = parts[i]; n.Kids.Add(k); } n = k;
            }
            return n;
        }
        static Tagged Of(Meta m) { Tagged t = new Tagged(); t.M = m; return t; }
        // The tags of the file that would be copied
        Tagged Read(Rec r, Head h, out bool ok) { Tagged t = new Tagged(); ok = false; try { string p = st == null || !r.Changed ? r.Path : st.PathOf(r, root); Kind k = h.Load(p); if (k == Kind.NoAccess || k == Kind.NotDicom || k == Kind.Empty) { if (Why.Length == 0) Why = h.Why; return t; } t.H = h; t.C = r.M; if (p == r.Path) t.M = r.M; ok = true; } catch (DmException e) { if (Why.Length == 0) Why = e.Message; } return t; }
        protected override void Run()
        {
            List<Rec> l = new List<Rec>(cat.Where("")); l.AddRange(cat.Where("clash")); plan.Learn(SortJob.Metas(l)); if (Stop) return; Node top = new Node(); bool dated = plan.Dated; Head h = new Head(); bool ok;
            foreach (Rec r in l) { if (r.Dup) Dups++; if (r.Need || st != null && st.Exposed(r)) Held++; } Files = l.Count;
            if (!plan.DirFile)
            {
                HashSet<Key> seen = new HashSet<Key>(); int looked = 0;
                for (int i = 0; i < l.Count; )
                {
                    Rec r = l[i]; int j = i + 1; bool none = r.M.Date.Length == 0; if (!(dated && none)) while (j < l.Count && l[j].M == r.M && l[j].Changed == r.Changed) j++; if (r.Changed) About = true; if (none) NoDate += j - i; string[] p = plan.Parts(Of(r.M), r.Time); Key k = Key.New(); foreach (string s in p) k.Add(s.ToUpperInvariant()); seen.Add(k);
                    if (r.Changed && looked < 60) { looked++; Tagged t = Read(r, h, out ok); if (ok) p = plan.Parts(t, r.Time); }
                    Node n = Find(top, p); if (n != null) { if (n.Leaf == null) n.Leaf = r; n.Files += j - i; } i = j; if (Stop) return;
                }
                Folders = seen.Count;
            }
            else
            {
                // Only the files know. Some of them are enough for an example
                int want = Math.Min(l.Count, 240); string[][] got = new string[want][]; int next = -1; System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew();
                if (want > 0) All(Math.Min(12, want), delegate(int x) { Head g = new Head(); int q; while (!Stop && t.ElapsedMilliseconds < 3000 && (q = Interlocked.Increment(ref next)) < want) { Rec r = l[(int)((long)q * l.Count / want)]; bool fine; Tagged a = Read(r, g, out fine); if (fine) got[q] = plan.Parts(a, r.Time); } });
                for (int q = 0; q < want; q++) if (got[q] != null) { Node n = Find(top, got[q]); if (n != null && n.Leaf == null) n.Leaf = l[(int)((long)q * l.Count / want)]; }
            }
            if (Stop) return; SortRow head = new SortRow(); head.Text = target; head.First = true; Rows.Add(head); Show(top, 0, h);
        }
        void Show(Node n, int deep, Head h)
        {
            foreach (Node k in n.Kids.OrderBy(delegate(Node x) { return Unknown(x.Name) ? 1 : 0; }).ThenBy(delegate(Node x) { return x.Name; }, StringComparer.CurrentCultureIgnoreCase))
            {
                if (Stop) return; SortRow r = new SortRow(); r.Deep = deep + 1; r.Text = k.Name; Rows.Add(r); Show(k, deep + 1, h); if (k.Leaf == null) continue;
                Tagged t = Of(k.Leaf.M); bool ok = true; if (plan.NameFile || k.Leaf.Changed && plan.Own) t = Read(k.Leaf, h, out ok); SortRow f = new SortRow(); f.File = true; f.Deep = deep + 2; f.Text = ok ? plan.FileName(t, k.Leaf.Name, k.Leaf.Time, 1) : k.Leaf.Name; if (Shown.Length == 0 && ok) Shown = f.Text; if (k.Files > 1) f.More = "and " + (k.Files - 1).ToString("N0", CultureInfo.InvariantCulture) + " more"; Rows.Add(f);
            }
        }
    }
}
