namespace Dm
{
    // ---- settings that are read from a file at every start. The file is on a disk, in a shared folder or at an https address.
    // The file is data. It is read with a parser of its own, every value is checked, and nothing in it is ever run
    public sealed class JsonText
    {
        readonly string s; int i, count; const int Deep = 12, Most = 600000;
        public readonly Dictionary<string, string> Raw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // the text of every value at the top, so that what is not known can be kept as it is
        JsonText(string s) { this.s = s; }
        public static Dictionary<string, object> Read(string text, out Dictionary<string, string> raw)
        {
            JsonText j = new JsonText(text); j.Space(); if (j.i >= text.Length || text[j.i] != '{') throw new DmException(j.i < text.Length && text[j.i] == '<' ? "This is a web page and not a settings file. The address may need a sign-in" : "This is not a settings file");
            Dictionary<string, object> d = j.Object(1); j.Space(); if (j.i < text.Length) throw j.Bad("there is more text after the end"); raw = j.Raw; return d;
        }
        DmException Bad(string what) { int line = 1; for (int k = 0; k < i && k < s.Length; k++) if (s[k] == '\n') line++; return new DmException("The file is damaged at line " + line.ToString(CultureInfo.InvariantCulture) + ": " + what); }
        void Space() { while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++; }
        object Value(int deep)
        {
            if (deep > Deep) throw Bad("lists are inside each other too many times"); if (++count > Most) throw Bad("there are too many values"); Space(); if (i >= s.Length) throw Bad("it ends too early"); char c = s[i];
            if (c == '{') return Object(deep); if (c == '"') return Text(); if (c == '[') { List<object> l = new List<object>(); i++; Space(); if (i < s.Length && s[i] == ']') { i++; return l; } while (true) { l.Add(Value(deep + 1)); Space(); if (i >= s.Length) throw Bad("it ends too early"); if (s[i] == ',') { i++; continue; } if (s[i] == ']') { i++; return l; } throw Bad("a comma or ] is missing"); } }
            foreach (string w in new string[] { "true", "false", "null" }) if (string.CompareOrdinal(s, i, w, 0, w.Length) == 0) { i += w.Length; return w == "null" ? null : (object)(w == "true"); }
            int a = i; while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++; string t = s.Substring(a, i - a); if (!System.Text.RegularExpressions.Regex.IsMatch(t, @"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?$")) { i = a; throw Bad("a value is not written in the right way"); }
            long n; if (long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n)) return n; double x; return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out x) ? x : 0.0;
        }
        Dictionary<string, object> Object(int deep)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); i++; Space(); if (i < s.Length && s[i] == '}') { i++; return d; }
            while (true)
            {
                Space(); if (i >= s.Length || s[i] != '"') throw Bad("a name in quotes is missing"); string k = Text(); if (d.ContainsKey(k)) throw Bad("\"" + Shared.Cut(k, 40) + "\" is there twice"); Space(); if (i >= s.Length || s[i] != ':') throw Bad("a colon is missing"); i++; Space(); int a = i; d[k] = Value(deep + 1); if (deep == 1) Raw[k] = s.Substring(a, i - a);
                Space(); if (i >= s.Length) throw Bad("it ends too early"); if (s[i] == ',') { i++; continue; } if (s[i] == '}') { i++; return d; } throw Bad("a comma or } is missing");
            }
        }
        string Text()
        {
            StringBuilder b = new StringBuilder(); i++;
            while (true)
            {
                if (i >= s.Length) throw Bad("a text has no end"); char c = s[i++]; if (c == '"') return b.ToString(); if (c < 32) { i--; throw Bad("a text has no end on its line"); } if (c != '\\') { b.Append(c); continue; } if (i >= s.Length) throw Bad("it ends too early"); c = s[i++]; int k = "\"\\/bfnrt".IndexOf(c);
                if (k >= 0) { b.Append("\"\\/\b\f\n\r\t"[k]); continue; } int v; if (c != 'u' || i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out v)) { i--; throw Bad("\\ has to be written \\\\"); } b.Append((char)v); i += 4;
            }
        }
    }

    // One setting that the file may have. Kind: bool, int, text, list
    public sealed class SharedKey { public string Part = "", Key = "", Kind = "text"; public SharedKey(string part, string key, string kind) { Part = part; Key = key; Kind = kind; } }
    // One value, in the form that is compared and shown. Field: the name at the top of the file. Ask: it says where images or files go, so it is never changed without a yes
    public sealed class SharedItem { public string Field, Key, Label, Value; public bool Ask, Spare; public int Rank; }   // Rank: 0 is shown first
    public sealed class SharedDiff { public string Label { get; set; } public string Mine { get; set; } public string Theirs { get; set; } public bool Ask { get; set; } public string Field; public bool Way, New; public int Rank; public string MineText { get { return Mine.Length > 0 ? Mine : "-"; } } public string TheirsText { get { return Theirs.Length > 0 ? Theirs : "-"; } } }   // Way: images are sent to another place. New: not here before
    // What is done with one part. same, take: used at once, yes: needs a yes, choose: changed on both sides, keep: changed here
    public sealed class SharedStep { public string Part = "", What = "same"; public List<SharedDiff> Diffs = new List<SharedDiff>(); public bool Ask { get { foreach (SharedDiff d in Diffs) if (d.Ask) return true; return false; } } public bool Way { get { foreach (SharedDiff d in Diffs) if (d.Way) return true; return false; } }
        // What is left to do when the file is only added to what is here: names and clinics that are here stay as they are
        public SharedStep Added() { SharedStep s = new SharedStep(); s.Part = Part; s.What = What; foreach (SharedDiff d in Diffs) if (d.Field != "off" && (d.New || d.Field != "links" && d.Field != "aes")) s.Diffs.Add(d); return s; }
    }

    // A settings file that has been read and checked
    public sealed class SharedDoc
    {
        public readonly Dictionary<string, object> Data = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); public readonly List<string> Parts = new List<string>(), Notes = new List<string>(); public Dictionary<string, string> Raw; public string Text = "", Sha = "";
        public readonly Dictionary<string, List<SharedItem>> Items = new Dictionary<string, List<SharedItem>>(StringComparer.Ordinal); readonly bool strict; readonly SharedKey[] keys;
        static readonly string[] own = { "app", "format", "version", "saved", "parts", "used", "servers", "links", "aes", "off", "aelist", "changes" };
        static readonly Dictionary<string, int[]> range = new Dictionary<string, int[]> { { "files", new int[] { 0, 128 } }, { "conn", new int[] { 0, 64 } }, { "timeout", new int[] { 5, 600 } }, { "retries", new int[] { 0, 20 } }, { "logkeep", new int[] { 0, 12 } }, { "share", new int[] { 0, 3 } }, { "like", new int[] { 0, 2 } }, { "sortdate", new int[] { 0, 1 } }, { "sortsame", new int[] { 0, 2 } }, { "sqlkind", new int[] { 1, 2 } }, { "sqlauth", new int[] { 0, 1 } } };
        static readonly Dictionary<string, string> names = new Dictionary<string, string> { { "mode", "Access" }, { "dicom", "DICOM folder" }, { "work", "Root folder" }, { "copies", "Folder for Copies" }, { "originals", "Folder for Originals" }, { "sorted", "Folder for Sorted" }, { "unpacked", "Folder for Unpacked" }, { "repaired", "Folder for Repaired" }, { "moved", "Folder for Moved" }, { "pictures", "Folder for Pictures" }, { "export", "Folder for Export" }, { "logdir", "Folder for the log" }, { "pics", "DICOM to image/video" }, { "levels", "Folder levels" }, { "files", "Files at the same time" }, { "conn", "Connections" }, { "low", "Low priority" }, { "timeout", "Seconds to wait for the PACS" }, { "retries", "New tries" }, { "hours", "Send only at certain hours" }, { "hourFrom", "Send from" }, { "hourTo", "Send to" }, { "hourWeek", "Send all weekend" }, { "full", "Read all files again when scanning" }, { "logkeep", "Months the log is kept" }, { "sqlkind", "Kind of database" }, { "sqltags", "Save all tags in the database" }, { "sqlsrv", "Database server" }, { "sqldb", "Name of the database" }, { "sqlauth", "Sign in to the database" }, { "sqluser", "Account in the database" }, { "sqlenc", "Encrypt the connection to the database" }, { "sqltrust", "Trust the certificate of the database server" }, { "upd", "Where updates come from" }, { "updauto", "Look for updates at start" }, { "one", "All files in one group" }, { "clinicTag", "Correct clinic names in the files" }, { "oneName", "Name of the only group" }, { "like", "How alike names must be" }, { "likeRings", "Letters may lack rings and dots" }, { "likeShort", "Names may be shortened" }, { "likeTypos", "Names may have typing errors" }, { "sortname", "File name when sorting" }, { "sorts", "Own ways to sort" }, { "sortdate", "Files without a study date" }, { "sortsame", "Files that are exactly the same" } };
        static readonly System.Text.RegularExpressions.Regex path = new System.Text.RegularExpressions.Regex(@"^([A-Za-z]:\\|\\\\(?![.?]\\)[^\\?*<>|""/:]+\\[^\\?*<>|""/:]+)[^?*<>|""/:]*$"), host = new System.Text.RegularExpressions.Regex(@"^[\p{L}\p{Nd}._:%\[\]-]{1,253}$"), secret = new System.Text.RegularExpressions.Regex("pass(word|wd|phrase|kod)|pwd|secret|token|api.?key|credential|l.senord", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        SharedDoc(SharedKey[] keys, bool strict) { this.keys = keys; this.strict = strict; }
        // strict: a file from outside. Otherwise the settings of this computer, which are only compared
        public static SharedDoc Read(string text, SharedKey[] keys, bool strict) { SharedDoc d = new SharedDoc(keys, strict); d.Text = text; d.Fill(JsonText.Read(text, out d.Raw)); return d; }
        static object Get(object o, string k) { Dictionary<string, object> d = o as Dictionary<string, object>; object v; return d != null && d.TryGetValue(k, out v) ? v : null; }
        static DmException No(string what) { return new DmException(what); }
        string Str(object v, string what, int most, bool tabs) { if (v == null) return ""; string s = v as string; if (s == null) throw No(what + " has to be a text"); if (!strict) return s; if (s.Length > most) throw No(what + " is too long"); foreach (char c in s) if (c < 32 && !(tabs && c == '\t') || c == 127) throw No(what + " has signs that cannot be used"); return s; }
        // A number may also be written as a text, as the program itself does for ports and limits
        string Num(object v, string what, double low, double high) { if (v == null || (v as string) == "") return ""; double x; string s = v is string ? ((string)v).Trim() : Convert.ToString(v, CultureInfo.InvariantCulture); if (v is bool || !double.TryParse(s.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out x)) { if (!strict) return s; throw No(what + " has to be a number"); } if (strict && (x < low || x > high)) throw No(what + " has to be from " + low.ToString(CultureInfo.InvariantCulture) + " to " + high.ToString(CultureInfo.InvariantCulture)); return s; }
        static List<object> Many(object v, string what, int most) { if (v == null) return new List<object>(); List<object> l = v as List<object>; if (l == null) throw No(what + " has to be a list"); if (l.Count > most) throw No(what + " is too long a list"); return l; }
        static Dictionary<string, object> Obj(object v, string what) { Dictionary<string, object> d = v as Dictionary<string, object>; if (d == null) throw No(what + " has a line that is not written in the right way"); return d; }
        string Title(object v, string what) { string s = Str(v, what, 100, false).Trim(); if (s.Length > 0 && strict) { string e = TitleRow.Wrong(s); if (e.Length > 0) throw No(what + " \"" + Shared.Cut(s, 30) + "\" cannot be used. " + e.TrimEnd('.')); } return s; }
        void Add(string part, string field, string key, string label, string value, bool ask, int rank = 5) { List<SharedItem> l; if (!Items.TryGetValue(part, out l)) Items[part] = l = new List<SharedItem>(); SharedItem i = new SharedItem(); i.Field = field; i.Key = key; i.Label = label; i.Value = value; i.Ask = ask; i.Rank = rank; l.Add(i); }
        // One part. A wrong value in a list means that the whole list is not used, because a list replaces the one that is here
        void Try(string part, string[] fields, Action read) { try { read(); } catch (DmException e) { Items.Remove(part); foreach (string f in fields) Data.Remove(f); Notes.Add(e.Message + ". The whole list is left out"); } }
        public static string NameOf(string key) { string s; return names.TryGetValue(key, out s) ? s : key; }

        void Fill(Dictionary<string, object> o)
        {
            string app = Get(o, "app") as string; if (app != null && app != "DICOM Migrator") throw No("The file belongs to another program"); HashSet<string> chosen = null; List<object> pl = Get(o, "parts") as List<object>; if (pl != null) { chosen = new HashSet<string>(StringComparer.Ordinal); foreach (object x in pl) if (x is string) chosen.Add((string)x); }
            if (Get(o, "format") is long && (long)Get(o, "format") > 2) Notes.Add("The file is from a newer version. What this version knows is used"); Func<string, bool> on = delegate(string p) { return chosen == null || chosen.Count == 0 || chosen.Contains(p); };
            HashSet<string> known = new HashSet<string>(own, StringComparer.OrdinalIgnoreCase); foreach (SharedKey k in keys) known.Add(k.Key); List<string> odd = new List<string>(); foreach (string k in o.Keys) if (!known.Contains(k)) { if (secret.IsMatch(k)) Notes.Add("The file has a password or a key (" + Shared.Cut(k, 40) + "). It is not read and should be taken away"); else odd.Add(Shared.Cut(k, 40)); }
            if (odd.Count > 0) Notes.Add("Not known and left out: " + string.Join(", ", odd.Take(8)) + (odd.Count > 8 ? " and " + (odd.Count - 8) + " more" : ""));
            foreach (SharedKey k in keys) { object v; if (!on(k.Part) || !o.TryGetValue(k.Key, out v) || v == null) continue; try { Simple(k, v); } catch (DmException e) { Notes.Add(e.Message + ". It is left out"); } }
            if (on("pacs") && Get(o, "servers") != null) Try("pacs", new string[] { "servers", "used" }, delegate { Servers(o); }); bool pacs = Data.ContainsKey("servers");
            if (on("titles") && Get(o, "aelist") != null) Try("titles", new string[] { "aelist" }, delegate { foreach (KeyValuePair<string, string> t in Titles(o)) Add("titles", "aelist", t.Key, "AE title " + t.Key, t.Value, false); });
            if (on("clinics"))
            {
                Try("clinics", new string[] { "links", "aes", "off" }, delegate { Clinics(o, pacs); }); foreach (SharedKey k in keys) if (k.Part == "clinics" && Data.ContainsKey(k.Key) && (!Items.ContainsKey("clinics") || !Items["clinics"].Any(delegate(SharedItem x) { return x.Field == k.Key; }))) Simple(k, o[k.Key]);
                if (!Data.ContainsKey("aelist") && Get(o, "aelist") != null) try { Titles(o); } catch (DmException) { }
            }
            if (on("tags") && Get(o, "changes") != null) try { List<object> l = Many(Get(o, "changes"), "Changes of tags", 2000); foreach (object x in l) { foreach (KeyValuePair<string, object> v in Obj(x, "Changes of tags")) { if (v.Value is List<object>) { foreach (object y in Many(v.Value, "Changes of tags", 200000)) Str(y, "Changes of tags", 1000, true); } else if (!(v.Value is bool)) Str(v.Value, "Changes of tags", 4000, true); } } if (l.Count > 0) { Data["changes"] = l; Parts.Add("tags"); } } catch (DmException e) { Notes.Add(e.Message + ". They are left out"); }
            foreach (string p in Items.Keys) Parts.Add(p); if (Parts.Count == 0) throw No(Notes.Count > 0 ? "Nothing in the file can be used. " + Notes[0] : "There are no settings from DICOM Migrator in the file"); Data["parts"] = Parts.Cast<object>().ToList();
            // AE titles that something uses join the list by themselves, and stay in it. Without a text they are not a change
            List<SharedItem> tl; if (Items.TryGetValue("titles", out tl)) { HashSet<string> used = new HashSet<string>(StringComparer.Ordinal); foreach (string x in Used()) used.Add(TitleRow.Clean(x)); foreach (SharedItem x in tl) x.Spare = x.Value.Length == 0 && (!strict || used.Contains(x.Key)); }
        }
        IEnumerable<string> Used() { foreach (object s in Many(Get(Data, "servers"), "", int.MaxValue)) { yield return Get(s, "ae") as string; yield return Get(s, "rae") as string; foreach (object a in Many(Get(s, "aes"), "", int.MaxValue)) { string t = a as string ?? ""; yield return t.Substring(t.LastIndexOf('\t') + 1); } } foreach (object a in Many(Get(Data, "aes"), "", int.MaxValue)) yield return Get(a, "a") as string; }
        void Simple(SharedKey k, object v)
        {
            string name = NameOf(k.Key), show; bool ask = k.Part == "access" && k.Key != "pics" || k.Part == "storage" || k.Key == "upd" || k.Key == "logkeep" || k.Key == "one";
            if (k.Kind == "bool") { if (!(v is bool)) throw No(name + " has to be true or false"); show = (bool)v ? "On" : "Off"; }
            else if (k.Kind == "int") { int[] r; if (!range.TryGetValue(k.Key, out r)) r = new int[] { 0, 1000000 }; if (!(v is long)) throw No(name + " has to be a whole number"); long n = (long)v; if (strict && (n < r[0] || n > r[1] || k.Key == "logkeep" && n != 0 && n != 1 && n != 3 && n != 12)) throw No(name + " has to be " + (k.Key == "logkeep" ? "0, 1, 3 or 12" : "from " + r[0] + " to " + r[1])); v = (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, n)); show = n.ToString(CultureInfo.InvariantCulture); }
            else if (k.Kind == "list") { List<object> l = Many(v, name, 1000); foreach (object x in l) if (!(x is string)) throw No(name + " has to be a list of texts"); else Str(x, name, 4000, true); int n = l.Count; while (k.Key == "levels" && n > 0 && ((string)l[n - 1]).Length == 0) n--; show = string.Join(" > ", l.Take(n).Select(delegate(object x) { return ((string)x).Split('\t')[0]; })); if (k.Key != "levels" && l.Any(delegate(object x) { return ((string)x).IndexOf('\t') >= 0; })) show += " (" + Shared.Sha(string.Join("\n", l.Cast<string>())).Substring(0, 8) + ")"; }
            else
            {
                string s = Str(v, name, k.Key == "pics" ? 8000 : 1000, false).Trim(); v = s; show = s;
                if (strict)
                {
                    if (k.Key == "mode") { if (s.Length == 0) return; if (s != "read" && s != "hybrid" && s != "open") throw No("Access has to be read, hybrid or open"); }
                    else if (k.Key == "hourFrom" || k.Key == "hourTo") { if (!System.Text.RegularExpressions.Regex.IsMatch(s, "^([01][0-9]|2[0-4]):[0-5][0-9]$")) throw No(name + " has to be a time such as 18:00"); }
                    else if (k.Key == "upd") { string e = s.Length > 0 ? UpdateJob.Wrong(s) : ""; if (e.Length > 0) throw No(name + ": " + e.TrimEnd('.')); }
                    else if (k.Part == "access" && k.Key != "pics" && k.Key != "rpend") { if (s.Length > 0 && (!path.IsMatch(s) || s.Split('\\').Any(delegate(string x) { return x == ".." || x == "."; }))) throw No(name + " has to be a whole path, for example D:\\Files"); if (s.Length == 0 && (k.Key == "dicom" || k.Key == "work")) return; if (s.Length > 3) v = show = s.TrimEnd('\\'); }
                }
                if (k.Key == "mode") show = s == "read" ? "Read-only" : (s == "hybrid" ? "Edit copies only" : (s == "open" ? "Full access" : ""));
            }
            Data[k.Key] = v; Add(k.Part, k.Key, k.Key, name, show, ask);
        }
        List<KeyValuePair<string, string>> Titles(Dictionary<string, object> o)
        {
            List<object> clean = new List<object>(); List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>(); HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (object x in Many(Get(o, "aelist"), "AE titles", 20000)) { Dictionary<string, object> r = Obj(x, "AE titles"); string t = TitleRow.Clean(Title(Get(r, "a"), "AE title")), d = Str(Get(r, "d"), "The text of an AE title", 200, false).Trim(); if (t.Length == 0) { if (strict) throw No("AE titles has a line without a title"); continue; } if (!seen.Add(t)) { if (strict) throw No("AE title " + t + " is there twice"); continue; } Dictionary<string, object> c = new Dictionary<string, object>(); c["a"] = t; c["d"] = d; clean.Add(c); l.Add(new KeyValuePair<string, string>(t, d)); } Data["aelist"] = clean; return l;
        }
        void Clinics(Dictionary<string, object> o, bool pacs)
        {
            if (Get(o, "links") != null)
            {
                List<object> clean = new List<object>(); HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal); foreach (object x in Many(Get(o, "links"), "Clinic names", 200000)) { Dictionary<string, object> r = Obj(x, "Clinic names"); string n = Str(Get(r, "n"), "A clinic name", 400, true), c = Str(Get(r, "c"), "A clinic", 400, false).Trim(); if (n.Length == 0 && c.Length == 0) continue; if (!seen.Add(n)) { if (strict) throw No("The clinic name \"" + Shared.Cut(n, 40) + "\" is there twice"); continue; } Dictionary<string, object> k = new Dictionary<string, object>(); k["n"] = n; k["c"] = c; clean.Add(k); Add("clinics", "links", "l" + n, "Name \"" + n + "\"", c, false); }
                Data["links"] = clean;
            }
            if (Get(o, "off") != null) { List<object> clean = new List<object>(); foreach (object x in Many(Get(o, "off"), "Names without suggestions", 200000)) { string n = Str(x, "A name without suggestions", 400, true); clean.Add(n); Add("clinics", "off", "o" + n, "No suggestions for \"" + n + "\"", "Yes", false); } Data["off"] = clean; }
            if (Get(o, "aes") != null)
            {   // with PACS servers in the file every server has its own AE titles for the clinics
                List<object> clean = new List<object>(); HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal); foreach (object x in Many(Get(o, "aes"), "AE titles of clinics", 200000)) { Dictionary<string, object> r = Obj(x, "AE titles of clinics"); string c = Str(Get(r, "c"), "A clinic", 400, false).Trim(), a = TitleRow.Clean(Title(Get(r, "a"), "The AE title of " + Shared.Cut(c, 40))); if (c.Length == 0 || a.Length == 0) continue; if (!seen.Add(c)) { if (strict) throw No("The clinic " + Shared.Cut(c, 40) + " has two AE titles"); continue; } Dictionary<string, object> k = new Dictionary<string, object>(); k["c"] = c; k["a"] = a; clean.Add(k); if (!pacs || !strict) Add("clinics", "aes", "a" + c, "AE title of " + c, a, true, 3); }
                Data["aes"] = clean;
            }
        }
        void Servers(Dictionary<string, object> o)
        {
            List<object> clean = new List<object>(); HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); List<object> all = Many(Get(o, "servers"), "PACS servers", 200); if (strict && all.Count == 0) return;
            foreach (object x in all)
            {
                Dictionary<string, object> r = Obj(x, "PACS servers"), c = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); string n = Str(Get(r, "name"), "The name of a PACS", strict ? 40 : 1000, false).Trim(); if (n.Length == 0) { if (strict) throw No("A PACS has no name"); continue; } if (!seen.Add(n)) { if (strict) throw No("There are two PACS with the name " + n); continue; } string p = n + ": ", id = n.ToLowerInvariant() + "|"; c["name"] = n;
                string ae = Title(Get(r, "ae"), p + "AE title of this program"), rae = Title(Get(r, "rae"), p + "AE title of the PACS"), thumb = Str(Get(r, "thumb"), p + "certificate", 200, false).Replace(" ", "").Replace(":", "").ToUpperInvariant(); if (strict && !System.Text.RegularExpressions.Regex.IsMatch(thumb, "^([0-9A-F]{40}|[0-9A-F]{64})?$")) throw No(p + "the certificate has to be 40 or 64 signs, 0 to 9 and A to F"); object tls = Get(r, "tls"); if (tls != null && !(tls is bool)) throw No(p + "TLS has to be true or false"); bool sec = tls != null && (bool)tls; object sh = Get(r, "share"); if (sh != null && !(sh is long && (long)sh >= 0 && (long)sh <= 3)) throw No(p + "how the load is shared has to be from 0 to 3"); c["ae"] = ae; c["rae"] = rae; c["tls"] = sec; c["thumb"] = thumb; c["share"] = sh == null ? 0 : (int)(long)sh; foreach (string k in r.Keys) if (!c.ContainsKey(k) && r[k] is bool) c[k] = r[k];
                List<object> nodes = new List<object>(); List<string> at = new List<string>(), lim = new List<string>(); foreach (object y in Many(Get(r, "nodes"), p + "addresses", 64)) { Dictionary<string, object> m = Obj(y, p + "addresses"), q = new Dictionary<string, object>(); string h = Str(Get(m, "host"), p + "address", 300, false).Trim(); if (strict && h.Length > 0 && !host.IsMatch(h)) throw No(p + "the address \"" + Shared.Cut(h, 60) + "\" cannot be used"); string port = Num(Get(m, "port"), p + "port", 1, 65535); if (strict && port.IndexOfAny(new char[] { '.', ',', '-', '+' }) >= 0) throw No(p + "port has to be a whole number"); string share = Num(Get(m, "share"), p + "share", 0, 1000), ps = Num(Get(m, "ps"), p + "images per second", 0, 1000000), gb = Num(Get(m, "gb"), p + "GB per day", 0, 1000000); if (port.Length == 0) port = "104"; if (share.Length == 0) share = "50"; q["host"] = h; q["port"] = port; q["share"] = share; q["ps"] = ps; q["gb"] = gb; nodes.Add(q); if (h.Length > 0) { at.Add(h.ToLowerInvariant() + " port " + port); lim.Add(share + "/" + (ps.Length > 0 ? ps : "-") + "/" + (gb.Length > 0 ? gb : "-")); } } if (strict && at.Count == 0) throw No(p + "the address is missing"); c["nodes"] = nodes;
                List<object> aes = new List<object>(); HashSet<string> cl = new HashSet<string>(StringComparer.Ordinal); List<KeyValuePair<string, string>> each = new List<KeyValuePair<string, string>>(); foreach (object y in Many(Get(r, "aes"), p + "AE titles of clinics", 200000)) { string t = Str(y, p + "AE titles of clinics", 600, true); int i = t.LastIndexOf('\t'); if (i <= 0) { if (strict) throw No(p + "AE titles of clinics are written with the clinic, \\t and the AE title"); continue; } string a = TitleRow.Clean(Title(t.Substring(i + 1), p + "AE title")); if (!cl.Add(t.Substring(0, i))) continue; aes.Add(t.Substring(0, i) + "\t" + a); each.Add(new KeyValuePair<string, string>(t.Substring(0, i), a)); } c["aes"] = aes;
                clean.Add(c); if (at.Count == 0) continue; Add("pacs", "servers", id + "at", p + "address", string.Join(", ", at), true, 0); Add("pacs", "servers", id + "rae", p + "AE title of the PACS", rae, true, 1); Add("pacs", "servers", id + "ae", p + "AE title of this program", ae, true, 1); Add("pacs", "servers", id + "tls", p + "encryption (TLS)", sec ? "On" : "Off", true, 2); if (thumb.Length > 0) Add("pacs", "servers", id + "thumb", p + "certificate", thumb, true, 2); Add("pacs", "servers", id + "share", p + "how the load is shared", new string[] { "Automatic", "Even", "By weight", "One in reserve" }[Math.Min(3, Math.Max(0, (int)c["share"]))] + ", " + string.Join(", ", lim), false); foreach (string k in c.Keys) if (c[k] is bool && k != "tls") Add("pacs", "servers", id + k, p + k, (bool)c[k] ? "On" : "Off", false); foreach (KeyValuePair<string, string> a in each) Add("pacs", "servers", id + "aes" + a.Key, p + "AE title of " + a.Key, a.Value, true, 3);
            }
            Data["servers"] = clean; string u = Get(o, "used") as string; if (u != null) Data["used"] = u; if (!Items.ContainsKey("pacs") && strict) throw No("PACS servers has no address");
        }

        // ---- comparing
        public string Fields(string part) { List<SharedItem> l; return Items.TryGetValue(part, out l) ? string.Join(",", Has(part)) : ""; }
        IEnumerable<string> Has(string part) { List<string> f = new List<string>(); if (part == "clinics") foreach (string k in new string[] { "links", "aes", "off" }) if (Data.ContainsKey(k) && !(k == "aes" && strict && Data.ContainsKey("servers"))) f.Add(k); foreach (SharedItem i in Items[part]) if (!f.Contains(i.Field)) f.Add(i.Field); return f; }
        List<SharedItem> Of(string part, string fields) { List<SharedItem> l; HashSet<string> f = new HashSet<string>(fields.Split(','), StringComparer.OrdinalIgnoreCase); return Items.TryGetValue(part, out l) ? l.Where(delegate(SharedItem i) { return f.Contains(i.Field); }).ToList() : new List<SharedItem>(); }
        public string Mark(string part, string fields) { return Shared.Sha(string.Join("\n", Of(part, fields).Where(delegate(SharedItem i) { return !i.Spare; }).Select(delegate(SharedItem i) { return i.Key + "\t" + i.Value; }).OrderBy(delegate(string s) { return s; }, StringComparer.Ordinal))); }
        public Dictionary<string, string> Values() { Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal); foreach (List<SharedItem> l in Items.Values) foreach (SharedItem i in l) if (i.Key == i.Field) d[i.Key] = i.Value; return d; }
        // Nothing has been chosen yet on this computer, so the file fills it in
        public bool Blank(string part, string fields, IDictionary<string, string> first)
        {
            foreach (SharedItem i in Of(part, fields)) { if (part == "titles") { if (i.Value.Length > 0) return false; } else if (i.Field == "links" || i.Field == "aes" || i.Field == "off" || i.Field == "servers") return false; else { string f; if (i.Value.Length > 0 && (!first.TryGetValue(i.Key, out f) || f != i.Value)) return false; } } return true;
        }
        // What differs in one part. mine: the settings of this computer
        public List<SharedDiff> Diff(SharedDoc mine, string part)
        {
            List<SharedDiff> l = new List<SharedDiff>(); string f = Fields(part); Dictionary<string, SharedItem> a = new Dictionary<string, SharedItem>(StringComparer.Ordinal); foreach (SharedItem i in mine.Of(part, f)) a[i.Key] = i; Func<string, string> now = part == "clinics" ? mine.Way(mine) : null, then = part == "clinics" ? Way(mine) : null;
            foreach (SharedItem i in Of(part, f)) { SharedItem m; a.TryGetValue(i.Key, out m); a.Remove(i.Key); if (m != null && m.Value == i.Value) continue; l.Add(One(i, m == null ? null : m.Value, i.Value, now, then)); }
            foreach (SharedItem m in a.Values) if (!m.Spare) l.Add(One(m, m.Value, null, now, then)); return l.OrderBy(delegate(SharedDiff d) { return d.Ask ? d.Rank : 9; }).ToList();
        }
        static SharedDiff One(SharedItem i, string mine, string theirs, Func<string, string> now, Func<string, string> then) { SharedDiff d = new SharedDiff(); d.Label = i.Label; d.Mine = mine ?? ""; d.Theirs = theirs ?? ""; d.Field = i.Field; d.New = mine == null; d.Ask = i.Ask; d.Rank = i.Rank; d.Way = i.Ask && (i.Field == "servers" || i.Field == "aes" || i.Field == "one"); if (i.Field == "links") { string n = i.Key.Substring(1), x = now(n), y = then(n); if (mine != null) d.Ask = true; /* a name that has a clinic here gets another one */ if (x != y) { d.Ask = d.Way = true; d.Rank = 4; d.Mine = (d.Mine + " (" + (x.Length > 0 ? x : "default AE title") + ")").Trim(); d.Theirs = (d.Theirs + " (" + (y.Length > 0 ? y : "default AE title") + ")").Trim(); } } return d; }
        // The AE title that images with a name are sent to
        Func<string, string> Way(SharedDoc mine)
        {
            Dictionary<string, string> link = new Dictionary<string, string>(StringComparer.Ordinal), ae = new Dictionary<string, string>(StringComparer.Ordinal); foreach (object x in Many(Get(Data, "links"), "", int.MaxValue)) link[Get(x, "n") as string ?? ""] = Get(x, "c") as string ?? "";
            string used = Get(mine.Data, "used") as string; object s = strict ? Many(Get(Data, "servers"), "", int.MaxValue).FirstOrDefault(delegate(object x) { return string.Equals(Get(x, "name") as string, used, StringComparison.OrdinalIgnoreCase); }) : null;
            if (s != null) foreach (object x in Many(Get(s, "aes"), "", int.MaxValue)) { string t = (string)x; int i = t.LastIndexOf('\t'); ae[t.Substring(0, i)] = t.Substring(i + 1); } else foreach (object x in Many(Get(!strict || Data.ContainsKey("aes") && !Data.ContainsKey("servers") ? Data : mine.Data, "aes"), "", int.MaxValue)) ae[Get(x, "c") as string ?? ""] = Get(x, "a") as string ?? "";
            return delegate(string n) { string c, a; if (!link.TryGetValue(n, out c) || c.Length == 0) c = n; return ae.TryGetValue(c, out a) ? a : ""; };
        }
        // The file never gives more access than there is. On a new computer at most Edit copies only
        public void LimitMode(string mine)
        {
            object v; if (!Data.TryGetValue("mode", out v)) return; string[] l = { "read", "hybrid", "open" }; int most = mine.Length == 0 ? 1 : Array.IndexOf(l, mine), n = Array.IndexOf(l, (string)v); if (n <= most) return; Data["mode"] = l[most]; string[] w = { "Read-only", "Edit copies only", "Full access" }; foreach (SharedItem i in Items["access"]) if (i.Key == "mode") i.Value = w[most]; string t = "The file asks for " + w[n] + ". A file cannot give more access, so it stays " + w[most]; if (!Notes.Contains(t)) Notes.Add(t);
        }
        // Lists that the file does not have stay as they are here
        public void Complete(SharedDoc mine) { if (Items.ContainsKey("clinics")) foreach (string k in new string[] { "links", "off" }) if (!Data.ContainsKey(k) && mine.Data.ContainsKey(k)) Data[k] = mine.Data[k]; }
        public static List<SharedStep> Plan(SharedDoc file, SharedDoc mine, SharedMemo memo, IDictionary<string, string> first, bool read)
        {
            List<SharedStep> l = new List<SharedStep>(); foreach (string p in file.Items.Keys)
            {
                SharedStep s = new SharedStep(); s.Part = p; l.Add(s); s.Diffs = file.Diff(mine, p); if (s.Diffs.Count == 0) continue; string f = file.Fields(p); SharedMemo.Line b = memo.Get(p); bool here, there = true, ask = s.Ask;
                if (b == null) here = !mine.Blank(p, f, first);
                else { there = b.File != file.Mark(p, f); if (b.Read && read) { here = b.Mine.Length == 0; if (!there && !here) { s.What = "take"; continue; } } else here = b.Mine != mine.Mark(p, b.Fields); if (!here && !there) continue; }
                s.What = here ? (there ? "choose" : "keep") : (ask ? "yes" : "take");
            } return l;
        }
        // The text to save: the ticked parts from here, everything else as it was in the file. Passwords never come along
        public static string Compose(SharedDoc mine, SharedDoc file, string[] parts, SharedKey[] keys)
        {
            List<string> all = new List<string>(parts); if (file != null) foreach (string p in file.Named()) if (!all.Contains(p)) all.Add(p); StringBuilder b = new StringBuilder("{"); HashSet<string> done = new HashSet<string>(StringComparer.OrdinalIgnoreCase); Action<string, string> put = delegate(string k, string v) { if (!done.Add(k)) return; b.Append(done.Count > 1 ? ",\r\n    " : "\r\n    ").Append(Shared.Q(k)).Append(": ").Append(v.Trim()); };
            foreach (string k in new string[] { "app", "format", "version", "saved" }) if (mine.Raw.ContainsKey(k)) put(k, mine.Raw[k]); put("parts", "[" + string.Join(", ", all.Select(delegate(string p) { return Shared.Q(p); })) + "]");
            Func<string, string> of = delegate(string k) { foreach (SharedKey x in keys) if (string.Equals(x.Key, k, StringComparison.OrdinalIgnoreCase)) return x.Part; switch (k.ToLowerInvariant()) { case "servers": case "used": return "pacs"; case "links": case "aes": case "off": return "clinics"; case "aelist": return "titles"; case "changes": return "tags"; } return ""; };
            Func<string, bool> tick = delegate(string p) { return Array.IndexOf(parts, p) >= 0; }; bool keepTitles = file != null && file.Raw.ContainsKey("aelist") && !tick("titles") && all.Contains("titles");
            foreach (KeyValuePair<string, string> r in mine.Raw) { string p = of(r.Key); if (p.Length > 0 && (tick(p) || p == "titles" && tick("clinics") && !keepTitles)) put(r.Key, r.Value); }
            if (file != null) foreach (KeyValuePair<string, string> r in file.Raw) { string p = of(r.Key); if (p.Length > 0 && tick(p) || Array.IndexOf(own, r.Key.ToLowerInvariant()) == 4 || Bad(r.Key, r.Value)) continue; put(r.Key, r.Value); } return b.Append("\r\n}\r\n").ToString();
        }
        static bool Bad(string k, string v) { return secret.IsMatch(k) || System.Text.RegularExpressions.Regex.IsMatch(v, "\"[^\"]*(" + secret + ")[^\"]*\"\\s*:", System.Text.RegularExpressions.RegexOptions.IgnoreCase); }
        // The parts that the file has, also those with a wrong value
        IEnumerable<string> Named() { Dictionary<string, string> r; List<object> l = Get(JsonText.Read(Text, out r), "parts") as List<object>; return l == null || l.Count == 0 ? Parts : l.OfType<string>(); }
    }

    // What was the same the last time: marks only, never the settings themselves, so it says nothing about them. One line for every part
    public sealed class SharedMemo
    {
        public sealed class Line { public string File = "", Mine = "", Fields = ""; public bool Read; }   // Mine: empty = the user chose to keep what is here
        public string Source = "", When = ""; readonly Dictionary<string, Line> d = new Dictionary<string, Line>(StringComparer.Ordinal);
        public Line Get(string part) { Line l; return d.TryGetValue(part, out l) ? l : null; } public void Forget() { d.Clear(); When = ""; }
        public void Set(string part, string file, string mine, string fields, bool read) { Line l = new Line(); l.File = file; l.Mine = mine; l.Fields = fields; l.Read = read; d[part] = l; }
        public static SharedMemo Load(string file) { SharedMemo m = new SharedMemo(); try { if (!System.IO.File.Exists(file)) return m; string[] a = System.IO.File.ReadAllLines(file); if (a.Length < 2) return m; foreach (string s in a.Skip(2)) { string[] x = s.Split('\t'); if (x.Length == 5) m.Set(x[0], x[1], x[2], x[3], x[4] == "1"); } m.Source = a[0]; m.When = a[1]; } catch (Exception) { m = new SharedMemo(); } return m; }
        public void Save(string file) { StringBuilder b = new StringBuilder(); b.Append(Source).Append("\r\n").Append(When).Append("\r\n"); foreach (KeyValuePair<string, Line> l in d) b.Append(l.Key).Append('\t').Append(l.Value.File).Append('\t').Append(l.Value.Mine).Append('\t').Append(l.Value.Fields).Append('\t').Append(l.Value.Read ? "1" : "0").Append("\r\n"); Saver.Write(file, b.ToString()); try { System.IO.File.Delete(file + ".bak"); } catch (Exception) { } }
    }

    // Long lists from the settings, all at once: line by line in PowerShell the window would stand still
    public static class Bulk
    {
        // PowerShell can have its own wrapper around a value
        static object Bare(object o) { return o != null && o.GetType().FullName == "System.Management.Automation.PSObject" ? o.GetType().GetProperty("BaseObject").GetValue(o, null) : o; }
        static string F(object o, string k) { object v = Bare(((System.Collections.IDictionary)Bare(o))[k]); return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture); }
        // True when every line can be read here
        public static bool Can(object[] l) { foreach (object o in l) if (!(Bare(o) is System.Collections.IDictionary)) return false; return true; }
        // AE titles: each one once. Right: only those that can be used
        public static object[] Titles(object[] l, bool right) { HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); List<object> r = new List<object>(); foreach (object o in l) { string t = TitleRow.Clean(F(o, "a")); if (t.Length == 0 || right && TitleRow.Wrong(t).Length > 0 || !seen.Add(t)) continue; System.Collections.Hashtable h = new System.Collections.Hashtable(StringComparer.OrdinalIgnoreCase); h["a"] = t; h["d"] = F(o, "d"); r.Add(h); } return r.ToArray(); }
        public static string Text(object[] l) { StringBuilder b = new StringBuilder(); foreach (object o in l) b.Append(b.Length > 0 ? "\n" : "").Append(F(o, "a")).Append('\t').Append(F(o, "d")); return b.ToString(); }
        // A name that is linked already stays where it is. An empty clinic: the user has said that the name is not linked
        public static void Links(Dictionary<string, string> to, object[] l) { foreach (object o in l) { string n = F(o, "n"), c = F(o, "c").Trim(); if ((c.Length > 0 || n.Length > 0) && !to.ContainsKey(n)) to[n] = c; } }
        // AE titles of clinics. Without all, a clinic that has one keeps it. Gives a line for each that was kept
        public static string[] Aes(Dictionary<string, string> to, object[] l, bool all) { List<string> kept = new List<string>(); foreach (object o in l) { string c = F(o, "c").Trim(), a = TitleRow.Clean(F(o, "a")), h; if (c.Length == 0 || a.Length == 0 || TitleRow.Wrong(a).Length > 0) continue; if (all || !to.TryGetValue(c, out h) || h.Length == 0) to[c] = a; else if (h != a) kept.Add(c + " (" + h + " here, " + a + " in the file)"); } return kept.ToArray(); }
    }
    public static class Shared
    {
        public const string Name = "DICOM-Migrator-settings.json"; public const int Most = 8 << 20;
        internal static string Cut(string s, int n) { return s.Length > n ? s.Substring(0, n) + "..." : s; }
        internal static string Q(string s) { StringBuilder b = new StringBuilder("\""); foreach (char c in s) if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 32) b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); else b.Append(c); return b.Append('"').ToString(); }
        public static string Sha(string s) { return Setup.Sha(Encoding.UTF8.GetBytes(s)); }
        public static bool IsWeb(string s) { return System.Text.RegularExpressions.Regex.IsMatch(s ?? "", "^[A-Za-z][A-Za-z0-9+.-]+://"); }
        static bool Here(Uri u) { IPAddress a; string h = u.Host.Trim('[', ']'); return string.Equals(h, "localhost", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(h, out a) && IPAddress.IsLoopback(a); }
        // "" or what is wrong. A web address has to be https. Only this computer itself may answer with http
        public static string Wrong(string s)
        {
            s = (s ?? "").Trim(); if (s.Length == 0) return "Write a file, a shared folder or an https address."; if (s.Length > 2000 || s.IndexOf('"') >= 0) return "The address cannot be used."; foreach (char c in s) if (c < 32) return "The address cannot be used.";
            if (!IsWeb(s)) return System.Text.RegularExpressions.Regex.IsMatch(s, @"^([A-Za-z]:\\|\\\\(?![.?]\\)[^\\]+\\[^\\]+)") && s.IndexOfAny(new char[] { '*', '?', '<', '>', '|', '/' }) < 0 ? "" : "Write a whole path, for example \\\\server\\settings\\" + Name + ", or an address that begins with https.";
            Uri u; if (!Uri.TryCreate(s, UriKind.Absolute, out u) || u.Host.Length == 0) return "The address cannot be used."; if (u.UserInfo.Length > 0) return "Names and passwords cannot be a part of the address."; if (u.Scheme == "https" || u.Scheme == "http" && Here(u)) return "";
            return u.Scheme == "http" ? "Only https is used. With http anybody on the way can change the file." : "Write an address that begins with https.";
        }
        // A folder or an address that ends with / means the file with the usual name in it
        public static string Full(string s) { s = s.Trim(); if (IsWeb(s)) return s.EndsWith("/", StringComparison.Ordinal) ? s + Name : s; return s.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? s : Win.Join(s.TrimEnd('\\'), Name); }
        // For the window and the log. What comes after ? in an address can be a key, so it is not shown
        public static string Show(string s) { int i = IsWeb(s) ? s.IndexOfAny(new char[] { '?', '#' }) : -1; return i < 0 ? s : s.Substring(0, i) + "?..."; }
        // Work on a disk, a share or a server that may never answer. The one who waits goes on after some seconds, whatever happens to the thread
        internal static string Within(int ms, Func<bool> stop, Action work) { string bad = null; ManualResetEvent ev = new ManualResetEvent(false); Thread t = new Thread(delegate() { try { work(); } catch (DmException e) { bad = e.Message; } catch (UnauthorizedAccessException) { bad = "Access denied"; } catch (Exception e) { bad = e.Message; } ev.Set(); }); t.IsBackground = true; t.Start(); System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); while (!ev.WaitOne(50)) { if (stop()) return "Stopped"; if (w.ElapsedMilliseconds > ms) return null; } return bad ?? ""; }
        internal static byte[] All(Stream s) { MemoryStream m = new MemoryStream(); byte[] b = new byte[1 << 16]; int n; while ((n = s.Read(b, 0, b.Length)) > 0) { if (m.Length + n > Most) throw new DmException("The file is too large to be a settings file"); m.Write(b, 0, n); } return m.ToArray(); }
        internal static byte[] FromDisk(string file) { using (FileStream f = new FileStream(Win.Lp(file), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { if (f.Length > Most) throw new DmException("The file is too large to be a settings file"); return All(f); } }
        internal static string Decode(byte[] b)
        {
            try { if (b.Length > 1 && b[0] == 0xFF && b[1] == 0xFE) return new UnicodeEncoding(false, true, true).GetString(b, 2, b.Length - 2); if (b.Length > 1 && b[0] == 0xFE && b[1] == 0xFF) return new UnicodeEncoding(true, true, true).GetString(b, 2, b.Length - 2); int at = b.Length > 2 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0; return new UTF8Encoding(false, true).GetString(b, at, b.Length - at); } catch (ArgumentException) { throw new DmException("The file is damaged, or it is not saved as UTF-8"); }
        }
        internal static byte[] FromWeb(string address, int ms, Action<HttpWebRequest> open)
        {
            if (Environment.Version.Major == 4 && ServicePointManager.SecurityProtocol != 0) ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2 on older Windows
            Uri u = new Uri(address); System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 6; i++)
            {
                SslPolicyErrors why = SslPolicyErrors.None; int left = Math.Max(500, ms - (int)w.ElapsedMilliseconds); HttpWebRequest q = (HttpWebRequest)WebRequest.Create(u); q.AllowAutoRedirect = false; q.Timeout = q.ReadWriteTimeout = left + 3000; q.UserAgent = "DICOM-Migrator"; q.Accept = "application/json"; q.KeepAlive = false; q.Headers["Cache-Control"] = "no-cache"; if (Here(u)) q.Proxy = null;
                // Only a certificate that Windows trusts, for this name. There is no setting that turns this off
                q.ServerCertificateValidationCallback = delegate(object o, X509Certificate c, X509Chain ch, SslPolicyErrors e) { why = e; return e == SslPolicyErrors.None; };
                open(q); HttpWebResponse a; try { a = (HttpWebResponse)q.GetResponse(); }
                catch (WebException e)
                {
                    HttpWebResponse x = e.Response as HttpWebResponse; if (x != null) { int n = (int)x.StatusCode; x.Close(); throw Said(n); }
                    if (why != SslPolicyErrors.None) throw new DmException((why & SslPolicyErrors.RemoteCertificateNameMismatch) != 0 && (why & SslPolicyErrors.RemoteCertificateChainErrors) == 0 ? "The certificate of " + u.Host + " belongs to another name, so the file is not read" : "The certificate of " + u.Host + " is not trusted by Windows, so the file is not read");
                    Exception d = e; while (d.InnerException != null) d = d.InnerException; throw new DmException(u.Host + " cannot be reached. " + d.Message);
                }
                using (a)
                {
                    int s = (int)a.StatusCode; if (s >= 300 && s < 400 && !string.IsNullOrEmpty(a.Headers["Location"])) { Uri to; if (!Uri.TryCreate(u, a.Headers["Location"], out to) || to.Scheme != "https") throw new DmException("The address leads on to one without https, so the file is not read"); if (to.UserInfo.Length > 0) throw new DmException("The address leads on to one with a password in it, so the file is not read"); u = to; continue; }
                    if (s != 200) throw Said(s); if (a.ContentLength > Most) throw new DmException("The file is too large to be a settings file"); using (Stream r = a.GetResponseStream()) return All(r);
                }
            }
            throw new DmException("The address leads on to other addresses too many times");
        }
        static DmException Said(int n) { return new DmException(n == 401 || n == 403 ? "The address needs a sign-in (" + n + "). The program cannot sign in to it" : (n == 404 || n == 410 ? "There is no file at the address (" + n + ")" : "The server answered " + n)); }
    }

    // Reads the file and checks it. Changes nothing. Problem: why the file could not be used
    public sealed class SharedJob : Job
    {
        readonly string source; readonly SharedKey[] keys; public int Limit = 8; public SharedDoc Doc; public string Problem = ""; public bool Missing, Reached;   // Missing: the folder is there, but no file. Reached: there was a file, but it cannot be used
        public SharedJob(string source, SharedKey[] keys) { this.source = source; this.keys = keys; Title = "Settings file"; }
        protected override void Run()
        {
            string w = Shared.Wrong(source); if (w.Length > 0) { Problem = w; return; } string at = Shared.Full(source); HttpWebRequest open = null; SharedDoc doc = null; bool missing = false, reached = false;
            string e = Shared.Within(Limit * 1000, delegate { return Stop; }, delegate
            {
                byte[] b; if (Shared.IsWeb(at)) b = Shared.FromWeb(at, Limit * 1000, delegate(HttpWebRequest q) { open = q; });
                else { if (!Win.Exists(at)) { missing = Win.Exists(Win.Parent(at)); throw new DmException(missing ? "There is no settings file in " + Win.Parent(at) : Win.Parent(at) + " cannot be reached"); } b = Shared.FromDisk(at); }
                reached = true; doc = SharedDoc.Read(Shared.Decode(b), keys, true); doc.Sha = Setup.Sha(b);
            });
            if (e == null) { try { if (open != null) open.Abort(); } catch (Exception) { } Problem = "No answer within " + Limit + " seconds"; return; } Problem = e; Missing = missing; Reached = reached; if (e.Length == 0) Doc = doc;
        }
    }
    // Saves the file on a disk or share. Nothing is overwritten when somebody else has changed it since it was read
    public sealed class SharedSave : Job
    {
        readonly string file, text, sha; public int Limit = 20; public bool Changed; public string Problem = ""; volatile bool late;
        public SharedSave(string file, string text, string sha) { this.file = file; this.text = text; this.sha = sha ?? ""; Title = "Settings file"; }   // sha: of the file that was read, "" = there was none
        protected override void Run()
        {
            string e = Shared.Within(Limit * 1000, delegate { return Stop; }, delegate
            {
                FileStream only = null; string l = Win.Lp(file + ".lock"); if (!Win.Exists(Win.Parent(file))) throw new DmException(Win.Parent(file) + " cannot be reached"); for (int i = 0; only == null; i++) try { only = new FileStream(l, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); } catch (IOException) { if (i == 20) throw new DmException("Another computer is saving the file now. Try again"); Thread.Sleep(150); }
                using (only)
                {
                    string now = Win.Exists(file) ? Setup.Sha(Shared.FromDisk(file)) : ""; if (now != sha) { Changed = true; return; } byte[] b = new UTF8Encoding(false).GetBytes(text); string t = file + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
                    try { using (FileStream f = new FileStream(Win.Lp(t), FileMode.CreateNew, FileAccess.Write, FileShare.None)) { f.Write(b, 0, b.Length); f.Flush(true); } if (late) throw new DmException("Too late"); Win.Move(t, file, true); } catch (Exception) { try { File.Delete(Win.Lp(t)); } catch (Exception) { } throw; }
                    if (Setup.Sha(Shared.FromDisk(file)) != Setup.Sha(b)) throw new DmException("The file is not what was saved. Look at it before it is used");
                }
            });
            if (e == null) { late = true; Problem = "No answer within " + Limit + " seconds. Press Read now to see whether it was saved"; } else Problem = e;
        }
    }
}
