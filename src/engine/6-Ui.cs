namespace Dm
{
    public class Row : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged; public Action Changed;
        protected void P(string n) { if (PropertyChanged != null) PropertyChanged(this, new System.ComponentModel.PropertyChangedEventArgs(n)); }
        protected void C(string n) { P(n); if (Changed != null) Changed(); }
    }
    // A list for the window that can get thousands of rows with one message
    public sealed class RowList<T> : System.Collections.ObjectModel.ObservableCollection<T>
    {
        void Reset() { OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Count")); OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]")); OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Reset)); }
        public bool Same(IList<T> l) { if (l.Count != Count) return false; for (int i = 0; i < l.Count; i++) if (!object.ReferenceEquals(l[i], this[i])) return false; return true; }
        // False when it already has exactly these rows. Then the window is not told anything
        public bool Fill(IList<T> l) { if (Same(l)) return false; Items.Clear(); foreach (T x in l) Items.Add(x); Reset(); return true; }
        // The newest first
        public void Top(IList<T> l, int max)
        {
            if (l.Count <= 8) { foreach (T x in l) Insert(0, x); while (Count > max) RemoveAt(Count - 1); return; }
            List<T> o = new List<T>(max + 1); for (int i = l.Count - 1; i >= 0 && o.Count < max; i--) o.Add(l[i]); foreach (T x in Items) { if (o.Count >= max) break; o.Add(x); } Fill(o);
        }
    }
    // A clinic name that was found in the files
    public sealed class NameRow : Row
    {
        string clinic = "", how = ""; int files;
        // What is written in the box. A suggestion is only a grey hint until it is accepted
        public string Edit { get { return how == "Suggestion" ? "" : clinic; } set { value = (value ?? "").Trim(); if (value.Length == 0 && how == "Suggestion") return; if (value == clinic && how == "Suggestion") { how = "Chosen"; P("How"); C("Clinic"); More(); return; } Clinic = value; More(); } } public string Hint { get { return how == "Suggestion" ? "Suggestion: " + clinic : ""; } } void More() { P("Edit"); P("Hint"); }
        public string Name { get; set; } public string Shown { get { return Name.Length == 0 ? "(no name in the files)" : Name; } } public int Files { get { return files; } set { if (files != value) { files = value; P("Files"); } } }
        public string Clinic { get { return clinic; } set { value = (value ?? "").Trim(); if (value == clinic) return; clinic = value; how = value.Length > 0 ? "Chosen" : ""; P("How"); C("Clinic"); } }
        public string How { get { return how; } } public void Set(string c, string h) { if (c == clinic && h == how) return; clinic = c; how = h; P("Clinic"); P("How"); More(); }
    }
    public sealed class ClinicRow : Row
    {
        string ae = ""; bool on = true; public string Name { get; set; } int files, sent, err; public string Ae { get { return ae; } set { value = (value ?? "").Trim().ToUpperInvariant(); if (value == ae) return; ae = value; C("Ae"); } } public bool On { get { return on; } set { if (on == value) return; on = value; C("On"); } }
        internal void Start(string a, bool o) { if (ae != a) { ae = a; P("Ae"); } if (on != o) { on = o; P("On"); } }
        public int Files { get { return files; } set { if (files != value) { files = value; P("Files"); P("Status"); } } } public int Sent { get { return sent; } set { if (sent != value) { sent = value; P("Sent"); P("Status"); } } } public int Errors { get { return err; } set { if (err != value) { err = value; P("Errors"); P("Status"); } } }
        public string Status { get { return err > 0 ? err.ToString("N0", CultureInfo.InvariantCulture) + (err == 1 ? " error" : " errors") : (sent == 0 ? "" : (sent >= Files ? "Sent" : (100L * sent / Files) + " %")); } }
    }
    public sealed class NodeRow : Row
    {
        string host = "", port = "104", share = "50", ps = "", gb = "", st = "", now = ""; public string Host { get { return host; } set { host = (value ?? "").Trim(); C("Host"); } } public string Port { get { return port; } set { port = (value ?? "").Trim(); C("Port"); } } public string Share { get { return share; } set { share = (value ?? "").Trim(); C("Share"); } } public string PerSecond { get { return ps; } set { ps = (value ?? "").Trim(); C("PerSecond"); } } public string GbDay { get { return gb; } set { gb = (value ?? "").Trim(); C("GbDay"); } }
        public string Status { get { return st; } set { if (st != value) { st = value; P("Status"); } } } public string Now { get { return now; } set { if (now != value) { now = value; P("Now"); } } } public long DayBytes; public string DayOf = "";
        public static double Num(string s) { double d; return double.TryParse((s ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0 ? d : 0; }
    }
    public sealed class RuleRow : Row
    {
        string tag = "", how = "Set to", find = "", value = ""; public string Tag { get { return tag; } set { tag = value ?? ""; C("Tag"); } } public string How { get { return how; } set { how = value ?? ""; P("CanFind"); P("CanValue"); C("How"); } } public string Find { get { return find; } set { find = value ?? ""; C("Find"); } } public string Value { get { return this.value; } set { this.value = value ?? ""; C("Value"); } }
        public bool CanFind { get { return how == "Replace text"; } } public bool CanValue { get { return how != "Empty" && how != "Remove extra spaces"; } }
        public static uint TagOf(string s) { s = (s ?? "").Trim(); if (s.Length >= 9) { uint t = Tags.Parse(s.Substring(0, 9)); if (t != 0) return t; } uint u = Tags.Parse(s); if (u != 0) return u; foreach (uint k in Tags.Known) if (string.Equals(Tags.Name(k), s, StringComparison.OrdinalIgnoreCase)) return k; return 0; }
    }
    public sealed class Ctx { public string[] Tags { get; set; } public string[] Hows { get; set; } }
    // Finds the files in a folder for the tag editor
    public sealed class TreeJob : Job { readonly string root; public readonly List<Rec> Recs = new List<Rec>(); public TreeJob(string root) { this.root = root; Title = "Listing files"; } protected override void Run() { foreach (string p in Files.Tree(root, delegate() { return Stop; })) Recs.Add(Of(p)); Done = Total = Recs.Count; } public static Rec Of(string p) { Rec r = new Rec(); r.Dir = Win.Parent(p); r.Name = p.Substring(p.LastIndexOf('\\') + 1); return r; } public static List<Rec> Many(IEnumerable<string> p) { return p.Select(delegate(string x) { return Of(x); }).ToList(); } }
    public sealed class Pick : Row { bool on; public uint Tag; public string Text { get; set; } public bool On { get { return on; } set { on = value; C("On"); } } }

    public static class Names
    {
        static string Norm(string s) { StringBuilder b = new StringBuilder(); foreach (char c in s.ToLowerInvariant().Normalize(NormalizationForm.FormD)) if (char.IsLetterOrDigit(c)) b.Append(c); return b.ToString(); }
        const double Near = 0.82; sealed class Main { public string N, V; public ulong Has; }
        // Only upper and lower case and extra spaces may differ. Everything else, like "Klinik 12" and "Klinik 1.2" or a and a-ring, can be another clinic
        static string Strict(string s) { StringBuilder b = new StringBuilder(); bool gap = false; foreach (char c in s.Normalize(NormalizationForm.FormC).ToLowerInvariant()) if (char.IsWhiteSpace(c)) gap = b.Length > 0; else { if (gap) b.Append(' '); gap = false; b.Append(c); } return b.ToString(); }
        // The numbers in a name, in order and without leading zeros: "Klinik 01" gives 1, "Klinik 1.2" gives 1.2. Names with different numbers are different clinics, however alike they are
        static string Numbers(string s)
        {
            StringBuilder b = null; bool on = false, zero = false; foreach (char c in s.Normalize(NormalizationForm.FormKD))
            {
                if (!char.IsDigit(c)) { if (zero) b.Append('0'); on = zero = false; continue; } int d = (int)char.GetNumericValue(c); if (!on) { if (b == null) b = new StringBuilder(); else b.Append('.'); on = true; zero = true; }
                if (d == 0 && zero) continue; zero = false; b.Append((char)('0' + d));
            }
            if (zero) b.Append('0'); return b == null ? "" : b.ToString();
        }
        // The last word when it is a single letter, like b in "Klinik Nord B", otherwise "". It tells clinics apart in the same way as a number
        static string Letter(string s)
        {
            s = s.Normalize(NormalizationForm.FormKC).ToLowerInvariant(); int i = s.Length - 1; while (i >= 0 && !char.IsLetterOrDigit(s[i])) i--;
            return i > 0 && char.IsLetter(s[i]) && !char.IsLetterOrDigit(s[i - 1]) ? s.Substring(i, 1) : "";
        }
        // Two names can only be the same clinic when this is the same
        static string Mark(string s) { return Numbers(s) + "/" + Letter(s); }
        static ulong Has(string s) { ulong m = 0; foreach (char c in s) m |= 1UL << (c < 128 ? c & 63 : (c * 31) & 63); return m; }
        static int Bits(ulong v) { int n = 0; while (v != 0) { v &= v - 1; n++; } return n; }
        // How alike two names are, 0 when it is less than Near
        static double Like(string a, string b, int[] p, int[] q)
        {
            int s = Math.Min(a.Length, b.Length), l = Math.Max(a.Length, b.Length); if (s == 0) return 0; if (s >= 7 && string.CompareOrdinal(a, 0, b, 0, s) == 0) return 0.9; int far = (int)((1 - Near) * l + 1e-9); if (l - s > far) return 0; for (int j = 0; j <= b.Length; j++) p[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                int from = Math.Max(1, i - far), to = Math.Min(b.Length, i + far), low = int.MaxValue; q[from - 1] = from == 1 ? i : 9999;
                for (int j = from; j <= to; j++) { int v = Math.Min(Math.Min(q[j - 1], j == i + far ? 9999 : p[j]) + 1, p[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1)); q[j] = v; if (v < low) low = v; } if (low > far) return 0; int[] t = p; p = q; q = t;
            }
            double r = 1 - (double)p[b.Length] / l; return r >= Near ? r : 0;
        }
        // Names that only differ in case and extra spaces are linked. Names that look alike and have the same numbers and the same lone last letter are only suggested.
        public static void Suggest(IList<NameRow> rows, System.Collections.IDictionary known)
        {
            Dictionary<string, List<Main>> main = new Dictionary<string, List<Main>>(StringComparer.Ordinal); Dictionary<string, string> exact = new Dictionary<string, string>(StringComparer.Ordinal); int[] p = new int[1], q = new int[1];
            Action<string, string> add = delegate(string name, string v) { string n = Norm(name), d = Mark(name), k = n + "\n" + d; if (n.Length == 0 || exact.ContainsKey(k)) return; exact[k] = v; Main m = new Main(); m.N = n; m.V = v; m.Has = Has(n); List<Main> l; if (!main.TryGetValue(d, out l)) main[d] = l = new List<Main>(); l.Add(m); if (p.Length <= n.Length) { p = new int[n.Length + 64]; q = new int[n.Length + 64]; } };
            Dictionary<string, string> same = new Dictionary<string, string>(StringComparer.Ordinal); Action<string, string> put = delegate(string a, string v) { a = Strict(a); if (a.Length > 0 && !same.ContainsKey(a)) same[a] = v; };
            foreach (System.Collections.DictionaryEntry e in known) { put((string)e.Key, (string)e.Value); put((string)e.Value, (string)e.Value); add((string)e.Key, (string)e.Value); add((string)e.Value, (string)e.Value); }
            foreach (NameRow r in rows)
            {
                if (r.Name.Length == 0) { if (known.Contains("")) r.Set((string)known[""], "Linked"); continue; } if (known.Contains(r.Name)) { r.Set((string)known[r.Name], "Linked"); continue; } string n = Norm(r.Name), d = Mark(r.Name), best; if (same.TryGetValue(Strict(r.Name), out best)) { r.Set(best, "Linked"); continue; } if (exact.TryGetValue(n + "\n" + d, out best)) { r.Set(best, "Suggestion"); continue; }
                double top = 0; ulong h = Has(n); List<Main> near; if (main.TryGetValue(d, out near)) foreach (Main m in near) { int l = Math.Max(n.Length, m.N.Length), s = Math.Min(n.Length, m.N.Length), far = (int)((1 - Near) * l + 1e-9); if (l - s > far && s < 7) continue; if (Bits(h ^ m.Has) > 2 * far && s < 7) continue; double v = Like(n, m.N, p, q); if (v > top) { top = v; best = m.V; } }
                if (top > 0) r.Set(best, "Suggestion"); else { r.Set(r.Name.Trim(), "Linked"); add(r.Name, r.Name.Trim()); put(r.Name, r.Name.Trim()); }
            }
        }
        public static List<NameRow> Of(Catalog c, System.Collections.IDictionary known) { List<NameRow> l = new List<NameRow>(); foreach (KeyValuePair<string, int> k in c.Names()) { NameRow r = new NameRow(); r.Name = k.Key; r.Files = k.Value; l.Add(r); } Suggest(l, known); return l; }
    }

    // What is sent: the names in the files, their AE titles and how many images it is
    public sealed class SendList { public Dictionary<string, string> Ae = new Dictionary<string, string>(StringComparer.Ordinal); public List<string> Names = new List<string>(); public string[] Used; public int Missing; public long Images, Sent; }

    // Names, clinics and AE titles. The window only shows it. All methods are called by the window.
    public sealed class Board
    {
        public RowList<NameRow> Names { get; private set; } public RowList<ClinicRow> Clinics { get; private set; } public string Q = ""; public bool Only; public Predicate<object> Pass; public Action NameChanged, ClinicChanged; public int Version;
        public Dictionary<string, string> Links = new Dictionary<string, string>(StringComparer.Ordinal), Aes = new Dictionary<string, string>(StringComparer.Ordinal); public HashSet<string> Off = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal); Dictionary<string, ClinicRow> by = new Dictionary<string, ClinicRow>(StringComparer.Ordinal); bool still;
        public Board()
        {
            Names = new RowList<NameRow>(); Clinics = new RowList<ClinicRow>();
            Pass = delegate(object o) { NameRow r = (NameRow)o; if (Only && (r.How == "Linked" || r.How == "Chosen")) return false; return Q.Length == 0 || r.Shown.IndexOf(Q, StringComparison.OrdinalIgnoreCase) >= 0 || r.Clinic.IndexOf(Q, StringComparison.OrdinalIgnoreCase) >= 0; };
        }
        public void Clear() { Names.Fill(new NameRow[0]); Clinics.Fill(new ClinicRow[0]); by.Clear(); map = new Dictionary<string, string>(StringComparer.Ordinal); }
        // Rows that are already shown stay the same objects, so what is selected stays selected
        public bool SetNames(IList<NameRow> l)
        {
            Dictionary<string, NameRow> old = new Dictionary<string, NameRow>(StringComparer.Ordinal); foreach (NameRow r in Names) old[r.Name] = r; List<NameRow> o = new List<NameRow>(l.Count);
            foreach (NameRow r in l) { NameRow x; if (old.TryGetValue(r.Name, out x)) { x.Files = r.Files; if (x.How != "Chosen" || x.Clinic != r.Clinic) x.Set(r.Clinic, r.How); o.Add(x); } else { r.Changed = One; o.Add(r); } } Remap(o); return Names.Fill(o);
        }
        void One() { if (still) return; Commit(); if (NameChanged != null) NameChanged(); }
        void Commit() { Version++; foreach (NameRow r in Names) if (r.Clinic.Length > 0 && r.How == "Chosen") Links[r.Name] = r.Clinic; else if (r.Clinic.Length == 0) Links.Remove(r.Name); Remap(Names); }
        void Remap(IEnumerable<NameRow> l) { Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal); foreach (NameRow r in l) d[r.Name] = r.Clinic.Length > 0 && r.How != "Suggestion" ? r.Clinic : (r.Name.Length > 0 ? r.Name : "(no clinic)"); map = d; }
        public int Suggestions { get { int n = 0; foreach (NameRow r in Names) if (r.How == "Suggestion") n++; return n; } }
        public void Accept() { still = true; try { foreach (NameRow r in Names) if (r.How == "Suggestion") r.Set(r.Clinic, "Chosen"); } finally { still = false; } One(); }
        public void Join(System.Collections.IEnumerable rows, string clinic) { still = true; try { foreach (object o in rows) ((NameRow)o).Set(clinic, "Chosen"); } finally { still = false; } One(); }
        // The clinic of every name. Suggestions count first when they are accepted. The dictionary is never changed afterwards, so a job may read it
        public Dictionary<string, string> Map { get { return map; } }
        public Dictionary<string, string> Changes(bool on, out long files) { Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal); files = 0; if (on) foreach (NameRow r in Names) { string c = map[r.Name]; if (c != r.Name && c != "(no clinic)") { d[r.Name] = c; files += r.Files; } } return d; }
        public bool SetClinics(Dictionary<string, int[]> p)
        {
            Dictionary<string, ClinicRow> now = new Dictionary<string, ClinicRow>(StringComparer.Ordinal); Dictionary<ClinicRow, int[]> sum = new Dictionary<ClinicRow, int[]>(); List<ClinicRow> l = new List<ClinicRow>();
            foreach (NameRow n in Names)
            {
                string c = map[n.Name]; ClinicRow r; if (!now.TryGetValue(c, out r)) { if (!by.TryGetValue(c, out r)) { r = new ClinicRow(); r.Name = c; } r.Changed = null; string a; r.Start(Aes.TryGetValue(c, out a) ? a : "", !Off.Contains(c)); ClinicRow me = r; r.Changed = delegate { Touch(me); }; now[c] = r; sum[r] = new int[3]; l.Add(r); }
                int[] x, s = sum[r]; if (p.TryGetValue(n.Name, out x)) { s[0] += x[0]; s[1] += x[1]; s[2] += x[2]; }
            }
            foreach (KeyValuePair<ClinicRow, int[]> k in sum) { k.Key.Files = k.Value[0]; k.Key.Sent = k.Value[1]; k.Key.Errors = k.Value[2]; } by = now; return Clinics.Fill(l.OrderByDescending(delegate(ClinicRow r) { return r.Files; }).ToList());
        }
        void Touch(ClinicRow r) { if (r.Ae.Length > 0) Aes[r.Name] = r.Ae; else Aes.Remove(r.Name); if (r.On) Off.Remove(r.Name); else Off.Add(r.Name); if (ClinicChanged != null) ClinicChanged(); }
        public void Progress(Dictionary<string, int[]> p) { Dictionary<string, int[]> a = new Dictionary<string, int[]>(StringComparer.Ordinal); foreach (KeyValuePair<string, int[]> k in p) { string c; if (!map.TryGetValue(k.Key, out c)) continue; int[] x; if (!a.TryGetValue(c, out x)) a[c] = x = new int[2]; x[0] += k.Value[1]; x[1] += k.Value[2]; } foreach (ClinicRow r in Clinics) { int[] x; if (a.TryGetValue(r.Name, out x)) { r.Sent = x[0]; r.Errors = x[1]; } } }
        // images, sent and errors of the clinics that are chosen
        public long[] Sum(bool all) { long[] s = new long[3]; foreach (ClinicRow r in Clinics) if (all || r.On) { s[0] += r.Files; s[1] += r.Sent; s[2] += r.Errors; } return s; }
        public SendList ToSend(bool one, string def)
        {
            SendList s = new SendList(); SortedSet<string> used = new SortedSet<string>(StringComparer.Ordinal); HashSet<string> none = new HashSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> k in map) { ClinicRow c; by.TryGetValue(k.Value, out c); string a = one || c == null || c.Ae.Length == 0 ? def : c.Ae; s.Ae[k.Key] = a; if (!one && (c == null || !c.On)) continue; if (a.Length == 0) { none.Add(k.Value); continue; } s.Names.Add(k.Key); if (c != null && c.Files > 0) used.Add(a); }
            foreach (ClinicRow c in Clinics) if ((one || c.On) && !none.Contains(c.Name)) { s.Images += c.Files; s.Sent += c.Sent; } s.Used = used.ToArray(); s.Missing = none.Count; return s;
        }
        // Names in the files of the clinics that are chosen
        public List<string> Chosen(bool one) { List<string> l = new List<string>(); foreach (KeyValuePair<string, string> k in map) { ClinicRow c; if (one || (by.TryGetValue(k.Value, out c) && c.On)) l.Add(k.Key); } return l; }
        static string J(string s) { StringBuilder b = new StringBuilder("\""); foreach (char c in s ?? "") if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 32) b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c); return b.Append('"').ToString(); }
        static void Pairs(StringBuilder b, string name, string value, Dictionary<string, string> d) { b.Append("[") ; bool f = true; foreach (KeyValuePair<string, string> k in d) { b.Append(f ? "\r\n    " : ",\r\n    ").Append("{\"" + name + "\": ").Append(J(k.Key)).Append(", \"" + value + "\": ").Append(J(k.Value)).Append('}'); f = false; } b.Append("]"); }
        // The settings that can be long, as a part of the settings file
        public string Json() { StringBuilder b = new StringBuilder("\"links\": "); Pairs(b, "n", "c", Links); b.Append(",\r\n    \"aes\": "); Pairs(b, "c", "a", Aes); b.Append(",\r\n    \"off\": [").Append(string.Join(", ", Off.Select(delegate(string x) { return J(x); }))).Append("]"); return b.ToString(); }
    }

    // Writes a small file without making the window wait. Only the last text counts. A power failure leaves the old file.
    public sealed class Saver
    {
        readonly string file; readonly object gate = new object(); string next; bool busy; public volatile string Problem = ""; public Saver(string file) { this.file = file; }
        public void Put(string text) { lock (gate) { next = text; if (busy) return; busy = true; } ThreadPool.QueueUserWorkItem(delegate(object o) { while (true) { string t; lock (gate) { t = next; next = null; if (t == null) { busy = false; Monitor.PulseAll(gate); return; } } try { Write(file, t); Problem = ""; } catch (Exception e) { Problem = e.Message; } } }); }
        public bool Wait(int ms) { DateTime end = DateTime.UtcNow.AddMilliseconds(ms); lock (gate) { while (busy) { int left = (int)(end - DateTime.UtcNow).TotalMilliseconds; if (left <= 0) return false; Monitor.Wait(gate, left); } return Problem.Length == 0; } }
        public static void Write(string file, string text)
        {
            string t = file + ".tmp"; byte[] b = new UTF8Encoding(false).GetBytes(text); using (FileStream f = new FileStream(t, FileMode.Create, FileAccess.Write, FileShare.None)) { f.Write(b, 0, b.Length); f.Flush(true); }
            for (int i = 0; ; i++) { try { if (File.Exists(file)) File.Replace(t, file, file + ".bak", true); else File.Move(t, file); return; } catch (Exception) { if (i == 5) throw; Thread.Sleep(100); } }   // an antivirus may hold the file for a moment
        }
    }

    public sealed class LogRow { public string T { get; set; } public string L { get; set; } public string X { get; set; } public string Word { get { return L == "error" ? "Error" : (L == "warn" ? "Warning" : "Info"); } } }
    // The log: the last lines in the window and one file for every month
    public sealed class LogBook
    {
        public RowList<LogRow> Rows { get; private set; } volatile string dir; public string Dir { get { return dir; } set { Directory.CreateDirectory(value); dir = value; } } readonly object gate = new object(); readonly Queue<string> wait = new Queue<string>(); bool busy; const int Most = 2000; public static long PartSize = 20L << 20;
        public string Q = ""; public bool Only; public Predicate<object> Pass;
        public LogBook(string dir) { Pass = delegate(object o) { LogRow r = (LogRow)o; return !(Only && r.L == "info") && (Q.Length == 0 || r.X.IndexOf(Q, StringComparison.OrdinalIgnoreCase) >= 0 || r.T.IndexOf(Q, StringComparison.Ordinal) >= 0); }; this.dir = dir; Rows = new RowList<LogRow>(); Directory.CreateDirectory(dir); }
        LogRow Row(string level, string text) { DateTime t = DateTime.Now; LogRow r = new LogRow(); r.T = t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); r.L = level; r.X = text; lock (gate) { if (wait.Count < 20000) wait.Enqueue(r.T + " " + level.PadRight(5) + " " + Environment.UserName + " " + text.Replace("\r\n", "\n").Replace("\n", "\r\n    ") + "\r\n"); if (!busy) { busy = true; ThreadPool.QueueUserWorkItem(Write); } } return r; }
        public void Add(string level, string text) { Rows.Top(new LogRow[] { Row(level, text) }, Most); }
        // Lines from a job. Many at a time, so a flood of errors does not slow down the window
        public int Drain(ConcurrentQueue<string> q, int max) { List<LogRow> l = new List<LogRow>(); string s; while (l.Count < max && q.TryDequeue(out s)) { int i = s.IndexOf('|'); l.Add(Row(i < 0 ? "info" : s.Substring(0, i), s.Substring(i + 1))); } if (l.Count > 0) Rows.Top(l, Most); return l.Count; }
        string FileNow() { string m = Path.Combine(dir, DateTime.Now.ToString("yyyy-MM", CultureInfo.InvariantCulture)); for (int i = 1; ; i++) { string f = m + (i == 1 ? "" : "-" + i) + ".log"; FileInfo x = new FileInfo(f); if (!x.Exists || x.Length < PartSize) return f; } }
        void Write(object o)
        {
            int bad = 0; while (true)
            {
                string[] l; lock (gate) { if (wait.Count == 0) { busy = false; Monitor.PulseAll(gate); return; } l = wait.ToArray(); }
                try { using (FileStream f = new FileStream(FileNow(), FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { byte[] b = new UTF8Encoding(false).GetBytes(string.Concat(l)); f.Write(b, 0, b.Length); } lock (gate) for (int i = 0; i < l.Length; i++) wait.Dequeue(); bad = 0; }
                catch (Exception) { if (++bad > 3) { lock (gate) { busy = false; Monitor.PulseAll(gate); } return; } Thread.Sleep(500); }   // the lines are kept and written with the next one
            }
        }
        public void Wait(int ms) { DateTime end = DateTime.UtcNow.AddMilliseconds(ms); lock (gate) while (busy) { int left = (int)(end - DateTime.UtcNow).TotalMilliseconds; if (left <= 0) return; Monitor.Wait(gate, left); } }
    }

    // Speed and time left, from the last minutes and not from the whole run. Time when nothing runs does not count.
    public sealed class Meter
    {
        readonly Queue<double[]> q = new Queue<double[]>(); readonly System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); double seen, active, at = -9; double[] near; public double Files, Mb; const double PerFile = 200000;   // one more file costs about as much as 0.2 MB
        public void Add(double now, bool rests, double done, double bytes)
        {
            double d = now - seen; seen = now; if (rests || d > 30) { if (q.Count > 0) { double[] z = q.ToArray()[q.Count - 1]; double df = done - z[1], db = bytes - z[2]; if (df > 0 || db > 0) foreach (double[] x in q) { x[1] += df; x[2] += db; } } if (rests) Files = Mb = 0; return; } active += d; if (active - at < 1 && q.Count > 0) return; at = active; q.Enqueue(new double[] { active, done, bytes }); while (q.Count > 2 && active - q.Peek()[0] > 600) q.Dequeue();
            near = null; foreach (double[] x in q) if (active - x[0] <= 10.5) { near = x; break; } if (near != null && active - near[0] > 0.5) { Files = (done - near[1]) / (active - near[0]); Mb = (bytes - near[2]) / (active - near[0]) / 1e6; }
        }
        public void Add(bool rests, double done, double bytes) { Add(sw.Elapsed.TotalSeconds, rests, done, bytes); }
        // Seconds left, -1 when it is not known yet. bytesLeft < 0: only the number of files is known
        public double Left(double filesLeft, double bytesLeft)
        {
            if (q.Count < 4 || filesLeft <= 0) return -1; double[] a = q.Peek(), b = null; foreach (double[] x in q) b = x; double s = b[0] - a[0]; if (s < 4) return -1; double did = bytesLeft < 0 ? b[1] - a[1] : (b[1] - a[1]) * PerFile + b[2] - a[2]; if (did <= 0) return -1; return (bytesLeft < 0 ? filesLeft : filesLeft * PerFile + bytesLeft) * s / did;
        }
        static string Two(double a, string one, double b, string two) { return a.ToString("0", CultureInfo.InvariantCulture) + " " + one + (b >= 1 ? " " + b.ToString("0", CultureInfo.InvariantCulture) + " " + two : ""); }
        // "Thu 14:00", or the date when it is more than six days away
        public static string Clock(DateTime now, double s) { if (s < 60 || s > 3e8) return ""; DateTime t = now.AddSeconds(s); return t.ToString(t.Date == now.Date ? "HH:mm" : ((t.Date - now.Date).TotalDays < 7 ? "ddd HH:mm" : (t.Year == now.Year ? "d MMM" : "d MMM yyyy")), CultureInfo.InvariantCulture); }
        public static string Text(double s)
        {
            if (s < 90) { s = Math.Max(1, Math.Round(s)); return s == 1 ? "1 second" : s.ToString("0", CultureInfo.InvariantCulture) + " seconds"; } double m = Math.Round(s / 60); if (m < 100) return m.ToString("0", CultureInfo.InvariantCulture) + " minutes";
            m = Math.Round(m / 10) * 10; if (m < 60 * 24) return Two(Math.Floor(m / 60), "h", m % 60, "min"); double h = Math.Round(s / 3600), d = Math.Floor(h / 24); if (d < 14) return Two(d, d == 1 ? "day" : "days", h % 24, "h"); return Math.Round(s / 86400).ToString("N0", CultureInfo.InvariantCulture) + " days";
        }
    }

    // Asks a disk or a share something on another thread. A share that has disappeared can take a minute to answer.
    public sealed class Away
    {
        public volatile bool Ready; public string Text = ""; readonly ManualResetEvent ev = new ManualResetEvent(false);
        Away(Func<string> f) { Thread t = new Thread(delegate() { try { Text = f(); } catch (Exception e) { Text = "!" + e.Message; } Ready = true; ev.Set(); }); t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start(); }
        public bool Wait(int ms) { return ev.WaitOne(ms); }
        public static Away Access(string dir, bool write) { return new Away(delegate() { return Win.Access(dir, write); }); }
        public static Away Target(string dir) { return new Away(delegate() { try { Win.ForgetFolders(); Win.MakeDir(dir); } catch (DmException e) { return e.Message; } return Win.Access(dir, true); }); }
        public static Away Start(System.Diagnostics.ProcessStartInfo i) { return new Away(delegate() { using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(i)) return ""; }); }
        public static Away MayDelete(string p) { return new Away(delegate() { return Files.MayDelete(p); }); }
        public static Away Unc(string p) { return new Away(delegate() { return Win.Unc(p); }); }
        public static Away Keep(Fixes f, string file) { return new Away(delegate() { if (f == null || !f.Any) { File.Delete(Win.Lp(file)); return ""; } Win.MakeDir(Win.Parent(file)); f.Save(file); return ""; }); }
        // The corrections follow to a new work folder
        public static Away Carry(Fixes f, string work, string dicom) { return new Away(delegate() { string file = Places.Rules(work, Places.Find(work, dicom)); if (!File.Exists(file)) f.Save(file); return ""; }); }
        // The folders in the list that p is in, or that are in p, as their numbers: "0,2"
        public static Away Clash(string p, string[] l) { return new Away(delegate() { List<string> o = new List<string>(); for (int i = 0; i < l.Length; i++) if (!string.IsNullOrEmpty(l[i]) && (Files.In(p, l[i]) || Files.In(l[i], p))) o.Add(i.ToString()); return string.Join(",", o); }); }
        public static Away In(string p, string root) { return new Away(delegate() { return Files.In(p, root) ? "yes" : ""; }); }
        // What stops the program from writing in a folder. dicom: the archive, open: its files may be changed
        public static Away Write(string dir, string dicom, bool open) { return new Away(delegate() { if (dicom.Length > 0 && !open && Files.In(dir, dicom)) return "?The folder is inside the DICOM folder, which is only read. Choose another one."; if (dicom.Length > 0 && Files.In(dicom, dir) && !Files.In(dir, dicom)) return "?The DICOM folder is inside this folder. Choose another one."; try { Win.ForgetFolders(); Win.MakeDir(dir); } catch (DmException e) { return e.Message; } return Win.Access(dir, true); }); }
        public static Away Exists(string p) { return new Away(delegate() { return Win.Exists(p) ? "yes" : ""; }); }
    }
    // Free space and folders for the pages. Answers at once with what it knows and looks again in the background.
    public static class Space
    {
        sealed class Item { public long Free = -2; public bool There, Known, Busy; public DateTime At; } static readonly Dictionary<string, Item> d = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase); public static int Version;
        static Item Get(string p)
        {
            Item i; bool first = false; lock (d) { if (!d.TryGetValue(p, out i)) { if (d.Count > 100) d.Clear(); d[p] = i = new Item(); first = true; } if (i.Busy || (i.Known && (DateTime.UtcNow - i.At).TotalSeconds < 15)) return i; i.Busy = true; }
            ManualResetEventSlim ev = new ManualResetEventSlim(false); Item x = i; Thread t = new Thread(delegate() { long f = -1; bool e = false; try { e = Win.Exists(p); f = Win.Free(p); } catch (Exception) { } lock (d) { if (!x.Known || x.There != e || x.Free < 0 != f < 0 || Math.Abs(x.Free - f) > x.Free / 100) Interlocked.Increment(ref Version); x.Free = f; x.There = e; x.Known = true; x.Busy = false; x.At = DateTime.UtcNow; } ev.Set(); }); t.IsBackground = true; t.Start(); if (first) ev.Wait(30); return i;
        }
        // -1 = could not be read, -2 = not known yet
        public static long Free(string p) { return p.Length == 0 ? -1 : Get(p).Free; }
        public static bool There(string p) { return p.Length > 0 && Get(p).There; }
        public static void Forget() { lock (d) d.Clear(); }
        // True when it is certain that the folder cannot be reached now
        public static bool Lost(string p) { if (p.Length == 0) return false; Item i = Get(p); return i.Known && !i.There; }
    }
    // Pauses a job when the disk or the share with the files disappears, and continues when it is back. The sender does this by itself.
    public sealed class Guard
    {
        public volatile string Gone = "";
        public Guard(Job j, string root)
        {
            Thread t = new Thread(delegate() { bool mine = false; while (j.Running) { for (int i = 0; i < 20 && j.Running; i++) Thread.Sleep(100); if (Win.Exists(root)) { if (Gone.Length > 0) { Gone = ""; j.Log.Enqueue("info|" + root + " can be reached again"); if (mine) j.Paused = false; mine = false; } } else { if (Gone.Length == 0) { Thread.Sleep(300); if (Win.Exists(root)) continue; Gone = root; j.Log.Enqueue("warn|" + root + " cannot be reached. The job waits until it is back"); } if (!j.Paused) { j.Paused = true; mine = true; } } } }); t.IsBackground = true; t.Start();
        }
    }

    // Opens a saved catalogue without freezing the window
    public sealed class LoadJob : Job
    {
        readonly string home, target; readonly System.Collections.IDictionary links; public string Work = "", Dicom = "", Own = ""; public Fixes Active; public Catalog Cat; public State St; public List<NameRow> Names = new List<NameRow>(); public Dictionary<string, int[]> Now2;
        public LoadJob(string home, string target, System.Collections.IDictionary links) { this.home = home; this.target = target; this.links = links; Title = "Opening the list of files"; }
        protected override void Run() { if (Work.Length > 0) { Own = Places.Find(Work, Dicom); Active = Fixes.Load(Places.Rules(Work, Own)); } Directory.CreateDirectory(home); Cat = Catalog.Load(home); St = new State(home, target); try { if (Cat != null) { St.Apply(Cat); Names = Dm.Names.Of(Cat, links); Now2 = Cat.Progress(); } } catch (Exception) { St.Dispose(); St = null; throw; } }
    }
    // Every archive has its own folder in the work folder, so files with the same name from two archives never meet
    public static class Places
    {
        static string Hash(string s) { using (System.Security.Cryptography.SHA256 h = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s.TrimEnd('\\').ToLowerInvariant()))).Replace("-", "").Substring(0, 8).ToLowerInvariant(); }
        // Known without asking the disk
        public static string Name(string dicom) { string n = dicom.TrimEnd('\\'); n = n.Substring(n.LastIndexOf('\\') + 1).Replace(":", ""); if (n.Length > 40) n = n.Substring(0, 40).TrimEnd(); return SortJob.Safe(n.Length == 0 ? "disk" : n) + " " + Hash(dicom); }
        public static string Rules(string work, string own) { return Win.Join(work, "Corrections " + own + ".txt"); }
        [StructLayout(LayoutKind.Sequential)] struct Info { public uint Attr; public uint a1, a2, b1, b2, c1, c2; public uint Serial, SizeHigh, SizeLow, Links, High, Low; }
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint a, uint s, IntPtr x, uint d, uint f, IntPtr t); [DllImport("kernel32")] static extern bool GetFileInformationByHandle(SafeFileHandle h, out Info i);
        // The number of the disk and of the folder on it. "" when the disk has no such numbers
        public static string Id(string dir) { using (SafeFileHandle h = CreateFileW(Win.Lp(dir.Length == 2 ? dir + "\\" : dir), 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero)) { Info i; if (h.IsInvalid || !GetFileInformationByHandle(h, out i) || (i.High | i.Low) == 0) return ""; return i.Serial.ToString("x8") + "-" + i.High.ToString("x8") + i.Low.ToString("x8"); } }
        // The name of the folder for this archive. A list in the work folder remembers which archive has which. The same folder with a new drive letter is
        // found again, and another disk with the same letter gets a folder of its own
        public static string Find(string work, string dicom)
        {
            string file = Win.Join(work, "DICOM folders.txt"), id = Id(dicom), key = dicom.TrimEnd('\\'); List<string[]> l = new List<string[]>(); if (File.Exists(file)) foreach (string s in File.ReadAllLines(file)) { string[] p = s.Split('\t'); if (p.Length == 3 && p[0].Length > 0) l.Add(p); }
            if (id.Length == 0) { string[] byPath = l.FindLast(delegate(string[] p) { return p[2].Equals(key, StringComparison.OrdinalIgnoreCase); }); return byPath != null ? byPath[0] : Name(dicom); }
            string[] hit = l.FindLast(delegate(string[] p) { return p[1] == id; }); if (hit != null) return hit[0]; hit = l.FindLast(delegate(string[] p) { return p[1].Length == 0 && p[2].Equals(key, StringComparison.OrdinalIgnoreCase); });
            string name = hit != null ? hit[0] : Name(dicom); for (int i = 2; hit == null && l.Exists(delegate(string[] p) { return p[0].Equals(name, StringComparison.OrdinalIgnoreCase); }); i++) name = Name(dicom) + "-" + i;
            l.Remove(hit); l.Add(new string[] { name, id, key }); Win.MakeDir(work); Saver.Write(file, string.Join("\r\n", l.Select(delegate(string[] p) { return string.Join("\t", p); })) + "\r\n"); return name;
        }
    }
    // The corrections that the user has chosen for an archive. Kept so that new files are not sent without them, and so that a stopped run can be finished
    public sealed class Fixes
    {
        public readonly List<Rule> Rules = new List<Rule>(); public Dictionary<string, string> Clinic = new Dictionary<string, string>(StringComparer.Ordinal); public string Seen = "", Saved = "";   // Seen: the scan that has been checked. Saved: where the originals are when files were overwritten
        static string D(string s) { return Uri.UnescapeDataString(s); } static string E(string s) { StringBuilder b = new StringBuilder(); s = s ?? ""; for (int i = 0; i < s.Length; ) { int n = Math.Min(10000, s.Length - i); if (n > 1 && char.IsHighSurrogate(s[i + n - 1])) n--; b.Append(Uri.EscapeDataString(s.Substring(i, n))); i += n; } return b.ToString(); }
        public bool Any { get { return Rules.Count > 0 || Clinic.Count > 0; } }
        // The corrections of one more run on top of the earlier ones
        public static Fixes Add(Fixes old, List<Rule> rules, Dictionary<string, string> clinic, string saved)
        {
            Fixes f = new Fixes(); if (old != null) { f.Rules.AddRange(old.Rules); foreach (KeyValuePair<string, string> k in old.Clinic) f.Clinic[k.Key] = k.Value; f.Saved = old.Saved; } if (saved.Length > 0) f.Saved = saved;
            foreach (Rule r in rules) { Rule n = r; if (n.How == "set" || n.How == "empty") f.Rules.RemoveAll(delegate(Rule x) { return x.Tag == n.Tag; }); else if (n.Map == null) f.Rules.RemoveAll(delegate(Rule x) { return x.Tag == n.Tag && x.How == n.How && x.Find == n.Find && x.Value == n.Value; }); f.Rules.Add(n); }
            if (clinic != null) foreach (KeyValuePair<string, string> k in clinic) f.Clinic[k.Key] = k.Value; return f;
        }
        public void Save(string file)
        {
            StringBuilder b = new StringBuilder("seen\t" + E(Seen) + "\r\nsaved\t" + E(Saved) + "\r\n"); foreach (Rule r in Rules) { b.Append("rule\t" + r.Tag.ToString("x8") + "\t" + r.How + "\t" + E(r.Find) + "\t" + E(r.Value) + "\r\n"); if (r.Map != null) foreach (KeyValuePair<string, string> k in r.Map) b.Append("map\t" + E(k.Key) + "\t" + E(k.Value) + "\r\n"); }
            foreach (KeyValuePair<string, string> k in Clinic) b.Append("clinic\t" + E(k.Key) + "\t" + E(k.Value) + "\r\n"); b.Append("end\r\n"); Saver.Write(file, b.ToString());
        }
        // null when there are none. A file that is damaged is an error: without it wrong values could be sent
        public static Fixes Load(string file)
        {
            if (!File.Exists(file)) return null; Fixes f = new Fixes(); bool end = false; try { foreach (string s in File.ReadAllLines(file)) { string[] p = s.Split('\t'); if (p[0] == "seen") f.Seen = D(p[1]); else if (p[0] == "saved") f.Saved = D(p[1]); else if (p[0] == "rule") { Rule r = Rule.Make(Convert.ToUInt32(p[1], 16), p[2], D(p[3]), D(p[4])); if (r.How == "map") r.Map = new Dictionary<string, string>(StringComparer.Ordinal); f.Rules.Add(r); } else if (p[0] == "map") f.Rules[f.Rules.Count - 1].Map[D(p[1])] = D(p[2]); else if (p[0] == "clinic") f.Clinic[D(p[1])] = D(p[2]); else if (p[0] == "end") end = true; } } catch (Exception) { end = false; }
            if (!end) throw new DmException("The list of corrections is damaged: " + file + ". Without it images could be sent with values that should be corrected. Delete the file and do the corrections under Change tags again"); return f;
        }
    }
    // Runs a job as a part of another one, with the same buttons and the same numbers
    static class Inner
    {
        public static void Run(Job me, Job j)
        {
            long d = me.Done, b = me.Bytes, f = me.Failed; j.Start(); string t;
            while (true) { bool on = j.Running; j.Paused = me.Paused; if (me.Stop) j.Stop = true; me.Done = d + j.Done; me.Bytes = b + j.Bytes; me.Now = j.Now; me.Wait = j.Wait; me.Failed = f + j.Failed; while (j.Log.TryDequeue(out t)) me.Log.Enqueue(t); if (!on) break; Thread.Sleep(30); }
            me.Wait = ""; if (!string.IsNullOrEmpty(j.Error)) throw new DmException(j.Error);
        }
    }
    // After a scan: images that the saved corrections would change, and that have not been corrected, are not sent until they are
    public sealed class NeedJob : Job
    {
        readonly Catalog old, now; readonly State st; readonly Fixes f; readonly string file; public long Found; public bool Known; readonly bool all;   // Known: files that were in the old list have just been corrected
        public NeedJob(Catalog old, Catalog now, State st, Fixes f, string file) { this.old = old; this.now = now; this.st = st; this.f = f; this.file = file; all = old == null || f.Seen != Stamp(old); Title = "Checking corrections"; }
        // Was the file overwritten? Then the saved original is there and is not the same. Some corrections, like text before the value, must not be done twice
        bool Done2(Rec r) { string p = Win.Join(f.Saved, EditJob.Rel(now.Root, r.Path)); if (!Win.Exists(p)) return false; byte[] a = Top(p), b = Top(r.Path); if (a.Length != b.Length) return true; for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return true; return false; }
        static byte[] Top(string p) { int e; using (SafeFileHandle h = Win.OpenRead(p, out e)) { if (h.IsInvalid) throw new IOException("The file cannot be opened"); byte[] b = new byte[1 << 18]; int at = 0, n; while (at < b.Length && (n = Win.Read(h, b, at, b.Length - at)) > 0) at += n; Array.Resize(ref b, at); return b; } }
        public static string Stamp(Catalog c) { return c.Scanned.Ticks.ToString(CultureInfo.InvariantCulture); }
        protected override void Run()
        {
            // Only files that are new or changed since the scan that was checked. A file that only has another place now has been checked too
            List<Rec> l = EditJob.NewSince(all ? null : old, now.Files).FindAll(delegate(Rec r) { return r.Ok && !r.Dup && !r.Changed; });
            if (!all) { HashSet<Key> look = new HashSet<Key>(); foreach (Rec r in l) look.Add(r.Sop); Dictionary<Key, long> when = new Dictionary<Key, long>(); foreach (Rec r in old.Files) if (r.Ok && !r.Dup && look.Contains(r.Sop)) when[r.Sop] = r.Time ^ r.Size; l.RemoveAll(delegate(Rec r) { long t; return when.TryGetValue(r.Sop, out t) && (Known || t == (r.Time ^ r.Size)); }); }
            HashSet<Rec> before = new HashSet<Rec>(); foreach (Rec r in l) if (r.Need) before.Add(r); Total = l.Count; if (l.Count > 0 && !Stop) Inner.Run(this, EditJob.FindNeed(l, f.Rules, f.Clinic, now.Root, st)); if (Stop) return;
            // Files that were overwritten have their corrections already
            if (f.Saved.Length > 0) { List<Rec> d = l.FindAll(delegate(Rec r) { return r.Need && !before.Contains(r); }); int next = -1; All(Math.Min(32, Speed.Max), delegate(int i) { while (Hold()) { int k = Interlocked.Increment(ref next); if (k >= d.Count) return; bool ok = false; try { ok = Done2(d[k]); } catch (Exception) { } if (ok) st.NeedDone(d[k]); } }); }
            foreach (Rec r in l) if (r.Need && !before.Contains(r)) Found++;
            st.Flush(); if (Stop) return; f.Seen = Stamp(now); f.Save(file);
        }
    }
    // Images that were overwritten after they had been sent are sent again
    public sealed class AgainJob : Job { readonly State st; readonly Rec[] l; public AgainJob(State st, Rec[] l) { this.st = st; this.l = l; Title = "Marking images to send again"; } protected override void Run() { foreach (Rec r in l) if (r.Sent) { st.Unsent(r); Done++; } st.Flush(); } }
    public sealed class ApplyJob : Job { readonly State st; readonly Catalog c; public ApplyJob(State st, Catalog c) { this.st = st; this.c = c; Title = "Reading the status"; } protected override void Run() { st.Apply(c); } }
    // Why images still wait, and those that can only start over: their copy was changed by hand and the values were never saved
    public sealed class LeftJob : Job { readonly Catalog c; readonly State st; public List<Rec> Lost = new List<Rec>(); public readonly List<KeyValuePair<string, long>> Reasons = new List<KeyValuePair<string, long>>(); public LeftJob(Catalog c, State st) { this.c = c; this.st = st; Title = "Looking at what is left"; } protected override void Run() { List<Rec> l = c.Files.Where(delegate(Rec r) { return r.Ok && !r.Dup && r.Need; }).ToList(); Lost = EditJob.Unsaved(st, l); Dictionary<string, long> d = new Dictionary<string, long>(StringComparer.Ordinal); foreach (Rec r in l) { string w = Many.Reason(EditJob.Plain(st.WhyNeed(r))); int i = w.IndexOf(":\\", StringComparison.Ordinal); if (i > 1) { i = w.LastIndexOf(':', i - 1); if (i > 0) w = w.Substring(0, i); } if (d.Count >= 200 && !d.ContainsKey(w)) w = "Other reasons"; long n; d.TryGetValue(w, out n); d[w] = n + 1; } Reasons.AddRange(d.OrderByDescending(delegate(KeyValuePair<string, long> k) { return k.Value; })); } }
    // Clears the mark, because the user wants to send the images as they are
    public sealed class AsTheyAre : Job { readonly Catalog c; readonly State st; public AsTheyAre(Catalog c, State st) { this.c = c; this.st = st; Title = "Allowing images as they are"; } protected override void Run() { foreach (Rec r in c.Files) if (r.Ok && !r.Dup && !string.IsNullOrEmpty(st.WhyNeed(r))) { st.NeedDone(r); Done++; } st.Flush(); } }
    // Files with the same image ID. Only files that are the same, byte for byte, are duplicates that may be moved away
    public sealed class SameJob : Job
    {
        readonly Catalog c; readonly bool deep; readonly HashSet<Rec> known; public readonly List<Rec> Same = new List<Rec>(), Other = new List<Rec>();
        // deep: reads the files. Without it only the sizes are compared. known: files that were found to be different before
        public SameJob(Catalog c, bool deep, IEnumerable<Rec> known) { this.c = c; this.deep = deep; this.known = new HashSet<Rec>(); if (known != null) foreach (Rec r in known) this.known.Add(r); Title = deep ? "Comparing duplicates" : "Finding duplicates"; }
        static int Full(SafeFileHandle h, byte[] b) { int at = 0, n; while (at < b.Length && (n = Win.Read(h, b, at, b.Length - at)) > 0) at += n; return at; }
        static bool Equal(string a, string b, byte[] x, byte[] y, Func<bool> stop)
        {
            int e; using (SafeFileHandle p = Win.OpenRead(a, out e)) using (SafeFileHandle q = Win.OpenRead(b, out e)) { if (p.IsInvalid || q.IsInvalid || Win.Size(p) != Win.Size(q)) return false; long left = Win.Size(p); while (left > 0) { if (stop()) return false; int n = Full(p, x), m = Full(q, y); if (n != m || n == 0) return false; for (int i = 0; i < n; i++) if (x[i] != y[i]) return false; left -= n; } return true; }
        }
        protected override void Run()
        {
            Dictionary<Key, Rec> main = new Dictionary<Key, Rec>(); List<Rec> l = new List<Rec>(); foreach (Rec r in c.Files) if (r.Kind == Kind.Clash) Other.Add(r); else if (r.Ok && r.Dup) { l.Add(r); main[r.Sop] = null; } if (l.Count == 0) return; foreach (Rec r in c.Files) if (r.Ok && !r.Dup && main.ContainsKey(r.Sop)) main[r.Sop] = r;
            bool[] same = new bool[l.Count]; Func<int, bool> easy = delegate(int k) { Rec m = main[l[k].Sop]; return m != null && m.Size == l[k].Size && !known.Contains(l[k]); };
            if (!deep) for (int k = 0; k < l.Count; k++) same[k] = easy(k);
            else { Total = l.Count; int next = -1; All(Math.Min(16, Speed.Max), delegate(int i) { byte[] x = new byte[1 << 18], y = new byte[1 << 18]; while (Hold()) { int k = Interlocked.Increment(ref next); if (k >= l.Count) return; same[k] = easy(k) && Equal(l[k].Path, main[l[k].Sop].Path, x, y, delegate() { return Stop; }); Interlocked.Increment(ref Done); Interlocked.Add(ref Bytes, l[k].Size); } }); }
            if (Stop) return; for (int i = 0; i < l.Count; i++) (same[i] ? Same : Other).Add(l[i]);
        }
    }
    // The clinic names after a new scan
    public sealed class NameJob : Job { readonly Catalog c; readonly System.Collections.IDictionary links; public List<NameRow> Names; public Dictionary<string, int[]> Now2; public NameJob(Catalog c, System.Collections.IDictionary links) { this.c = c; this.links = links; Title = "Reading the clinic names"; } protected override void Run() { Names = Dm.Names.Of(c, links); Now2 = c.Progress(); } }

    // Finds the files for a job before it starts. The window then runs Next.
    public sealed class Prep : Job
    {
        readonly Func<Job> make; public Job Next; Prep(string title, Func<Job> f) { make = f; Title = title; Now = "Finding the files"; } protected override void Run() { Job j = make(); if (!Stop) Next = j; }
        // may: the access was Full access when the user pressed the button. all: the rules are all corrections that are saved. Then every copy is made from its original, with the values from the tag editor on top
        public static Prep Edit(Catalog c, List<Rule> rules, Dictionary<string, string> clinic, string root, string target, bool over, bool dry, State st, bool may, bool all) { return new Prep(dry ? "Test run" : (over ? "Overwriting files" : "Saving copies"), delegate() { EditJob j = new EditJob(c.Where(""), rules, clinic, root, target, over, dry, st); j.MayOverwrite = over && may; j.AllRules = all; return j; }); }
        // Only the images that still need a correction, also those with a damaged or missing copy
        public static Prep Finish(Catalog c, State st, Fixes f, string root, string target) { return new Prep("Finishing corrections", delegate() { EditJob j = new EditJob(c.Files.Where(delegate(Rec r) { return r.Ok && !r.Dup && r.Need; }).ToList(), f.Rules, f.Clinic, root, target, false, false, st); j.AllRules = true; return j; }); }
        // Only these images, from their originals. What was changed in their copies and never saved is lost, so the user has chosen this
        public static Prep Over(List<Rec> l, State st, Fixes f, string root, string target) { return new Prep("Starting over from the originals", delegate() { EditJob j = new EditJob(l, f.Rules, f.Clinic, root, target, false, false, st); j.AllRules = true; j.KeepEarlier = false; return j; }); }
        public static Prep Sort(Catalog c, string[] levels, string target, bool move, Dictionary<string, string> clinic, bool may) { return new Prep(move ? "Moving files" : "Copying files", delegate() { List<Rec> l = new List<Rec>(c.Where("")); l.AddRange(c.Where("clash")); SortJob j = new SortJob(l, levels, target, move, clinic); j.MayOverwrite = move && may; return j; }); }
        public static Prep Export(Catalog c, string source, uint[] tags, string file, string fmt, string per) { return new Prep("Reading tags", delegate() { return new ExportJob(source, c.Where(""), tags, file, fmt, per); }); }
    }
    // A line in a list of files. Made when the window shows it, so millions of files cost nothing
    public sealed class FileRow
    {
        readonly Rec r; readonly FileList l; internal readonly int At; internal FileRow(FileList l, int at) { this.l = l; At = at; r = l.Recs[at]; }
        // The folder inside the DICOM folder. The whole path when the file is somewhere else
        public string Folder { get { string d = Win.Join(r.Dir, ""); return Win.Inside(d, l.Root) ? d.Substring(Math.Min(d.Length, Win.Join(l.Root, "").Length)) : d; } } public string Name { get { return r.Name; } } public string Path { get { return r.Path; } } public long ShownSize { get { return r.Size; } } public string SizeText { get { return Many.Size(r.Size); } } public string What { get { return r.What; } } public string ShownWhy { get { return l.St != null ? l.St.WhyBad(r) : (r.Why ?? ""); } }
        internal Rec Rec { get { return r; } } public override bool Equals(object o) { FileRow x = o as FileRow; return x != null && x.r == r; } public override int GetHashCode() { return r.Sop.GetHashCode(); }
    }
    public sealed class FileList : System.Collections.IList
    {
        public readonly List<Rec> Recs; public readonly string Root; internal readonly State St; public FileList(List<Rec> l, string root, State st) { Recs = l; Root = root; St = st; }
        public int Count { get { return Recs.Count; } } public object this[int i] { get { return new FileRow(this, i); } set { throw new NotSupportedException(); } }
        public int IndexOf(object o) { FileRow x = o as FileRow; if (x == null) return -1; return x.At < Recs.Count && Recs[x.At] == x.Rec ? x.At : Recs.IndexOf(x.Rec); } public bool Contains(object o) { return IndexOf(o) >= 0; }
        public System.Collections.IEnumerator GetEnumerator() { for (int i = 0; i < Recs.Count; i++) yield return this[i]; } public bool IsReadOnly { get { return true; } } public bool IsFixedSize { get { return true; } } public bool IsSynchronized { get { return false; } } public object SyncRoot { get { return this; } }
        public int Add(object o) { throw new NotSupportedException(); } public void Clear() { throw new NotSupportedException(); } public void Insert(int i, object o) { throw new NotSupportedException(); } public void Remove(object o) { throw new NotSupportedException(); } public void RemoveAt(int i) { throw new NotSupportedException(); } public void CopyTo(Array a, int at) { for (int i = 0; i < Recs.Count; i++) a.SetValue(this[i], at + i); }
    }
    // The files of one kind, for a list in the window. names: only failed images from these clinic names
    public sealed class FindJob : Job { readonly Catalog c; readonly State st; readonly string what; readonly ICollection<string> names; public List<Rec> Recs; public FileList Rows; public double Size; public List<Rec> Only; public readonly List<KeyValuePair<string, long>> Reasons = new List<KeyValuePair<string, long>>(); public FindJob(Catalog c, State st, string what, ICollection<string> names) { this.c = c; this.st = st; this.what = what; this.names = names; Title = "Finding files"; } protected override void Run() { List<Rec> l = Only ?? (names != null ? Many.Failed(c.For(names)).ToList() : c.Where(what)); Size = Many.Bytes(l); Recs = l; Rows = new FileList(l, c.Root, what == "error" ? st : null); if (what != "error") return; Dictionary<string, long> d = new Dictionary<string, long>(StringComparer.Ordinal); foreach (Rec r in l) { string w = Many.Reason(st.WhyBad(r)); if (d.Count >= 200 && !d.ContainsKey(w)) w = "Other reasons"; long n; d.TryGetValue(w, out n); d[w] = n + 1; } Reasons.AddRange(d.OrderByDescending(delegate(KeyValuePair<string, long> k) { return k.Value; })); } }
    // Sorts a long list by a column
    public sealed class OrderJob : Job
    {
        readonly System.Collections.IList rows; readonly string col; readonly bool down; public System.Collections.IList Sorted; public OrderJob(System.Collections.IList rows, string col, bool down) { this.rows = rows; this.col = col; this.down = down; Title = "Sorting"; }
        List<T> By<T, K>(Func<T, K> f, IComparer<K> c) { IEnumerable<T> l = (IEnumerable<T>)(rows is FileList ? ((FileList)rows).Recs : rows); return (down ? l.OrderByDescending(f, c) : l.OrderBy(f, c)).ToList(); }
        protected override void Run()
        {
            FileList fl = rows as FileList; if (fl != null) { switch (col)
            {
                case "ShownSize": Sorted = By<Rec, long>(delegate(Rec r) { return r.Size; }, null); break; case "What": Sorted = By<Rec, string>(delegate(Rec r) { return r.What; }, StringComparer.Ordinal); break; case "ShownWhy": Sorted = By<Rec, string>(delegate(Rec r) { return fl.St != null ? fl.St.WhyBad(r) : (r.Why ?? ""); }, StringComparer.Ordinal); break;
                default: List<Rec> x = fl.Recs.OrderBy(delegate(Rec r) { return r.Dir; }, StringComparer.Ordinal).ToList(); if (down) x.Reverse(); Sorted = x; break;
            } Sorted = new FileList((List<Rec>)Sorted, fl.Root, fl.St); }
            else switch (col)
            {
                case "Here": Sorted = By<StudyRow, int>(delegate(StudyRow r) { return r.Here; }, null); break; case "There": Sorted = By<StudyRow, int>(delegate(StudyRow r) { return r.There; }, null); break;
                default: Func<StudyRow, string> f = delegate(StudyRow r) { return (col == "Clinic" ? r.Clinic : (col == "PatientId" ? r.PatientId : (col == "Patient" ? r.Patient : (col == "Date" ? r.Date : r.Status)))) ?? ""; }; Sorted = By<StudyRow, string>(f, StringComparer.OrdinalIgnoreCase); break;
            }
        }
    }
    // The studies that differ, found once when a comparison is done
    public sealed class DiffJob : Job { readonly VerifyJob v; public List<StudyRow> Diff, Missing; public long Images; public DiffJob(VerifyJob v) { this.v = v; Title = v.Title; } protected override void Run() { Diff = Many.Diff(v.Rows); Missing = Many.Missing(Diff); Images = Many.Images(Missing); } }
    public sealed class ReportJob : Job { readonly string file; readonly List<StudyRow> rows; public ReportJob(string file, List<StudyRow> rows) { this.file = file; this.rows = rows; Title = "Saving the report"; Total = rows.Count; } protected override void Run() { using (Table t = new Table(file, "xlsx", new string[] { "Clinic", "Patient ID", "Patient", "Study date", "Images here", "In the PACS", "Status", "Study UID" })) { foreach (StudyRow r in rows) { if (Stop) return; t.Row(r.Clinic, r.PatientId, r.Patient, r.Date, r.Here.ToString(), r.There.ToString(), r.Status, r.Study); Done++; } t.Finish(); } } }
    public sealed class ForgetJob : Job { readonly State st; readonly List<StudyRow> rows; public ForgetJob(State st, List<StudyRow> rows) { this.st = st; this.rows = rows; Title = "Marking images as not sent"; Total = rows.Count; } protected override void Run() { foreach (StudyRow r in rows) { if (Stop) break; foreach (Rec f in Many.Lost(r)) st.Unsent(f); Done++; } st.Flush(); } }
    // Files that were chosen in the tag editor and are in the scanned list get what is known about them, so Send can use the copies
    public sealed class MatchJob : Job
    {
        readonly Catalog c; readonly List<Rec> l; public List<Rec> Recs; public int Known; public object Tag; public MatchJob(Catalog c, List<Rec> l) { this.c = c; this.l = l; Title = "Finding the files"; }
        protected override void Run()
        {
            Dictionary<string, Dictionary<string, int>> d = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase); for (int i = 0; i < l.Count; i++) { string k = l[i].Dir; Dictionary<string, int> x; if (!d.TryGetValue(k, out x)) d[k] = x = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); x[l[i].Name] = i; }
            List<Rec> o = new List<Rec>(l); string last = null; Dictionary<string, int> now = null; foreach (Rec r in c.Files) { if (Stop) return; string k = r.Dir; if (!object.ReferenceEquals(k, last)) { last = k; d.TryGetValue(k, out now); } int i; if (now != null && now.TryGetValue(r.Name, out i) && r.Ok && !r.Dup) { o[i] = r; Known++; } } Recs = o;
        }
    }
    // Saves the changes of the tag editor. Images in the scanned list: the copy is what Send uses, and it starts from the copy that is there already.
    public sealed class TagSave : Job
    {
        readonly List<Rec> files; readonly List<Rule> rules; readonly string dicom, root, target, others; readonly State st; public long Changed, Used, Before; public TagSave(List<Rec> files, List<Rule> rules, string dicom, string root, string target, string others, State st) { this.files = files; this.rules = rules; this.dicom = dicom; this.root = root; this.target = target; this.others = others; this.st = st; Title = "Saving copies"; Total = files.Count; }
        // over: overwrite the files. may: the access was Full access when the user pressed the button
        readonly bool over, may; public readonly List<Rec> Edited = new List<Rec>();
        public TagSave(List<Rec> files, List<Rule> rules, string dicom, string root, string target, string others, State st, bool over, bool may) : this(files, rules, dicom, root, target, others, st) { this.over = over; this.may = may; Title = over ? "Overwriting files" : "Saving copies"; }
        void One(List<Rec> l, string from, string to, State s)
        {
            if (l.Count == 0 || Stop) return; EditJob j = new EditJob(l, rules, null, from, to, over, false, s); j.MayOverwrite = over && may; j.Typed = s != null; try { Inner.Run(this, j); } finally { Changed += j.Changed; Rec r; while (j.Edited.TryDequeue(out r)) Edited.Add(r); }
        }
        protected override void Run()
        {
            List<Rec> alone = new List<Rec>(), known = new List<Rec>(); foreach (Rec r in files) { if (r.M == null || st == null) alone.Add(r); else { known.Add(r); if (r.Sent) Before++; } }
            if (alone.Count > 0) One(alone, root, over ? target : others, null); if (known.Count == 0 || Stop) return;
            long d = Done; One(known, over ? root : dicom, target, st);   // throws when it could not go on. Then the images wait
            if (Stop && Done == d) return; foreach (Rec r in known) if (r.Changed && !r.Need) Used++; st.Flush();
        }
    }
    // Counts the files that "Only DICOM files" would delete. It has to look into every file
    public sealed class ImageCount : Job
    {
        readonly string root; // The same rule as DeleteJob
        static bool Image(Head h, string p) { try { Kind k = h.Load(p); if (k == Kind.NoAccess || k == Kind.NotDicom || k == Kind.Empty || k == Kind.Zip) return false; if (h.HasMeta) return true; if (k != Kind.Ok) return false; string s = h.Str(0x00080018); return s.Length > 4 && s.All(delegate(char c) { return c == '.' || (c >= '0' && c <= '9'); }); } catch (Exception) { return false; } }
        public ImageCount(string root) { this.root = root.Length > 3 ? root.TrimEnd('\\') : root; Title = "Counting DICOM files"; }
        protected override void Run()
        {
            int e0 = Win.List(root, delegate(FindData d) { }); if (e0 != 0) throw new DmException(Win.Text(e0)); BlockingCollection<object[]> q = new BlockingCollection<object[]>(new ConcurrentStack<object[]>()); int open = 1; q.Add(new object[] { root, null });
            All(Math.Min(32, Speed.Max), delegate(int i)
            {
                Head h = new Head(); object[] o; while (true)
                {
                    if (!q.TryTake(out o, 100)) { if (q.IsCompleted) return; continue; } string dir = (string)o[0]; List<KeyValuePair<string, long>> part = o[1] as List<KeyValuePair<string, long>>;
                    try
                    {
                        if (part == null) { Now = dir; List<KeyValuePair<string, long>> l = new List<KeyValuePair<string, long>>(); Win.List(dir, delegate(FindData d) { if (Stop) return; if ((d.Attr & 16) != 0) { if ((d.Attr & 0x400) == 0) { Interlocked.Increment(ref open); q.Add(new object[] { Win.Join(dir, d.Name), null }); } return; } l.Add(new KeyValuePair<string, long>(d.Name, (long)d.SizeHigh << 32 | d.SizeLow)); if (l.Count == 500) { Interlocked.Increment(ref open); q.Add(new object[] { dir, l }); l = new List<KeyValuePair<string, long>>(); } }); part = l; }
                        foreach (KeyValuePair<string, long> f in part) { if (!Hold()) break; if (Image(h, Win.Join(dir, f.Key))) { Interlocked.Increment(ref Done); Interlocked.Add(ref Bytes, f.Value); } }
                    }
                    finally { if (Interlocked.Decrement(ref open) == 0) q.CompleteAdding(); }
                }
            });
        }
    }
    // The tags of some files, for the tag editor. At most 200 files are read
    public sealed class TagsJob : Job { readonly IList<Rec> l; public List<TagRow> Rows; public string Bad = ""; readonly State st; readonly string root; public TagsJob(IList<Rec> l, State st, string root) { this.st = st; this.root = root; this.l = l; Title = "Reading tags"; } protected override void Run() { List<string> p = new List<string>(); int step = Math.Max(1, (l.Count + 199) / 200); for (int i = 0; i < l.Count; i += step) p.Add(st != null && l[i].M != null ? st.PathOf(l[i], root) : l[i].Path); Rows = TagRow.Read(p, out Bad); } }
    // Removes empty folders and nothing else
    public sealed class TidyJob : Job
    {
        readonly string root; public TidyJob(string root) { this.root = root; Title = "Removing empty folders"; }
        void Dir(string p) { if (Stop) return; List<string> l = new List<string>(); Win.List(p, delegate(FindData d) { if ((d.Attr & 16) != 0 && (d.Attr & 0x400) == 0) l.Add(d.Name); }); foreach (string n in l) Dir(Win.Join(p, n)); if (Win.DeleteDir(p) == 0) Done++; } protected override void Run() { Dir(root); }
    }

    // Lists from the catalogue: studies, files, problems
    public sealed class ListJob : Job
    {
        readonly Catalog c; readonly State st; readonly string what, file, fmt; readonly Dictionary<string, string> clinic; public ListJob(Catalog c, State st, string what, string file, string fmt, Dictionary<string, string> clinic) { this.c = c; this.st = st; this.what = what; this.file = file; this.fmt = fmt; this.clinic = clinic; Title = "Saving the list"; }
        string Cl(Meta m) { string s; return clinic.TryGetValue(m.Institution, out s) ? s : m.Institution; }
        protected override void Run()
        {
            if (what == "studies") using (Table t = new Table(file, fmt, new string[] { "Clinic", "Patient ID", "Patient", "Study date", "Modality", "Description", "Images", "Sent", "Errors", "Study UID" }))
            {
                Dictionary<string, int[]> n = new Dictionary<string, int[]>(); Dictionary<string, Meta> m = new Dictionary<string, Meta>(); foreach (Rec r in c.Files) if (r.Ok && !r.Dup) { int[] x; if (!n.TryGetValue(r.M.Study, out x)) { n[r.M.Study] = x = new int[3]; m[r.M.Study] = r.M; } x[0]++; if (r.Sent) x[1]++; if (r.Error) x[2]++; }
                foreach (KeyValuePair<string, int[]> k in n) { Meta a = m[k.Key]; t.Row(Cl(a), a.PatientId, a.Patient, a.Date, a.Modality, a.Description, k.Value[0].ToString(), k.Value[1].ToString(), k.Value[2].ToString(), k.Key); Done++; } t.Finish();
            }
            else if (what == "names") using (Table t = new Table(file, fmt, new string[] { "Name in files", "Files", "Clinic" })) { foreach (KeyValuePair<string, int> k in c.Names()) { string s; t.Row(k.Key, k.Value.ToString(), clinic.TryGetValue(k.Key, out s) ? s : ""); Done++; } t.Finish(); }
            else using (Table t = new Table(file, fmt, new string[] { "File", "Problem", "Detail" })) { foreach (Rec r in c.Files) if (r.Kind != Kind.Ok || r.Error || r.Dup || r.NoMeta) { t.Row(r.Path, r.Error ? "Not sent" : (r.Dup ? "Duplicate" : r.What), r.Error ? st.WhyBad(r) : (r.Why ?? "")); Done++; } t.Finish(); }
        }
    }

    // Everything that can stop a long run is checked in one go before it starts
    public sealed class PreCheck : Job
    {
        readonly string root, data; readonly bool failed; readonly Target t; readonly string[] aes; readonly Catalog cat; readonly ICollection<string> names; readonly Dictionary<string, string> ae, rename; List<string> pairs; public long Uncorrected; public string Who = ""; public readonly List<Check> Checks = new List<Check>(); public readonly List<string> NodeState = new List<string>(); public long Left, LeftBytes;
        // data: where the status is saved. names: the clinic names whose images will be sent, null when only the connection is tested
        public long Held; public State St; public PreCheck(string root, string data, Target t, string[] aes, Catalog cat, ICollection<string> names, bool onlyFailed, Dictionary<string, string> ae, Dictionary<string, string> rename) { failed = onlyFailed; this.ae = ae; this.rename = rename; this.root = root; this.data = data; this.t = t; this.aes = aes; this.cat = cat; this.names = names; Title = "Checking"; }
        void Add(string a, string b, string l) { lock (Checks) Checks.Add(new Check(a, b, l)); }
        protected override void Run()
        {
            Dictionary<string, long> per = new Dictionary<string, long>(StringComparer.Ordinal); int broken = cat == null ? 0 : cat.Broken; if (cat != null) pairs = cat.Pairs(); if (cat != null && names != null) foreach (Rec r in cat.For(names)) if (r.Ok && !r.Dup && !r.Sent && (!failed || r.Error)) { if (St != null && St.NeedCount > 0 && !string.IsNullOrEmpty(St.WhyNeed(r))) { Held++; continue; } Left++; LeftBytes += r.Size; string a; string name = r.M == null ? "" : r.M.Institution ?? ""; if (ae != null) { if (!ae.TryGetValue(name, out a)) a = "?"; long k; per.TryGetValue(a, out k); per[a] = k + 1; } if (rename != null && !r.Changed && rename.ContainsKey(name)) Uncorrected++; }
            if (per.Count > 0) { List<string> w = per.OrderByDescending(delegate(KeyValuePair<string, long> k) { return k.Value; }).Take(4).Select(delegate(KeyValuePair<string, long> k) { return k.Key + " gets " + k.Value.ToString("N0", CultureInfo.InvariantCulture) + (k.Value == 1 ? " image" : " images"); }).ToList(); if (per.Count > 4) w.Add((per.Count - 4) + " more AE titles get the rest"); Who = string.Join(", ", w) + "."; }
            string e = root.Length == 0 ? "" : Win.Access(root, false); if (root.Length > 0) Add("DICOM folder", e.Length == 0 ? "Can be read" : e + ". Check that the disk or share is connected", e.Length == 0 ? "ok" : "bad");
            long f = Win.Free(data); double need = Left * 100.0 + 5e8; Add("Disk space", f < 0 ? "Could not be read" : (f < need ? "Only " + (f / 1000000) + " MB free on the disk with " + data + ". What has been sent is saved there" : (f / 1000000000).ToString("N0", CultureInfo.InvariantCulture) + " GB free. Sending needs almost nothing"), f >= 0 && f < need ? "bad" : "ok");
            int bad = 0; string[] res = new string[t.Nodes.Count]; All(t.Nodes.Count, delegate(int i)
            {
                Node n = t.Nodes[i]; List<string> no = new List<string>(); Check worst = null; int k = 0; foreach (string ae in aes) { if (Stop) return; List<Check> l = Pacs.Test(n.Host, n.Port, t.Tls, t.Thumb, t.Calling, ae, k++ == 0 ? pairs : null, Math.Min(15, t.Timeout)); Check b = l.Find(delegate(Check x) { return x.Level == "bad"; }); if (b != null) { worst = b; if (b.Text == "AE title") no.Add(ae); else break; } else { b = l.Find(delegate(Check x) { return x.Level == "warn"; }); if (b != null) Add(n.Address + ": " + b.Text, b.Detail, "warn"); } }
                bool down = worst != null && worst.Text != "AE title"; if (down) Interlocked.Increment(ref bad); res[i] = down ? worst.Detail : (no.Count > 0 ? worst.Detail : "Ready"); if (down) Add("PACS " + n.Address, worst.Detail, t.Nodes.Count > 1 ? "warn" : "bad"); else if (no.Count > 0) Add("PACS " + n.Address, worst.Detail + (no.Count > 1 ? " and " + (no.Count - 1) + " more" : ""), no.Count == aes.Length ? "bad" : "warn"); else Add("PACS " + n.Address, "Answers and accepts " + (aes.Length == 1 ? "the AE title" : "all AE titles (" + aes.Length + ")"), "ok");
            }); NodeState.AddRange(res); if (bad == t.Nodes.Count && bad > 1) Add("PACS", "No server answers", "bad");
            Add("Files", broken > 0 ? (broken == 1 ? "1 broken file is" : broken.ToString("N0", CultureInfo.InvariantCulture) + " broken files are") + " left out" : "No broken files", broken > 0 ? "warn" : "ok"); Add("Computer", "Does not fall asleep. Windows Update can still restart it", (LeftBytes + Left * 2e5) / 5e7 > 86400 ? "warn" : "ok");
        }
    }

    // Work on long lists. PowerShell is far too slow for millions of rows
    public static class Many
    {
        public static List<StudyRow> Diff(IEnumerable<StudyRow> rows) { List<StudyRow> o = new List<StudyRow>(); foreach (StudyRow r in rows) if (r.Status != "Complete") o.Add(r); return o; }
        public static List<StudyRow> Missing(IEnumerable<StudyRow> rows) { List<StudyRow> o = new List<StudyRow>(); foreach (StudyRow r in rows) if (r.Status != "Complete" && r.Status != VerifyJob.NotCompared && !r.Status.StartsWith("Error")) o.Add(r); return o; }
        // The images to send again: only those that the PACS does not have when it has told which, otherwise the whole study. None when the images were not compared, because then nothing says that one is missing
        public static IEnumerable<Rec> Lost(StudyRow r) { if (r.Status == VerifyJob.NotCompared) return new Rec[0]; return r.Gone != null ? (IEnumerable<Rec>)r.Gone : r.Files; }
        public static long Images(IEnumerable<StudyRow> rows) { long n = 0; foreach (StudyRow r in rows) n += r.Gone != null ? r.Gone.Count : r.Here; return n; }
        public static void Forget(State st, IEnumerable<StudyRow> rows) { foreach (StudyRow r in rows) foreach (Rec f in Lost(r)) st.Unsent(f); st.Flush(); }
        public static string Size(double b) { string[] u = { "bytes", "KB", "MB", "GB" }; int i = 0; while (i < 4 && b >= 1000) { b /= 1000; i++; } return b.ToString(i == 0 || (b >= 10 && i < 4) ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + (i == 4 ? "TB" : u[i]); }
        // The same reason for many images is one reason: what the PACS adds after the code is left out
        public static string Reason(string why) { why = (why ?? "").Trim(); int i = why.IndexOf("): ", StringComparison.Ordinal); if (i > 0) why = why.Substring(0, i + 1); if (why == Loaded.SpoiledWhy) why = "The corrected copy is damaged"; return why.Length == 0 ? "The reason is not known" : why.TrimEnd('.'); }
        // What to do about it, short
        public static string Cure(string why)
        {
            string w = why.ToLowerInvariant(); Func<string, bool> has = delegate(string x) { return w.Contains(x); };
            if (has("send again")) return ""; if (has("corrected copy") || has("changed copy")) return "Choose Finish corrections. Then send again.";
            if (has("out of space") || has("a700") || has("out of resources")) return "Free some space in the PACS, then send again."; if (has("ae title")) return "Add the AE title in the PACS, or change it in the list, then send again.";
            if (has("not found") || has("cannot be opened") || has("access denied") || has("in use") || has("disk")) return "Check the disk or share with the files, then send again."; if (has("does not accept") || has("does not support") || has("no server can") || has("not supported")) return "The PACS cannot store this kind of image. Ask the supplier of the PACS.";
            if (has("already has")) return "Nothing to do if it is the same image."; if (has("answer") || has("connect") || has("network") || has("time") || has("abort")) return "Check that the PACS is running, then send again."; if (has("changed since") || has("cut off") || has("damaged")) return "Scan the files again."; return "Send again. If it does not help, ask the supplier of the PACS.";
        }
        // A path made shorter in the middle, so the disk and the last folders are seen
        public static string Short(string p, int max)
        {
            if (p == null || p.Length <= max || max < 8) return p; string cut = "\\...\\"; string[] s = p.Split('\\'); int head = p.StartsWith("\\\\") ? 4 : 1; if (s.Length > head + 1)
            {
                string a = string.Join("\\", s, 0, head); string b = s[s.Length - 1]; if (a.Length + cut.Length + b.Length <= max) { int f = head, e = s.Length - 1; while (f < e) { bool more = false; if (a.Length + cut.Length + b.Length + s[e - 1].Length + 1 <= max && e - 1 > f) { b = s[--e] + "\\" + b; more = true; } if (f < e - 1 && a.Length + cut.Length + b.Length + s[f].Length + 1 <= max) { a += "\\" + s[f++]; more = true; } if (!more) break; } return a + cut + b; }
            }
            int t = (max - 3) * 2 / 3; return p.Substring(0, max - 3 - t) + "..." + p.Substring(p.Length - t);
        }
        public static double Bytes(IEnumerable<Rec> l) { double n = 0; foreach (Rec r in l) n += r.Size; return n; }
        public static IEnumerable<Rec> Failed(IEnumerable<Rec> l) { return l.Where(delegate(Rec r) { return r.Error; }); }
    }

    // Where the window is placed. Everything is counted in the pixels of the screen, and the scale is 1.5 for 150 %
    public struct Area { public double X, Y, W, H, Scale; public bool Main; public Area(double x, double y, double w, double h, double scale, bool main) { X = x; Y = y; W = w; H = h; Scale = scale; Main = main; } }
    public static class Fit
    {
        // The size at the first start, for a screen that has w x h pixels without the taskbar. Small screens are used almost completely
        public static double[] First(double w, double h, double scale)
        {
            double a = w / scale, b = h / scale; bool small = a < 1500 || b < 800; double x = small ? a * 0.97 : Math.Min(1600, a * 0.75), y = small ? b * 0.97 : Math.Min(1000, b * 0.85); return new double[] { Math.Floor(x * scale), Math.Floor(y * scale) };
        }
        static double Over(double x, double y, double w, double h, Area a) { double p = Math.Min(x + w, a.X + a.W) - Math.Max(x, a.X), q = Math.Min(y + h, a.Y + a.H) - Math.Max(y, a.Y); return p > 0 && q > 0 ? p * q : 0; }
        public static Area Best(double x, double y, double w, double h, IList<Area> all) { Area b = all[0]; foreach (Area a in all) if (a.Main) b = a; double top = 0; foreach (Area a in all) { double o = Over(x, y, w, h, a); if (o > top) { top = o; b = a; } } return b; }
        // A place that was saved, moved and made smaller when needed so all of it is on a screen that exists. s: x, y, w, h, scale
        public static double[] Place(double[] s, IList<Area> all) { double k = s[4] > 0 ? s[4] : 1; Area a = Best(s[0], s[1], s[2], s[3], all); double w = Math.Min(a.W, s[2] / k * a.Scale), h = Math.Min(a.H, s[3] / k * a.Scale); return new double[] { Math.Max(a.X, Math.Min(s[0], a.X + a.W - w)), Math.Max(a.Y, Math.Min(s[1], a.Y + a.H - h)), w, h, a.Scale }; }
        public static double[] Center(Area a) { double[] s = First(a.W, a.H, a.Scale); return new double[] { a.X + Math.Floor((a.W - s[0]) / 2), a.Y + Math.Floor((a.H - s[1]) / 2), s[0], s[1], a.Scale }; }

        [StructLayout(LayoutKind.Sequential)] struct R { public int L, T, Rt, B; } [StructLayout(LayoutKind.Sequential)] struct Mi { public int Size; public R Mon, Work; public uint Flags; }
        [StructLayout(LayoutKind.Sequential)] struct Wp { public int Size, Flags, Show; public int a, b, c, d; public R Normal; }
        delegate bool Each(IntPtr m, IntPtr dc, IntPtr r, IntPtr p);
        [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, Each f, IntPtr p); [DllImport("user32")] static extern bool GetMonitorInfo(IntPtr m, ref Mi i); [DllImport("shcore")] static extern int GetDpiForMonitor(IntPtr m, int kind, out uint x, out uint y);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int c, uint f); [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out R r); [DllImport("user32")] static extern bool IsIconic(IntPtr h); [DllImport("user32")] static extern bool IsZoomed(IntPtr h); [DllImport("user32")] static extern short GetAsyncKeyState(int k);
        // The screens without their taskbars
        public static List<Area> Screens()
        {
            List<Area> l = new List<Area>(); Each f = delegate(IntPtr m, IntPtr dc, IntPtr r, IntPtr p) { Mi i = new Mi(); i.Size = Marshal.SizeOf(typeof(Mi)); if (!GetMonitorInfo(m, ref i)) return true; uint x = 96, y = 96; try { if (GetDpiForMonitor(m, 0, out x, out y) != 0) x = 96; } catch (Exception) { x = 96; } l.Add(new Area(i.Work.L, i.Work.T, i.Work.Rt - i.Work.L, i.Work.B - i.Work.T, x / 96.0, (i.Flags & 1) != 0)); return true; };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, f, IntPtr.Zero); if (l.Count == 0) l.Add(new Area(0, 0, 1024, 700, 1, true)); return l;
        }
        static string seen = ""; static double[] mine; public static double[] Now(IntPtr h, IList<Area> all) { R r; GetWindowRect(h, out r); return new double[] { r.L, r.T, r.Rt - r.L, r.B - r.T, Best(r.L, r.T, r.Rt - r.L, r.B - r.T, all).Scale }; }
        static string Sign(IList<Area> all) { return string.Join(";", all.Select(delegate(Area a) { return a.X + "," + a.Y + "," + a.W + "," + a.H + "," + a.Scale; })); }
        static void Move(IntPtr h, double[] p) { SetWindowPos(h, IntPtr.Zero, (int)p[0], (int)p[1], (int)p[2], (int)p[3], 0x14); mine = Now(h, Screens()); }
        // saved: "x,y,w,h,scale" or "" at the first start
        public static void Start(IntPtr h, string saved) { List<Area> all = Screens(); seen = Sign(all); double[] s = Read(saved); Area main = all.Find(delegate(Area a) { return a.Main; }); if (main.W <= 0) main = all[0]; Move(h, s != null ? Place(s, all) : Center(main)); }
        public static double[] Read(string s) { string[] p = (s ?? "").Split(','); double[] d = new double[5]; if (p.Length < 5) return null; for (int i = 0; i < 5; i++) if (!double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out d[i]) || Math.Abs(d[i]) > 100000) return null; return d[2] < 200 || d[3] < 200 ? null : d; }
        // Called once a second. Returns the new place when the user has moved or sized the window, otherwise "". When the screens change, the window is brought back in
        public static string Look(IntPtr h)
        {
            if (h == IntPtr.Zero || IsIconic(h) || IsZoomed(h) || GetAsyncKeyState(1) < 0) return ""; List<Area> all = Screens(); string g = Sign(all); double[] n = Now(h, all); Area a = Best(n[0], n[1], n[2], n[3], all);
            if (g != seen || n[2] > a.W + 16 || n[3] > a.H + 16) { bool first = g != seen; seen = g; double[] p = Place(n, all); if (Math.Abs(p[0] - n[0]) + Math.Abs(p[1] - n[1]) + Math.Abs(p[2] - n[2]) + Math.Abs(p[3] - n[3]) > 1) { Move(h, p); return ""; } if (first) { mine = n; return ""; } }
            if (mine != null) { double d = 0; for (int i = 0; i < 5; i++) d += Math.Abs(mine[i] - n[i]); if (d < 1) return ""; } mine = n; return string.Join(",", n.Select(delegate(double x) { return x.ToString(CultureInfo.InvariantCulture); }));
        }
    }

    public static class Desk
    {
        [DllImport("kernel32")] static extern uint SetErrorMode(uint m);
        // Windows never stops the program with a question about a disk that was removed
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int c); [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int c, uint f); [DllImport("user32")] static extern bool FlashWindow(IntPtr h, bool on);
        // Puts the window above all others. When Windows does not let it take the keyboard, its icon in the taskbar blinks
        public static bool Front(IntPtr h) { SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x53); bool ok = SetForegroundWindow(h); if (!ok) FlashWindow(h, true); return ok; }
        public static void Quiet() { SetErrorMode(1); }
        // Garbage collection in the background, so millions of rows do not stop the window
        public static void Smooth() { try { System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency; } catch (Exception) { } }
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class Dlg { }
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDlg { [PreserveSig] int Show(IntPtr o); void a1(); void a2(); void a3(); void a4(); void a5(); void SetOptions(uint o); void GetOptions(out uint o); void a6(); void SetFolder(IItem i); void a7(); void a8(); void a9(); void b1(); void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string t); void b2(); void b3(); void GetResult(out IItem i); }
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IItem { void a1(); void a2(); void GetDisplayName(uint k, [MarshalAs(UnmanagedType.LPWStr)] out string n); }
        [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string p, IntPtr b, [MarshalAs(UnmanagedType.LPStruct)] Guid g, out IItem i);
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
        // The folder window of Windows. "" = cancelled
        public static string Folder(IntPtr owner, string title, string start)
        {
            IDlg d = (IDlg)new Dlg(); uint o; d.GetOptions(out o); d.SetOptions(o | 0x20 | 0x40); d.SetTitle(title); try { if (start.Length > 0 && Directory.Exists(start)) { IItem s; SHCreateItemFromParsingName(start, IntPtr.Zero, new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), out s); d.SetFolder(s); } } catch (Exception) { }
            if (d.Show(owner) != 0) return ""; IItem r; d.GetResult(out r); string p; r.GetDisplayName(0x80058000, out p); return p;
        }
        public static void Frame(IntPtr h, bool dark, int color) { int v = dark ? 1 : 0; DwmSetWindowAttribute(h, 20, ref v, 4); DwmSetWindowAttribute(h, 35, ref color, 4); }
    }
}
