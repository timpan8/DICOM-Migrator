namespace Dm
{
    // Moves images from one PACS to another without handling files. The old PACS is only asked, never changed.
    // A study is done only when the new place has answered that every image is there. What has happened is written down, so a stop at any moment costs at most that something is sent again.

    // Which studies are wanted. Empty = no limit
    public sealed class RelayPick
    {
        public string From = "", To = "", Text = ""; public string[] Modality = new string[0], Clinic = new string[0], Station = new string[0], Ids = new string[0]; public string What = "missing";   // dates as yyyyMMdd. Ids: patient IDs or accession numbers. What: missing, failed or all
        public bool Any { get { return From.Length + To.Length + Text.Length + Modality.Length + Clinic.Length + Station.Length + Ids.Length > 0; } }
        // A pasted list or the text of a file: one on each line, or with commas, semicolons or tabs between them
        public static string[] Read(string text) { return (text ?? "").Split(new char[] { '\r', '\n', ',', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(delegate(string s) { return s.Trim().Trim('"').Trim(); }).Where(delegate(string s) { return s.Length > 0; }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); }
    }

    // From where, to where and how
    public sealed class RelayPlan
    {
        public Source From = new Source(); public string FromName = "", To = "pacs", ToName = "", Way = "through", Hosts = "", ToAe = "", Calling = "MIGRATOR", Thumb = "", Folder = "", Levels = "Clinic;Patient ID;Study date", FileName = "sop"; public bool Tls, Names, Rules, ByClinic, Oldest; public int Timeout = 60, ToConnections; public RelayPick Pick = new RelayPick();
        // To: pacs or folder. Way: through this computer or straight between the servers. Hosts: address:port of the new PACS, with ; between. Names: the clinic names of the program are written into the images. Rules: the changes under Change tags are made. ByClinic: every clinic has its own AE title
        public bool Files { get { return To == "folder"; } } public bool Straight { get { return !Files && Way == "straight"; } } public bool Changes { get { return !Files && !Straight && (Names || Rules || ByClinic); } } public bool PerClinic { get { return ByClinic && !Files && !Straight; } }
        static string E(string s) { return Uri.EscapeDataString(s ?? ""); } static string J(string[] a) { return string.Join("\n", a); }
        public void Save(string file)
        {
            StringBuilder b = new StringBuilder(); CultureInfo c = CultureInfo.InvariantCulture; string[] v = { "from", FromName, "host", From.Host, "port", From.Port.ToString(c), "called", From.Called, "calling", From.Calling, "listen", From.Listen.ToString(c), "get", From.Get ? "1" : "0", "also", From.Also, "tls", From.Tls ? "1" : "0", "thumb", From.Thumb, "wait", From.Timeout.ToString(c), "conn", From.Connections.ToString(c),
                "to", To, "toname", ToName, "way", Way, "hosts", Hosts, "toae", ToAe, "me", Calling, "tothumb", Thumb, "totls", Tls ? "1" : "0", "towait", Timeout.ToString(c), "toconn", ToConnections.ToString(c), "folder", Folder, "levels", Levels, "fname", FileName, "names", Names ? "1" : "0", "rules", Rules ? "1" : "0", "clinics", ByClinic ? "1" : "0", "oldest", Oldest ? "1" : "0",
                "pfrom", Pick.From, "pto", Pick.To, "ptext", Pick.Text, "pmod", J(Pick.Modality), "pclinic", J(Pick.Clinic), "pstation", J(Pick.Station), "pids", J(Pick.Ids), "pwhat", Pick.What };
            for (int i = 0; i < v.Length; i += 2) b.Append(v[i] + "\t" + E2(v[i + 1]) + "\r\n"); Saver.Write(file, b.ToString());
        }
        static string E2(string s) { if ((s ?? "").Length < 30000) return E(s); StringBuilder b = new StringBuilder(); for (int i = 0; i < s.Length; i += 30000) { int n = Math.Min(30000, s.Length - i); if (i + n < s.Length && char.IsHighSurrogate(s[i + n - 1])) { b.Append(E(s.Substring(i, n - 1))); i--; } else b.Append(E(s.Substring(i, n))); } return b.ToString(); }
        public static RelayPlan Load(string file)
        {
            RelayPlan p = new RelayPlan(); Dictionary<string, string> d = new Dictionary<string, string>(); foreach (string l in File.ReadAllLines(file)) { int t = l.IndexOf('\t'); if (t > 0) d[l.Substring(0, t)] = Uri.UnescapeDataString(l.Substring(t + 1)); }
            Func<string, string, string> S = delegate(string k, string n) { string v; return d.TryGetValue(k, out v) ? v : n; }; Func<string, int, int> I = delegate(string k, int n) { int v; return int.TryParse(S(k, ""), out v) ? v : n; }; Func<string, bool> Y = delegate(string k) { return S(k, "0") == "1"; }; Func<string, string[]> A = delegate(string k) { return S(k, "").Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries); };
            Source f = p.From; p.FromName = S("from", ""); f.Host = S("host", ""); f.Port = I("port", 104); f.Called = S("called", ""); f.Calling = S("calling", ""); f.Listen = I("listen", 11112); f.Get = Y("get"); f.Also = S("also", ""); f.Tls = Y("tls"); f.Thumb = S("thumb", ""); f.Timeout = I("wait", 60); f.Connections = I("conn", 0);
            p.To = S("to", "pacs"); p.ToName = S("toname", ""); p.Way = S("way", "through"); p.Hosts = S("hosts", ""); p.ToAe = S("toae", ""); p.Calling = S("me", p.Calling); p.Thumb = S("tothumb", ""); p.Tls = Y("totls"); p.Timeout = I("towait", 60); p.ToConnections = I("toconn", 0); p.Folder = S("folder", ""); p.Levels = S("levels", p.Levels); p.FileName = S("fname", p.FileName); p.Names = Y("names"); p.Rules = Y("rules"); p.ByClinic = Y("clinics"); p.Oldest = Y("oldest");
            RelayPick q = p.Pick; q.From = S("pfrom", ""); q.To = S("pto", ""); q.Text = S("ptext", ""); q.Modality = A("pmod"); q.Clinic = A("pclinic"); q.Station = A("pstation"); q.Ids = A("pids"); q.What = S("pwhat", "missing"); return p;
        }
        // The same two places always have the same list, whatever else is chosen
        public string Key { get { Key k = Dm.Key.New(); k.Add((From.Called + "|" + From.Host + ":" + From.Port + "|" + (Files ? "folder|" + Folder.TrimEnd('\\') : "pacs|" + ToAe + "|" + Hosts)).ToLowerInvariant()); return k.ToString().Substring(0, 16); } }
        internal List<KeyValuePair<string, int>> Ends { get { List<KeyValuePair<string, int>> l = new List<KeyValuePair<string, int>>(); foreach (string s in Hosts.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries)) { int i = s.LastIndexOf(':'), n; if (i > 0 && int.TryParse(s.Substring(i + 1), out n) && n > 0 && n < 65536) l.Add(new KeyValuePair<string, int>(s.Substring(0, i).Trim(), n)); } return l; } }
        internal Source Target(string ae, int nr) { List<KeyValuePair<string, int>> l = Ends; Source s = new Source(); if (l.Count == 0) throw new DmException("Choose the new PACS"); s.Host = l[nr % l.Count].Key; s.Port = l[nr % l.Count].Value; s.Called = ae; s.Calling = Calling; s.Thumb = Thumb; s.Tls = Tls; s.Timeout = Timeout; s.Get = true; return s; }
        // "" or what is missing
        public string Wrong()
        {
            Source f = From; if (f.Host.Trim().Length == 0 || f.Port < 1 || f.Port > 65535) return "Fill in the address and the port of the old PACS."; if (f.Called.Length == 0) return "Fill in the AE title of the old PACS."; if (f.Calling.Length == 0) return "Fill in the AE title of this computer."; if (f.Called.Length > 16 || f.Calling.Length > 16 || ToAe.Length > 16 || Calling.Length > 16) return "An AE title has at most 16 characters.";
            if (Files) return Folder.Trim().Length < 3 ? "Choose the folder that the images are saved in." : ""; if (Ends.Count == 0) return "Choose the new PACS."; if (ToAe.Length == 0) return "Fill in the AE title of the new PACS."; foreach (KeyValuePair<string, int> e in Ends) if (e.Value == f.Port && string.Equals(e.Key, f.Host.Trim(), StringComparison.OrdinalIgnoreCase) && ToAe == f.Called) return "The old and the new PACS are the same."; return "";
        }
    }

    // Which clinic an image belongs to. A name can stand for several clinics, and is then split by something in the image. What is not known is never guessed
    // What was running when the program ended. Left: the chosen studies that are not done. Print: what was changed on the way, and how the files are named
    public sealed class RelayRun { public int Trial, All; public bool Join; public string Print = ""; public int[] Left; }
    public sealed class RelayPlaces
    {
        internal void Print(ref Key k) { foreach (Dictionary<string, string> d in new Dictionary<string, string>[] { By, Clinic, Ae }) { foreach (string s in d.Keys.OrderBy(delegate(string x) { return x; }, StringComparer.Ordinal)) k.Add(s + ">" + d[s]); k.Add("|"); } }
        const char Sep = '\u001f'; public readonly Dictionary<string, string> By = new Dictionary<string, string>(StringComparer.Ordinal), Clinic = new Dictionary<string, string>(StringComparer.Ordinal), Ae = new Dictionary<string, string>(StringComparer.Ordinal);   // By: written name -> station, serial, address, vet or folder. Clinic: written name, or a part of it -> the name of the clinic. Ae: clinic -> AE title
        public static bool IsPart(string s) { return s.IndexOf(Sep) >= 0; } static string Tidy(string s) { return (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim().Replace(Sep, ' '); }
        const string Far = "far"; static uint TagOf(string kind) { return kind == "station" ? 0x00081010u : (kind == "serial" ? 0x00181000u : (kind == "address" ? 0x00080081u : (kind == "vet" ? 0x00080090u : 0u))); }
        // Names that are split in another DICOM folder on this computer. There the name alone does not tell the clinic, so it does not here either. homes: the folder with a folder for each of them
        public void Learn(string homes) { foreach (string s in Splits.Everywhere(homes)) if (!By.ContainsKey(s)) By[s] = Far; }
        // "" and the clinic, or why it is not known. value: a tag of the image, null = the tag is not known here
        internal string Find(string name, Func<uint, string> value, out string clinic)
        {
            string kind; clinic = ""; name = (name ?? "").Trim().Replace(Sep, ' '); if (!By.TryGetValue(name, out kind)) { if (!Clinic.TryGetValue(name, out clinic) || clinic.Length == 0) clinic = name; return ""; }
            string shown = name.Length == 0 ? "The empty clinic name" : "The clinic name " + name; if (kind == Far) return shown + " is split under Clinics in another DICOM folder, so the name alone does not tell the clinic. Open that folder in the program and try again"; uint t = TagOf(kind); if (t == 0) return shown + " is split by folder, and an image from a PACS has no folder. Split the name in another way under Clinics";
            string v = value(t); if (v == null) return shown + " is split by " + Said(kind) + ", which the PACS does not tell"; v = Tidy(v); if (Clinic.TryGetValue(name + Sep + kind + ":" + v, out clinic) && clinic.Length > 0) return ""; clinic = ""; return shown + " stands for several clinics, and none is chosen for " + (v.Length == 0 ? "images without " + Said(kind) : Said(kind) + " " + v);
        }
        static string Said(string kind) { return kind == "station" ? "station name" : (kind == "serial" ? "serial number" : kind); }
    }

    public enum RelayState : byte { New = 0, Part = 1, There = 2, Done = 3, Failed = 4, Held = 5, Gone = 6, Hole = 7 }
    // Part: some images are there. There: every image was in the new place already, and the image IDs on both sides have been compared. As many images are not enough for that. Held: only images that must not be sent are left. Gone: the old PACS does not have it any more
    public sealed class RelayTrouble { public string Study, Sop, Why; public bool Held; }

    // The list of studies and what has happened to each of them. Made for millions: texts are packed and a study costs about 150 bytes
    public sealed class Relay : IDisposable
    {
        public readonly string Home; public RelayPlan Plan; readonly Ledger list, status, claim; readonly object gate = new object();
        readonly List<byte[]> blocks = new List<byte[]>(); int used; long[] at = new long[64]; int[] images = new int[64], there = new int[64], mod = new int[64], clinic = new int[64], station = new int[64], text = new int[64], why = new int[64]; byte[] state = new byte[64], seen = new byte[64]; int[] slots = new int[128]; int count; internal bool[] Off = new bool[64];
        public readonly List<string> Values = new List<string>(); readonly Dictionary<string, int> value = new Dictionary<string, int>(StringComparer.Ordinal); readonly Dictionary<int, List<RelayTrouble>> bad = new Dictionary<int, List<RelayTrouble>>(); int badN; const int BadMost = 300000;
        public int Count { get { return count; } } public bool Listed, Compared, Limited; public DateTime ListedAt; public int Round; internal readonly HashSet<string> Parts = new HashSet<string>(StringComparer.Ordinal), ToParts = new HashSet<string>(StringComparer.Ordinal); int[] now = new int[64]; public readonly List<string> Cut = new List<string>(); public int Version;
        public string Problem { get { return list.Problem.Length > 0 ? list.Problem : status.Problem; } } public bool Damaged { get; private set; }

        public static bool Exists(string home) { return File.Exists(Win.Join(home, "plan.txt")); }
        // plan: null = the one that is saved
        public Relay(string home, RelayPlan plan)
        {
            Home = home; Directory.CreateDirectory(home); string f = Win.Join(home, "plan.txt"); if (plan == null) Plan = RelayPlan.Load(f); else { Plan = plan; plan.Save(f); }
            try { list = new Ledger(Win.Join(home, "list.dat")); status = new Ledger(Win.Join(home, "status.dat")); claim = new Ledger(Win.Join(home, "images.dat")); } catch (IOException) { Close(); throw new DmException("Another window of the program works with this list"); } Name(""); list.Read(ReadList); if (list.Damaged) { Listed = false; Parts.Clear(); Damaged = true; } status.Read(ReadStatus); if (status.Damaged) Damaged = true; if (Damaged) Compared = false; Ticks(false);
        }
        public void SavePlan() { Plan.Save(Win.Join(Home, "plan.txt")); }

        // ---- the texts
        int Name(string s) { int i; if (value.TryGetValue(s, out i)) return i; i = Values.Count; Values.Add(s); value[s] = i; return i; }
        static uint Hash(byte[] b, int p) { int e = Pack.Next(b, p); uint h = 2166136261; for (; p < e; p++) h = (h ^ b[p]) * 16777619; return h ^ h >> 15; }
        int Find(byte[] b, int p) { uint h = Hash(b, p); int n = slots.Length; for (int i = (int)(h % (uint)n); ; ) { int k = slots[i]; if (k == 0) return ~i; k--; if (Pack.Compare(blocks[(int)(at[k] >> 32)], (int)at[k], b, p) == 0) return k; if (++i == n) i = 0; } }
        public int Of(string uid) { byte[] b = new byte[Pack.Size(uid)]; Pack.Put(b, 0, uid); lock (gate) { int i = Find(b, 0); return i < 0 ? -1 : i; } }
        void Room(int n)
        {
            if (n > at.Length) { int k = Math.Max(n, at.Length + (at.Length >> 1)); Array.Resize(ref at, k); Array.Resize(ref images, k); Array.Resize(ref there, k); Array.Resize(ref mod, k); Array.Resize(ref clinic, k); Array.Resize(ref station, k); Array.Resize(ref text, k); Array.Resize(ref why, k); Array.Resize(ref state, k); Array.Resize(ref seen, k); Array.Resize(ref now, k); Array.Resize(ref Off, k); }
            if (n * 3L > slots.Length * 2L) { slots = new int[Math.Max(n * 2, slots.Length * 2)]; for (int i = 0; i < count; i++) if (state[i] != 7) { int s = Find(blocks[(int)(at[i] >> 32)], (int)at[i]); if (s < 0) slots[~s] = i + 1; } }
        }
        string[] Own(int i) { byte[] b = blocks[(int)(at[i] >> 32)]; int p = (int)at[i]; string[] o = new string[6]; for (int k = 0; k < 6; k++) { o[k] = Pack.Get(b, p); p = Pack.Next(b, p); } return o; }
        string One(int i, int k) { byte[] b = blocks[(int)(at[i] >> 32)]; int p = (int)at[i]; while (k-- > 0) p = Pack.Next(b, p); return Pack.Get(b, p); }
        void Put(int i, string[] v) { int n = 0; foreach (string s in v) n += Pack.Size(s); if (blocks.Count == 0 || used + n > blocks[blocks.Count - 1].Length) { blocks.Add(new byte[Math.Max(n, 1 << 20)]); used = 0; } byte[] b = blocks[blocks.Count - 1]; at[i] = (long)(blocks.Count - 1) << 32 | (uint)used; foreach (string s in v) used = Pack.Put(b, used, s); }
        // Everything about one study, for the window and for the transfer
        public PacsStudy Study(int i) { lock (gate) { string[] v = Own(i); PacsStudy s = new PacsStudy(); s.Uid = v[0]; s.Date = v[1]; s.Time = v[2]; s.PatientId = v[3]; s.Patient = v[4]; s.Accession = v[5]; s.Modality = Values[mod[i]]; s.Clinic = Values[clinic[i]]; s.Station = Values[station[i]]; s.Text = Values[text[i]]; s.Images = images[i]; return s; } }
        internal IEnumerable<Meta> Patients() { int n = Array.IndexOf(Meta.T, 0x00100020u); for (int i = 0; i < count; i++) { if (state[i] == 7) continue; Meta m = new Meta(); m.V = new string[Meta.T.Length]; for (int k = 0; k < m.V.Length; k++) m.V[k] = ""; m.V[n] = PatientId(i); yield return m; } }
        internal PacsStudy Study(int i, int n) { PacsStudy s = Study(i); s.Images = n; return s; }
        public string Uid(int i) { return One(i, 0); } public string Date(int i) { return One(i, 1); } public string PatientId(int i) { return One(i, 3); } public string Patient(int i) { return One(i, 4); } public string Accession(int i) { return One(i, 5); }
        public string Modality(int i) { return Values[mod[i]]; } public string Clinic(int i) { return Values[clinic[i]]; } public string Station(int i) { return Values[station[i]]; } public string Text(int i) { return Values[text[i]]; } public int Images(int i) { return images[i]; } public int There(int i) { return there[i]; } public RelayState State(int i) { return (RelayState)state[i]; } public string Why(int i) { return Values[why[i]]; }
        internal int ModalityNr(int i) { return mod[i]; } internal int ClinicNr(int i) { return clinic[i]; } internal int StationNr(int i) { return station[i]; } internal int TextNr(int i) { return text[i]; }
        public string DateOf(int i) { string d = Date(i); return d.Length == 8 ? d.Substring(0, 4) + "-" + d.Substring(4, 2) + "-" + d.Substring(6, 2) : d; }

        // ---- reading off
        static string Tidy(string s) { return s.Length > 400 ? s.Substring(0, 400) : s; }
        internal int Add(PacsStudy s)
        {
            string[] v = { s.Uid, Tidy(s.Date), Tidy(s.Time), Tidy(s.PatientId), Tidy(s.Patient), Tidy(s.Accession) }; string[] w = { Tidy(s.Modality), Tidy(s.Clinic), Tidy(s.Station), Tidy(s.Text) }; lock (gate)
            {
                int i = Set(-1, v, w, s.Images, true); list.Add(delegate(Pen p) { p.Byte('S'); p.Var((ulong)i); foreach (string x in v) p.Str(x); foreach (string x in w) p.Str(x); p.Var((ulong)s.Images); }); return i;
            }
        }
        int Set(int i, string[] v, string[] w, int n, bool live)
        {
            byte[] b = new byte[Pack.Size(v[0])]; Pack.Put(b, 0, v[0]); int f = Find(b, 0); bool fresh = f < 0; if (i < 0) i = fresh ? count : f; if (!fresh && f != i) return f;
            if (fresh) { Room(i + 1); for (; count < i; count++) state[count] = 7; if (i == count) count++; Put(i, v); f = Find(b, 0); if (f < 0) slots[~f] = i + 1; state[i] = 0; there[i] = 0; } else { string[] o = Own(i); if (!o.SequenceEqual(v)) Put(i, v); if (w[1].Length == 0) w[1] = Values[clinic[i]]; if (w[2].Length == 0) w[2] = Values[station[i]]; }
            mod[i] = Name(w[0]); clinic[i] = Name(w[1]); station[i] = Name(w[2]); text[i] = Name(w[3]); bool grown = !fresh && (n > Math.Max(images[i], there[i]) || n == 0); images[i] = n; seen[i] = 1; if (state[i] == 6) state[i] = 0; if (live && grown && (state[i] == 2 || state[i] == 3)) Mark(i, there[i] > 0 && n > 0 ? RelayState.Part : RelayState.New, there[i], n == 0 ? "" : "It has got more images in the old PACS"); return i;
        }
        // The clinic of a study, which the list of the PACS did not tell
        internal void Learned(int i, string c, string s) { lock (gate) { clinic[i] = Name(Tidy(c)); station[i] = Name(Tidy(s)); list.Add(delegate(Pen p) { p.Byte('L'); p.Var((ulong)i); p.Str(Tidy(c)); p.Str(Tidy(s)); }); } }
        internal readonly HashSet<int> Asked = new HashSet<int>();
        internal void Begin() { lock (gate) { if (Round > 0 && !Listed) return; Round++; Listed = Compared = false; Parts.Clear(); ToParts.Clear(); Cut.Clear(); Array.Clear(seen, 0, seen.Length); list.Add(delegate(Pen p) { p.Byte('R'); p.Var((ulong)Round); }); } }
        internal HashSet<Key> Had() { HashSet<Key> h = new HashSet<Key>(); lock (gate) for (int i = 0; i < count; i++) if (seen[i] == 1) h.Add(Fetcher.KeyOf(One(i, 0))); return h; }
        internal void Part(string name, IEnumerable<string> cut) { lock (gate) { List<string> l = new List<string>(); foreach (string s in cut) if (!Cut.Contains(s)) { Cut.Add(s); l.Add(s); } Parts.Add(name); list.Add(delegate(Pen p) { foreach (string s in l) { p.Byte('C'); p.Str(s); } p.Byte('P'); p.Str(name); }); } CloneHooks.Hit("relay-part"); list.Write(false); CloneHooks.Hit("relay-listed"); }
        internal void Flush() { list.Write(false); status.Write(false); }
        // The list has everything. Studies that were not in it are gone from the old PACS, but only when nothing was left out
        internal int End(List<string> cut) { int gone = 0; lock (gate) { Cut.Clear(); Cut.AddRange(cut); Listed = true; Limited = Cut.Count > 0; ListedAt = DateTime.Now; if (cut.Count == 0) for (int i = 0; i < count; i++) if (seen[i] == 0 && state[i] < 6 && state[i] != 3) { state[i] = 6; gone++; } list.Add(delegate(Pen p) { p.Byte('E'); p.Long((ulong)ListedAt.ToBinary()); p.Var((ulong)cut.Count); foreach (string s in cut) p.Str(s); }); Version++; } list.Write(true); return gone; }
        // The new PACS. What it has is kept beside until all of it has been asked for
        internal void Now(int i, int n) { lock (gate) { now[i] = Math.Max(now[i], n + 1); list.Add(delegate(Pen p) { p.Byte('T'); p.Var((ulong)i); p.Var((ulong)n); }); } }
        internal void ToPart(string name) { lock (gate) { ToParts.Add(name); list.Add(delegate(Pen p) { p.Byte('Q'); p.Str(name); }); } list.Write(false); }
        // Returns the number of studies that were complete and have fewer images now
        internal int Compare(bool sure) { int lost; lock (gate) { lost = Judge(sure, true); list.Add(delegate(Pen p) { p.Byte('U'); p.Byte(sure ? 1 : 0); }); Version++; } list.Write(true); status.Write(true); return lost; }
        int Judge(bool sure, bool live)
        {
            int lost = 0; for (int i = 0; i < count; i++)
            {
                if (state[i] >= 6) { now[i] = 0; continue; } int n = now[i] - 1; now[i] = 0; if (n < 0) { if (!sure) continue; n = 0; } if (state[i] == 2 || state[i] == 3) { if (n < there[i] && live) { lost++; Mark(i, n > 0 ? RelayState.Part : RelayState.New, n, "The new PACS had all images before, but has fewer now"); } continue; }
                there[i] = n; if (state[i] < 2) state[i] = (byte)(n == 0 ? 0 : 1);
            }
            Compared = true; return lost;
        }
        bool ReadList(byte[] b, int n)
        {
            try
            {
                for (int p = 0; p < n; ) switch ((char)b[p++])
                    {
                        case 'S': { int i = (int)Pen.GetVar(b, ref p); string[] v = new string[6], w = new string[4]; for (int k = 0; k < 10; k++) { string s = Pack.Get(b, p); p = Pack.Next(b, p); if (k < 6) v[k] = s; else w[k - 6] = s; } Set(i, v, w, (int)Pen.GetVar(b, ref p), false); break; }
                        case 'L': { int i = (int)Pen.GetVar(b, ref p); string c = Pack.Get(b, p); p = Pack.Next(b, p); string s = Pack.Get(b, p); p = Pack.Next(b, p); if (i < count) { clinic[i] = Name(c); station[i] = Name(s); Asked.Add(i); } break; }
                        case 'R': Round = (int)Pen.GetVar(b, ref p); Listed = Compared = false; Parts.Clear(); ToParts.Clear(); Cut.Clear(); Array.Clear(seen, 0, seen.Length); break;
                        case 'C': Cut.Add(Pack.Get(b, p)); p = Pack.Next(b, p); break; case 'P': Parts.Add(Pack.Get(b, p)); p = Pack.Next(b, p); break; case 'Q': ToParts.Add(Pack.Get(b, p)); p = Pack.Next(b, p); break;
                        case 'E': { ListedAt = DateTime.FromBinary((long)Pen.Get(b, ref p)); int k = (int)Pen.GetVar(b, ref p); Cut.Clear(); while (k-- > 0) { Cut.Add(Pack.Get(b, p)); p = Pack.Next(b, p); } Listed = true; Limited = Cut.Count > 0; if (!Limited) for (int i = 0; i < count; i++) if (seen[i] == 0 && state[i] < 6 && state[i] != 3) state[i] = 6; break; }
                        case 'T': { int i = (int)Pen.GetVar(b, ref p), k = (int)Pen.GetVar(b, ref p); if (i < count) now[i] = Math.Max(now[i], k + 1); break; }
                        case 'U': Judge(b[p++] == 1, false); break; default: return false;
                    }
                return true;
            }
            catch (Exception) { return false; }
        }

        // ---- what has happened
        // Called with the lock held
        void Mark(int i, RelayState s, int n, string w) { state[i] = (byte)s; there[i] = n; why[i] = Name(w); uint h = Sign(i); status.Add(delegate(Pen p) { p.Byte('D'); p.Var((ulong)i); p.Byte((int)s); p.Var(h); p.Var((ulong)n); p.Str(w); }); }
        uint Sign(int i) { return Hash(blocks[(int)(at[i] >> 32)], (int)at[i]); }   // so that a line never counts for another study, whatever has been lost
        internal void Finish(int i, RelayState s, int n, string w, List<RelayTrouble> l)
        {
            lock (gate) { Clear(i); Mark(i, s, n, w); foreach (RelayTrouble t in l) { Keep(i, t); RelayTrouble x = t; status.Add(delegate(Pen p) { p.Byte('B'); p.Var((ulong)i); p.Byte(x.Held ? 1 : 0); p.Str(x.Sop); p.Str(x.Why); }); } Version++; }
        }
        void Clear(int i) { List<RelayTrouble> l; if (bad.TryGetValue(i, out l)) { badN -= l.Count; bad.Remove(i); } }
        void Keep(int i, RelayTrouble t) { if (badN >= BadMost) return; List<RelayTrouble> l; if (!bad.TryGetValue(i, out l)) bad[i] = l = new List<RelayTrouble>(); l.Add(t); badN++; }
        bool ReadStatus(byte[] b, int n)
        {
            try { for (int p = 0; p < n; ) { char c = (char)b[p++]; int i = (int)Pen.GetVar(b, ref p), k = b[p++]; if (c == 'D') { uint sign = (uint)Pen.GetVar(b, ref p); int m = (int)Pen.GetVar(b, ref p); string w = Pack.Get(b, p); p = Pack.Next(b, p); bad2 = i >= count || state[i] == 7 || Sign(i) != sign; if (!bad2) { Clear(i); if (state[i] != 6 || k == 3) state[i] = (byte)k; there[i] = m; why[i] = Name(w); if ((k == 2 || k == 3) && images[i] > m && w != LeftOut) state[i] = 1; } } else if (c == 'B') { RelayTrouble t = new RelayTrouble(); t.Held = k == 1; t.Sop = Pack.Get(b, p); p = Pack.Next(b, p); t.Why = Name2(Pack.Get(b, p)); p = Pack.Next(b, p); if (!bad2) Keep(i, t); } else return false; } return true; }
            catch (Exception) { return false; }
        }
        bool bad2; string Name2(string s) { return Values[Name(s)]; }
        public List<RelayTrouble> Troubles(int i) { lock (gate) { List<RelayTrouble> l; return bad.TryGetValue(i, out l) ? new List<RelayTrouble>(l) : new List<RelayTrouble>(); } }
        // The images that were held may be left as they are: the new PACS keeps what it has
        public void Accept(int i) { lock (gate) if (state[i] == 5) { Clear(i); Mark(i, RelayState.Done, there[i], LeftOut); Version++; } status.Write(true); }
        const string LeftOut = "Some images were left out. The new PACS keeps what it had";
        // All that were held are tried once more, for example after a change under Clinics
        public int AgainHeld() { int n = 0; lock (gate) { for (int i = 0; i < count; i++) if (state[i] == 5) { Clear(i); Mark(i, RelayState.New, 0, ""); n++; } Version++; } status.Write(true); return n; }
        public void Again(int i) { lock (gate) if (state[i] >= 2 && state[i] < 6) { Clear(i); Mark(i, RelayState.New, 0, ""); Version++; } }
        public void Save() { status.Write(true); }

        // ---- which image belongs to which study. Two studies with the same image ID would push each other out of the new PACS
        KeyMap owner; const int OwnerMost = 60000000;
        internal void LoadOwners() { lock (gate) { if (owner != null) return; owner = new KeyMap(true); if (Damaged) return; claim.Read(delegate(byte[] b, int n) { try { for (int p = 0; p < n; ) { int i = (int)Pen.GetVar(b, ref p), k = (int)Pen.GetVar(b, ref p); while (k-- > 0) { Key x = Pen.GetKey(b, ref p); if (owner.Count < OwnerMost && !owner.Has(x)) owner.Set(x, i); } } return true; } catch (Exception) { return false; } }); } }
        // Returns the images that another study has already
        internal Dictionary<string, int> Claim(int i, IEnumerable<string> sops)
        {
            Dictionary<string, int> other = new Dictionary<string, int>(StringComparer.Ordinal); List<Key> mine = new List<Key>(); lock (owner) foreach (string s in sops) { Key k = Fetcher.KeyOf(s); long v; if (owner.Get(k, out v)) { if (v != i) other[s] = (int)v; } else if (owner.Count < OwnerMost) { owner.Set(k, i); mine.Add(k); } }
            if (mine.Count > 0) { claim.Add(delegate(Pen p) { p.Var((ulong)i); p.Var((ulong)mine.Count); foreach (Key k in mine) p.Key(k); }); claim.Write(false); } return other;
        }
        // ---- which patient got which new ID. A change that gives two patients the same ID would make them one in the new PACS
        Ledger who; Dictionary<string, string> newId; HashSet<Key> oldIds;
        internal void LoadPatients()
        {
            lock (gate)
            {
                if (newId != null) return; Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal); if (who == null) who = new Ledger(Win.Join(Home, "patients.dat")); who.Read(delegate(byte[] b, int n) { try { for (int p = 0; p < n; ) { string a = Pack.Get(b, p); p = Pack.Next(b, p); string h = Pack.Get(b, p); p = Pack.Next(b, p); if (h != a || !d.ContainsKey(a)) d[a] = h; } return true; } catch (Exception) { return false; } });
                oldIds = new HashSet<Key>(); for (int i = 0; i < count; i++) if (state[i] != 7) oldIds.Add(Fetcher.KeyOf(PatientId(i).Trim())); newId = d;
            }
        }
        // had: who the image belongs to now, id: the ID it has now, to: the ID it gets. "" or why it must not be sent
        internal string Joins(string had, string id, string to)
        {
            lock (newId)
            {
                string other; if (newId.TryGetValue(to, out other)) { if (other == had) return ""; return Both(had, other, to); } if (id == to) { if (to.Length > 0 && !oldIds.Contains(Fetcher.KeyOf(to))) Same(to); return ""; } if (to.Length > 0 && oldIds.Contains(Fetcher.KeyOf(to))) return Both(had, to, to);
                newId[to] = had; who.Add(delegate(Pen p) { p.Str(to); p.Str(had); }); who.Write(false); return "";
            }
        }
        // An image has kept its ID, and the list of the old PACS does not have that ID. A later change must not give it to another patient
        void Same(string id) { newId[id] = id; who.Add(delegate(Pen p) { p.Str(id); p.Str(id); }); who.Write(false); }
        readonly HashSet<Key> own = new HashSet<Key>(); internal void Own(string id) { id = id.Trim(); if (id.Length == 0) return; Key k = Fetcher.KeyOf(id); lock (own) if (!own.Add(k)) return; LoadPatients(); lock (newId) if (!newId.ContainsKey(id) && !oldIds.Contains(k)) Same(id); }
        static string Both(string a, string b, string to) { if (string.CompareOrdinal(a, b) > 0) { string x = a; a = b; b = x; } return "The changes would make one patient of two: " + a + " and " + b + " would both " + (to.Length == 0 ? "lose their ID" : "get the ID " + to); }
        void Close() { if (who != null) who.Dispose(); if (list != null) list.Dispose(); if (status != null) status.Dispose(); if (claim != null) claim.Dispose(); }

        // ---- choosing
        // Studies that the user has taken away by hand
        public void SaveTicks() { Ticks(true); }
        void Ticks(bool save) { string f = Win.Join(Home, "off.dat"); try { if (save) { byte[] b; lock (gate) { b = new byte[(count + 7) / 8]; for (int i = 0; i < count; i++) if (Off[i]) b[i >> 3] |= (byte)(1 << (i & 7)); } string t = f + ".tmp"; File.WriteAllBytes(t, b); if (File.Exists(f)) File.Delete(f); File.Move(t, f); } else if (File.Exists(f)) { byte[] b = File.ReadAllBytes(f); for (int i = 0; i < count && i >> 3 < b.Length; i++) Off[i] = (b[i >> 3] >> (i & 7) & 1) != 0; } } catch (IOException) { } }
        // The studies that a choice gives, the newest first. Takes less than a second for a million
        public int[] Find(RelayPick q, RelayPlaces places) { return Find(q, places, null); }
        internal int[] Find(RelayPick q, RelayPlaces places, Func<bool> stop)
        {
            lock (gate)
            {
                bool[] m = Yes(q.Modality), s = Yes(q.Station), d = null; HashSet<string> ids = q.Ids.Length == 0 ? null : new HashSet<string>(q.Ids, StringComparer.OrdinalIgnoreCase), cl = q.Clinic.Length == 0 ? null : new HashSet<string>(q.Clinic, StringComparer.Ordinal); string t = q.Text.Trim(); if (t.Length > 0) { d = new bool[Values.Count]; for (int i = 0; i < d.Length; i++) d[i] = Values[i].IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0; }
                Dictionary<long, bool> place = new Dictionary<long, bool>(); List<int> o = new List<int>(); List<int> day = new List<int>(); bool dates = q.From.Length + q.To.Length > 0; for (int i = 0; i < count; i++)
                {
                    if ((i & 0xFFFF) == 0 && stop != null && stop()) return new int[0]; byte st = state[i]; if (st >= 6 || q.What == "missing" && (st == 2 || st == 3 || st == 5) || q.What == "failed" && st != 4 && st != 5) continue; if (m != null && !m[mod[i]] && !Mixed(mod[i], q.Modality) || s != null && !s[station[i]] || d != null && !d[text[i]]) continue;
                    if (cl != null) { long k = (long)clinic[i] << 32 | (uint)station[i]; bool yes; if (!place.TryGetValue(k, out yes)) place[k] = yes = cl.Contains(Shown(places, i)); if (!yes) continue; } string date = Date(i); if (dates && (date.Length != 8 || q.From.Length > 0 && string.CompareOrdinal(date, q.From) < 0 || q.To.Length > 0 && string.CompareOrdinal(date, q.To) > 0)) continue; if (ids != null && !ids.Contains(PatientId(i)) && !ids.Contains(Accession(i))) continue; int n; o.Add(i); day.Add(int.TryParse(date, out n) ? -n : 0);
                }
                int[] a = o.ToArray(), by = day.ToArray(); long[] keys = new long[a.Length]; for (int i = 0; i < a.Length; i++) keys[i] = (long)by[i] << 32 | (uint)i; Array.Sort(keys, a); return a;
            }
        }
        bool[] Yes(string[] l) { if (l.Length == 0) return null; bool[] b = new bool[Values.Count]; foreach (string s in l) { int i; if (value.TryGetValue(s, out i)) b[i] = true; } return b; }
        // A study can have several modalities: CT\SR
        bool Mixed(int v, string[] l) { string s = Values[v]; return s.IndexOf('\\') > 0 && s.Split('\\').Intersect(l).Any(); }
        // The clinic as the program knows it. "?" at the end: the name stands for several clinics
        public string Shown(RelayPlaces p, int i) { string c = Clinic(i); if (p == null) return c; string s = Station(i), n; string no = p.Find(c, delegate(uint t) { return t == 0x00081010 && s.Length > 0 ? s : null; }, out n); return no.Length == 0 ? n : (c.Trim().Length == 0 ? "No name" : c) + " ?"; }
        // How many studies each value has: 0 modality, 1 clinic, 2 station
        public List<KeyValuePair<string, int>> Tally(int what, RelayPlaces places)
        {
            Dictionary<string, int> d = new Dictionary<string, int>(StringComparer.Ordinal); lock (gate) { Dictionary<long, int> by = new Dictionary<long, int>(), first = new Dictionary<long, int>(); for (int i = 0; i < count; i++) { if (state[i] >= 6) continue; long k = what == 0 ? mod[i] : (what == 2 ? station[i] : (long)clinic[i] << 32 | (uint)station[i]); int n; if (!by.TryGetValue(k, out n)) first[k] = i; by[k] = n + 1; } foreach (KeyValuePair<long, int> x in by) { int i = first[x.Key]; foreach (string s in what == 0 ? Modality(i).Split('\\') : new string[] { what == 1 ? Shown(places, i) : Station(i) }) { int n; d.TryGetValue(s, out n); d[s] = n + x.Value; } } }
            return d.OrderByDescending(delegate(KeyValuePair<string, int> x) { return x.Value; }).ThenBy(delegate(KeyValuePair<string, int> x) { return x.Key; }, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        // Studies in every state, then images: index is RelayState, unknown images are not counted
        public long[] Sums() { long[] o = new long[16]; lock (gate) for (int i = 0; i < count; i++) { o[state[i]]++; o[8 + state[i]] += images[i]; } return o; }
        public bool NoClinics { get { lock (gate) { for (int i = 0; i < count; i++) if (state[i] < 6 && Values[clinic[i]].Length == 0 && !Asked.Contains(i)) return true; return false; } } }
        // As many images are there, but nobody knows yet if they are the same ones
        public bool Alike(int i) { return state[i] == 1 && images[i] > 0 && there[i] >= images[i]; }
        public const string AlikeSay = "Not compared yet"; public string Said(int i) { return Alike(i) ? AlikeSay : Say((RelayState)state[i]); }
        // Everything that is not in the new place, with the reason
        public string Export()
        {
            StringBuilder b = new StringBuilder("Study date,Patient ID,Patient,Accession number,Modality,Description,Status,Reason,Study ID,Image ID\r\n"); lock (gate) for (int i = 0; i < count; i++) { if (state[i] == 2 || state[i] == 3 || state[i] >= 6) continue; List<RelayTrouble> l; bad.TryGetValue(i, out l); for (int k = 0; k < (l == null ? 1 : l.Count); k++) { string[] v = { DateOf(i), PatientId(i), Patient(i), Accession(i), Modality(i), Text(i), Said(i), l == null ? Values[why[i]] : l[k].Why, Uid(i), l == null ? "" : l[k].Sop }; for (int j = 0; j < v.Length; j++) { string s = v[j]; if (s.Length > 0 && "=+-@\t".IndexOf(s[0]) >= 0) s = "'" + s; b.Append(j > 0 ? "," : "").Append('"').Append(s.Replace("\"", "\"\"")).Append('"'); } b.Append("\r\n"); } } return b.ToString();
        }
        public static string Say(RelayState s) { switch (s) { case RelayState.New: return "Not there"; case RelayState.Part: return "Partly there"; case RelayState.There: return "There already"; case RelayState.Done: return "Copied"; case RelayState.Failed: return "Not complete"; case RelayState.Held: return "Look at it"; default: return "Gone from the old PACS"; } }
        public void Dispose() { Ticks(true); Close(); }

        // ---- what is being moved now, so that it can go on after a crash with the same studies and never with more. The file is there only while the work runs
        string RunFile { get { return Win.Join(Home, "run.dat"); } }
        internal void SaveRun(int[] todo, int trial, bool join, string print)
        {
            StringBuilder b = new StringBuilder("1\t" + trial.ToString(CultureInfo.InvariantCulture) + "\t" + (join ? "1" : "0") + "\t" + print + "\t"); Key k = Key.New(); foreach (int i in todo) k.Add(Uid(i)); b.Append(k + "\t" + todo.Length.ToString(CultureInfo.InvariantCulture) + "\r\n"); foreach (int i in todo) b.Append(i.ToString(CultureInfo.InvariantCulture)).Append(' '); b.Append("\r\nend\r\n"); Saver.Write(RunFile, b.ToString()); CloneHooks.Hit("relay-run");
        }
        internal void DropRun() { foreach (string e in new string[] { "", ".tmp", ".bak" }) try { File.Delete(RunFile + e); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        // Null when nothing was running, or when it cannot be known for certain which studies it was
        public RelayRun LoadRun()
        {
            try
            {
                if (!File.Exists(RunFile)) return null; string[] l = File.ReadAllLines(RunFile); if (l.Length < 3 || l[2] != "end") return null; string[] h = l[0].Split('\t'); if (h.Length != 6 || h[0] != "1") return null; string[] v = l[1].Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); int n = int.Parse(h[5], CultureInfo.InvariantCulture); if (v.Length != n) return null;
                RelayRun r = new RelayRun(); r.Trial = int.Parse(h[1], CultureInfo.InvariantCulture); r.Join = h[2] == "1"; r.Print = h[3]; r.All = n; List<int> left = new List<int>(); Key k = Key.New(); foreach (string s in v) { int i = int.Parse(s, CultureInfo.InvariantCulture); if (i < 0 || i >= count || state[i] == 7) return null; k.Add(Uid(i)); if (state[i] < 2 || state[i] == 4) left.Add(i); } if (k.ToString() != h[4]) return null; r.Left = left.ToArray(); return r;
            }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; } catch (FormatException) { return null; } catch (OverflowException) { return null; }
        }
    }

    // Reads off which studies the old PACS has, and then what the new one has of them. No image is fetched. Goes on where it was after a stop
    public sealed class RelayRead : Job
    {
        readonly Relay r; readonly RelayPlaces places; public int RetrySeconds = 30; public bool Fresh; public int Gone, Lost; public volatile bool Second;   // Fresh: everything from the beginning. Second: the new PACS is asked now
        public RelayRead(Relay r, RelayPlaces places) { this.r = r; this.places = places ?? new RelayPlaces(); Title = "Reading the list of studies"; }
        // The part that a date belongs to, as Fetcher.Studies divides the time
        internal static string PartOf(string d) { DateTime t; if (d.Length != 8 || !DateTime.TryParseExact(d, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return "none"; return t.Year < 1990 ? "before" : (t.Year < 2000 ? t.ToString("yyyy", CultureInfo.InvariantCulture) : (new DateTime(t.Year, t.Month, 1) > DateTime.Today.AddDays(1) ? "after" : t.ToString("yyyy-MM", CultureInfo.InvariantCulture))); }
        void Again(Action work, string who) { bool said = false; while (!Stop) try { work(); Wait = ""; if (said) Log.Enqueue("info|The " + who + " PACS answers again"); return; } catch (ServerAway e) { if (!said) Log.Enqueue("warn|The " + who + " PACS does not answer: " + e.Message + ". It is tried again"); said = true; Wait = "The " + who + " PACS does not answer: " + e.Message + ". Tried again every " + RetrySeconds + " seconds."; for (int i = 0; i < RetrySeconds * 20 && !Stop; i++) Thread.Sleep(50); } }
        void Notes(Fetcher f) { string t; while (f.Log.TryDequeue(out t)) Log.Enqueue(t); }
        protected override void Run()
        {
            string no = r.Plan.Wrong(); if (no.Length > 0) throw new DmException(no); if (!r.Listed || Fresh || !(!r.Compared && r.Listed)) Old(); if (Stop || r.Plan.Files) { if (!Stop) r.Compare(false); r.Flush(); return; } New();
        }
        void Old()
        {
            r.Begin(); Done = r.Count; List<string> known = new List<string>(r.Cut); using (Fetcher f = new Fetcher(r.Plan.From, delegate() { return Stop; }))
            {
                f.More = true; f.Cut.AddRange(known); int n = 0; Again(delegate() { HashSet<Key> had = r.Parts.Count == 0 && r.Round > 1 ? new HashSet<Key>() : r.Had(); Done = had.Count; bool one = false; f.Studies(delegate(PacsStudy s) { if (s.Uid.Length > 64) { f.Strange(s); return; } r.Add(s); Interlocked.Increment(ref Done); if (++n % 4000 == 0) r.Flush(); }, delegate(string t) { Now = "Asking the old PACS: " + t; Notes(f); }, r.Parts.Contains, delegate(string p) { r.Part(p, f.Cut.Concat(f.Odd)); if (p == "*") one = true; }, had); if (one) Log.Enqueue("info|All studies came in one answer"); }, "old"); Notes(f); if (Stop) return;
                List<string> cut = new List<string>(f.Cut); foreach (string s in f.Odd) if (!cut.Contains(s)) cut.Add(s); Gone = r.End(cut); foreach (string c in f.Cut) Log.Enqueue("warn|" + c); Log.Enqueue("info|The old PACS has " + r.Count.ToString("N0", CultureInfo.InvariantCulture) + " studies"); if (Gone > 0) Log.Enqueue("info|" + Gone + " studies are no longer in the old PACS"); CloneHooks.Hit("relay-end");
            }
        }
        void New()
        {
            Second = true; HashSet<string> parts = new HashSet<string>(); for (int i = 0; i < r.Count; i++) if (r.State(i) < RelayState.Gone) parts.Add(PartOf(r.Date(i))); bool sure = true; List<string> aes = new List<string>(); aes.Add(r.Plan.ToAe); if (r.Plan.PerClinic) foreach (string a in places.Ae.Values) if (a.Length > 0 && !aes.Contains(a)) aes.Add(a); Total = parts.Count * aes.Count; Done = 0;
            foreach (string ae in aes)
            {
                string at = ae; int nr = 0; Again(delegate()
                {
                    using (Fetcher f = new Fetcher(r.Plan.Target(at, nr++), delegate() { return Stop; })) { f.More = false; f.Studies(delegate(PacsStudy s) { int i = r.Of(s.Uid); if (i >= 0 && Mine(i, at, aes.Count)) r.Now(i, Math.Max(1, s.Images)); }, delegate(string t) { Now = "Asking the new PACS: " + t; Notes(f); }, delegate(string p) { return !parts.Contains(p) || r.ToParts.Contains(at + "|" + p); }, delegate(string p) { r.ToPart(at + "|" + p); Interlocked.Increment(ref Done); }, null); Notes(f); if (f.Cut.Count > 0 && !Stop) sure = false; }
                }, "new"); if (Stop) { r.Flush(); return; }
            }
            Lost = r.Compare(sure); if (Lost > 0) Log.Enqueue("error|" + Lost + " studies that were complete have fewer images in the new PACS now. They are chosen again"); if (!sure) Log.Enqueue("info|The new PACS did not list everything. What it already has is noticed for each study before anything is sent");
        }
        // With an AE title for each clinic only the right one counts
        bool Mine(int i, string ae, int n) { if (n == 1) return true; string c, s = r.Station(i); if (places.Find(r.Clinic(i), delegate(uint t) { return t == 0x00081010 && s.Length > 0 ? s : null; }, out c).Length > 0) return false; string a; return (places.Ae.TryGetValue(c, out a) && a.Length > 0 ? a : r.Plan.ToAe) == ae; }
    }

    // Learns the clinic of the studies whose clinic the PACS did not tell in its list. Asks for the series first, and reads one image when that says nothing. Nothing is saved but the name
    public sealed class RelayLearn : Job
    {
        readonly Relay r; public int RetrySeconds = 30; public RelayLearn(Relay r) { this.r = r; Title = "Reading the clinic of the studies"; }
        protected override void Run()
        {
            List<int> l = new List<int>(); for (int i = 0; i < r.Count; i++) if (r.State(i) < RelayState.Gone && r.Clinic(i).Length == 0 && !r.Asked.Contains(i)) l.Add(i); Total = l.Count; if (l.Count == 0) return; int next = -1; int blank = 0; ConcurrentDictionary<string, string[]> got = new ConcurrentDictionary<string, string[]>(); string fatal = null;
            using (Fetcher f = new Fetcher(r.Plan.From, delegate() { return Stop || fatal != null; }))
            {
                f.Into = delegate(DicomLine w, Msg m, string ts, string from) { byte[] top = Taker.TopOf(m.Cls, m.Sop, ts, from), b = new byte[256 * 1024]; int n = top.Length; Buffer.BlockCopy(top, 0, b, 0, n); w.Data(delegate(byte[] d, int at, int k) { k = Math.Min(k, b.Length - n); if (k > 0) { Buffer.BlockCopy(d, at, b, n, k); n += k; } }); Head h = new Head(); h.LoadPart(b, n); string study = h.Str(0x0020000D); Order o = f.Of(study); if (o == null) return "This image was not asked for"; got[study] = new string[] { h.Str(0x00080080), h.Str(0x00081010) }; f.Arrived(o, m.Sop, m.Cls, n); return ""; }; f.Begin("");
                All(Math.Min(r.Plan.From.Connections > 0 ? r.Plan.From.Connections : 6, l.Count), delegate(int z)
                {
                    while (!Stop && fatal == null)
                    {
                        if (!Hold2()) return; int k = Interlocked.Increment(ref next); if (k >= l.Count) return; int i = l[k]; PacsStudy s = r.Study(i); while (!Stop && fatal == null) try
                        {
                            s.Clinic = ""; if (blank < 20) { f.Clinic(s); if (s.Clinic.Length == 0) Interlocked.Increment(ref blank); else blank = 0; }   // a PACS that never tells is not asked for ever
                            if (s.Clinic.Length == 0) { bool a, c; List<Picture> p = f.Pictures(s, out a, out c); if (p.Count > 0) { Order o = new Order(); o.Study = s; o.Want = p; o.Listed = o.Counted = true; HashSet<string> skip = new HashSet<string>(); for (int j = 1; j < p.Count; j++) skip.Add(p[j].Sop); o.Skip = skip; f.Fetch(o); string[] v; if (got.TryRemove(s.Uid, out v)) { s.Clinic = v[0]; if (v[1].Length > 0) s.Station = v[1]; } } }
                            if (Stop) return; if (f.Setup.Length > 0) { fatal = f.Setup; return; } r.Learned(i, s.Clinic, s.Station); lock (r.Asked) r.Asked.Add(i); if (Interlocked.Increment(ref Done) % 200 == 0) r.Flush(); break;
                        }
                        catch (ServerAway e) { Wait = "The old PACS does not answer: " + e.Message + ". Tried again every " + RetrySeconds + " seconds."; for (int q = 0; q < RetrySeconds * 20 && !Stop; q++) Thread.Sleep(50); Wait = ""; }
                    }
                });
            }
            r.Flush(); if (fatal != null) throw new DmException(fatal);
        }
        bool Hold2() { while (Paused && !Stop) Thread.Sleep(50); return !Stop; }
    }

    // ---------------------------------------------------------------- the transfer
    // One image that is held in memory between the two servers
    sealed class RelayImage { public RelayCase C; public Loaded L; public long Kept; public string Ae = ""; public int Tries, Cuts, Full; public bool Maybe; public long Mark; public DateTime After; public Picture P; public List<Change> Ch; }   // Maybe: it was on its way when a connection was lost, so the new PACS may have it
    // One study on its way
    sealed class RelayCase
    {
        public const byte Memory = 1, Sent = 2, There = 3, Held = 4, Bad = 5, Proven = 6;   // what has happened to an image. Sent: the new PACS said yes, but has not been asked
        public int I; public PacsStudy S; public Order O; public string Ae; public readonly Dictionary<string, byte> Now = new Dictionary<string, byte>(StringComparer.Ordinal); public readonly Dictionary<string, string> AeOf = new Dictionary<string, string>(StringComparer.Ordinal), Why = new Dictionary<string, string>(StringComparer.Ordinal); public readonly Queue<RelayImage> Q = new Queue<RelayImage>(); public readonly Dictionary<string, Dictionary<string, Picture>> At = new Dictionary<string, Dictionary<string, Picture>>(StringComparer.Ordinal);
        public readonly Dictionary<string, Got> Files = new Dictionary<string, Got>(StringComparer.Ordinal); public readonly Dictionary<string, RelayImage> Dups = new Dictionary<string, RelayImage>(StringComparer.Ordinal); public int Lanes, Live, Rounds, Passes, Closing; public bool Fetched, Looked, Again, Outage, Short, Closed, Force; public int SentN = -1, WholeBad, Extra; public string Fault = ""; public DateTime After; public string Error = "", Last = ""; public long Counted;
        public int N(byte s) { int n = 0; lock (this) foreach (byte b in Now.Values) if (b == s) n++; return n; }
    }

    // Moves the chosen studies. Fetching, sending and asking go on at the same time, and what is between them is held in memory with a limit: a slow target makes the fetching slower
    public sealed class RelayJob : Job
    {
        readonly Relay r; readonly RelayPlan plan; readonly RelayPlaces places; int[] todo; readonly object gate = new object();
        public List<Rule> Rules; public FetchPace Pace = new FetchPace(); public int Trial, RetrySeconds = 30, Window = 16, Rounds = 3; public long MemoryMost; public double[] AskAfter = { 0, 1, 3, 10, 30 };   // Trial: only this many studies, as different as possible. AskAfter: seconds between the questions whether the images have come
        public int Studies, StudiesDone, StudiesThere, StudiesBad, StudiesHeld;   // StudiesThere: those of StudiesDone that were there from before
        // Shared: what the window knows about the open DICOM folder, Home: where that is saved. While anonymising is on there nothing is copied. MayJoin: the user has said yes to changes that make one patient of two
        public volatile int Room = int.MaxValue, Part = int.MaxValue;   // Room: the most connections that send now. Part: the share of the user's limit, less while Auto send uses the same PACS
        // Images that are sent on while they come (Flood) take their places from the same share. Of two places or more one is for the others, and of one they take turns
        int floodWait, floodOpen; bool floodLast; int Most { get { return Math.Min(Room, Part); } }
        int Mine { get { int r = Most, f = floodWait + floodOpen; if (f == 0 || r <= 0) return r; return Math.Max(r > 1 || floodLast && Interlocked.Read(ref ready) > 0 ? 1 : 0, r - f); } }
        bool FloodMay(DateTime since) { lock (gate) { int r = Most; if (r <= 0) return false; bool others = Interlocked.Read(ref ready) > 0; return !others || (r > 1 ? floodOpen < r - 1 : !floodLast || (Mono.Now - since).TotalSeconds > 2 * r); } }
        bool AnySeat() { foreach (End e in ends) if (e.Seat.May) return true; return false; }
        void Sit() { bool on = !Off() && (!Paused && !Shut || floodWait > 0); int n = int.MaxValue; DateTime now = Mono.Now; bool empty, some = false; lock (gate) empty = OutOpen + floodWait + floodOpen == 0 && (Interlocked.Read(ref ready) == 0 || full.Length > 0 && now < fullAt) && !later.Exists(delegate(RelayImage x) { return x.After <= now; });
            foreach (End e in ends) { e.Seat.Empty = e.Down ? e.Busy || now < e.At : empty; e.Seat.Wants = on; int k = e.Seat.Share; n = Math.Min(n, k); some |= k > 0; } if (n == 0 && on && some) n = 1; Part = n; }
        // With several addresses the turns at one of them can be over while they go on at another
        bool Over(End e) { return ends.Count > 1 && e.Seat.Share == 0; }
        public State Shared; public string Home = "", Homes = ""; public SqlFollow Sql; public bool MayJoin; bool ids;
        // Homes: the folder with what is saved about every DICOM folder. Sql: what other computers do with the open one
        FolderHolds holds = new FolderHolds(); OpenWaits waits = new OpenWaits(""); volatile string news = "";
        string Apart(string sop) { Key k = Fetcher.KeyOf(sop); string d = Shared != null ? Shared.Apart(k) : ""; if (d.Length > 0) return d; d = waits.Why(k); if (d.Length > 0) return d; d = holds.Why(k); return d.Length > 0 ? d + ". The one in the old PACS is not corrected" : ""; }
        bool Aparts { get { return holds.Count > 0 || Shared != null && Shared.Aparts || waits.Any; } }
        // The same questions as Clone and Send ask before they send: is everything known here that other computers have sent or hold?
        string News() { if (plan.Files) return ""; SqlFollow f = Sql; if (Home.Length > 0 && Shared != null && (SqlHolds.IsFresh(Home) || SqlFollow.Waits(Home))) return "What other computers have sent or hold in the open DICOM folder has not been read from the database. See Settings, Index database"; if (f == null) return ""; if (f.Harm.Length > 0) return f.Harm; bool held; string who = f.MaySend(out held); return who.Length == 0 ? "" : (held ? who + " works with the open DICOM folder now" : "The program is reading from the database what other computers have sent"); }
        void ReadHolds()
        {
            // The open folder is asked directly. When it could not be opened, it is read as the others are
            string home = Home.TrimEnd('\\'); try { FolderHolds h = FolderHolds.Of(Homes, Shared != null ? home : "", plan.Files, delegate() { return Stop; }); if (Stop) return; if (Shared == null && home.Length > 0 && Directory.Exists(home) && !string.Equals(Path.GetDirectoryName(home), Homes.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) h.Read(home, plan.Files); holds = h; if (Shared != null && !plan.Files) waits = new OpenWaits(home); }
            catch (DmException e) { throw new DmException("Nothing is copied: " + char.ToLowerInvariant(e.Message[0]) + e.Message.Substring(1)); }
            if (holds.Veil.Length > 0) throw new DmException("Anonymise is on in another DICOM folder on this computer: " + holds.Veil + ". PACS to PACS copies the images as they are, with the names in them, so nothing is copied. Open that folder and switch Anonymise off under Change tags to copy them"); if (!plan.Files) foreach (string s in holds.Others) Log.Enqueue("warn|The DICOM folder " + s + " is shared with other computers and is not open here. What they have held or corrected in it since it was open here is not known, and is not looked at");
        }
        public const string Veiled = "Anonymise is on under Change tags. PACS to PACS copies the images as they are, with the names in them, so nothing is copied. Switch Anonymise off to copy them, or make anonymised copies of files and send those";
        // "" or why nothing may be moved now
        public static string Hidden(State s, string home) { string m; return (s != null ? s.Hiding : (home.Length > 0 ? State.HidingAt(home, out m) : 0)) > 0 ? Veiled : ""; }
        public long Passed, Confirmed, Already, HeldN, Refetched; public readonly Meter In = new Meter(), Out = new Meter(); public long InFiles { get { return src == null ? 0 : Interlocked.Read(ref src.Files); } } public long InBytes { get { return src == null ? 0 : Interlocked.Read(ref src.Bytes); } }
        // Already: images that were in the new PACS before. Passed: the new PACS said yes. Confirmed: it has answered that it has them. HeldN: must not be sent
        public volatile string Fatal = ""; public string InWait = "", OutWait = ""; public int InOpen, OutOpen; public long MemoryUsed { get { return Interlocked.Read(ref mem); } } public long MemoryTop; public readonly List<int> Tried = new List<int>();
        Fetcher src; readonly List<RelayCase> open = new List<RelayCase>(), look = new List<RelayCase>(), fetch = new List<RelayCase>(), check = new List<RelayCase>(); readonly Dictionary<string, RelayCase> cases = new Dictionary<string, RelayCase>(StringComparer.Ordinal); readonly List<RelayImage> later = new List<RelayImage>(); int next; long ready; volatile bool ended; readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew(); int streak, odd; public long Streamed;
        public RelayJob(Relay r, RelayPlaces places, int[] studies) { this.r = r; plan = r.Plan; this.places = places ?? new RelayPlaces(); todo = studies; Title = "PACS to PACS"; }
        bool Off() { return Stop || Fatal.Length > 0; }
        void Halt(string why) { lock (gate) { if (Fatal.Length > 0) return; Fatal = why; Monitor.PulseAll(gate); } }
        void Nap(int ms) { for (int i = 0; i < ms && !Off(); i += 25) Thread.Sleep(25); }

        // ---- the memory. A place is set aside before an image comes, so that a full memory makes the old PACS wait and never stops halfway
        long mem, most, slot, stalls; int waiters; readonly object purse = new object();
        bool Shut { get { return Pace.Shut || news.Length > 0; } }
        bool Space()
        {
            bool waited = false; DateTime from = Mono.Now; try { while (true) { lock (purse) { if (!Paused && !Shut && !DownAll() && (mem == 0 || mem + slot <= most)) { mem += slot; MemoryTop = Math.Max(MemoryTop, mem); return true; } if (!waited) { waited = true; Interlocked.Increment(ref waiters); } if (Off()) return false; Monitor.Wait(purse, 50); } } } finally { if (waited) { if ((Mono.Now - from).TotalSeconds > 5) Interlocked.Increment(ref stalls); src.TouchAll(); Interlocked.Decrement(ref waiters); } }
        }
        void Give(long n) { lock (purse) { mem -= n; Monitor.PulseAll(purse); } }

        // ---- the old PACS
        volatile string srcAway = ""; DateTime srcAt; volatile int srcCap = int.MaxValue; DateTime srcCapAt; bool probing; Flow inFlow, outFlow;
        // It did not answer. Is it away, or is it only this study?
        bool Away(ServerAway e)
        {
            Rejected no = e.InnerException as Rejected; if (no != null && no.Code == "busy") { lock (gate) { srcCap = Math.Max(1, Math.Min(srcCap, InOpen) - 1); srcCapAt = Mono.Now.AddSeconds(20); } Nap(500); return true; }
            if (srcAway.Length > 0) return true; string t = src.Test(); if (t.Length == 0) return false; lock (gate) { if (srcAway.Length == 0) { srcAway = e.Message; srcAt = Mono.Now.AddSeconds(RetrySeconds); Log.Enqueue("warn|The old PACS does not answer: " + e.Message + ". It is tried again every " + RetrySeconds + " seconds"); } } return true;
        }
        void Probe()
        {
            lock (gate) { if (srcAway.Length == 0 || probing || Mono.Now < srcAt) return; probing = true; } ThreadPool.QueueUserWorkItem(delegate(object o) { try { string t = src.Test(); lock (gate) { if (t.Length == 0) { srcAway = ""; Log.Enqueue("info|The old PACS answers again"); Monitor.PulseAll(gate); } srcAt = Mono.Now.AddSeconds(RetrySeconds); } } catch (Exception) { } finally { probing = false; } });
        }

        // ---- the new PACS
        sealed class End { public Seat Seat; public int Nr; public string Host; public int Port, Fails; public bool Down, Busy, NoWindow, WindowOk; public DateTime At; public string Why = ""; public readonly HashSet<string> Plain = new HashSet<string>(); }
        readonly List<End> ends = new List<End>(); readonly Dictionary<string, Fetcher> asks = new Dictionary<string, Fetcher>(); volatile int outCap = int.MaxValue; DateTime outCapAt, fullAt; volatile string full = ""; readonly HashSet<string> badAe = new HashSet<string>(); readonly Dictionary<string, DateTime> aeNo = new Dictionary<string, DateTime>(); readonly HashSet<string> goodAe = new HashSet<string>(), pairs = new HashSet<string>();
        bool DownAll() { if (ends.Count == 0) return askAway.Length > 0; foreach (End e in ends) if (!e.Down) return false; return true; }
        volatile string askAway = ""; DateTime tight;   // tight: until then the new PACS takes few connections, and none is kept waiting for a question
        // How many connections only ask at the same time, for each server and whatever the AE title. Those that are open without being used count too
        readonly object askGate = new object(); readonly Dictionary<string, int> asking = new Dictionary<string, int>(); int AskMost { get { int n = Seats.Now(plan.ToConnections); return n > 0 ? Math.Min(14, n) : 14; } }   // as many as may send, so never more than twice the limit together
        bool AskMay(string server, string key)
        {
            int most = AskMost, sum = 0, mine; asking.TryGetValue(key, out mine); if (mine >= most) return false; List<Fetcher> others = new List<Fetcher>(); lock (asks) foreach (KeyValuePair<string, Fetcher> a in asks) if (a.Key.StartsWith(server, StringComparison.Ordinal))
            {
                int b; asking.TryGetValue(a.Key, out b); int held = a.Value.Held; if (a.Key == key) { sum += a.Value.Closing + Math.Max(mine + 1, mine + held - a.Value.Closing); continue; } sum += b + held; if (held > 0) others.Add(a.Value);
            }
            if (sum <= most) return true; foreach (Fetcher o in others) o.Tidy(0); return false;
        }
        T Asking<T>(string server, string key, Func<T> work)
        {
            lock (askGate) { while (!AskMay(server, key)) { if (Off()) throw new Halt(); Monitor.Wait(askGate, 20); } int n; asking.TryGetValue(key, out n); asking[key] = n + 1; }
            try { return work(); } finally { lock (askGate) { asking[key]--; Monitor.Pulse(askGate); } }
        }
        // Asks the new PACS and waits for it when it is away. Throws DmException when it cannot be asked at all
        T Ask<T>(string ae, Func<Fetcher, T> work)
        {
            for (int k = 0; ; k++)
            {
                if (Off()) throw new Halt(); Fetcher f; int nr = ends.Count > 0 ? k % ends.Count : 0; string key = nr + "|" + ae; lock (asks) if (!asks.TryGetValue(key, out f)) { f = new Fetcher(plan.Target(ae, nr), Off); f.More = true; asks[key] = f; }
                try { T x = Asking(nr + "|", key, delegate() { return work(f); }); if (Off()) throw new Halt(); if (askAway.Length > 0) { askAway = ""; Log.Enqueue("info|The new PACS answers questions again"); } return x; }
                catch (DmException e) { throw new DmException(e.Message.Replace("The server", "The new PACS")); }
                catch (ServerAway e) { Rejected no = e.InnerException as Rejected; if (no != null && no.Code == "busy") { tight = Mono.Now.AddSeconds(30); Nap(500); continue; } if (askAway.Length == 0) Log.Enqueue("warn|The new PACS does not answer a question: " + e.Message + ". It is tried again"); askAway = e.Message; Nap(k < 2 ? 500 : RetrySeconds * 1000); }
            }
        }
        // What the new PACS has of a study
        Dictionary<string, Picture> List(RelayCase c, string ae)
        {
            Dictionary<string, Picture> d; lock (c.At) if (c.At.TryGetValue(ae, out d)) return d; d = Ask<Dictionary<string, Picture>>(ae, delegate(Fetcher f)
            {
                bool all; Dictionary<string, Picture> o = f.There(c.S.Uid, out all); if (!all) foreach (string s in f.Has(c.S.Uid, c.O.Want.Select(delegate(Picture p) { return p.Sop; }).ToArray(), true)) if (!o.ContainsKey(s)) { Picture p = new Picture(); p.Sop = s; o[s] = p; } return o;
            });
            lock (c.At) c.At[ae] = d; return d;
        }
        // "" when nothing says that these are different images. What is not told is not a difference
        static string Differs(Picture a, Picture b)
        {
            string w = Unlike(a.Series, b.Series) ? "in another series" : (Unlike(a.Cls, b.Cls) ? "of another type" : (Unlike(Num(a.Rows), Num(b.Rows)) || Unlike(Num(a.Columns), Num(b.Columns)) ? "with another size" : (Unlike(Num(a.Frames), Num(b.Frames)) ? "with another number of frames" : (Unlike(Num(a.Number), Num(b.Number)) ? "with another image number" : "")))); return w.Length == 0 ? "" : "The new PACS has another image with the same ID, " + w + ". Nothing was sent, so nothing is replaced";
        }
        static bool Unlike(string a, string b) { return a.Length > 0 && b.Length > 0 && a != b; } static string Num(string s) { int n; return int.TryParse(s, out n) ? n.ToString() : ""; }

        // ---- the steps of a study: look, fetch, send, check, done
        void Set(RelayCase c, string sop, byte s, string why)
        {
            byte was; lock (c) { c.Now.TryGetValue(sop, out was); if (was == s) return; if (s == 0) c.Now.Remove(sop); else c.Now[sop] = s; if (why != null && why.Length > 0) c.Why[sop] = why; else c.Why.Remove(sop); }
            int a = was >= 2 ? 1 : 0, b = s >= 2 ? 1 : 0; Interlocked.Add(ref Done, b - a); if (was == RelayCase.Bad) Interlocked.Decrement(ref Failed); if (s == RelayCase.Bad) Interlocked.Increment(ref Failed); if (s == RelayCase.Held) Interlocked.Increment(ref HeldN); if (s == RelayCase.There) Interlocked.Increment(ref Already); if (s == RelayCase.Proven) Interlocked.Increment(ref Confirmed);
        }
        // An image that will not work however often it is tried. When nothing at all works, the reason is not the images
        void Lose(RelayCase c, string sop, string why) { Set(c, sop, RelayCase.Bad, why); Log.Enqueue("error|" + sop + ": " + why); if (Interlocked.Increment(ref streak) >= 200) Halt("Nothing can be copied. The last 200 images were not taken: " + why); }
        void Queue(List<RelayCase> q, RelayCase c, double seconds) { lock (gate) { c.After = Mono.Now.AddSeconds(seconds); q.Add(c); Monitor.PulseAll(gate); } }
        RelayCase Pull(List<RelayCase> q) { DateTime now = Mono.Now; for (int i = 0; i < q.Count; i++) if (q[i].After <= now) { RelayCase c = q[i]; q.RemoveAt(i); return c; } return null; }
        int maxOpen = 32;
        RelayCase NextLook() { lock (gate) { RelayCase c = Pull(look); if (c != null) return c; if (next >= todo.Length || open.Count >= maxOpen || fetch.Count > maxOpen / 2 || Paused || Shut || srcAway.Length > 0) return null; c = new RelayCase(); c.I = todo[next++]; c.S = r.Study(c.I); c.Counted = c.S.Images; open.Add(c); cases[c.S.Uid] = c; return c; } }
        bool Finished { get { return next >= todo.Length && open.Count == 0; } }
        void Loop(Func<int, bool> step, int id) { while (!Off()) { bool did; try { did = step(id); } catch (Halt) { continue; } catch (ServerAway e) { Log.Enqueue("warn|" + e.Message); Nap(1000); continue; } if (did) continue; lock (gate) { if (Finished) return; Monitor.Wait(gate, 40); } } }

        bool Look(int id)
        {
            RelayCase c = NextLook(); if (c == null) return false;
            try
            {
                if (c.O == null)
                {
                    Order o = new Order(); o.Study = c.S; try { Interlocked.Increment(ref InOpen); o.Want = src.Pictures(c.S, out o.Listed, out o.Counted); } catch (ServerAway e) { if (!Away(e)) { if (++c.Rounds >= Rounds) { c.Error = "The old PACS does not answer about this study: " + e.Message; Close(c); return true; } } Queue(look, c, 1); return true; } finally { Interlocked.Decrement(ref InOpen); }
                    if (Off()) return true; c.O = o; c.Force = r.State(c.I) == RelayState.Failed && r.Troubles(c.I).Count == 0; long was = c.Counted; c.Counted = Math.Max(o.Want.Count, c.S.Images); Interlocked.Add(ref Total, c.Counted - was); if (o.Want.Count == 0 && c.S.Images == 0 && o.Listed) { c.Error = "The old PACS lists no images in this study"; Close(c); return true; }
                    foreach (KeyValuePair<string, int> x in r.Claim(c.I, o.Want.Select(delegate(Picture p) { return p.Sop; }))) Set(c, x.Key, RelayCase.Held, Twice(x.Value)); foreach (Picture p in o.Want) if (p.Twin && Had(c, p.Sop) == 0) Set(c, p.Sop, RelayCase.Held, "The old PACS has this image ID in two series of the study. Only one of the images can be in the new PACS"); CloneHooks.Hit("relay-claimed");
                }
                if (!plan.Files)
                {
                    c.Ae = plan.Straight ? plan.ToAe : Guess(c.S); if (c.Ae != null) { Dictionary<string, Picture> there = List(c, c.Ae); if (there.Count > 0) foreach (Picture p in c.O.Want) { Picture q; if (!there.TryGetValue(p.Sop, out q) || Had(c, p.Sop) != 0) continue; string d = Differs(p, q); Set(c, p.Sop, d.Length > 0 ? RelayCase.Held : RelayCase.There, d); lock (c) c.AeOf[p.Sop] = c.Ae; } if (Aparts) foreach (Picture p in c.O.Want) if (Had(c, p.Sop) == 0) { string d = Apart(p.Sop); if (d.Length > 0) Set(c, p.Sop, RelayCase.Held, d); } }
                }
                CloneHooks.Hit("relay-looked"); c.Looked = true; c.Rounds = 0; odd = 0; if (c.O.Counted && Left(c).Count == 0 && !c.Force) Close(c); else Queue(fetch, c, 0);
            }
            catch (DmException e) { c.Error = e.Message; if (e.Message.IndexOf("AE title", StringComparison.Ordinal) >= 0 || e.Message.IndexOf("allow searching", StringComparison.Ordinal) >= 0) Halt(e.Message.Replace("The server", "One of the servers")); else if (Interlocked.Increment(ref odd) >= 20) Halt(e.Message); else Close(c); }
            return true;
        }
        string Twice(int i) { return "Another study in the old PACS has an image with the same ID (study from " + r.DateOf(i) + ", patient " + r.PatientId(i) + "). Only one of them can be in the new PACS"; }
        static byte Had(RelayCase c, string sop) { byte b; lock (c) return c.Now.TryGetValue(sop, out b) ? b : (byte)0; }
        static List<Picture> Left(RelayCase c) { lock (c) return c.O.Want.FindAll(delegate(Picture p) { return !c.Now.ContainsKey(p.Sop); }); }
        // The AE title a study will be sent to, null when it is only known from the images
        string Guess(PacsStudy s) { if (!plan.PerClinic) return plan.ToAe; if (s.Clinic.Length == 0) return null; string c; if (places.Find(s.Clinic, delegate(uint t) { return t == 0x00081010 && s.Station.Length > 0 ? s.Station : null; }, out c).Length > 0) return null; return AeFor(c); }
        string AeFor(string clinic) { string a; return places.Ae.TryGetValue(clinic, out a) && a.Length > 0 ? a : plan.ToAe; }

        // Everything that is needed to ask for the images once more
        Order Renew(RelayCase c) { Order o = new Order(); o.Study = c.S; o.Want = c.O.Want; o.Listed = c.O.Listed; o.Counted = c.O.Counted; o.Force = c.Force; lock (c) o.Skip = new HashSet<string>(c.Now.Keys, StringComparer.Ordinal); return o; }
        bool Fetch(int id)
        {
            if (id >= Math.Min(inFlow.Target, srcCap) || srcAway.Length > 0 || Paused || Shut || DownAll() || diskAway.Length > 0) return false; RelayCase c; lock (gate) { c = Pull(fetch); if (c == null) return false; c.Fetched = false; c.Closing = 0; c.Again = c.Outage = c.Short = false; } long still = Interlocked.Read(ref stalls);
            Interlocked.Increment(ref InOpen); try
            {
                if (plan.Straight) { Push(c); return true; } Order o = c.O = Renew(c); int before; lock (c) before = c.Now.Count; src.Fetch(o); if (Off()) return true;
                if (src.Setup.Length > 0 && src.Files == 0) { Halt(src.Setup); return true; } if (c.Outage || diskAway.Length > 0) { c.Again = true; } else
                {
                    foreach (KeyValuePair<string, string> m in o.Missing) lock (c) if (!c.Now.ContainsKey(m.Key)) { c.Why[m.Key] = m.Value; c.Again = true; } c.Last = o.Error; if (o.Error.Length > 0) { bool more; lock (c) more = c.Now.Count > before; if (o.Missing.Count > 0 || more && !o.Listed) c.Again = true; else c.Short = true; } if (srcAway.Length > 0) c.Outage = true; else if (c.Again) { c.Rounds++; lock (c) if (c.Now.Count == before) c.Rounds++; }   // each time has four tries of its own, so a study that stands still is given up soon
                }
            }
            catch (ServerAway e) { c.Again = true; c.Last = e.Message; if (Away(e)) c.Outage = true; else c.Rounds++; }
            catch (DmException e) { c.Last = e.Message; if (e.Message.IndexOf("AE title", StringComparison.Ordinal) >= 0 || e.Message.IndexOf("C-MOVE", StringComparison.Ordinal) >= 0 || e.Message.IndexOf("C-GET", StringComparison.Ordinal) >= 0) { Halt(e.Message); return true; } c.Again = true; c.Rounds++; }
            finally { Interlocked.Decrement(ref InOpen); }
            if (c.Again && !c.Outage && (Interlocked.Read(ref stalls) != still || waiters > 0 || Paused || Shut)) { c.Outage = true; c.Rounds--; }   // we stood still for long, so it is not the fault of the study that the old PACS gave up
            lock (gate) c.Fetched = true; Turn(c); return true;
        }
        // Nothing more happens to the study by itself: fetch again, or ask whether everything has come
        void Turn(RelayCase c)
        {
            lock (gate) { if (!c.Fetched || c.Live > 0 || c.Closing != 0 || c.Closed) return; if (Off()) return; c.Closing = 1; }
            if (c.Again && (c.Rounds < Rounds || c.Outage)) { Interlocked.Add(ref Refetched, Left(c).Count); Queue(fetch, c, c.Outage ? 2 : Math.Min(60, 1 << c.Rounds)); return; }
            if (c.N(RelayCase.Sent) > 0) { c.Passes = 0; Queue(check, c, AskAfter[0]); } else if (!Once(c)) Close(c);
        }

        // ---- what comes from the old PACS
        [ThreadStatic] static Head head; [ThreadStatic] static int usual;
        static byte[] Bigger(byte[] b, int n, long need) { if (need > 0x7FFFFFC7L) throw new DmException("The image is too large to be held in memory"); byte[] x = Pool.Rent((int)Math.Min(0x7FFFFFC7L, Math.Max(need, 2L * n))); Buffer.BlockCopy(b, 0, x, 0, n); Pool.Return(b); return x; }
        string Catch(DicomLine w, Msg m, string ts, string from)
        {
            if (!Space()) { w.Data(null); return "Stopped"; } long kept = slot; byte[] b = null; Flood big = null; bool alone = false; string why = ""; try
            {
                byte[] top = Taker.TopOf(m.Cls, m.Sop, ts, from); int n = top.Length; b = Pool.Rent(Math.Max(usual, 60000)); Buffer.BlockCopy(top, 0, b, 0, n); Head h = head ?? (head = new Head());
                try
                {
                    w.Data(delegate(byte[] d, int at, int k)
                    {
                        if (why.Length > 0) return; try
                        {
                            if (big != null) { why = big.Add(d, at, k); return; } if (n + k + 16 > b.Length) b = Bigger(b, n, (long)n + k + 16); Buffer.BlockCopy(d, at, b, n, k); n += k; if (n < slot || alone) return;
                            // Too large to be held: it is sent on while it comes. Only when the tags themselves are that large it is held after all, one at a time
                            Kind g = ts == Assoc.Deflated ? Kind.CutOff : h.LoadPart(b, n); if (g == Kind.Ok) { big = new Flood(this, h, b, top.Length, n, m, ts); b = null; why = big.Open(); } else if (g != Kind.CutOff) why = "The image that came is not complete: " + h.Why; else { alone = true; while (!Monitor.TryEnter(huge, 200)) if (Off()) { alone = false; why = "Stopped"; return; } }
                        }
                        catch (DmException e) { why = e.Message; }
                    });
                }
                catch (Exception) { if (big != null) big.Broken(); throw; }
                CloneHooks.Hit("relay-came"); if (big != null) { if (why.Length == 0) why = big.Finish(); return why.Length == 0 ? "" : src.Refuse(big.Order, m.Sop, why); } if (why.Length > 0) return src.Refuse(null, m.Sop, why);
                Kind kind = h.Load(b, n); if (kind == Kind.Ok) kind = h.CheckEnd(null); if (kind != Kind.Ok) return src.Refuse(null, m.Sop, "The image that came is not complete: " + h.Why); if (h.Str(0x00080018) != m.Sop) return src.Refuse(null, m.Sop, "The image has another ID than the server said");
                Order o; RelayCase c; RelayImage x = Accept(h, m, out o, out c, out why); if (x == null) return why; usual = Math.Min(n + 4096, 16 << 20); x.L = new Loaded(); x.L.Hold(b, top.Length, n, h, m.Cls, m.Sop, ts); b = null; why = Change(h, x.L, x.Ch); if (why.Length > 0) { x.L.Free(); Lose(c, m.Sop, why); src.Arrived(o, m.Sop, m.Cls, n); return ""; }
                long real = Math.Min(kept, x.L.B.Length); Give(kept - real); kept = 0; x.Kept = real; if (alone) { lock (purse) mem += x.L.B.Length - real; x.Kept = x.L.B.Length; }
                if (!Pace.Take(n, delegate() { return Off(); })) { x.L.Free(); Give(x.Kept); return "Stopped"; } bool late; lock (gate) { late = c.Fetched; if (!late) { Set(c, m.Sop, RelayCase.Memory, null); c.Live++; c.Q.Enqueue(x); ready++; Monitor.Pulse(gate); } } if (late) { Set(c, m.Sop, 0, null); x.L.Free(); Give(x.Kept); return "This image was not asked for"; } src.Arrived(o, m.Sop, m.Cls, n); CloneHooks.Hit("relay-held"); return "";
            }
            finally { if (alone) Monitor.Exit(huge); if (b != null) Pool.Return(b); if (kept > 0) Give(kept); }
        }
        readonly object huge = new object();
        // Is this an image that we want, and may it be sent? null: no, and why is what the old PACS is told ("" = thank you)
        RelayImage Accept(Head h, Msg m, out Order o, out RelayCase c, out string why)
        {
            why = ""; c = null; string study = h.Str(0x0020000D); o = src.Of(study); if (o != null) lock (gate) cases.TryGetValue(study, out c); if (o == null || c == null) { why = "This image was not asked for"; return null; }
            byte had = Had(c, m.Sop); if (had != 0 || o.Have.ContainsKey(m.Sop)) { src.Arrived(o, m.Sop, m.Cls, 0); return null; } string sop = m.Sop;
            if (!o.Want.Exists(delegate(Picture p) { return p.Sop == sop; })) foreach (KeyValuePair<string, int> z in r.Claim(c.I, new string[] { sop })) { Keep(o, c, m, Twice(z.Value)); return null; }   // it has come to the old PACS after the list
            RelayImage x = new RelayImage(); x.C = c; x.Ae = plan.ToAe; x.P = new Picture(); x.P.Sop = sop; x.P.Cls = m.Cls; x.P.Series = h.Str(0x0020000E); x.P.Number = h.Str(0x00200013); x.P.Rows = Two(h, 0x00280010); x.P.Columns = Two(h, 0x00280011); x.P.Frames = h.Str(0x00280008);
            x.Ch = null; string pid = h.Str(0x00100020) ?? ""; if (pid.Trim() != c.S.PatientId.Trim()) r.Own(pid); if (plan.Changes)
            {
                List<Rule> l = new List<Rule>(); if (plan.Rules && Rules != null) l.AddRange(Rules); if (plan.Names || plan.ByClinic) { string name = h.Str(0x00080080), clinic; string no = places.Find(name, h.Str, out clinic); if (no.Length > 0) { Keep(o, c, m, no); return null; } if (plan.ByClinic) x.Ae = AeFor(clinic); if (plan.Names && clinic != name) l.Add(Rule.Make(0x00080080, "set", "", clinic)); }
                if (l.Count > 0) { string e; x.Ch = Editor.Plan(h, l, out e); if (e.Length > 0) { Keep(o, c, m, "The tags could not be changed on the way: " + e); return null; } if (ids && !MayJoin) { e = Joins(h, x.Ch); if (e.Length > 0) { Keep(o, c, m, e); return null; } } }
            }
            lock (badAe) if (badAe.Contains(x.Ae)) { Lose(c, sop, "The new PACS does not accept the AE title " + x.Ae); src.Arrived(o, sop, m.Cls, 0); return null; }
            lock (c) c.AeOf[sop] = x.Ae; Dictionary<string, Picture> there = List(c, x.Ae); Picture q; if (there.TryGetValue(sop, out q)) { string d = Differs(x.P, q); Set(c, sop, d.Length > 0 ? RelayCase.Held : RelayCase.There, d); src.Arrived(o, sop, m.Cls, 0); return null; }
            { string d = Apart(sop); if (d.Length > 0) { Keep(o, c, m, d); return null; } }
            // Two connections can bring the same image at the same time. Only the first of them has it
            lock (c) { if (!c.Now.ContainsKey(sop)) { c.Now[sop] = RelayCase.Memory; return x; } } src.Arrived(o, sop, m.Cls, 0); return null;
        }
        // Two patients never become one without a yes
        string Joins(Head h, List<Change> ch)
        {
            string id = h.Str(0x00100020).Trim(), to = id; foreach (Change q in ch) if (q.Tag == 0x00100020) to = (q.New ?? "").Trim(); if (to.Length == 0 && id.Length == 0) return "";
            string name = StudyList.Person(h.Str(0x00100010)), had = id.Length > 0 ? id : (name.Length > 0 ? name : "a patient") + " without an ID" + (h.Str(0x00102297).Length > 0 ? ", owner " + StudyList.Person(h.Str(0x00102297)) : "") + (h.Str(0x00100030).Length > 0 ? ", born " + h.Str(0x00100030) : "") + (name.Length > 0 ? "" : ", study " + h.Str(0x0020000D)); return r.Joins(had, id, to);
        }
        static string Two(Head h, uint t) { int i = h.Find(t); if (i < 0 || h.E[i].Len < 2) return ""; int p = h.E[i].Val; return (h.Big ? h.B[p] << 8 | h.B[p + 1] : h.B[p] | h.B[p + 1] << 8).ToString(); }
        void Keep(Order o, RelayCase c, Msg m, string why) { Set(c, m.Sop, RelayCase.Held, why); src.Arrived(o, m.Sop, m.Cls, 0); }
        static string Change(Head h, Loaded l, List<Change> ch)
        {
            if (ch == null || ch.Count == 0) return ""; if (h.Deflated) return "The image is compressed as a whole (deflate), so its tags cannot be changed on the way"; try { byte[] n = Editor.Build(h, ch); int k = h.DataStart; Buffer.BlockCopy(n, k, n, 0, n.Length - k); l.ReplaceHead(n, n.Length - k, Editor.BodyStart(h)); return ""; } catch (DmException e) { return "The tags could not be changed on the way: " + e.Message; }
        }

        // An image that is too large for the memory: it goes to the new PACS while it comes from the old one, on the same thread, so the slower of them decides
        sealed class Flood
        {
            const int Size = 2 << 20; readonly RelayJob J; readonly Head h; readonly byte[] b; readonly int start, n; readonly Msg m; readonly string ts; Assoc a; byte[] part; int k; long all, pix; bool drop, simple, frag, ended; long skip; int have; readonly byte[] hd = new byte[8]; Loaded l; RelayCase c; End e; RelayImage img; public Order Order;
            public Flood(RelayJob j, Head h, byte[] b, int start, int n, Msg m, string ts) { J = j; this.h = h; this.b = b; this.start = start; this.n = n; this.m = m; this.ts = ts; }
            // Follows the parts of a compressed image to the mark at its end
            bool Walk(byte[] d, int p, int c2) { while (c2 > 0 && !ended) { if (skip > 0) { int s = (int)Math.Min(skip, c2); p += s; c2 -= s; skip -= s; continue; } hd[have++] = d[p++]; c2--; if (have < 8) continue; have = 0; uint len = BitConverter.ToUInt32(hd, 4); if (hd[0] != 0xFE || hd[1] != 0xFF || hd[3] != 0xE0) return false; if (hd[2] == 0xDD) ended = true; else if (hd[2] == 0 && len != 0xFFFFFFFF) skip = len; else return false; } return true; }
            public string Open()
            {
                bool own = true; try
                {
                    if (h.Str(0x00080018) != m.Sop) return "The image has another ID than the server said"; string why; Order o; RelayImage x = J.Accept(h, m, out o, out c, out why); Order = o; img = x; if (x == null) { drop = why.Length == 0; return why; } frag = h.PixelLen == 0xFFFFFFFF; if (frag && !Walk(b, (int)h.PixelPos, n - (int)h.PixelPos)) return "The image data is damaged"; long after = n - h.PixelPos; pix = frag ? -1L : (long)h.PixelLen; all = after;
                    int odd = n - start & 1; byte last = b[n - 1]; l = new Loaded(); l.Hold(b, start, n - odd, h, m.Cls, m.Sop, ts); own = false; why = RelayJob.Change(h, l, x.Ch); if (why.Length > 0) { J.Lose(c, m.Sop, why); J.src.Arrived(Order, m.Sop, m.Cls, 0); drop = true; return ""; } part = Pool.Rent(Loaded.Front + Size + 16); if (odd == 1) part[Loaded.Front + k++] = last;
                    a = J.Line(x.Ae, l.Pair, out e); if (a == null) return "Stopped"; if (!a.Accepts(l.Pair)) { string plain = ts == Assoc.ExplicitVr && !frag ? l.Cls + "|" + Assoc.ImplicitVr : ""; if (plain.Length == 0 || !a.Accepts(plain) || !l.Simplify(true)) { J.Lose(c, m.Sop, Form(ts)); J.src.Arrived(Order, m.Sop, m.Cls, 0); drop = true; Cut(); return ""; } simple = true; }
                    if (J.Veil()) { Cut(); J.Set(c, m.Sop, 0, null); return "Stopped"; } lock (c) c.AeOf[m.Sop] = x.Ae; a.Begin(l); Interlocked.Increment(ref J.Streamed); return "";
                }
                catch (Exception x) { if (!Net(x)) throw; return Lost(x); } finally { if (own) Pool.Return(b); }
            }
            string Lost(Exception x) { Cut(); J.Set(c, m.Sop, 0, null); if (e != null) J.Trouble(e, x, false); c.Again = c.Outage = true; return "The connection to the new PACS was cut"; }
            public string Add(byte[] d, int at, int count)
            {
                if (drop) return ""; if (frag && !Walk(d, at, count)) { Cut(); J.Set(c, m.Sop, 0, null); return "The image data is damaged"; } all += count; try { while (count > 0) { if (k == Size) { a.Part(part, Loaded.Front, k, false, 0); k = 0; } int s = Math.Min(count, Size - k); Buffer.BlockCopy(d, at, part, Loaded.Front + k, s); k += s; at += s; count -= s; } return ""; } catch (Exception x) { if (!Net(x)) throw; return Lost(x); }
            }
            public string Finish()
            {
                if (drop) return ""; if (frag ? !ended : all < pix) { Cut(); J.Set(c, m.Sop, 0, null); return "The image that came is not complete"; } if (simple && all > pix + (pix & 1)) { Cut(); J.Lose(c, m.Sop, Form(ts)); J.src.Arrived(Order, m.Sop, m.Cls, 0); return ""; }
                try
                {
                    if ((k & 1) == 1) part[Loaded.Front + k++] = 0; a.Part(part, Loaded.Front, k, true, all); int id; string text; int st = a.Stored(out id, out text); a.Release(); Shut();
                    if (st == 0 || st >= 0xB000 && st < 0xC000) { J.Stored(c, m.Sop, all); J.src.Arrived(Order, m.Sop, m.Cls, all); J.Pace.Take(all, J.Off); return ""; } if (st == 0x0111) { J.Double(c, img); J.src.Arrived(Order, m.Sop, m.Cls, all); return ""; } if (st >= 0xA700 && st < 0xA800) { J.Full(Assoc.Text(st, text)); J.Set(c, m.Sop, 0, null); c.Again = c.Outage = true; return "The new PACS is out of space"; } J.Lose(c, m.Sop, Assoc.Text(st, text)); J.src.Arrived(Order, m.Sop, m.Cls, 0); return "";
                }
                catch (Exception x) { if (!Net(x)) throw; return Lost(x); }
            }
            void Shut() { if (a != null) { a.Dispose(); a = null; lock (J.gate) { J.OutOpen--; J.floodOpen--; } e.Seat.Leave(); } if (l != null) { l.Free(); l = null; } if (part != null) { Pool.Return(part); part = null; } }
            public void Broken() { Cut(); if (c != null && !drop) J.Set(c, m.Sop, 0, null); }
            public void Cut() { if (a != null) a.Abort(); Shut(); }
        }
        const string Dup = "The new PACS says that it already has an image with this ID (0111), but it is not in this study there. Nothing was replaced";
        static string Form(string ts) { return "The new PACS does not accept images in the form " + PicForm(ts) + ". The image was not changed or sent"; }
        internal static string PicForm(string ts) { switch (ts) { case "1.2.840.10008.1.2": case "1.2.840.10008.1.2.1": return "uncompressed (" + ts + ")"; case "1.2.840.10008.1.2.2": return "uncompressed, big endian (" + ts + ")"; case "1.2.840.10008.1.2.1.99": return "deflate (" + ts + ")"; case "1.2.840.10008.1.2.5": return "RLE (" + ts + ")"; case "1.2.840.10008.1.2.4.50": case "1.2.840.10008.1.2.4.51": return "JPEG (" + ts + ")"; case "1.2.840.10008.1.2.4.57": case "1.2.840.10008.1.2.4.70": return "JPEG lossless (" + ts + ")"; case "1.2.840.10008.1.2.4.80": case "1.2.840.10008.1.2.4.81": return "JPEG-LS (" + ts + ")"; case "1.2.840.10008.1.2.4.90": case "1.2.840.10008.1.2.4.91": return "JPEG 2000 (" + ts + ")"; default: return ts; } }

        // ---- sending
        static bool Net(Exception e) { return e is SocketException || e is IOException || e is ObjectDisposedException || e is System.Security.Authentication.AuthenticationException || e is Rejected; }
        void Trouble(End e, Exception x, bool connecting) { string why = Sender.Clean(x); lock (gate) { if (e.Down) return; if (!connecting && ++e.Fails < 4 && !Sender.TimedOut(x)) return; e.Down = true; e.Why = why; e.At = Mono.Now.AddSeconds(Math.Min(RetrySeconds, connecting && e.Fails < 3 ? 1 : RetrySeconds)); e.Fails++; } if (e.Fails < 4) return; if (e.Fails == 4 || e.Fails % 200 == 0) Log.Enqueue("warn|" + e.Host + ":" + e.Port + " does not answer: " + why + ". It is tried again every " + RetrySeconds + " seconds"); }
        // The new PACS was cut off while nothing waited to be sent. Nobody would try it again, and the fetching waits for it, so it is asked here
        void Knock()
        {
            foreach (End e in ends)
            {
                lock (gate) { if (!e.Down || e.Busy || Mono.Now < e.At || Paused || Shut || !e.Seat.Enter()) continue; e.Busy = true; } End x = e;
                ThreadPool.QueueUserWorkItem(delegate(object o) { bool up = false; string why = ""; try { string im = "1.2.840.10008.5.1.4.1.1.2|" + Assoc.ImplicitVr; using (Assoc a = new Assoc(x.Host, x.Port, plan.Tls, plan.Thumb, plan.Calling, plan.ToAe, new List<string>(new string[] { im }), 10000)) a.Release(); up = true; } catch (Rejected) { up = true; } catch (Exception q) { why = Sender.Clean(q); } finally { x.Seat.Leave(); } lock (gate) { x.Busy = false; if (up) { if (x.Down && x.Fails > 3) Log.Enqueue("info|" + x.Host + ":" + x.Port + " answers again"); x.Down = false; } else { x.Why = why; x.At = Mono.Now.AddSeconds(RetrySeconds); } Monitor.PulseAll(gate); } });
            }
        }
        void Works(End e) { if (e.Down || e.Fails > 0) lock (gate) { if (e.Down && e.Fails > 3) Log.Enqueue("info|" + e.Host + ":" + e.Port + " answers again"); e.Down = false; e.Fails = 0; Monitor.PulseAll(gate); } }
        // A connection to one of the servers of the new PACS. null = stopped. Waits while none of them answers
        Assoc Line(string ae, string pair, out End e) {
            Assoc a = null; e = null; DateTime since = Mono.Now; lock (gate) floodWait++; try { while (!Off()) { if (FloodMay(since)) { a = Connect(0, ae, pair, out e); if (a != null) { lock (gate) { floodOpen++; floodLast = true; } return a; } } Nap(50); } return null; } finally { lock (gate) floodWait--; }
        }
        Assoc Connect(int id, string ae, string first, out End e)
        {
            e = null; DateTime now = Mono.Now; lock (gate) { for (int i = 0; i < ends.Count && e == null; i++) { End x = ends[(id + i) % ends.Count]; if (!x.Down && (ends.Count == 1 || x.Seat.May)) e = x; } for (int i = 0; i < ends.Count && e == null; i++) { End x = ends[(id + i) % ends.Count]; if (!x.Down) e = x; } if (e == null) for (int i = 0; i < ends.Count; i++) { End x = ends[(id + i) % ends.Count]; if (x.Down && !x.Busy && now >= x.At) { e = x; x.Busy = true; break; } } if (e == null) return null; pairs.Add(first); }
            bool sits = false; List<string> p = new List<string>(); p.Add(first); if (first.EndsWith("|" + Assoc.ExplicitVr, StringComparison.Ordinal)) p.Add(first.Substring(0, first.IndexOf('|') + 1) + Assoc.ImplicitVr); lock (gate) foreach (string s in pairs) if (p.Count < 120) p.Add(s); try
            {
                if (!e.Seat.Enter()) return null; sits = true; Assoc a; int w = e.NoWindow ? 1 : Math.Max(1, Window), ms = Math.Min(plan.Timeout, 30) * 1000; try { a = new Assoc(e.Host, e.Port, plan.Tls, plan.Thumb, plan.Calling, ae, p, ms, w); if (w > 1) e.WindowOk = true; } catch (NoDicom x) { if (w == 1 || e.WindowOk || Sender.TimedOut(x.InnerException)) throw; a = new Assoc(e.Host, e.Port, plan.Tls, plan.Thumb, plan.Calling, ae, p, ms, 1); e.NoWindow = true; }
                a.Limit(plan.Timeout * 1000); a.Keep = true; lock (gate) { OutOpen++; goodAe.Add(ae); aeNo.Remove(ae); } if (e.Down) lock (gate) { if (e.Fails > 3) Log.Enqueue("info|" + e.Host + ":" + e.Port + " answers again"); e.Down = false; Monitor.PulseAll(gate); } sits = false; return a;
            }
            catch (Rejected x)
            {
                if (!x.Permanent) lock (gate) { outCap = Math.Max(1, OutOpen > 1 ? OutOpen - 1 : 1); outCapAt = now.AddSeconds(10); } else { bool give = false; lock (gate) { DateTime since; if (!aeNo.TryGetValue(ae, out since)) aeNo[ae] = since = now; give = x.Ae && !goodAe.Contains(ae) || (now - since).TotalSeconds > 60; } if (give) { if (!plan.ByClinic || ae == plan.ToAe) Halt("Nothing more is sent. " + x.Message.Replace("The PACS", "The new PACS")); else { lock (badAe) badAe.Add(ae); Log.Enqueue("error|The new PACS does not accept the AE title " + ae); } } } Nap(300); return null;
            }
            catch (Exception x) { if (!Net(x)) throw; Trouble(e, x, true); return null; }
            finally { if (sits) e.Seat.Leave(); e.Busy = false; }
        }
        void Full(string why) { if (full.Length == 0) Log.Enqueue("warn|" + why + ". It is tried again"); full = why; fullAt = Mono.Now.AddSeconds(Math.Min(60, RetrySeconds * 2)); }
        void Stored(RelayCase c, string sop, long size) { Set(c, sop, RelayCase.Sent, null); Interlocked.Increment(ref Passed); Interlocked.Add(ref Bytes, size); streak = 0; if (full.Length > 0) { full = ""; Log.Enqueue("info|The new PACS saves images again"); } CloneHooks.Hit("relay-stored"); }
        // The next image for a connection. Every connection stays with one study as long as it has images, because many PACS can only save one image at a time in a study
        RelayImage Take(ref RelayCase cur)
        {
            lock (gate)
            {
                if (later.Count > 0) { DateTime now = Mono.Now; for (int i = later.Count - 1; i >= 0; i--) if (later[i].After <= now) { later[i].C.Q.Enqueue(later[i]); ready++; later.RemoveAt(i); } }
                if (ready == 0 || full.Length > 0 && Mono.Now < fullAt) return null; if (cur != null && cur.Q.Count == 0) { cur.Lanes--; cur = null; } if (cur == null) { RelayCase best = null; foreach (RelayCase c in open) if (c.Q.Count > 0 && (best == null || c.Lanes < best.Lanes)) best = c; if (best == null) return null; cur = best; cur.Lanes++; } ready--; if (full.Length > 0) fullAt = Mono.Now.AddSeconds(Math.Min(60, RetrySeconds * 2)); return cur.Q.Dequeue();
            }
        }
        // The image leaves the memory
        void Drop(RelayImage x) { x.L.Free(); Give(x.Kept); RelayCase c = x.C; lock (gate) c.Live--; Turn(c); }
        void Back(RelayImage x, double seconds) { lock (gate) { if (seconds > 0) { x.After = Mono.Now.AddSeconds(seconds); later.Add(x); } else { x.C.Q.Enqueue(x); ready++; } Monitor.Pulse(gate); } }
        void Answer(RelayImage x, int st, string text)
        {
            string sop = x.L.Sop; long size = x.L.N - x.L.Start; if (st == 0 || st >= 0xB000 && st < 0xC000 ) { if (st >= 0xB000) Log.Enqueue("info|The new PACS saved " + sop + " with a remark (" + st.ToString("X4") + (text.Length > 0 ? ", " + text : "") + ")"); Stored(x.C, sop, size); Drop(x); return; }
            if (st == 0x0111) { Double(x.C, x); Drop(x); return; } string why = Assoc.Text(st, text).Replace("The PACS", "The new PACS"); if (st >= 0xA700 && st < 0xA800) { if (x.Mark != Passed && Passed > 0) x.Full++; x.Mark = Passed; if (x.Full < 20) { outFlow.Slow(clock.Elapsed.TotalSeconds); Full(why); Back(x, 1); return; } }
            else if (++x.Tries < (st == 0x0110 ? 5 : (st >= 0xC000 && st < 0xD000 || st < 0 ? 2 : 1))) { Back(x, 2 * x.Tries); return; } Lose(x.C, sop, why); Drop(x);
        }
        // The new PACS has an image with this ID. It can be the same one, that came between or whose answer was lost, so that is looked at before the study is closed. Nothing counts as moved here
        void Double(RelayCase c, RelayImage x) { lock (c) c.Dups[x.P.Sop] = x; Set(c, x.P.Sop, RelayCase.Sent, null); }
        // Nobody knows whether it was saved, so it is sent again. An image that cuts the connection every time while others get through is given up
        void Cut(RelayImage x, string why) { x.Maybe = true; if (x.Cuts == 0 || x.Mark != Passed) x.Cuts++; x.Mark = Passed; if (x.Cuts > 4) { Lose(x.C, x.L.Sop, "The connection is lost every time this image is sent: " + why); Drop(x); } else Back(x, x.Cuts > 1 ? 1 : 0); }
        // Anonymise was switched on just now. Asked before every image, because the loop that looks after the job can be late on a busy computer
        bool Veil() { if (Shared == null || Shared.Hiding == 0) return false; Halt(Veiled); return true; }
        void Send(int id)
        {
            Assoc a = null; End e = null; RelayCase cur = null; List<KeyValuePair<int, RelayImage>> outs = new List<KeyValuePair<int, RelayImage>>(); RelayImage x = null;
            Action<bool> close = delegate(bool nice) { if (a == null) return; if (nice) a.Release(); else a.Abort(); a = null; lock (gate) OutOpen--; e.Seat.Leave(); };
            Action answer = delegate() { int no; string text; int st = a.Stored(out no, out text), k = outs.FindIndex(delegate(KeyValuePair<int, RelayImage> f) { return f.Key == no; }); if (k < 0) throw new IOException("The new PACS answered about an image that was not sent"); RelayImage y = outs[k].Value; outs.RemoveAt(k); if (e.Fails > 0) lock (gate) e.Fails = 0; CloneHooks.Hit("relay-answered"); Answer(y, st, text); };
            Action<Exception> broken = delegate(Exception ex) { close(false); string why = Sender.Clean(ex); KeyValuePair<int, RelayImage>[] l = outs.ToArray(); outs.Clear(); foreach (KeyValuePair<int, RelayImage> f in l) Cut(f.Value, why); if (e != null) Trouble(e, ex, false); };
            try
            {
                while (true)
                {
                    x = null; bool rest = Fatal.Length > 0 || Stop || id >= Math.Min(Mine, Math.Min(outFlow.Target, outCap)) || (a == null ? !AnySeat() : Over(e)); if (!rest) x = Take(ref cur);
                    if (x == null)
                    {
                        if (outs.Count > 0) { try { answer(); } catch (Exception ex) { if (!Net(ex)) throw; broken(ex); } continue; } if (cur != null && rest) { lock (gate) cur.Lanes--; cur = null; } if (Off() || ended) return;
                        if (a != null && (id >= Mine || Over(e) || (Mono.Now - a.Used).TotalSeconds > 8)) close(true); lock (gate) if (ready == 0 || rest) Monitor.Wait(gate, rest ? 100 : 30); else Monitor.Wait(gate, 5); continue;
                    }
                    bool sending = false; try
                    {
                        string pair = x.L.Pair; if (a != null && (a.Called != x.Ae || !a.Asked(pair))) { while (outs.Count > 0) answer(); close(true); } if (a != null && outs.Count == 0 && a.Gone) close(false);
                        if (a == null) { a = Connect(id, x.Ae, pair, out e); if (a != null) lock (gate) floodLast = false; if (a == null) { bool dead; lock (badAe) dead = badAe.Contains(x.Ae); if (dead) { Lose(x.C, x.L.Sop, "The new PACS does not accept the AE title " + x.Ae); Drop(x); } else { Back(x, 0); Nap(150); } x = null; continue; } }
                        if (!a.Accepts(pair)) { string plain = x.L.Ts == Assoc.ExplicitVr ? x.L.Cls + "|" + Assoc.ImplicitVr : ""; if (plain.Length == 0 || !a.Accepts(plain) || !x.L.Simplify()) { Lose(x.C, x.L.Sop, Form(x.L.Ts)); Drop(x); x = null; continue; } }   // the pixels are the same, only the tags are written in another way
                        int max = x.Cuts > 0 ? 1 : a.Window; while (outs.Count > 0 && (outs.Count >= max || a.Ready)) answer(); if (Veil()) { Back(x, 0); x = null; continue; } string bar = Aparts ? Apart(x.L.Sop) : ""; if (bar.Length > 0) { Set(x.C, x.L.Sop, RelayCase.Held, bar); Drop(x); x = null; continue; } sending = true; int no = a.Store(x.L); outs.Add(new KeyValuePair<int, RelayImage>(no, x)); x = null; sending = false; CloneHooks.Hit("relay-sent"); if (max == 1) answer();
                    }
                    catch (Exception ex) { if (!Net(ex)) { if (x != null) { Lose(x.C, x.L.Sop, "The image could not be sent: " + ex.Message); Drop(x); x = null; } close(false); KeyValuePair<int, RelayImage>[] l = outs.ToArray(); outs.Clear(); foreach (KeyValuePair<int, RelayImage> f in l) Cut(f.Value, "The connection was closed"); continue; } if (x != null) { if (sending) outs.Add(new KeyValuePair<int, RelayImage>(-1, x)); else Back(x, 0); x = null; } broken(ex); }
                }
            }
            finally { try { while (a != null && outs.Count > 0) answer(); } catch (Exception) { } close(true); }
        }

        // ---- straight between the servers: the old PACS is asked to send, and the new one whether it has come
        void Push(RelayCase c)
        {
            // The whole study is only asked for when nothing at all is held here. The old PACS can have more images than it lists, and one of those may be held
            List<Picture> left = Left(c); bool held = c.N(RelayCase.Held) > 0 || Aparts, whole = !held && (left.Count == 0 || c.Rounds == 0 && left.Count == c.O.Want.Count || !c.O.Counted && c.SentN < 0); if (left.Count == 0 && !whole) { if (c.Fault.Length > 0) lock (c) left = c.O.Want.FindAll(delegate(Picture p) { byte b; return c.Now.TryGetValue(p.Sop, out b) && b == RelayCase.Proven; }); if (left.Count == 0) { c.Rounds = Math.Max(c.Rounds, 3); c.Outage = false; lock (gate) c.Fetched = true; Turn(c); return; } } int had = -1; Func<bool> alive = delegate() { try { int n = Ask<int>(plan.ToAe, delegate(Fetcher f) { return f.Has(c.S.Uid, new string[0], false).Count; }); bool more = n > had; had = n; return more; } catch (DmException) { return false; } }; string why = "";
            try
            {
                List<List<Picture>> groups = new List<List<Picture>>(); if (whole) { groups.Add(null); c.SentN = -1; c.WholeBad = c.Extra = 0; } else foreach (IGrouping<string, Picture> g in left.GroupBy(delegate(Picture p) { return p.Series; })) { List<Picture> l = g.ToList(); for (int i = 0; i < l.Count; i += 50) groups.Add(l.GetRange(i, Math.Min(50, l.Count - i))); }
                foreach (List<Picture> g in groups)
                {
                    if (Off()) return; if (!Pace.Take(0, Off)) return; int told = 0; Msg m = src.Push(c.S.Uid, g, plan.ToAe, alive, delegate(Msg q) { if (q.Good > told) { Interlocked.Add(ref src.Files, q.Good - told); told = q.Good; } }); if (m == null) return; if (m.Status == 0xA801) { Halt("The old PACS does not know the new one. IT must add it to the old PACS: AE title " + plan.ToAe + ", address " + plan.Hosts.Replace(":", " port ")); return; } bool bad = m.Bad > 0 || m.Status != 0 && !(m.Status == 0xB000 && m.Bad == 0); if (g == null) { c.SentN = Math.Max(m.Good, told > 0 ? told : -1); c.WholeBad = m.Bad > 0 ? m.Bad : (bad ? 1 : 0); } else if (m.Good > g.Count) c.O.Error = "The old PACS sent " + m.Good + " images when it was asked for " + g.Count + ", so nobody knows which ones"; if (bad) why = "The old PACS could not send " + (m.Bad > 0 ? m.Bad + (m.Bad == 1 ? " image" : " images") : "the images") + " to the new one (status " + (m.Status < 0 ? "missing" : m.Status.ToString("X4")) + (m.Text.Length > 0 ? ", " + m.Text : "") + ")"; if (m.Good > told) Interlocked.Add(ref src.Files, m.Good - told);
                }
            }
            catch (ServerAway e) { if (Away(e)) c.Outage = true; else c.Rounds++; why = e.Message; }
            CloneHooks.Hit("relay-pushed"); c.Last = c.Fault = why; foreach (Picture p in left) { lock (c) c.AeOf[p.Sop] = plan.ToAe; if (Had(c, p.Sop) == 0) Set(c, p.Sop, RelayCase.Sent, null); } c.Rounds++; lock (gate) c.Fetched = true; Turn(c);
        }
        // Every image in the list has come, but the old PACS could not send something. Is it asked once more?
        bool Once(RelayCase c) { if (!plan.Straight || c.O == null || c.Error.Length > 0 || c.Fault.Length == 0 && c.Extra == 0 || c.Rounds >= 3 && !c.Outage) return false; Queue(fetch, c, c.Outage ? 2 : 1); return true; }
        // Straight between the servers no image is seen here, so a study is complete only when everything that the old PACS says fits with what the new one has. "" = it does
        string Doubt(RelayCase c, int have)
        {
            if (!plan.Straight || c.O == null) return ""; if (c.O.Error.Length > 0) return c.O.Error; if (!c.O.Listed) return "The old PACS did not list all images of the study" + (c.S.Images > 0 ? " (" + c.O.Want.Count + " of " + c.S.Images + ")" : "") + (c.Fault.Length > 0 ? ". " + c.Fault : ", so nobody knows whether all have come"); if (c.Fault.Length > 0) return c.Fault + ". Every image in its list is in the new PACS. To know whether there are more, copy the study through this computer";
            if (c.Extra > 0) return "The old PACS says that " + c.Extra + (c.Extra == 1 ? " image" : " images") + " could not be sent, but not which. " + (c.Extra == 1 ? "It is" : "They are") + " not in its list of images"; if (c.SentN > have) return "The old PACS says that it sent " + c.SentN + " images, but the new one is only known to have " + have; if (!c.O.Counted && c.SentN < 0) return "The old PACS does not say how many images the study has" + (c.N(RelayCase.Held) > 0 || Aparts ? ". Images are held on this computer, so it was only asked for the images in its list. Copy the study through this computer" : ", so nobody knows whether all have come"); return "";
        }

        // ---- files
        volatile string diskAway = "";
        void Disk() { if (plan.Files && !Win.Exists(plan.Folder)) { if (diskAway.Length == 0) Log.Enqueue("warn|The folder cannot be reached: " + plan.Folder + ". Continues when it is back"); diskAway = plan.Folder; } else if (diskAway.Length > 0) { diskAway = ""; Win.ForgetFolders(); Log.Enqueue("info|The folder is back: " + plan.Folder); } }
        // What was left of files that were not complete when the program was stopped
        static void Sweep(string dir) { List<string> l = new List<string>(); long old = DateTime.Now.AddHours(-1).ToFileTime(); Win.List(dir, delegate(FindData d) { if (d.Name.EndsWith(".dmtmp", StringComparison.Ordinal) && ((long)d.WtHigh << 32 | d.WtLow) < old) l.Add(d.Name); }); foreach (string n in l) Win.Delete(Win.Join(dir, n)); }
        // The folders and the names are the choices of Sort. A number, or the name that a file has, does not exist here: then the name is the image ID
        SortPlan sort; bool byPlace; readonly ConcurrentDictionary<string, SortPlan> sorts = new ConcurrentDictionary<string, SortPlan>(StringComparer.Ordinal);
        void Shelves()
        {
            string[] l = SortPlan.Split(plan.Levels), n = plan.FileName.IndexOf(':') >= 0 ? SortPlan.Split(plan.FileName.Substring(plan.FileName.IndexOf(':') + 1)) : new string[0]; bool own = n.Length > 0 && Array.IndexOf(n, "Number") < 0 && SortPlan.GoodName(plan.FileName); sort = new SortPlan(l, own ? plan.FileName : "sop"); sort.Ae = places.Ae; sort.DefaultAe = plan.ToAe; sort.Tidy = true; byPlace = l.Concat(own ? n : new string[0]).Any(delegate(string x) { return x == "Clinic" || x == "AE title"; }); sort.Learn(r.Patients());
        }
        string FileOf(Head h)
        {
            SortPlan p = sort; Tagged t = new Tagged(); t.H = h; if (byPlace)
            {
                string name = (h.Str(0x00080080) ?? "").Trim(), clinic, no = places.Find(name, h.Str, out clinic); if (no.Length > 0) throw new DmException(no); string key = name + "\n" + clinic; if (!sorts.TryGetValue(key, out p)) { Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal); d[name] = clinic; sorts[key] = p = sort.With(d); }
            }
            string f = p.Folder(t, 0); return (f.Length == 0 ? "" : f + "\\") + p.FileName(t, "", 0, 0);
        }
        void Saved(Order o, Got g) { RelayCase c; lock (gate) cases.TryGetValue(g.Study, out c); if (c == null) throw new DmException("This image was not asked for"); foreach (KeyValuePair<string, int> z in r.Claim(c.I, new string[] { g.Sop })) throw new DmException(Twice(z.Value)); lock (c) c.Files[g.Sop] = g; Set(c, g.Sop, RelayCase.Sent, null); Interlocked.Increment(ref Passed); Interlocked.Add(ref Bytes, g.Size); streak = 0; CloneHooks.Hit("relay-file"); }
        [ThreadStatic] static Tray tray;
        void ReadBack(RelayCase c)
        {
            List<Got> l; lock (c) l = c.Files.Values.ToList(); foreach (Got g in l) { if (Off()) return; if (Had(c, g.Sop) != RelayCase.Sent) continue; string p = Win.Join(plan.Folder, g.Path); bool same = false; string why = ""; try { same = CloneJob.SumOf(p, tray ?? (tray = new Tray())).Equals(g.Sum); } catch (DmException e) { why = e.Message; if (!Win.Exists(plan.Folder)) { Disk(); Queue(check, c, 2); return; } } if (same) { Set(c, g.Sop, RelayCase.Proven, null); continue; } Win.Delete(p); lock (c) c.Files.Remove(g.Sop); Set(c, g.Sop, 0, null); lock (c) c.Why[g.Sop] = "The file was not the same when it was read back" + (why.Length > 0 ? ": " + why : ""); c.Again = true; }
            if (c.Again && c.Rounds < Rounds) { c.Rounds++; Queue(fetch, c, 1); return; } Close(c);
        }

        // ---- proof
        bool Check(int id)
        {
            RelayCase c; lock (gate) { c = Pull(check); if (c == null) return false; } if (plan.Files) { c.Again = false; ReadBack(c); return true; }
            try
            {
                List<IGrouping<string, string>> by; lock (c) by = c.Now.Where(delegate(KeyValuePair<string, byte> x) { return x.Value == RelayCase.Sent; }).Select(delegate(KeyValuePair<string, byte> x) { return x.Key; }).GroupBy(delegate(string s) { return c.AeOf[s]; }).ToList(); int gone = 0;
                foreach (IGrouping<string, string> g in by) { List<string> l = g.ToList(); HashSet<string> have = Ask<HashSet<string>>(g.Key, delegate(Fetcher f) { return f.Has(c.S.Uid, l, false); }); Dictionary<string, Picture> now = null; foreach (string s in l)
                    {
                        if (!have.Contains(s)) { gone++; continue; } RelayImage x; lock (c) c.Dups.TryGetValue(s, out x); if (x == null) { Set(c, s, RelayCase.Proven, null); continue; }
                        if (now == null) { lock (c.At) c.At.Remove(g.Key); now = List(c, g.Key); } Picture q; string d = now.TryGetValue(s, out q) ? Differs(x.P, q) : ""; Set(c, s, d.Length > 0 ? RelayCase.Held : (x.Maybe ? RelayCase.Proven : RelayCase.There), d);
                    }
                }
                CloneHooks.Hit("relay-checked"); if (gone == 0) { if (!Once(c)) Close(c); return true; } lock (c) if (c.Passes >= 2 && c.Now.All(delegate(KeyValuePair<string, byte> x) { return x.Value != RelayCase.Sent || c.Dups.ContainsKey(x.Key); })) c.Passes = AskAfter.Length; if (++c.Passes < AskAfter.Length && !(c.Outage && plan.Straight)) { Queue(check, c, AskAfter[c.Passes]); return true; }
                if (plan.Straight && c.WholeBad > 0) { c.Extra = Math.Max(0, c.WholeBad - gone); c.WholeBad = 0; } if (plan.Straight && (c.Rounds < 3 || c.Outage)) { c.Again = false; Again(c, c.Last); Queue(fetch, c, c.Outage ? 2 : 1); return true; }
                string[] lost; HashSet<string> dups; lock (c) { lost = c.Now.Where(delegate(KeyValuePair<string, byte> x) { return x.Value == RelayCase.Sent; }).Select(delegate(KeyValuePair<string, byte> x) { return x.Key; }).ToArray(); dups = new HashSet<string>(c.Dups.Keys, StringComparer.Ordinal); }
                foreach (string s in lost) if (dups.Contains(s)) Set(c, s, RelayCase.Held, Dup); else Lose(c, s, plan.Straight ? (c.Last.Length > 0 ? c.Last : "The old PACS says that it has sent the image, but the new one does not have it") : "The new PACS said yes, but it does not have the image"); Close(c);
            }
            catch (DmException e) { c.Error = "The new PACS cannot tell what it has, so nothing is proven: " + e.Message; Close(c); }
            return true;
        }
        void Again(RelayCase c, string why) { lock (c) foreach (string s in c.Now.Where(delegate(KeyValuePair<string, byte> x) { return x.Value == RelayCase.Sent; }).Select(delegate(KeyValuePair<string, byte> x) { return x.Key; }).ToArray()) { c.Now.Remove(s); if (why.Length > 0) c.Why[s] = why; Interlocked.Decrement(ref Done); } }
        // The end of a study, whatever it became
        void Close(RelayCase c)
        {
            lock (gate) { if (c.Closed) return; c.Closed = true; }
            List<RelayTrouble> l = new List<RelayTrouble>(); int ok = 0, held = 0, bad = 0, before = 0; HashSet<string> all = new HashSet<string>(StringComparer.Ordinal); if (c.O != null) foreach (Picture p in c.O.Want) all.Add(p.Sop); lock (c) { foreach (string s in c.Now.Keys) all.Add(s); foreach (string s in c.Why.Keys) all.Add(s); }
            foreach (string s in all) { byte b = Had(c, s); if (b == RelayCase.Proven || b == RelayCase.There) { ok++; if (b == RelayCase.There) before++; continue; } RelayTrouble t = new RelayTrouble(); t.Sop = s; string w; lock (c) t.Why = c.Why.TryGetValue(s, out w) ? w : (c.Error.Length > 0 ? c.Error : (c.Last.Length > 0 ? c.Last : "It did not come from the old PACS")); t.Held = b == RelayCase.Held; if (t.Held) held++; else { bad++; if (b != RelayCase.Bad) Set(c, s, RelayCase.Bad, t.Why); } l.Add(t); }
            string why = c.Error; if (why.Length == 0 && bad == 0 && c.Last.Length > 0 && (c.Again && held == 0 || c.Short)) why = c.Last; if (why.Length == 0 && bad == 0) why = Doubt(c, ok); bool part = why.Length > 0 || bad > 0; if (why.Length == 0 && l.Count > 0) { RelayTrouble first = l.Find(delegate(RelayTrouble t) { return !t.Held; }) ?? l[0]; why = l.Count == 1 ? first.Why : l.Count + " of " + all.Count + " images: " + first.Why; } if (!part && held == 0 && ok < all.Count) part = true;
            bool old = !part && held == 0 && ok > 0 && before == ok; r.Finish(c.I, part ? RelayState.Failed : (held > 0 ? RelayState.Held : (old ? RelayState.There : RelayState.Done)), ok, why, l); if (old) Interlocked.Increment(ref StudiesThere); Interlocked.Add(ref Total, all.Count - c.Counted); if (part) Interlocked.Increment(ref StudiesBad); else if (held > 0) Interlocked.Increment(ref StudiesHeld); else Interlocked.Increment(ref StudiesDone); if (part || held > 0) Log.Enqueue((part ? "error" : "warn") + "|Study from " + r.DateOf(c.I) + ", patient " + c.S.PatientId + ": " + why); CloneHooks.Hit("relay-closed");
            lock (gate) { open.Remove(c); cases.Remove(c.S.Uid); Monitor.PulseAll(gate); }
        }

        // Some studies that are as different as possible and not too large
        int[] Pick(int n)
        {
            HashSet<string> had = new HashSet<string>(); List<int> l = new List<int>(); int[] todo = this.todo.OrderBy(delegate(int i) { return r.Alike(i) ? 1 : 0; }).ToArray(); foreach (int max in new int[] { 300, int.MaxValue }) foreach (int i in todo) { if (l.Count >= n) break; if (r.Images(i) > max || l.Contains(i)) continue; if (had.Add(r.Modality(i) + "|" + r.Clinic(i))) l.Add(i); } foreach (int i in todo) { if (l.Count >= n) break; if (r.Images(i) <= 300 && !l.Contains(i)) l.Add(i); } foreach (int i in todo) { if (l.Count >= n) break; if (!l.Contains(i)) l.Add(i); } return l.ToArray();
        }
        // The same text means the same places, the same changes on the way and the same names of files
        public string Print()
        {
            Key k = Key.New(); k.Add(plan.Key + "|" + plan.Way + "|" + plan.Names + plan.Rules + plan.ByClinic); if (plan.Files) k.Add(plan.Levels + "|" + plan.FileName); if (plan.Changes || plan.Files) places.Print(ref k);
            if (plan.Changes && plan.Rules && Rules != null) foreach (Rule q in Rules) { k.Add(q.Tag + "|" + q.How + "|" + q.Find + "|" + q.Value + "|" + q.From + "|" + q.IfTag + "|" + q.IfHow + "|" + q.IfText + "|" + q.Set); if (q.Map != null) foreach (string s in q.Map.Keys.OrderBy(delegate(string x) { return x; }, StringComparer.Ordinal)) k.Add(s + "=" + q.Map[s]); } return k.ToString();
        }
        protected override void Run() { r.DropRun(); try { Work(); } finally { foreach (End e in ends) if (e.Seat != null) e.Seat.Quit(); r.DropRun(); } }
        void Work()
        {
            string no, wrong = plan.Wrong(); if (wrong.Length > 0) throw new DmException(wrong); if (r.Problem.Length > 0) throw new DmException(r.Problem); if (!r.Listed) throw new DmException("Read the list of studies first"); no = Hidden(Shared, Home); if (no.Length > 0) throw new DmException(no); no = News(); if (no.Length > 0) throw new DmException("Nothing is copied. " + no); if (plan.Straight && (plan.Names || plan.Rules || plan.ByClinic)) Log.Enqueue("info|Straight between the servers nothing can be changed on the way");
            Now = "Preparing"; ReadHolds(); if (Stop) return; r.LoadOwners(); if (plan.Files) Shelves(); ids = plan.Changes && plan.Rules && Rules != null && Rules.Exists(delegate(Rule q) { return q.Tag == 0x00100020; }); if (ids && !MayJoin) r.LoadPatients(); if (Trial > 0) todo = Pick(Trial); if (todo.Length > 0) r.SaveRun(todo, Trial, MayJoin, Print()); if (plan.Oldest && Trial == 0) Array.Reverse(todo); Tried.AddRange(Trial > 0 ? todo : new int[0]); Studies = todo.Length; long sum = 0; foreach (int i in todo) sum += r.Images(i); Total = sum; if (todo.Length == 0) return;
            long ram = Ram(); most = MemoryMost > 0 ? MemoryMost : Math.Min(1L << 30, Math.Max(256L << 20, ram / 8)); slot = Math.Max(1 << 20, most / 16); ThreadPool.SetMinThreads(64, 64); foreach (KeyValuePair<string, int> e in plan.Files ? new List<KeyValuePair<string, int>>() : plan.Ends) { End x = new End(); x.Host = e.Key; x.Port = e.Value; x.Nr = ends.Count; ends.Add(x); } if (plan.Straight) ends.Clear(); foreach (End e in ends) e.Seat = Seats.Join(e.Host, e.Port, "PACS to PACS", plan.ToConnections, true); Sit();
            int inMost = plan.From.Connections > 0 ? plan.From.Connections : 16, outMost = plan.ToConnections > 0 ? plan.ToConnections : 32; inFlow = new Flow(plan.From.Connections > 0 ? inMost : 4, plan.From.Connections > 0 ? inMost : 1, inMost); outFlow = new Flow(plan.ToConnections > 0 ? outMost : 6, plan.ToConnections > 0 ? outMost : 1, outMost); if (plan.Files || plan.Straight) outMost = 0; int look0 = 6, checks = 8; maxOpen = inMost + 24; if (plan.Files) Win.MakeDir(plan.Folder);
            using (src = new Fetcher(plan.From, Off))
            {
                src.More = true; src.Pace = Pace; src.Waits = delegate() { return waiters > 0 || Paused; }; if (plan.Files) { src.Adopt = true; src.Place = FileOf; src.Saved = Saved; src.Room = delegate(long n) { Veil(); while (!Off()) { long f = Win.Free(plan.Folder); if (!Paused && !Shut && (f < 0 || f - n > Math.Max(TestHooks.DiskFloor, 1 << 20))) return true; if (!Paused && !Shut) InWait = "The disk is almost full. Continues when there is room."; Nap(200); } return false; }; src.Begin(plan.Folder); Sweep(Win.Join(plan.Folder, ".in")); } else if (!plan.Straight) { src.Into = Catch; src.Begin(""); }
                List<Thread> th = new List<Thread>(); Action<Action> go = delegate(Action w) { Thread t = new Thread(delegate() { try { w(); } catch (Exception e) { Log.Enqueue("error|" + e); Halt("An error in the program: " + e.Message); } }, 512 * 1024); t.IsBackground = true; th.Add(t); t.Start(); }; List<Thread> steps = new List<Thread>();
                for (int i = 0; i < look0; i++) go(delegate() { Loop(Look, 0); }); for (int i = 0; i < checks; i++) go(delegate() { Loop(Check, 0); }); for (int i = 0; i < inMost; i++) { int k = i; go(delegate() { Loop(Fetch, k); }); } for (int i = 0; i < outMost; i++) { int k = i; go(delegate() { Send(k); }); }
                double save = 0, disk = 0; long lastW = 0; while (th.Exists(delegate(Thread t) { return t.IsAlive; }))
                {
                    Thread.Sleep(50); Sit(); double s = clock.Elapsed.TotalSeconds; lock (gate) { if (Finished) ended = true; if (Finished || Off()) Monitor.PulseAll(gate); if (srcCap < int.MaxValue && Mono.Now > srcCapAt) { srcCap++; srcCapAt = Mono.Now.AddSeconds(10); if (srcCap >= inMost) srcCap = int.MaxValue; } if (outCap < int.MaxValue && Mono.Now > outCapAt) { outCap++; outCapAt = Mono.Now.AddSeconds(5); if (outCap >= outMost) outCap = int.MaxValue; } }
                    if (Off()) { lock (purse) Monitor.PulseAll(purse); continue; } if (Shared != null && Shared.Hiding > 0) { Halt(Veiled); continue; } Probe(); if (Interlocked.Read(ref ready) == 0) Knock(); bool wait = waiters > 0; bool busy; lock (gate) busy = fetch.Count > 0; string t; while (src.Log.TryDequeue(out t)) Log.Enqueue(t);
                    inFlow.Tick(s, InBytes + 1e5 * InFiles, InFiles, !wait && !Paused && busy && srcAway.Length == 0 && Pace.PerSecond <= 0 && InOpen >= inFlow.Target); outFlow.Tick(s, Interlocked.Read(ref Bytes) + 1e5 * Interlocked.Read(ref Passed), Interlocked.Read(ref Passed), !Paused && full.Length == 0 && !DownAll() && Interlocked.Read(ref ready) > OutOpen && OutOpen >= outFlow.Target);
                    if (s - disk > 2) { disk = s; if (plan.Files) Disk(); } if (s - save > 1) { save = s; if (!plan.Files && Sql != null && Sql.GotHolds) { Halt("Another computer has held or corrected images in the open DICOM folder, and the program must read that first. Nothing more is copied. Start again in a moment"); continue; } string n0 = News(); if (n0 != news) { news = n0; if (n0.Length > 0) Log.Enqueue("info|Waiting: " + n0); } src.Tidy(srcCap < int.MaxValue ? 0.5 : 3); List<Fetcher> al; lock (asks) al = new List<Fetcher>(asks.Values); foreach (Fetcher f in al) f.Tidy(outCap < int.MaxValue || Mono.Now < tight ? 0 : 3); r.Flush(); if (r.Problem.Length > 0) { Halt(r.Problem); continue; } } if (s - lastW * 0.2 > 0) { lastW = (long)(s * 5) + 1; Say(); In.Add(Paused || Shut, InFiles, InBytes); Out.Add(Paused || Shut, Interlocked.Read(ref Passed), Interlocked.Read(ref Bytes)); }
                }
                string z; while (src.Log.TryDequeue(out z)) Log.Enqueue(z);
            }
            foreach (Fetcher f in asks.Values) f.Dispose(); foreach (RelayCase c in open) foreach (RelayImage x in c.Q) x.L.Free(); foreach (RelayImage x in later) x.L.Free(); Pool.Clear(); Wait = InWait = OutWait = ""; r.Save(); if (Fatal.Length > 0) throw new DmException(Fatal); if (!Stop && Trial == 0 && StudiesDone > 0) Recount();
        }
        // The last question: do the studies still have as many images? Something else may have moved an image to another study meanwhile
        void Recount()
        {
            Now = "Counting once more"; Dictionary<string, int> parts = new Dictionary<string, int>(); Dictionary<int, int> want = new Dictionary<int, int>(); foreach (int i in todo) if (r.State(i) == RelayState.Done || r.State(i) == RelayState.There) { want[i] = r.There(i); parts[RelayRead.PartOf(r.Date(i))] = 1; } int lost = 0; Grown(parts, want); if (plan.Files || plan.PerClinic || Stop) return;
            try { using (Fetcher f = new Fetcher(plan.Target(plan.ToAe, 0), delegate() { return Stop; })) f.Studies(delegate(PacsStudy s) { int i = r.Of(s.Uid), n; if (i < 0 || s.Images == 0 || !want.TryGetValue(i, out n) || s.Images >= n) return; lost++; List<RelayTrouble> l = r.Troubles(i); r.Finish(i, RelayState.Failed, s.Images, "The new PACS had all images, but has fewer now", l); Log.Enqueue("error|Study from " + r.DateOf(i) + ", patient " + r.PatientId(i) + ": the new PACS had " + n + " images and has " + s.Images + " now"); StudiesDone--; StudiesBad++; }, null, delegate(string p) { return !parts.ContainsKey(p); }, null, null); }
            catch (ServerAway e) { Log.Enqueue("warn|The new PACS could not be asked once more at the end: " + e.Message); } catch (DmException e) { Log.Enqueue("warn|The new PACS could not be asked once more at the end: " + e.Message); } r.Save(); Now = "";
        }
        // Images that came to the old PACS while their study was moved. The study is chosen again
        void Grown(Dictionary<string, int> parts, Dictionary<int, int> want)
        {
            int n = 0; try { using (Fetcher f = new Fetcher(plan.From, delegate() { return Stop; })) f.Studies(delegate(PacsStudy s) { int i = r.Of(s.Uid), k; if (i < 0 || !want.TryGetValue(i, out k) || s.Images <= Math.Max(k, r.Images(i))) return; s = r.Study(i, s.Images); r.Add(s); want.Remove(i); n++; StudiesDone--; StudiesBad++; }, null, delegate(string p) { return !parts.ContainsKey(p); }, null, null); }
            catch (ServerAway e) { Log.Enqueue("warn|The old PACS could not be asked once more at the end: " + e.Message); } catch (DmException e) { Log.Enqueue("warn|The old PACS could not be asked once more at the end: " + e.Message); } if (n > 0) Log.Enqueue("warn|" + n + (n == 1 ? " study has" : " studies have") + " got more images in the old PACS meanwhile. Copy again to get them"); r.Flush();
        }
        void Say()
        {
            string a = "", b = ""; if (news.Length > 0) a = news.TrimEnd('.') + ". Continues by itself."; else if (Shut) a = "Outside the hours that are set. Continues by itself."; else if (Pace.Why.Length > 0) a = Pace.Why; else if (srcAway.Length > 0) a = "The old PACS does not answer: " + srcAway + ". Tried again every " + RetrySeconds + " seconds."; else if (diskAway.Length > 0) a = "The folder cannot be reached. Continues when it is back."; else if (InWait.StartsWith("The disk", StringComparison.Ordinal) && Win.Free(plan.Folder) < TestHooks.DiskFloor) a = InWait;
            if (full.Length > 0) b = "The new PACS is out of space. Tried again every minute."; else if (ends.Count > 0 && DownAll()) b = "The new PACS does not answer: " + ends[0].Why + ". Tried again every " + RetrySeconds + " seconds."; else if (askAway.Length > 0) b = "The new PACS does not answer: " + askAway + ". Tried again."; InWait = a; OutWait = b; Wait = a.Length > 0 ? a : b; Now = "";
        }
        [DllImport("kernel32")] static extern bool GetPhysicallyInstalledSystemMemory(out long kb); static long Ram() { long k; try { if (GetPhysicallyInstalledSystemMemory(out k)) return IntPtr.Size == 4 ? 1L << 30 : k << 10; } catch (Exception) { } return 4L << 30; }
    }
}
