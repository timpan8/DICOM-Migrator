namespace Dm
{
    // What is held, corrected or anonymised in the DICOM folders of this computer. Used by everything that sends without looking at the open folder only: Auto send and PACS to PACS.
    // Only the image IDs are read, and nothing is changed. What cannot be read is an error: then nobody knows what must not be sent
    sealed class FolderHolds
    {
        readonly KeyMap ids = new KeyMap(true, true); readonly List<string> names = new List<string>(); readonly List<int> what = new List<int>();   // what: 0 = held or corrected, or what waits (Waits)
        public string Veil = ""; public readonly List<string> Others = new List<string>(); public int Count { get { return ids.Count; } }   // Veil: the folder where Anonymise is on. Others: folders that are shared with other computers by a database
        // homes: the folder with what is saved about every DICOM folder. open: the one that is open in the window, it is known there. "" = none. veil: only whether Anonymise is on
        public static FolderHolds Of(string homes, string open, bool veil, Func<bool> stop)
        {
            FolderHolds h = new FolderHolds(); foreach (string d in Homes(homes, open)) { if (stop != null && stop()) break; h.Read(d, veil); } return h;
        }
        static List<string> Homes(string homes, string open) { List<string> l = new List<string>(); open = (open ?? "").TrimEnd('\\'); if (homes.Length > 0 && Directory.Exists(homes)) foreach (string d in Directory.GetDirectories(homes)) if (!string.Equals(d.TrimEnd('\\'), open, StringComparison.OrdinalIgnoreCase)) l.Add(d); return l; }
        // The same text as long as nothing has changed that is read here
        public static string Print(string homes, string open) { Key k = Key.New(); foreach (string d in Homes(homes, open)) k.Add(PrintOf(d)); return k.ToString(); }
        internal static string PrintOf(string home) { Key k = Key.New(); k.Add(home); foreach (FileInfo f in new DirectoryInfo(home).GetFiles()) if (!f.Name.StartsWith("catalog", StringComparison.OrdinalIgnoreCase) && !f.Name.StartsWith("report", StringComparison.OrdinalIgnoreCase)) k.Add(f.Name + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks); return k.ToString(); }
        public bool Corrected(Key k) { long v; return ids.Count > 0 && ids.Get(k, out v) && (v & 1) == 1; }
        // Hash64 of the corrected file, 0 = not known
        public ulong Sum(Key k) { long v, w; return ids.Count > 0 && ids.Get(k, out v, out w) ? (ulong)w : 0; }
        public string Why(Key k) { long v; if (ids.Count == 0 || !ids.Get(k, out v)) return ""; string n = names[(int)(v >> 1)]; switch (what[(int)(v >> 1)]) { case Waits.Same: return "The DICOM folder " + n + " has different images with this ID. Open that folder and choose which one to send under Problem files, Same ID"; case Waits.Part: return "The DICOM folder " + n + " has this image, but it is not complete and waits for your choice. Open that folder and look under Repair files"; case Waits.None: return "You chose to send none of the images with this ID in another DICOM folder on this computer (" + n + ")"; } return (v & 1) == 1 ? "This image is corrected in another DICOM folder on this computer (" + n + "). Open that folder and send it from there" : "This image is held in another DICOM folder on this computer (" + n + ")"; }
        // The folder where it is held or corrected. "" = nowhere
        public string Where(Key k) { long v; return ids.Count > 0 && ids.Get(k, out v) ? names[(int)(v >> 1)] : ""; }
        // What waits in the folder without being in the lists of corrections. Held in one folder is held
        internal void ReadWaits(string home)
        {
            Dictionary<Key, int> w = Waits.Of(home); if (w.Count == 0) return; string n = NameOf(home); int[] nr = { -1, -1, -1, -1 }; foreach (KeyValuePair<Key, int> x in w) { long o, z; if (ids.Get(x.Key, out o, out z) && (o & 1) == 0) continue; if (nr[x.Value] < 0) { nr[x.Value] = names.Count; names.Add(n); what.Add(x.Value); } ids.Set(x.Key, (long)nr[x.Value] << 1, 0); }
        }
        internal static string NameOf(string home) { string r = Catalog.RootOf(home); return r.Length == 0 ? home : (Win.Exists(r) ? r : r + ", saved in " + home); }
        internal void Read(string home, bool veil)
        {
            string f = Win.Join(home, "edited.dat"), old = Win.Join(home, "edited.log"), typed = Win.Join(home, "typed.dat"), m; if (State.HidingAt(home, out m) > 0 && Veil.Length == 0) Veil = NameOf(home); if (veil) return;
            if (SqlHolds.IsFresh(home) || SqlFollow.Waits(home)) throw new DmException("What other computers have sent or hold in the DICOM folder " + NameOf(home) + " has not been read from the database. Open that folder first, and look at Send"); if (SqlFollow.Shares(home)) Others.Add(NameOf(home)); ReadWaits(home);
            KeyMap done = new KeyMap(true, true); HashSet<Key> former = new HashSet<Key>(), former2 = new HashSet<Key>(); Key id = new Key(), id2 = new Key(), told = new Key(); long length = 0, length2 = 0, told2 = 0; bool had = false; string[] status = Directory.GetFiles(home, "status-*.dat"); bool text = File.Exists(old), here = File.Exists(f), values = File.Exists(typed); if (!text && !here && !values && status.Length == 0) return;
            // 1: corrected copy, 2: the original was corrected, 4: held, 8: values were typed
            Action<char, Key, long, long> on = delegate(char op, Key k, long n, long sum) { long v, s; if (!done.Get(k, out v, out s)) v = s = 0; long w = v, s0 = s; switch (op) { case 'I': had = true; return; case 'V': if (n == 1) { if (id.A != 0) former.Add(id); id = k; } else former.Add(k); return; case 'Y': told = k; told2 = n; return; case 'C': case 'M': case 'G': v = v & ~4L | 1; s = sum; break; case 'O': v &= ~1L; if ((v & 2) == 0) s = 0; break; case 'W': v |= 2; s = sum; break; case 'N': v |= 4; break; case 'Q': v &= ~4L; break; default: return; } if (v == w && s == s0) return; if (v == 0) done.Remove(k); else done.Set(k, v, s); };
            try
            {
                if (text) { if (here) Look(f, delegate(char op, Key k, string a, string b, long at, long n, long x) { if (op == 'I') had = true; }, out length); if (!had) foreach (string l in File.ReadLines(old)) { if (l.Length < 34 || "CO".IndexOf(l[33]) < 0) continue; Key k; try { k = Key.Parse(l); } catch (Exception) { continue; } on(l[33], k, 0, 0); } }
                if (here) Look(f, delegate(char op, Key k, string a, string b, long at, long n, long x) { on(op, k, n, x); }, out length);
                foreach (string s in status) { Key k; long n; if (Journal.Peek(s, out k, out n) && !(k.Equals(id) ? length >= n : former.Contains(k))) throw new InvalidDataException("the list of corrections is missing or not complete"); }
                if (values) Look(typed, delegate(char op, Key k, string a, string b, long at, long n, long x) { if (op == 'V') { if (n == 1) { if (id2.A != 0) former2.Add(id2); id2 = k; } else former2.Add(k); return; } if (op != 'N') return; long v, s; if (!done.Get(k, out v, out s)) v = s = 0; long w = a.IndexOf(':') >= 0 ? v | 8 : v & ~8L; if (w == v) return; if (w == 0) done.Remove(k); else done.Set(k, w, s); }, out length2);
                if (told.A != 0 && !(told.Equals(id2) ? length2 >= told2 : former2.Contains(told))) throw new InvalidDataException("the list of typed values is missing or not complete");
            }
            catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException || e is InvalidDataException || e is IndexOutOfRangeException || e is ArgumentException)) throw; throw new DmException("What is held or corrected in the DICOM folder " + NameOf(home) + " cannot be read. Open that folder first. " + e.Message); }
            if (done.Count == 0) return; int nr = names.Count; names.Add(NameOf(home)); what.Add(0); long o, y, z; foreach (KeyValuePair<Key, long> x in done.All()) { done.Get(x.Key, out y, out z); bool held = (y & 4) != 0; long s; if (!ids.Get(x.Key, out o, out s) || (o & 1) == 1 && held) ids.Set(x.Key, (long)nr << 1 | (held ? 0 : 1L), z); else if ((o & 1) == 1 && s != z) ids.Set(x.Key, o, 0); }   // held in one folder is held. Two different corrected images: nobody knows which one
        }
        static void Look(string f, Journal.Line on, out long length) { if (!Journal.Look(f, on, out length)) throw new InvalidDataException(Path.GetFileName(f) + " is damaged"); }
    }

    // What waits for the user in a DICOM folder without being in the lists of corrections: different images with the same ID, and images that are not complete.
    // It is saved beside the catalogue every time that is saved, so that a folder that is not open can be asked without reading the whole catalogue
    static class Waits
    {
        internal const string Name = "waits.dat"; const int Version = 1; public const int Same = 1, Part = 2, None = 3;
        // Which catalogue and which choices it was made from. When they are not the same any more, it is made again
        static ulong[] Mark(string home) { List<ulong> l = new List<ulong>(); foreach (string n in new string[] { Catalog.Name, Choices.Name }) { Info i; bool yes = Fs.Stat(Win.Join(home, n), out i) == 0; l.Add(yes ? (ulong)i.Size : ulong.MaxValue); l.Add(yes ? (ulong)i.Written : 0); } return l.ToArray(); }
        static Dictionary<Key, int> In(Catalog c)
        {
            Dictionary<Key, int> d = new Dictionary<Key, int>(); foreach (Rec r in c.Files) { if (r.Kind != Kind.Clash && r.Kind != Kind.Held || r.Sop.A == 0) continue; int w = r.Kind == Kind.Held ? Part : SameWhy.Waits(r) ? Same : r.Why == SameWhy.NoneWhy ? None : 0, o; if (w == 0) continue; if (!d.TryGetValue(r.Sop, out o) || w < o) d[r.Sop] = w; } return d;
        }
        // Nothing is lost when it cannot be saved: then the catalogue is read
        internal static void Save(Catalog c) { Save(c.Home, In(c), Mark(c.Home)); }
        static void Save(string home, Dictionary<Key, int> d, ulong[] mark)
        {
            string to = Win.Join(home, Name), t = to + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp"; try
            {
                Pen p = new Pen(); foreach (ulong m in mark) p.Long(m); p.Var((ulong)d.Count); foreach (KeyValuePair<Key, int> x in d) { p.Byte(x.Value); p.Key(x.Key); } p.Close();
                using (FileStream f = new FileStream(t, FileMode.Create, FileAccess.Write, FileShare.None)) { f.Write(BitConverter.GetBytes(Version), 0, 4); f.Write(p.B, 0, p.N); f.Flush(true); } Win.Move(t, to, true);
            }
            catch (Exception) { Win.Delete(t); Win.Delete(to); }
        }
        static Dictionary<Key, int> Read(string home, out ulong[] mark)
        {
            mark = new ulong[4]; try
            {
                using (FileStream f = new FileStream(Win.Join(home, Name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    byte[] v = new byte[4], b = null; int n, p = 0; if (f.Read(v, 0, 4) < 4 || BitConverter.ToInt32(v, 0) != Version || !Pen.Next(f, ref b, out n)) return null; for (int i = 0; i < 4; i++) mark[i] = Pen.Get(b, ref p);
                    int many = (int)Pen.GetVar(b, ref p); if (n != p + 17L * many) return null; Dictionary<Key, int> d = new Dictionary<Key, int>(many); for (int i = 0; i < many; i++) { int w = b[p++]; if (w < Same || w > None) return null; d[Pen.GetKey(b, ref p)] = w; } return d;
                }
            }
            catch (Exception) { return null; }
        }
        // For a folder from an earlier version, or after a crash, the catalogue is read, once. That can take a while, so never on the thread of the window
        internal static Dictionary<Key, int> Of(string home)
        {
            string p = Win.Join(home, Catalog.Name); ulong[] was, now = Mark(home); Dictionary<Key, int> d = Read(home, out was); bool cat = File.Exists(p); if (d != null && (!cat || was.SequenceEqual(now))) return d; if (!cat) return new Dictionary<Key, int>();
            Catalog c = new Catalog(); c.Home = home; string no = ""; try { Reader r = new Reader(false); r.Read(p); if (r.Ended) { c.Root = r.Root; c.Files = r.Files; c.Metas = r.Metas; c.Count(); } else no = "The list of files is damaged or from an older version"; } catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)) throw; no = e.Message; }
            if (no.Length > 0) throw new DmException("What waits for a choice in the DICOM folder " + FolderHolds.NameOf(home) + " cannot be read. Open that folder and scan it first. " + no); d = In(c); Save(home, d, now); return d;
        }
    }

    // The same for the DICOM folder that is open in the window, while something is sent from another place. A new choice or a new scan is seen within a second
    sealed class OpenWaits
    {
        readonly string home; readonly object gate = new object(); FolderHolds h = new FolderHolds(); long size = -2, time; int at; bool begun; string bad = "";
        public OpenWaits(string home) { this.home = home ?? ""; }
        FolderHolds Now()
        {
            if (home.Length == 0) return h; lock (gate)
            {
                int t = Environment.TickCount; if (begun && unchecked(t - at) < 1000) return h; begun = true; at = t; Info i; bool yes = Fs.Stat(Win.Join(home, Waits.Name), out i) == 0; if (yes && i.Size == size && i.Written == time && bad.Length == 0) return h;
                try { FolderHolds n = new FolderHolds(); n.ReadWaits(home); h = n; bad = ""; size = yes ? i.Size : -1; time = yes ? i.Written : 0; } catch (DmException e) { bad = e.Message; } return h;
            }
        }
        public bool Any { get { return Now().Count > 0 || bad.Length > 0; } }
        public string Why(Key k) { FolderHolds n = Now(); return bad.Length > 0 ? bad : n.Why(k); }
    }

    // The same as FolderHolds, but each folder is kept apart: a batch of a backup is itself such a folder, and its own corrections do not stop it
    sealed class HoldBook
    {
        readonly Dictionary<string, KeyValuePair<string, FolderHolds>> all = new Dictionary<string, KeyValuePair<string, FolderHolds>>(StringComparer.OrdinalIgnoreCase); List<FolderHolds> now = new List<FolderHolds>(); public readonly List<string> Others = new List<string>();
        // skip: the folder that is sent, and the one that is open. mates: the batches of the same backup, which wait for their own reasons. Only what has changed is read again
        public void Read(string homes, ICollection<string> skip, ICollection<string> mates, Func<bool> stop)
        {
            List<FolderHolds> l = new List<FolderHolds>(); Others.Clear(); if (homes.Length > 0 && Directory.Exists(homes)) foreach (string d in Directory.GetDirectories(homes))
                {
                    if (stop()) return; if (skip.Contains(d) || mates.Contains(d) && (SqlHolds.IsFresh(d) || SqlFollow.Waits(d))) continue; string p = FolderHolds.PrintOf(d); KeyValuePair<string, FolderHolds> x; if (!all.TryGetValue(d, out x) || x.Key != p) { FolderHolds h = new FolderHolds(); h.Read(d, false); all[d] = x = new KeyValuePair<string, FolderHolds>(p, h); } if (x.Value.Count > 0) l.Add(x.Value); if (!mates.Contains(d)) Others.AddRange(x.Value.Others);
                } now = l;
        }
        // "" or why it must not be sent. sum: Hash64 of the file, only asked for when it matters. mine: it is corrected in the folder that is sent
        public string Why(Key k, bool mine, Func<ulong> sum)
        {
            string s = ""; foreach (FolderHolds h in now) { string w = h.Why(k); if (w.Length == 0) continue; if (!h.Corrected(k)) return w; if (mine || s.Length > 0) continue; ulong a = h.Sum(k); if (a == 0 || a != sum()) s = w; } return s;
        }
    }
}
