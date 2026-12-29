namespace Dm
{
    // Everything on this computer that holds images back or decides which file is sent, besides the corrections: Anonymise, the choices for images with the same ID, the repairs and which images that are not complete may be sent.
    // The files beside the list of files are the truth. The database has one row with all of it, so another computer that opens the archive never sends what is held here. Paths in the DICOM folder are saved from that folder, because it can have another name there
    sealed class HoldSet
    {
        public int Hiding; public string Mark = "", Folder = ""; public bool Bad; public List<SameId> Same = new List<SameId>(); public List<string> Roots = new List<string>(), Allowed = new List<string>(), Begun = new List<string>(); public List<string[]> Fixes = new List<string[]>();   // Fixes: print before and after, sum, flags, original, repaired file, what was wrong, what was done
        const string Top = "DICOM Migrator, what is held 1", Here = ".\\";
        static string To(string p, string root) { return string.Equals(p, root, StringComparison.OrdinalIgnoreCase) ? Here : Win.Inside(p, root) ? Here + p.Substring(root.TrimEnd('\\').Length + 1) : p; }
        static string From(string p, string root) { return p == Here ? root : p.StartsWith(Here, StringComparison.Ordinal) ? Win.Join(root, p.Substring(2)) : p; }
        static string One(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }
        // What is saved here now
        public static HoldSet Of(string home, Repairs fixes)
        {
            HoldSet h = new HoldSet(); h.Hiding = State.HidingAt(home, out h.Mark); Choices c = Choices.Load(home); if (c.Problem.Length > 0 && c.All.Count == 0) h.Bad = true; h.Folder = c.Folder; h.Same.AddRange(c.All.Values); fixes.Tell(h.Fixes, h.Roots, h.Allowed, h.Begun); return h;
        }
        static string Group(SameId p, string root) { StringBuilder s = new StringBuilder("id\t" + p.K + "\t" + p.How + "\t" + p.Main + "\n"); foreach (PickFile x in p.Files) s.Append("file\t" + x.Size + "\t" + x.Time + "\t" + x.Sum.ToString("x16") + "\t" + To(x.Path, root) + "\t" + x.Uid + "\t" + (x.Copy.Length > 0 ? To(x.Copy, root) : "") + "\n"); return s.ToString(); }
        static string Line(string[] f, string root) { return "fix\t" + f[0] + "\t" + f[1] + "\t" + f[2] + "\t" + f[3] + "\t" + To(f[4], root) + "\t" + To(f[5], root) + "\t" + One(f[6]) + "\t" + One(f[7]) + "\n"; }
        public string Text(string root)
        {
            StringBuilder s = new StringBuilder(Top + "\nhiding\t" + Hiding + "\t" + Mark + "\n"); if (Folder.Length > 0) s.Append("folder\t" + To(Folder, root) + "\n"); if (Bad) s.Append("bad\n"); foreach (SameId p in Same) s.Append(Group(p, root));
            foreach (string x in Roots) s.Append("root\t" + To(x, root) + "\n"); foreach (string[] f in Fixes) s.Append(Line(f, root)); foreach (string x in Allowed.OrderBy(delegate(string y) { return y; }, StringComparer.Ordinal)) s.Append("allow\t" + x + "\n"); foreach (string x in Begun.OrderBy(delegate(string y) { return y; }, StringComparer.Ordinal)) s.Append("begun\t" + x + "\n"); return s.Append("end\n").ToString();
        }
        public static HoldSet Read(string text, string root)
        {
            HoldSet h = new HoldSet(); bool end = false; try
            {
                string[] l = text.Split('\n'); if (l[0] != Top) throw new InvalidDataException(); SameId p = null; for (int i = 1; i < l.Length && !end; i++)
                {
                    string[] v = l[i].Split('\t'); switch (v[0])
                    {
                        case "hiding": h.Hiding = int.Parse(v[1], CultureInfo.InvariantCulture); h.Mark = v[2]; if (h.Hiding < 0 || h.Hiding > 2) throw new InvalidDataException(); if (h.Hiding == 2 && !Anon.Now(h.Mark)) { h.Hiding = 1; h.Mark = ""; } break;
                        case "folder": h.Folder = From(v[1], root); break; case "bad": h.Bad = true; break;
                        case "id": p = new SameId(); p.K = Key.Parse(v[1]); p.How = v[2]; p.Main = int.Parse(v[3], CultureInfo.InvariantCulture); h.Same.Add(p); break;
                        case "file": { PickFile x = new PickFile(); x.Size = long.Parse(v[1], CultureInfo.InvariantCulture); x.Time = long.Parse(v[2], CultureInfo.InvariantCulture); x.Sum = ulong.Parse(v[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture); x.Path = From(v[4], root); x.Uid = v[5]; x.Copy = v[6].Length > 0 ? From(v[6], root) : ""; p.Files.Add(x); break; }
                        case "root": h.Roots.Add(From(v[1], root)); break; case "fix": h.Fixes.Add(new string[] { v[1], v[2], v[3], v[4], From(v[5], root), From(v[6], root), v[7], v[8] }); break;
                        case "allow": Key.Parse(v[1]); h.Allowed.Add(v[1]); break; case "begun": Key.Parse(v[1]); h.Begun.Add(v[1]); break; case "end": end = true; break; default: throw new InvalidDataException();
                    }
                }
            }
            catch (Exception) { end = false; }
            if (!end) throw new DmException("The list of images that are held is damaged in the database"); return h;
        }
        // Both computers have changed something. What they do not agree on is held or asked again, never sent
        public static HoldSet Both(HoldSet a, HoldSet b)
        {
            HoldSet h = new HoldSet(); if (a.Hiding == b.Hiding && a.Mark == b.Mark) { h.Hiding = a.Hiding; h.Mark = a.Mark; } else h.Hiding = 1; h.Bad = a.Bad || b.Bad; h.Folder = a.Folder.Length > 0 ? a.Folder : b.Folder;
            HashSet<string> g = new HashSet<string>(b.Same.Select(delegate(SameId x) { return Group(x, "?"); }), StringComparer.OrdinalIgnoreCase); h.Same.AddRange(a.Same.Where(delegate(SameId x) { return g.Contains(Group(x, "?")); }));
            HashSet<string> had = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (HoldSet s in new HoldSet[] { a, b }) { foreach (string[] f in s.Fixes) if (had.Add(f[4] + "\t" + f[5])) h.Fixes.Add(f); foreach (string x in s.Roots) if (!h.Roots.Contains(x)) h.Roots.Add(x); foreach (string x in s.Begun) if (!h.Begun.Contains(x)) h.Begun.Add(x); } h.Allowed.AddRange(a.Allowed.Intersect(b.Allowed)); return h;
        }
        public bool Empty { get { return Hiding == 0 && !Bad && Same.Count == 0 && Fixes.Count == 0 && Allowed.Count == 0 && Begun.Count == 0; } }
        // Holds before it lets anything go, so a stop in the middle never opens for an image
        public void Save(string home)
        {
            string f = Win.Join(home, State.HideName); if (Hiding > 0) State.Write(f, Hiding, Mark); if (Same.Count > 0 || Bad || Win.Exists(Win.Join(home, Choices.Name))) Choices.Put(home, Folder, Bad ? new List<SameId>() : Same);
            string r = Win.Join(home, "repaired.dat"), t = r + ".tmp"; if (Fixes.Count > 0 || Allowed.Count > 0 || Begun.Count > 0 || Roots.Count > 0 || Win.Exists(r)) { Win.Delete(t); using (Repairs x = new Repairs(t)) { x.Take(this); if (!x.Write(true)) throw new DmException("The list of repairs cannot be saved: " + x.Problem); } Win.Move(t, r, true); }
            if (Hiding == 0 && Win.Exists(f)) { Win.Delete(f); if (Win.Exists(f)) throw new DmException("Anonymise could not be switched off. The file cannot be deleted: " + f); }
        }
    }

    // The row in the database, and what waits here to be taken over. It is taken over when the archive is opened, before anything else reads the files
    sealed class SqlHolds
    {
        const string Base = "sql-holds.txt", Next = "sql-holds.dat", First = "sql-first.txt"; public static readonly Key K = SqlTab.KeyOf("holds");
        public static SqlRow Row(string text) { byte[] b = Encoding.UTF8.GetBytes(text); Key k = Key.New(); k.Add(b, 0, b.Length); return SqlTab.Holds.Row(K, (long)(k.A ^ k.B * 3), TagCoder.Zip(b, b.Length)); }
        public static string Open(SqlRow r) { try { string t = Encoding.UTF8.GetString(TagCoder.Unzip(r[1] as byte[])); if (Row(t).H != r.H) throw new InvalidDataException(); return t; } catch (Exception) { throw new DmException("The list of images that are held is damaged in the database"); } }
        // What this computer and the database had when they were the same: the archive, the row and the text here
        public static string[] Known(string home, string arch) { try { string f = Win.Join(home, Base); if (!File.Exists(f)) return null; string[] p = File.ReadAllText(f).Split('\t'); return p.Length == 4 && p[0] == arch ? p : null; } catch (IOException) { return null; } }
        public static void Know(string home, string arch, long db, string own) { Saver.Write(Win.Join(home, Base), arch + "\t" + db.ToString("x") + "\t" + own + "\t"); }
        // strict: this computer has written the row itself but does not know it any more, so nothing of either is let go
        public static void Wait(string home, string arch, string root, SqlRow r, bool strict) { HoldSet.Read(Open(r), root); Saver.Write(Win.Join(home, Next), arch + "\t" + r.H.ToString("x") + "\t" + (strict ? 1 : 0) + "\t" + root + "\n" + Open(r)); }
        // An archive that was opened from the database: nothing is sent before everything has been read from there once
        // One line for each archive in a database, so another database never takes the stop away
        public static void Fresh(string home, string arch) { Together(home); string f = Win.Join(home, First); if (arch.Length == 0) arch = "?"; List<string> l = File.Exists(f) ? File.ReadAllLines(f).ToList() : new List<string>(); if (l.Contains(arch)) return; l.Add(arch); Saver.Write(f, string.Join("\r\n", l.ToArray())); }
        // The user has said yes to go on without the database for this archive. It counts until the database is read again
        const string Yes = "sql-alone.txt"; public static bool IsAlone(string home) { return File.Exists(Win.Join(home, Yes)); } public static void Alone(string home) { Saver.Write(Win.Join(home, Yes), "yes"); }
        public static void Together(string home) { Win.Delete(Win.Join(home, Yes)); if (IsAlone(home)) throw new IOException("The file cannot be deleted: " + Yes); }
        public static bool IsFresh(string home) { return File.Exists(Win.Join(home, First)); } public static void Ready(string home) { Win.Delete(Win.Join(home, First)); }
        public static void Ready(string home, string arch) { string f = Win.Join(home, First); if (!File.Exists(f)) return; List<string> l = File.ReadAllLines(f).ToList(); if (!l.Remove(arch)) return; if (l.Count == 0) Win.Delete(f); else Saver.Write(f, string.Join("\r\n", l.ToArray())); }
        // The archive whose row waits here to be taken over, or ""
        public static string Waiting(string home) { string f = Win.Join(home, Next); if (!File.Exists(f)) return ""; using (StreamReader r = new StreamReader(f)) { string s = r.ReadLine() ?? ""; return s.Length == 0 ? "?" : s.Split('\t')[0]; } }
        string home, arch, root; long db; bool both; string own; public HoldSet Set;
        // null when nothing waits. Can be done again after a stop in the middle
        public static SqlHolds Take(string home)
        {
            string f = Win.Join(home, Next); if (!File.Exists(f)) return null; string s = File.ReadAllText(f); int n = s.IndexOf('\n'); string[] p = n < 0 ? new string[0] : s.Substring(0, n).Split('\t'); if (p.Length != 4) throw new DmException("What another computer holds could not be read: " + f);
            SqlHolds t = new SqlHolds(); t.home = home; t.arch = p[0]; t.db = long.Parse(p[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture); t.root = p[3]; HoldSet theirs = HoldSet.Read(s.Substring(n + 1), t.root), mine; using (Repairs r = new Repairs(Win.Join(home, "repaired.dat"))) mine = HoldSet.Of(home, r);
            string[] was = Known(home, t.arch); if (was != null && was[1] == p[1]) { t.Set = mine; t.own = was[2]; return t; } t.both = p[2] == "1" || (was == null ? !mine.Empty : was[2] != Row(mine.Text(t.root)).H.ToString("x")); t.Set = t.both ? HoldSet.Both(mine, theirs) : theirs; t.Set.Save(home); return t;
        }
        public void Done(Repairs r) { Know(home, arch, db, own != null ? own : both ? "" : Row(HoldSet.Of(home, r).Text(root)).H.ToString("x")); Win.Delete(Win.Join(home, Next)); }
    }
    // The list of files may be older than the repairs that came from another computer
    sealed class SettleJob : MendJob
    {
        readonly HoldSet h; public SettleJob(Catalog c, State s, HoldSet h) : base(c, s) { this.h = h; }
        public Catalog Go()
        {
            if (h.Fixes.Count == 0 && cat.Repaired == 0 && cat.Held == 0 && !cat.Files.Exists(delegate(Rec r) { return r.Mend; })) return cat; HashSet<string> want = new HashSet<string>(StringComparer.OrdinalIgnoreCase); Dictionary<string, long> print = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (string[] f in h.Fixes) print[f[5]] = long.Parse(f[1], CultureInfo.InvariantCulture); HashSet<Rec> gone = new HashSet<Rec>(); foreach (Rec r in cat.Files) { long p; string s = r.Path; if (!print.TryGetValue(s, out p)) continue; if (State.Print(r.Size, r.Time) == p) want.Add(s); else { Info i; if (Fs.Stat(s, out i) == 0 && State.Print(i.Size, i.Written) == p) gone.Add(r); } }
            List<Rec> more = new List<Rec>(); foreach (KeyValuePair<string, long> k in print) { Info i; if (want.Contains(k.Key) || Fs.Stat(k.Key, out i) != 0 || State.Print(i.Size, i.Written) != k.Value) continue; more.Add(scan.ReadNew(k.Key, i.Size, i.Written)); } Renew(gone, more, null); return Result;
        }
        protected override void Run() { Go(); }
    }
}
