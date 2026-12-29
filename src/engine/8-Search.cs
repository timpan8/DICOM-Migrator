namespace Dm
{
    // One study in the answer of a search
    public sealed class HitRow
    {
        public string Clinic { get; internal set; } public string Patient { get; internal set; } public string PatientId { get; internal set; } public string Date { get; internal set; } public string Accession { get; internal set; } public string About { get; internal set; } public string Study { get; internal set; }
        public int Images { get; internal set; } public int Sent { get; internal set; } public string Status { get; internal set; } public string Level { get; internal set; } public int Left { get { return Images - Sent; } }
        internal Meta M; internal int Day, Errors, Need, Right, Wrong, Same, Waits, Values; internal Rec One; internal readonly HashSet<string> Names = new HashSet<string>(StringComparer.Ordinal);
        public Rec First { get { return One; } } public string[] InFiles { get { return Names.ToArray(); } }
        // Found in the database, in another folder than the one that is open. Then only the folder can be opened
        public string Archive { get; private set; } public bool Far { get { return !string.IsNullOrEmpty(Archive); } }
        public static HitRow Of(SqlHit h) { HitRow r = new HitRow(); r.Archive = h.Archive; r.Patient = (h.Patient ?? "").Replace('^', ' ').Trim(); r.PatientId = h.PatientId; r.Date = SearchJob.Dash(h.Date ?? ""); r.Clinic = h.Clinic; r.Accession = h.Accession; r.Study = h.StudyUid; r.About = (h.Modality + " " + h.Study).Trim(); r.Images = (int)Math.Min(int.MaxValue, h.Images); r.Sent = r.Images; r.Status = "In another folder"; r.Level = ""; return r; }
        // The rows of the open folder first, then those of other folders
        public static List<HitRow> Join(IEnumerable<HitRow> here, IEnumerable<SqlHit> all, string open) { List<HitRow> l = here == null ? new List<HitRow>() : new List<HitRow>(here); if (all != null) foreach (SqlHit h in all) if (!string.Equals((h.Archive ?? "").TrimEnd('\\'), (open ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) l.Add(Of(h)); return l; }
        static string N(long n) { return n.ToString("N0", CultureInfo.InvariantCulture); }
        internal void Say()
        {
            Level = "warn"; if (Images == 0 && Waits > 0) Status = N(Waits) + " held back"; else if (Images == 0) Status = Same > 0 ? "Same ID as others" : "No images to send"; else if (Errors > 0) { Status = N(Errors) + (Errors == 1 ? " error" : " errors"); Level = "bad"; } else if (Wrong > 0) { Status = N(Wrong) + " missing in the PACS"; Level = "bad"; } else if (Values > 0) { Status = "Other values in the PACS"; Level = "bad"; }
            else if (Need + Waits > 0) Status = N(Need + Waits) + " held back"; else if (Sent == 0 && Right == 0) { Status = "Not sent"; Level = ""; } else if (Right >= Images) { Status = "In the PACS"; Level = "ok"; } else if (Sent >= Images) { Status = "Sent, not checked"; Level = ""; } else Status = (100L * Sent / Images) + " % sent";
        }
    }

    // Finds studies in the list that is in memory. No files are read and nothing is kept between two searches, so it costs nothing until it is used.
    // Every word has to be found, in any of: patient, patient ID, owner, accession number, clinic (as in the files or as linked), and the date.
    public sealed class SearchJob : Job
    {
        const int PStudy = 0, PPatient = 1, PId = 2, PDate = 3, PAcc = 4, PBirth = 5, POwner = 6;   // the order of the texts in Meta.Own
        static readonly byte[] low = Low(); static byte[] Low() { byte[] b = new byte[256]; for (int i = 0; i < 256; i++) b[i] = (byte)(i >= 65 && i <= 90 || i >= 192 && i <= 222 && i != 215 ? i + 32 : i); return b; }
        sealed class Word { public string Text; public char[] Low; public bool Thin; public string Day = ""; public bool Uid; }
        readonly Catalog c; readonly Dictionary<string, string> map; readonly int max; readonly List<Word> words = new List<Word>();
        public readonly string Query; public readonly List<HitRow> Rows = new List<HitRow>(); public int Found; public long Images;
        // map: name in the files -> clinic, null when clinics are not used
        public SearchJob(Catalog c, string q, Dictionary<string, string> map, int max)
        {
            this.c = c; this.map = map; this.max = max; Query = q ?? ""; Title = "Searching";
            foreach (string s in Query.Split(new char[] { ' ', '\t', '^', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (words.Count == 16) break; Word w = new Word(); w.Text = s; w.Low = s.ToLowerInvariant().ToCharArray(); w.Thin = Array.TrueForAll(w.Low, delegate(char x) { return x < 256; }); w.Day = DayOf(s); w.Uid = s.Length >= 8 && s.IndexOf('.') > 0 && Array.TrueForAll(s.ToCharArray(), delegate(char x) { return x == '.' || x >= '0' && x <= '9'; }); words.Add(w);
            }
        }
        // 2019, 2019-03, 201903, 2019-03-14 and 20190314 are the beginning of a date
        internal static string DayOf(string s)
        {
            string d = s.Replace("-", ""); if (d.Length != 4 && d.Length != 6 && d.Length != 8) return ""; foreach (char x in d) if (x < '0' || x > '9') return ""; int y = int.Parse(d.Substring(0, 4)); if (y < 1900 || y > 2099) return ""; if (d.Length > 4) { int m = int.Parse(d.Substring(4, 2)); if (m < 1 || m > 12) return ""; } return d;
        }
        static bool Has(byte[] b, int p, Word w, bool start)
        {
            int n = b[p], k = w.Low.Length; bool wide = n == 255; if (n < 254) p++; else { n = b[p + 1] | b[p + 2] << 8 | b[p + 3] << 16; p += 4; } if (n < k || (!w.Thin && !wide)) return false; int last = start ? 0 : n - k; char a = w.Low[0];
            if (!wide) { for (int i = 0; i <= last; i++) { if (low[b[p + i]] != a) continue; int j = 1; while (j < k && low[b[p + i + j]] == w.Low[j]) j++; if (j == k) return true; } return false; }
            for (int i = 0; i <= last; i++) { int j = 0; while (j < k && char.ToLowerInvariant((char)(b[p + 2 * (i + j)] | b[p + 2 * (i + j) + 1] << 8)) == w.Low[j]) j++; if (j == k) return true; } return false;
        }
        static bool Day(byte[] b, int p, string d) { if (b[p] >= 254 || b[p] < d.Length) return false; for (int i = 0; i < d.Length; i++) if (b[p + 1 + i] != d[i]) return false; return true; }
        static int Number(byte[] b, int p) { if (b[p] != 8) return 0; int n = 0; for (int i = 1; i <= 8; i++) { int x = b[p + i] - 48; if (x < 0 || x > 9) return 0; n = 10 * n + x; } return n; }
        string Clinic(string place) { string s; return map != null && map.TryGetValue(place, out s) ? s : Splits.Text(place); }
        int Clinics(string place) { string to = Clinic(place), name = Splits.Text(place); int m = 0; for (int i = 0; i < words.Count; i++) if (name.IndexOf(words[i].Text, StringComparison.OrdinalIgnoreCase) >= 0 || to.IndexOf(words[i].Text, StringComparison.OrdinalIgnoreCase) >= 0) m |= 1 << i; return m; }
        // Does it have all the words?
        bool Fits(Meta m, int known, int all, int[] at)
        {
            if (known == all) return true; byte[] b = m.Own; int p = 0; for (int i = 0; i <= POwner; i++) { at[i] = p; p = Pack.Next(b, p); }
            for (int i = 0; i < words.Count; i++)
            {
                if ((known >> i & 1) != 0) continue; Word w = words[i];
                if (!(Has(b, at[PId], w, false) || Has(b, at[PPatient], w, false) || (w.Day.Length > 0 && Day(b, at[PDate], w.Day)) || Has(b, at[PAcc], w, false) || Has(b, at[POwner], w, false) || (w.Uid && Has(b, at[PStudy], w, true)))) return false;
            }
            return true;
        }
        sealed class Spot { public int Day; public Meta M; }
        protected override void Run()
        {
            if (words.Count == 0 || c == null) return; List<Meta> l = c.Metas; int all = (1 << words.Count) - 1, parts = Math.Max(1, Math.Min(Environment.ProcessorCount, l.Count / 5000)); Dictionary<Key, Spot>[] got = new Dictionary<Key, Spot>[parts];
            All(parts, delegate(int t)
            {
                Dictionary<Key, Spot> d = got[t] = new Dictionary<Key, Spot>(); Dictionary<string, int> cl = new Dictionary<string, int>(StringComparer.Ordinal); string[] last = null; string part = null; int known = 0; int[] at = new int[POwner + 1]; int from = (int)((long)l.Count * t / parts), to = (int)((long)l.Count * (t + 1) / parts);
                for (int i = from; i < to; i++)
                {
                    if ((i & 1023) == 0 && Stop) return; Meta m = l[i]; if (m.Files == 0 || m.Loose) continue; if (m.Common != last || (object)m.place != (object)part) { last = m.Common; part = m.place; string n = m.Place; if (!cl.TryGetValue(n, out known)) cl[n] = known = Clinics(n); }
                    if (!Fits(m, known, all, at)) continue; Key k = m.StudyKey; if (d.ContainsKey(k)) continue; byte[] b = m.Own; int p = 0; for (int j = 0; j < PDate; j++) p = Pack.Next(b, p); Spot s = new Spot(); s.Day = Number(b, p); s.M = m; d[k] = s;
                }
            }); if (Stop) return;
            Dictionary<Key, Spot> hit = got[0]; for (int i = 1; i < parts; i++) { foreach (KeyValuePair<Key, Spot> k in got[i]) if (!hit.ContainsKey(k.Key)) hit[k.Key] = k.Value; got[i] = null; } Found = hit.Count; if (Found == 0) return;
            // Only the newest are shown. Then all series of these studies are found, also those without the words
            Dictionary<Key, HitRow> top = new Dictionary<Key, HitRow>(); foreach (KeyValuePair<Key, Spot> k in Found <= max ? (IEnumerable<KeyValuePair<Key, Spot>>)hit : Newest(hit)) { HitRow r = new HitRow(); r.M = k.Value.M; r.Day = k.Value.Day; top[k.Key] = r; } hit = null;
            Dictionary<Meta, HitRow>[] some = new Dictionary<Meta, HitRow>[parts]; All(parts, delegate(int t) { Dictionary<Meta, HitRow> d = some[t] = new Dictionary<Meta, HitRow>(); int from = (int)((long)l.Count * t / parts), to = (int)((long)l.Count * (t + 1) / parts); for (int i = from; i < to; i++) { if ((i & 1023) == 0 && Stop) return; Meta m = l[i]; HitRow r; if (m.Loose || !top.TryGetValue(m.StudyKey, out r)) continue; d[m] = r; lock (r) r.Names.Add(m.Place); } }); if (Stop) return;
            Dictionary<Meta, HitRow> of = some[0]; for (int i = 1; i < parts; i++) foreach (KeyValuePair<Meta, HitRow> k in some[i]) of[k.Key] = k.Value;
            List<Rec> f = c.Files; int cut = Math.Max(1, Math.Min(Environment.ProcessorCount, f.Count / 50000)); All(cut, delegate(int t)
            {
                Meta last = null; HitRow r = null; int from = (int)((long)f.Count * t / cut), to = (int)((long)f.Count * (t + 1) / cut);
                for (int i = from; i < to; i++) { if ((i & 0xFFFF) == 0 && Stop) return; Rec x = f[i]; if (x.M != last) { last = x.M; r = null; if (last != null) of.TryGetValue(last, out r); } if (r != null) lock (r) Count(r, x); }
            }); if (Stop) return;
            foreach (HitRow r in top.Values) { Meta m = r.M; r.Clinic = map == null && m.Place.Length == 0 ? "" : Clinic(m.Place); r.Patient = m.Patient.Replace('^', ' ').Trim(); r.PatientId = m.PatientId; r.Date = Dash(m.Date); r.Accession = m.Accession; r.Study = m.Study; r.About = (m.Modality + " " + m.Description).Trim(); r.Say(); Rows.Add(r); }
            Rows.Sort(delegate(HitRow a, HitRow b) { return a.Day != b.Day ? b.Day.CompareTo(a.Day) : string.Compare(a.Patient, b.Patient, StringComparison.OrdinalIgnoreCase); });
        }
        static void Count(HitRow r, Rec x) { if (x.Kind == Kind.Held || SameWhy.Waits(x)) r.Waits++; if (x.Kind == Kind.Clash) { r.Same++; if (r.One == null) r.One = x; return; } if (!x.Ok || x.Dup) return; r.Images++; if (r.One == null || !r.One.Ok) r.One = x; if (x.Sent) r.Sent++; if (x.Error) r.Errors++; if (x.Need) r.Need++; int c = Report.Of(x); if (c == 1 || c == 4) r.Right++; else if (c == 2 || c == 3) r.Wrong++; else if (c == 6) r.Values++; }
        IEnumerable<KeyValuePair<Key, Spot>> Newest(Dictionary<Key, Spot> d)
        {
            int[] days = new int[d.Count]; int i = 0; foreach (Spot s in d.Values) days[i++] = s.Day; Array.Sort(days); int least = days[days.Length - max], same = 0; for (i = days.Length - max; i < days.Length && days[i] == least; i++) same++;
            foreach (KeyValuePair<Key, Spot> k in d) if (k.Value.Day > least || (k.Value.Day == least && same-- > 0)) yield return k;
        }
        internal static string Dash(string d) { return d.Length == 8 ? d.Substring(0, 4) + "-" + d.Substring(4, 2) + "-" + d.Substring(6) : d; }
    }

    // The files of one study. Send: only the images that are left to send
    public sealed class StudyFiles : Job
    {
        readonly Catalog c; readonly string study; public readonly List<Rec> Recs = new List<Rec>(); public StudyFiles(Catalog c, string study) { this.c = c; this.study = study; Title = "Finding the files"; }
        protected override void Run() { foreach (Rec r in c.Files) { if (Stop) return; if (r.Image && Home.InStudy(r, study)) Recs.Add(r); } }
    }

    // Images whose clinic name in the file is not the name of the clinic they are linked to. Fixed: those with a corrected copy
    public sealed class OldNames : Job
    {
        readonly Catalog c; readonly Dictionary<string, string> map; public long Old, Fixed; public OldNames(Catalog c, Dictionary<string, string> map) { this.c = c; this.map = map; Title = "Counting"; }
        protected override void Run()
        {
            HashSet<string> odd = new HashSet<string>(StringComparer.Ordinal); foreach (KeyValuePair<string, string> k in map) if (k.Value != k.Key && k.Value != "(no clinic)" && !(Splits.IsPart(k.Key) && (k.Value == Splits.Text(k.Key).Trim() || k.Value == Splits.Base(k.Key)))) odd.Add(k.Key); if (odd.Count == 0) return;
            List<Rec> f = c.Files; int cut = Math.Max(1, Math.Min(Environment.ProcessorCount, f.Count / 50000)); All(cut, delegate(int t)
            {
                Meta last = null; bool on = false; long a = 0, b = 0; int from = (int)((long)f.Count * t / cut), to = (int)((long)f.Count * (t + 1) / cut);
                for (int i = from; i < to; i++) { if ((i & 0xFFFF) == 0 && Stop) return; Rec r = f[i]; if (r.M != last) { last = r.M; on = last != null && odd.Contains(last.Place); } if (on && r.Ok && !r.Dup) { if (r.Changed) b++; else if (!r.Sent) a++; } } Interlocked.Add(ref Old, a); Interlocked.Add(ref Fixed, b);
            });
        }
    }

    public static class Home
    {
        [ThreadStatic] static Meta lastM; [ThreadStatic] static string lastS; [ThreadStatic] static bool lastY;
        public static bool InStudy(Rec r, string study) { if (r.M == null) return false; if (r.M != lastM || (object)lastS != (object)study) { lastM = r.M; lastS = study; lastY = r.M.Study == study; } return lastY; }
        // Names that somebody has to look at: a suggestion that is not accepted, or no clinic at all
        public static int Loose(IEnumerable<NameRow> l) { int n = 0; foreach (NameRow r in l) if (r.How == "Suggestion" || r.Clinic.Length == 0) n++; return n; }
        // What is sent when only one clinic or one study is chosen. Works also when the clinic is not ticked. The rest of the sending is the same as always
        public static SendList Part(Board b, Catalog c, bool one, string def, string clinic, string[] names, string study)
        {
            if (string.IsNullOrEmpty(study)) study = null; SendList all = b.ToSend(one, def), s = new SendList(); s.Ae = all.Ae; HashSet<string> want = names == null ? null : new HashSet<string>(names, StringComparer.Ordinal); SortedSet<string> used = new SortedSet<string>(StringComparer.Ordinal); HashSet<string> none = new HashSet<string>(StringComparer.Ordinal); Dictionary<string, int[]> p = c.Progress();
            foreach (KeyValuePair<string, string> k in b.Map) { if (want != null ? !want.Contains(k.Key) : k.Value != clinic) continue; string a; if (!s.Ae.TryGetValue(k.Key, out a) || a.Length == 0) { none.Add(k.Value); continue; } s.Names.Add(k.Key); used.Add(a); int[] x; if (study == null && p.TryGetValue(k.Key, out x)) { s.Images += x[0]; s.Sent += x[1]; } }
            if (study != null) foreach (Rec r in c.For(s.Names)) if (InStudy(r, study)) { s.Images++; if (r.Sent) s.Sent++; } s.Used = used.ToArray(); s.Missing = none.Count; return s;
        }
        public static IEnumerable<Rec> Only(IEnumerable<Rec> l, string study) { foreach (Rec r in l) if (InStudy(r, study)) yield return r; }
        // What a folder would lead to, for the guide: "ok", "new" (is created), "busy" (has files already) or "!why not"
        public static string Folder(string path, bool write)
        {
            int e = Win.Look(path); if (e == 0) { bool any = false; int x = Win.Each(path, false, delegate(byte[] b, int at, int chars, uint attr, uint tag, long size, long time, long id) { any = true; return false; }); if (x != 0 && !any) return "!" + Win.Text(x); return any ? "busy" : "ok"; }
            if (!write || (e != 2 && e != 3)) return "!" + Win.Text(e); string up = Win.Parent(path); if (up.Length == 0 || up == path) return "!" + Win.Text(e); int u = Win.Look(up); return u == 0 ? "new" : "!" + (u == 2 || u == 3 ? "The folder above it does not exist either" : Win.Text(u));
        }
    }
    // Asks the disk or the server about a folder without making the window wait
    public sealed class FolderLook : Job { public readonly string Path; readonly bool write; public string Text = ""; public FolderLook(string path, bool write) { Path = path; this.write = write; Title = "Looking at the folder"; } protected override void Run() { Text = Home.Folder(Path, write); } }

    // The rows of the clinic list on the Send page. One Rec for every clinic, so the common list can be used as it is
    public sealed class ClinicText : ListText
    {
        readonly Dictionary<Rec, ClinicRow> of = new Dictionary<Rec, ClinicRow>(); public string Def = ""; public const string Own = "Own AE title", NoOwn = "No own AE title", Loose = "Part that is not linked"; HashSet<string> parts;
        public static PickList Make(IEnumerable<ClinicRow> rows, string def, HashSet<string> parts) { ClinicText t = new ClinicText(); t.Def = def; t.parts = parts; List<Rec> l = new List<Rec>(); Folder d = new Folder(""); foreach (ClinicRow c in rows) { Rec r = new Rec(); r.D = d; r.Name = c.Name; t.of[r] = c; l.Add(r); } PickList p = new PickList(l, "", t); HashSet<Rec> on = new HashSet<Rec>(); foreach (Rec r in l) if (t.of[r].On) on.Add(r); p.Tick(on.Contains, true); return p; }
        public ClinicRow Row(Rec r) { return of[r]; }
        public override string Kind(Rec r) { return of[r].Ae.Length > 0 ? Own : (parts.Contains(of[r].Name) ? Loose : NoOwn); }
        public override string Detail(Rec r) { string a = of[r].Ae; bool p = parts.Contains(of[r].Name); return a.Length > 0 ? a : (Def.Length > 0 ? Def + (p ? " (not linked)" : " (as above)") : (p ? "(none, not linked)" : "(none)")); }
        public override string Extra(Rec r) { ClinicRow c = of[r]; string s = c.Status; return s.Length == 0 ? "Not sent" : (s.EndsWith("%", StringComparison.Ordinal) ? s + " sent" : s); }
        public override long Count(Rec r) { return of[r].Files; }
        // The clinics that the ticks belong to now
        public static bool Same(PickList p, IList<ClinicRow> rows, HashSet<string> parts) { ClinicText t = p.Text as ClinicText; if (t == null || !t.parts.SetEquals(parts) || p.Files.Count != rows.Count) return false; for (int i = 0; i < rows.Count; i++) if (!object.ReferenceEquals(t.of[p.Files[i]], rows[i])) return false; return true; }
        // The ticks in the list to the clinics and back. True when something was changed
        public bool ToBoard(PickList p, Board b) { List<ClinicRow> on = new List<ClinicRow>(), off = new List<ClinicRow>(); for (int i = 0; i < p.Files.Count; i++) { ClinicRow c = of[p.Files[i]]; if (c.On == p.TickedAt(i)) continue; if (c.On) off.Add(c); else on.Add(c); } if (on.Count + off.Count == 0) return false; b.Many(delegate { foreach (ClinicRow c in on) c.On = true; foreach (ClinicRow c in off) c.On = false; }); return true; }
        public void FromBoard(PickList p) { bool odd = false; for (int i = 0; i < p.Files.Count; i++) if (of[p.Files[i]].On != p.TickedAt(i)) { odd = true; break; } if (!odd) return; p.Tick(delegate(Rec r) { return of[r].On; }, true); p.Tick(delegate(Rec r) { return !of[r].On; }, false); }
        // Ticked and shown now by the search and the filter
        public List<ClinicRow> Chosen(PickList p) { List<ClinicRow> l = new List<ClinicRow>(); foreach (object o in p.Rows) { PickRow r = (PickRow)o; if (r.On == true) l.Add(of[r.Rec]); } return l; }
        public static void SetAe(Board b, IEnumerable<ClinicRow> l, string ae) { List<ClinicRow> x = l.ToList(); b.Many(delegate { foreach (ClinicRow c in x) c.Ae = ae; }); }
    }

    // Several lists at once: one sheet for each in Excel, one file for each in CSV and JSON
    public sealed class ListSave : Job
    {
        readonly Catalog c; readonly State st; readonly Dictionary<string, string> map; readonly List<string[]> clinics = new List<string[]>(); readonly Fixes fixes; readonly List<Change> tried = new List<Change>(); readonly string log, file, fmt, source, per; readonly string[] what; readonly HashSet<string> names; readonly uint[] tags;
        public readonly List<string> Saved = new List<string>(); public long RowCount; public TagAsk Ask; Table t; long hold;
        // names: only the files with these clinic names, null = all. tried: what the last test run would change. source: the folder that tags are read from, "" = the files in the list
        public ListSave(Catalog c, State st, Board b, Fixes fixes, System.Collections.IEnumerable tried, string log, string def, string[] what, string[] names, string file, string fmt, string source, uint[] tags, string per)
        {
            this.c = c; this.st = st; map = b.Map; this.fixes = fixes; this.log = log; this.what = what; this.names = names == null ? null : new HashSet<string>(names, StringComparer.Ordinal); this.file = file; this.fmt = fmt; this.source = source; this.tags = tags; this.per = per; Title = "Saving the lists";
            foreach (ClinicRow r in b.Clinics) clinics.Add(new string[] { r.Name, r.Ae.Length > 0 ? r.Ae : def, r.On ? "Yes" : "No" }); if (tried != null) foreach (object o in tried) { Change x = o as Change; if (x != null) this.tried.Add(x); }
        }
        bool In(Meta m) { return names == null || (m != null && names.Contains(m.Place)); }
        string Cl(string n) { string s; return map.TryGetValue(n, out s) ? s : Splits.Text(n); }
        void Begin(string id, string title, params string[] head)
        {
            if (fmt == "xlsx") { if (t == null) t = new Table(file, fmt, head); t.Next(title, head); return; } End(); string f = file; if (what.Length > 1) { string d = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file)) + "-" + id, x = Path.GetExtension(file); f = d + x; for (int i = 2; File.Exists(f); i++) f = d + "-" + i + x; } t = new Table(f, fmt, head); Saved.Add(f);
        }
        void End() { if (t == null) return; t.Finish(); t.Dispose(); t = null; }
        bool Row(params string[] v) { t.Row(v); RowCount++; Done++; return (++hold & 255) != 0 || Hold(); }
        protected override void Run()
        {
            try { foreach (string w in what) { if (!Hold()) return; One(w); if (Stop) return; } if (fmt == "xlsx") Saved.Add(file); End(); } finally { if (t != null) t.Dispose(); }
        }
        void One(string w)
        {
            if (w == "clinics")
            {
                Begin(w, "Clinics", "Clinic", "AE title", "Chosen", "Images", "Sent", "Not sent", "Errors", "Confirmed in the PACS", "Missing or different", "Other values in the PACS"); Dictionary<string, long[]> n = new Dictionary<string, long[]>(StringComparer.Ordinal); Meta last = null; long[] a = null;
                foreach (Rec r in c.Files) { if (Stop) return; if (!r.Ok || r.Dup || !In(r.M)) continue; if (r.M != last) { last = r.M; string k = Cl(last.Place); if (!n.TryGetValue(k, out a)) n[k] = a = new long[6]; } a[0]++; if (r.Sent) a[1]++; if (r.Error) a[2]++; int x = Report.Of(r); if (x == 1 || x == 4) a[3]++; else if (x == 2 || x == 3) a[4]++; else if (x == 6) a[5]++; }
                foreach (string[] k in clinics) if (n.TryGetValue(k[0], out a)) if (!Row(k[0], k[1], k[2], a[0].ToString(), a[1].ToString(), (a[0] - a[1]).ToString(), a[2].ToString(), a[3].ToString(), a[4].ToString(), a[5].ToString())) return;
            }
            else if (w == "names") { Begin("clinic-names", "Names in files", "Name in files", "Files", "Clinic"); foreach (KeyValuePair<string, int> k in c.Names()) if (names == null || names.Contains(k.Key)) if (!Row(Splits.Text(k.Key), k.Value.ToString(), Cl(k.Key))) return; }
            else if (w == "studies")
            {
                Begin(w, "Studies", "Clinic", "Patient ID", "Patient", "Study date", "Modality", "Description", "Images", "Sent", "Errors", "Study UID"); Dictionary<Key, int[]> n = new Dictionary<Key, int[]>(); Dictionary<Key, Meta> m = new Dictionary<Key, Meta>(); Meta last = null; int[] x = null;
                foreach (Rec r in c.Files) { if (Stop) return; if (!r.Ok || r.Dup || !In(r.M)) continue; if (r.M != last) { last = r.M; Key k = last.StudyKey; if (!n.TryGetValue(k, out x)) { n[k] = x = new int[3]; m[k] = last; } } x[0]++; if (r.Sent) x[1]++; if (r.Error) x[2]++; }
                foreach (KeyValuePair<Key, int[]> k in n) { Meta a = m[k.Key]; if (!Row(Cl(a.Place), a.PatientId, a.Patient, a.Date, a.Modality, a.Description, k.Value[0].ToString(), k.Value[1].ToString(), k.Value[2].ToString(), a.Study)) return; }
            }
            else if (w == "changes")
            {
                Begin("changed-tags", "Changed tags", "From", "Tag", "Name", "Change", "Old value", "New value", "File"); if (fixes != null)
                {
                    foreach (Rule r in fixes.Rules) { if (r.Set == "anon") { if (!Row("Anonymise", Tags.Show(r.Tag), Tags.Name(r.Tag), How(r.How), "", "", "")) return; continue; } if (r.Map == null) { if (!Row("Saved correction", Tags.Show(r.Tag), Tags.Name(r.Tag), How(r.How), r.Find, r.How == "empty" ? "" : r.Value, "")) return; } else foreach (KeyValuePair<string, string> k in r.Map) if (!Row("Saved correction", Tags.Show(r.Tag), Tags.Name(r.Tag), How(r.How), k.Key, k.Value, "")) return; }
                    foreach (KeyValuePair<string, string> k in fixes.Clinic) if (names == null || names.Contains(k.Key)) if (!Row("Clinic name", Tags.Show(0x00080080), Tags.Name(0x00080080), "From a list", Splits.Text(k.Key), k.Value, "")) return;
                }
                foreach (Change x in tried) if (!Row("Last test run", x.TagText, x.Name, "", x.OldText, x.NewText, x.File)) return;
            }
            else if (w == "problems") { Begin(w, "Problem files", "File", "Problem", "Detail"); foreach (Rec r in c.Files) { if (Stop) return; if ((r.Kind != Kind.Ok || r.Error || r.Dup || r.NoMeta) && In(r.M)) if (!Row(r.Path, r.Error ? "Not sent" : (r.Dup ? "Duplicate" : r.What), r.Error ? st.WhyBad(r) : (r.Why ?? ""))) return; } }
            else if (w == "log")
            {
                Begin(w, "Log", "Time", "Kind", "User", "Event"); if (Directory.Exists(log)) foreach (string f in Directory.GetFiles(log, "*.log").OrderBy(delegate(string x) { return File.GetLastWriteTimeUtc(x); }))
                {
                    string[] o = null; using (StreamReader s = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                    {
                        string l; while ((l = s.ReadLine()) != null) { if (l.StartsWith("    ", StringComparison.Ordinal) && o != null) { o[3] += "\n" + l.Substring(4); continue; } if (o != null && !Row(o)) return; o = Parts(l); } if (o != null && !Row(o)) return;
                    }
                }
            }
            else if (w == "tags")
            {
                List<Rec> l = source.Length > 0 ? null : (names == null ? c.Where("") : new List<Rec>(c.For(names))); ExportJob j = new ExportJob(source, l, tags, file, fmt, per); Begin(w, "Tags", j.Heads()); j.Into = t; j.Saved = Ask; long was = Done; j.Start();
                while (j.Running) { j.Stop = Stop; j.Paused = Paused; Now = j.Now; Total = j.Total > 0 ? was + j.Total : 0; Done = was + Interlocked.Read(ref j.Done); Thread.Sleep(50); } string e; while (j.Log.TryDequeue(out e)) Log.Enqueue(e); Failed += j.Failed; if (j.Error.Length > 0) throw new DmException(j.Error); RowCount += j.RowCount; Done = was + j.Done; Total = 0; Now = "";
            }
        }
        static string How(string h) { switch (h) { case "set": return "Set to"; case "empty": return "Empty"; case "replace": return "Replace text"; case "prefix": return "Add before"; case "suffix": return "Add after"; case "trim": return "Remove extra spaces"; case "map": return "From a list"; case "code": return "Code"; case "year": return "Only the year"; case "strip": return "Taken away"; } return h; }
        // 2030-01-31 12:00:00 warn  user text
        static string[] Parts(string l) { if (l.Length < 26 || l[4] != '-' || l[13] != ':') return new string[] { "", "", "", l }; string r = l.Substring(26); int i = r.IndexOf(' '); return new string[] { l.Substring(0, 19), l.Substring(20, 5).Trim(), i < 0 ? "" : r.Substring(0, i), i < 0 ? r : r.Substring(i + 1) }; }
    }
}