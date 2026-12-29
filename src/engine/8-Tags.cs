namespace Dm
{
    // ---------------------------------------------------------------- change tags: lists, test result, anonymising, a file with old and new values, and taking the copies away
    // Replaces what tells who the patient is. The same patient gets the same code in all studies. The code is made from the ID and a secret that is only in the work folder.
    // The list follows the basic profile of the DICOM standard (PS3.15), but the IDs of studies, series and images, and the dates of studies, are kept
    public static class Anon
    {
        public const string Front = "ANON-", Method = "Names and IDs replaced. UIDs, dates and text in the image kept"; const string Abc = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        public static readonly string[] All = { "name", "owner", "id", "birth", "vet", "acc", "note", "private", "desc", "clinic" };
        public static string NewSecret() { byte[] b = new byte[16]; using (System.Security.Cryptography.RandomNumberGenerator r = System.Security.Cryptography.RandomNumberGenerator.Create()) r.GetBytes(b); StringBuilder s = new StringBuilder(); foreach (byte x in b) s.Append(x.ToString("x2")); return s.ToString(); }
        static Rule One(uint tag, string how, string find, string value) { Rule r = Rule.Make(tag, how, find, value); r.Set = "anon"; return r; }
        // The name before the ID: both codes come from the ID as it is now. The birth date after them, because it is used when there is no ID
        public static List<Rule> Rules(IEnumerable<string> kinds, string secret)
        {
            HashSet<string> k = new HashSet<string>(kinds); List<Rule> l = new List<Rule>(); if (k.Contains("name")) l.Add(One(0x00100010, "code", secret, Front)); if (k.Contains("id")) l.Add(One(0x00100020, "code", secret, Front)); if (k.Contains("birth")) l.Add(One(0x00100030, "year", "", ""));
            if (k.Contains("acc")) { l.Add(One(0x00080050, "code", secret, Front)); l.Add(One(0x00200010, "empty", "", "")); } if (k.Contains("vet")) l.Add(One(0x00080090, "empty", "", ""));
            l.Add(One(0, "strip", "", string.Join(",", All.Where(delegate(string x) { return k.Contains(x); })))); l.Add(One(0x00120063, "set", "", Ours + Make(secret, "3|" + l[l.Count - 1].Value))); return l;
        }
        // The choices that these rules were made from. Empty = the images are not anonymised
        public static string[] Kinds(IEnumerable<Rule> l) { foreach (Rule r in l) if (r.How == "strip") return r.Value.Split(','); return new string[0]; }
        // What the copies have in 0012,0063: the method and a mark that only this secret and these choices give. The numbers in it (here and in Rules) are changed when more is cleaned than before, so old copies are made again. "" = not anonymised, or with the rules of an older version
        public static string Mark(IEnumerable<Rule> l) { if (Kinds(l).Length == 0) return ""; foreach (Rule r in l) if (r.Tag == 0x00120063 && r.Set == "anon") return Now(r.Value) ? r.Value : ""; return ""; }
        const string Ours = Method + "\\3-"; public static bool Now(string mark) { return mark != null && mark.StartsWith(Ours, StringComparison.Ordinal); }
        // A mark of an older version: a name can be left in the copy, so it is not sent, also when nothing says any more that Anonymise was on
        public static bool Stale(string mark) { return mark != null && mark.StartsWith(Method + "\\", StringComparison.Ordinal) && !Now(mark); }
        [ThreadStatic] static System.Security.Cryptography.HMACSHA256 mac; [ThreadStatic] static string macOf;
        static byte[] Sum(string secret, string s) { if (macOf != secret) { byte[] k = new byte[secret.Length / 2]; for (int i = 0; i < k.Length; i++) k[i] = Convert.ToByte(secret.Substring(i * 2, 2), 16); mac = new System.Security.Cryptography.HMACSHA256(k); macOf = secret; } return mac.ComputeHash(Encoding.UTF8.GetBytes(s)); }
        // 50 bits, and one sign that shows that the code was made here. 16 signs in all, the most that fits in an accession number
        static string Make(string secret, string s) { ulong v = BitConverter.ToUInt64(Sum(secret, s), 0); StringBuilder b = new StringBuilder(); for (int i = 0; i < 10; i++) { b.Append(Abc[(int)(v & 31)]); v >>= 5; } return b.Append(End(secret, b.ToString())).ToString(); }
        static char End(string secret, string code) { return Abc[Sum(secret, "end|" + code)[0] & 31]; }
        // A code is never coded again
        static bool Is(Rule r, string v) { int f = r.Value.Length; return v.Length == f + 11 && v.StartsWith(r.Value, StringComparison.Ordinal) && v[f + 10] == End(r.Find, v.Substring(f, 10)); }
        internal static string Apply(Rule r, string v, Func<uint, string> at)
        {
            if (r.How == "year") { if (v.Length < 4) return ""; for (int i = 0; i < 4; i++) if (v[i] < '0' || v[i] > '9') return ""; return v.Substring(0, 4) + "0101"; }
            if (r.Tag != 0x00100010 && r.Tag != 0x00100020) return v.Length == 0 || Is(r, v) ? v : r.Value + Make(r.Find, r.Tag.ToString("x8") + "|" + v);
            string id = at(0x00100020) ?? ""; if (id.Length > 0) return Is(r, id) ? id : r.Value + Make(r.Find, "p|" + id);
            string n = at(0x00100010) ?? ""; if (Is(r, n)) return n; string o = at(0x00102297) ?? "", b = at(0x00100030) ?? ""; return r.Value + Make(r.Find, n.Length + b.Length > 0 ? "n|" + n + "|" + o + "|" + b : "s|" + at(0x0020000D));   // without an ID the name, the owner and the birth date tell the patients apart
        }
        // Reports and documents have the names in their text
        static bool Paper(string sop) { return sop.StartsWith("1.2.840.10008.5.1.4.1.1.88.", StringComparison.Ordinal) || sop.StartsWith("1.2.840.10008.5.1.4.1.1.104.", StringComparison.Ordinal) || sop.StartsWith("1.2.840.10008.5.1.4.1.1.11.", StringComparison.Ordinal) || sop == "1.2.840.10008.5.1.4.1.1.66"; }
        internal static string Strip(Head h, Rule r, List<Change> o)
        {
            if (Paper(h.Str(0x00080016))) return "A report, document or raw data can have the name in its text, so it cannot be anonymised"; return Wash.Run(h, r, o);
        }
    }

    // ---- what a test run found out
    public sealed class RuleSum
    {
        public readonly Rule Rule; public long Files; public int Most = 200; internal readonly ConcurrentDictionary<string, bool> Seen = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal), Used = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        public RuleSum(Rule r) { Rule = r; if (r == null) Most = 2000; else if (r.Map != null) Most = 1000; }
        static string Q(string s) { return "'" + (s.Length > 40 ? s.Substring(0, 40) + "..." : s) + "'"; }
        static string T(uint t) { string n = Tags.Name(t); return n.Length > 0 ? n : Tags.Show(t); }
        // A rule in words
        public static string Say(Rule r)
        {
            string s = T(r.Tag) + ": "; if (r.Set == "anon") return r.How == "strip" ? "Anonymise: tags that are removed" : "Anonymise: " + T(r.Tag); switch (r.How) { case "set": s += r.Value.Length == 0 ? "empty it" : "set to " + Q(r.Value); break; case "empty": s += "empty it"; break; case "replace": s += "replace " + Q(r.Find) + " with " + Q(r.Value); break; case "prefix": s += "add " + Q(r.Value) + " before"; break; case "suffix": s += "add " + Q(r.Value) + " after"; break; case "trim": s += "remove extra spaces"; break; case "copy": s += "copy from " + T(r.From); break; case "map": s += "from a list with " + r.Map.Count.ToString("N0", CultureInfo.InvariantCulture) + (r.Map.Count == 1 ? " row" : " rows"); break; }
            if (r.IfTag == 0) return s; s += ", when " + T(r.IfTag); switch (r.IfHow) { case "has": return s + " contains " + Q(r.IfText); case "is": return s + " is " + Q(r.IfText); case "starts": return s + " starts with " + Q(r.IfText); case "not": return s + " does not contain " + Q(r.IfText); case "empty": return s + " is empty"; } return s + " is not empty";
        }
    }
    // Patients that would get the same ID. After is empty when they lose their ID. A patient without an ID is in Before as None and a code of its own
    public sealed class Merge
    {
        public string After = ""; public readonly List<string> Before = new List<string>(); public readonly List<string> Names = new List<string>(); internal const string None = "(no ID) "; static bool Nobody(string id) { return id.StartsWith(None, StringComparison.Ordinal); }
        // What a yes is remembered by. Thousands of patients without an ID are remembered by a checksum, so the file of corrections stays small
        public string Key { get { string s = After + "\t" + string.Join("\t", Before); if (Before.Count < 1000 || !Before.Exists(Nobody)) return s; Key k = Dm.Key.New(); k.Add(s); return After + "\t" + Before.Count + "\t" + k; } }
        // True: a patient in the files has the new ID already, and it is not theirs
        public bool There { get { return After.Length > 0 && Before.Contains(After); } }
        // How many patients become how many, for the message and the question. would: before it is done
        public static string Say(List<Merge> l, bool would)
        {
            long n = 0, to = 0, lost = 0; foreach (Merge x in l) if (x.After.Length > 0) { n += x.Before.Count; to++; } else lost += x.Before.Count; string w = would ? " would " : " ", a = n > 0 ? n.ToString("N0", CultureInfo.InvariantCulture) + " patients" + w + "become " + to.ToString("N0", CultureInfo.InvariantCulture) : ""; if (lost == 0) return a; string b = lost.ToString("N0", CultureInfo.InvariantCulture) + (n > 0 ? "" : " patients") + w + "lose their ID"; return n > 0 ? a + ", and " + b : b;
        }
        public string Text { get { StringBuilder s = new StringBuilder(); for (int i = 0; i < Before.Count && i < 4; i++) { if (i > 0) s.Append(i == Before.Count - 1 ? " and " : ", "); if (Nobody(Before[i])) { s.Append(Names[i].Length > 0 ? Names[i] + " without an ID" : "a patient without an ID"); continue; } s.Append(Before[i]); if (Names[i].Length > 0) s.Append(" (").Append(Names[i]).Append(')'); } if (Before.Count > 4) s.Append(" and ").Append(Before.Count - 4).Append(" more"); return s.Append(After.Length > 0 ? " become " + After : " get an empty ID").ToString(); } }
    }
    // The values of the catalogue as they become after the rules, without reading the files
    public sealed class Meant
    {
        readonly List<Rule> rules; readonly Dictionary<string, string> clinic; string[] v; readonly Func<uint, string> at; bool miss; public Meant(List<Rule> rules, Dictionary<string, string> clinic) { this.rules = rules; this.clinic = clinic; at = delegate(uint t) { int i = Array.IndexOf(Meta.T, t); if (i < 0) { miss = true; return ""; } return v[i]; }; }
        // The name that the page Clinics knows the files by, the same as in EditJob.Rules
        internal static string Place(Meta m) { return m.Place; }
        static readonly int inst = Array.IndexOf(Meta.T, 0x00080080u);
        public string[] Of(Meta m)
        {
            string[] o = m.V; v = new string[o.Length]; for (int i = 0; i < v.Length; i++) v[i] = o[i] ?? ""; string c; if (clinic != null && clinic.TryGetValue(Place(m), out c)) v[inst] = c; else c = null;
            foreach (Rule r in rules)
            {
                int i = Array.IndexOf(Meta.T, r.Tag); if (i < 0) continue; miss = false; string cur = v[inst]; if (c != null) v[inst] = o[inst] ?? ""; bool hit = r.Hits(at) || miss; v[inst] = cur; if (i == inst) c = null;   // a condition on a tag that is not in the catalogue may be right
                if (!hit) continue; if (r.How == "copy") { miss = false; string x = at(r.From); if (!miss && x.Length > 0) v[i] = x; } else if (r.How == "code" || r.How == "year") v[i] = Anon.Apply(r, v[i], at); else v[i] = r.Apply(v[i]);
            }
            return v;
        }
        // True when the scan cannot tell which patient ID the images get, because a rule looks at a tag that is not in the list of files. Then the files have to be asked
        public static bool Unsure(List<Rule> rules) { return rules.Exists(delegate(Rule r) { return r.Tag == 0x00100020 && r.Set != "anon"; }) && rules.Exists(delegate(Rule r) { return r.Set != "anon" && (r.How == "copy" && Array.IndexOf(Meta.T, r.From) < 0 || r.IfTag != 0 && Array.IndexOf(Meta.T, r.IfTag) < 0); }); }
        // Who the images belong to: the ID, or without one the name, the owner and the birth date, or else the study. The same as for the codes of anonymised images
        internal static string Who(Meta m, string id) { if (id.Length > 0) return id; string n = m.Patient, b = m.Get(0x00100030), o = m.Get(0x00102297); Key k = Key.New(); k.Add(n.Length + b.Length > 0 ? "n|" + n + "|" + o + "|" + b : "s|" + m.Study); return Merge.None + k; }
        // before = after, for every patient ID. known: joins that the user has said yes to. asked: the new IDs that a test run found in the files, null = the scan knows them
        public static List<Merge> Joins(Catalog c, List<Rule> rules, Dictionary<string, string> clinic, ICollection<string> known, Func<bool> stop, Dictionary<Meta, HashSet<string>> asked = null)
        {
            List<Merge> l = new List<Merge>(); if (!rules.Exists(delegate(Rule r) { return r.Tag == 0x00100020; })) return l; string[] one = new string[1]; HashSet<string> ids; Meant w = new Meant(rules, clinic); int id = Array.IndexOf(Meta.T, 0x00100020u); Dictionary<string, Merge> by = new Dictionary<string, Merge>(StringComparer.Ordinal); HashSet<string> did = new HashSet<string>(StringComparer.Ordinal), changed = new HashSet<string>(StringComparer.Ordinal);
            foreach (Meta m in c.Metas) { if (stop()) return l; if (m.Files == 0) continue; string had = m.PatientId; IEnumerable<string> to = one; if (asked == null) one[0] = w.Of(m)[id].Trim(); else if (asked.TryGetValue(m, out ids)) to = ids; else one[0] = had; foreach (string b in to) { if (had.Length == 0 && b.Length == 0) continue; string a = Who(m, had); if (had != b) changed.Add(b); if (!did.Add(a + "\n" + b)) continue; Merge x; if (!by.TryGetValue(b, out x)) { by[b] = x = new Merge(); x.After = b; } x.Before.Add(a); x.Names.Add(m.Patient); } }
            foreach (Merge x in by.Values) if (x.Before.Count > 1 && changed.Contains(x.After)) { string[] b = x.Before.ToArray(), n = x.Names.ToArray(); Array.Sort(b, n, StringComparer.Ordinal); x.Before.Clear(); x.Before.AddRange(b); x.Names.Clear(); x.Names.AddRange(n); if (known == null || !known.Contains(x.Key)) l.Add(x); }
            l.Sort(delegate(Merge a, Merge b) { return b.Before.Count != a.Before.Count ? b.Before.Count.CompareTo(a.Before.Count) : string.CompareOrdinal(a.After, b.After); }); return l;
        }
    }
    // Only looks for patients that would become one, before images are corrected with what is saved
    public sealed class JoinJob : Job { readonly Catalog c; readonly Fixes f; public TagAsk Saved; public List<Merge> Joins = new List<Merge>(); public JoinJob(Catalog c, Fixes f) { this.c = c; this.f = f; Title = "Looking for images to correct"; }
        protected override void Run()
        {
            Dictionary<Meta, HashSet<string>> asked = null; if (Meant.Unsure(f.Rules)) { List<Rec> l = c.Where(""); Total = l.Count; EditJob j = new EditJob(l, f.Rules.FindAll(delegate(Rule r) { return r.How != "strip"; }), f.Clinic, c.Root, c.Root, false, true, null); j.KeepEarlier = false; j.AllRules = true; j.Saved = Saved; j.Ask(); Inner.Run(this, j); if (Stop) return; asked = j.NewIds(); }
            Joins = Meant.Joins(c, f.Rules, f.Clinic, f.Joined, delegate() { return Stop; }, asked);
        }
    }
    // A patient ID that is typed in the tag editor: who would become one with whom. Compared with the IDs that the images have now, with typed values and saved corrections. wrote: originals that the tag editor has overwritten since the scan
    // Images with the same ID now, or with the same ID, name, owner and birth date when they were scanned, are the same patient. So it is not asked about when the ID of one patient is written in another way, a few images at a time
    public sealed class TypedJoin : Job
    {
        const uint Id = 0x00100020; readonly Catalog c; readonly State st; readonly List<Rule> rules = new List<Rule>(); readonly Dictionary<string, string> clinic; readonly HashSet<Rec> mine, wrote; readonly string to; public readonly List<Merge> Joins = new List<Merge>();
        readonly Dictionary<string, string> up = new Dictionary<string, string>(StringComparer.Ordinal), named = new Dictionary<string, string>(StringComparer.Ordinal); readonly HashSet<string> did = new HashSet<string>(StringComparer.Ordinal);
        public TypedJoin(Catalog c, State st, Fixes f, IEnumerable<Rec> files, string id, IEnumerable<Rec> wrote) { this.c = c; this.st = st; if (f != null) { rules = f.Rules.FindAll(delegate(Rule r) { return r.Set != "anon"; }); clinic = f.Clinic; } mine = new HashSet<Rec>(files.Where(delegate(Rec r) { return r.M != null; })); to = (id ?? "").Trim(); this.wrote = new HashSet<Rec>(wrote ?? new Rec[0]); Title = "Looking for the patient ID"; }
        string Top(string s) { string t; while (up.TryGetValue(s, out t) && t != s) s = t; return s; }
        void Add(Rec r, string now)
        {
            bool my = mine.Contains(r); if (!my && (to.Length == 0 || now != to) || now.Length == 0 && to.Length == 0) return; string a = Meant.Who(r.M, now), b = "\n" + r.M.PatientId + "\n" + Meant.Who(r.M, ""); if (!did.Add(a + b)) return;
            if (!up.ContainsKey(a)) { up[a] = a; named[a] = r.M.Patient; } if (!up.ContainsKey(b)) up[b] = b; a = Top(a); b = Top(b); if (a != b) up[b] = a;
        }
        protected override void Run()
        {
            if (mine.Count == 0) return; bool any = rules.Exists(delegate(Rule r) { return r.Tag == Id; }), unsure = Meant.Unsure(rules); int at = Array.IndexOf(Meta.T, Id); Meant w = new Meant(rules, clinic); Dictionary<Meta, string> by = new Dictionary<Meta, string>(); List<Rec> read = new List<Rec>(); List<string> guess = new List<string>(); int n = 0; Meta last = null; string id = "";
            foreach (Rec r in c.Files)
            {
                if ((++n & 0xFFF) == 0 && Stop) return; if (!r.Ok || r.Dup || r.M == null) continue; if (r.M != last) { last = r.M; id = last.PatientId.Trim(); } string now = id; bool look = wrote.Contains(r);
                if (r.Changed || r.Need)
                {
                    if (any && !by.TryGetValue(r.M, out now)) by[r.M] = now = w.Of(r.M)[at].Trim(); Values t = st.Typed.Get(r.Sop); Rule x = t == null ? null : t.Rules.Find(delegate(Rule y) { return y.Tag == Id; });
                    if (x != null) { now = (x.Value ?? "").Trim(); look = false; } else if (r.Changed && (unsure || (t == null ? st.ByHand(r) : t.Part))) look = true;   // what was typed on another computer is only in the copy
                }
                if (look) { read.Add(r); guess.Add(now); } else Add(r, now);
            }
            Total = read.Count; string[] got = new string[read.Count]; System.Threading.Tasks.ParallelOptions o = new System.Threading.Tasks.ParallelOptions(); o.MaxDegreeOfParallelism = 8;
            System.Threading.Tasks.Parallel.For(0, got.Length, o, delegate() { return new Head(); }, delegate(int i, System.Threading.Tasks.ParallelLoopState s, Head h) { if (Stop) { s.Stop(); return h; } try { if (h.Load(st.PathOf(read[i], c.Root)) == Kind.Ok) got[i] = h.Str(Id).Trim(); } catch (Exception) { } Interlocked.Increment(ref Done); return h; }, delegate(Head h) { });
            if (Stop) return; for (int i = 0; i < got.Length; i++) Add(read[i], got[i] ?? guess[i]);
            SortedDictionary<string, string> all = new SortedDictionary<string, string>(StringComparer.Ordinal); foreach (string a in named.Keys) { string t = Top(a); if (!all.ContainsKey(t)) all[t] = a; if (a == to) all[t] = a; } if (all.Count < 2) return;
            Merge m = new Merge(); m.After = to; foreach (string a in all.Values.OrderBy(delegate(string s) { return s; }, StringComparer.Ordinal)) { m.Before.Add(a); m.Names.Add(named[a]); } Joins.Add(m);
        }
    }
    // The test run: reads the files and changes nothing. Then it looks for rows and rules without a match and for patients that would become one
    public sealed class TestJob : Job
    {
        readonly Catalog c; readonly List<Rule> rules; readonly Dictionary<string, string> clinic; readonly string target; readonly bool over; readonly State st; readonly bool all; readonly ICollection<string> known;
        public EditJob Edit; public TagAsk Saved; public List<Merge> Joins = new List<Merge>(); public readonly List<Change> NoMatch = new List<Change>(); public long Dups, Total2, Untouched; public int NoMatchN;
        public TestJob(Catalog c, List<Rule> rules, Dictionary<string, string> clinic, string target, bool over, State st, bool all, ICollection<string> known) { this.c = c; this.rules = rules; this.clinic = clinic; this.target = target; this.over = over; this.st = st; this.all = all; this.known = known; Title = "Test run"; Now = "Finding the files"; }
        protected override void Run()
        {
            List<Rec> l = c.Where(""); Total = l.Count; bool ask = Meant.Unsure(rules); if (!ask) Joins = Meant.Joins(c, rules, clinic, known, delegate() { return Stop; }); if (Stop) return; EditJob j = new EditJob(l, rules, clinic, c.Root, target, over, true, st); j.AllRules = all; j.Saved = Saved; if (ask) j.Ask(); Inner.Run(this, j); if (Stop) return; if (ask) Joins = Meant.Joins(c, rules, clinic, known, delegate() { return Stop; }, j.NewIds()); if (Stop) return; Edit = j;
            Dups = c.Dups; Total2 = l.Count; Untouched = l.Count - j.Changed - j.Already - j.Failed - j.Back; foreach (Rule r in rules)
            {
                RuleSum s = j.Sums[r]; if (r.Set == "anon") continue; if (r.Map == null) { if (s.Files == 0) No(r, "", RuleSum.Say(r)); continue; }
                foreach (KeyValuePair<string, string> k in r.Map) if (k.Key != k.Value && !s.Used.ContainsKey(k.Key)) No(r, k.Key, k.Value);
            }
        }
        void No(Rule r, string old, string to) { NoMatchN++; if (NoMatch.Count >= 5000) return; Change x = new Change(); x.Tag = r.Tag; x.By = r; x.File = r.Map != null ? "No file has this value" : "No file is changed by this rule"; x.Old = old; x.New = to; NoMatch.Add(x); }
        // The rows of the table: sum = only this rule, null = all
        public List<Change> Find(RuleSum sum, bool none, string q) { q = (q ?? "").Trim(); return (none ? (IEnumerable<Change>)NoMatch : Edit.Sample).Where(delegate(Change x) { return (sum == null || x.Sum == sum) && (q.Length == 0 || Has(x.File, q) || Has(x.Old, q) || Has(x.New, q) || Has(x.Name, q)); }).ToList(); }
        static bool Has(string s, string q) { return s != null && s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0; }
    }

    // ---- a file with the old and the new value of everything that a run changed
    public sealed class ChangeBook
    {
        public readonly string File; readonly string root; readonly bool hide; Table t; bool bad; public string Problem = ""; public long Rows;
        // hide: without the old values, because the file would lead back to patients that were anonymised
        public bool Hidden { get { return hide; } }
        public ChangeBook(string file, string root, bool hide) { File = file; this.root = root; this.hide = hide; }
        // A file name that is not taken
        public static string NameIn(string dir) { string p = Win.Join(dir, "Changes " + DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture)); for (int i = 1; ; i++) { string f = p + (i > 1 ? " (" + i + ")" : "") + ".csv"; if (!Win.Exists(f) && !Win.Exists(f + ".tmp")) return f; } }
        internal void Add(Rec r, List<Change> l)
        {
            if (l == null || bad) return; lock (this) { if (bad) return; try { if (t == null) t = new Table(File, "csv", new string[] { "File", "Tag", "Name", "Before", "After" }); string p = EditJob.Rel(root, r.Path); List<string> o = new List<string>(l.Count); foreach (Change c in l) o.Add(t.Line(new string[] { p, c.TagText, c.Name, hide ? "(not saved)" : c.Old, c.Gone ? "(removed)" : c.New })); t.Add(o); Rows += l.Count; } catch (Exception e) { bad = true; Problem = e.Message; } }
        }
        internal void End(Job j) { lock (this) { if (t != null) try { t.Finish(); } catch (Exception e) { Problem = e.Message; } if (t != null) t.Dispose(); t = null; } if (Problem.Length > 0) j.Log.Enqueue("warn|The file with old and new values is not complete: " + File + ". " + Problem); }
    }
    // Code, ID, name and birth date of every patient. Only made when the user has asked for it
    public sealed class KeyJob : Job
    {
        readonly Catalog c; readonly Fixes f; readonly string file; public KeyJob(Catalog c, Fixes f, string file) { this.c = c; this.f = f; this.file = file; Title = "Saving the key"; }
        protected override void Run()
        {
            Meant w = new Meant(f.Rules, f.Clinic); int id = Array.IndexOf(Meta.T, 0x00100020u), name = Array.IndexOf(Meta.T, 0x00100010u); HashSet<string> did = new HashSet<string>(StringComparer.Ordinal); Total = c.Metas.Count;
            using (Table t = new Table(file, "csv", new string[] { "New ID", "New name", "Patient ID", "Patient name", "Birth date", "Owner" })) { foreach (Meta m in c.Metas) { if (Stop) return; Done++; if (m.Files == 0) continue; string[] v = w.Of(m); string[] row = { v[id], v[name], m.PatientId, m.Patient, m.Get(0x00100030), m.Get(0x00102297) }; if (did.Add(string.Join("\n", row))) t.Row(row); } t.Finish(); }
        }
    }

    // ---- take the copies away, so that the originals are sent again
    public sealed class CopyCount : Job { readonly Catalog c; public long Copies, Sent, Typed, Waits; readonly State st; public CopyCount(Catalog c, State st) { this.c = c; this.st = st; Title = "Counting copies"; } protected override void Run() { foreach (Rec r in c.Files) { if (Stop) return; if (!r.Ok || r.Dup) continue; if (r.Need && !r.Changed) Waits++; if (!r.Changed) continue; Copies++; if (r.Sent) Sent++; if (st.Typed.Has(r.Sop)) Typed++; } } }
    // First the program forgets the copies, and that is certain to be on the disk. Then the files are deleted, and only those that hold the same image as the original.
    // A stop or a crash in between leaves files that nobody uses, never an image without a file
    public sealed class UncopyJob : FileJob
    {
        // An image that waits for another reason, for example another choice for its ID, still waits
        static bool Mine(string why) { why = EditJob.Plain(why); return why == EditJob.NeedText || why == Sender.NoCopy || why == Loaded.SpoiledWhy || why == State.OldWhy; }
        readonly Catalog c; readonly State st; readonly string root, fixes; public long Left; public UncopyJob(Catalog c, State st, string fixes) { this.c = c; this.st = st; root = c.Root; this.fixes = fixes; Title = "Removing the copies"; }
        protected override void Run()
        {
            if (st.Problem.Length > 0) throw new DmException(st.Problem); List<Rec> l = c.Files.FindAll(delegate(Rec r) { return r.Ok && !r.Dup && (r.Changed || r.Need || st.Typed.Has(r.Sop)); }); Total = l.Count; string[] at = new string[l.Count]; Now = "Finding the copies"; int next = -1;
            All(Math.Min(32, Speed.Max), delegate(int i) { while (Hold()) { int k = Interlocked.Increment(ref next); if (k >= l.Count) return; if (l[k].Changed) try { string p = st.PathOf(l[k], root); if (!p.Equals(l[k].Path, StringComparison.OrdinalIgnoreCase)) at[k] = p; } catch (DmException) { } } }); if (Stop) return;
            if (Win.Exists(fixes)) { int e = Win.Delete(fixes); if (e != 0 && e != 2 && e != 3) throw new DmException("The saved corrections could not be forgotten. " + Win.Text(e)); }
            foreach (Rec r in l) { if (st.Typed.Text(r.Sop).Length > 0) st.Typed.Set(r.Sop, "w|"); string why = st.Reason(r); st.Unedited(r); if (Mine(why)) st.NeedDone(r); else if (!string.IsNullOrEmpty(why)) st.Need(r, EditJob.Plain(why)); } foreach (Rec r in c.Files) if (r.Dup && r.Changed) r.Set(4, false);
            if (!st.Safe()) throw new DmException("The copies are kept, because the list of corrections cannot be saved. " + st.Problem);
            next = -1; All(Math.Min(32, Speed.Max), delegate(int i)
            {
                using (Tray w = new Tray()) while (Hold())
                {
                    int k = Interlocked.Increment(ref next); if (k >= l.Count) return; string p = at[k]; if (p != null) { if (i == 0) Now = Win.Parent(p); try { Info a, b; if (Fs.Stat(p, out a) != 0 || Fs.Stat(l[k].Path, out b) != 0 || a.Same(b) || w.H.Load(p) != Kind.Ok || !Scanner.SopOf(w.H).Equals(l[k].Sop)) { Interlocked.Increment(ref Left); Log.Enqueue("warn|" + p + ": was not deleted, because it is not certain that it is the copy"); } else { int e = Win.Delete(p); if (e != 0) { Interlocked.Increment(ref Left); Fail(p, Win.Text(e)); } } } catch (DmException e) { Interlocked.Increment(ref Left); Fail(p, e.Message); } }
                    Interlocked.Increment(ref Done);
                }
            });
        }
    }

    // ---- replace from a list
    public sealed class ListRow : Row
    {
        string old = "", to = "", status = "", level = ""; internal bool Half;   // Half: there was no second column
        public string Old { get { return old; } set { value = (value ?? "").Trim(); if (value == old) return; old = value; C("Old"); } } public string New { get { return to; } set { value = (value ?? "").Trim(); Half = false; if (value == to) return; to = value; C("New"); } }
        public string Status { get { return status; } } public string Level { get { return level; } } public long Files { get; internal set; }   // level: ok, warn, bad or none
        internal void Put(string o, string n) { old = (o ?? "").Trim(); Half = n == null; to = (n ?? "").Trim(); } internal void Say(string s, string l, long f) { Files = f; if (status == s && level == l) return; status = s; level = l; P("Status"); P("Level"); }
    }
    // The rows for one tag
    public sealed class ListSet
    {
        public readonly uint Tag; public readonly RowList<ListRow> Rows = new RowList<ListRow>(); public Action Changed; public int Ready, Missing, Bad, Warn; public bool Checked, Unknown; public string Name { get { string n = Tags.Name(Tag); return n.Length > 0 ? n : Tags.Show(Tag); } }
        public ListSet(uint tag) { Tag = tag; }
        void Tell() { Checked = false; if (Changed != null) Changed(); }
        ListRow Make(string o, string n) { ListRow r = new ListRow(); r.Put(o, n); r.Changed = Tell; return r; }
        public ListRow Add(string o, string n) { ListRow r = Make(o, n); Rows.Add(r); Tell(); return r; }
        public void Remove(ListRow r) { Rows.Remove(r); Tell(); } public void Clear() { Rows.Fill(new ListRow[0]); Tell(); }
        static readonly HashSet<string> heads = new HashSet<string>("old,new,current,before,after,from,to,value,current value,new value,old value,old id,new id,patient id,id,name,old name,new name,gammalt,nytt,gammal,ny,byt till,byt fr\u00e5n,fr\u00e5n,till,f\u00f6re,efter,nuvarande".Split(','), StringComparer.OrdinalIgnoreCase);
        // Adds rows. Gives the number of them. A first row with headings is left out
        public int Add(List<string[]> cells)
        {
            List<ListRow> l = new List<ListRow>(Rows.Where(delegate(ListRow r) { return r.Old.Length + r.New.Length > 0; })); int n = 0; bool first = true; foreach (string[] c in cells) { string a = c.Length > 0 ? c[0].Trim() : "", b = c.Length > 1 ? c[1].Trim() : null; if (a.Length == 0 && string.IsNullOrEmpty(b)) continue; if (first) { first = false; if (b != null && heads.Contains(a) && heads.Contains(b)) continue; } l.Add(Make(a, b)); n++; }
            Rows.Fill(l); Tell(); return n;
        }
        // The list as a rule. Rows with a problem stop it
        public Rule ToRule() { Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal); foreach (ListRow r in Rows) if (r.Old.Length > 0) { string x; if (r.Half || (d.TryGetValue(r.Old, out x) && x != r.New)) throw new DmException("Two rows give " + r.Old + " different new values, or a row has no new value."); d[r.Old] = r.New; } return d.Count == 0 ? null : Rule.MakeMap(Tag, d); }
        public string[] Lines() { return Rows.Where(delegate(ListRow r) { return r.Old.Length > 0 && !r.Half; }).Select(delegate(ListRow r) { return r.Old + "\t" + r.New; }).ToArray(); }

        // ---- reading
        // Text from Excel (tabs), or with ; or , between the columns. Cells may have quotation marks
        public static List<string[]> Parse(string s)
        {
            s = (s ?? "").TrimStart('\uFEFF'); char sep = ','; bool q = false; int tabs = 0, semi = 0; foreach (char c in s) { if (c == '"') q = !q; else if (!q && c == '\t') tabs++; else if (!q && c == ';') semi++; } if (tabs > 0) sep = '\t'; else if (semi > 0) sep = ';'; List<string[]> l = new List<string[]>(); List<string> row = new List<string>(); StringBuilder b = new StringBuilder(); q = false;
            for (int i = 0; i <= s.Length; i++)
            {
                char c = i < s.Length ? s[i] : '\n'; if (q && i < s.Length) { if (c == '"') { if (i + 1 < s.Length && s[i + 1] == '"') { b.Append('"'); i++; } else q = false; } else b.Append(c); continue; }
                if (c == '"' && b.ToString().Trim().Length == 0) { b.Length = 0; q = true; } else if (c == sep || c == '\n') { row.Add(b.ToString().Trim('\r', ' ')); b.Length = 0; if (c == '\n') { if (row.Any(delegate(string x) { return x.Length > 0; })) l.Add(row.ToArray()); row.Clear(); } } else b.Append(c);
            }
            return l;
        }
        static string Text(byte[] b)
        {
            if (b.Length > 1 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b); if (b.Length > 1 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b); try { return new UTF8Encoding(false, true).GetString(b); } catch (ArgumentException) { return Tags.Latin.GetString(b); }
        }
        public static List<string[]> Read(string file)
        {
            if (new FileInfo(file).Length > 200 << 20) throw new DmException("The list is too large"); byte[] b; using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { b = new byte[f.Length]; int at = 0, n; while (at < b.Length && (n = f.Read(b, at, b.Length - at)) > 0) at += n; }
            if (b.Length > 3 && b[0] == 0xD0 && b[1] == 0xCF) throw new DmException("This is an old Excel file (xls). Save it as xlsx or CSV, or copy the cells and paste them here"); return b.Length > 3 && b[0] == 'P' && b[1] == 'K' ? Sheet(b) : Parse(Text(b));
        }
        static string Part(ZipArchive z, string name) { ZipArchiveEntry e = z.GetEntry(name); if (e == null) return ""; if (e.Length > 500 << 20) throw new DmException("The list is too large"); using (StreamReader r = new StreamReader(e.Open(), Encoding.UTF8)) return r.ReadToEnd(); }
        static string Plain(string x) { StringBuilder s = new StringBuilder(); foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(System.Text.RegularExpressions.Regex.Replace(x, @"<rPh\b.*?</rPh>", "", System.Text.RegularExpressions.RegexOptions.Singleline), @"<t(?:\s[^>]*)?>(.*?)</t>", System.Text.RegularExpressions.RegexOptions.Singleline)) s.Append(WebUtility.HtmlDecode(m.Groups[1].Value)); return s.ToString(); }
        // The first sheet of an Excel file. The first two columns that have anything in them
        static List<string[]> Sheet(byte[] b)
        {
            using (ZipArchive z = new ZipArchive(new MemoryStream(b), ZipArchiveMode.Read))
            {
                List<string> shared = new List<string>(); foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(Part(z, "xl/sharedStrings.xml"), @"<si>(.*?)</si>|<si/>", System.Text.RegularExpressions.RegexOptions.Singleline)) shared.Add(Plain(m.Groups[1].Value)); string s = Part(z, "xl/worksheets/sheet1.xml"); if (s.Length == 0) { ZipArchiveEntry e = z.Entries.FirstOrDefault(delegate(ZipArchiveEntry x) { return x.FullName.StartsWith("xl/worksheets/", StringComparison.OrdinalIgnoreCase) && x.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase); }); if (e == null) throw new DmException("The file has no sheet that can be read"); s = Part(z, e.FullName); }
                List<SortedDictionary<int, string>> rows = new List<SortedDictionary<int, string>>(); SortedSet<int> used = new SortedSet<int>();
                foreach (System.Text.RegularExpressions.Match r in System.Text.RegularExpressions.Regex.Matches(s, @"<row\b[^>]*?(?:/>|>(.*?)</row>)", System.Text.RegularExpressions.RegexOptions.Singleline))
                {
                    SortedDictionary<int, string> row = new SortedDictionary<int, string>(); int next = 0; foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(r.Groups[1].Value, @"<c\b([^>]*?)(?:/>|>(.*?)</c>)", System.Text.RegularExpressions.RegexOptions.Singleline))
                    {
                        System.Text.RegularExpressions.Match p = System.Text.RegularExpressions.Regex.Match(m.Groups[1].Value, "\\br=\"([A-Z]+)"), t = System.Text.RegularExpressions.Regex.Match(m.Groups[1].Value, "\\bt=\"(\\w+)\""), v = System.Text.RegularExpressions.Regex.Match(m.Groups[2].Value, @"<v>(.*?)</v>", System.Text.RegularExpressions.RegexOptions.Singleline); int col = next; if (p.Success) { col = 0; foreach (char c in p.Groups[1].Value) col = col * 26 + c - 64; col--; } next = col + 1; string x = v.Success ? WebUtility.HtmlDecode(v.Groups[1].Value) : Plain(m.Groups[2].Value); int i; decimal d;
                        if (t.Groups[1].Value == "s") x = int.TryParse(x, out i) && i >= 0 && i < shared.Count ? shared[i] : ""; else if (t.Groups[1].Value.Length == 0 && x.IndexOf('E') >= 0 && decimal.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) x = d.ToString("0.############", CultureInfo.InvariantCulture); if (x.Length > 0) { row[col] = x; used.Add(col); }
                    }
                    rows.Add(row);
                }
                int[] two = used.Take(2).ToArray(); List<string[]> o = new List<string[]>(); foreach (SortedDictionary<int, string> r in rows) { string[] l = new string[two.Length]; for (int i = 0; i < l.Length; i++) { string x; l[i] = r.TryGetValue(two[i], out x) ? x : ""; } if (l.Any(delegate(string x) { return x.Length > 0; })) o.Add(l); } return o;
            }
        }
    }
    // Reads a list in the background
    public sealed class ReadList : Job { readonly string file; public List<string[]> Cells; public ReadList(string file) { this.file = file; Title = "Reading the list"; } protected override void Run() { Cells = ListSet.Read(file); } }
    // Says what every row of the lists will do. Use shows it
    public sealed class ListCheck : Job
    {
        sealed class Look { public ListSet Set; public ListRow[] Rows; public string[] Old, New, Text, Level; public bool[] Half; public long[] Files; public int Ready, Missing, Bad, Warn; public bool Unknown; } readonly List<Look> all = new List<Look>(); readonly Catalog c; readonly Fixes f;
        public ListCheck(Catalog c, Fixes f, IEnumerable<ListSet> sets) { this.c = c; this.f = f; Title = "Checking the list"; foreach (ListSet s in sets) { Look l = new Look(); l.Set = s; l.Rows = s.Rows.ToArray(); int n = l.Rows.Length; l.Old = new string[n]; l.New = new string[n]; l.Text = new string[n]; l.Level = new string[n]; l.Files = new long[n]; l.Half = new bool[n]; for (int i = 0; i < n; i++) { l.Old[i] = l.Rows[i].Old; l.New[i] = l.Rows[i].New; l.Half[i] = l.Rows[i].Half; } all.Add(l); } }
        // How many files have each value of a tag, in the files and after the corrections that are saved. The last ones are remembered
        sealed class Values2 { public Catalog C; public Fixes F; public uint Tag; public Dictionary<string, long> By; public Dictionary<string, string> Loose; public HashSet<string> Own = new HashSet<string>(StringComparer.Ordinal); } static Values2 last; static readonly object gate = new object();
        Values2 Count(uint tag)
        {
            lock (gate) if (last != null && last.C == c && last.F == f && last.Tag == tag) return last; int at = Array.IndexOf(Meta.T, tag); Values2 v = new Values2(); v.C = c; v.F = f; v.Tag = tag; v.By = new Dictionary<string, long>(StringComparer.Ordinal); v.Loose = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); Meant w = f != null && f.Any ? new Meant(f.Rules.FindAll(delegate(Rule r) { return r.Set != "anon"; }), f.Clinic) : null;
            foreach (Meta m in c.Metas) { if (Stop) return v; if (m.Files == 0) continue; string a = m.Get(tag) ?? ""; long n; v.By.TryGetValue(a, out n); v.By[a] = n + m.Files; v.Loose[a] = a; v.Own.Add(a); if (w == null) continue; string b = w.Of(m)[at]; if (b == a) continue; v.By.TryGetValue(b, out n); v.By[b] = n + m.Files; v.Loose[b] = b; }
            lock (gate) last = v; return v;
        }
        static string Cut(string s) { return s.Length > 30 ? s.Substring(0, 30) + "..." : s; }
        protected override void Run()
        {
            foreach (Look l in all)
            {
                uint tag = l.Set.Tag; bool id = tag == 0x00100020; Values2 v = c != null && Array.IndexOf(Meta.T, tag) >= 0 ? Count(tag) : null; if (Stop) return; l.Unknown = v == null; Dictionary<string, int> first = new Dictionary<string, int>(StringComparer.Ordinal), to = new Dictionary<string, int>(StringComparer.Ordinal); HashSet<string> split = new HashSet<string>(StringComparer.Ordinal); string vr = Tags.Vr(tag);
                for (int i = 0; i < l.Old.Length; i++) { if (l.Old[i].Length == 0) continue; int k; if (!first.TryGetValue(l.Old[i], out k)) { first[l.Old[i]] = i; if (l.New[i].Length > 0 && l.New[i] != l.Old[i]) { if (to.TryGetValue(l.New[i], out k)) to[l.New[i]] = ~Math.Max(k, ~k); else to[l.New[i]] = i; } } else if (l.New[k] != l.New[i]) split.Add(l.Old[i]); }
                for (int i = 0; i < l.Old.Length; i++)
                {
                    if (Stop) return; string o = l.Old[i], n = l.New[i], bad = ""; long files = 0; bool found = v == null || v.By.TryGetValue(o, out files); l.Files[i] = files; string t, lv = "ok", some = v == null ? "" : ", " + files.ToString("N0", CultureInfo.InvariantCulture) + (files == 1 ? " file" : " files"), like; int k;
                    if (o.Length == 0 && n.Length == 0) { l.Text[i] = "Write the value now and the new one"; l.Level[i] = "none"; continue; }
                    if (o.Length == 0) bad = "The value now is missing"; else if (l.Half[i]) bad = "There is no new value"; else if (split.Contains(o)) bad = "The same value twice, with different new ones"; else bad = Tags.Check(tag, vr, n);
                    if (bad.Length > 0) { l.Text[i] = bad; l.Level[i] = "bad"; l.Bad++; continue; }
                    if (first[o] != i) { t = "Twice in the list, used once"; lv = "none"; } else if (o == n) { t = "The same value, nothing changes"; lv = "none"; }
                    else if (!found) { t = v.Loose.TryGetValue(o, out like) ? "Not found. The files have " + Cut(like) : "Not found in the files"; lv = "none"; l.Missing++; }
                    else
                    {
                        t = "Ready" + some; l.Ready++; if (n.Length == 0) { t = "Ready, the tag gets empty" + some; }
                        else if (to.TryGetValue(n, out k) && k < 0) { t = id ? "Another row has the same new ID: they become one patient" : "Ready, another row has the same new value" + some; if (id) lv = "warn"; }
                        else if (id && v != null && v.Own.Contains(n) && !Moves(first, l, n)) { t = "Another patient already has " + Cut(n) + ": they become one"; lv = "warn"; }
                        if (lv == "warn") l.Warn++;
                    }
                    l.Text[i] = t; l.Level[i] = lv;
                }
            }
        }
        // Does the patient that has this ID now get another one by the same list?
        static bool Moves(Dictionary<string, int> first, Look l, string id) { int k; return first.TryGetValue(id, out k) && l.New[k] != id && !l.Half[k]; }
        public void Use() { foreach (Look l in all) { for (int i = 0; i < l.Rows.Length; i++) l.Rows[i].Say(l.Text[i], l.Level[i], l.Files[i]); l.Set.Ready = l.Ready; l.Set.Missing = l.Missing; l.Set.Bad = l.Bad; l.Set.Warn = l.Warn; l.Set.Unknown = l.Unknown; l.Set.Checked = true; } }
    }

    // ---- the names of the clinics: before, after and files
    public sealed class NameText : ListText { readonly Dictionary<string, string> to; readonly Dictionary<string, long> n; public NameText(Dictionary<string, string> to, Dictionary<string, long> n) { this.to = to; this.n = n; } public override string Kind(Rec r) { return to[r.Why]; } public override string Detail(Rec r) { return to[r.Why]; } public override long Count(Rec r) { long x; return n.TryGetValue(r.Why, out x) ? x : 0; } }
    // Rec.Why is the name as Meta.Place has it, Rec.Name what the list shows. They differ when a name has been split
    public sealed class NameList : Job
    {
        readonly Dictionary<string, string> to; readonly Catalog c; readonly HashSet<string> off; public PickList List; public NameList(Catalog c, Dictionary<string, string> to, IEnumerable<string> off) { this.to = new Dictionary<string, string>(to, StringComparer.Ordinal); this.c = c; this.off = new HashSet<string>(off, StringComparer.Ordinal); Title = "Clinic names"; }
        static Dictionary<string, long> Files(Catalog c) { Dictionary<string, long> d = new Dictionary<string, long>(StringComparer.Ordinal); foreach (Meta m in c.Metas) { long x; string p = Meant.Place(m); d.TryGetValue(p, out x); d[p] = x + m.Files; } return d; }
        // Only the ticked names, and how many files they have. all is what Board.Changes gives
        public static Dictionary<string, string> Keep(Dictionary<string, string> all, long files, ICollection<string> off, Catalog c, out long left) { left = files; bool any = false; foreach (string s in off) if (all.ContainsKey(s)) { any = true; break; } if (!any) return all; Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal); foreach (KeyValuePair<string, string> k in all) if (!off.Contains(k.Key)) d[k.Key] = k.Value; left = 0; if (c != null) foreach (Meta m in c.Metas) if (d.ContainsKey(Meant.Place(m))) left += m.Files; return d; }
        // The names without a tick, together with those from before that are not in this list
        public static string[] Unticked(PickList l, IEnumerable<string> before) { HashSet<string> here = new HashSet<string>(StringComparer.Ordinal), off = new HashSet<string>(StringComparer.Ordinal); for (int i = 0; i < l.Files.Count; i++) { here.Add(l.Files[i].Why); if (!l.TickedAt(i)) off.Add(l.Files[i].Why); } foreach (string s in before) if (!here.Contains(s)) off.Add(s); return off.ToArray(); }
        protected override void Run() { Dictionary<string, long> n = Files(c); List<Rec> l = new List<Rec>(to.Count); foreach (string s in to.Keys.OrderBy(delegate(string x) { return to[x]; }, StringComparer.OrdinalIgnoreCase).ThenBy(delegate(string x) { return x; }, StringComparer.OrdinalIgnoreCase)) { Rec r = new Rec(); r.Name = Splits.Text(s); r.Why = s; l.Add(r); } PickList p = new PickList(l, "", new NameText(to, n)); p.Tick(delegate(Rec r) { return !off.Contains(r.Why); }, true); List = p; }
    }
}
