// A whole PACS in memory, for the tests of PACS to PACS: it can be the old one, the new one or both. Search, C-GET, C-MOVE and C-STORE, with every fault that has a name below. Listens only on 127.0.0.1
namespace Dm
{
    public sealed class MemPacs
    {
        public sealed class Img { public string Sop, Cls, Ts, Study, Series, Date = "", Time = "", Mod = "", Pid = "", Name = "", Acc = "", Inst = "", Station = "", Desc = "", Number = "", Rows = "", Cols = "", Frames = ""; public byte[] File; public int Start; public long Size; public string Hash = ""; }
        readonly TcpListener l; readonly List<Socket> live = new List<Socket>(); public readonly Dictionary<string, Dictionary<string, Img>> Studies = new Dictionary<string, Dictionary<string, Img>>(StringComparer.Ordinal); readonly Dictionary<string, Img> bySop = new Dictionary<string, Img>(StringComparer.Ordinal);
        public string Me, Knows = ""; public readonly Dictionary<string, string> Peers = new Dictionary<string, string>(); public volatile bool On = true; public string LastError = ""; public int DelayMs, MaxConn = 999, Open, MaxOpen, Window = 0, Senders, MaxSenders; public ConcurrentQueue<string> Talks = new ConcurrentQueue<string>(); static readonly System.Diagnostics.Stopwatch at = System.Diagnostics.Stopwatch.StartNew();   // Senders: connections that images have come on. Talks: when each of them began and ended, and which image was the first
        // All connections from the moment they are accepted until the other side says that it is done, and what each of them was for when they were the most
        public int MaxAll; readonly List<Talk> now = new List<Talk>(); Talk[] peak = new Talk[0]; void Live(Talk x, bool on) { lock (now) { if (!on) { now.Remove(x); return; } now.Add(x); if (now.Count > MaxAll) { MaxAll = now.Count; peak = now.ToArray(); } } } public string Peak { get { lock (now) return string.Join(", ", peak.Select(delegate(Talk x) { return x.Kind; }).OrderBy(delegate(string s) { return s; })); } } public void ResetMost() { lock (now) { MaxAll = now.Count; peak = now.ToArray(); } lock (Talks) MaxSenders = Senders; }
        void Count(string who, int d) { lock (Talks) { Senders += d; if (Senders > MaxSenders) MaxSenders = Senders; Talks.Enqueue(at.ElapsedMilliseconds + "|" + (d > 0 ? "open" : "close") + "|" + who + "|" + Senders); } }
        public long Assocs, Finds, Moves, Gets, Sent, Got, GotBytes, Twice;
        // The old PACS: gives at most Limit answers (Says: and tells so), ignores dates, does not tell counts, clinics or images, says that there is one image more than there is, adds an image of another study, cuts the connection after n images, does not have an image
        public int Limit, StopAfter; public bool Says, NoDates, NoCounts, NoClinic, NoLists, OneMore, NoMove, NoGet, Hang; public string Stranger = ""; public readonly HashSet<string> HideSop = new HashSet<string>();   // HideSop: images that are not in the list of images. Quiet: the numbers do not tell about them either. NoPid: the list has no patient IDs. TwinIn: an image with an ID that the study has already
         public Img TwinIn; IEnumerable<Img> Of(Dictionary<string, Img> d) { return TwinIn == null || !d.Values.Any(delegate(Img i) { return i.Study == TwinIn.Study; }) ? d.Values : d.Values.Concat(new Img[] { TwinIn }); } public bool Quiet, NoPid; public int LimitImages, WarnEvery; public volatile bool HangMove; int Hid(IEnumerable<Img> l) { return Quiet ? l.Count(delegate(Img i) { return HideSop.Contains(i.Sop); }) : 0; } public readonly HashSet<string> Missing = new HashSet<string>(); public readonly ConcurrentDictionary<string, int> SentOf = new ConcurrentDictionary<string, int>();
        // The new PACS: Dup = what happens with an ID that it has (replace, 0111). LieEvery: says yes and forgets. CutEvery: cuts instead of answering, saved every other time. Full: the next n are answered A700. Fail: status for one image. NoTs: a form that it does not take. Light: only the sum of an image is kept
        public readonly ConcurrentDictionary<string, string> AeOf = new ConcurrentDictionary<string, string>(); public string Dup = "replace", NoTs = ""; public int CutFinds; int finds;   // CutFinds: every so many answers to a question is cut off in the middle
        public int LieEvery, CutEvery, Full, SlowMs, NoteMs; public bool Light; public readonly Dictionary<string, int> Fail = new Dictionary<string, int>(); public int KBps;
        public MemPacs(int port, string me)
        {
            Me = me; l = new TcpListener(IPAddress.Loopback, port); l.Start(200); Thread t = new Thread(delegate() { while (true) { Socket s; try { s = l.AcceptSocket(); } catch (Exception) { return; } if (!On) { s.Close(); continue; } lock (live) live.Add(s); Thread w = new Thread(delegate() { int n = Interlocked.Increment(ref Open); if (n > MaxOpen) MaxOpen = n; try { new Talk(this, s).Run(); } catch (Exception e) { LastError = e.Message; } finally { Interlocked.Decrement(ref Open); lock (live) live.Remove(s); s.Close(); } }, 256 * 1024); w.IsBackground = true; w.Start(); } }); t.IsBackground = true; t.Start();
        }
        public void Down() { On = false; lock (live) foreach (Socket s in live) try { s.Close(); } catch (Exception) { } } public void Up() { On = true; } public void Close() { Hang = false; Down(); l.Stop(); }
        public int Images { get { lock (Studies) return Studies.Values.Sum(delegate(Dictionary<string, Img> d) { return d.Count; }); } }
        public string[] Sops { get { lock (Studies) return Studies.Values.SelectMany(delegate(Dictionary<string, Img> d) { return d.Keys; }).ToArray(); } }
        public static Img Read(byte[] f, string cls, string sop, string ts)
        {
            Head h = new Head(); h.LoadPart(f, f.Length); Img i = new Img(); i.File = f; i.Start = h.DataStart; i.Size = f.Length - h.DataStart; i.Sop = string.IsNullOrEmpty(sop) ? h.Str(0x00080018) : sop; i.Cls = string.IsNullOrEmpty(cls) ? h.Str(0x00080016) : cls; i.Ts = string.IsNullOrEmpty(ts) ? h.Ts : ts; i.Study = h.Str(0x0020000D); i.Series = h.Str(0x0020000E); i.Date = h.Str(0x00080020); i.Time = h.Str(0x00080030); i.Mod = h.Str(0x00080060); i.Pid = h.Str(0x00100020); i.Name = h.Str(0x00100010); i.Acc = h.Str(0x00080050); i.Inst = h.Str(0x00080080); i.Station = h.Str(0x00081010); i.Desc = h.Str(0x00081030); i.Number = h.Str(0x00200013); i.Frames = h.Str(0x00280008); i.Rows = Us(h, 0x00280010); i.Cols = Us(h, 0x00280011); return i;
        }
        static string Us(Head h, uint t) { int i = h.Find(t); if (i < 0 || h.E[i].Len < 2) return ""; int p = h.E[i].Val; return (h.Big ? h.B[p] << 8 | h.B[p + 1] : h.B[p] | h.B[p + 1] << 8).ToString(); }
        // both: the same ID may be in two studies, as in a PACS that never looks
        public void Add(Img i, bool both) { lock (Studies) { Img o; if (!both && bySop.TryGetValue(i.Sop, out o)) { Dictionary<string, Img> od; if (Studies.TryGetValue(o.Study, out od)) { od.Remove(i.Sop); if (od.Count == 0) Studies.Remove(o.Study); } } bySop[i.Sop] = i; Dictionary<string, Img> d; if (!Studies.TryGetValue(i.Study, out d)) Studies[i.Study] = d = new Dictionary<string, Img>(StringComparer.Ordinal); d[i.Sop] = i; } }
        // An invented archive: every study has so many images. kinds: explicit, implicit, jpeg, big
        public void Fill(int first, int studies, int images, int pixels, string forms)
        {
            string[] kinds = forms.Split(' '); int next = first - 1; Thread[] t = new Thread[8]; for (int z = 0; z < t.Length; z++) { t[z] = new Thread(delegate() { int s; while ((s = Interlocked.Increment(ref next)) < first + studies) for (int k = 0; k < images; k++) Add(Read(Gen.One(kinds[(s + k) % kinds.Length], "1.2.826.0.1.5." + s + "." + (k + 1), "1.2.826.0.1.4." + s, "1.2.826.0.1.3." + s + "." + k / 40, (100000 + s / 3).ToString(), "Pet " + s / 3, Gen.Clinics[s % Gen.Clinics.Length], new DateTime(2015, 1, 1).AddDays(s * 7 % 3600).ToString("yyyyMMdd"), pixels, "ISO_IR 100"), null, null, null), false); }); t[z].Start(); } foreach (Thread x in t) x.Join();
        }
        public void Remove(string sop) { lock (Studies) { Img o; if (bySop.TryGetValue(sop, out o)) { bySop.Remove(sop); Studies[o.Study].Remove(sop); if (Studies[o.Study].Count == 0) Studies.Remove(o.Study); } } }
        public void Clear() { lock (Studies) { Studies.Clear(); bySop.Clear(); } SentOf.Clear(); Sent = Got = GotBytes = Twice = Assocs = Finds = Moves = Gets = 0; MaxOpen = 0; }
        static string Sum(byte[] b, int at, int n) { Key k = Key.New(); if (n % 2 == 1) { byte[] c = new byte[n + 1]; Buffer.BlockCopy(b, at, c, 0, n); b = c; at = 0; n++; } k.Add(b, at, n); return k + " " + n; }
        // "" when this PACS has exactly the images of the other one, byte for byte
        public string Compare(MemPacs o, bool some) { int gone = 0, wrong = 0; Dictionary<string, Img> m = new Dictionary<string, Img>(); lock (Studies) foreach (Dictionary<string, Img> d in Studies.Values) foreach (Img i in d.Values) m[i.Study + "|" + i.Sop] = i; lock (o.Studies) foreach (Dictionary<string, Img> d in o.Studies.Values) foreach (Img i in d.Values) { Img x; if (!m.TryGetValue(i.Study + "|" + i.Sop, out x)) { gone++; continue; } m.Remove(i.Study + "|" + i.Sop); if (x.Hash.Length == 0) x.Hash = Sum(x.File, x.Start, x.File.Length - x.Start); if (x.Hash != Sum(i.File, i.Start, i.File.Length - i.Start) || x.Ts != i.Ts) wrong++; } return (gone > 0 && !some ? gone + " missing " : "") + (wrong > 0 ? wrong + " wrong " : "") + (m.Count > 0 ? m.Count + " extra" : ""); }
        // "" when nothing is called moved that is not here
        public string Lies(Relay r, MemPacs old) { int n = 0; string one = ""; for (int i = 0; i < r.Count; i++) { if (r.State(i) != RelayState.Done && r.State(i) != RelayState.There) continue; Dictionary<string, Img> a, b; lock (old.Studies) if (!old.Studies.TryGetValue(r.Uid(i), out a)) continue; lock (Studies) if (!Studies.TryGetValue(r.Uid(i), out b)) b = new Dictionary<string, Img>(); foreach (string s in a.Keys) if (!b.ContainsKey(s)) { n++; one = s; } } return n == 0 ? "" : n + " images are called moved but are not there: " + one; }
        // Studies that only exist in searches, spread over the days. No memory for each of them
        public int Fake; public DateTime FakeFrom = new DateTime(2010, 1, 1); public int FakeDays = 5000; int First(DateTime d) { double x = (d - FakeFrom).TotalDays; if (x <= 0) return 0; if (x >= FakeDays) return Fake; return (int)Math.Ceiling(x * Fake / FakeDays); }

        sealed class Talk
        {
            public string Kind = "nothing yet"; bool live; string sends; void Over() { if (live) { live = false; P.Live(this, false); } if (sends == null) return; P.Count(sends, -1); sends = null; } readonly MemPacs P; readonly Socket s; readonly string[] cls = new string[256], ts = new string[256]; int max = 16384; string from = "", to = ""; readonly byte[] ib = new byte[128 * 1024]; int ip, il; bool wide; BlockingCollection<Late> late; sealed class Late { public DateTime At; public byte[] B; }
            public Talk(MemPacs p, Socket s) { P = p; this.s = s; s.NoDelay = true; s.ReceiveBufferSize = 1 << 20; }
            void Get(byte[] b, int at, int n) { while (n > 0) { if (ip == il) { while (P.Hang && P.On) Thread.Sleep(10); ip = 0; il = s.Receive(ib); if (il <= 0) { il = 0; throw new IOException("closed"); } if (P.KBps > 0) Thread.Sleep(Math.Max(1, il / P.KBps)); } int k = Math.Min(n, il - ip); Buffer.BlockCopy(ib, ip, b, at, k); ip += k; at += k; n -= k; } }
            static void Be(Stream m, int v, int n) { for (int i = n - 1; i >= 0; i--) m.WriteByte((byte)(v >> 8 * i)); }
            void Raw(byte[] b, int n) { lock (s) for (int p = 0; p < n; ) p += s.Send(b, p, n - p, SocketFlags.None); }
            void Put(byte type, byte[] v) { MemoryStream m = new MemoryStream(); m.WriteByte(type); m.WriteByte(0); Be(m, v.Length, 4); m.Write(v, 0, v.Length); Raw(m.GetBuffer(), (int)m.Length); }
            static string S(byte[] b, int at, int n) { return Encoding.GetEncoding(28591).GetString(b, at, n).Trim('\0', ' '); }
            static void El(MemoryStream m, uint t, byte[] v) { m.WriteByte((byte)(t >> 16)); m.WriteByte((byte)(t >> 24)); m.WriteByte((byte)t); m.WriteByte((byte)(t >> 8)); m.Write(BitConverter.GetBytes(v.Length), 0, 4); m.Write(v, 0, v.Length); }
            static byte[] T(string x) { return Encoding.GetEncoding(28591).GetBytes(x.Length % 2 == 1 ? x + "\0" : x); } static byte[] U(int v) { return new byte[] { (byte)v, (byte)(v >> 8) }; }
            static Dictionary<uint, byte[]> Parse(byte[] b, int len) { Dictionary<uint, byte[]> r = new Dictionary<uint, byte[]>(); for (int p = 0; p + 8 <= len; ) { uint t = (uint)(b[p] | b[p + 1] << 8) << 16 | (uint)(b[p + 2] | b[p + 3] << 8); int n = BitConverter.ToInt32(b, p + 4); byte[] v = new byte[n]; Buffer.BlockCopy(b, p + 8, v, 0, n); r[t] = v; p += 8 + n; } return r; }
            static string V(Dictionary<uint, byte[]> d, uint t) { byte[] v; return d.TryGetValue(t, out v) ? S(v, 0, v.Length) : ""; } static int N(Dictionary<uint, byte[]> d, uint t) { byte[] v; return d.TryGetValue(t, out v) ? v[0] | v[1] << 8 : 0; }
            void Pack(MemoryStream o, byte id, MemoryStream c, byte[] data, int at) { MemoryStream f = new MemoryStream(); El(f, 0, BitConverter.GetBytes((int)c.Length)); c.WriteTo(f); byte[] a = f.ToArray(); for (int part = 0; part < 2; part++) { byte[] b = part == 0 ? a : data; if (b == null) break; int p = part == 0 ? 0 : at; do { int k = Math.Min(b.Length - p, max - 6); o.WriteByte(4); o.WriteByte(0); Be(o, k + 6, 4); Be(o, k + 2, 4); o.WriteByte(id); o.WriteByte((byte)((part == 0 ? 1 : 0) | (p + k == b.Length ? 2 : 0))); o.Write(b, p, k); p += k; } while (p < b.Length); } }
            void Reply(MemoryStream o, byte id, Dictionary<uint, byte[]> q, int status, byte[] data, int left, int good, int bad) { MemoryStream c = new MemoryStream(); El(c, 2, q[2]); El(c, 0x100, U(N(q, 0x100) | 0x8000)); El(c, 0x120, q[0x110]); El(c, 0x800, U(data != null ? 1 : 0x101)); El(c, 0x900, U(status)); if (q.ContainsKey(0x1000)) El(c, 0x1000, q[0x1000]); if (good >= 0) { El(c, 0x1020, U(left)); El(c, 0x1021, U(good)); El(c, 0x1022, U(bad)); El(c, 0x1023, U(0)); } Pack(o, id, c, data, 0); }
            void Say(byte id, Dictionary<uint, byte[]> q, int status, int left, int good, int bad) { MemoryStream o = new MemoryStream(); Reply(o, id, q, status, null, left, good, bad); Raw(o.GetBuffer(), (int)o.Length); }
            // One whole message. The data has 512 free bytes in front
            byte[] big = new byte[1 << 16]; int bn; Key sum; long size;
            bool Msg(out byte id, out Dictionary<uint, byte[]> c)
            {
                id = 0; c = null; bn = 512; size = 0; sum = Key.New(); MemoryStream a = new MemoryStream(); byte[] h = new byte[6]; while (true)
                {
                    Get(h, 0, 6); int n = h[2] << 24 | h[3] << 16 | h[4] << 8 | h[5]; if (h[0] == 5) { byte[] x = new byte[n]; Get(x, 0, n); Over(); Put(6, new byte[4]); return false; } if (h[0] != 4) return false;
                    while (n > 0) { Get(h, 0, 6); int k = (h[0] << 24 | h[1] << 16 | h[2] << 8 | h[3]) - 2; id = h[4]; byte f = h[5]; n -= 6 + k; if ((f & 1) == 1) { byte[] x = new byte[k]; Get(x, 0, k); a.Write(x, 0, k); if ((f & 2) != 0) { c = Parse(a.GetBuffer(), (int)a.Length); if (N(c, 0x800) == 0x101) return true; } continue; } bool keep = !P.Light || bn < 60000 || N(c, 0x100) != 1; if (!keep) { size += k; while (k > 0) { byte[] x = ib; if (ip == il) { Get(h, 0, 1); k--; continue; } int m = Math.Min(k, il - ip); ip += m; k -= m; } } else { if (big.Length < bn + k + 16) Array.Resize(ref big, Math.Max(big.Length * 2, bn + k + 16)); Get(big, bn, k); bn += k; size += k; } if ((f & 2) != 0) return true; }
                }
            }
            bool Hello()
            {
                byte[] h = new byte[6]; Get(h, 0, 6); if (h[0] != 1) return false; byte[] b = new byte[h[2] << 24 | h[3] << 16 | h[4] << 8 | h[5]]; Get(b, 0, b.Length); Interlocked.Increment(ref P.Assocs); from = S(b, 20, 16); to = S(b, 4, 16); if (("," + P.Me + ",").IndexOf("," + to + ",") < 0) { Put(3, new byte[] { 0, 1, 1, 7 }); return false; } if (P.Knows.Length > 0 && ("," + P.Knows + ",").IndexOf("," + from + ",") < 0) { Put(3, new byte[] { 0, 1, 1, 3 }); return false; } if (P.Open > P.MaxConn) { Put(3, new byte[] { 0, 2, 3, 2 }); return false; }
                MemoryStream o = new MemoryStream(); o.Write(b, 0, 68); HashSet<string> roles = new HashSet<string>(); MemoryStream u = new MemoryStream(); bool asked = false; for (int p = 68; p < b.Length; ) { int k = b[p + 2] << 8 | b[p + 3]; if (b[p] == 0x10) o.Write(b, p, 4 + k); if (b[p] == 0x50) for (int q = p + 4; q < p + 4 + k; ) { int n = b[q + 2] << 8 | b[q + 3]; if (b[q] == 0x51) { max = b[q + 4] << 24 | b[q + 5] << 16 | b[q + 6] << 8 | b[q + 7]; if (max == 0 || max > 131072) max = 131072; } if (b[q] == 0x53) asked = true; if (b[q] == 0x54) { int m = b[q + 4] << 8 | b[q + 5]; if (b[q + 7 + m] == 1) roles.Add(S(b, q + 6, m)); u.Write(b, q, 4 + n); } q += 4 + n; } p += 4 + k; }
                for (int p = 68; p < b.Length; ) { int k = b[p + 2] << 8 | b[p + 3]; if (b[p] == 0x20) { byte id = b[p + 4]; int q = p + 8, n = b[q + 2] << 8 | b[q + 3]; cls[id] = S(b, q + 4, n); q += 4 + n; n = b[q + 2] << 8 | b[q + 3]; ts[id] = S(b, q + 4, n); string c = cls[id]; bool image = c.StartsWith("1.2.840.10008.5.1.4.1.1."), ok = c == "1.2.840.10008.1.1" || c == "1.2.840.10008.5.1.4.1.2.2.1" || c == "1.2.840.10008.5.1.4.1.2.2.2" && !P.NoMove || c == "1.2.840.10008.5.1.4.1.2.2.3" && !P.NoGet || roles.Contains(c) || image && P.NoTs.IndexOf(ts[id] + ";", StringComparison.Ordinal) < 0; if (!ok) cls[id] = ""; o.WriteByte(0x21); o.WriteByte(0); Be(o, 8 + n, 2); o.Write(new byte[] { id, 0, (byte)(ok ? 0 : 4), 0 }, 0, 4); o.Write(b, q, 4 + n); } p += 4 + k; }
                if (asked && P.Window > 0) { wide = true; u.WriteByte(0x53); u.WriteByte(0); Be(u, 4, 2); Be(u, P.Window, 2); Be(u, 1, 2); } byte[] r = u.ToArray(); o.WriteByte(0x50); o.WriteByte(0); Be(o, 8 + r.Length, 2); o.WriteByte(0x51); o.WriteByte(0); Be(o, 4, 2); Be(o, 131072, 4); o.Write(r, 0, r.Length); live = true; P.Live(this, true); Put(2, o.ToArray()); return true;
            }
            public void Run()
            {
                try { if (!Hello()) return; byte id; Dictionary<uint, byte[]> c; while (Msg(out id, out c)) { int f = N(c, 0x100); if (f == 0xFFF) continue; if (Kind == "nothing yet") Kind = f == 1 ? "images" : f == 0x20 ? "asks" : f == 0x30 ? "test" : "fetches"; if (f == 0x30) { Say(id, c, 0, 0, -1, 0); continue; } if (f == 1) { Store(id, c); continue; } byte[] d = new byte[bn - 512]; Buffer.BlockCopy(big, 512, d, 0, d.Length); Dictionary<uint, byte[]> q = Parse(d, d.Length); if (f == 0x20) Find(id, c, q); else if (f == 0x21) Move(id, c, q); else if (f == 0x10) GetAll(id, c, q); } }
                finally { Over(); if (late != null) late.CompleteAdding(); }
            }

            // ---- images come
            void Store(byte id, Dictionary<uint, byte[]> c)
            {
                long g = Interlocked.Increment(ref P.Got); Interlocked.Add(ref P.GotBytes, size); string sop = V(c, 0x1000); if (sends == null) { sends = sop; P.Count(sop, 1); } int st = 0; bool cut = P.CutEvery > 0 && g % P.CutEvery == 0, save = !(P.LieEvery > 0 && g % P.LieEvery == 0) && !(cut && g / P.CutEvery % 2 == 0); lock (P.Fail) if (P.Fail.TryGetValue(sop, out st)) save = false; if (P.Full > 0 && Interlocked.Decrement(ref P.Full) >= 0) { st = 0xA700; save = false; } if (P.SlowMs > 0) Thread.Sleep(P.SlowMs); if (P.WarnEvery > 0 && st == 0 && g % P.WarnEvery == 0) st = 0xB000;
                lock (P.Studies) if (P.bySop.ContainsKey(sop)) { P.Twice++; if (P.Dup == "0111") { st = 0x111; save = false; } }
                if (save) { byte[] top = Taker.TopOf(V(c, 2), sop, ts[id], ""); Img i; if (P.Light) { Buffer.BlockCopy(top, 0, big, 512 - top.Length, top.Length); byte[] f = new byte[top.Length + bn - 512]; Buffer.BlockCopy(big, 512 - top.Length, f, 0, f.Length); i = Read(f, V(c, 2), sop, ts[id]); i.File = null; i.Size = size; } else { byte[] f = new byte[top.Length + bn - 512]; Buffer.BlockCopy(top, 0, f, 0, top.Length); Buffer.BlockCopy(big, 512, f, top.Length, bn - 512); i = Read(f, V(c, 2), sop, ts[id]); } P.Add(i, false); P.AeOf[sop] = to; }
                if (cut) throw new IOException("cut on purpose"); MemoryStream o = new MemoryStream(); Reply(o, id, c, st, null, 0, -1, 0); if (!wide) { if (P.DelayMs > 0) Thread.Sleep(P.DelayMs); Raw(o.GetBuffer(), (int)o.Length); return; }
                if (late == null) { late = new BlockingCollection<Late>(); Thread t = new Thread(delegate() { try { foreach (Late x in late.GetConsumingEnumerable()) { double w = (x.At - DateTime.UtcNow).TotalMilliseconds; if (w > 0) Thread.Sleep((int)w); Raw(x.B, x.B.Length); } } catch (Exception) { } }, 256 * 1024); t.IsBackground = true; t.Start(); } Late l = new Late(); l.At = DateTime.UtcNow.AddMilliseconds(P.DelayMs); l.B = o.ToArray(); late.Add(l);
            }

            // ---- questions
            static bool In(string v, string range) { if (range.Length == 0 || range == "*") return true; int i = range.IndexOf('-'); if (i < 0) return v == range; string a = range.Substring(0, i), b = range.Substring(i + 1); return v.Length > 0 && string.CompareOrdinal(v, a) >= 0 && (b.Length == 0 || string.CompareOrdinal(v, b) <= 0); }
            byte[] Row(params object[] a) { MemoryStream m = new MemoryStream(); for (int i = 0; i < a.Length; i += 2) if (a[i + 1] != null) El(m, Convert.ToUInt32(a[i]), T((string)a[i + 1])); return m.ToArray(); }
            IEnumerable<byte[]> Rows(Dictionary<uint, byte[]> q)
            {
                string lv = V(q, 0x00080052), st = V(q, 0x0020000D), se = V(q, 0x0020000E), so = V(q, 0x00080018), da = P.NoDates ? "" : V(q, 0x00080020), ti = P.NoDates ? "" : V(q, 0x00080030); List<List<Img>> all; lock (P.Studies) all = P.Studies.Where(delegate(KeyValuePair<string, Dictionary<string, Img>> x) { return x.Value.Count > 0 && (st.Length == 0 || x.Key == st); }).Select(delegate(KeyValuePair<string, Dictionary<string, Img>> x) { return P.Of(x.Value).ToList(); }).ToList(); int plus = P.OneMore ? 1 : 0; bool more = q.ContainsKey(0x00100020), clinic = more && !P.NoClinic;
                foreach (List<Img> im in all)
                {
                    Img a = im[0]; if (lv == "STUDY") { if (In(a.Date, da) && In(a.Time.Length == 0 ? "120000" : a.Time, ti)) yield return Row(0x00080020, a.Date, 0x00080030, a.Time, 0x00080050, more ? a.Acc : null, 0x00080052, "STUDY ", 0x00080061, string.Join("\\", im.Select(delegate(Img i) { return i.Mod; }).Distinct()), 0x00080080, clinic ? a.Inst : null, 0x00081010, clinic ? a.Station : null, 0x00081030, more ? a.Desc : null, 0x00100010, more ? a.Name : null, 0x00100020, more && !P.NoPid ? a.Pid : null, 0x0020000D, a.Study, 0x00201208, P.NoCounts ? null : (im.Count + plus - P.Hid(im)).ToString()); }
                    else if (lv == "SERIES") foreach (IGrouping<string, Img> g in im.GroupBy(delegate(Img i) { return i.Series; })) yield return Row(0x0020000D, a.Study, 0x0020000E, g.Key, 0x00201209, P.NoCounts ? null : (g.Count() + plus - P.Hid(g)).ToString());
                    else if (!P.NoLists) foreach (Img i in im) if (!P.HideSop.Contains(i.Sop) && (se.Length == 0 || i.Series == se) && (so.Length == 0 || so.Split('\\').Contains(i.Sop))) { bool x = q.ContainsKey(0x00200013); yield return Row(0x00080016, i.Cls, 0x00080018, i.Sop, 0x0020000D, i.Study, 0x0020000E, i.Series, 0x00200013, x ? i.Number : null, 0x00280008, x ? i.Frames : null); }
                }
                if (P.Fake > 0 && lv == "STUDY") { int a = 0, b = P.Fake; if (da.Length > 0) { int d = da.IndexOf('-'); DateTime x = Day(d < 0 ? da : da.Substring(0, d)), y = Day(d < 0 ? da : da.Substring(d + 1)); a = P.First(x); b = P.First(y.AddDays(1)); } for (int i = a; i < b; i++) { string t = (i * 7L % 24).ToString("00") + (i * 13L % 60).ToString("00") + (i * 17L % 60).ToString("00"); if (ti.Length > 0 && !In(t, ti)) continue; yield return Row(0x00080020, P.FakeFrom.AddDays((long)i * P.FakeDays / P.Fake).ToString("yyyyMMdd"), 0x00080030, t, 0x00080050, more ? "A" + i : null, 0x00080061, i % 7 == 0 ? "US" : (i % 5 == 0 ? "CT" : "DX"), 0x00080080, clinic ? "Example clinic " + i % 40 : null, 0x00081010, clinic ? "ROOM" + i % 90 : null, 0x00081030, more ? "Thorax " + i % 300 : null, 0x00100010, more ? "Pet " + i / 3 : null, 0x00100020, more ? (100000 + i / 3).ToString() : null, 0x0020000D, "1.2.826.0.1.3680043.9.77." + i, 0x00201208, P.NoCounts ? null : (1 + i % 9).ToString()); } }
            }
            static DateTime Day(string s) { return DateTime.ParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture); }
            void Find(byte id, Dictionary<uint, byte[]> c, Dictionary<uint, byte[]> q)
            {
                Interlocked.Increment(ref P.Finds); if (P.DelayMs > 0) Thread.Sleep(P.DelayMs); int n = 0, end = 0; string lv = V(q, 0x00080052); int limit = lv == "STUDY" ? P.Limit : lv == "IMAGE" ? P.LimitImages : 0; MemoryStream o = new MemoryStream();
                foreach (byte[] r in Rows(q)) { if (limit > 0 && n >= limit) { if (P.Says) end = 0xA700; break; } n++; Reply(o, id, c, 0xFF00, r, 0, -1, 0); if (o.Length > 60000) { if (ip < il || s.Poll(0, SelectMode.SelectRead)) { end = 0xFE00; break; } Raw(o.GetBuffer(), (int)o.Length); o.SetLength(0); } } Reply(o, id, c, end, null, 0, -1, 0); if (P.CutFinds > 0 && Interlocked.Increment(ref P.finds) % P.CutFinds == 0) { Raw(o.GetBuffer(), (int)o.Length * 2 / 3); throw new IOException("cut on purpose"); } Raw(o.GetBuffer(), (int)o.Length);
            }

            // ---- images go
            List<Img> Pick(Dictionary<uint, byte[]> q) { string st = V(q, 0x0020000D), se = V(q, 0x0020000E); string[] so = V(q, 0x00080018).Split('\\'); List<Img> l; lock (P.Studies) { Dictionary<string, Img> d; if (!P.Studies.TryGetValue(st, out d)) return new List<Img>(); l = P.Of(d).Where(delegate(Img i) { return (se.Length == 0 || i.Series == se) && (so[0].Length == 0 || so.Contains(i.Sop)); }).ToList(); if (P.Stranger.Length > 0 && l.Count > 0 && P.bySop.ContainsKey(P.Stranger) && P.bySop[P.Stranger].Study != st) l.Insert(1, P.bySop[P.Stranger]); } return l; }
            void Count(Img i) { Interlocked.Increment(ref P.Sent); P.SentOf.AddOrUpdate(i.Sop, 1, delegate(string k, int n) { return n + 1; }); }
            void Move(byte id, Dictionary<uint, byte[]> c, Dictionary<uint, byte[]> q)
            {
                Interlocked.Increment(ref P.Moves); while (P.HangMove && P.On) Thread.Sleep(20); string where; if (!P.Peers.TryGetValue(V(c, 0x600), out where)) { Say(id, c, 0xA801, 0, -1, 0); return; } List<Img> l = Pick(q); int good = 0, bad = 0, port = int.Parse(where); if (l.Count == 0) { Say(id, c, 0, 0, 0, 0); return; } List<string> pairs = l.Select(delegate(Img i) { return i.Cls + "|" + i.Ts; }).Distinct().ToList(); Assoc a = null; try { a = new Assoc("127.0.0.1", port, false, "", to, V(c, 0x600), pairs, 15000); } catch (Exception e) { P.LastError = e.Message; }
                foreach (Img i in l)
                {
                    if (P.DelayMs > 0) Thread.Sleep(P.DelayMs); if (a == null || P.Missing.Contains(i.Sop) || !a.Accepts(i.Cls + "|" + i.Ts)) { bad++; Say(id, c, 0xFF00, l.Count - good - bad, good, bad); continue; } if (P.StopAfter > 0 && (P.Sent + 1) % P.StopAfter == 0) { Interlocked.Increment(ref P.Sent); a.Kill(); throw new IOException("stopped on purpose"); }
                    Loaded d = new Loaded(); try { byte[] b = Pool.Rent(i.File.Length + 32); Buffer.BlockCopy(i.File, 0, b, 0, i.File.Length); Head h = new Head(); h.LoadPart(b, i.File.Length); d.Hold(b, i.Start, i.File.Length, h, i.Cls, i.Sop, i.Ts); a.Store(d); int re; string why; int st = a.Stored(out re, out why); if (st == 0) { good++; Count(i); } else { bad++; P.LastError = why; } } catch (Exception e) { bad++; P.LastError = e.Message; a.Dispose(); try { a = new Assoc("127.0.0.1", port, false, "", to, V(c, 0x600), pairs, 15000); } catch (Exception) { a = null; } } finally { d.Free(); }
                    Say(id, c, 0xFF00, l.Count - good - bad, good, bad);
                }
                if (a != null) a.Release(); Say(id, c, bad > 0 ? (good > 0 ? 0xB000 : 0xA702) : 0, 0, good, bad);
            }
            void GetAll(byte id, Dictionary<uint, byte[]> c, Dictionary<uint, byte[]> q)
            {
                Interlocked.Increment(ref P.Gets); List<Img> l = Pick(q); int good = 0, bad = 0; ushort num = 100;
                foreach (Img i in l)
                {
                    if (P.DelayMs > 0) Thread.Sleep(P.DelayMs); int k = 0; for (int x = 1; x < 256; x += 2) if (cls[x] == i.Cls && ts[x] == i.Ts) k = x; if (k == 0 || P.Missing.Contains(i.Sop)) { bad++; continue; } MemoryStream m = new MemoryStream(); El(m, 2, T(i.Cls)); El(m, 0x100, U(1)); El(m, 0x110, U(++num)); El(m, 0x700, U(0)); El(m, 0x800, U(1)); El(m, 0x1000, T(i.Sop)); MemoryStream o = new MemoryStream(i.File.Length + 1000); Pack(o, (byte)k, m, i.File, i.Start);
                    if (P.StopAfter > 0 && (P.Sent + 1) % P.StopAfter == 0) { Interlocked.Increment(ref P.Sent); Raw(o.GetBuffer(), (int)o.Length / 2); throw new IOException("stopped on purpose"); } Raw(o.GetBuffer(), (int)o.Length); byte rid; Dictionary<uint, byte[]> r; do { if (!Msg(out rid, out r)) throw new IOException("closed"); } while (N(r, 0x100) != 0x8001); if (N(r, 0x900) == 0) { good++; Count(i); } else bad++; if (good % 5 == 0) Say(id, c, 0xFF00, l.Count - good - bad, good, bad);
                }
                Say(id, c, bad > 0 ? (good > 0 ? 0xB000 : 0xA702) : 0, 0, good, bad);
            }
        }
    }
    public static class RelayTest
    {
        // Another image comes to a PACS in the middle of the work
        public static void AddAt(string step, int after, MemPacs p, byte[] file) { int n = 0; CloneHooks.At = delegate(string s) { if (s == step && Interlocked.Increment(ref n) == after) p.Add(MemPacs.Read(file, null, null, null), false); }; }
        public static MemPacs Into; public static int AtHide;   // how many images the new PACS had just after Anonymise was on. Those that come later were on their way
        public static void HideAt(string step, int after, State st) { int n = 0; AtHide = -1; CloneHooks.At = delegate(string s) { if (s == step && Interlocked.Increment(ref n) == after) { Thread t = new Thread(delegate() { st.Hide(1, ""); }); t.Start(); while (st.Hiding == 0) Thread.SpinWait(20); if (Into != null) AtHide = Into.Images; t.Join(); } }; }
        // The same, but every image is held one by one
        public static void HoldAt(string step, int after, State st, MemPacs old) { int n = 0; CloneHooks.At = delegate(string s) { if (s == step && Interlocked.Increment(ref n) == after) lock (old.Studies) foreach (Dictionary<string, MemPacs.Img> d in old.Studies.Values) foreach (string sop in d.Keys) { Rec r = new Rec(); r.Sop = Fetcher.KeyOf(sop); r.Kind = Kind.Ok; st.Need(r, "Just now"); } }; }
        // "" when every image of the old PACS is confirmed (and really in the new one), waits, or is named in the list with a reason
        public static string Lost(Relay r, MemPacs old, MemPacs to)
        {
            int ok = 0, wait = 0, named = 0, lost = 0; string one = ""; lock (old.Studies) lock (to.Studies) foreach (KeyValuePair<string, Dictionary<string, MemPacs.Img>> d in old.Studies)
            {
                int i = r.Of(d.Key); if (i < 0) { lost += d.Value.Count; one = d.Key; continue; } RelayState st = r.State(i); HashSet<string> bad = new HashSet<string>(r.Troubles(i).Where(delegate(RelayTrouble t) { return t.Why.Length > 0; }).Select(delegate(RelayTrouble t) { return t.Sop; })); Dictionary<string, MemPacs.Img> have; if (!to.Studies.TryGetValue(d.Key, out have)) have = new Dictionary<string, MemPacs.Img>();
                foreach (string s in d.Value.Keys) { if (bad.Contains(s)) named++; else if (st == RelayState.New || st == RelayState.Part) wait++; else if (have.ContainsKey(s) && (st == RelayState.Done || st == RelayState.There || st == RelayState.Failed || st == RelayState.Held)) ok++; else if (st == RelayState.Failed && r.Why(i).Length > 0 && bad.Count == 0) named++; else { lost++; one = s + " " + st + " " + r.Why(i); } }
            }
            Say = ok + " confirmed, " + wait + " wait, " + named + " named"; return lost == 0 ? "" : lost + " unknown, " + one;
        }
        public static string Say = ""; public static void Hush(MemPacs p) { p.HangMove = true; }
        // The file with other tags, and one tag of a file
        public static byte[] Change(byte[] f, List<Rule> l) { Head h = new Head(); h.LoadPart(f, f.Length); string e; byte[] a = Editor.Build(h, Editor.Plan(h, l, out e)); int at = Editor.BodyStart(h); return a.Concat(f.Skip(at)).ToArray(); }
        public static string Tag(byte[] f, uint t) { Head h = new Head(); h.LoadPart(f, f.Length); return h.Str(t); }
    }
}
