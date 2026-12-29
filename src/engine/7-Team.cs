namespace Dm
{
    // Several computers share one job. They only talk through small files in a shared folder, and every file has one writer:
    //   main.lock, main.dat            the main computer: who it is, where the files are, which PACS
    //   c-<id>\me.dat, r-<batch>.dat   a helper: how it is doing, and what happened to every image (only added to)
    //   c-<id>\go.dat, b-<batch>.dat   the main computer to that helper: which batches it has and its part of the limits, and the images of one batch
    // The main computer alone decides who sends what and alone writes the status. Clocks of different computers are never compared.
    static class Wire
    {
        public const int Format = 1; public const string Sub = "DICOM-Migrator-team"; public static int MostImages = 50000;
        public static long Ms { get { return System.Diagnostics.Stopwatch.GetTimestamp() / (System.Diagnostics.Stopwatch.Frequency / 1000); } }
        public static string NewId(int n) { return Guid.NewGuid().ToString("N").Substring(0, n); }
        public static bool IsHex(string s, int n) { if (s.Length != n) return false; foreach (char c in s) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false; return true; }
        public static bool IsBatch(string s) { if (s.Length < 10 || s.Length > 18 || s[8] != '-' || !IsHex(s.Substring(0, 8), 8)) return false; for (int i = 9; i < s.Length; i++) if (s[i] < '0' || s[i] > '9') return false; return true; }
        // b-<batch>.dat -> <batch>, or null
        public static string BatchOf(string file, char kind) { if (file.Length < 7 || file[0] != kind || file[1] != '-' || !file.EndsWith(".dat", StringComparison.Ordinal)) return null; string s = file.Substring(2, file.Length - 6); return IsBatch(s) ? s : null; }
        public static bool GoodName(string n) { if (n.Length == 0 || n.Length > 255 || n == "." || n == "..") return false; foreach (char c in n) if (c < 32 || "\\/:*?\"<>|".IndexOf(c) >= 0) return false; return true; }
        // A folder below a root. Nothing that could lead out of it
        public static bool GoodDir(string d) { if (d.Length == 0) return true; if (d.Length > 30000) return false; foreach (string x in d.Split('\\')) if (!GoodName(x)) return false; return true; }
        public static string Plain(string s, int max) { StringBuilder b = new StringBuilder(); foreach (char c in s ?? "") { if (b.Length >= max) break; b.Append(c < 32 || c == 127 ? ' ' : c); } return b.ToString().Trim(); }
        public static string Root(string p) { p = (p ?? "").Trim(); return p.Length > 3 ? p.TrimEnd('\\') : p; }
        public static Pen Begin(char kind, string version) { Pen p = new Pen(); p.Byte(kind); p.Byte(Format); p.Str(version); return p; }
        public static void Real(Pen p, double d) { p.Long((ulong)BitConverter.DoubleToInt64Bits(d)); }
        public static void Post(string path, Pen p) { p.Close(); Post(path, p.B, p.N); }
        // The file is whole when it gets its name. Someone who reads the old one at this moment can be in the way for an instant
        public static void Post(string path, byte[] b, int n)
        {
            string tmp = path + ".tmp"; int er; using (SafeFileHandle h = Win.OpenNew(tmp, out er)) { if (h.IsInvalid) throw new DmException(Win.Text(er) + ": " + tmp, er); Win.Write(h, b, 0, n); Win.Flush(h); }
            for (int i = 0; ; i++) try { Win.Move(tmp, path, true); return; } catch (DmException e) { if (i >= 8 || e.Code != 5 && e.Code != 32 && e.Code != 33) throw; Thread.Sleep(10 * (i + 1)); }
        }
        // A whole message or null. err: 0, the Windows error, or -1 = damaged, half written or something else
        public static Slip Fetch(string path, char kind, int max, out int err)
        {
            byte[] b; using (SafeFileHandle h = Win.OpenRead(path, out err)) { if (h.IsInvalid) return null; long n = Win.Size(h); if (n < 17 || n > max) { err = -1; return null; } b = new byte[n]; try { if (Win.Read(h, b, 0, b.Length) < b.Length) { err = -1; return null; } } catch (DmException e) { err = e.Code == 0 ? -1 : e.Code; return null; } }
            byte[] x = null; int k; using (MemoryStream m = new MemoryStream(b)) if (!Pen.Next(m, ref x, out k) || k != b.Length - 16) { err = -1; return null; } try { return new Slip(x, k, kind); } catch (Exception) { err = -1; return null; }
        }
        // Whole blocks that were added after at. Damaged parts are passed over, a half written end is read the next time
        public static List<Slip> More(string path, char kind, ref long at, out int err)
        {
            const int Most = 8 << 20; List<Slip> l = new List<Slip>(); byte[] b; using (SafeFileHandle h = Win.OpenRead(path, out err)) { if (h.IsInvalid) return l; long n = Win.Size(h); if (n < at) at = 0; if (n - at < 17) return l; b = new byte[Math.Min(Most, n - at)]; try { Win.Seek(h, at); int k = Win.Read(h, b, 0, b.Length); if (k < b.Length) Array.Resize(ref b, k); } catch (DmException e) { err = e.Code == 0 ? -1 : e.Code; return l; } }
            using (MemoryStream m = new MemoryStream(b))
            {
                long good = 0; while (true) { byte[] x = null; int k; m.Position = good; if (Pen.Next(m, ref x, out k)) { good = m.Position; try { l.Add(new Slip(x, k, kind)); } catch (Exception) { } continue; } if (good + 16 >= m.Length || !Pen.Find(m, good + 1)) break; good = m.Position; }
                if (good == 0 && b.Length == Most) good = Most - 16; at += good;
            }
            return l;
        }
        // The size and the beginning of a file, to see that two computers mean the same file
        public static bool Sum(string path, out long size, out Key sum)
        {
            size = 0; sum = Key.New(); int er; using (SafeFileHandle h = Win.OpenRead(path, out er)) { if (h.IsInvalid) return false; try { size = Win.Size(h); byte[] b = new byte[(int)Math.Max(0, Math.Min(65536, size))]; int n = Win.Read(h, b, 0, b.Length); sum.Add(b, 0, n); return n == b.Length && n > 0; } catch (DmException) { return false; } }
        }
        // Times can be rounded or moved by whole hours by other file systems and by summer time
        public static bool SameTime(long a, long b) { long d = Math.Abs(a - b); return d <= 20000000 || d <= 14L * 36000000000 && d % 36000000000 <= 20000000; }
    }

    // Reads a message. Everything in it is input from others: whatever is outside its limits throws
    sealed class Slip
    {
        readonly byte[] b; int p; readonly int e; public readonly string Version; public readonly bool Strange;   // Strange: written by a program with another format, only Version and what follows it at once can be read
        static Exception Bad() { return new InvalidDataException("A message is damaged"); }
        public Slip(byte[] b, int n, char kind) { this.b = b; e = n; if (Byte() != kind) throw Bad(); Strange = Byte() != Wire.Format; Version = Wire.Plain(Str(60), 60); }
        public bool More { get { return p < e; } } public int Left { get { return e - p; } }
        public int Byte() { if (p >= e) throw Bad(); return b[p++]; }
        public long Num(long max) { ulong v = 0; for (int s = 0; ; s += 7) { int x = Byte(); if (s > 56) throw Bad(); v |= (ulong)(x & 127) << s; if (x < 128) break; } if (v > (ulong)max) throw Bad(); return (long)v; }
        public int Int(int max) { return (int)Num(max); }
        public long Long() { if (e - p < 8) throw Bad(); return (long)Pen.Get(b, ref p); }
        public double Real() { double d = BitConverter.Int64BitsToDouble(Long()); if (double.IsNaN(d) || d < -1 || d > 1e15) throw Bad(); return d; }
        public Key Key() { if (e - p < 16) throw Bad(); return Pen.GetKey(b, ref p); }
        public string Str(int max)
        {
            if (p >= e) throw Bad(); int n = b[p], size = 1 + n; if (n >= 254) { if (e - p < 4) throw Bad(); bool wide = n == 255; n = b[p + 1] | b[p + 2] << 8 | b[p + 3] << 16; size = 4 + (wide ? 2 * n : n); } if (n > max || size > e - p) throw Bad(); string s = Pack.Get(b, p); p += size; return s;
        }
    }

    // A folder with files as the main computer sees it, and files to try with
    sealed class Place { public string Here = "", There = ""; public readonly List<Probe> Probes = new List<Probe>(); }
    sealed class Probe { public string Dir = "", Name = ""; public long Size; public Key Sum; }

    // What the main computer tells everybody
    sealed class Card
    {
        public string Epoch = "", Main = "", Ae = ""; public int No, Lost = 60; public Key Job; public readonly List<Place> Places = new List<Place>(); public Target Target;   // Epoch: new every time the main computer starts
        public Pen Write(string version)
        {
            Pen p = Wire.Begin('M', version); p.Str(Epoch); p.Str(Main); p.Var((ulong)No); p.Var((ulong)Lost); p.Key(Job); p.Var((ulong)Places.Count); foreach (Place x in Places) { p.Str(x.Here); p.Str(x.There); p.Var((ulong)x.Probes.Count); foreach (Probe r in x.Probes) { p.Str(r.Dir); p.Str(r.Name); p.Var((ulong)r.Size); p.Key(r.Sum); } }
            Target t = Target; p.Byte(t == null ? 0 : 1); if (t == null) return p; p.Str(Ae); p.Str(t.Calling); p.Str(t.Thumb); p.Byte(t.Tls ? 1 : 0); p.Var((ulong)t.Timeout); p.Var((ulong)t.Retries); p.Var((ulong)t.Connections); p.Str(t.Share); p.Var((ulong)t.Window); p.Var((ulong)t.RetrySeconds); Wire.Real(p, t.EndMinutes); p.Var((ulong)t.Nodes.Count); foreach (Node n in t.Nodes) { p.Str(n.Host); p.Var((ulong)n.Port); Wire.Real(p, n.Weight); } return p;
        }
        public static Card Read(Slip s)
        {
            Card c = new Card(); c.Epoch = s.Str(8); if (!Wire.IsHex(c.Epoch, 8)) throw new InvalidDataException(); c.Main = Wire.Plain(s.Str(200), 60); c.No = s.Int(int.MaxValue); c.Lost = Math.Max(2, s.Int(3600)); c.Job = s.Key(); int n = s.Int(8);
            for (int i = 0; i < n; i++) { Place x = new Place(); x.Here = Wire.Plain(s.Str(1000), 1000); x.There = Wire.Plain(s.Str(1000), 1000); int k = s.Int(4); while (k-- > 0) { Probe r = new Probe(); r.Dir = s.Str(30000); r.Name = s.Str(255); r.Size = s.Num(long.MaxValue); r.Sum = s.Key(); if (!Wire.GoodDir(r.Dir) || !Wire.GoodName(r.Name)) throw new InvalidDataException(); x.Probes.Add(r); } c.Places.Add(x); }
            if (s.Byte() == 0) return c; Target t = new Target(); c.Ae = Wire.Plain(s.Str(16), 16); t.Calling = Wire.Plain(s.Str(16), 16); t.Thumb = Wire.Plain(s.Str(200), 200); t.Tls = s.Byte() == 1; t.Timeout = Math.Max(1, s.Int(3600)); t.Retries = s.Int(1000); t.Connections = s.Int(256); t.Share = Wire.Plain(s.Str(16), 16); t.Window = Math.Max(1, s.Int(64)); t.RetrySeconds = Math.Max(1, s.Int(3600)); t.EndMinutes = Math.Max(0, s.Real()); n = s.Int(60);
            for (int i = 0; i < n; i++) { string h = Wire.Plain(s.Str(255), 255); int port = s.Int(65535); if (h.Length == 0 || port == 0) throw new InvalidDataException(); t.Nodes.Add(Node.Make(h, port, Math.Max(0, s.Real()), 0, 0, 0)); } if (n > 0) c.Target = t; return c;
        }
        public string Servers { get { Target t = Target; return t == null ? "" : string.Join(", ", t.Nodes.Select(delegate(Node n) { return n.Address; })) + (t.Tls ? " (encrypted" + (t.Thumb.Length > 0 ? ", certificate " + t.Thumb : "") + ")" : "") + ", as " + t.Calling; } }
        // What the user of a helper says yes to: where the images go, and which addresses this computer opens
        public string Asks { get { return Servers + "\n" + string.Join("\n", Places.Select(delegate(Place p) { return p.There; })); } }
    }

    // One computer's part of the limits. -1 = no limit. UpTo: bytes in all since the helper started, so that nothing depends on whose clock says midnight
    sealed class Grant
    {
        public string Epoch = ""; public int No; public double Rate = -1; public double[] Per; public int[] Conn; public long[] UpTo;
        public Grant(int n) { Per = new double[n]; Conn = new int[n]; UpTo = new long[n]; for (int i = 0; i < n; i++) { Per[i] = -1; Conn[i] = -1; UpTo[i] = -1; } }
        public void Write(Pen p) { p.Str(Epoch); p.Var((ulong)No); Wire.Real(p, Rate); p.Var((ulong)Per.Length); for (int i = 0; i < Per.Length; i++) { Wire.Real(p, Per[i]); p.Var((ulong)(Conn[i] + 1)); p.Var((ulong)(UpTo[i] + 1)); } }
        public static Grant Read(Slip s) { string e = s.Str(8); int no = s.Int(int.MaxValue); double r = s.Real(); Grant g = new Grant(s.Int(60)); g.Epoch = e; g.No = no; g.Rate = r; for (int i = 0; i < g.Per.Length; i++) { g.Per[i] = s.Real(); g.Conn[i] = s.Int(100001) - 1; g.UpTo[i] = s.Num(long.MaxValue - 1) - 1; } return g; }
        // Different enough to be worth telling
        public bool Differs(Grant o)
        {
            if (o == null || o.Per.Length != Per.Length || Off(Rate, o.Rate, 0)) return true; for (int i = 0; i < Per.Length; i++) if (Off(Per[i], o.Per[i], 0) || Conn[i] != o.Conn[i] || Off(UpTo[i], o.UpTo[i], 0)) return true; return false;
        }
        static bool Off(double a, double b, double free) { return (a < 0) != (b < 0) || (a == 0) != (b == 0) || Math.Abs(a - b) > Math.Max(free, 0.03 * Math.Max(Math.Abs(a), Math.Abs(b))); }
    }

    // The images of one batch as they are written in the message
    sealed class Sheet
    {
        public string Id; public Key Job; public bool ToEnd; public int[] Place; public string[] Dirs, Aes, Studies, Classes, Formats, Names; public string Veil = ""; public byte[] Kinds; public bool[] Maybe; public int[] DirOf, Metas; public Key[] Keys; public long[] Sizes, Times; public ulong[] Sums;   // Kinds: 0 = left out, 1 = the file, 2 = the corrected copy, in the message + 4 when there is a checksum of the file, + 8 when a lost computer may have sent it (Maybe)
        public static Sheet Read(Slip s, int places)
        {
            if (s.Strange) throw new InvalidDataException(); Sheet x = new Sheet(); x.Job = s.Key(); x.Id = s.Str(18); if (!Wire.IsBatch(x.Id)) throw new InvalidDataException(); x.ToEnd = s.Byte() == 1; int n = s.Int(Math.Min(2000000, s.Left)); x.Place = new int[n]; x.Dirs = new string[n];
            for (int i = 0; i < n; i++) { x.Place[i] = s.Byte(); x.Dirs[i] = s.Str(30000); if (x.Place[i] >= places || !Wire.GoodDir(x.Dirs[i])) throw new InvalidDataException("A path leads out of the folder"); }
            n = s.Int(Math.Min(2000000, s.Left)); x.Aes = new string[n]; x.Studies = new string[n]; x.Classes = new string[n]; x.Formats = new string[n]; for (int i = 0; i < n; i++) { x.Aes[i] = s.Str(64); x.Studies[i] = s.Str(70000); x.Classes[i] = s.Str(70000); x.Formats[i] = s.Str(70000); if (Wire.Plain(x.Aes[i], 64).Length == 0) throw new InvalidDataException(); }
            n = s.Int(Math.Min(2000000, s.Left)); x.Kinds = new byte[n]; x.Maybe = new bool[n]; x.DirOf = new int[n]; x.Metas = new int[n]; x.Names = new string[n]; x.Keys = new Key[n]; x.Sizes = new long[n]; x.Times = new long[n]; x.Sums = new ulong[n];
            for (int i = 0; i < n; i++) { int y = s.Byte(); if (y == 0) continue; x.Kinds[i] = (byte)(y & 3); x.Maybe[i] = (y & 8) != 0; if (y > 15 || x.Kinds[i] < 1 || x.Kinds[i] > 2) throw new InvalidDataException(); x.DirOf[i] = s.Int(x.Dirs.Length - 1); x.Metas[i] = s.Int(x.Aes.Length - 1); x.Names[i] = s.Str(255); if (!Wire.GoodName(x.Names[i])) throw new InvalidDataException("A path leads out of the folder"); x.Keys[i] = s.Key(); x.Sizes[i] = s.Num(long.MaxValue); x.Times[i] = s.Long(); if ((y & 4) != 0) x.Sums[i] = (ulong)s.Long(); }
            if (s.More) x.Veil = s.Str(200); if (s.More) throw new InvalidDataException(); return x;
        }
    }

    // Some whole studies that one computer sends
    class Load
    {
        public string Id = ""; public Rec[] R; public bool[] Told; public bool ToEnd; public volatile bool Cancel, Started; public State St; public Dictionary<string, string> Ae; public string DefaultAe = "", Root = ""; public HashSet<Rec> Copies; public ManualResetEventSlim Ready;   // Ready: set when the files have been looked at
        public static double Work(Rec r) { return r.Size + 1e5; }   // a small image takes time too
    }

    // Sends one batch after the other with the usual Sender. Used by the helpers and by the main computer itself
    sealed class Runner
    {
        readonly Target basis; readonly Func<bool> hold; readonly Func<bool, Load> next; readonly Func<bool> more; readonly Action<Load, int, char, string> tell; readonly Action<Load> end; readonly Action<string> log; readonly Thread th; readonly int[] start; readonly long[] sent, bytes; readonly object sums = new object(); volatile Sender cur; volatile Grant grant, force; double active, work;
        public volatile bool Stop, Calm; public volatile string Wait = ""; public double Rate, MbRate, Speed;   // Calm: it has been told to hold, and no image is on its way
        public long Sent, Failed; public Target Now { get { Sender s = cur; return s == null ? null : s.Target; } }
        // hold: nothing new may be sent now. next(true) only gives batches that are cancelled. tell: H = held, it must not be sent as it is, S = sent, K = the PACS already had the UID (0111) and keeps what it has, P (only in the messages) = the same, but this computer was started again and may have sent it itself, N = the corrected copy is damaged and must be made again, F = refused by the PACS, D = cut off or damaged, C = changed since the scan, X = another problem on this computer, R = tried but not finished
        public Runner(Target basis, Func<bool> hold, Func<bool, Load> next, Func<bool> more, Action<Load, int, char, string> tell, Action<Load> end, Action<string> log)
        {
            this.basis = basis; this.hold = hold; this.next = next; this.more = more; this.tell = tell; this.end = end; this.log = log; int n = basis.Nodes.Count; start = new int[n]; sent = new long[n]; bytes = new long[n]; th = new Thread(Loop); th.IsBackground = true; th.Start();
        }
        public bool Alive { get { return th.IsAlive; } } public int Count { get { return start.Length; } } public Grant Force { get { return force; } } public void Give(Grant g) { grant = g; }
        public long BytesOf(int i) { lock (sums) { Target t = Now; return bytes[i] + (t == null ? 0 : Interlocked.Read(ref t.Nodes[i].Bytes)); } }
        public long SentOf(int i) { lock (sums) { Target t = Now; return sent[i] + (t == null ? 0 : Interlocked.Read(ref t.Nodes[i].Sent)); } }
        // Without a grant nothing is sent. Force is changed first when this computer really keeps to the new limits
        void Limits(Target t)
        {
            Grant g = grant; bool ok = true; if (g != null && g.Per.Length != start.Length) g = null; for (int i = 0; t != null && i < t.Nodes.Count; i++)
            {
                Node n = t.Nodes[i]; int c = 0; if (g != null)
                {
                    n.MaxPerSecond = Math.Max(0, g.Per[i]); c = g.Conn[i] < 0 ? int.MaxValue : g.Conn[i]; if (g.Rate == 0 || g.Per[i] == 0) c = 0;
                    if (g.UpTo[i] < 0) n.MaxGbDay = 0; else { long left = g.UpTo[i] - bytes[i] - Interlocked.Read(ref n.Bytes); if (n.DayBytes == 0) n.DayBytes = 1; n.MaxGbDay = Math.Max(0.5, n.DayBytes + (left > 0 ? left : -0.5)) / 1e9; if (left <= 0) c = 0; }
                }
                n.Limit = c; if (n.Open > c) ok = false;
            }
            if (t != null && g != null) t.MaxPerSecond = Math.Max(0, g.Rate); if (ok) force = g;
        }
        static bool Limited(Target t) { foreach (Node n in t.Nodes) if (n.Limit > 0) return false; return true; }
        static bool Refused(Target t) { foreach (Node n in t.Nodes) if (n.Codes.Count > 0) return true; return false; }
        void Loop()
        {
            while (!Stop)
            {
                Load l = null; try { Limits(null); bool h = hold(); if (!h) Calm = false; l = next(h); if (l != null) Calm = false; else if (h) Calm = true; } catch (Exception e) { log("error|" + e); Thread.Sleep(1000); } if (l == null) { Rate = MbRate = 0; Wait = ""; Thread.Sleep(40); continue; }
                try { One(l); } catch (Exception e) { log("error|" + e); Wait = e.Message; for (int i = 0; i < 40 && !Stop; i++) Thread.Sleep(50); } try { end(l); } catch (Exception e) { log("error|" + e); }
            }
            Rate = MbRate = 0;
        }
        // The PACS has looked at the image and refused it. Another computer would get the same answer
        static bool Certain(string why) { int i = why.IndexOf('('); return why.StartsWith("The PACS", StringComparison.Ordinal) && i > 0 && why.Length > i + 5 && why[i + 5] == ')' && Wire.IsHex(why.Substring(i + 1, 4).ToLowerInvariant(), 4); }
        static char Sort(string why) { return why == Loaded.SpoiledWhy ? 'N' : Certain(why) ? 'F' : (why.IndexOf("is cut off", StringComparison.Ordinal) >= 0 ? 'D' : 'X'); }
        static IEnumerable<Rec> Open(Load l) { for (int i = 0; i < l.R.Length; i++) if (l.R[i] != null && !l.Told[i]) yield return l.R[i]; }
        void Harvest(Load l)
        {
            for (int i = 0; i < l.R.Length; i++)
            {
                Rec r = l.R[i]; if (r == null || l.Told[i]) continue; bool k = r.Is(Rec.Keeps);
                if (k) { l.Told[i] = true; Sent++; work += Load.Work(r); tell(l, i, 'K', ""); } else if (r.Sent) { l.Told[i] = true; Sent++; work += Load.Work(r); tell(l, i, 'S', ""); } else if (r.Error) { l.Told[i] = true; Failed++; string why = l.St.WhyBad(r); tell(l, i, Sort(why), why); }
            }
        }
        Target Copy()
        {
            Target t = new Target(); t.Calling = basis.Calling; t.Thumb = basis.Thumb; t.Tls = basis.Tls; t.Timeout = basis.Timeout; t.Retries = basis.Retries; t.Connections = basis.Connections; t.Share = basis.Share; t.Window = basis.Window; t.RetrySeconds = basis.RetrySeconds; t.EndMinutes = basis.EndMinutes;
            for (int i = 0; i < basis.Nodes.Count; i++) { Node n = basis.Nodes[i], x = Node.Make(n.Host, n.Port, n.Weight, 0, 0, 0); x.Start = start[i]; t.Nodes.Add(x); } return t;
        }
        void One(Load l)
        {
            l.Started = true; while (l.Ready != null && !l.Ready.Wait(100)) if (Stop || l.Cancel) return; Harvest(l); if (Stop || l.Cancel || !Open(l).Any()) return; work = active = 0;
            Target t = Copy(); Limits(t); Sender s = new Sender(t, Open(l), l.Ae, l.DefaultAe, l.Root, l.St); s.Copies = l.Copies; lock (sums) cur = s; string line; bool cut = false; long at = Wire.Ms, seen = at, idle = 0; int still = 0; s.Paused = hold(); s.Start();
            while (s.Running)
            {
                Thread.Sleep(50); bool rest = hold(); long now = Wire.Ms, d = Math.Min(1000, now - at); at = now; s.Paused = rest; if (Stop || l.Cancel) s.Stop = true; Limits(t); Wait = s.Wait; Rate = s.Rate; MbRate = s.MbRate; if (!rest && s.Wait.Length == 0) active += d; while (s.Log.TryDequeue(out line)) log(line); if (now - seen >= 400) { seen = now; Harvest(l); }
                // Only images that the PACS has refused are left, and they wait for another try. The rest of the job should not wait for them, so they are taken last of all
                int fly = 0; bool ill = false; foreach (Node n in t.Nodes) { fly += n.Flying; if (n.Down || n.Trouble) ill = true; } if (rest && fly == 0) still++; else still = 0; Calm = still >= 3; if (l.ToEnd || s.Stop || rest || ill || !s.Prepared || s.Wait.Length > 0 || fly > 0 || s.Done >= s.Total || Limited(t) || !Refused(t)) { idle = 0; continue; }
                idle += d; double slow = t.MaxPerSecond > 0 ? t.MaxPerSecond : 1e9; foreach (Node n in t.Nodes) if (n.MaxPerSecond > 0) slow = Math.Min(slow, n.MaxPerSecond); if (idle > Math.Max(1500, 4000 / slow) && more()) { cut = true; s.Stop = true; }
            }
            while (s.Log.TryDequeue(out line)) log(line); Harvest(l); lock (sums) { for (int i = 0; i < start.Length; i++) { Node n = t.Nodes[i]; if (n.Flow != null) start[i] = n.Flow.Target; sent[i] += n.Sent; bytes[i] += n.Bytes; } cur = null; }
            if (work > 0 && active > 200) { double v = work * 1000 / active; Speed = Speed == 0 ? v : 0.4 * Speed + 0.6 * v; }
            if (s.Error.Length > 0) { Wait = s.Error; for (int i = 0; i < 40 && !Stop; i++) Thread.Sleep(50); } else if (cut) for (int i = 0; i < l.R.Length; i++) if (l.R[i] != null && !l.Told[i]) { l.Told[i] = true; tell(l, i, 'R', ""); }
            // The Sender is ready by itself and still has no answer for them: it holds them, they must not be sent as they are
            if (s.Error.Length == 0 && !cut && !s.Stop && s.Prepared && s.Done >= s.Total) for (int i = 0; i < l.R.Length; i++) { Rec r = l.R[i]; if (r == null || l.Told[i]) continue; string why = r.Need ? l.St.WhyNeed(r) : ""; if (why.Length == 0) why = "It needs a correction"; if (!r.Need) try { l.St.PathOf(r, l.Root); why = "It was not sent, for an unknown reason"; } catch (Exception e) { why = e.Message; } l.Told[i] = true; tell(l, i, 'H', why); }
        }
    }

    // One row in the list of computers. The properties can be bound to
    public sealed class Computer : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged; public void Tell() { System.ComponentModel.PropertyChangedEventHandler h = PropertyChanged; if (h != null) h(this, new System.ComponentModel.PropertyChangedEventArgs("")); }   // Tell: called by the window, on its own thread. A table does not see changes that are told from another thread
        public string Name { get; internal set; } public bool IsMain { get; internal set; } public string Version { get; internal set; }
        // Ready, Working, Pausing, Paused, Cannot read the files, Cannot reach the PACS, Waits for an answer, No contact, Another version
        public string Status { get; internal set; } public string Problem { get; internal set; } public double Rate { get; internal set; } public double MbRate { get; internal set; } public long Done { get; internal set; } public long DoneBytes { get; internal set; } public long Failed { get; internal set; } public int Connections { get; internal set; } public string Speed { get { return Status != "Working" ? "" : Rate.ToString("0", CultureInfo.InvariantCulture) + " images/s, " + MbRate.ToString("0", CultureInfo.InvariantCulture) + " MB/s"; } }
        public Computer() { Name = Version = Problem = ""; Status = "Ready"; }
        // Only for the main computer
        internal string Id = "", Run = "", Dir = "", Why = ""; internal long Beat = -1, RestTo, GoAt, Heard, RestBeat; internal bool Calm, Resting; internal bool Still { get { return Lost || Left || !Known || Why == "version" || Calm && Heard >= RestBeat; } }   // Still: after Pause it has said that nothing is on its way. One that is lost has stopped by itself long ago
        internal double Silent, Fast; internal bool Lost, Left, Known, Files, Pacs, Yes, Held, Tested, GoNow = true; internal int BadRuns, GoBeat, Places; internal Grant Last, Echo; internal readonly List<Grant> Given = new List<Grant>(); internal HashSet<string> Begun = new HashSet<string>(), Hands = new HashSet<string>();   // Hands: the batches it has read, Begun: of them, those it has started with
        internal long[] Bytes = new long[0], Sent = new long[0], Base = new long[0]; internal double[] Rates = new double[0], Mb = new double[0]; internal int[] Open = new int[0]; internal string[] Down = new string[0];
        internal bool Fit { get { return IsMain || Known && !Lost && !Left && Files && Pacs && Yes && Why != "version" && Wire.Ms >= RestTo; } }
        // The most this computer may use right now, whatever it has heard so far
        internal double Most(Func<Grant, double> what) { double m = Echo == null ? 0 : what(Echo); if (m < 0) return 1e300; foreach (Grant g in Given) { double x = what(g); if (x < 0) return 1e300; m = Math.Max(m, x); } return m; }
        internal void Size(int n) { if (Bytes.Length == n) return; Bytes = new long[n]; Sent = new long[n]; Base = new long[n]; Rates = new double[n]; Mb = new double[n]; Open = new int[n]; Down = new string[n]; for (int i = 0; i < n; i++) Down[i] = ""; }
    }

    // The main computer's side of the shared folder. Nothing here waits for the network except its own thread
    public sealed class Team
    {
        public readonly string Folder, Name; internal readonly string Dir, Version, Epoch = Wire.NewId(8); readonly Thread th; volatile bool stop; FileStream mine; internal readonly object Gate = new object(); readonly List<Computer> all = new List<Computer>(); Card card = new Card(); bool cardNew = true; internal volatile TeamSend Job; volatile bool ruling; long[] spent = new long[0];   // spent: bytes from helpers that were started again
        public int LostSeconds = 60, BatchSeconds = 30; public readonly ConcurrentQueue<string> Log = new ConcurrentQueue<string>();
        // "" or why the team folder cannot be used now. It is tried again all the time
        public volatile string Problem = "Opening the team folder"; internal readonly Computer Me = new Computer();
        Team(string folder, string version, string name) { Folder = Wire.Root(folder); Dir = Win.Join(Folder, Wire.Sub); Version = version; Name = Wire.Plain(name, 60); Me.Name = Name; Me.IsMain = true; Me.Version = version; Me.Known = true; card.Epoch = Epoch; card.Main = Name; th = new Thread(Loop); th.IsBackground = true; th.Start(); }
        // Returns at once. folder: a shared folder where every computer may write
        public static Team Create(string folder, string version, string name) { return new Team(folder, version, name); }
        // The main computer first, then the others by name
        public Computer[] Computers { get { lock (Gate) return new Computer[] { Me }.Concat(all.Where(delegate(Computer c) { return c.Known && !c.Left; }).OrderBy(delegate(Computer c) { return c.Name; }, StringComparer.OrdinalIgnoreCase)).ToArray(); } }
        internal Computer[] Others { get { lock (Gate) return all.ToArray(); } }

        // Tells the helpers where the files are and which PACS it is, so they can test it. Goes through all files, so call it from a job.
        // roots: the DICOM folder, the work folder. seenAs: the same folders as the other computers reach them, "" = the same path. jobName: the same text every time for the same files. pacs: the ID of the PACS, the same as the State was opened with
        public void Setup(IEnumerable<Rec> files, State state, string[] roots, string[] seenAs, Target target, string testAe, string pacs, string jobName)
        {
            if (string.IsNullOrEmpty(pacs)) throw new DmException("It is not known which PACS this is"); Card c = new Card(); c.Epoch = Epoch; c.Main = Name; c.Ae = testAe ?? ""; c.Target = target; c.Job = Key.New(); c.Job.Add((jobName + "|" + pacs + "|" + string.Join("|", target.Nodes.Select(delegate(Node x) { return x.Address; }).OrderBy(delegate(string x) { return x; }, StringComparer.Ordinal))).ToUpperInvariant());   // Also the addresses: a wrong answer here would mark images that are not there. A new address only means that some are sent again   // another PACS is another job, also for results that were left in the folder
            for (int i = 0; i < roots.Length && c.Places.Count < 8; i++) { Place p = new Place(); p.Here = Wire.Root(roots[i]); if (p.Here.Length == 0) continue; p.There = Wire.Root(seenAs != null && i < seenAs.Length ? seenAs[i] : ""); if (p.There.Length == 0) p.There = Win.Unc(p.Here); c.Places.Add(p); }
            // Some files from everywhere, both originals and corrected copies, two for every root
            Random rnd = new Random(); List<Rec>[] some = new List<Rec>[] { new List<Rec>(), new List<Rec>() }; int[] seen = new int[2]; foreach (Rec r in files) { if (!r.Ok || r.Dup) continue; int k = r.Changed ? 1 : 0; seen[k]++; if (some[k].Count < 40) some[k].Add(r); else { int at = rnd.Next(seen[k]); if (at < 40) some[k][at] = r; } }
            foreach (Rec r in some[1].Concat(some[0]))
            {
                string path; try { path = state == null ? r.Path : state.PathOf(r, c.Places.Count > 0 ? c.Places[0].Here : ""); } catch (Exception) { continue; } int w; string rel; if (!Split(c, Win.Parent(path), out w, out rel) || c.Places[w].Probes.Count >= 2) continue;
                Probe p = new Probe(); p.Dir = rel; p.Name = path.Substring(path.LastIndexOf('\\') + 1); if (Wire.GoodDir(rel) && Wire.GoodName(p.Name) && Wire.Sum(path, out p.Size, out p.Sum)) c.Places[w].Probes.Add(p);
            }
            lock (Gate) { c.No = card.No + 1; card = c; cardNew = true; }
        }
        internal Card Card { get { lock (Gate) return card; } }
        // Which root a folder belongs to, and its path below it
        internal static bool Split(Card c, string dir, out int place, out string rel)
        {
            place = -1; rel = ""; for (int i = 0; i < c.Places.Count; i++) if (Win.Inside(dir, c.Places[i].Here) && (place < 0 || c.Places[i].Here.Length > c.Places[place].Here.Length)) place = i; if (place < 0) return false; string root = c.Places[place].Here.TrimEnd('\\'); rel = dir.Length > root.Length ? dir.Substring(root.Length + 1).TrimEnd('\\') : ""; return true;
        }
        void Say(string s) { TeamSend j = Job; if (j != null) j.Log.Enqueue(s); else Log.Enqueue(s); }

        bool away; internal long Round;   // away: the folder could not be used, or this computer stood still, and the work has not been told yet. Round: when this round began
        void Loop()
        {
            long at = Wire.Ms; bool was = false; while (!stop)
            {
                long now = Wire.Ms, d = Math.Min(2000, now - at); if (now - at > LostSeconds * 500L) away = true; at = Round = now;   // never more than this at a time, so a computer that has been asleep does not think that all the others are gone
                try { Tick(was ? d : 0); was = true; Problem = ""; }
                catch (Exception e) { if (was) Say("warn|The team folder cannot be used: " + e.Message + ". Continues when it is back"); was = false; away = true; Problem = e is DmException || e is IOException || e is UnauthorizedAccessException ? e.Message : e.ToString(); if (mine != null && !Win.Exists(Win.Join(Dir, "main.lock"))) Unlock(); foreach (Computer c in Others) c.Silent = 0; }
                TeamSend j = Job; try { if (j != null) j.Each(); Show(); } catch (Exception e) { Say("error|" + e); Thread.Sleep(1000); } for (int i = 0; i < 8 && !stop; i++) Thread.Sleep(50);
            }
            try { Leave(); } catch (Exception) { } Unlock();
        }
        void Unlock() { FileStream f = mine; mine = null; if (f != null) try { f.Dispose(); } catch (Exception) { } }
        void Lock()
        {
            if (mine != null) return; int er = Win.Look(Folder); if (er != 0) throw new DmException(Win.Text(er) + ": " + Folder, er); Directory.CreateDirectory(Dir);
            try { mine = new FileStream(Win.Join(Dir, "main.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose); } catch (IOException e) { int code = Marshal.GetHRForException(e) & 0xFFFF; if (code == 32 || code == 33) throw new DmException("Another computer is the main computer in this folder. If it was just closed, wait a minute"); throw; }
            lock (Gate) cardNew = true;
        }
        void Tick(long d)
        {
            Lock(); List<string> dirs = new List<string>(); int er = Win.List(Dir, delegate(FindData f) { if ((f.Attr & 0x410) == 16 && f.Name.StartsWith("c-", StringComparison.Ordinal) && Wire.IsHex(f.Name.Substring(2), 16)) dirs.Add(f.Name); }); if (er != 0) throw new DmException(Win.Text(er) + ": " + Dir, er);
            Card k; bool tell; string cf = Win.Join(Dir, "main.dat"); lock (Gate) { k = card; k.Lost = LostSeconds; tell = cardNew; cardNew = false; } if (tell || !Win.Exists(cf)) try { Wire.Post(cf, k.Write(Version)); } catch (Exception) { lock (Gate) cardNew = true; throw; }
            foreach (string s in dirs) { string id = s.Substring(2); lock (Gate) if (all.Count < 200 && !all.Any(delegate(Computer x) { return x.Id == id; })) { Computer c = new Computer(); c.Id = id; c.Dir = Win.Join(Dir, s); all.Add(c); } }
            TeamSend j = Job; foreach (Computer c in Others)
            {
                // No folder and no work: it has left and taken its folder away itself
                bool there = dirs.Contains("c-" + c.Id); if (!there && (c.Left || !c.Known || j == null || !j.Has(c))) { lock (Gate) all.Remove(c); if (c.Known && !c.Left) Say("info|" + c.Name + " has left"); continue; }
                if (there) Read(c, k, d); else Quiet(c, d);
                if (there && c.Left && (j == null || !j.Has(c))) Empty(c.Dir);
            }
            if (j != null) { if (away) j.Back(); away = false; j.Tick(k); if (j.Adopted) ruling = true; } else if (tidy && Wire.Ms - tidyAt > 5000) { tidyAt = Wire.Ms; Clean(doneJob); } foreach (Computer c in Others) if (c.Known && !c.Left && dirs.Contains("c-" + c.Id)) try { Go(c, j); } catch (Exception) { if (Win.Look(Dir) != 0) throw; }   // only that computer's folder is the problem
        }
        void Quiet(Computer c, long d) { c.Silent += d; if (!c.Lost && c.Silent > LostSeconds * 1000.0) { lock (Gate) { c.Lost = true; c.Rate = c.MbRate = 0; c.Given.Clear(); c.Last = c.Echo = null; } if (c.Known) Say("warn|No contact with " + c.Name + ". The others take over its studies"); } }
        void Read(Computer c, Card k, long d)
        {
            int er; Slip s = Wire.Fetch(Win.Join(c.Dir, "me.dat"), 'C', 1 << 20, out er); if (s == null) { Quiet(c, d); return; }
            try
            {
                string name = Wire.Plain(s.Str(200), 60); if (s.Strange || s.Version != Version)
                {
                    if (c.Why != "version") Say("warn|" + name + " has another version of the program: " + s.Version); c.Version = s.Version; c.Name = name; c.Why = "version"; c.Known = true; if (s.Strange) return; s.Str(16); long b0 = s.Num(long.MaxValue); if (b0 == c.Beat) Quiet(c, d); else { c.Beat = b0; c.Silent = 0; c.Lost = false; } return;
                }
                string run = s.Str(16); long beat = s.Num(long.MaxValue); if (run == c.Run && beat == c.Beat) { Quiet(c, d); return; }
                int bits = s.Int(255); string why = Wire.Plain(s.Str(2000), 300); double rate = s.Real(), mb = s.Real(), fast = s.Real(); int places = s.Int(255), conns = s.Int(100000); Grant echo = s.Byte() == 1 ? Grant.Read(s) : null; int n = s.Int(60); bool same = k.Target != null && n == k.Target.Nodes.Count;
                long[] se = new long[n], by = new long[n]; double[] ra = new double[n], m2 = new double[n]; int[] op = new int[n]; string[] dn = new string[n]; for (int i = 0; i < n; i++) { se[i] = s.Num(long.MaxValue / 1000); by[i] = s.Num(long.MaxValue / 1000); ra[i] = s.Real(); m2[i] = s.Real(); op[i] = s.Int(100000); dn[i] = Wire.Plain(s.Str(1000), 200); }
                HashSet<string> begun = new HashSet<string>(), has = new HashSet<string>(); int q = s.Int(16); while (q-- > 0) { string id = s.Str(18); has.Add(id); if (s.Byte() == 1) begun.Add(id); } long heard = s.Num(long.MaxValue);
                // Only now, when the whole message has been understood, is anything in it used
                bool fresh = !c.Known, back = c.Lost; lock (Gate)
                {
                    if (run != c.Run) { c.Given.Clear(); c.Last = null; c.GoNow = true; if (c.Bytes.Length > 0) { if (spent.Length != c.Bytes.Length) spent = new long[c.Bytes.Length]; for (int i = 0; i < spent.Length; i++) spent[i] += c.Bytes[i] - c.Base[i]; } c.Size(0); }
                    c.Version = s.Version; c.Name = name; c.Run = run; c.Beat = beat; c.Silent = 0; c.Lost = false; c.Known = true; c.Files = (bits & 1) != 0; c.Pacs = (bits & 2) != 0; c.Yes = (bits & 4) != 0; if ((bits & 8) != 0 && !c.Left) Say("info|" + name + " has left"); c.Left = (bits & 8) != 0; c.Held = (bits & 16) != 0; c.Tested = (bits & 32) != 0; c.Calm = (bits & 64) != 0; c.Heard = heard - 1; c.Why = why; c.Rate = rate; c.MbRate = mb; c.Fast = fast; c.Places = places; c.Connections = conns; c.Begun = begun; c.Hands = has; c.Echo = same && echo != null && echo.Per.Length == n ? echo : null;
                    if (same) { bool first = c.Bytes.Length != n; c.Size(n); for (int i = 0; i < n; i++) { c.Sent[i] = se[i]; c.Bytes[i] = by[i]; if (first && fresh) c.Base[i] = by[i]; c.Rates[i] = ra[i]; c.Mb[i] = m2[i]; c.Open[i] = op[i]; c.Down[i] = dn[i]; } } if (echo != null && echo.Epoch == Epoch) c.Given.RemoveAll(delegate(Grant g) { return g.No <= echo.No; });
                }
                if (fresh) Say("info|" + name + " has joined"); else if (back) Say("info|" + name + " is back");
            }
            catch (InvalidDataException) { Quiet(c, d); } catch (IndexOutOfRangeException) { Quiet(c, d); } catch (ArgumentException) { Quiet(c, d); }
        }
        internal long Spent(int i) { lock (Gate) return i < spent.Length ? spent[i] : 0; } internal void NewDay() { lock (Gate) { spent = new long[0]; foreach (Computer c in all.Concat(new Computer[] { Me })) c.Base = (long[])c.Bytes.Clone(); } }
        void Go(Computer c, TeamSend j)
        {
            long now = Wire.Ms; bool rest = j != null && j.Paused; if (!c.GoNow && rest == c.Resting && now - c.GoAt < 1000) return; c.GoNow = false; Pen p = Wire.Begin('G', Version); p.Str(Epoch); p.Var((ulong)++c.GoBeat); if (rest && !c.Resting) lock (Gate) c.RestBeat = c.GoBeat; c.Resting = rest; p.Byte((ruling ? 1 : 0) | (rest ? 2 : 0)); List<KeyValuePair<string, int>> open = j == null ? new List<KeyValuePair<string, int>>() : j.GoOf(c); p.Var((ulong)open.Count); foreach (KeyValuePair<string, int> s in open) { p.Str(s.Key); p.Byte(s.Value); } Grant g = c.Last; p.Byte(g == null ? 0 : 1); if (g != null) g.Write(p);
            try { Wire.Post(Win.Join(c.Dir, "go.dat"), p); } catch (Exception) { c.GoNow = true; throw; } c.GoAt = now;
        }
        void Show()
        {
            TeamSend j = Job; if (j == null) { Me.Rate = Me.MbRate = 0; Me.Status = "Ready"; Me.Problem = ""; Me.Connections = 0; }
            foreach (Computer c in Others) { bool work = j != null && j.OpenOf(c).Length > 0; c.Status = c.Lost ? "No contact" : (c.Why == "version" ? "Another version" : (!c.Yes && c.Tested ? "Waits for an answer" : (c.Tested && !c.Files ? "Cannot read the files" : (c.Tested && !c.Pacs ? "Cannot reach the PACS" : (j != null && j.Paused ? (c.Resting && c.Still ? "Paused" : "Pausing") : (c.Held ? "Paused" : (work ? "Working" : "Ready"))))))); c.Problem = c.Lost ? "It has not answered for a while. The others do its work" : (c.Why == "version" ? "It has version " + c.Version + " and this computer has " + Version + ". Use the same DICOM-Migrator.ps1 on both" : c.Why); }
        }
        // Answers that come after the job is done are not needed any more
        Key doneJob; volatile bool tidy; long tidyAt; internal void Done(Key job) { doneJob = job; tidy = true; } internal void Begins() { tidy = false; }
        // Takes away what is left of a finished job
        internal void Clean(Key job)
        {
            foreach (Computer c in Others)
            {
                List<string> files = new List<string>(); Win.List(c.Dir, delegate(FindData f) { if (Wire.BatchOf(f.Name, 'b') != null || Wire.BatchOf(f.Name, 'r') != null) files.Add(f.Name); });
                foreach (string f in files) { string p = Win.Join(c.Dir, f); long at = 0; int er; Slip s = f[0] == 'b' ? Wire.Fetch(p, 'B', 64 << 20, out er) : Wire.More(p, 'R', ref at, out er).FirstOrDefault(); bool ours = s == null; try { if (s != null) ours = s.Key().Equals(job); } catch (Exception) { ours = true; } if (ours) Win.Delete(p); } if (c.Lost) Empty(c.Dir);
            }
        }
        // Only the files of this program. The folder stays if there is anything else in it
        internal static void Empty(string dir) { foreach (string f in new string[] { "me.dat", "go.dat", "me.dat.tmp", "go.dat.tmp" }) Win.Delete(Win.Join(dir, f)); Win.DeleteDir(dir); }
        void Leave()
        {
            if (mine == null || Job != null) return;   // with a job: the helpers finish what they have, exactly as if the computer had stopped
            Win.Delete(Win.Join(Dir, "main.dat")); for (int i = 0; i < 30; i++) { if (tidy) Clean(doneJob); bool any = false; Win.List(Dir, delegate(FindData f) { if (f.Name.StartsWith("c-", StringComparison.Ordinal)) any = true; }); if (!any) break; Thread.Sleep(100); }
            foreach (Computer c in Others) Empty(c.Dir); Unlock(); Win.DeleteDir(Dir);
        }
        // Stop the job first, otherwise the helpers finish the batches they have and wait for the main computer
        public void Close(int waitMs) { stop = true; if (waitMs > 0) th.Join(waitMs); }
    }

    // Tells the helpers about the files and the PACS, see Team.Setup. By itself as soon as something is chosen, so that they can test it, and once more as the first step of TeamSend
    public sealed class TeamSetup : Job
    {
        readonly Team team; readonly IEnumerable<Rec> files; readonly State state; readonly string[] roots, seenAs; readonly Target target; readonly string testAe, pacs, jobName;
        public TeamSetup(Team team, IEnumerable<Rec> files, State state, string[] roots, string[] seenAs, Target target, string testAe, string pacs, string jobName) { this.team = team; this.files = files; this.state = state; this.roots = roots; this.seenAs = seenAs; this.target = target; this.testAe = testAe; this.pacs = pacs; this.jobName = jobName; Title = "Telling the other computers"; }
        internal void Do() { team.Setup(files, state, roots, seenAs, target, testAe, pacs, jobName); } protected override void Run() { Do(); }
    }

    // Sending with several computers. Has the same numbers as Sender, for all computers together
    public sealed class TeamSend : Job, ISending
    {
        sealed class Piece { public Rec[] R; public string Avoid = ""; public bool Main; public double Work; public Computer Stay; }   // Stay: this computer has sent a part of the study, so it sends the rest too, as long as it can. Avoid: this computer has already failed with them. Main: only the main computer can read them
        // Soft: asked for back, but only if it has not begun. Forced: it has begun but cannot go on. Sums: the checksums of the corrected copies that it was given
        // V: 0 nothing yet, 1 sent, 2 failed, 3 not finished, 4 failed here and is tried by another, 5 moved
        sealed class Batch : Load { public Computer To; public byte[] V; public int[] Cut; public long Moved, Pos, PostedAt, Again; public double Work1; public bool Posted, Lost, Needs, Soft, Forced; public ulong[] Sums; public byte[] Msg; public int MsgN, Good, Odd; public string Why = ""; public Sheet Sheet; public string Cover = ""; }
        readonly Team team; readonly Target t; IEnumerable<Rec> files; readonly Dictionary<string, string> ae; readonly string defaultAe, root; readonly State state; readonly object gate;
        Rec[] recs = new Rec[0]; Unit[] units = new Unit[0]; int at; double free; readonly LinkedList<Piece> back = new LinkedList<Piece>(), last = new LinkedList<Piece>(); readonly Dictionary<string, Batch> live = new Dictionary<string, Batch>(), old = new Dictionary<string, Batch>(); readonly List<Batch> trash = new List<Batch>(); readonly HashSet<Rec> held = new HashSet<Rec>(), dual = new HashSet<Rec>(), counted = new HashSet<Rec>(), once = new HashSet<Rec>();   // dual: more than one computer may answer about it. once: has failed once
        int number, bad, grants; Runner own; Key job; long shareAt; DateTime day = DateTime.Today; long[] used; volatile bool ending, clean;
        public double Rate, MbRate; public readonly List<double> History = new List<double>(); public Target Target { get { return t; } } public volatile bool Prepared; public long NoAe, Held, Kept, Already, Changed, Damaged, Twins, Lone, Unsure; public List<Rec> Differ = new List<Rec>();   // Twins, Lone, Differ: see Sender. Held: not sent, they still need a correction. Of Failed: Kept = corrected, but the PACS kept its old version, Changed = another file now than at the scan, Damaged = cut off. Already: the PACS had them before, they count as sent. Unsure, of Kept: this version may have been sent before without an answer, so nobody knows which one the PACS has (State.DoubtWhy). They do not count as sent
        public Team Team { get { return team; } }
        // MainSends: the main computer sends too. MaxConnections: for all computers together, to every server. 0 = no limit
        public string What { get { return "Send"; } } public IEnumerable<StudyRow> Answers { get { return null; } } public bool MainSends = true; public int MaxConnections; public TeamSetup Setup; internal volatile bool Adopted;
        // The same as for Sender. Setup or Team.Setup must have been given
        public TeamSend(Team team, Target t, IEnumerable<Rec> files, Dictionary<string, string> ae, string defaultAe, string root, State state) { this.team = team; gate = team.Gate; this.t = t; this.files = files; this.ae = ae; this.defaultAe = defaultAe ?? ""; this.root = root; this.state = state; Title = "Sending"; }

        protected override void Run()
        {
            if (t.Nodes.Count == 0 || t.Nodes.Count > 60) throw new DmException("There is no server to send to"); if (Setup != null) { Now = "Telling the other computers"; Setup.Do(); } Card c = team.Card; if (c.Target == null) throw new DmException("The other computers have not been told about the files and the PACS yet"); if (c.Target.Nodes.Count != t.Nodes.Count) throw new DmException("The servers have been changed. Test the computers again"); if (team.Job != null) throw new DmException("The computers are already sending"); if (state.Problem.Length > 0) throw new DmException("What has been sent is not known for certain: " + state.Problem); job = c.Job;
            Now = "Preparing the list"; Groups g = new Groups(files, delegate(Rec r) { if (!r.Ok || r.Dup || r.Sent) return false; if (!Needs(r)) return true; lock (needs) needs.Add(r.Sop); return false; }, ae, defaultAe, true, delegate() { return Stop; }, delegate(long n) { Now = "Preparing the list: " + n.ToString("N0", CultureInfo.InvariantCulture) + " files"; }); files = null; if (Stop) return;
            recs = g.Recs; units = g.Units; NoAe = g.NoAe; Twins = g.Same; Lone = g.Alone; Differ = g.Differ; Total = recs.Length; if (Differ.Count > 0) Log.Enqueue("error|" + Differ.Count + " files are not sent: they have the same image ID as another file, but they are not the same image"); foreach (Rec r in Differ.Take(20)) Log.Enqueue("error|Not sent, same ID as another image: " + r.Path); if (Lone > 0) Log.Enqueue("warn|" + Lone + " files are not sent: they are duplicates of images that are not among the chosen ones"); if (Twins > 0) Log.Enqueue("info|" + Twins + " duplicates are left out (same ID, size and details)"); Held = needs.Count; if (Held > 0) Log.Enqueue("warn|" + Held + " images still need a correction and are not sent"); foreach (Rec r in recs) free += Load.Work(r); if (NoAe > 0) Log.Enqueue("warn|" + NoAe + " images are left out: no AE title is chosen for their clinic name"); used = new long[t.Nodes.Count]; for (int i = 0; i < used.Length; i++) used[i] = t.Nodes[i].Day == DateTime.Today ? t.Nodes[i].DayBytes : 0;
            Computer me = team.Me; lock (gate) { foreach (Computer x in team.Others) { x.Given.Clear(); x.Last = null; x.Done = x.Failed = x.DoneBytes = 0; } me.Given.Clear(); me.Last = me.Echo = null; me.Size(0); me.Size(t.Nodes.Count); me.Done = me.Failed = me.DoneBytes = 0; me.Fast = 0; team.NewDay(); }
            // Results that came while this computer was away are used before anything is sent
            Now = "Looking for results from the other computers"; team.Begins(); team.Job = this; try
            {
                for (int i = 0; !Adopted && !Stop && i < 1200; i++) { Thread.Sleep(50); if (i > 60 && team.Problem.Length > 0) break; } Now = Total == 0 ? "There is nothing to send" : ""; Prepared = true;
                if (MainSends) own = new Runner(t, delegate() { return Paused; }, Mine, delegate() { lock (gate) return Any(me); }, delegate(Load l, int i, char what, string why) { lock (gate) Verdict((Batch)l, i, what, why); }, delegate(Load l) { lock (gate) End((Batch)l, false); }, Own);
                double from = Seconds; while (!Stop && !Finished()) { Thread.Sleep(50); if (Seconds - from < 1) continue; from = Seconds; Sum(); }
                bool whole = !Stop; if (own != null) { own.Stop = true; while (own.Alive) Thread.Sleep(20); } ending = true;
                // Stopped: the others stop too, and what they had sent is written down
                long till = Wire.Ms + 15000; while (Wire.Ms < till && team.Problem.Length == 0 && Waits()) Thread.Sleep(50); bool safe = state.Safe(); Sum(); if (whole && safe && team.Problem.Length == 0) { clean = true; while (Wire.Ms < till && team.Problem.Length == 0 && clean) Thread.Sleep(50); }
                if (Unsure > 0) Log.Enqueue("warn|" + Unsure + " corrected images are not called sent. " + State.DoubtWhy);
                if (whole && Done != Total) throw new DmException((Total - Done) + " images were not handled. Start again to send them");
            }
            finally { ending = true; if (own != null) own.Stop = true; team.Job = null; Rate = MbRate = 0; Wait = ""; foreach (Node n in t.Nodes) { n.Rate = n.MbRate = 0; n.Open = 0; } }
        }
        readonly HashSet<Key> needs = new HashSet<Key>(); bool Needs(Rec r) { return r.Need || state.Holds(r) || state.NeedCount > 0 && state.WhyNeed(r).Length > 0; }
        // Not to be sent any more. A correction can have been asked for after the list was made
        bool Skip(Rec r) { if (r.Sent || !r.Ok || r.Dup || Final(r)) return true; if (!Needs(r)) return false; if (First(r)) { Held++; Interlocked.Decrement(ref Total); } return true; }
        // Not sent and not failed: the corrected copy is away, and the original has the old values. Like in Sender
        void Hold(Rec r, string why) { once.Remove(r); if (!First(r)) return; Held++; Interlocked.Decrement(ref Total); if (++bad <= 1000) Log.Enqueue("warn|" + r.Path + " is not sent: " + why); }
        bool Finished() { lock (gate) return at >= units.Length && back.Count == 0 && last.Count == 0 && live.Count == 0; }
        bool Waits() { lock (gate) return trash.Count > 0 || live.Values.Any(delegate(Batch b) { return b.Posted && !b.To.Lost; }); }
        internal bool Has(Computer c) { lock (gate) return live.Values.Concat(old.Values).Concat(trash).Any(delegate(Batch b) { return b.To == c; }); }
        // Paused, but some computer has not said yet that nothing is on its way
        public bool Settling { get { if (!Paused || !Running) return false; Runner o = own; return o != null && !o.Calm || team.Others.Any(delegate(Computer c) { return !(c.Lost || c.Left || !c.Known || c.Why == "version") && !(c.Resting && c.Still); }); } }
        // The numbers of all computers together, once a second
        void Sum()
        {
            double r = 0, m = 0; Computer me = team.Me; lock (gate)
            {
                if (own != null) { Target x = own.Now; me.Rate = own.Rate; me.MbRate = own.MbRate; me.Connections = 0; me.Status = Paused ? (own.Calm ? "Paused" : "Pausing") : (x != null ? "Working" : "Ready"); me.Problem = own.Wait; me.Fast = own.Speed; for (int i = 0; i < t.Nodes.Count; i++) { Node n = x == null ? null : x.Nodes[i]; me.Sent[i] = own.SentOf(i); me.Bytes[i] = own.BytesOf(i); me.Rates[i] = n == null ? 0 : n.Rate; me.Mb[i] = n == null ? 0 : n.MbRate; me.Open[i] = n == null ? 0 : n.Open; me.Connections += me.Open[i]; me.Down[i] = n == null ? "" : (n.Down ? "!" : "") + n.Message; } }
                else { me.Status = "Ready"; me.Problem = "This computer does not send"; }
                List<Computer> l = team.Others.Where(delegate(Computer c) { return c.Known && !c.Lost && !c.Left && c.Bytes.Length == t.Nodes.Count; }).ToList(); if (own != null) l.Add(me); foreach (Computer c in l) { r += c.Rate; m += c.MbRate; }
                for (int i = 0; i < t.Nodes.Count; i++)
                {
                    Node n = t.Nodes[i]; double a = 0, b = 0; int open = 0, down = 0; string why = ""; foreach (Computer c in l) { a += c.Rates[i]; b += c.Mb[i]; open += c.Open[i]; if (c.Down[i].StartsWith("!", StringComparison.Ordinal)) down++; if (c.Down[i].Length > 0) why = c.Down[i].TrimStart('!'); } n.Rate = a; n.MbRate = b; n.Open = open; n.Down = l.Count > 0 && down == l.Count; n.Message = why;
                    long all = 0; foreach (Computer c in team.Others.Concat(new Computer[] { me })) if (c.Sent.Length == t.Nodes.Count) all += c.Sent[i]; n.Sent = all; n.Day = day; n.DayBytes = Today(i); n.Bytes = n.DayBytes - used[i];
                }
                bool any = l.Any(delegate(Computer c) { return c.Fit; }); Wait = Paused ? "" : (state.Problem.Length > 0 ? "What has been sent cannot be saved: " + state.Problem : (!any ? "No computer can send now. Continues when one of them can" : (r == 0 && own != null && own.Wait.Length > 0 ? own.Wait : "")));
            }
            Rate = r; MbRate = m; lock (History) { History.Add(r); if (History.Count > 3600) History.RemoveRange(0, 600); }
        }

        // ---- who gets what. Everything here is called with the lock held
        // For the tests: who got each batch, and why it was given back or cut
        internal Action<string> Trace; void Note(string what, Batch b, string more) { Action<string> t = Trace; if (t != null) t(what + " " + b.Id + " " + b.To.Name + more); }
        static string Parts(Batch b, bool half) { StringBuilder s = new StringBuilder(); for (int k = 0; k < b.Cut.Length; k++) { int e = k + 1 < b.Cut.Length ? b.Cut[k + 1] : b.R.Length, n = 0; string u = ""; for (int i = b.Cut[k]; i < e; i++) if (b.R[i] != null) { u = b.R[i].M.Study; if (b.V[i] == 1) n++; } if (!half || n < e - b.Cut[k]) s.Append(' ').Append(u).Append('=').Append(n).Append('/').Append(e - b.Cut[k]); } return s.ToString(); }
        bool Others(Computer c) { if (!c.IsMain && MainSends) return true; foreach (Computer x in team.Others) if (x != c && x.Fit) return true; return false; }
        bool Here(Computer c) { return c.IsMain ? MainSends : c.Fit && Array.IndexOf(team.Others, c) >= 0; }
        bool For(Piece p, Computer c) { if (p.Stay != null && p.Stay != c && Here(p.Stay)) return false; return p.Main ? c.IsMain : p.Avoid.Length == 0 || p.Avoid != c.Id || !Others(c); }
        bool Any(Computer c) { if (at < units.Length) return true; foreach (Piece p in back) if (For(p, c)) return true; return false; }
        static double Speed(Computer c) { return c.Fast > 0 ? c.Fast : 5e6; }
        // The size of a batch: some time of work for that computer. Smaller and smaller near the end, so that all finish together
        double Want(Computer c)
        {
            double all = 0; foreach (Computer x in team.Others) if (x.Fit) all += Speed(x); if (MainSends) all += Speed(team.Me); double sec = Math.Min(team.BatchSeconds, Math.Max(1, 0.35 * free / Math.Max(1, all))); return Speed(c) * (c.Fast > 0 ? sec : Math.Min(sec, 8));
        }
        bool Take(LinkedList<Piece> from, Computer c, double want, ref double work, List<Rec> l, List<int> cut)
        {
            for (LinkedListNode<Piece> x = from.First; x != null; x = x.Next) { Piece p = x.Value; if (!For(p, c) || l.Count > 0 && (work + p.Work > want * 1.3 || l.Count + p.R.Length > Wire.MostImages)) continue; from.Remove(x); int n0 = l.Count; foreach (Rec r in p.R) if (!Skip(r)) l.Add(r); if (l.Count > n0) { cut.Add(n0); work += p.Work; } free -= p.Work; return true; } return false;
        }
        Batch Give(Computer c)
        {
            if (ending || Stop || state.Problem.Length > 0) return null; double want = Want(c), work = 0; List<Rec> l = new List<Rec>(); List<int> cut = new List<int>(); bool end = false; while (work < want && Take(back, c, want, ref work, l, cut)) { }
            while (work < want && at < units.Length)
            {
                Unit u = units[at]; int n0 = l.Count, stop = Math.Min(u.End, u.Next + Wire.MostImages); double w = 0; for (int i = u.Next; i < stop; i++) if (!recs[i].Sent && !held.Contains(recs[i])) w += Load.Work(recs[i]); if (l.Count > 0 && (work + w > want * 1.3 || l.Count + stop - u.Next > Wire.MostImages)) break;
                for (int i = u.Next; i < stop; i++) { Rec r = recs[i]; if (!held.Contains(r)) { if (r.Sent) free -= Load.Work(r); else if (!Skip(r)) l.Add(r); } recs[i] = null; } free -= w; if (l.Count > n0) { cut.Add(n0); work += w; }
                // Too large for one batch: the same computer gets the rest of the study later
                for (int from = stop; from < u.End; from += Wire.MostImages) { List<Rec> x = new List<Rec>(); for (int i = from; i < Math.Min(u.End, from + Wire.MostImages); i++) { Rec r = recs[i]; recs[i] = null; if (held.Contains(r)) continue; free -= Load.Work(r); if (!r.Sent) x.Add(r); } Put(back, x, "", false, c); } units[at++] = null;
            }
            if (l.Count == 0) { end = true; while (work < want && Take(last, c, want, ref work, l, cut)) { } } if (l.Count == 0) return null;
            Batch b = new Batch(); b.Id = team.Epoch + "-" + ++number; b.To = c; b.R = l.ToArray(); b.Told = new bool[l.Count]; b.V = new byte[l.Count]; b.Cut = cut.ToArray(); b.ToEnd = end; b.Work1 = work; b.Moved = Wire.Ms; b.St = state; b.Cover = Cover(); b.Ae = ae; b.DefaultAe = defaultAe; b.Root = root; foreach (Rec r in b.R) if (r.Error || r.Is(Rec.Keeps)) r.Change(16 | Rec.Keeps, 0); live[b.Id] = b; if (Trace != null) Note("give", b, (end ? " tail" : "") + Parts(b, false)); return b;
        }
        int needSeen = -1; bool Holding(Batch b) { for (int i = 0; i < b.R.Length; i++) { Rec r = b.R[i]; if (r != null && b.V[i] == 0 && !r.Sent && Needs(r)) return true; } return false; }
        // How Anonymise stands. A batch that was made when it stood in another way is taken back, also when it has been begun
        string Cover() { int h = state.Hiding; return h == 2 ? "2" + state.Veil : h == 1 ? "1" : "0"; }
        Load Mine(bool hold) { if (hold) return null; lock (gate) return team.Me.Last == null || !Can(team.Me) ? null : Give(team.Me); }
        bool First(Rec r) { return !dual.Contains(r) || counted.Add(r); }
        // Corrected images, with their checksum, that a computer was given and did not answer about. It may have sent them. When the PACS then says that it already has the image, that can be this version or an older one, and nobody can tell
        readonly HashSet<Tuple<Rec, ulong>> maybe = new HashSet<Tuple<Rec, ulong>>(); readonly HashSet<Rec> unsure = new HashSet<Rec>(); bool Maybe(Rec r) { return maybe.Count > 0 && State.Corrected(r) && maybe.Contains(Tuple.Create(r, state.SumOf(r))); }
        // The PACS has answered that it already had it. It is not sent again in this job
        bool Final(Rec r) { char x; return no.Count > 0 && no.TryGetValue(r, out x) && x == 'K'; }
        // The own Sender does not know about the other computers and calls it a kept old version
        const string Look = " (0111): it may have been sent before without an answer. Look at it in the PACS. If it is the old one, remove it there and send again";
        void Own(string s)
        {
            if (s.IndexOf(State.KeptWhy, StringComparison.Ordinal) >= 0) lock (gate) foreach (Tuple<Rec, ulong> x in maybe) if (s.IndexOf(x.Item1.Path + ": ", StringComparison.Ordinal) >= 0 && Maybe(x.Item1)) { s = s.Replace(State.KeptWhy + " of a corrected image (0111). Remove it in the PACS and send again", State.DoubtWhy + Look); break; }
            Log.Enqueue(s);
        }
        readonly Dictionary<Rec, char> no = new Dictionary<Rec, char>();   // counted as failed. A late answer can still say that one of them was sent
        bool First1(Rec r) { return !counted.Contains(r); } void Count(char what, int n) { if (what == 'K') Kept += n; else if (what == 'C') Changed += n; else if (what == 'D') Damaged += n; }
        void Tell(Batch b, Rec r, string why) { if (!b.To.IsMain && ++bad <= 1000) Log.Enqueue("error|" + r.Path + ": " + why + " (" + b.To.Name + ")"); }
        bool Handled(Rec r, bool sent) { if (!First(r)) return false; Interlocked.Increment(ref Done); if (sent) Interlocked.Add(ref Bytes, r.Size); else Interlocked.Increment(ref Failed); return true; }
        void Verdict(Batch b, int i, char what, string why)
        {
            Rec r = b.R[i]; if (r == null || b.V[i] == 1 || b.V[i] == 5) return; b.Moved = Wire.Ms; Computer c = b.To;
            bool doubt = what == 'P' || what == 'K' && Maybe(r); if (what == 'P') what = 'K'; else if (what == 'S' && unsure.Remove(r)) Unsure--;   // S: the lost computer is back and knows that this version was sent
            if (what == 'K') { if (!r.Sent) { if (b.Lost && b.V[i] != 0) return; if (!c.IsMain || doubt) state.Kept(r, doubt); } if (!r.Sent) { if (b.V[i] == 0) { b.V[i] = 2; c.Failed++; b.Good++; once.Remove(r); if (Handled(r, false)) { Kept++; no[r] = what; } doubt = State.IsDoubt(state.WhyBad(r)); if (doubt && Final(r) && unsure.Add(r)) Unsure++; Tell(b, r, state.WhyBad(r) + (doubt ? Look : "")); } return; } if (First1(r)) Already++; }
            if (what == 'S' || what == 'K') { if (!r.Sent) state.Sent(r, c.Name); b.V[i] = 1; b.Good++; once.Remove(r); c.Done++; c.DoneBytes += r.Size; if (no.TryGetValue(r, out what)) { no.Remove(r); Count(what, -1); Interlocked.Decrement(ref Failed); Interlocked.Add(ref Bytes, r.Size); } else Handled(r, true); return; }
            if (b.Lost || b.V[i] != 0) return; if (r.Sent) { b.V[i] = 1; Handled(r, true); return; } if (what == 'R') { b.V[i] = 3; return; } if (what == 'H') { b.V[i] = 2; Hold(r, why); return; }
            if (what == 'N' && (why == State.OldWhy || why == State.BareWhy)) { b.V[i] = 2; state.Need(r, why); Hold(r, why); return; }   // the copy is not anonymised as it should be. It waits, as it does when the main computer sends
            c.Failed++; if (!c.IsMain && what == 'X') { b.Odd++; b.Why = why; if (once.Add(r)) { b.V[i] = 4; return; } }
            b.V[i] = 2; once.Remove(r); if (!c.IsMain) { if (what == 'N') why = Loaded.SpoiledWhy; state.Bad(r, why); if (what == 'N') state.Need(r, why); Tell(b, r, why); } if (Handled(r, false)) { Count(what, 1); no[r] = what; }
        }
        void Put(LinkedList<Piece> to, List<Rec> l, string avoid, bool main, Computer stay) { if (l.Count == 0) return; Piece p = new Piece(); p.Stay = stay; p.R = l.ToArray(); p.Avoid = avoid; p.Main = main; foreach (Rec r in l) p.Work += Load.Work(r); free += p.Work; to.AddLast(p); }
        // The computer is ready with the batch, or it is lost. Images without an answer go to someone else, study by study
        void End(Batch b, bool lost)
        {
            if (!live.Remove(b.Id)) { if (!lost && old.Remove(b.Id)) trash.Add(b); return; }
            if (Trace != null) Note("end", b, (lost ? " lost" : "") + (b.Cancel ? " taken back" : "") + (b.V.Contains((byte)3) ? " cut" : "") + Parts(b, true));
            Computer c0 = b.To; for (int k = 0; k < b.Cut.Length; k++) { int e = k + 1 < b.Cut.Length ? b.Cut[k + 1] : b.R.Length; List<Rec> none = new List<Rec>(), rest = new List<Rec>(), again = new List<Rec>(); bool begun = false; for (int i = b.Cut[k]; i < e; i++) { Rec r = b.R[i]; if (b.V[i] == 1) begun = true; if (r == null || r.Sent) continue; if (State.Corrected(r) && (lost ? b.Posted : b.V[i] == 3 || b.V[i] == 4)) maybe.Add(Tuple.Create(r, c0.IsMain ? state.SumOf(r) : b.Sums == null ? 0 : b.Sums[i])); if (b.V[i] == 0) { if (lost) dual.Add(r); none.Add(r); } else if (b.V[i] == 3) rest.Add(r); else if (b.V[i] == 4) again.Add(r); } Computer stay = lost || b.Forced || b.Good == 0 ? null : b.To; Put(b.ToEnd ? last : back, none, "", false, begun || rest.Count > 0 ? stay : null); Put(last, rest, "", false, stay); Put(back, again, b.To.Id, false, null); }
            Computer c = b.To; if (lost) { b.Lost = true; if (b.Posted) old[b.Id] = b; return; } if (b.Posted) trash.Add(b); if (c.IsMain) return;
            if (b.Good == 0 && b.Odd > 0) { c.BadRuns++; c.RestTo = Wire.Ms + 15000L * Math.Min(20, 1 << Math.Min(5, c.BadRuns)); Log.Enqueue("warn|" + c.Name + " could not send anything: " + b.Why + ". The others take over and it is tried again later"); } else if (b.Good > 0) c.BadRuns = 0;
        }
        // For the tests: asks for every batch back, also those that have been begun
        internal int AskBack() { lock (gate) { int n = 0; foreach (Batch b in live.Values) if (!b.To.IsMain && b.Posted && !b.Cancel) { b.Cancel = b.Soft = true; b.To.GoNow = true; n++; if (Trace != null) Note("take back", b, " (test)"); } return n; } }
        // Batch -> 0 = send it, 1 = withdrawn, 2 = give it back if you have not begun. The computer closes a withdrawn one also if it has never read it
        static int Order(Batch b, bool ending) { return b.Lost || ending || b.Cancel && !b.Soft ? 1 : (b.Cancel ? 2 : 0); }
        internal List<KeyValuePair<string, int>> GoOf(Computer c) { lock (gate) return live.Values.Concat(old.Values).Where(delegate(Batch b) { return b.To == c && b.Posted; }).OrderBy(delegate(Batch b) { return b.Cancel || b.Lost || ending; }).Take(60).Select(delegate(Batch b) { return new KeyValuePair<string, int>(b.Id, Order(b, ending)); }).ToList(); }
        internal string[] OpenOf(Computer c) { lock (gate) return ending ? new string[0] : live.Values.Where(delegate(Batch b) { return b.To == c && b.Posted && !b.Cancel; }).Select(delegate(Batch b) { return b.Id; }).ToArray(); }

        // ---- the limits. Someone gets more only when the others are known to use less
        long Today(int i) { long u = used[i] + team.Spent(i); foreach (Computer c in team.Others.Concat(new Computer[] { team.Me })) if (c.Bytes.Length > i) u += c.Bytes[i] - c.Base[i]; return u; }
        static double[] Fill(double limit, double[] want)
        {
            double[] g = new double[want.Length]; List<int> open = Enumerable.Range(0, want.Length).ToList(); double left = limit; while (open.Count > 0) { double part = Math.Max(0, left / open.Count); List<int> small = open.Where(delegate(int i) { return want[i] <= part; }).ToList(); if (small.Count == 0) { foreach (int i in open) g[i] = part; break; } foreach (int i in small) { g[i] = want[i]; left -= want[i]; open.Remove(i); } } return g;
        }
        List<Computer> all; bool[] fit, busy; Grant[] give;
        void Part(double limit, double[] wish, Func<Computer, Grant, double> what, Action<Grant, double> set, Func<double, double> round)
        {
            for (int i = 0; i < all.Count; i++) { double others = 0; for (int j = 0; j < all.Count; j++) if (j != i) { Computer c = all[j]; double m = c.Most(delegate(Grant g) { return what(c, g); }); if (j < i) m = Math.Max(m, what(c, give[j])); others += m; } set(give[i], round(Math.Max(0, Math.Min(wish[i], limit - others)))); }
        }
        // Someone who has been slow for 5 s gets less for 15 s. Shares that move all the time cost more than they give, because every move waits for an answer
        sealed class Slow { public long Since, Until; public double Want; }
        readonly Dictionary<string, Slow> slow = new Dictionary<string, Slow>();
        double Wants(string who, double limit, double u, double h)
        {
            Slow s; if (!slow.TryGetValue(who, out s)) slow[who] = s = new Slow(); long now = Wire.Ms; if (now < s.Until) return s.Want; if (h <= 0 || u >= 0.6 * h || now - began < 10000) { s.Since = 0; return limit; }
            if (s.Since == 0) s.Since = now; if (now - s.Since < 5000) return limit; s.Since = 0; s.Until = now + 15000; return s.Want = Math.Max(1.4 * u, limit * 0.05);
        }
        double[] Wish(int node, double limit, Func<Computer, double> use, Func<Grant, double> had)
        {
            double[] want = new double[all.Count]; for (int i = 0; i < want.Length; i++) { Computer c = all[i]; double h = c.Last == null ? 0 : had(c.Last), u = use(c); want[i] = !fit[i] ? 0 : (!busy[i] ? limit * 0.05 : (c.Fast > 0 ? Wants(c.Id + "|" + node, limit, u, h) : limit)); }
            // When all of them were slow for a moment something is left over. It is shared out too, otherwise the total gets smaller and smaller
            double[] f = Fill(limit, want); double sum = f.Sum(), work = 0; for (int i = 0; i < f.Length; i++) if (busy[i]) work += f[i]; if (work > 0 && sum < limit) for (int i = 0; i < f.Length; i++) if (busy[i]) f[i] *= 1 + (limit - sum) / work; return f;
        }
        long began = Wire.Ms;
        void Shares()
        {
            int nodes = t.Nodes.Count; Computer me = team.Me; if (day != DateTime.Today) { day = DateTime.Today; team.NewDay(); for (int i = 0; i < nodes; i++) used[i] = 0; }
            if (own != null) { Grant f = own.Force; me.Echo = f; if (f != null) me.Given.RemoveAll(delegate(Grant g) { return g.No <= f.No; }); for (int i = 0; i < nodes; i++) me.Bytes[i] = own.BytesOf(i); }
            all = new List<Computer>(); if (MainSends) all.Add(me); all.AddRange(team.Others.Where(delegate(Computer c) { return c.Known && !c.Lost && !c.Left; })); fit = all.Select(delegate(Computer c) { return c.Fit; }).ToArray(); busy = all.Select(delegate(Computer c) { return live.Values.Any(delegate(Batch b) { return b.To == c; }); }).ToArray();
            give = new Grant[all.Count]; for (int i = 0; i < give.Length; i++) { give[i] = new Grant(nodes); give[i].Epoch = team.Epoch; } Func<double, double> plain = delegate(double x) { return x; };
            if (t.MaxPerSecond > 0) Part(t.MaxPerSecond, Wish(-1, t.MaxPerSecond, delegate(Computer c) { return c.Rate; }, delegate(Grant g) { return g.Rate; }), delegate(Computer c, Grant g) { return g.Rate; }, delegate(Grant g, double x) { g.Rate = x; }, plain);
            for (int k = 0; k < nodes; k++)
            {
                int i = k; Node n = t.Nodes[i]; if (n.MaxPerSecond > 0) Part(n.MaxPerSecond, Wish(i, n.MaxPerSecond, delegate(Computer c) { return c.Rates.Length > i ? c.Rates[i] : 0; }, delegate(Grant g) { return g.Per[i]; }), delegate(Computer c, Grant g) { return g.Per[i]; }, delegate(Grant g, double x) { g.Per[i] = x; }, plain);
                if (MaxConnections > 0) { // Someone who has nothing to do keeps one, so that it can begin
                    double[] w = new double[all.Count]; int f = 0, j = 0, most = MaxConnections, fits = fit.Count(delegate(bool x) { return x; }); bool[] on = new bool[all.Count]; for (int q = 0; q < w.Length; q++) if (fit[q] && (busy[q] || Any(all[q]))) { on[q] = true; f++; } if (f == 0 || MaxConnections <= fits) { on = fit; f = fits; } else for (int q = 0; q < w.Length; q++) if (fit[q] && !on[q]) { w[q] = 1; most--; } for (int q = 0; q < w.Length; q++) if (on[q]) { w[q] = most / f + (j < most % f ? 1 : 0); j++; } Part(MaxConnections, w, delegate(Computer c, Grant g) { return g.Conn[i]; }, delegate(Grant g, double x) { g.Conn[i] = (int)x; }, delegate(double x) { return Math.Floor(x + 1e-6); }); }
                if (n.MaxGbDay > 0)
                {
                    // Counted from what every computer has sent so far
                    double left = Math.Max(0, n.MaxGbDay * 1e9 - Today(i)); double[] w = new double[all.Count]; for (int q = 0; q < w.Length; q++) w[q] = !fit[q] ? 0 : (busy[q] ? left : left * 0.05); w = Fill(left, w); Func<Computer, double> sent = delegate(Computer c) { return c.Bytes.Length > i ? c.Bytes[i] : 0; };
                    for (int q = 0; q < all.Count; q++) { double others = 0; for (int j = 0; j < all.Count; j++) if (j != q) { double m = all[j].Most(delegate(Grant g) { return g.UpTo[i]; }); if (j < q) m = Math.Max(m, give[j].UpTo[i]); others += Math.Max(0, m - sent(all[j])); } give[q].UpTo[i] = (long)(sent(all[q]) + Math.Max(0, Math.Min(w[q], left - others))); }
                }
            }
            for (int i = 0; i < all.Count; i++) { Computer c = all[i]; if (!give[i].Differs(c.Last)) continue; give[i].No = ++grants; c.Last = give[i]; c.Given.Add(give[i]); c.GoNow = true; if (c.IsMain && own != null) own.Give(give[i]); }
        }
        // It may use at least one server now
        bool Can(Computer c) { if (c.Last == null || c.Last.Rate == 0) return false; for (int i = 0; i < t.Nodes.Count; i++) if (c.Last.Conn[i] != 0 && c.Last.Per[i] != 0 && (c.Last.UpTo[i] < 0 || c.Bytes.Length > i && c.Last.UpTo[i] > c.Bytes[i])) return true; return false; }

        // ---- the shared folder. Called by the thread of the team. This one also when the folder cannot be reached
        internal void Each()
        {
            lock (gate)
            {
                Computer[] now = team.Others; foreach (Batch b in live.Values.ToArray()) if (!b.To.IsMain && (b.To.Lost || b.To.Why == "version" || Array.IndexOf(now, b.To) < 0 || b.To.Left && !b.Posted)) End(b, true);
                if (Wire.Ms - shareAt > 1000 && !ending && (own != null || !MainSends)) { shareAt = Wire.Ms; Shares(); }
            }
        }
        // The folder has been away, or this computer has been asleep. No answer could be read during that time, so no batch is late because of it
        internal void Back() { lock (gate) { long ms = Wire.Ms; foreach (Batch b in live.Values) if (b.Posted) b.PostedAt = b.Moved = ms; } }
        internal void Tick(Card k)
        {
            if (!Adopted) { Adopt(); Adopted = true; } Batch[] open; lock (gate) open = live.Values.Concat(old.Values).Where(delegate(Batch b) { return !b.To.IsMain && b.Posted; }).ToArray(); foreach (Batch b in open) Results(b);
            // Nothing is taken away before it is safely on this computer's own disk
            Batch[] gone; lock (gate) gone = trash.ToArray(); if (gone.Length > 0 && state.Safe()) foreach (Batch b in gone) { int e1 = Win.Delete(Of(b, 'b')), e2 = Win.Delete(Of(b, 'r')); if ((e1 == 0 || e1 == 2 || e1 == 3) && (e2 == 0 || e2 == 2 || e2 == 3)) lock (gate) trash.Remove(b); }
            if (clean) { team.Clean(job); team.Done(job); clean = false; } if (ending || Stop || !Prepared) return; Batch[] post; lock (gate)
            {
                // First one for everybody, then the next one in advance
                if (!Paused) for (int most = 1; most <= 2; most++) foreach (Computer c in team.Others.OrderByDescending(delegate(Computer x) { return x.Fast; })) if (c.Fit && Can(c) && live.Values.Count(delegate(Batch b) { return b.To == c; }) < most) Give(c);
                foreach (Batch b in live.Values) if (b.Soft && b.To.Begun.Contains(b.Id)) { b.Cancel = b.Soft = false; b.Moved = Wire.Ms; b.To.GoNow = true; if (Trace != null) Note("keeps", b, ""); }
                string cover = Cover(); int nv = state.NeedVer; bool look = nv != needSeen; needSeen = nv; foreach (Batch b in live.Values.ToArray()) if (!b.To.IsMain && (b.Cover != cover || look && Holding(b))) { if (!b.Posted) End(b, false); else if (!b.Cancel || b.Soft) { b.Cancel = true; b.Soft = false; b.To.GoNow = true; if (Trace != null) Note("take back", b, " held"); } }
                Recall(); long ms = Wire.Ms; foreach (Batch b in live.Values.ToArray())
                {
                    // It answers, but does not have the batch: the file was damaged, or the end of the answers was
                    if (b.To.IsMain || !b.Posted) continue; if (b.To.Hands.Contains(b.Id)) { b.Msg = null; b.PostedAt = ms; } else if (team.Round - b.PostedAt > team.LostSeconds * 1000L && !b.To.Lost) End(b, true);
                }
                post = live.Values.Where(delegate(Batch b) { return !b.To.IsMain && (!b.Posted || b.Msg != null && !b.Cancel && ms - b.Again > 5000); }).ToArray();
            }
            foreach (Batch b in post)
            {
                if (b.Msg == null) { Build(b, k); if (b.Msg == null) { lock (gate) End(b, false); continue; } } if (!b.Posted && b.Cover != Cover()) { lock (gate) End(b, false); continue; }
                try { Wire.Post(Of(b, 'b'), b.Msg, b.MsgN); } catch (Exception) { if (Win.Look(team.Dir) != 0) throw; continue; } lock (gate) { b.Again = Wire.Ms; if (!b.Posted) { b.Posted = true; b.PostedAt = b.Again; } } b.To.GoNow = true;
            }
        }
        static string Of(Batch b, char kind) { return Win.Join(b.To.Dir, kind + "-" + b.Id + ".dat"); }
        // Someone has nothing to do while another has a batch that it has not begun, or cannot get on with the one it has
        void Recall()
        {
            if (Any(team.Me)) return; List<Computer> idle = new List<Computer>(); if (own != null && own.Now == null && Can(team.Me)) idle.Add(team.Me); foreach (Computer c in team.Others) if (c.Fit && Can(c) && !live.Values.Any(delegate(Batch b) { return b.To == c; })) idle.Add(c); if (idle.Count == 0) return; foreach (Computer c in idle) if (Any(c) || last.Any(delegate(Piece p) { return For(p, c); })) return; Batch best = null; double most = 3;
            foreach (Batch b in live.Values) { if (b.To.IsMain || !b.Posted) continue; if (b.Cancel) return; double s = b.Work1 / Speed(b.To); if (b.To.Begun.Contains(b.Id)) { if (team.Round - b.Moved > team.LostSeconds * 1000L && b.To.Why.Length > 0) s = 1e9; else continue; } else if (Wire.Ms - b.Moved < 2000) continue; if (s > most) { most = s; best = b; } } if (best != null) { best.Cancel = true; best.Forced = best.To.Begun.Contains(best.Id); best.Soft = !best.Forced; best.To.GoNow = true; if (Trace != null) Note("take back", best, best.To.Begun.Contains(best.Id) ? " begun" : " not begun as far as is known"); }
        }
        // The message with the images of one batch. No names of patients, only IDs and where the files are
        void Build(Batch b, Card k)
        {
            int n = b.R.Length; string[] dir = new string[n], name = new string[n]; bool[] copy = new bool[n]; List<int> ch = new List<int>(); for (int i = 0; i < n; i++) if (b.R[i].Changed) ch.Add(i);
            if (ch.Count > 0) { int next = -1; All(Math.Min(16, ch.Count), delegate(int x) { int q; while ((q = Interlocked.Increment(ref next)) < ch.Count) { int i = ch[q]; copy[i] = true; try { string p = state.PathOf(b.R[i], root); dir[i] = Win.Parent(p); name[i] = p.Substring(p.LastIndexOf('\\') + 1); } catch (Exception) { dir[i] = null; } } }); }
            Dictionary<string, int> dirs = new Dictionary<string, int>(StringComparer.Ordinal); List<string> dl = new List<string>(); List<int> dp = new List<int>(); Dictionary<Meta, int> metas = new Dictionary<Meta, int>(); List<Meta> ml = new List<Meta>(); int[] d = new int[n], m = new int[n]; string was = null; int wasAt = 0; List<Rec> only = new List<Rec>();
            for (int i = 0; i < n; i++)
            {
                Rec r = b.R[i]; if (!copy[i]) { dir[i] = r.Dir; name[i] = r.Name; } int to = -1; if (dir[i] != null) { if (dir[i] == was) to = wasAt; else { if (!dirs.TryGetValue(dir[i], out to)) { int w; string rel; if (Team.Split(k, dir[i], out w, out rel) && Wire.GoodDir(rel) && (b.To.Places >> w & 1) != 0) { to = dl.Count; dl.Add(rel); dp.Add(w); } else to = -1; dirs[dir[i]] = to; } was = dir[i]; wasAt = to; } }
                if (to < 0 || !Wire.GoodName(name[i])) { d[i] = -1; only.Add(r); continue; } d[i] = to; if (!metas.TryGetValue(r.M, out m[i])) { metas[r.M] = m[i] = ml.Count; ml.Add(r.M); }
            }
            if (only.Count > 0 && only.Count < n && MainSends) for (int q = 0; q < b.Cut.Length; q++) { int e = q + 1 < b.Cut.Length ? b.Cut[q + 1] : n; bool part = false; for (int i = b.Cut[q]; i < e; i++) if (d[i] < 0) part = true; if (part) for (int i = b.Cut[q]; i < e; i++) if (d[i] >= 0) { d[i] = -1; only.Add(b.R[i]); } }
            if (only.Count > 0) lock (gate)
            {
                // The other computers cannot reach these, or the corrected copy is gone. The main computer decides what happens to them
                for (int i = 0; i < n; i++) if (d[i] < 0) b.V[i] = 5; if (MainSends) Put(back, only, "", true, null); else foreach (Rec r in only) { string why; try { state.PathOf(r, root); why = "Only the main computer can read the file. Let it send too"; } catch (Exception e) { Hold(r, e.Message); continue; } state.Bad(r, why); Log.Enqueue("error|" + r.Path + ": " + why); Handled(r, false); }
            }
            if (only.Count == n) return; Pen p2 = Wire.Begin('B', team.Version); p2.Key(job); p2.Str(b.Id); p2.Byte(b.ToEnd ? 1 : 0); p2.Var((ulong)dl.Count); for (int i = 0; i < dl.Count; i++) { p2.Byte(dp[i]); p2.Str(dl[i]); }
            p2.Var((ulong)ml.Count); foreach (Meta x in ml) { p2.Str(AeOf(x)); p2.Str(x.Study); p2.Str(x.Sop); p2.Str(x.Ts); }
            p2.Var((ulong)n); for (int i = 0; i < n; i++) { Rec r = b.R[i]; if (d[i] < 0) { p2.Byte(0); continue; } ulong c = state.SumOf(r); if (c != 0) { if (b.Sums == null) b.Sums = new ulong[n]; b.Sums[i] = c; } bool again; lock (gate) again = Maybe(r); p2.Byte((copy[i] ? 2 : 1) | (c != 0 ? 4 : 0) | (again ? 8 : 0)); p2.Var((ulong)d[i]); p2.Var((ulong)m[i]); p2.Str(name[i]); p2.Key(r.Sop); p2.Var((ulong)r.Size); p2.Long((ulong)r.Time); if (c != 0) p2.Long(c); } if (state.Veil.Length > 0) p2.Str(state.Veil); p2.Close(); b.MsgN = p2.N; b.Msg = p2.B;
        }
        string AeOf(Meta m) { string a; return ae.TryGetValue(m.Place, out a) && a.Length > 0 ? a : defaultAe; }

        sealed class Answer { public int I; public char What; public Key Sop; public long Size, Time; public bool Copy; public ulong Sum; public string Why = ""; }
        // A block of answers. null = not for this batch or not to be trusted
        static List<Answer> Parse(Slip s, Key job, string id)
        {
            try
            {
                if (s.Strange || !s.Key().Equals(job) || s.Str(18) != id) return null; List<Answer> l = new List<Answer>(); while (s.More) { Answer a = new Answer(); a.What = (char)s.Byte(); if (a.What == 'E') { l.Add(a); continue; } a.I = s.Int(2000000); if ("SKPFXCDN".IndexOf(a.What) >= 0) { a.Sop = s.Key(); a.Size = s.Num(long.MaxValue); a.Time = s.Long(); a.Copy = s.Byte() == 1; a.Sum = (ulong)s.Long(); if (a.What != 'S' && a.What != 'K' && a.What != 'P') a.Why = Wire.Plain(s.Str(4000), 500); } else if (a.What != 'R') return null; l.Add(a); } return l;
            }
            catch (Exception) { return null; }
        }
        void Results(Batch b)
        {
            int er; List<Slip> l = Wire.More(Of(b, 'r'), 'R', ref b.Pos, out er); foreach (Slip s in l) { List<Answer> a = Parse(s, job, b.Id); if (a == null) continue; for (int from = 0; from < a.Count; from += 2000) lock (gate) for (int i = from; i < Math.Min(a.Count, from + 2000); i++) One(b, a[i]); }
        }
        void One(Batch b, Answer a)
        {
            if (a.What == 'E') { End(b, false); return; } if (a.I >= b.R.Length) return; Rec r = b.R[a.I]; if (r == null) return; if (a.What == 'R') { Verdict(b, a.I, 'R', ""); return; }
            // Another file, or another corrected copy, now than the one that was sent: it has to be sent again
            if (!r.Sop.Equals(a.Sop) || r.Size != a.Size || r.Time != a.Time || r.Changed != a.Copy || a.Sum != state.SumOf(r)) return; Verdict(b, a.I, a.What, a.Why);
        }

        // Batches from before this computer was started again. The helpers go on with them, and what they have sent is written down
        void Adopt()
        {
            List<Batch> l = new List<Batch>(); Dictionary<Key, Answer> sent = new Dictionary<Key, Answer>(); KeyMap where = new KeyMap(true); int other = 0; foreach (Computer c in team.Others)
            {
                HashSet<string> has = new HashSet<string>(); List<string> names = new List<string>(); int er = Win.List(c.Dir, delegate(FindData f) { names.Add(f.Name); }); if (er != 0) { if (Win.Look(team.Dir) != 0) throw new DmException(Win.Text(er) + ": " + c.Dir, er); continue; }
                foreach (string f in names)
                {
                    string id = Wire.BatchOf(f, 'b'); if (id == null || live.ContainsKey(id)) continue; Slip s = Wire.Fetch(Win.Join(c.Dir, f), 'B', 64 << 20, out er); if (s == null) { if (er > 0 && er != 2) throw new DmException(Win.Text(er), er); continue; } Sheet x; try { x = Sheet.Read(s, 8); } catch (Exception) { continue; } if (x.Id != id) continue; has.Add(id); if (!x.Job.Equals(job)) { other++; continue; }
                    Batch b = new Batch(); b.Id = id; b.To = c; int n = x.Keys.Length; b.R = new Rec[n]; b.Told = new bool[n]; b.V = new byte[n]; b.ToEnd = x.ToEnd; b.Posted = true; b.Moved = b.PostedAt = Wire.Ms; b.St = state; b.Sheet = x; for (int i = 0; i < n; i++) if (x.Kinds[i] != 0) where.Set(x.Keys[i], (long)l.Count << 32 | (uint)i); for (int i = 0; needs.Count > 0 && i < n; i++) if (x.Kinds[i] != 0 && needs.Contains(x.Keys[i])) b.Needs = true; l.Add(b);   // Needs: has an image that must be corrected first, so the batch is stopped
                }
                // Answers whose batch is gone still say what the PACS has
                foreach (string f in names) { string id = Wire.BatchOf(f, 'r'); if (id == null || has.Contains(id) || live.ContainsKey(id)) continue; long pos = 0, was; do { was = pos; foreach (Slip s in Wire.More(Win.Join(c.Dir, f), 'R', ref pos, out er)) { List<Answer> a = Parse(s, job, id); if (a != null) foreach (Answer y in a) if (y.What == 'S') sent[y.Sop] = y; } } while (pos != was); }
            }
            if (other > 0) Log.Enqueue("warn|The team folder has work from another job. It is left as it is"); if (l.Count == 0 && sent.Count == 0) return; lock (gate)
            {
                foreach (Rec r in recs)
                {
                    if (r == null || !r.Ok || r.Dup) continue; Answer y; if (sent.TryGetValue(r.Sop, out y) && y.Size == r.Size && y.Time == r.Time && y.Copy == r.Changed && y.Sum == state.SumOf(r)) { state.Sent(r, "team"); Handled(r, true); continue; }
                    long z; if (!where.Get(r.Sop, out z)) continue; Batch b = l[(int)(z >> 32)]; int k = (int)z; Sheet x = b.Sheet; if (x.Sizes[k] != r.Size || x.Times[k] != r.Time || r.Changed != (x.Kinds[k] == 2) || x.Aes[x.Metas[k]] != AeOf(r.M)) continue; b.R[k] = r; if (x.Sums[k] != 0) { if (b.Sums == null) b.Sums = new ulong[b.R.Length]; b.Sums[k] = x.Sums[k]; } if (x.Maybe[k]) maybe.Add(Tuple.Create(r, x.Sums[k])); b.Work1 += Load.Work(r); held.Add(r); dual.Add(r); free -= Load.Work(r); if (r.Error) r.Set(16, false);
                }
                foreach (Batch b in l) { live[b.Id] = b; b.Cover = (b.Sheet.Veil.Length > 0 ? "2" : "0") + b.Sheet.Veil; List<int> cut = new List<int>(); string was = null; for (int i = 0; i < b.R.Length; i++) { string st = b.Sheet.Kinds[i] == 0 ? was : b.Sheet.Studies[b.Sheet.Metas[i]]; if (i == 0 || st != was) { cut.Add(i); was = st; } } b.Cut = cut.ToArray(); b.Sheet = null; b.Cancel = b.R.All(delegate(Rec r) { return r == null; }) || needs.Count > 0 && b.Needs; }
            }
            if (l.Count > 0) Log.Enqueue("info|Continues with " + l.Count + " batches that the other computers had when this program was closed");
        }
    }

    // A folder in the list of a helper: where the main computer has it, and where it is found from here
    public sealed class PathRow { public string Main { get; internal set; } public string Mine { get; internal set; } public bool Ok { get; internal set; } public string Problem { get; internal set; } }

    // A computer that helps the main computer. Runs until Stop. Everything it should do comes through the shared folder
    public sealed class Helper : Job
    {
        // The answers about one batch. A block that could not be written is written again at the same place
        sealed class Out
        {
            readonly string path, version, id; readonly Key job; Pen now; Pen busy; long good = -1; bool last; public bool Ended; readonly object gate = new object();
            public Out(string path, string version, Key job, string id) { this.path = path; this.version = version; this.job = job; this.id = id; }
            Pen Next() { if (now == null) { now = Wire.Begin('R', version); now.Key(job); now.Str(id); } return now; }
            public void Add(int i, char what, Rec r, bool copy, ulong sum, string why) { lock (gate) { if (last) return; Pen p = Next(); p.Byte(what); p.Var((ulong)i); if (what == 'R') return; p.Key(r.Sop); p.Var((ulong)r.Size); p.Long((ulong)r.Time); p.Byte(copy ? 1 : 0); p.Long(sum); if (what != 'S' && what != 'K' && what != 'P') p.Str(Wire.Plain(why, 500)); } }
            public void End() { lock (gate) { if (last) return; Next().Byte('E'); last = true; } }
            public void Write()
            {
                while (true)
                {
                    bool fin; lock (gate) { if (busy == null) { if (now == null) return; busy = now; now = null; busy.Close(); } fin = last && now == null; }
                    using (FileStream f = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, 4096))
                    {
                        if (good < 0) { byte[] x = null; int n; long g = 0; while (Pen.Next(f, ref x, out n)) g = f.Position; good = g; }   // after a restart: goes on after what is whole
                        f.Position = good; f.Write(busy.B, 0, busy.N); f.SetLength(good + busy.N); f.Flush(true);
                    }
                    good += busy.N; busy = null; if (fin) { Ended = true; return; }
                }
            }
        }
        sealed class Hand { public string Id, Local; public Load L; public Out O; public byte[] Kinds; public ulong[] Sums; public bool Given, Again; }

        readonly string folder, dir, home, version; string id = "", own = "", run = Wire.NewId(16), basis = ""; readonly Computer me = new Computer(); readonly object gate = new object(); readonly List<Hand> hands = new List<Hand>(); readonly HashSet<string> done = new HashSet<string>(); Runner runner; Card card; Grant kept; long beat, goBeat = -1, contact, meAt; double silent; bool held, first = true, noMain = true, wrong; volatile bool files, pacs, tested, testing, yes; string filesWhy = "", pacsWhy = "", said = ""; long testAt; string testOf = ""; PathRow[] rows = new PathRow[0]; string[] roots = new string[0]; int places; readonly Dictionary<string, string> paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); FileStream idLock; long sent0, failed0;
        // folder: the shared folder. home: a folder on this computer for what the program must remember
        public Helper(string folder, string home, string version, string name) { this.folder = Wire.Root(folder); dir = Win.Join(this.folder, Wire.Sub); this.version = version; me.Name = Wire.Plain(name, 60); me.Version = version; Key k = Key.New(); k.Add(this.folder.ToUpperInvariant()); this.home = Win.Join(Win.Join(home, "team"), k.ToString().Substring(0, 16)); Title = "Helping"; }
        // This computer, for the window: Name, Status, Problem, Rate, MbRate, Done, Failed
        public Computer Me { get { return me; } }
        public string MainName { get { Card c = card; return c == null ? "" : c.Main; } }
        public PathRow[] Paths { get { return rows; } }
        // "" or what the user has to say yes to before this computer sends anything: the servers and the folders
        public string Question { get { Card c = card; return c == null || c.Target == null || yes ? "" : c.Asks; } }
        public string Servers { get { Card c = card; return c == null ? "" : c.Servers; } }
        public void Approve() { Card c = card; if (c == null) return; try { File.WriteAllText(Win.Join(home, "yes.txt"), c.Asks); } catch (Exception e) { Log.Enqueue("warn|" + e.Message); } yes = true; testAt = 0; }
        // The folder has another address on this computer. main: as in PathRow.Main
        public void SetPath(string main, string mine) { lock (paths) { paths[main] = Wire.Root(mine); try { File.WriteAllLines(Win.Join(home, "paths.txt"), paths.Select(delegate(KeyValuePair<string, string> p) { return p.Key + "|" + p.Value; }).ToArray()); } catch (Exception e) { Log.Enqueue("warn|" + e.Message); } } tested = false; testAt = 0; }

        void Open()
        {
            Directory.CreateDirectory(home); try { idLock = new FileStream(Win.Join(home, "id.txt"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); } catch (IOException) { throw new DmException("This computer already helps in that folder"); }
            byte[] b = new byte[16]; string s = idLock.Read(b, 0, 16) == 16 ? Encoding.ASCII.GetString(b) : ""; if (!Wire.IsHex(s, 16)) { s = Wire.NewId(16); idLock.SetLength(0); idLock.Write(Encoding.ASCII.GetBytes(s), 0, 16); idLock.Flush(true); } id = s; own = Win.Join(dir, "c-" + id);
            string f = Win.Join(home, "yes.txt"); if (File.Exists(f)) said = File.ReadAllText(f); f = Win.Join(home, "paths.txt"); if (File.Exists(f)) foreach (string l in File.ReadAllLines(f)) { int i = l.IndexOf('|'); if (i > 0) paths[l.Substring(0, i)] = l.Substring(i + 1); }
        }
        int Lost { get { Card c = card; return c == null ? 60 : c.Lost; } }
        // Without contact this computer may have been replaced, so it stops until it knows more
        bool Rest() { return Paused || held || !yes || Wire.Ms - Interlocked.Read(ref contact) > Lost * 1000L / 3; }
        protected override void Run()
        {
            Open(); contact = Wire.Ms; long at = contact; string trouble = ""; try
            {
                while (!Stop) { long now = Wire.Ms, d = Math.Min(2000, now - at); at = now; trouble = Round(d, trouble); for (int i = 0; i < 8 && !Stop; i++) Thread.Sleep(50); }
                // Leaves in order: what has been sent is told first
                lock (gate) foreach (Hand h in hands) h.L.Cancel = true; long till = Wire.Ms + 30000; while (Wire.Ms < till && (hands.Count > 0 || trouble.Length > 0 && done.Count > 0)) { trouble = Round(0, trouble); Thread.Sleep(100); } if (runner != null) { runner.Stop = true; while (runner.Alive && Wire.Ms < till) Thread.Sleep(20); }
                if (trouble.Length == 0 && Win.Exists(own)) try { for (int i = 0; i < 100 && Mine('r').Count > 0; i++) { Tell(true); Thread.Sleep(100); } if (Mine('r').Count == 0) Vacate(); else Tell(true); } catch (Exception) { }
            }
            finally { if (runner != null) runner.Stop = true; idLock.Dispose(); me.Status = "Ready"; me.Rate = me.MbRate = 0; }
        }
        // The main computer may read or write a file in the folder just then. A folder that stays looks like a computer that has not left, so if it cannot be taken away the main computer is told, and takes it away itself
        void Vacate() { for (int i = 0; i < 20 && Win.Exists(own); i++) { if (i > 0) Thread.Sleep(100); Team.Empty(own); } if (Win.Exists(own)) Tell(true); }
        string Round(long d, string was)
        {
            string bad = ""; try { Tick(d); Interlocked.Exchange(ref contact, Wire.Ms); } catch (Exception e) { bad = e is DmException || e is IOException || e is UnauthorizedAccessException ? e.Message : e.ToString(); if (was.Length == 0) Log.Enqueue("warn|The team folder cannot be used: " + bad + ". Continues when it is back"); } if (was.Length > 0 && bad.Length == 0) Log.Enqueue("info|The team folder can be used again"); Show(bad); return bad;
        }
        List<string> Mine(char kind) { List<string> l = new List<string>(); int er = Win.List(own, delegate(FindData f) { string s = Wire.BatchOf(f.Name, kind); if (s != null) l.Add(s); }); if (er != 0 && er != 2 && er != 3) throw new DmException(Win.Text(er), er); return l; }
        void Show(string bad)
        {
            Runner r = runner; me.Rate = r == null ? 0 : r.Rate; me.MbRate = r == null ? 0 : r.MbRate; me.Done = sent0 + (r == null ? 0 : r.Sent); me.Failed = failed0 + (r == null ? 0 : r.Failed); Target t = r == null ? null : r.Now; int c = 0; if (t != null) foreach (Node n in t.Nodes) c += n.Open; me.Connections = c; bool gone = silent > Lost * 1000.0;
            me.Status = bad.Length > 0 || gone ? "No contact" : (wrong ? "Another version" : (noMain ? "Ready" : (!yes && Question.Length > 0 ? "Waits for an answer" : (tested && !files ? "Cannot read the files" : (tested && !pacs ? "Cannot reach the PACS" : (Paused || held ? "Paused" : (t != null ? "Working" : "Ready")))))));
            me.Problem = bad.Length > 0 ? "The team folder cannot be used: " + bad : (gone ? "The main computer does not answer. Continues when it is back" : (wrong ? wrongWhy : (noMain ? "Waiting for the main computer" : Trouble())));
        }
        string wrongWhy = "";
        string Trouble() { if (!yes && Question.Length > 0) return "Somebody has to say yes to the PACS and the folders on this computer"; if (tested && !files) return filesWhy; if (tested && !pacs) return pacsWhy; Runner r = runner; return r == null ? "" : r.Wait; }

        void Tick(long d)
        {
            int er = Win.Look(folder); if (er != 0) throw new DmException(Win.Text(er) + ": " + folder, er); Slip s = Wire.Fetch(Win.Join(dir, "main.dat"), 'M', 4 << 20, out er);
            if (s == null)
            {
                if (er != 2 && er != 3) { if (er > 0) throw new DmException(Win.Text(er), er); if (card == null) return; } else { noMain = true; silent = 0; wrong = false; if (hands.Count == 0) { if (Win.Exists(own) && Mine('r').Count == 0 && Mine('b').Count == 0) Team.Empty(own); return; } }
            }
            else
            {
                noMain = false; if (s.Strange || s.Version != version) { if (!wrong) Log.Enqueue("warn|The main computer has another version of the program: " + s.Version); wrong = true; wrongWhy = "This computer has version " + version + " and the main computer has " + s.Version + ". Use the same DICOM-Migrator.ps1 on both"; Directory.CreateDirectory(own); Tell(false); return; } wrong = false;
                Card c = null; try { c = Card.Read(s); } catch (Exception) { } if (c != null && (card == null || c.Epoch != card.Epoch || c.No != card.No)) { if (card == null || c.Epoch != card.Epoch) { goBeat = -1; silent = 0; } bool same = card != null && card.Asks == c.Asks; card = c; if (!same) { tested = false; yes = c.Target != null && said == c.Asks; } testAt = 0; }
            }
            if (card == null) return; Directory.CreateDirectory(own); Ready(); int before; lock (gate) before = hands.Count; Go(d); Hand[] all; lock (gate) all = hands.ToArray(); foreach (Hand h in all) { h.O.Write(); if (!h.O.Ended) continue; lock (gate) hands.Remove(h); done.Add(h.Id); h.L.St.Dispose(); try { Directory.Delete(h.Local, true); } catch (Exception) { } } if (before != hands.Count || Wire.Ms - meAt > 900) Tell(false);
        }
        // Tests the folders and the PACS when they are new, and again now and then while something is wrong
        void Ready()
        {
            Card c = card; if (c.Target == null) return; string want = c.Job + "|" + c.Asks + "|" + c.Target.Connections + "|" + c.Target.Timeout + "|" + c.Target.Retries + "|" + c.Target.Share + "|" + c.Target.Window + "|" + string.Join(",", c.Target.Nodes.Select(delegate(Node n) { return n.Weight.ToString(CultureInfo.InvariantCulture); }));
            if (runner != null && basis != want) { lock (gate) foreach (Hand h in hands) h.L.Cancel = true; if (hands.Count == 0) { runner.Stop = true; if (!runner.Alive) { sent0 += runner.Sent; failed0 += runner.Failed; runner = null; run = Wire.NewId(16); kept = null; } } }
            if (runner == null) { basis = want; runner = new Runner(c.Target, Rest, Next, delegate() { lock (gate) return hands.Any(delegate(Hand h) { return !h.Given && !h.L.Cancel; }); }, delegate(Load l, int i, char what, string why) { Hand h = Of(l); h.O.Add(i, what == 'H' ? (l.R[i].Need ? 'N' : 'X') : (what == 'K' && (State.IsDoubt(l.St.WhyBad(l.R[i])) || h.Again && h.Sums[i] == 0) ? 'P' : what), l.R[i], h.Kinds[i] == 2, h.Sums[i], why); }, delegate(Load l) { Of(l).O.End(); }, delegate(string x) { Log.Enqueue(x); }); }
            if (!yes || testing || Wire.Ms - testAt < 30000 && testAt != 0 || tested && files && pacs && testOf == c.Epoch + c.No) return; testing = true; testAt = Wire.Ms; testOf = c.Epoch + c.No; Thread t = new Thread(delegate() { try { Test(c); } catch (Exception e) { files = false; filesWhy = e.Message; tested = true; } finally { testing = false; } }); t.IsBackground = true; t.Start();
        }
        Hand Of(Load l) { lock (gate) return hands.First(delegate(Hand h) { return h.L == l; }); }
        Load Next(bool rest) { lock (gate) foreach (Hand h in hands) if (!h.Given && (h.L.Cancel || !rest && files && pacs)) { h.Given = true; return h.L; } return null; }
        void Test(Card c)
        {
            int n = c.Places.Count, ok = 0; string[] to = new string[n]; PathRow[] row = new PathRow[n]; string why = ""; for (int i = 0; i < n; i++)
            {
                Place p = c.Places[i]; string mine; lock (paths) if (!paths.TryGetValue(p.Here, out mine)) mine = ""; row[i] = new PathRow(); row[i].Main = p.Here; row[i].Problem = ""; row[i].Mine = mine.Length > 0 ? mine : p.There; to[i] = "";
                foreach (string x in new string[] { mine, p.There, p.Here }) { if (x.Length == 0 || to[i].Length > 0) continue; bool good = p.Probes.Count > 0 || Win.Look(x) == 0; foreach (Probe r in p.Probes) { long size; Key sum; if (!Wire.Sum(Win.Join(r.Dir.Length > 0 ? Win.Join(x, r.Dir) : x, r.Name), out size, out sum) || size != r.Size || !sum.Equals(r.Sum)) good = false; } if (good) to[i] = row[i].Mine = x; }
                if (to[i].Length > 0) { ok |= 1 << i; row[i].Ok = true; continue; } int er = Win.Look(row[i].Mine); row[i].Problem = er != 0 ? Win.Text(er) : "The files there are not the same as on the main computer"; if (p.Probes.Count > 0) why = row[i].Mine + ": " + row[i].Problem;
            }
            roots = to; rows = row; places = ok; filesWhy = why; files = why.Length == 0 && ok != 0; string bad = "There is no server"; bool any = false; foreach (Node x in c.Target.Nodes) { Check e = Pacs.Test(x.Host, x.Port, c.Target.Tls, c.Target.Thumb, c.Target.Calling, c.Ae, null, Math.Min(10, c.Target.Timeout)).FirstOrDefault(delegate(Check k) { return k.Level == "bad"; }); if (e == null) { any = true; break; } bad = x.Address + ": " + e.Detail; }
            pacsWhy = any ? "" : bad; pacs = any; if (!tested || !files || !any) Log.Enqueue(files && any ? "info|The files and the PACS can be reached" : "warn|" + (files ? pacsWhy : filesWhy)); tested = true;
        }
        void Go(long d)
        {
            int er; Slip s = Wire.Fetch(Win.Join(own, "go.dat"), 'G', 1 << 20, out er); bool rule = false; HashSet<string> open = null, shut = new HashSet<string>(), ask = new HashSet<string>(); if (s != null && !s.Strange && s.Version == version) try
            {
                if (s.Str(8) == card.Epoch) { long b = s.Num(long.MaxValue); if (b != goBeat) { goBeat = b; silent = 0; } else silent += d; int bits = s.Byte(); rule = (bits & 1) != 0; HashSet<string> o = new HashSet<string>(); int n = s.Int(64); while (n-- > 0) { string x = s.Str(18); if (!Wire.IsBatch(x)) throw new InvalidDataException(); int w = s.Byte(); if (w == 0) o.Add(x); else { shut.Add(x); if (w == 2) ask.Add(x); } } Grant g = s.Byte() == 1 ? Grant.Read(s) : null; if (g != null && g.Per.Length != card.Target.Nodes.Count) g = null; held = rule && (bits & 2) != 0; if (rule) { kept = g; } open = o; } else silent += d;
            } catch (Exception) { open = null; rule = false; } else silent += d;
            if (rule && open != null) foreach (string x in shut) { bool has; lock (gate) has = hands.Any(delegate(Hand h) { return h.Id == x; }); if (!has && !done.Contains(x)) { Out o = new Out(Win.Join(own, "r-" + x + ".dat"), version, card.Job, x); o.End(); o.Write(); done.Add(x); } }
            if (runner == null) return; runner.Give(kept); if (!yes || !tested || !files) return; HashSet<string> want = new HashSet<string>(open ?? new HashSet<string>());
            // After a restart this computer goes on with what it had
            if (first && Win.Exists(own)) { foreach (string x in Mine('b')) want.Add(x); first = false; if (kept == null && !rule) { kept = new Grant(card.Target.Nodes.Count); kept.Rate = 0; } }
            foreach (string x in want) { bool has; lock (gate) has = hands.Count >= 6 || hands.Any(delegate(Hand h) { return h.Id == x; }); if (!has && !done.Contains(x)) Fetch(x); } if (rule && open != null) lock (gate) foreach (Hand h in hands) if (!open.Contains(h.Id) && !(h.Given && ask.Contains(h.Id))) h.L.Cancel = true;   // begun: the study is finished here, so that one computer sends all of it
        }
        void Fetch(string batch)
        {
            int er; Slip s = Wire.Fetch(Win.Join(own, "b-" + batch + ".dat"), 'B', 64 << 20, out er); if (s == null) return; Sheet x; string[] to = roots; try { x = Sheet.Read(s, to.Length); if (x.Id != batch) throw new InvalidDataException("It is for another batch"); foreach (int p in x.Place) if (to[p].Length == 0) throw new InvalidDataException("The folder cannot be reached from here"); } catch (Exception e) { Log.Enqueue("warn|A list of work was refused: " + e.Message); done.Add(batch); Out o = new Out(Win.Join(own, "r-" + batch + ".dat"), version, card.Job, batch); o.End(); o.Write(); return; }
            if (!x.Job.Equals(card.Job)) return; Hand h = new Hand(); h.Id = batch; h.Kinds = x.Kinds; h.Sums = x.Sums; h.Local = Win.Join(Win.Join(home, "work"), batch); Load l = new Load(); l.Id = batch; l.ToEnd = x.ToEnd; l.Root = to[0].Length > 0 ? to[0] : to.First(delegate(string p) { return p.Length > 0; }); l.Ae = new Dictionary<string, string>(StringComparer.Ordinal); int n = x.Kinds.Length; l.R = new Rec[n]; l.Told = new bool[n];
            // The clinic name is not in the message. The AE title takes its place, so the sender finds it in the usual way
            Meta[] m = new Meta[x.Aes.Length]; for (int i = 0; i < m.Length; i++) { string[] v = new string[Meta.T.Length]; for (int k = 0; k < v.Length; k++) v[k] = Meta.T[k] == 0x00020010 ? x.Formats[i] : (Meta.T[k] == 0x00080016 ? x.Classes[i] : (Meta.T[k] == 0x00080080 ? x.Aes[i] : (Meta.T[k] == 0x0020000D ? x.Studies[i] : ""))); m[i] = new Meta(); m[i].V = v; l.Ae[x.Aes[i]] = x.Aes[i]; }
            string[] full = new string[x.Dirs.Length]; for (int i = 0; i < full.Length; i++) full[i] = x.Dirs[i].Length > 0 ? Win.Join(to[x.Place[i]], x.Dirs[i]) : to[x.Place[i]]; List<Rec> recs = new List<Rec>(n); for (int i = 0; i < n; i++) { if (x.Kinds[i] == 0) continue; Rec r = new Rec(); r.Dir = full[x.DirOf[i]]; r.Name = x.Names[i]; r.Size = x.Sizes[i]; r.Time = x.Times[i]; r.Sop = x.Keys[i]; r.M = m[x.Metas[i]]; l.R[i] = r; recs.Add(r); if ((x.Kinds[i] & 3) == 2) { if (l.Copies == null) l.Copies = new HashSet<Rec>(); l.Copies.Add(r); } }
            bool again = h.Again = Directory.Exists(h.Local); l.St = new State(h.Local, "x"); l.St.Veil = x.Veil; if (again) { Catalog c = new Catalog(); c.Files = recs; l.St.Apply(c); }   // what this computer had sent before it was closed
            for (int i = 0; i < n; i++) if (x.Sums[i] != 0 && l.St.SumOf(l.R[i]) != x.Sums[i]) l.St.Overwritten(l.R[i], l.R[i].Size, l.R[i].Time, x.Sums[i]);   // so the Sender here compares the file with the checksum
            h.L = l; h.O = new Out(Win.Join(own, "r-" + batch + ".dat"), version, x.Job, batch); l.Ready = new ManualResetEventSlim(false); lock (gate) hands.Add(h); ThreadPool.QueueUserWorkItem(delegate(object q) { try { Look(h); } catch (Exception e) { Log.Enqueue("error|" + e); } finally { l.Ready.Set(); } });
        }
        // A file that is not the same as when the main computer saw it is not sent from here. One question per folder
        void Look(Hand h)
        {
            Load l = h.L; Dictionary<string, List<int>> by = new Dictionary<string, List<int>>(StringComparer.Ordinal); for (int i = 0; i < l.R.Length; i++) { Rec r = l.R[i]; if (r == null || h.Kinds[i] != 1 || r.Sent) continue; List<int> x; string p = r.Dir; if (!by.TryGetValue(p, out x)) by[p] = x = new List<int>(); x.Add(i); }
            foreach (KeyValuePair<string, List<int>> k in by)
            {
                if (l.Cancel) return; Dictionary<string, int> name = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); foreach (int i in k.Value) name[l.R[i].Name] = i; int most = 5000 + 20 * k.Value.Count, seen = 0;   // a very large folder is not worth it
                Win.Each(k.Key, false, delegate(byte[] b, int at, int chars, uint attr, uint tag, long size, long time, long id) { if (l.Cancel || ++seen > most) return false; int i; if ((attr & 16) == 0 && name.TryGetValue(Win.Str(b, at, chars), out i)) { Rec r = l.R[i]; if (r.Size != size || !Wire.SameTime(r.Time, time)) { l.Told[i] = true; h.O.Add(i, 'C', r, false, h.Sums[i], "The file has been changed since the scan. Scan the folder again"); } } return true; });
            }
        }
        // How this computer is doing. The number that grows shows that it is alive
        void Tell(bool leaving)
        {
            Runner r = runner; Pen p = Wire.Begin('C', version); p.Str(me.Name); p.Str(run); p.Var((ulong)++beat); p.Byte((files ? 1 : 0) | (pacs ? 2 : 0) | (yes ? 4 : 0) | (leaving ? 8 : 0) | (Paused ? 16 : 0) | (tested || !yes && Question.Length > 0 ? 32 : 0) | (Rest() && (r == null || r.Calm) ? 64 : 0)); p.Str(Wire.Plain(Trouble(), 300)); Wire.Real(p, r == null ? 0 : r.Rate); Wire.Real(p, r == null ? 0 : r.MbRate); Wire.Real(p, r == null ? 0 : r.Speed); p.Byte(places); Target t = r == null ? null : r.Now; int c = 0; if (t != null) foreach (Node n in t.Nodes) c += n.Open; p.Var((ulong)c);
            Grant g = r == null ? null : r.Force; p.Byte(g == null ? 0 : 1); if (g != null) g.Write(p); int k = r == null ? 0 : r.Count; p.Var((ulong)k); for (int i = 0; i < k; i++) { Node n = t == null ? null : t.Nodes[i]; p.Var((ulong)r.SentOf(i)); p.Var((ulong)r.BytesOf(i)); Wire.Real(p, n == null ? 0 : n.Rate); Wire.Real(p, n == null ? 0 : n.MbRate); p.Var((ulong)(n == null ? 0 : n.Open)); p.Str(n == null ? "" : Wire.Plain((n.Down ? "!" : "") + n.Message, 200)); }
            lock (gate) { p.Var((ulong)hands.Count); foreach (Hand h in hands) { p.Str(h.Id); p.Byte(h.L.Started ? 1 : 0); } } p.Var((ulong)(goBeat + 1)); Wire.Post(Win.Join(own, "me.dat"), p); meAt = Wire.Ms;
        }
    }
}
