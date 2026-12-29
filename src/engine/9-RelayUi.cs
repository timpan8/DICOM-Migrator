namespace Dm
{
    // ---- what the page of PACS to PACS needs beside the transfer
    // Opens a list in the background. A long one takes some seconds
    public sealed class RelayOpen : Job { readonly string home; readonly RelayPlan plan; public Relay R; public string Problem = ""; public RelayOpen(string home, RelayPlan plan) { this.home = home; this.plan = plan; Title = "Opening the list"; } protected override void Run() { try { if (plan != null && Relay.Exists(home)) throw new DmException("There is a list already"); R = new Relay(home, plan); } catch (DmException e) { Problem = e.Message; } catch (IOException e) { Problem = e.Message; } catch (UnauthorizedAccessException e) { Problem = e.Message; } } }

    // What is not moved, with the reasons
    public sealed class RelaySave : Job { readonly Relay r; readonly string file; public string Problem = ""; public RelaySave(Relay r, string file) { this.r = r; this.file = file; Title = "Saving the list"; } protected override void Run() { try { File.WriteAllText(file, r.Export(), new UTF8Encoding(true)); } catch (IOException e) { Problem = "The list could not be saved. " + e.Message; } catch (UnauthorizedAccessException e) { Problem = "The list could not be saved. " + e.Message; } } }

    // Tries everything that a transfer needs, and says what IT must change. Nothing is saved, and nothing is sent to the new PACS
    public sealed class RelayTry : Job
    {
        readonly RelayPlan p; public readonly List<string> Lines = new List<string>(); public bool Works = true; public bool Get;   // Lines: "ok|text", "warn|text" or "error|text"
        public RelayTry(RelayPlan p) { this.p = p; Get = p.From.Get; Title = "Testing"; }
        void Say(string kind, string text) { lock (Lines) Lines.Add(kind + "|" + text); if (kind == "error") Works = false; }
        // One image comes and is thrown away. "" = it works
        string One(PacsStudy st, bool get)
        {
            Source s = p.From; bool was = s.Get; int wait = s.Timeout; s.Get = get; s.Timeout = Math.Min(20, wait); int n = 0; try
            {
                using (Fetcher f = new Fetcher(s, delegate() { return Stop || n > 0; }))
                {
                    f.Into = delegate(DicomLine w, Msg m, string ts, string from) { w.Data(null); Interlocked.Increment(ref n); return "This was only a test"; }; f.Begin(""); bool a, b; List<Picture> l = f.Pictures(st, out a, out b); Order o = new Order(); o.Study = st; o.Want = l; o.Listed = o.Counted = l.Count > 0; if (l.Count > 1) o.Skip = new HashSet<string>(l.Skip(1).Select(delegate(Picture x) { return x.Sop; }));
                    f.Fetch(o); if (n > 0) return ""; return f.Setup.Length > 0 ? f.Setup : (o.Missing.Count > 0 ? o.Missing[0].Value : (o.Error.Length > 0 ? o.Error : "No image came"));
                }
            }
            catch (DmException e) { return n > 0 ? "" : e.Message; } catch (ServerAway e) { return n > 0 ? "" : e.Message; } finally { s.Get = was; s.Timeout = wait; }
        }
        protected override void Run()
        {
            string no = p.Wrong(); if (no.Length > 0) { Say("error", no); return; } PacsStudy st = null; Func<bool> stop = delegate() { return Stop; };
            using (Fetcher f = new Fetcher(p.From, stop)) { string t = f.Test(); if (t.Length > 0) { Say("error", "The old PACS: " + t); return; } try { st = f.Any(); } catch (ServerAway e) { Say("error", "The old PACS: " + e.Message); return; } } Say("ok", "The old PACS answers and can be searched."); if (Stop) return;
            if (st == null) Say("warn", "The old PACS shows no studies to this program, so fetching could not be tested.");
            else if (!p.Straight)
            {
                string a = One(st, true); if (Stop) return; if (a.Length == 0) { Get = true; Say("ok", "Images can be fetched from it (C-GET)."); } else { string b = One(st, false); if (Stop) return; if (b.Length == 0) { Get = false; Say("ok", "Images can be fetched from it (C-MOVE)."); } else Say("error", "No image could be fetched. " + b.TrimEnd('.') + "." + (b.IndexOf("IT must", StringComparison.Ordinal) >= 0 ? "" : " IT adds this computer to the old PACS: AE title " + p.From.Calling + ", port " + p.From.Listen + ".") + " The firewall of this computer must let the port in."); }
            }
            if (p.Files) { try { Win.MakeDir(p.Folder); string x = Win.Join(p.Folder, "test-" + Guid.NewGuid().ToString("N") + ".tmp"); using (NewFile f = new NewFile(x, 0)) { } Win.Delete(x); Say("ok", "Files can be saved in the folder."); } catch (DmException e) { Say("error", "Files cannot be saved in the folder. " + e.Message); } return; }
            string q; using (Fetcher f = new Fetcher(p.Target(p.ToAe, 0), stop)) q = f.Test(); if (q.Length > 0) { Say("error", "The new PACS: " + q + ". Without searching nothing can be proven to be there."); return; } if (Stop) return;
            foreach (KeyValuePair<string, int> e in p.Ends) { string ct = "1.2.840.10008.5.1.4.1.1.2|" + Assoc.ExplicitVr, im = "1.2.840.10008.5.1.4.1.1.2|" + Assoc.ImplicitVr; try { using (Assoc a = new Assoc(e.Key, e.Value, p.Tls, p.Thumb, p.Calling, p.ToAe, new List<string>(new string[] { ct, im }), 10000)) { bool yes = a.Accepts(ct) || a.Accepts(im); a.Release(); if (!yes) { Say("error", "The new PACS answers, but does not let this program send images."); return; } } } catch (Exception x) { if (!(x is IOException || x is SocketException || x is Rejected || x is System.Security.Authentication.AuthenticationException)) throw; Say("error", "The new PACS at " + e.Key + ": " + Sender.Clean(x)); return; } } Say("ok", "The new PACS takes images and can be searched.");
            if (p.Straight) using (Fetcher f = new Fetcher(p.From, stop)) try { Msg m = f.Push("1.2.826.0.1.3680043.10.1457.9.1", null, p.ToAe, null, null); if (m == null) return; if (m.Status == 0xA801) Say("error", "The old PACS does not know the new one. IT adds it to the old PACS: AE title " + p.ToAe + ", address " + p.Hosts.Replace(":", " port ").Replace(";", ", ") + "."); else Say("ok", "The old PACS knows the new one. Try a few studies first to see that images get through."); } catch (DmException e) { Say("error", "The old PACS: " + e.Message); } catch (ServerAway e) { Say("error", "The old PACS: " + e.Message); }
        }
    }

    // One study in the list of the window
    public sealed class RelayRow : Row
    {
        readonly StudyList l; public readonly int Id; internal int At; internal RelayRow(StudyList l, int id, int at) { this.l = l; Id = id; At = at; } Relay R { get { return l.R; } }
        public bool IsGroup { get { return false; } } public bool InGroup { get { return false; } } public bool Open { get { return false; } }
        public bool? On { get { return l.IsOn(Id); } } public bool CanTick { get { return l.CanTick(Id); } }
        public string Date { get { return R.DateOf(Id); } } public string Patient { get { return StudyList.Person(R.Patient(Id)); } } public string PatientId { get { return R.PatientId(Id); } } public string Modality { get { return R.Modality(Id).Replace("\\", ", "); } } public string Text { get { return R.Text(Id); } } public string Clinic { get { return R.Shown(l.Places, Id); } }
        public string Images { get { int n = R.Images(Id); return n == 0 ? "" : n.ToString("N0", CultureInfo.InvariantCulture); } } public string State { get { string s = Relay.Say(R.State(Id)), w = R.Why(Id); RelayState t = R.State(Id); return R.Alike(Id) ? "As many are there, not compared yet" : t == RelayState.Part && R.Images(Id) > 0 ? R.There(Id) + " of " + R.Images(Id) + " are there" : ((t == RelayState.Failed || t == RelayState.Held) && w.Length > 0 ? w : s); } }
        internal void Tell() { P("On"); } internal void TellAll() { P(""); } public override bool Equals(object o) { RelayRow x = o as RelayRow; return x != null && x.l == l && x.Id == Id; } public override int GetHashCode() { return Id; }
    }
    public sealed class RelayRows : System.Collections.IList
    {
        internal readonly StudyList L; internal readonly int[] Ids; internal RelayRows(StudyList l, int[] ids) { L = l; Ids = ids; } public int Count { get { return Ids.Length; } } public object this[int i] { get { return L.RowAt(Ids[i], i); } set { throw new NotSupportedException(); } }
        public int IndexOf(object o) { RelayRow x = o as RelayRow; if (x == null) return -1; return x.At < Ids.Length && Ids[x.At] == x.Id ? x.At : Array.IndexOf(Ids, x.Id); } public bool Contains(object o) { return IndexOf(o) >= 0; } public System.Collections.IEnumerator GetEnumerator() { for (int i = 0; i < Ids.Length; i++) yield return this[i]; }
        public bool IsReadOnly { get { return true; } } public bool IsFixedSize { get { return true; } } public bool IsSynchronized { get { return false; } } public object SyncRoot { get { return this; } } public int Add(object o) { throw new NotSupportedException(); } public void Clear() { throw new NotSupportedException(); } public void Insert(int i, object o) { throw new NotSupportedException(); } public void Remove(object o) { throw new NotSupportedException(); } public void RemoveAt(int i) { throw new NotSupportedException(); } public void CopyTo(Array a, int at) { for (int i = 0; i < Ids.Length; i++) a.SetValue(this[i], at + i); }
    }
    // The studies that the filter gives, with ticks, for the common list of the window. Everything that is missing is ticked, and only what the user has unticked is remembered. Make it in a job
    public sealed class StudyList
    {
        internal readonly Relay R; internal readonly RelayPlaces Places; readonly int[] all; int[] shown; int anchor = -1; bool anchorOn; readonly List<WeakReference> live = new List<WeakReference>(); public readonly List<string> Kinds = new List<string>(); public readonly List<long> KindN = new List<long>(); public Action Changed;
        public RelayRows Rows { get; private set; } public int Ticked { get; private set; } public long TickedImages { get; private set; } public int CanTickN { get; private set; } public int Matching { get { return all.Length; } } public bool Unknown { get; private set; } public int Alike { get; private set; }   // Unknown: some studies do not say how many images they have
        public StudyList(Relay r, RelayPick pick, RelayPlaces places) { R = r; Places = places; string was = pick.What; pick.What = "all"; try { all = r.Find(pick, places); } finally { pick.What = was; } Tally(); Show(Find("", "", "", false)); }
        public void Tally() { long[] n = new long[8]; int[] a = all; long alike = 0; foreach (int i in a) if (R.Alike(i)) alike++; else n[(int)R.State(i)]++; Kinds.Clear(); KindN.Clear(); foreach (RelayState s in new RelayState[] { RelayState.Failed, RelayState.Held, RelayState.Part, RelayState.There, RelayState.Done }) if (n[(int)s] > 0) { Kinds.Add(Relay.Say(s)); KindN.Add(n[(int)s]); } if (alike > 0) { Kinds.Add(Relay.AlikeSay); KindN.Add(alike); } Kinds.Add("All studies"); KindN.Add(a.Length); Count(); }
        void Count() { int t = 0, c = 0, like = 0; long im = 0; bool u = false; foreach (int i in all) if (CanTick(i)) { c++; if (!R.Off[i]) { t++; if (R.Alike(i)) like++; int k = R.Images(i); im += k; if (k == 0) u = true; } } Alike = like; Ticked = t; CanTickN = c; TickedImages = im; Unknown = u; }
        internal bool CanTick(int i) { RelayState s = R.State(i); return s == RelayState.New || s == RelayState.Part || s == RelayState.Failed; } internal bool IsOn(int i) { return CanTick(i) && !R.Off[i]; }
        internal RelayRow RowAt(int id, int at) { RelayRow r = new RelayRow(this, id, at); if (live.Count > 600) live.RemoveAll(delegate(WeakReference w) { return !w.IsAlive; }); live.Add(new WeakReference(r)); return r; }
        void Tell(bool every) { foreach (WeakReference w in live.ToArray()) { RelayRow r = w.Target as RelayRow; if (r != null) { if (every) r.TellAll(); else r.Tell(); } } if (Changed != null) Changed(); } public void Refresh() { Tell(true); }
        void Put(int i, bool v) { if (CanTick(i)) R.Off[i] = !v; }
        public void Toggle(int at) { if (at < 0 || at >= shown.Length || !CanTick(shown[at])) return; bool v = !IsOn(shown[at]); Put(shown[at], v); anchor = at; anchorOn = v; Count(); Tell(false); }
        public void Range(int at) { if (anchor < 0 || anchor >= shown.Length) { Toggle(at); return; } for (int i = Math.Min(anchor, at); i <= Math.Max(anchor, at) && i < shown.Length; i++) Put(shown[i], anchorOn); Count(); Tell(false); }
        public void All(bool v) { foreach (int i in shown) Put(i, v); Count(); Tell(false); }
        public bool? AllOn { get { bool a = false, b = false; foreach (int i in shown) if (CanTick(i)) { if (R.Off[i]) b = true; else a = true; if (a && b) return null; } return a; } }
        // The studies to move, the newest first
        public int[] Chosen() { return all.Where(IsOn).ToArray(); }
        public static string Person(string s) { string[] p = s.Split('=')[0].Split('^'); return string.Join(", ", p.Where(delegate(string x) { return x.Trim().Length > 0; }).Select(delegate(string x) { return x.Trim(); })); }
        internal sealed class View { public int[] Ids; }
        internal View Find(string q, string kind, string col, bool down)
        {
            List<int> o = new List<int>(); bool every = kind == "All studies"; foreach (int i in all) { if (kind.Length == 0 ? !CanTick(i) : !every && R.Said(i) != kind) continue; if (q.Length > 0 && !Has(R.Patient(i), q) && !Has(R.PatientId(i), q) && !Has(R.Accession(i), q) && !Has(R.Text(i), q) && !Has(R.Clinic(i), q) && !Has(R.DateOf(i), q) && !Has(Person(R.Patient(i)), q)) continue; o.Add(i); }
            int[] a = o.ToArray(); if (col == "Images") { int[] k = a.Select(delegate(int i) { return R.Images(i); }).ToArray(); Array.Sort(k, a); }
            else if (col.Length > 0) { string[] k = new string[a.Length]; for (int j = 0; j < a.Length; j++) { int i = a[j]; k[j] = col == "Date" ? R.Date(i) : (col == "Patient" ? R.Patient(i) : (col == "PatientId" ? R.PatientId(i) : (col == "Modality" ? R.Modality(i) : (col == "Text" ? R.Text(i) : (col == "Clinic" ? R.Shown(Places, i) : R.Said(i) + R.Why(i)))))); } Array.Sort(k, a, col == "Date" ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase); } if (col.Length > 0 && down) Array.Reverse(a); View v = new View(); v.Ids = a; return v;
        }
        static bool Has(string s, string q) { return s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0; }
        internal void Show(View v) { shown = v.Ids; anchor = -1; Rows = new RelayRows(this, shown); }
        public Job NewView(string q, string kind, string col, bool down) { return new StudyView(this, q, kind, col, down); }
    }
    public sealed class StudyView : Job { readonly StudyList l; readonly string q, kind, col; readonly bool down; StudyList.View v; public StudyView(StudyList l, string q, string kind, string col, bool down) { this.l = l; this.q = (q ?? "").Trim(); this.kind = kind ?? ""; this.col = col ?? ""; this.down = down; Title = "Sorting"; } protected override void Run() { v = l.Find(q, kind, col, down); } public StudyList List { get { return l; } } public RelayRows Use() { l.Show(v); return l.Rows; } }
    public sealed class ListStudies : Job { readonly Relay r; readonly RelayPick pick; readonly RelayPlaces places; public StudyList List; public List<KeyValuePair<string, int>>[] Tallies; public long[] Sums; public ListStudies(Relay r, RelayPick pick, RelayPlaces places) { this.r = r; this.pick = pick; this.places = places; Title = "Finding studies"; } protected override void Run() { StudyList l = new StudyList(r, pick, places); Tallies = new List<KeyValuePair<string, int>>[] { r.Tally(0, places), r.Tally(1, places), r.Tally(2, places) }; Sums = r.Sums(); List = l; } }
}
