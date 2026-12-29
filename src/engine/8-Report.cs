namespace Dm
{
    // Something that was done: a scan, a change, a send or a comparison. N holds numbers, see Report.Read
    public sealed class Deed
    {
        public int Id, How; public string What = "", Title = "", Note = ""; public DateTime At; public double Seconds; public long[] N = new long[6]; internal Job J; internal long Told = -1;   // How: 0 = runs, 1 = done, 2 = stopped, 3 = failed
    }

    // The report of one DICOM folder and one PACS. Only holds what the PACS has answered and a list of what was done. Everything else is counted from the catalogue.
    // The answer for an image is three bits in Rec. In the file it is tied to the ID, size and time of the image, so an image that was changed is not checked any more.
    // Never throws and never stops the sending. All blocks in the file have a check number
    public sealed class Report : INotes
    {
        // 1 = in the PACS, 2 = missing, 3 = different, 4 = in the PACS but was wrong before, 5 = not checked but was wrong before, 6 = in the PACS, but the study has other values there
        internal const int Mask = Rec.Checks; const int Version = 1; readonly string file, target; FileStream f; Pen now = new Pen(), busy = new Pen(); long end, dirtyTo, hardAt; bool must, closed; readonly object gate = new object(), io = new object();
        readonly List<Deed> deeds = new List<Deed>(); int nextId = 1; Answers kept; Dictionary<Sum, long[]> by = new Dictionary<Sum, long[]>(); Sum lastSum; long[] lastN; int version;
        public volatile string Problem = "", Warning = "";   // why it cannot be saved now, and what was wrong with the file
        public int Changes { get { return Volatile.Read(ref version); } }

        // Answers by image while the file is read. One number per image: what identifies it with the answer in the last four bits
        sealed class Answers
        {
            ulong[] v; public int Count; public long Read; public Answers(long room) { v = new ulong[(int)Math.Min(0x7FEFFFFF / 8, Math.Max(64, room * 3 / 2))]; }
            static int Slot(ulong x, int n) { return (int)((x >> 32) * (ulong)n >> 32); }
            static bool Look(ulong[] v, ulong x, out int i) { i = Slot(x, v.Length); while (v[i] != 0) { if ((v[i] ^ x) < 16) return true; if (++i == v.Length) i = 0; } return false; }
            public void Set(ulong x, int code) { int i; if (!Look(v, x, out i)) { if (Count * 4L >= v.Length * 3L) { ulong[] b = new ulong[(int)Math.Min(0x7FEFFFFF, v.Length * 2L)]; int t; foreach (ulong o in v) if (o != 0) { Look(b, o, out t); b[t] = o; } v = b; Look(v, x, out i); } Count++; } v[i] = x | (uint)code; Read++; }
            public int Get(ulong x) { int i; return Look(v, x, out i) ? (int)(v[i] & 15) : 0; }
            public IEnumerable<ulong> All() { foreach (ulong o in v) if ((o & 7) != 0) yield return o; }
        }
        static ulong Print(Rec r) { ulong x = (r.Sop.A ^ r.Sop.B * 0x9E3779B97F4A7C15UL) * 0xD6E8FEB86659FD93UL; x ^= x >> 32; x = (x ^ (ulong)r.Size) * 0xC2B2AE3D27D4EB4FUL; x ^= x >> 29; x = (x ^ (ulong)r.Time) * 0x9E3779B97F4A7C15UL; x ^= x >> 32; x *= 0xD6E8FEB86659FD93UL; x &= ~15UL; return x == 0 ? 1UL << 40 : x; }
        internal static int Of(Rec r) { return !r.Is(Mask) ? 0 : (r.Is(1 << 17) ? 1 : 0) | (r.Is(1 << 18) ? 2 : 0) | (r.Is(1 << 19) ? 4 : 0); }
        public static bool Wrong(Rec r) { int c = Of(r); return c == 2 || c == 3; }
        static bool Told(int c) { return c > 0 && c < 5 || c == 6; }
        // It still needs a correction, or the PACS kept its old version. What the PACS has is then not what it should have, whatever it answers
        static bool Off(Rec r) { return r.Need || (r.Kept && !r.Sent); }

        public Report(string home, string target)
        {
            this.target = target; StringBuilder s = new StringBuilder(); foreach (char c in target) s.Append(char.IsLetterOrDigit(c) || c == '-' ? c : '_'); file = Win.Join(home, "report-" + s + ".dat");
            lock (io) { try { Directory.CreateDirectory(home); Open(); } catch (Exception e) { Problem = e.Message; if (f != null) f.Dispose(); f = null; if (kept == null) kept = new Answers(0); } }
        }

        // ---- the file
        void Open()
        {
            Win.Delete(file + ".tmp"); f = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 4096); int holes; bool newer; kept = Load(true, out holes, out newer);
            if (holes > 0 || newer) Aside(newer); else if (end == 0) { Pen p = new Pen(); Top(p); p.Close(); f.SetLength(0); f.Write(p.B, 0, p.N); f.Flush(true); end = dirtyTo = p.N; } else { if (f.Length > end) f.SetLength(end); dirtyTo = end; if (kept.Read > 2L * kept.Count + 100000) { try { Renew(); } catch (Exception) { if (f == null) Again(); } } }
            foreach (Deed d in deeds) if (d.How == 0 && d.J == null) { d.How = 2; d.Note = "Interrupted"; }
        }
        void Again() { f = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 4096); end = dirtyTo = f.Length; }
        void Top(Pen p) { p.Byte('H'); p.Byte(Version); p.Str(target); }
        // Reads all that is whole. holes: damaged places. The end of a block that was being written during a power failure is not damage
        Answers Load(bool withDeeds, out int holes, out bool newer)
        {
            holes = 0; newer = false; Answers t = new Answers(f.Length / 9); byte[] b = null; int n; end = 0; f.Position = 0;
            while (true)
            {
                long at = f.Position; if (Pen.Next(f, ref b, out n)) { try { if (!Parse(b, 0, n, t, withDeeds)) { newer = true; return t; } } catch (Exception) { holes++; } end = f.Position; f.Position = end; continue; }
                if (at >= f.Length) break; bool torn = Torn(at); if (Pen.Find(f, at + 1)) { holes++; continue; } if (!torn) holes++; break;
            }
            return t;
        }
        bool Torn(long at)
        {
            byte[] h = new byte[16]; f.Position = at; int n = f.Read(h, 0, 16); if (n < 16) return true; int p = 0; ulong a = Pen.Get(h, ref p), c = Pen.Get(h, ref p); if (a == 0 && c == 0) return true; byte[] sign = { 0x44, 0x4D, 0x42, 0x31 }; for (int i = 0; i < 4; i++) if (h[i] != sign[i]) return false; return (long)(a >> 32) > f.Length - at - 16;
        }
        bool Parse(byte[] b, int p, int e, Answers t, bool withDeeds)
        {
            while (p < e)
            {
                int op = b[p++]; if ((op & 0xF0) == 0x10) { t.Set(Pen.Get(b, ref p), op & 15); continue; }
                if (op == 'H') { if (b[p++] > Version) return false; p = Pack.Next(b, p); continue; } if (op != 'D') throw new InvalidDataException();
                Deed d = new Deed(); d.Id = (int)Pen.GetVar(b, ref p); d.How = b[p++]; d.At = DateTime.FromBinary((long)Pen.Get(b, ref p)); d.Seconds = Pen.GetVar(b, ref p) / 10.0; d.What = Pack.Get(b, p); p = Pack.Next(b, p); d.Title = Pack.Get(b, p); p = Pack.Next(b, p); d.Note = Pack.Get(b, p); p = Pack.Next(b, p); for (int i = 0; i < d.N.Length; i++) d.N[i] = (long)Pen.GetVar(b, ref p);
                if (!withDeeds) continue; int k = deeds.Count - 1; while (k >= 0 && deeds[k].Id != d.Id) k--; if (k >= 0) deeds[k] = d; else deeds.Add(d); if (d.Id >= nextId) nextId = d.Id + 1;
            }
            return true;
        }
        static void Put(Pen p, Deed d) { p.Byte('D'); p.Var((ulong)d.Id); p.Byte(d.How); p.Long((ulong)d.At.ToBinary()); p.Var((ulong)Math.Max(0, d.Seconds * 10)); p.Str(d.What); p.Str(d.Title); p.Str(d.Note); foreach (long n in d.N) p.Var((ulong)Math.Max(0, n)); }
        // A damaged file is kept beside the new one, which gets everything that could be read
        void Aside(bool newer)
        {
            f.Dispose(); f = null; string to = file + (newer ? ".newer-" : ".damaged-") + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture); Win.Move(file, to, true);
            try { Renew(); } catch (Exception) { if (f == null) { Win.Move(to, file, true); Again(); } throw; }
            Warning = newer ? "The report was made by a newer version of the program and cannot be read here. A new one is started. The old one is kept as " + to : "A part of the report was damaged. Everything that could be read is still here. Images in the damaged part are shown as not checked, so compare again. The damaged file is kept as " + to;
        }
        // Writes a new and shorter file and puts it in the place of the old one
        void Renew()
        {
            string t = file + ".tmp"; long n; Pen p = new Pen(); Top(p);
            using (FileStream o = new FileStream(t, FileMode.Create, FileAccess.Write, FileShare.None, 4096)) { foreach (Deed d in deeds) Put(p, d); foreach (ulong x in kept.All()) { p.Byte(0x10 | (int)(x & 15)); p.Long(x & ~15UL); if (p.N > 1 << 20) { p.Close(); o.Write(p.B, 0, p.N); p.Clear(); } } if (!p.Empty) { p.Close(); o.Write(p.B, 0, p.N); } o.Flush(true); n = o.Length; }
            if (f != null) f.Dispose(); f = null; Win.Move(t, file, true); Again(); end = dirtyTo = n;
        }
        // Never throws. What could not be written is kept in memory and tried again the next time
        public bool Write(bool hard)
        {
            lock (io)
            {
                if (closed) return false; try
                {
                    if (f == null) Again(); while (true)
                    {
                        bool safe = false; if (busy.Empty) lock (gate) { Pen x = busy; busy = now; now = x; safe = must; must = false; } if (safe) hard = true; if (busy.Empty) break;
                        busy.Close(); try { f.Position = end; f.Write(busy.B, 0, busy.N); f.Flush(); } catch (Exception) { if (hard) lock (gate) must = true; throw; } end += busy.N; busy.Clear();
                    }
                    long ms = System.Diagnostics.Stopwatch.GetTimestamp() / (System.Diagnostics.Stopwatch.Frequency / 1000); if (dirtyTo < end && (hard || ms - hardAt > 5000)) { try { f.Flush(true); } catch (Exception) { lock (gate) must = true; throw; } hardAt = ms; dirtyTo = end; } Problem = ""; return true;
                }
                catch (Exception e) { Problem = e.Message; return false; }
            }
        }
        // Called every second by State. Also ends the notes about jobs that are done
        public void Beat() { Look(); Write(false); }
        public void Dispose() { Look(); Write(true); lock (io) { closed = true; if (f != null) { f.Dispose(); f = null; } } }

        // ---- images
        // In the PACS, missing, different, was wrong before and is right now, sent and checked, in the PACS without being sent from here, in the PACS with other values
        static void Add(long[] n, int c, bool sent, int k) { if (!Told(c)) return; if (c == 1 || c == 4) n[0] += k; else n[c == 6 ? 6 : c - 1] += k; if (c == 4) n[3] += k; if (sent) n[4] += k; else if (c == 1 || c == 4) n[5] += k; }
        void Mark(Rec r, int c)
        {
            int o = Of(r); if (o == c) return; bool sent = r.Sent; r.Change(Mask, c << 17); Sum s = r.M == null ? null : r.M.Sum; if (s != null && !r.Dup) { if (s != lastSum) { if (!by.TryGetValue(s, out lastN)) by[s] = lastN = new long[7]; lastSum = s; } Add(lastN, o, sent, -1); Add(lastN, c, sent, 1); }
            now.Byte(0x10 | c | (sent ? 8 : 0)); now.Long(Print(r)); version++;
        }
        // The image is changed or sent again, so the old answer says nothing. Called before the image is marked as sent or not sent
        public void Uncheck(Rec r) { lock (gate) { int o = Of(r); if (o == 0 || o == 5) return; Mark(r, o == 1 ? 0 : 5); must = true; } }
        // What the PACS answered about a study. When it is not known which images are missing, all of them count as missing, because all have to be sent again
        public void Take(StudyRow s, Deed d)
        {
            int n = s.Files.Count, right = 0, gone = 0, odd = 0, other = 0; bool all = s.Status == "Complete" || s.Status == VerifyJob.OtherValues || s.Status.Contains("same ID as another image"), differs = s.Status.StartsWith("Differ", StringComparison.Ordinal), known = s.Gone != null;
            // A number that matches does not prove that it is the right images. Then nothing is said about them
            if (s.Status.StartsWith("Error", StringComparison.Ordinal) || (!all && !differs && !known && s.There >= s.Here)) { lock (gate) if (d != null) d.N[s.Status.StartsWith("Error", StringComparison.Ordinal) ? 3 : 4] += n; return; }
            bool same = s.Values != null && s.Values.StartsWith("The same", StringComparison.Ordinal);   // other values from an earlier comparison stay until the values have been compared again
            HashSet<Rec> no = !all && known ? new HashSet<Rec>(s.Gone) : null;
            lock (gate) { for (int i = s.Files.Offset; i < s.Files.Offset + n; i++) { Rec r = s.Files.Array[i]; if (Off(r)) continue; int c = differs ? 3 : (all || (no != null && !no.Contains(r)) ? (s.Other || s.Status == VerifyJob.OtherValues ? 6 : 1) : 2); if (c == 1 && !same && Of(r) == 6) c = 6; if (c == 1) right++; else if (c == 2) gone++; else if (c == 6) other++; else odd++; Mark(r, c == 1 && Of(r) > 1 ? 4 : c); } if (d != null) { d.N[0] += right; d.N[1] += gone; d.N[2] += odd; d.N[5] += other; } }
        }
        // Marks what is known about the images of a catalogue. Called by State.Apply, after it has marked what is sent
        public void Apply(Catalog c)
        {
            Write(false); lock (io)
            {
                Answers t = kept; kept = null; if (t == null) { int h; bool w; long e = end; try { if (f == null) throw new IOException(Problem); t = Load(false, out h, out w); } catch (Exception x) { Problem = x.Message; t = new Answers(0); } end = Math.Max(e, end); }
                lock (gate)
                {
                    if (!busy.Empty) Parse(busy.B, 16, busy.N, t, false); if (!now.Empty) Parse(now.B, 16, now.N, t, false); List<Rec> l = c.Files; int parts = Math.Max(1, Math.Min(Environment.ProcessorCount, l.Count / 20000)); Dictionary<Sum, long[]>[] sums = new Dictionary<Sum, long[]>[parts]; Thread[] th = new Thread[parts];
                    for (int i = 0; i < parts; i++) { int k = i; th[i] = new Thread(delegate() { sums[k] = Part(l, (int)((long)l.Count * k / parts), (int)((long)l.Count * (k + 1) / parts), t); }, 256 * 1024); th[i].IsBackground = true; th[i].Start(); } foreach (Thread x in th) x.Join();
                    by = new Dictionary<Sum, long[]>(); lastSum = null; foreach (Dictionary<Sum, long[]> d in sums) if (d != null) foreach (KeyValuePair<Sum, long[]> k in d) { long[] n; if (!by.TryGetValue(k.Key, out n)) by[k.Key] = k.Value; else for (int i = 0; i < n.Length; i++) n[i] += k.Value[i]; } version++;
                }
            }
        }
        static Dictionary<Sum, long[]> Part(List<Rec> l, int from, int to, Answers t)
        {
            Dictionary<Sum, long[]> d = new Dictionary<Sum, long[]>(); Sum last = null; long[] n = null; bool any = t.Count > 0;
            for (int i = from; i < to; i++)
            {
                Rec r = l[i]; int c = 0; if (any && r.Ok && !r.Dup) { int v = t.Get(Print(r)); c = v & 7; if (Told(c) && (v & 8) != 0 != r.Sent) c = c == 1 ? 0 : 5; }   // sent or not sent since the answer came
                r.Change(Mask, c << 17); if (c == 0 || r.M == null || r.M.Sum == null) continue; if (r.M.Sum != last) { last = r.M.Sum; if (!d.TryGetValue(last, out n)) d[last] = n = new long[7]; } Add(n, c, r.Sent, 1);
            }
            return d;
        }
        // Images that wait for a correction or that the PACS has an old version of, by clinic name: held, of them sent, right, missing, different, sent and checked, right without being sent, kept, and last other values.
        // State does not count these per clinic. All images are gone through, but only when there are such images and something has changed. After ten seconds it is done again in any case
        Dictionary<string, long[]> off = new Dictionary<string, long[]>(); string offKey = ""; Catalog offOf; double offAt;
        public Dictionary<string, long[]> Offs(Catalog c, State st)
        {
            if (st.NeedCount == 0 && st.KeptCount == 0) return new Dictionary<string, long[]>(); string key = st.NeedCount + " " + st.KeptCount + " " + st.ResentCount + " " + Changes; double now = Mono.Now.Ticks / 1e7; lock (offGate) if (offOf == c && offKey == key && now - offAt < 10) return off;
            List<Rec> l = c.Files; int parts = Math.Max(1, Math.Min(Environment.ProcessorCount, l.Count / 20000)); Dictionary<Sum, long[]>[] sums = new Dictionary<Sum, long[]>[parts]; Thread[] th = new Thread[parts]; for (int i = 0; i < parts; i++) { int k = i; th[i] = new Thread(delegate() { sums[k] = OffPart(l, (int)((long)l.Count * k / parts), (int)((long)l.Count * (k + 1) / parts)); }, 256 * 1024); th[i].IsBackground = true; th[i].Start(); } foreach (Thread x in th) x.Join();
            Dictionary<string, long[]> o = new Dictionary<string, long[]>(StringComparer.Ordinal); foreach (Dictionary<Sum, long[]> d in sums) foreach (KeyValuePair<Sum, long[]> k in d) { long[] n; if (!o.TryGetValue(k.Key.Name, out n)) o[k.Key.Name] = n = new long[9]; for (int i = 0; i < 9; i++) n[i] += k.Value[i]; } lock (offGate) { off = o; offKey = key; offOf = c; offAt = now; } return o;
        }
        readonly object offGate = new object();
        static Dictionary<Sum, long[]> OffPart(List<Rec> l, int from, int to)
        {
            Dictionary<Sum, long[]> d = new Dictionary<Sum, long[]>(); for (int i = from; i < to; i++)
            {
                Rec r = l[i]; if (!r.Is(Rec.Needs | Rec.Keeps) || !Off(r) || !r.Ok || r.Dup || r.M == null || r.M.Sum == null) continue; long[] n; if (!d.TryGetValue(r.M.Sum, out n)) d[r.M.Sum] = n = new long[9]; int c = Of(r); if (!r.Need) { n[7]++; } else { n[0]++; if (r.Sent) n[1]++; }
                if (c == 1 || c == 4) n[2]++; else if (c == 2) n[3]++; else if (c == 3) n[4]++; else if (c == 6) n[8]++; if (Told(c)) { if (r.Sent) n[5]++; else if (c == 1 || c == 4) n[6]++; }
            }
            return d;
        }
        // Clinic name in the files -> right, missing, different, fixed, sent and checked, right without being sent, other values
        public Dictionary<string, long[]> Counts() { Dictionary<string, long[]> o = new Dictionary<string, long[]>(StringComparer.Ordinal); lock (gate) foreach (KeyValuePair<Sum, long[]> k in by) { long[] n; if (!o.TryGetValue(k.Key.Name, out n)) o[k.Key.Name] = n = new long[7]; for (int i = 0; i < n.Length; i++) n[i] += k.Value[i]; } return o; }

        // ---- what was done
        // Notes that a job has started. Nothing more has to be said: its numbers are read while it runs and when it ends. what: only for sending, "Send again" or "Trial round"
        public Deed Begin(Job j, string what, string note)
        {
            ISending snd = j as ISending; if (j is Scanner) what = "Scan"; else if (j is VerifyJob) what = "Compare"; else if (snd != null) what = what.Length > 0 ? what : snd.What; else if ((j is EditJob && j.Title != "Test run") || j is FixJob || j is RepairJob || j is RestoreJob || (j is SortJob && j.Title == "Moving files") || j is TagSave) what = "Change"; else return null;
            lock (gate) foreach (Deed o in deeds) if (o.J == j) return o; Deed d = new Deed(); d.What = what; d.Title = j.Title; d.Note = note ?? ""; d.At = DateTime.Now; d.J = j; lock (gate) { d.Id = nextId++; deeds.Add(d); Put(now, d); must = true; version++; } VerifyJob v = j as VerifyJob; if (v != null) v.Found = delegate(StudyRow s) { Take(s, d); }; return d;
        }
        void Read(Deed d)
        {
            Job j = d.J; long[] n = d.N; Scanner sc = j as Scanner; ISending se = j as ISending; EditJob ed = j as EditJob; FixJob fx = j as FixJob; RepairJob rj = j as RepairJob; d.Seconds = j.Seconds;
            if (sc != null) { Catalog c = sc.Result; if (!j.Running) { n[0] = c.Images; n[1] = c.Broken; n[2] = c.Dups; n[3] = c.Others; n[4] = c.Zips; } } else if (se != null) { n[1] = Interlocked.Read(ref j.Failed); n[0] = Math.Max(0, Interlocked.Read(ref j.Done) - n[1]); n[2] = Interlocked.Read(ref j.Bytes); }
            else if (ed != null) { n[1] = j.Failed; n[0] = Math.Max(0, ed.Changed - j.Failed); } else if (fx != null) { n[0] = fx.Made; n[1] = j.Failed; } else if (rj != null) { n[0] = rj.Made; n[1] = j.Failed; } else if (!(j is VerifyJob)) { n[1] = j.Failed; n[0] = Math.Max(0, j.Done - j.Failed); }
        }
        void Look()
        {
            lock (gate) foreach (Deed d in deeds)
            {
                if (d.J == null || d.J.Began == DateTime.MinValue) continue; bool runs = d.J.Running; Read(d); if (!runs) { d.How = d.J.Error.Length > 0 ? 3 : (d.J.Stop ? 2 : 1); if (d.How == 3) d.Note = d.J.Error; if (d.J is ISending && ((ISending)d.J).Answers != null) foreach (StudyRow a in ((ISending)d.J).Answers) Take(a, null); d.J = null; } else if (d.Told >= 0 && d.Seconds - d.Told < 20) continue; d.Told = (long)d.Seconds; Put(now, d); version++;   // now and then, so a power failure does not hide how far it came
            }
        }
        public List<Deed> Deeds() { Look(); lock (gate) return deeds.Select(delegate(Deed d) { Deed x = new Deed(); x.Id = d.Id; x.How = d.How; x.What = d.What; x.Title = d.Title; x.Note = d.Note; x.At = d.At; x.Seconds = d.Seconds; x.N = (long[])d.N.Clone(); return x; }).ToList(); }
        // How many problem files are gone since the scans that found them. i: 1 = broken, 2 = extra copies, 3 = not DICOM, 4 = archives
        internal static long Gone(List<Deed> l, int i) { long sum = 0, last = 0; foreach (Deed d in l) if (d.What == "Scan" && d.How == 1) { if (d.N[i] < last) sum += last - d.N[i]; last = d.N[i]; } return sum; }
    }

    // ---- what the page shows
    public sealed class ReportRow : Row
    {
        string ae = "", st = "", lv = ""; long im, se, ri, wr, no; public string Name { get; set; } public string Ae { get { return ae; } set { if (ae != value) { ae = value; P("Ae"); } } } public string Status { get { return st; } set { if (st != value) { st = value; P("Status"); } } } public string Level { get { return lv; } set { if (lv != value) { lv = value; P("Level"); } } }
        public long Images { get { return im; } set { if (im != value) { im = value; P("Images"); } } } public long Sent { get { return se; } set { if (se != value) { se = value; P("Sent"); } } } public long Right { get { return ri; } set { if (ri != value) { ri = value; P("Right"); } } } public long Wrong { get { return wr; } set { if (wr != value) { wr = value; P("Wrong"); } } } public long NotSent { get { return no; } set { if (no != value) { no = value; P("NotSent"); } } }
        public long ErrorN { get { return Errors; } } public long Missing, Differs, Unchecked, Errors, Checked, Held, Kept, Waits, Values; /* Values: in the PACS, but with other values */ public bool On = true; public bool Total { get; set; }
        // Nothing is said about images that have not been compared
        string T(long n) { return Checked > 0 ? n.ToString("N0", CultureInfo.InvariantCulture) : "-"; } public string RightText { get { return T(ri); } } public string WrongText { get { return T(wr); } }
        internal void From(ReportRow r) { Ae = r.Ae; Images = r.Images; Sent = r.Sent; Right = r.Right; Wrong = r.Wrong; NotSent = r.NotSent; Status = r.Status; Level = r.Level; Missing = r.Missing; Differs = r.Differs; Unchecked = r.Unchecked; Errors = r.Errors; Checked = r.Checked; Held = r.Held; Kept = r.Kept; Waits = r.Waits; Values = r.Values; On = r.On; P("RightText"); P("WrongText"); P("ErrorN"); }
    }
    // Key: missing, unchecked, unsent, clinic, broken, zip, dup, other
    public sealed class TodoRow : Row
    {
        string text = "", left = "", done = "", lv = ""; public string Key { get; set; } public string Text { get { return text; } set { if (text != value) { text = value; P("Text"); } } } public string Left { get { return left; } set { if (left != value) { left = value; P("Left"); } } } public string Fixed { get { return done; } set { if (done != value) { done = value; P("Fixed"); } } } public string Level { get { return lv; } set { if (lv != value) { lv = value; P("Level"); } } } public long N, NFixed; public string Go { get; set; }
        internal void From(TodoRow r) { Text = r.Text; Left = r.Left; Fixed = r.Fixed; Level = r.Level; N = r.N; NFixed = r.NFixed; }
    }
    public sealed class DeedRow : Row
    {
        string t = ""; public int Id; public string When { get; set; } public string What { get; set; } public string Text { get { return t; } set { if (t != value) { t = value; P("Text"); } } }
        static string N(long n) { return n.ToString("N0", CultureInfo.InvariantCulture); } static string N(long n, string one) { return N(n) + " " + one + (n == 1 ? "" : "s"); }
        public DeedRow(Deed d)
        {
            Id = d.Id; When = d.At.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); What = d.What; long[] n = d.N; List<string> l = new List<string>(); string time = d.Seconds >= 1 ? " in " + Meter.Text(d.Seconds) : "";
            if (d.What == "Scan") { if (d.How == 1 || d.How == 2 && n[0] > 0) { l.Add(N(n[0], "image")); if (n[1] > 0) l.Add(N(n[1]) + " broken"); if (n[2] > 0) l.Add(n[2] == 1 ? "1 extra copy" : N(n[2]) + " extra copies"); if (n[3] > 0) l.Add(N(n[3]) + " not DICOM"); if (n[4] > 0) l.Add(N(n[4], "archive")); } }
            else if (d.What == "Compare") { if (n[0] + n[1] + n[2] + n[3] + n[4] + n[5] > 0) { l.Add(N(n[0], "image") + " in the PACS"); if (n[1] > 0) l.Add(N(n[1]) + " missing"); if (n[2] > 0) l.Add(N(n[2]) + " different"); if (n[5] > 0) l.Add(N(n[5]) + " with other values"); if (n[3] > 0) l.Add(N(n[3]) + " could not be checked"); if (n[4] > 0) l.Add(N(n[4]) + ": the number matches, the images are not compared"); } }
            else if (d.What == "Change") { l.Add(d.Title + ": " + N(n[0], "file")); if (n[1] > 0) l.Add(N(n[1]) + " failed"); }
            else { l.Add(N(n[0], "image") + " sent" + (d.Note.Length > 0 && d.How < 2 ? " to " + d.Note : "")); if (n[1] > 0) l.Add(N(n[1]) + " not accepted"); }
            string s = string.Join(", ", l); if (d.How == 1) s += time; else s = (d.How == 0 ? "Running" : (d.How == 3 ? "Failed: " + d.Note.TrimEnd('.') : (d.Note == "Interrupted" ? "Interrupted, the program was closed" : "Stopped"))) + (s.Length > 0 ? ". " + s : ""); Text = s;
        }
    }

    // Puts the report together from the catalogue, the status and what the PACS has answered. No images are gone through, so it may be done often
    public sealed class ReportView : Job
    {
        sealed class Cl { public string Name, Ae; public bool On; } readonly Catalog c; readonly State st; readonly Report rep; readonly Dictionary<string, string> map; readonly List<Cl> cl = new List<Cl>(); readonly bool one; readonly string def;
        public readonly List<ReportRow> Clinics = new List<ReportRow>(); public readonly List<TodoRow> Todo = new List<TodoRow>(); public readonly List<DeedRow> Deeds = new List<DeedRow>(); public new readonly ReportRow All = new ReportRow(); public string Head = "", More = "", Level = "", Next = "", Note = ""; public bool Any; public long LeftOut;
        // Called by the window: takes what it needs from the board at once
        public ReportView(Catalog c, State st, Board b, bool one, string def) { this.c = c; this.st = st; rep = st == null ? null : st.Rep as Report; this.one = one; this.def = def; map = b.Map; foreach (ClinicRow r in b.Clinics) { Cl x = new Cl(); x.Name = r.Name; x.Ae = r.Ae; x.On = r.On; cl.Add(x); } Title = "Counting"; }
        static string N(long n) { return n.ToString("N0", CultureInfo.InvariantCulture); } static string Im(long n) { return n == 1 ? "1 image" : N(n) + " images"; }
        void Row(string key, string text, long left, long done, string level, string word, string go) { if (left <= 0 && done <= 0) return; TodoRow t = new TodoRow(); t.Key = key; t.Text = text; t.Go = go; t.N = left; t.NFixed = done; t.Left = N(left); t.Fixed = done > 0 ? N(done) + " " + word : ""; t.Level = left > 0 ? level : "ok"; Todo.Add(t); }
        static void Say(ReportRow r)
        {
            string s, l = "warn"; if (r.Wrong > 0) { s = N(r.Wrong) + (r.Differs == 0 ? " missing" : (r.Missing == 0 ? " different" : " missing or different")); l = "bad"; } else if (r.Kept > 0) { s = N(r.Kept) + " outdated"; l = "bad"; } else if (r.Values > 0) { s = N(r.Values) + " with other values"; l = "bad"; } else if (r.Images > 0 && r.Right >= r.Images && r.Waits == 0) { s = "Done"; l = "ok"; }
            else if (!r.On && r.NotSent > 0) { s = "Left out"; l = ""; } else if (r.Errors > 0) { s = N(r.Errors) + (r.Errors == 1 ? " error" : " errors"); l = "bad"; } else if (r.Held + r.Waits > 0 && r.Held >= r.NotSent) s = N(r.Held + r.Waits) + " held back"; else if (r.NotSent > 0 && r.Ae.Length == 0 && !r.Total) s = "No AE title"; else if (r.NotSent > 0) { s = r.Sent == 0 ? "Not sent" : (100 * r.Sent / Math.Max(1, r.Images)) + " % sent"; } else if (r.Checked == 0) s = "Not checked yet"; else s = N(r.Unchecked) + " not checked"; r.Status = s; r.Level = l;
        }
        protected override void Run()
        {
            List<Deed> done = rep == null ? new List<Deed>() : rep.Deeds(); for (int i = done.Count - 1; i >= 0 && Deeds.Count < 5000; i--) Deeds.Add(new DeedRow(done[i])); if (rep != null) Note = rep.Problem.Length > 0 ? "The report cannot be saved now: " + rep.Problem.TrimEnd('.') + ". It is tried again every second." : rep.Warning;
            if (c == null || rep == null) { Head = "The files are not scanned yet"; Level = "warn"; Next = "Scan"; return; }
            Dictionary<string, ReportRow> by = new Dictionary<string, ReportRow>(StringComparer.Ordinal); if (one) { ReportRow g = new ReportRow(); g.Name = Names.Everything; g.Ae = def; by[""] = g; Clinics.Add(g); } else foreach (Cl x in cl) { ReportRow g = new ReportRow(); g.Name = x.Name; g.Ae = x.Ae.Length > 0 ? x.Ae : def; g.On = x.On; by[x.Name] = g; Clinics.Add(g); }
            Dictionary<string, long[]> known = rep.Counts(), offs = rep.Offs(c, st); long none = 0, linked = 0, fixedN = 0; All.Total = true;
            foreach (KeyValuePair<string, int[]> k in c.Progress())
            {
                string to; if (one) to = ""; else if (!map.TryGetValue(k.Key, out to)) to = k.Key.Length > 0 ? k.Key : "(no clinic)"; if (!one && k.Key.Length == 0) { if (to == "(no clinic)") none = k.Value[0]; else linked = k.Value[0]; }
                ReportRow r; if (!by.TryGetValue(to, out r)) { r = new ReportRow(); r.Name = to; r.Ae = def; by[to] = r; Clinics.Add(r); } r.Images += k.Value[0]; r.Sent += k.Value[1]; r.Errors += k.Value[2]; r.NotSent += k.Value[0] - k.Value[1]; r.Unchecked += k.Value[1]; long[] n; if (offs.TryGetValue(k.Key, out n)) { r.Held += n[0]; r.Kept += n[7]; r.Sent -= n[1]; r.NotSent += n[1] + n[6]; r.Unchecked -= n[1] - n[5]; r.Right -= n[2]; r.Missing -= n[3]; r.Differs -= n[4]; r.Wrong -= n[3] + n[4]; r.Values -= n[8]; r.Checked -= n[2] + n[3] + n[4] + n[8]; } if (!known.TryGetValue(k.Key, out n)) continue; r.Right += n[0]; r.Missing += n[1]; r.Differs += n[2]; r.Wrong += n[1] + n[2]; fixedN += n[3]; r.Values += n[6]; r.Checked += n[0] + n[1] + n[2] + n[6]; r.Unchecked -= n[4]; r.NotSent -= n[5];
            }
            foreach (KeyValuePair<string, int> k in c.Waiting()) { string to; if (one) to = ""; else if (!map.TryGetValue(k.Key, out to)) to = k.Key.Length > 0 ? Splits.Text(k.Key) : "(no clinic)"; ReportRow r; if (!by.TryGetValue(to, out r)) { r = new ReportRow(); r.Name = to; r.Ae = def; by[to] = r; Clinics.Add(r); } r.Waits += k.Value; }
            Clinics.RemoveAll(delegate(ReportRow r) { return r.Images + r.Waits == 0; }); foreach (ReportRow r in Clinics) { if (r.Unchecked < 0) r.Unchecked = 0; if (r.NotSent < 0) r.NotSent = 0; Say(r); All.Images += r.Images; All.Sent += r.Sent; All.Right += r.Right; All.Missing += r.Missing; All.Differs += r.Differs; All.Wrong += r.Wrong; All.Errors += r.Errors; All.Checked += r.Checked; All.Unchecked += r.Unchecked; All.Waits += r.Waits; All.Values += r.Values; if (r.On) { All.NotSent += r.NotSent; All.Held += r.Held; All.Kept += r.Kept; } else LeftOut += r.NotSent; }
            Say(All); Clinics.Sort(delegate(ReportRow a, ReportRow b) { int x = Rank(a).CompareTo(Rank(b)); return x != 0 ? x : (a.Images != b.Images ? b.Images.CompareTo(a.Images) : string.CompareOrdinal(a.Name, b.Name)); }); Any = All.Checked > 0;
            // Images that are held back or that the PACS kept its old version of have rows of their own
            long plain = Math.Max(0, All.NotSent - All.Held - All.Kept), swapped = Math.Min(st.ReplacedCount, All.NotSent);
            string w = All.Differs == 0 ? "Missing in the PACS" : (All.Missing == 0 ? "Different in the PACS" : "Missing or different"); if (Any) Row("missing", w, All.Wrong, fixedN, "bad", "fixed", "Show the studies"); else if (All.Images > 0) { TodoRow t = new TodoRow(); t.Key = "missing"; t.Text = "Missing in the PACS"; t.Left = "Not checked yet"; t.Go = "Compare with the PACS"; t.Level = "warn"; Todo.Add(t); }
            Row("values", "In the PACS, other values", All.Values, 0, "bad", "", "Show the studies. Correct them in the PACS, or delete them there and compare again"); Row("unchecked", "Sent, not checked", All.Unchecked, All.Sent - All.Unchecked, "warn", "checked", "Compare with the PACS"); Row("unsent", All.Errors > 0 ? "Not sent, " + N(All.Errors) + (All.Errors == 1 ? " error" : " errors") : "Not sent", plain, All.Images - All.NotSent - LeftOut, All.Errors > 0 ? "bad" : "warn", "sent", "Go to Send"); Row("held", "Needs correction first", All.Held, 0, "warn", "", "Go to Send"); Row("kept", "PACS kept old version", All.Kept, 0, "bad", "", "Go to Send. Delete the old images in the PACS, then send again"); Row("replaced", "Replaced since sent", swapped, swapped > 0 ? st.ReplacedCount - swapped : 0, "warn", "sent", "Go to Send. The files are not the ones that were sent"); if (!one) Row("clinic", "Without a clinic", none, linked, "warn", "linked", "Go to Clinics");
            Row("broken", "Broken files", c.Broken, Report.Gone(done, 1), "warn", "fixed", "Show the files"); Row("zip", "Packed archives", c.Zips, Report.Gone(done, 4), "warn", "fixed", "Show the archives"); Row("twin", "Same ID, other image", c.Undecided, 0, "bad", "fixed", "Show the files"); Row("part", "Not complete", c.Held, 0, "warn", "", "Go to Repair files"); Row("dup", "Extra copies", c.Dups, Report.Gone(done, 2), "warn", "fixed", "Show the files"); Row("other", "Not DICOM", c.Others, Report.Gone(done, 3), "warn", "fixed", "Show the files");
            List<string> l = new List<string>(); if (All.Wrong > 0) l.Add(N(All.Wrong) + (All.Differs == 0 ? " missing" : " missing or different") + " in the PACS"); if (All.Values > 0) l.Add(N(All.Values) + (All.Values == 1 ? " has" : " have") + " other values in the PACS"); if (plain > 0) l.Add(N(plain) + " not sent"); if (All.Held > 0) l.Add(N(All.Held) + (All.Held == 1 ? " needs" : " need") + " a correction first"); if (All.Kept > 0) l.Add("the PACS kept its old version of " + N(All.Kept)); if (c.Undecided > 0) l.Add(N(c.Undecided) + " with the same ID as another image, waiting for your choice"); if (c.Held > 0) l.Add(N(c.Held) + " not complete, waiting for your choice"); if (All.Unchecked > 0) l.Add(N(All.Unchecked) + " not checked");
            if (All.Images == 0 && l.Count == 0) { Head = "No images were found"; Level = "warn"; Next = "Scan"; } else if (l.Count > 0) { Head = "Not finished"; More = Im(All.Images) + ": " + string.Join(", ", l) + "."; Level = All.Wrong + All.Values > 0 ? "bad" : "warn"; Next = All.Wrong > 0 ? "missing" : (All.NotSent > 0 ? "unsent" : (All.Unchecked > 0 ? "unchecked" : (All.Values > 0 ? "values" : (c.Undecided > 0 ? "twin" : "part")))); }
            else { Head = LeftOut > 0 ? "Finished, except for clinics that are left out" : "Finished"; More = Im(All.Images - LeftOut) + (All.Images - LeftOut == 1 ? " is" : " are") + " in the PACS."; Level = "ok"; All.Status = "Done"; All.Level = "ok"; }
            if (LeftOut > 0) More += " " + Im(LeftOut) + (LeftOut == 1 ? " belongs" : " belong") + " to clinics that are not chosen under Send."; if (Level == "ok" && c.Broken > 0) More += " " + (c.Broken == 1 ? "1 broken file is" : N(c.Broken) + " broken files are") + " never sent."; if (Level == "ok" && c.Zips > 0) More += " " + (c.Zips == 1 ? "1 archive is" : N(c.Zips) + " archives are") + " not unpacked.";
        }
        static int Rank(ReportRow r) { return r.Level == "bad" ? 0 : (r.Level == "warn" ? 1 : (r.Level == "" ? 2 : 3)); }
    }

    // The rows on the page. They stay the same objects, so nothing blinks and the place in a list is kept. Called by the window
    public sealed class ReportBoard : Row
    {
        public RowList<ReportRow> Clinics { get; private set; } public RowList<TodoRow> Todo { get; private set; } public RowList<DeedRow> Deeds { get; private set; } public ReportRow All { get; private set; } public ReportView Last;
        public ReportBoard() { Clinics = new RowList<ReportRow>(); Todo = new RowList<TodoRow>(); Deeds = new RowList<DeedRow>(); All = new ReportRow(); All.Name = "All clinics"; All.Total = true; }
        public void Clear() { Clinics.Fill(new ReportRow[0]); Todo.Fill(new TodoRow[0]); Deeds.Fill(new DeedRow[0]); All.From(new ReportRow()); Last = null; }
        void Fill()
        {
            Dictionary<string, ReportRow> old = new Dictionary<string, ReportRow>(StringComparer.Ordinal); foreach (ReportRow r in Clinics) if (!r.Total) old[r.Name] = r; List<ReportRow> l = new List<ReportRow>(); if (Last.Clinics.Count > 1) l.Add(All);
            foreach (ReportRow r in Last.Clinics) { ReportRow x; if (old.TryGetValue(r.Name, out x)) { x.From(r); l.Add(x); } else l.Add(r); } Clinics.Fill(l);
        }
        public void Show(ReportView v)
        {
            Last = v; All.From(v.All); Fill(); Dictionary<string, TodoRow> t = Todo.ToDictionary(delegate(TodoRow r) { return r.Key; }); List<TodoRow> a = new List<TodoRow>(); foreach (TodoRow r in v.Todo) { TodoRow x; if (t.TryGetValue(r.Key, out x)) { x.From(r); a.Add(x); } else a.Add(r); } Todo.Fill(a);
            Dictionary<int, DeedRow> d = Deeds.ToDictionary(delegate(DeedRow r) { return r.Id; }); List<DeedRow> b = new List<DeedRow>(); foreach (DeedRow r in v.Deeds) { DeedRow x; if (d.TryGetValue(r.Id, out x)) { x.Text = r.Text; b.Add(x); } else b.Add(r); } Deeds.Fill(b);
        }
    }

    // The studies with images that are missing or different. Files in the rows are only the images that are wrong. names: only these clinic names, null = all
    public sealed class WrongJob : Job
    {
        public bool Values;   // also the studies that have other values in the PACS. They are shown, but never sent again: the PACS would keep its own
        readonly Catalog c; readonly Dictionary<string, string> map; readonly string only; public readonly List<StudyRow> Rows = new List<StudyRow>(); public long Images; public List<Rec> Again = new List<Rec>();   // Again: all sent images of these studies, to compare them once more
        public WrongJob(Catalog c, Board b, bool one, string clinic) { this.c = c; map = one ? null : b.Map; only = string.IsNullOrEmpty(clinic) ? null : clinic; Title = "Finding the studies"; }
        sealed class Part { public Meta M; public readonly List<Rec> Bad = new List<Rec>(); public int All, Odd, Other; }
        string Clinic(Meta m) { string s; return map == null ? Names.Everything : (map.TryGetValue(m.Place, out s) ? s : m.Institution); }
        protected override void Run()
        {
            Dictionary<Key, Part> d = new Dictionary<Key, Part>(); List<Rec> l = c.Files; Meta last = null; Part p = null;
            for (int i = 0; i < l.Count; i++) { Rec r = l[i]; if (!Report.Wrong(r) && !(Values && Report.Of(r) == 6) || r.Dup) continue; if ((i & 1023) == 0 && Stop) return; if (r.M != last) { last = r.M; p = null; if (only == null || Clinic(last) == only) { Key k = last.StudyKey; if (!d.TryGetValue(k, out p)) { d[k] = p = new Part(); p.M = last; } } } if (p == null) continue; p.Bad.Add(r); Images++; int o = Report.Of(r); if (o == 3) p.Odd++; else if (o == 6) p.Other++; }
            if (d.Count == 0) return; Dictionary<Meta, Part> of = new Dictionary<Meta, Part>(); foreach (Meta m in c.Metas) if (m.Files > 0 && d.TryGetValue(m.StudyKey, out p)) of[m] = p; last = null; p = null;
            for (int i = 0; i < l.Count; i++) { Rec r = l[i]; if (r.M == null || !r.Ok || r.Dup) continue; if ((i & 1023) == 0 && Stop) return; if (r.M != last) { last = r.M; of.TryGetValue(last, out p); } if (p == null) continue; p.All++; Again.Add(r); }
            foreach (Part x in d.Values) { StudyRow s = new StudyRow(); s.Study = x.M.Study; s.Patient = x.M.Patient; s.PatientId = x.M.PatientId; s.Date = x.M.Date; s.Clinic = Clinic(x.M); s.Here = x.All; s.There = x.All - x.Bad.Count + x.Odd + x.Other; s.OtherN = x.Other; s.Files = new ArraySegment<Rec>(x.Bad.ToArray()); s.Status = x.Odd == x.Bad.Count ? x.Odd.ToString("N0", CultureInfo.InvariantCulture) + " different" : (x.Bad.Count >= x.All ? "Not in the PACS" : x.Bad.Count.ToString("N0", CultureInfo.InvariantCulture) + (x.Odd == 0 ? " missing" : " missing or different")); if (x.Other == x.Bad.Count) s.Status = VerifyJob.OtherValues; else if (x.Other > 0) s.Status = (x.Bad.Count - x.Other).ToString("N0", CultureInfo.InvariantCulture) + (x.Odd == 0 ? " missing, " : " missing or different, ") + x.Other.ToString("N0", CultureInfo.InvariantCulture) + " with other values"; Rows.Add(s); }
            Rows.Sort(delegate(StudyRow a, StudyRow b) { int n = string.CompareOrdinal(a.Clinic, b.Clinic); return n != 0 ? n : string.CompareOrdinal(a.Study, b.Study); });
        }
        public static IEnumerable<Rec> Files(IEnumerable<StudyRow> rows) { foreach (StudyRow s in rows) for (int i = 0; i < s.Files.Count; i++) yield return s.Files.Array[s.Files.Offset + i]; }
    }

    // The whole report as one list, for Excel or CSV. ids: also the patient ID and date of the studies that are wrong
    public sealed class ReportSave : Job
    {
        readonly ReportView v; readonly WrongJob w; readonly string file, fmt, folder, pacs; readonly bool ids; public long Rows; public ReportSave(ReportView v, WrongJob w, string file, string fmt, string folder, string pacs, bool ids) { this.v = v; this.w = w; this.file = file; this.fmt = fmt; this.folder = folder; this.pacs = pacs; this.ids = ids; Title = "Saving the report"; }
        static string S(long n) { return n.ToString(CultureInfo.InvariantCulture); }
        protected override void Run()
        {
            w.Values = true; v.Start(); while (v.Running) Thread.Sleep(5); if (v.Error.Length > 0) throw new DmException(v.Error); w.Start(); while (w.Running) { if (Stop) w.Stop = true; Thread.Sleep(5); } if (w.Error.Length > 0) throw new DmException(w.Error); if (Stop) return; List<string> h = new List<string>(new string[] { "Part", "Name", "AE title", "Images", "Sent", "In the PACS", "Missing or different", "Other values in the PACS", "Not checked", "Not sent", "Left to do", "Fixed", "Status", "Study UID" }); if (ids) { h.Add("Patient ID"); h.Add("Study date"); }
            using (Table t = new Table(file, fmt, h.ToArray()))
            {
                Action<string[]> add = delegate(string[] x) { Array.Resize(ref x, h.Count); t.Row(x); Rows++; }; add(new string[] { "Report", folder, "", "", "", "", "", "", "", "", "", "", v.Head + (v.More.Length > 0 ? ". " + v.More : "") }); add(new string[] { "Report", pacs, "", "", "", "", "", "", "", "", "", "", "Saved " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) });
                foreach (TodoRow r in v.Todo) add(new string[] { "To put right", r.Text, "", "", "", "", "", "", "", "", r.Left.Length > 0 && !char.IsDigit(r.Left[0]) ? "" : S(r.N), S(r.NFixed), !char.IsDigit(r.Left[0]) ? r.Left : "" }); List<ReportRow> c = new List<ReportRow>(); ReportRow a = v.All; a.Name = "All"; a.Status = v.Head; c.Add(a); c.AddRange(v.Clinics);
                foreach (ReportRow r in c) add(new string[] { r == a ? "Total" : "Clinic", r.Name, r.Ae, S(r.Images), S(r.Sent), r.Checked > 0 ? S(r.Right) : "Not checked yet", r.Checked > 0 ? S(r.Wrong) : "Not checked yet", r.Checked > 0 ? S(r.Values) : "Not checked yet", S(r.Unchecked), S(r.NotSent), "", "", r.Status });
                foreach (StudyRow r in w.Rows) { if (Stop) return; string[] x = { "Study", r.Clinic, "", S(r.Here), "", S(r.There), S(r.Files.Count - r.OtherN), S(r.OtherN), "", "", "", "", r.Status, r.Study }; if (ids) { Array.Resize(ref x, h.Count); x[14] = r.PatientId; x[15] = r.Date; } add(x); }
                foreach (DeedRow r in v.Deeds) add(new string[] { "Done", r.When + "  " + r.What, "", "", "", "", "", "", "", "", "", "", r.Text }); t.Finish();
            }
        }
    }
}
