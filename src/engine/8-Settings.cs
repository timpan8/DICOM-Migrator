namespace Dm
{
    // ---- rows on the Settings page
    // One AE title in the list. A new title is asked about first, because it changes everywhere
    public sealed class TitleRow : Row
    {
        string title = "", text = "", used = ""; public Action<TitleRow, string> Rename;
        public string Title { get { return title; } set { value = Clean(value); if (value == title) return; if (Rename != null) Rename(this, value); P("Title"); } } public void Set(string t) { title = t; P("Title"); }
        public string Text { get { return text; } set { value = (value ?? "").Trim(); if (value == text) return; text = value; C("Text"); } } public void SetText(string t) { text = t ?? ""; P("Text"); }
        public string Used { get { return used; } set { if (used == value) return; used = value; P("Used"); P("Free"); } } public bool Free { get { return used.Length == 0; } }
        public static string Clean(string s) { return (s ?? "").Trim().ToUpperInvariant(); }
        // "" or what is wrong. The rule of DICOM: at most 16 characters, no backslash
        public static string Wrong(string s) { if (s.Length == 0) return "Write an AE title."; if (s.Length > 16) return "An AE title has at most 16 characters."; foreach (char c in s) if (c < 32 || c > 126 || c == '\\') return "An AE title can only have letters A to Z, digits and signs such as _ and -."; return ""; }
    }
    // A part of the settings that can be exported or imported
    public sealed class PartRow : Row { bool on; public string Key { get; set; } public string Name { get; set; } public string Count { get; set; } public bool Can { get; set; } public bool On { get { return on; } set { value = value && Can; if (on == value) { P("On"); return; } on = value; C("On"); } } }
    // A folder that the program saves in
    public sealed class PlaceRow : Row
    {
        string path = "", note = "", go = "Change..."; bool own, can = true; public string Key { get; set; } public string Name { get; set; } public string About { get; set; } public string Full = "";
        public string Path { get { return path; } set { if (path != value) { path = value; P("Path"); } } } public string Tip { get { return note; } set { if (note != value) { note = value; P("Tip"); } } } public string Go { get { return go; } set { if (go != value) { go = value; P("Go"); } } }
        public bool Own { get { return own; } set { if (own != value) { own = value; P("Own"); } } } public bool Can { get { return can; } set { if (can != value) { can = value; P("Can"); } } }
    }

    // ---- earlier settings: one small file for every change, with the time and what was changed in the name
    public sealed class PastRow { public string File { get; set; } public string When { get; set; } public string What { get; set; } }
    public static class Past
    {
        static readonly object gate = new object();
        public static string Put(string dir, string what, string text, DateTime now, int most)
        {
            lock (gate)
            {
                Directory.CreateDirectory(dir); StringBuilder b = new StringBuilder(); foreach (char c in what) b.Append(c < 32 || c > 126 || "\\/:*?\"<>|".IndexOf(c) >= 0 ? '_' : c); if (b.Length > 90) b.Length = 90;
                string f; for (; ; now = now.AddSeconds(1)) { string t = now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture); if (Directory.GetFiles(dir, t + " *.json").Length > 0) continue; f = System.IO.Path.Combine(dir, t + " " + b.ToString().TrimEnd() + ".json"); break; }
                Saver.Write(f, text); List<PastRow> l = List(dir); for (int i = most; i < l.Count; i++) try { System.IO.File.Delete(l[i].File); } catch (Exception) { } return f;
            }
        }
        public static void Later(string dir, string what, string text, DateTime now, int most) { ThreadPool.QueueUserWorkItem(delegate(object o) { try { Put(dir, what, text, now, most); } catch (Exception) { } }); }
        // The newest first
        public static List<PastRow> List(string dir)
        {
            List<PastRow> l = new List<PastRow>(); if (!Directory.Exists(dir)) return l; string[] a = Directory.GetFiles(dir, "*.json"); Array.Sort(a, StringComparer.Ordinal); Array.Reverse(a);
            foreach (string f in a) { string n = System.IO.Path.GetFileNameWithoutExtension(f); DateTime t; if (n.Length < 19 || !DateTime.TryParseExact(n.Substring(0, 17), "yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue; PastRow r = new PastRow(); r.File = f; r.When = t.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); r.What = n.Substring(18); l.Add(r); } return l;
        }
    }

    // ---- the log is one file for every month. months: how many whole months are kept besides this one
    public static class LogKeep
    {
        public static List<string> Old(string dir, int months, DateTime now)
        {
            List<string> l = new List<string>(); if (months <= 0 || !Directory.Exists(dir)) return l; string first = now.AddDays(1 - now.Day).AddMonths(-months).ToString("yyyy-MM", CultureInfo.InvariantCulture);
            foreach (string f in Directory.GetFiles(dir, "*.log")) if (Mine(System.IO.Path.GetFileName(f)) && string.CompareOrdinal(System.IO.Path.GetFileName(f).Substring(0, 7), first) < 0) l.Add(f); return l;
        }
        public static bool Mine(string name) { return System.Text.RegularExpressions.Regex.IsMatch(name, @"^\d{4}-\d\d(-\d+)?\.log$"); }
        public static int Clean(string dir, int months, DateTime now) { int n = 0; foreach (string f in Old(dir, months, now)) try { File.Delete(f); n++; } catch (Exception) { } return n; }
    }

    // ---- a new version of the program. The source is a folder or an https address with a file version.txt:
    //   version: 0.2.0
    //   file: DICOM-Migrator.ps1
    //   sha256: 64 characters
    //   news: one line for every new thing
    public sealed class Release
    {
        public string Version = "", File = "", Sha = "", News = "";
        public static Release Read(string text)
        {
            Release r = new Release(); foreach (string line in text.Replace("\r", "").TrimStart('\uFEFF').Split('\n')) { int i = line.IndexOf(':'); if (i < 1) continue; string k = line.Substring(0, i).Trim().ToLowerInvariant(), v = line.Substring(i + 1).Trim(); if (k == "version") r.Version = v; else if (k == "file") r.File = v; else if (k == "sha256") r.Sha = v.ToLowerInvariant(); else if (k == "news") r.News += (r.News.Length > 0 ? "\n" : "") + v; }
            if (Setup.Parse(r.Version) == null || !Setup.IsSha(r.Sha) || r.File.Length == 0 || r.File.IndexOfAny(new char[] { '/', '\\', ':', '%', '?', '#' }) >= 0 || !r.File.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) throw new DmException("The file version.txt at the source is not complete"); return r;
        }
    }
    // Looks at the source, and fetches the new file when Into is set. Nothing is installed here
    public sealed class UpdateJob : Job
    {
        readonly string source, now; public string Into = ""; public Release Found; public string Answer = "", Ready = "";   // Answer: newer, same or older. Ready: the file that was fetched and has the right checksum
        const int Most = 30 << 20; public UpdateJob(string source, string now) { this.source = source.Trim(); this.now = now; Title = "Looking for updates"; }
        // "" or what is wrong with the source
        public static string Wrong(string s)
        {
            s = (s ?? "").Trim(); if (s.Length == 0) return "Write a folder or an https address."; if (System.Text.RegularExpressions.Regex.IsMatch(s, @"^([A-Za-z]:\\|\\\\[^\\]+\\[^\\]+)")) return "";
            Uri u; if (!Uri.TryCreate(s, UriKind.Absolute, out u) || u.Scheme != "https") return "Write a full folder path, or an address that begins with https."; return u.UserInfo.Length > 0 ? "Names and passwords cannot be a part of the address." : "";
        }
        protected override void Run()
        {
            string w = Wrong(source); if (w.Length > 0) throw new DmException(w); Found = Release.Read(new UTF8Encoding(false).GetString(Get("version.txt", 1 << 16))); int c = Setup.Parse(Found.Version).CompareTo(Setup.Parse(now)); Answer = c > 0 ? "newer" : (c == 0 ? "same" : "older"); if (Into.Length == 0) return;
            byte[] b = Get(Found.File, Most); string e = Setup.Check(b, Found.Sha, Found.Version); if (e.Length > 0) throw new DmException(e); Directory.CreateDirectory(Into); string f = Path.Combine(Into, "DICOM-Migrator " + Found.Version + ".ps1"); Setup.Save(f, b); Ready = f;
        }
        byte[] Get(string name, int most)
        {
            if (!source.StartsWith("https:", StringComparison.OrdinalIgnoreCase)) { string p = Win.Join(source, name); if (!Win.Exists(p)) throw new DmException("The source cannot be reached, or it has no " + name + ": " + source); using (FileStream f = new FileStream(Win.Lp(p), FileMode.Open, FileAccess.Read, FileShare.Read)) return All(f, most); }
            if (Environment.Version.Major == 4 && ServicePointManager.SecurityProtocol != 0) ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2 on older Windows
            Uri u = new Uri(source.TrimEnd('/') + "/" + name);
            for (int i = 0; i < 6; i++)
            {
                HttpWebRequest q = (HttpWebRequest)WebRequest.Create(u);
                q.AllowAutoRedirect = false; q.Timeout = q.ReadWriteTimeout = 20000; q.UserAgent = "DICOM-Migrator"; HttpWebResponse a; try { a = (HttpWebResponse)q.GetResponse(); } catch (WebException e) { HttpWebResponse x = e.Response as HttpWebResponse; throw new DmException(x != null ? "The source answered " + (int)x.StatusCode + " for " + name : "The source cannot be reached. " + (e.InnerException != null && e.InnerException.InnerException != null ? e.InnerException.InnerException.Message : (e.InnerException != null ? e.InnerException.Message : e.Message))); }
                using (a) { int s = (int)a.StatusCode; if (s >= 300 && s < 400 && !string.IsNullOrEmpty(a.Headers["Location"])) { u = new Uri(u, a.Headers["Location"]); if (u.Scheme != "https") throw new DmException("The source leads to an address without https, so it is not used"); continue; } if (s != 200) throw new DmException("The source answered " + s + " for " + name); using (Stream r = a.GetResponseStream()) return All(r, most); }
            }
            throw new DmException("The source leads on to other addresses too many times");
        }
        byte[] All(Stream s, int most) { MemoryStream m = new MemoryStream(); byte[] b = new byte[1 << 16]; int n; while ((n = s.Read(b, 0, b.Length)) > 0) { if (Stop) throw new DmException("Stopped"); if (m.Length + n > most) throw new DmException("The file at the source is too large"); m.Write(b, 0, n); } return m.ToArray(); }
    }
    // Puts the program in its folder. A power failure leaves one whole program
    public static class Setup
    {
        public static Version Parse(string s) { Version v; return Version.TryParse((s ?? "").Trim(), out v) ? v : null; }
        public static bool IsSha(string s) { return System.Text.RegularExpressions.Regex.IsMatch(s ?? "", "^[0-9a-fA-F]{64}$"); }
        public static string Sha(byte[] b) { using (System.Security.Cryptography.SHA256 h = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }
        public static string ShaOf(string file) { return File.Exists(file) ? Sha(File.ReadAllBytes(file)) : ""; }
        // The version that a program file says it has. "" when it is not this program
        public static string VersionIn(byte[] b) { string t = Encoding.UTF8.GetString(b); if (t.IndexOf("DICOM Migrator", StringComparison.Ordinal) < 0) return ""; System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(t, @"(?m)^\$AppVersion = '([0-9][0-9.]*)'"); return m.Success && Parse(m.Groups[1].Value) != null ? m.Groups[1].Value : ""; }
        public static string VersionOf(string file) { try { return File.Exists(file) ? VersionIn(File.ReadAllBytes(file)) : ""; } catch (Exception) { return ""; } }
        // "" or why the file is not used. version: "" = any
        public static string Check(byte[] b, string sha, string version)
        {
            if (!string.Equals(Sha(b), (sha ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return "The checksum does not match, so the file is damaged or has been changed. It is not used"; string v = VersionIn(b); if (v.Length == 0) return "The file is not DICOM Migrator. It is not used"; return version.Length > 0 && Parse(v).CompareTo(Parse(version)) != 0 ? "The file has version " + v + ", but the source says " + version + ". It is not used" : "";
        }
        internal static void Save(string file, byte[] b) { string t = file + ".new"; using (FileStream f = new FileStream(t, FileMode.Create, FileAccess.Write, FileShare.None)) { f.Write(b, 0, b.Length); f.Flush(true); } Win.Move(t, file, true); }
        public static string PreviousOf(string to) { return Path.Combine(Path.GetDirectoryName(to), Path.GetFileNameWithoutExtension(to) + ".previous.ps1"); }
        // The bytes that are checked are the bytes that are written. The version before is kept beside it
        public static void Put(string from, string sha, string to)
        {
            byte[] b = File.ReadAllBytes(from); string e = Check(b, sha, ""); if (e.Length > 0) throw new DmException(e); Directory.CreateDirectory(Path.GetDirectoryName(to)); if (File.Exists(to)) { byte[] o = File.ReadAllBytes(to); if (Sha(o) == Sha(b)) return; Save(PreviousOf(to), o); } Save(to, b);
        }
        // The version before becomes the program again, and the other way around
        public static void Back(string to) { string p = PreviousOf(to); byte[] a = File.ReadAllBytes(p), b = File.ReadAllBytes(to); if (VersionIn(a).Length == 0) throw new DmException("The earlier version is damaged. It is not used"); Save(to, a); Save(p, b); }
    }

    // ---- what disappears with Uninstall and with Remove everything. Only files that the program is known to make, by name and place.
    // A DICOM file, a folder with images, copies or originals, and everything that is not known, stays
    public sealed class Removal
    {
        public readonly List<string> Files = new List<string>(), Folders = new List<string>(), Kept = new List<string>(); public long Size; readonly List<string> safe = new List<string>();
        public Removal(string[] protect) { foreach (string p in protect) if (!string.IsNullOrEmpty(p)) safe.Add(p); }
        static bool Has(string name, string pattern) { return System.Text.RegularExpressions.Regex.IsMatch(name, "^(" + pattern + ")$", System.Text.RegularExpressions.RegexOptions.IgnoreCase); }
        bool Safe(string f) { foreach (string p in safe) if (Dm.Files.In(f, p)) return true; return false; }
        // Never a file that has the mark of DICOM, whatever its name is. When it cannot be read it stays, except when it is one of our own that is open now
        static bool Dicom(string f) { try { using (FileStream s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { byte[] b = new byte[132]; int n = 0, k; while (n < 132 && (k = s.Read(b, n, 132 - n)) > 0) n += k; return n == 132 && b[128] == 'D' && b[129] == 'I' && b[130] == 'C' && b[131] == 'M'; } } catch (IOException) { return !Has(Path.GetFileName(f), @"open\.lock|\d{4}-\d\d(-\d+)?\.log|id\.txt|(waits|status|edited|typed|repaired|report|clone|list|images|patients|off|sql-).*\.dat|sql\.key|sql-home\.txt"); } catch (UnauthorizedAccessException) { return true; } }
        public void File(string f) { if (!System.IO.File.Exists(f) || Files.Contains(f)) return; if (Safe(f) || Dicom(f)) { Kept.Add(f); return; } Files.Add(f); Size += new FileInfo(f).Length; }
        // names: what the program saves there. Subfolders are not looked into
        public void In(string dir, string names) { if (!Directory.Exists(dir)) return; if (Win.IsLink(dir)) { Kept.Add(dir); return; } foreach (string f in Directory.GetFiles(dir)) if (Has(Path.GetFileName(f), names)) File(f); else Kept.Add(f); if (!Folders.Contains(dir)) Folders.Add(dir); }
        // Everything in the settings folder
        public void Data(string dir)
        {
            if (!Directory.Exists(dir)) return; string d = Path.Combine(dir, "data"); if (Directory.Exists(d) && !Win.IsLink(d)) { foreach (string h in Directory.GetDirectories(d)) if (Has(Path.GetFileName(h), "[0-9A-F]{12}")) In(h, @"(catalog|waits|status|edited|typed|repaired|report|runs|sql-|same-id|anonymise|split names)[^\\]*\.(bin|dat|txt|part|log|old|tmp|bak|damaged)|.*\.(damaged|tmp|old|part|bak)"); else Kept.Add(h); Folders.Add(d); }
            In(Path.Combine(dir, "clone"), @"(clone|list|plan|cloned|batch-\d+)\.(dat|txt)(\.(tmp|old|part|bak|damaged))?"); foreach (string s in Directory.GetDirectories(dir, "relay*")) if (Has(Path.GetFileName(s), @"relay( \d{4}-\d\d-\d\d \d{6})?")) In(s, @"(list|status|images|patients|off|plan|run)\.(dat|txt)(\.(tmp|old|part|bak|damaged))?");
            string au = Path.Combine(dir, "auto"); if (Directory.Exists(au) && !Win.IsLink(au)) { foreach (string h in Directory.GetDirectories(au)) if (Has(Path.GetFileName(h), "[0-9a-f]{8}")) { In(h, @"(latest|clock)\.txt(\.(tmp|bak))?|seen-[0-9a-f]{16}\.dat"); Kept.Remove(Path.Combine(h, "now")); In(Path.Combine(h, "now"), @"(status|edited|typed|report|runs)[^\\]*\.(bin|dat|txt|part|log|old|tmp|bak|damaged)"); } else Kept.Add(h); Folders.Add(au); }
            In(Path.Combine(dir, "pictures"), @"pictures-[^\\]*\.dat(\.(tmp|old|part|bak|damaged))?"); string tm = Path.Combine(dir, "team"); if (Directory.Exists(tm) && !Win.IsLink(tm)) { foreach (string h in Directory.GetDirectories(tm)) { if (Has(Path.GetFileName(h), "[0-9A-F]{16}")) { In(h, @"(id|yes|paths)\.txt(\.(tmp|bak))?"); foreach (string s in Directory.GetDirectories(h)) Kept.Add(s); } else Kept.Add(h); } foreach (string f in Directory.GetFiles(tm)) Kept.Add(f); Folders.Add(tm); }
            In(Path.Combine(dir, "database"), @"DICOM-Migrator\.db(-wal|-shm|-journal)?"); In(Path.Combine(dir, "engine"), @"dm-[0-9A-F]+-\d+\.dll"); In(Path.Combine(dir, "log"), @"\d{4}-\d\d(-\d+)?\.log"); In(Path.Combine(dir, "history"), @"\d{4}-\d\d-\d\d \d{6} .*\.json(\.tmp|\.bak)?"); In(Path.Combine(dir, "lists"), @"list [0-9a-f]+\.csv"); In(Path.Combine(dir, "update"), @"DICOM-Migrator .*\.ps1(\.new)?");
            foreach (string f in Directory.GetFiles(dir)) if (Has(Path.GetFileName(f), @"settings\.json(\.bak|\.tmp|\.damaged)?|shared\.txt(\.tmp|\.bak)?|sql\.key|(running|ended)\.json(\.bak|\.tmp)?|crashes\.txt|open\.lock|show|install\.json(\.bak|\.tmp)?|(id|yes|paths)\.txt|DICOM-Migrator(\.previous)?\.ps1")) File(f); else if (!Files.Contains(f)) Kept.Add(f);
            foreach (string s in Directory.GetDirectories(dir)) if (!Folders.Contains(s)) Kept.Add(s); Folders.Add(dir);
        }
        // One line for each folder: which files, how many and how much
        public List<string> Lines()
        {
            List<string> l = new List<string>(); foreach (IGrouping<string, string> g in Files.GroupBy(delegate(string f) { return Path.GetDirectoryName(f); }))
            { string[] a = g.Select(delegate(string f) { return Path.GetFileName(f); }).ToArray(); l.Add(g.Key + ": " + (a.Length <= 6 ? string.Join(", ", a) : a.Length.ToString("N0", CultureInfo.InvariantCulture) + " files, " + string.Join(", ", a.Take(2)) + " ...")); } return l;
        }
        // Every file is looked at once more just before it is deleted. temp: a file in use can only be moved. Returns what is still there
        public List<string> Run(string temp)
        {
            List<string> left = new List<string>(); foreach (string f in Files) { if (!System.IO.File.Exists(f)) continue; if (Safe(f) || Dicom(f)) { left.Add(f); continue; } int e = Win.Delete(f); if (e == 0 || !System.IO.File.Exists(f)) continue; if (f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) try { System.IO.File.Move(f, Path.Combine(temp, "dm-" + Guid.NewGuid().ToString("N") + ".dll")); continue; } catch (Exception) { } left.Add(f); }
            foreach (string d in Folders.OrderByDescending(delegate(string x) { return x.Length; })) try { if (Directory.Exists(d) && Directory.GetFileSystemEntries(d).Length == 0) Directory.Delete(d); } catch (Exception) { } return left;
        }
    }
}
