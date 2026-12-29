namespace Dm
{
    // ---------------------------------------------------------------- Problem files and Unpack zipped studies: what the lists show, and the work with the ticked files
    // What a file that is not DICOM is. Only for types that are certain
    public static class FileTypes
    {
        static readonly Dictionary<string, string> what = Make(); static Dictionary<string, string> Make()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); string[] s =
            {
                "dicomdir", "List of contents from a disc", "thumbs.db", "Previews, made by Windows", "desktop.ini", "Made by Windows, not needed", ".ds_store", "Made by macOS, not needed", "autorun.inf", "Starts a program from a disc",
                "jpg jpeg png gif bmp tif tiff", "Pictures", "txt", "Text", "log", "Logs", "pdf", "Documents (PDF)", "doc docx rtf odt", "Documents", "xls xlsx csv ods", "Tables", "ppt pptx", "Presentations", "htm html", "Web pages", "xml json", "Data as text", "ini cfg conf", "Settings of a program", "exe com msi", "Programs", "dll ocx sys", "Parts of a program", "bat cmd ps1 vbs", "Scripts", "lnk url", "Shortcuts",
                "avi mp4 mpg mpeg wmv mov mkv", "Films", "wav mp3 wma", "Sound", "bak old", "Backup copies", "tmp temp", "Temporary files", "mdb accdb sqlite", "Databases", "rar 7z tar gz tgz cab", "Archives that cannot be unpacked here", "iso", "Images of discs", "css js", "Parts of web pages", "ico cur", "Icons", "ttf otf", "Fonts", "hlp chm", "Help for a program", "md5 sha1 sha256", "Checksums"
            };
            for (int i = 0; i < s.Length; i += 2) foreach (string x in s[i].Split(' ')) d[x] = s[i + 1]; return d;
        }
        // Special names are types of their own
        public static string Of(string name) { if (what.ContainsKey(name) && (name.IndexOf('.') >= 0 || name.Equals("dicomdir", StringComparison.OrdinalIgnoreCase))) return name.Equals("dicomdir", StringComparison.OrdinalIgnoreCase) ? "DICOMDIR" : name.ToLowerInvariant(); int i = name.LastIndexOf('.'); string e = i < 0 || name.Length - i > 13 || i == name.Length - 1 ? "" : name.Substring(i + 1).ToLowerInvariant(); if (e.Length > 0 && e.All(char.IsDigit)) e = ""; return e.Length == 0 ? "No file type" : e; }
        public static string About(string type) { string s; return what.TryGetValue(type, out s) ? s : ""; }
    }
    // The files that are not DICOM, one heading per type, the most common first
    public sealed class TypesJob : Job
    {
        readonly Catalog c; public PickList List; public TypesJob(Catalog c) { this.c = c; Title = "Finding files"; }
        protected override void Run()
        {
            Dictionary<string, List<Rec>> by = new Dictionary<string, List<Rec>>(StringComparer.Ordinal); foreach (Rec r in c.Where("other")) { string t = FileTypes.Of(r.Name); List<Rec> l; if (!by.TryGetValue(t, out l)) by[t] = l = new List<Rec>(); l.Add(r); }
            List<Rec> all = new List<Rec>(); List<FileGroup> g = new List<FileGroup>(); foreach (KeyValuePair<string, List<Rec>> k in by.OrderByDescending(delegate(KeyValuePair<string, List<Rec>> x) { return x.Value.Count; }).ThenBy(delegate(KeyValuePair<string, List<Rec>> x) { return x.Key; }, StringComparer.Ordinal)) { FileGroup x = new FileGroup(); x.Title = k.Key; x.Detail = FileTypes.About(k.Key); x.Kind = k.Key; x.From = all.Count; x.N = k.Value.Count; all.AddRange(k.Value); g.Add(x); }
            PickList p = new PickList(all, c.Root, new PlainText(), g); p.All(true); List = p;
        }
    }
    public sealed class PlainText : ListText { public override string Detail(Rec r) { return ""; } }

    // ---- files with the same ID
    // Files are known by what they are now, so a new choice shows without making the list again
    public sealed class SameText : ListText { public override string Kind(Rec r) { return ""; } public override bool Fixed(Rec r) { return true; } public override string Detail(Rec r) { return State.HasSent(r) ? "Has been sent" : r.Ok && !r.Dup ? (r.HasTwins && !r.Decided ? "Will be sent if you choose nothing" : "Will be sent") : r.Dup ? "The same as the one that will be sent" : r.HasCopy ? "Gets a new image ID" : r.Decided ? "Will not be sent" : r.Why == SameWhy.NewWhy || r.Why == SameWhy.LostWhy || r.Why == SameWhy.CopyWhy ? r.Why : "Waits for your choice"; } public override string Extra(Rec r) { return r.M == null ? "" : r.M.PatientId; } }
    public sealed class DupText : ListText { public readonly HashSet<Rec> Kept = new HashSet<Rec>(); public override string Kind(Rec r) { return ""; } public override bool Fixed(Rec r) { return Kept.Contains(r); } public override string Detail(Rec r) { return Kept.Contains(r) ? "Is kept" : "Extra copy"; } public override string Extra(Rec r) { return r.M == null ? "" : r.M.PatientId; } }
    public sealed class GroupsJob : Job
    {
        readonly Catalog c; readonly State st; readonly string what, rule; readonly Dictionary<Key, Rec> keep; public PickList List; public DupText Text; public int Groups, Open, Extra; public long Bytes;
        // what: dup or twin. rule: which copy is kept: sent, new, old or path. keep: other copies that the user has chosen for single groups
        public GroupsJob(Catalog c, State st, string what, string rule, Dictionary<Key, Rec> keep) { this.c = c; this.st = st; this.what = what; this.rule = rule; this.keep = keep; Title = "Finding files with the same ID"; }
        public static Rec Best(List<Rec> l, int from, int n, string rule) { Rec b = null; for (int i = from; i < from + n; i++) { Rec r = l[i]; if (b == null) { b = r; continue; } bool y = rule == "new" ? r.Time > b.Time : rule == "old" ? r.Time < b.Time : rule == "path" ? r.Path.Length < b.Path.Length : !r.Dup && b.Dup; if (y) b = r; } return b; }
        static readonly uint[] tags = { 0x00100020, 0x00100010, 0x0020000D, 0x0020000E, 0x00080080, 0x00080020, 0x00080060, 0x00020010 }; static readonly string[] names = { "patient ID", "patient name", "study", "series", "clinic", "date", "modality", "format" };
        static string Differ(List<Rec> l, int from, int n)
        {
            List<string> o = new List<string>(); Rec a = l[from]; for (int t = 0; t < tags.Length; t++) for (int i = from + 1; i < from + n; i++) if (l[i].M != a.M && l[i].M != null && a.M != null && (l[i].M.Get(tags[t]) ?? "") != (a.M.Get(tags[t]) ?? "")) { o.Add(names[t]); break; }
            for (int i = from + 1; i < from + n; i++) if (l[i].Size != a.Size) { o.Add("size"); break; } if (o.Count == 0) return "The image or its tags differ"; string s = o.Count == 1 ? o[0] : string.Join(", ", o.Take(o.Count - 1).ToArray()) + " and " + o[o.Count - 1]; return char.ToUpperInvariant(s[0]) + s.Substring(1) + (o.Count == 1 ? " differs" : " differ");
        }
        // What has been chosen for a group, and what it means now
        internal static string Choice(List<Rec> l, int from, int n) { int copies = 0; bool ok = false, wait = false, done = false; for (int i = from; i < from + n; i++) { Rec r = l[i]; if (r.HasCopy) copies++; if (r.Ok && !r.Dup) ok = true; if (r.Decided) done = true; if (SameWhy.Waits(r)) wait = true; } return !done || wait ? "Not decided" : copies > 0 ? "Send all" : ok ? "Send one" : "Send none"; }
        protected override void Run()
        {
            bool twin = what == "twin"; HashSet<Key> k = new HashSet<Key>(); foreach (Rec r in c.Files) if (twin ? r.Kind == Kind.Clash : r.Ok && r.Dup) k.Add(r.Sop); Dictionary<Key, List<Rec>> by = new Dictionary<Key, List<Rec>>(); List<Key> order = new List<Key>();
            foreach (Rec r in c.Files) { if (!r.Image || !k.Contains(r.Sop) || !twin && !r.Ok) continue; List<Rec> l; if (!by.TryGetValue(r.Sop, out l)) { by[r.Sop] = l = new List<Rec>(2); order.Add(r.Sop); } l.Add(r); } if (Stop) return;
            List<Rec> all = new List<Rec>(); List<FileGroup> g = new List<FileGroup>(); DupText t = new DupText();
            foreach (Key x in order) { List<Rec> l = by[x]; FileGroup f = new FileGroup(); f.From = all.Count; f.N = l.Count; f.Tag = x; all.AddRange(l); Rec m; if (twin) { m = l.Find(delegate(Rec r) { return r.Ok && !r.Dup; }) ?? l[0]; f.Detail = Differ(all, f.From, f.N); f.Kind = Choice(all, f.From, f.N); if (f.Kind == "Not decided") Open++; } else { if (l.Count < 2) { all.RemoveRange(f.From, f.N); continue; } if (keep == null || !keep.TryGetValue(x, out m) || !l.Contains(m)) m = Best(all, f.From, f.N, rule); t.Kept.Add(m); f.Detail = "Identical"; foreach (Rec r in l) if (r != m) { Extra++; Bytes += r.Size; } } f.Title = m.Name; f.Extra = m.M == null ? "" : m.M.PatientId; g.Add(f); }
            Groups = g.Count; Text = t; PickList p = new PickList(all, c.Root, twin ? (ListText)new TwinText() : t, g); if (twin) p.Whole = true; else p.All(true); List = p;
        }
        // Another copy is kept in one group. The list stays as it is
        public static void Keep(PickList l, FileGroup g, Rec r) { DupText t = (DupText)l.Text; for (int i = g.From; i < g.From + g.N; i++) { bool y = l.Files[i] == r; if (y) t.Kept.Add(r); else t.Kept.Remove(l.Files[i]); l.HoldAt(i, y); } g.Title = r.Name; l.Told(); }
    }
    // In the list of groups the ticks are about whole groups: a file of a group is ticked with it
    public sealed class TwinText : ListText { readonly SameText t = new SameText(); public override string Kind(Rec r) { return ""; } public override string Detail(Rec r) { return t.Detail(r); } public override string Extra(Rec r) { return t.Extra(r); } }
    // The groups as a table for Excel
    public sealed class GroupsTable : Job
    {
        readonly PickList l; readonly string file; public GroupsTable(PickList l, string file) { this.l = l; this.file = file; Title = "Saving the list"; Total = l.Files.Count; }
        protected override void Run()
        {
            using (Table t = new Table(file, "csv", new string[] { "Group", "Content", "Choice", "File", "Status", "Size", "Changed", "Patient ID", "Patient name", "Study date" })) { for (int g = 0; g < l.Groups.Count && !Stop; g++) { FileGroup x = l.Groups[g]; for (int i = x.From; i < x.From + x.N; i++) { Rec r = l.Files[i]; Meta m = r.M ?? new Meta(); t.Row(new string[] { (g + 1).ToString(CultureInfo.InvariantCulture), x.Detail, x.Kind, r.Path, l.Text.Detail(r), r.Size.ToString(CultureInfo.InvariantCulture), ListText.Date(r.Time), m.PatientId ?? "", m.Patient ?? "", m.Date ?? "" }); Done++; } } if (!Stop) t.Finish(); }
        }
    }

    // ---- the copies of one group side by side
    public sealed class SideFile { public Rec Rec; public string Name { get { return Rec.Name; } } public string Path { get { return Rec.Path; } } public string Folder { get; set; } public string Facts { get; set; } public string Status { get; set; } public string Picture { get; set; } public Pic Pic; public bool Main { get { return Rec.Ok && !Rec.Dup; } } }
    public sealed class SideRow { public string Tag { get; set; } public string Name { get; set; } public string[] V { get; set; } }
    public sealed class SideJob : Job
    {
        readonly List<Rec> l; readonly string root; public readonly List<SideFile> Files = new List<SideFile>(); public readonly List<SideRow> Rows = new List<SideRow>(); public bool SamePicture; public string Note = "";
        public const int Most = 6; public SideJob(List<Rec> l, string root) { this.l = l.Take(Most).ToList(); this.root = root; Title = "Comparing the files"; if (l.Count > Most) Note = "The first " + Most + " of " + l.Count + " files are shown."; }
        static string Hex(SafeFileHandle f, long at, byte[] b, Func<bool> stop) { using (System.Security.Cryptography.SHA256 s = System.Security.Cryptography.SHA256.Create()) { Win.Seek(f, at); int n; while ((n = Win.Read(f, b, 0, b.Length)) > 0) { if (stop()) return null; s.TransformBlock(b, 0, n, null, 0); } s.TransformFinalBlock(b, 0, 0); return BitConverter.ToString(s.Hash); } }
        protected override void Run()
        {
            List<SortedDictionary<uint, string>> v = new List<SortedDictionary<uint, string>>(); List<string> pic = new List<string>(); byte[] buf = new byte[1 << 18]; string rt = Win.Join(root, "");
            using (Bench b = new Bench()) foreach (Rec r in l)
            {
                if (Stop) return; SideFile s = new SideFile(); s.Rec = r; string d = Win.Join(r.Dir, ""); s.Folder = d.StartsWith(rt, StringComparison.OrdinalIgnoreCase) ? d.Substring(rt.Length).TrimEnd('\\') : r.Dir; s.Facts = Many.Size(r.Size) + ", " + ListText.Date(r.Time); s.Picture = ""; s.Status = new SameText().Detail(r); Files.Add(s); SortedDictionary<uint, string> t = new SortedDictionary<uint, string>(); v.Add(t); pic.Add(null); int e;
                try
                {
                    using (SafeFileHandle f = Win.OpenRead(r.Path, out e))
                    {
                        if (f.IsInvalid) { s.Picture = Win.Text(e); continue; } Head h = b.H; if (h.Load(f) != Kind.Ok) { s.Picture = h.Why; continue; }
                        for (int i = 0; i < h.Count; i++) { El x = h.E[i]; if ((x.Tag & 0xFFFF) == 0 || x.Tag >> 16 == 0x7FE0 || t.ContainsKey(x.Tag)) continue; string vr = h.VrOf(i); bool big = vr == "SQ" || vr == "OB" || vr == "OW" || vr == "UN" || x.Len == 0xFFFFFFFF; string text = big ? "" : PicText.Nice(h.At(i), vr); if (big) { int end = Math.Min(x.End, h.N), from = Math.Min(x.Val, end); Hash64 a = new Hash64(); a.Add(h.B, from, end - from); text = "\u0001" + a.Value.ToString("x16") + "\u0001" + (end - from); } t[x.Tag] = text; }
                        if (h.PixelPos > 0 && !h.Deflated) pic[pic.Count - 1] = Hex(f, h.PixelPos, buf, delegate() { return Stop; });
                        if (Pixels.Has(h)) { Pixels p = new Pixels(h, h.Deflated ? null : f, b.F); int nw, nh; Scale.Size(p.W, p.H, p.Tall(), 260, out nw, out nh); Label.Mark mark = null; Pic q = b.Make(p, p.Frames / 2, nw, nh, ref mark, null), c = new Pic(); c.W = q.W; c.H = q.H; c.Rgb = q.Rgb; c.D = new byte[q.Stride * q.H]; Buffer.BlockCopy(q.D, 0, c.D, 0, c.D.Length); s.Pic = c; } else s.Picture = "The file has no picture";
                    }
                }
                catch (Unreadable u) { s.Picture = u.Message; } catch (DmException u) { s.Picture = u.Message; } catch (Exception) { s.Picture = "The picture cannot be shown"; } finally { b.Tidy(); }
            }
            SamePicture = pic.Count > 1 && pic.TrueForAll(delegate(string x) { return x != null && x == pic[0]; }); SortedDictionary<uint, int> all = new SortedDictionary<uint, int>(); foreach (SortedDictionary<uint, string> t in v) foreach (uint k in t.Keys) all[k] = 1;
            foreach (uint k in all.Keys) { string[] a = new string[v.Count]; bool same = true; for (int i = 0; i < a.Length; i++) { if (!v[i].TryGetValue(k, out a[i])) a[i] = "(not there)"; if (a[i] != a[0]) same = false; } if (same) continue; for (int i = 0; i < a.Length; i++) if (a[i].Length > 0 && a[i][0] == '\u0001') a[i] = a[i].Split('\u0001')[2] + " bytes of data"; else if (a[i].Length == 0) a[i] = "(empty)"; SideRow w = new SideRow(); w.Tag = Tags.Show(k); w.Name = Tags.Name(k); w.V = a; Rows.Add(w); }
        }
    }

    // ---- the work with ticked files
    // Copies, moves or deletes files. The folders are kept. A file that has changed since the scan is left alone. Result: the catalogue without the files that are gone
    public sealed class FilesJob : FileJob
    {
        readonly Catalog c; readonly State st; readonly List<Rec> files; readonly string how, target; Dictionary<Rec, Rec> kept; Room room; /* The list of duplicates: the job finds the kept files itself, because that takes seconds in a long list */ public PickList Dups; public long Made; public readonly ConcurrentQueue<Rec> Gone = new ConcurrentQueue<Rec>(); public Catalog Result; public int Different;
        public static long Sum(List<Rec> l) { long n = 0; foreach (Rec r in l) n += r.Size; return n; }
        // For the question before the work: "312 jpg, 1.2 GB", the most common first
        public static string[] Types(List<Rec> l, int most) { Dictionary<string, long[]> d = new Dictionary<string, long[]>(); foreach (Rec r in l) { string t = FileTypes.Of(r.Name); long[] v; if (!d.TryGetValue(t, out v)) d[t] = v = new long[2]; v[0]++; v[1] += r.Size; } List<string> o = d.OrderByDescending(delegate(KeyValuePair<string, long[]> k) { return k.Value[0]; }).Take(most).Select(delegate(KeyValuePair<string, long[]> k) { return k.Value[0].ToString("N0", CultureInfo.InvariantCulture) + " " + k.Key + ", " + Many.Size(k.Value[1]); }).ToList(); if (d.Count > most) o.Add((d.Count - most) + " more file types"); return o.ToArray(); }
        // Which file stays for each of the ticked ones
        public static Dictionary<Rec, Rec> Kept(PickList l) { DupText t = (DupText)l.Text; Dictionary<Rec, Rec> d = new Dictionary<Rec, Rec>(); foreach (FileGroup g in l.Groups) { Rec k = null; for (int i = g.From; i < g.From + g.N; i++) if (t.Kept.Contains(l.Files[i])) k = l.Files[i]; if (k != null) for (int i = g.From; i < g.From + g.N; i++) if (l.TickedAt(i) && l.Files[i] != k) d[l.Files[i]] = k; } return d; }
        // how: copy, move or delete. kept: for duplicates, the file that stays for each file. The two are compared byte for byte first
        public FilesJob(Catalog c, State st, string how, List<Rec> files, string target, Dictionary<Rec, Rec> kept) { this.c = c; this.st = st; this.how = how; this.files = files; this.target = target ?? ""; this.kept = kept; Total = files.Count; Title = how == "copy" ? "Copying files" : how == "move" ? "Moving files" : "Deleting files"; }
        protected override void Run()
        {
            if (how != "copy" && how != "move" && how != "delete") throw new DmException("Nothing to do"); if (Dups != null) kept = Kept(Dups); if (how != "copy") Allow(how == "move" ? "Moving originals" : "Deleting originals"); if (how != "delete") { Outside(c.Root, target); Win.ForgetFolders(); Win.MakeDir(target); if (Fs.SameFolder(c.Root, target)) throw new DmException("Choose another folder. The files are in this one."); room = new Room(this, target); }
            Watch(c.Root); Each(files, Math.Min(16, Speed.Max), delegate() { return Interlocked.Read(ref Done); }, One, null); if (how == "copy" || Gone.Count == 0) return; HashSet<Rec> gone = new HashSet<Rec>(Gone);
            // The kept file takes over what is known about the image
            if (kept != null && st != null) foreach (Rec r in gone) if (r.Ok && !r.Dup) st.Moved(r, kept[r]); if (st != null) st.Flush(); Now = "Saving"; Result = c.With(gone, null, st);
        }
        void One(Rec r, Tray w)
        {
            string p = r.Path; Info i; int e = Fs.Stat(p, out i); if (e != 0) throw new DmException(Win.Text(e)); if (i.Size != r.Size || i.Written != r.Time) throw new DmException("The file has changed since the scan");
            if (kept != null)
            {
                Rec k; if (!kept.TryGetValue(r, out k) || k == r) throw new DmException("Nothing says which file is kept"); int a, b; Info x, y; using (SafeFileHandle f = Win.OpenRead(p, out a)) using (SafeFileHandle g = Win.OpenRead(k.Path, out b)) { if (f.IsInvalid) throw new DmException(Win.Text(a)); if (g.IsInvalid) throw new DmException("The file that is kept cannot be read: " + k.Path); if (!Fs.Get(f, out x) || !Fs.Get(g, out y) || x.Same(y) && x.Links < 2) throw new DmException("It is the same file as the one that is kept"); if (!Fs.Equal(f, g, w.Buf)) { Interlocked.Increment(ref Different); throw new DmException("The content is not the same as in the file that is kept: " + k.Path); } }
            }
            else if (how == "delete")
            {
                if (r.Kind == Kind.Ok || r.Kind == Kind.Clash) throw new DmException("A DICOM image is only deleted when the same image is kept"); if (r.Kind == Kind.NotDicom) { Kind k = w.H.Load(p); if (k != Kind.NotDicom) throw new DmException("The file may be a DICOM image, so it is not deleted"); }
            }
            if (how == "delete") { e = Win.Delete(p); if (e != 0) throw new DmException(Win.Text(e)); } else FixJob.Place(p, Win.Join(target, EditJob.Rel(c.Root, p)), how == "move", w, room);
            if (how != "copy") Gone.Enqueue(r); Interlocked.Increment(ref Made); Interlocked.Add(ref Bytes, r.Size);
        }
    }

    // ---- archives
    public sealed class ArchiveInfo { public int Files, Images, Archives; public long Size; public string Why = "", Status = ""; }
    // What is known about each archive, and how far the unpacking has come
    public sealed class ArchiveText : ListText
    {
        public readonly ConcurrentDictionary<Rec, ArchiveInfo> Info = new ConcurrentDictionary<Rec, ArchiveInfo>(); ArchiveInfo Of(Rec r) { ArchiveInfo i; return Info.TryGetValue(r, out i) ? i : null; }
        public override string Kind(Rec r) { ArchiveInfo i = Of(r); return i == null ? "" : i.Status.StartsWith("Unpacked", StringComparison.Ordinal) ? "Unpacked" : i.Why.Length > 0 ? "Cannot be unpacked" : i.Images > 0 ? "With images" : i.Archives > 0 ? "With other archives" : "Without images"; }
        public override string Detail(Rec r) { ArchiveInfo i = Of(r); return i == null ? "" : i.Status.Length > 0 ? i.Status : i.Why.Length > 0 ? i.Why : i.Images > 0 ? "Waiting" : i.Archives > 0 ? "Holds " + i.Archives + (i.Archives == 1 ? " archive" : " archives") : "No DICOM images"; }
        public override long Count(Rec r) { ArchiveInfo i = Of(r); return i == null || i.Why.Length > 0 ? -1 : i.Images; }
        public override string Extra(Rec r) { ArchiveInfo i = Of(r); return i == null || i.Size == 0 ? "" : Many.Size(i.Size); }
        // Images and bytes in the archives: what unpacking needs
        public long[] Sum(List<Rec> l) { long[] o = new long[2]; foreach (Rec r in l) { ArchiveInfo i = Of(r); if (i != null) { o[0] += i.Images; o[1] += i.Size; } } return o; }
    }
    // Looks inside archives without unpacking them. Office files are archives too, so only those with images are ticked
    public sealed class ArchivesJob : Job
    {
        static readonly ConcurrentDictionary<string, ArchiveInfo> known = new ConcurrentDictionary<string, ArchiveInfo>(StringComparer.OrdinalIgnoreCase);
        internal static readonly ConcurrentDictionary<string, string> Unpacked = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // archives that have been unpacked since the program started
        internal static string Key(Rec r) { return r.Path + "|" + r.Size + "|" + r.Time; }
        readonly Catalog c; readonly string source; public PickList List; public ArchiveText Text = new ArchiveText(); public string Root = ""; public int With;
        // source: "" = those that the scan found, otherwise a folder or an archive
        public ArchivesJob(Catalog c, string source) { this.c = c; this.source = source ?? ""; Title = "Looking inside the archives"; }
        protected override void Run()
        {
            List<Rec> l = source.Length == 0 ? c == null ? new List<Rec>() : c.Where("zip") : Find(); if (source.Length == 0) Root = c == null ? "" : c.Root; Total = l.Count; int next = -1;
            All(Math.Min(Math.Max(1, l.Count), Math.Min(8, Speed.Max)), delegate(int i) { while (Hold()) { int k = Interlocked.Increment(ref next); if (k >= l.Count) return; Rec r = l[k]; if (i == 0) Now = r.Dir; string key = Key(r); ArchiveInfo a, b; if (!known.TryGetValue(key, out a)) { a = Look(r.Path, delegate() { return Stop; }); if (a == null) return; if (known.Count > 200000) known.Clear(); known[key] = a; } b = new ArchiveInfo(); b.Files = a.Files; b.Images = a.Images; b.Archives = a.Archives; b.Size = a.Size; b.Why = a.Why; string was; if (Unpacked.TryGetValue(key, out was)) b.Status = was; Text.Info[r] = b; if (b.Images > 0 || b.Archives > 0) Interlocked.Increment(ref With); Interlocked.Increment(ref Done); } }); if (Stop) return;
            PickList p = new PickList(l, Root, Text); p.Tick(delegate(Rec r) { string k = Text.Kind(r); return k == "With images" || k == "With other archives"; }, true); List = p;
        }
        List<Rec> Find()
        {
            List<Rec> o = new List<Rec>(); Info i; if (Fs.Stat(source, out i) != 0) throw new DmException("The folder or file cannot be found: " + source); if ((i.Attr & 16) == 0) { Root = Win.Parent(source); Rec r = Make(source); if (r == null) throw new DmException("The file is not a zip archive: " + source); o.Add(r); return o; }
            Root = source; List<string> all = Files.Tree(source, delegate() { return Stop; }); Rec[] f = new Rec[all.Count]; int next = -1; All(Math.Min(16, Speed.Max), delegate(int t) { while (!Stop) { int k = Interlocked.Increment(ref next); if (k >= f.Length) return; f[k] = Make(all[k]); } }); foreach (Rec r in f) if (r != null) o.Add(r); return o;
        }
        static Rec Make(string p) { Info i; int e; byte[] b = new byte[4]; using (SafeFileHandle h = Win.OpenRead(p, out e)) { if (h.IsInvalid || !Fs.Get(h, out i) || Win.Read(h, b, 0, 4) < 4 || b[0] != 0x50 || b[1] != 0x4B || b[2] != 3 || b[3] != 4) return null; } Rec r = new Rec(); r.Dir = Win.Parent(p); r.Name = p.Substring(p.LastIndexOf('\\') + 1); r.Size = i.Size; r.Time = i.Written; r.Kind = Dm.Kind.Zip; return r; }
        // Null = stopped
        static ArchiveInfo Look(string p, Func<bool> stop)
        {
            ArchiveInfo a = new ArchiveInfo(); int e; SafeFileHandle f = Win.OpenRead(p, out e); if (f.IsInvalid) { f.Dispose(); a.Why = Win.Text(e); return a; }
            try
            {
                byte[] b = new byte[136]; using (FileStream s = new FileStream(f, FileAccess.Read, 1 << 14)) using (ZipArchive z = new ZipArchive(s, ZipArchiveMode.Read)) foreach (ZipArchiveEntry x in z.Entries)
                {
                    if (stop()) return null; if (x.Name.Length == 0) continue; a.Files++; a.Size += x.Length; if (x.Length < 132) continue; int n = 0, k; try { using (Stream o = x.Open()) while (n < b.Length && (k = o.Read(b, n, b.Length - n)) > 0) n += k; } catch (InvalidDataException) { a.Why = "It has a password or is damaged"; return a; }
                    if (n >= 132 && b[128] == 0x44 && b[129] == 0x49 && b[130] == 0x43 && b[131] == 0x4D) { if (!x.Name.Equals("DICOMDIR", StringComparison.OrdinalIgnoreCase)) a.Images++; } else if (n > 8 && (b[0] == 8 && b[1] == 0 && b[3] == 0 || b[0] == 2 && b[1] == 0 && b[3] == 0) || x.Name.EndsWith(".dcm", StringComparison.OrdinalIgnoreCase)) a.Images++; else if (b[0] == 0x50 && b[1] == 0x4B && b[2] == 3 && b[3] == 4 && x.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) a.Archives++;
                }
            }
            catch (InvalidDataException) { a.Why = "It is damaged or not a whole archive"; } catch (Exception x) { a.Why = x.Message; } return a;
        }
    }
}