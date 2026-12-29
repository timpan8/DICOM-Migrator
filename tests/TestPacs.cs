// A small PACS for tests only: takes images (C-STORE), answers tests (C-ECHO) and searches (C-FIND).
// It never keeps the images, so it is not the slowest part of a measurement. Faults can be switched on at any time.
namespace Dm
{
    public sealed class TestPacs
    {
        readonly TcpListener l; public volatile bool On = true; public int DelayMs, FailEvery, MaxConn = 999, Pdu = 131072, Open; public string Accept = ""; public string SaveTo = ""; public long Got, Bytes, Errors; public readonly ConcurrentDictionary<string, string> Images = new ConcurrentDictionary<string, string>(); readonly List<Socket> live = new List<Socket>(); public readonly ConcurrentDictionary<string, long> PerAe = new ConcurrentDictionary<string, long>();
        public bool NoCounts; public string LastError = ""; public bool KeepOld, MuteSaves; public int Mute;   // KeepOld: answers 0111 when it has the ID. Mute: closes instead of answering for the next n images, which are saved or not
        // Faults and habits
        public volatile bool Hang;                  // stops answering, the connections stay open
        public int CutEvery, CloseAfter, KBps;      // cuts the connection in the middle of every n:th image, closes after n images, slow network
        public int Window = 1, MaxBusy;             // images at the same time on one connection, 0 = any number, -1 = the PACS does not know the question
        public bool NoWindow, Swap, WrongId;        // cancels connections that ask for a window, answers in the wrong order, answers with the wrong number
        public string RefuseTs = ""; public volatile int Status; public int StatusEvery = 1; public string Poison = "", PoisonHow = "cut";   // one image that always fails: cut or a status in hex
        public bool Hash; public readonly ConcurrentDictionary<string, string> Hashes = new ConcurrentDictionary<string, string>(); public long Assocs, Finds, Twice; public int MaxOpen, Blocked; public bool NoLists, AllForLists, LockStudy, NoImages, EmptyImages; readonly ConcurrentDictionary<string, object> locks = new ConcurrentDictionary<string, object>(); public Dictionary<string, int> Fake;   // study -> images, instead of Images
        // The values of the first image of every study, for searches. NoTags: does not answer about them, OddTags: refuses a question about them
        public readonly ConcurrentDictionary<string, Dictionary<uint, byte[]>> Values = new ConcurrentDictionary<string, Dictionary<uint, byte[]>>(); public bool NoTags, OddTags; public void Set(string study, uint tag, string v) { Values[study][tag] = Encoding.GetEncoding(28591).GetBytes(v); }
        public X509Certificate2 Cert; public readonly ConcurrentDictionary<string, long> PerTs = new ConcurrentDictionary<string, long>();
        // Changes the name of the patient on the way, the pixels stay
        public static void FakeTags(Target t, string name) { t.Press = delegate(Loaded l) { if (l.Ts != Assoc.ExplicitVr) return; Head h = new Head(); byte[] c = new byte[l.N]; Buffer.BlockCopy(l.B, 0, c, 0, l.N); h.Load(c, l.N); int i = h.Find(0x00100010); El e = h.E[i]; MemoryStream m = new MemoryStream(); m.Write(l.B, l.Start, e.Pos + 6 - l.Start); byte[] v = Encoding.ASCII.GetBytes(name.Length % 2 == 1 ? name + " " : name); m.WriteByte((byte)v.Length); m.WriteByte((byte)(v.Length >> 8)); m.Write(v, 0, v.Length); l.ReplaceHead(m.ToArray(), (int)m.Length, e.End); }; }
        // Pretends to compress: the same data set with another name
        public static void FakePress(Target t) { t.PressTs = "1.2.840.10008.1.2.4.90"; t.Press = delegate(Loaded l) { if (l.Rest != null || l.Ts != Assoc.ExplicitVr || !l.Takes("1.2.840.10008.1.2.4.90")) return; int n = l.N - l.Start; byte[] b = Pool.Rent(n + 514); Buffer.BlockCopy(l.B, l.Start, b, 512, n); l.Replace(b, 512, n, "1.2.840.10008.1.2.4.90"); }; }
        public TestPacs(int port) { l = new TcpListener(IPAddress.Loopback, port); l.Start(200); Thread t = new Thread(delegate() { while (true) { Socket s; try { s = l.AcceptSocket(); } catch (Exception) { return; } if (!On) { s.Close(); continue; } lock (live) live.Add(s); Thread w = new Thread(delegate() { try { new Link(this, s).Serve(); } catch (Exception e) { LastError = e.Message; } finally { lock (live) live.Remove(s); s.Close(); } }, 256 * 1024); w.IsBackground = true; w.Start(); } }); t.IsBackground = true; t.Start(); }
        public void Down() { On = false; Cut(); }
        public void Cut() { lock (live) foreach (Socket s in live) try { s.Close(); } catch (Exception) { } }
        public void Up() { On = true; } public void Close() { Hang = false; Down(); l.Stop(); }
        public void Reset() { Images.Clear(); Hashes.Clear(); PerAe.Clear(); PerTs.Clear(); Got = Bytes = Errors = Assocs = Finds = Twice = 0; MaxOpen = MaxBusy = Blocked = 0; KeepOld = MuteSaves = false; Mute = 0; DelayMs = FailEvery = CutEvery = CloseAfter = KBps = Status = 0; StatusEvery = 1; Window = 1; MaxConn = 999; Pdu = 131072; Accept = SaveTo = RefuseTs = Poison = ""; PoisonHow = "cut"; Hang = NoWindow = Swap = WrongId = Hash = LockStudy = NoImages = EmptyImages = NoLists = AllForLists = NoCounts = NoTags = OddTags = false; Values.Clear(); Fake = null; On = true; }
        // "" when the images that are marked as sent are exactly the images in the PACS, otherwise what differs
        public static string Compare(IEnumerable<Rec> files, params TestPacs[] all)
        {
            Dictionary<Key, string> have = new Dictionary<Key, string>(); foreach (TestPacs p in all) foreach (string s in p.Images.Keys) { byte[] b = Encoding.ASCII.GetBytes(s); Key k = Key.New(); k.Add(b, 0, b.Length); have[k] = s; }
            HashSet<Key> seen = new HashSet<Key>(); int lie = 0, extra = 0; string one = ""; foreach (Rec r in files) if (r.Ok && !r.Dup) { bool h = have.Remove(r.Sop) || seen.Contains(r.Sop); seen.Add(r.Sop); if (r.Sent && !h) { lie++; one = r.Name; } else if (!r.Sent && h) extra++; } extra += have.Count; return (lie > 0 ? lie + " marked but not in the PACS (" + one + ") " : "") + (extra > 0 ? extra + " in the PACS but not marked" : "");
        }
        // The same sum as in Hashes, made from the file
        public static string HashOf(string path) { Head h = new Head(); h.Load(path); bool df = h.Ts == "1.2.840.10008.1.2.1.99"; Key k = Key.New(); long n = 0; byte[] b = new byte[1 << 20]; using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { f.Position = df ? 132 + 8 + 22 : h.DataStart; int g; while ((g = f.Read(b, 0, b.Length)) > 0) { Link.Mix(ref k, b, 0, g); n += g; } } if (n % 2 == 1) { b[0] = 0; Link.Mix(ref k, b, 0, 1); n++; } return k.ToString() + " " + n; }
        static void Be(MemoryStream m, int v, int n) { for (int i = n - 1; i >= 0; i--) m.WriteByte((byte)(v >> 8 * i)); }
        static Dictionary<uint, byte[]> Parse(byte[] b) { Dictionary<uint, byte[]> r = new Dictionary<uint, byte[]>(); int p = 0; while (p + 8 <= b.Length) { uint t = (uint)(b[p] | b[p + 1] << 8) << 16 | (uint)(b[p + 2] | b[p + 3] << 8); int n = BitConverter.ToInt32(b, p + 4); byte[] v = new byte[n]; Buffer.BlockCopy(b, p + 8, v, 0, n); r[t] = v; p += 8 + n; } return r; }
        static void El(MemoryStream m, uint t, byte[] v) { m.WriteByte((byte)(t >> 16)); m.WriteByte((byte)(t >> 24)); m.WriteByte((byte)t); m.WriteByte((byte)(t >> 8)); m.Write(BitConverter.GetBytes(v.Length), 0, 4); m.Write(v, 0, v.Length); }
        static byte[] Us(int v) { return new byte[] { (byte)v, (byte)(v >> 8) }; } static byte[] As(string s) { return Encoding.ASCII.GetBytes(s.Length % 2 == 1 ? s + "\0" : s); } static string S(Dictionary<uint, byte[]> d, uint t) { byte[] v; return d.TryGetValue(t, out v) ? Encoding.ASCII.GetString(v).Trim('\0', ' ') : ""; }
        static byte[] Reply(byte id, int field, Dictionary<uint, byte[]> rq, int status, byte[] data, bool wrong)
        {
            MemoryStream c = new MemoryStream(); El(c, 2, rq[2]); El(c, 0x100, Us(field)); El(c, 0x120, wrong ? Us(60000) : rq[0x110]); El(c, 0x800, Us(data != null ? 1 : 0x101)); El(c, 0x900, Us(status)); if (rq.ContainsKey(0x1000)) El(c, 0x1000, rq[0x1000]); byte[] b = c.ToArray(); MemoryStream f = new MemoryStream(); El(f, 0, BitConverter.GetBytes(b.Length)); f.Write(b, 0, b.Length); b = f.ToArray(); MemoryStream o = new MemoryStream(); o.WriteByte(4); o.WriteByte(0); Be(o, b.Length + 6, 4); Be(o, b.Length + 2, 4); o.WriteByte(id); o.WriteByte(3); o.Write(b, 0, b.Length); if (data != null) { o.WriteByte(4); o.WriteByte(0); Be(o, data.Length + 6, 4); Be(o, data.Length + 2, 4); o.WriteByte(id); o.WriteByte(2); o.Write(data, 0, data.Length); } return o.ToArray();
        }

        // One connection
        sealed class Link
        {
            readonly TestPacs P; readonly Socket s; Stream tls; readonly byte[] ib = new byte[256 * 1024]; int ip, il; string ae = ""; readonly string[] ts = new string[256]; readonly Head he = new Head(); int busy, taken; BlockingCollection<Later> later; sealed class Later { public DateTime At; public byte[] B; public Action Did; }
            public Link(TestPacs p, Socket s) { P = p; this.s = s; }
            void Fill() { while (P.Hang) { if (!P.On) throw new IOException("closed"); Thread.Sleep(10); } ip = 0; il = tls != null ? tls.Read(ib, 0, ib.Length) : s.Receive(ib); if (il <= 0) { il = 0; throw new IOException("closed"); } if (P.KBps > 0) Thread.Sleep(Math.Max(1, il / P.KBps)); }
            void Get(byte[] b, int off, int n) { while (n > 0) { if (ip == il) Fill(); int k = Math.Min(n, il - ip); Buffer.BlockCopy(ib, ip, b, off, k); ip += k; off += k; n -= k; } }
            void Put(byte[] b) { while (P.Hang) { if (!P.On) throw new IOException("closed"); Thread.Sleep(10); } lock (s) if (tls != null) tls.Write(b, 0, b.Length); else s.Send(b); }
            // The answer comes after a delay. With a window the delay is the distance, so several images can be on their way
            void Answer(byte[] b, Action did, string study)
            {
                if (P.Window == 1 || P.Window < 0) { if (P.DelayMs > 0) { if (P.LockStudy) { object o = P.locks.GetOrAdd(study, delegate(string q) { return new object(); }); if (!Monitor.TryEnter(o)) { Interlocked.Increment(ref P.Blocked); Monitor.Enter(o); } try { Thread.Sleep(P.DelayMs); } finally { Monitor.Exit(o); } } else Thread.Sleep(P.DelayMs); } did(); Put(b); Interlocked.Decrement(ref busy); return; }
                if (later == null) { later = new BlockingCollection<Later>(); Thread t = new Thread(delegate() { try { foreach (Later x in later.GetConsumingEnumerable()) { Later y = null; if (P.Swap) later.TryTake(out y, 30); if (y != null) Now(y); Now(x); } } catch (Exception) { } }, 256 * 1024); t.IsBackground = true; t.Start(); }
                Later l = new Later(); l.At = DateTime.UtcNow.AddMilliseconds(P.DelayMs); l.B = b; l.Did = did; later.Add(l);
            }
            void Now(Later x) { double w = (x.At - DateTime.UtcNow).TotalMilliseconds; if (w > 0) Thread.Sleep((int)w); Interlocked.Decrement(ref busy); x.Did(); Put(x.B); }
            public void Serve() { try { Talk(); } finally { if (counted) Interlocked.Decrement(ref P.Open); if (later != null) later.CompleteAdding(); } }
            bool counted;
            void Talk()
            {
                s.NoDelay = true; if (P.Cert != null) { SslStream x = new SslStream(new NetworkStream(s)); x.AuthenticateAsServer(P.Cert, false, System.Security.Authentication.SslProtocols.Tls12, false); tls = x; }
                byte[] h = new byte[6], b = new byte[4096], first = new byte[8192]; int nf = 0; long nd = 0; Key hash = Key.New(); FileStream save = null; MemoryStream cmd = new MemoryStream(), data = new MemoryStream(); Dictionary<uint, byte[]> rq = null; int field = 0; bool cut = false;
                while (true)
                {
                    Get(h, 0, 6); int n = h[2] << 24 | h[3] << 16 | h[4] << 8 | h[5];
                    if (h[0] == 1) { if (b.Length < n) b = new byte[n]; Get(b, 0, n); if (!Associate(b, n)) return; continue; }
                    if (h[0] == 5) { Get(b, 0, n); Put(new byte[] { 6, 0, 0, 0, 0, 4, 0, 0, 0, 0 }); return; } if (h[0] != 4) return;
                    while (n > 0)
                    {
                        Get(h, 0, 6); int k = h[0] << 24 | h[1] << 16 | h[2] << 8 | h[3]; byte id = h[4], f = h[5]; n -= 4 + k; k -= 2; if (n < 0 || k < 0) throw new IOException("bad PDU");
                        if ((f & 1) == 1)
                        {
                            if (b.Length < k) b = new byte[k]; Get(b, 0, k); cmd.Write(b, 0, k); if ((f & 2) == 0) continue; rq = Parse(cmd.ToArray()); cmd.SetLength(0); field = rq[0x100][0] | rq[0x100][1] << 8; nf = 0; nd = 0;
                            if (field == 0x30) Put(Reply(id, 0x8030, rq, 0, null, false)); if (field == 1) { int c = Interlocked.Increment(ref busy); if (c > P.MaxBusy) P.MaxBusy = c; long g = Interlocked.Increment(ref P.Got); cut = P.CutEvery > 0 && g % P.CutEvery == 0 || P.PoisonHow == "cut" && P.Poison.Length > 0 && S(rq, 0x1000) == P.Poison; if (P.Hash) hash = Key.New(); if (P.SaveTo.Length > 0) save = new FileStream(Path.Combine(P.SaveTo, S(rq, 0x1000) + "." + (ts[id] == "1.2.840.10008.1.2" ? "i" : "e")), FileMode.Create); } continue;
                        }
                        while (k > 0)
                        {
                            if (ip == il) Fill(); int m = Math.Min(k, il - ip); if (field != 1) data.Write(ib, ip, m); else { if (nf < first.Length) { int q = Math.Min(m, first.Length - nf); Buffer.BlockCopy(ib, ip, first, nf, q); nf += q; } if (P.Hash) Mix(ref hash, ib, ip, m); if (save != null) save.Write(ib, ip, m); }
                            ip += m; k -= m; nd += m; if (cut && nd > 1000) { if (save != null) save.Dispose(); s.LingerState = new LingerOption(true, 0); throw new IOException("cut on purpose"); }
                        }
                        if ((f & 2) == 0) continue; if (field == 0x20) { byte[] d = data.ToArray(); data.SetLength(0); Find(id, rq, Parse(d)); continue; } if (field != 1) continue;
                        if (save != null) { save.Dispose(); save = null; } string sop = S(rq, 0x1000), st = ""; int code = P.Status != 0 && P.Got % P.StatusEvery == 0 ? P.Status : 0; if (P.FailEvery > 0 && P.Got % P.FailEvery == 0) code = 0xA700; if (P.Poison.Length > 0 && sop == P.Poison) code = Convert.ToInt32(P.PoisonHow, 16); if (P.KeepOld && P.Images.ContainsKey(sop)) code = 0x0111; if (P.Mute > 0 && Interlocked.Decrement(ref P.Mute) >= 0) { if (P.MuteSaves && code != 0x0111) P.Images[sop] = st; return; }
                        if (code != 0 && (code & 0xF000) != 0xB000 && code != 0x0111) { Interlocked.Increment(ref P.Errors); Answer(Reply(id, 0x8001, rq, code, null, P.WrongId), delegate() { }, ""); continue; }
                        if (ts[id] != "1.2.840.10008.1.2.1.99") st = Study(first, nf, ts[id]); string form = ts[id], hs = P.Hash ? hash.ToString() + " " + nd : null; long len = nd; bool kept = code != 0x0111;
                        Answer(Reply(id, 0x8001, rq, code, null, P.WrongId), delegate() { if (kept && !P.Images.TryAdd(sop, st)) Interlocked.Increment(ref P.Twice); if (hs != null) P.Hashes[sop] = hs; Interlocked.Add(ref P.Bytes, len); P.PerAe.AddOrUpdate(ae, 1, delegate(string q, long w) { return w + 1; }); P.PerTs.AddOrUpdate(form, 1, delegate(string q, long w) { return w + 1; }); }, st);
                        if (P.CloseAfter > 0 && ++taken >= P.CloseAfter) { while (Volatile.Read(ref busy) > 0) Thread.Sleep(1); return; }
                    }
                }
            }
            internal static void Mix(ref Key k, byte[] b, int o, int n) { ulong x = k.A; for (int i = o; i < o + n; i++) x = (x ^ b[i]) * 1099511628211UL; k.A = x; }
            string Study(byte[] d, int n, string t)
            {
                byte[] tb = As(t), a = new byte[140 + tb.Length + n]; Buffer.BlockCopy(Encoding.ASCII.GetBytes("DICM"), 0, a, 128, 4); new byte[] { 2, 0, 16, 0, 85, 73, (byte)tb.Length, 0 }.CopyTo(a, 132); tb.CopyTo(a, 140); Buffer.BlockCopy(d, 0, a, 140 + tb.Length, n); try { he.Load(a, a.Length); string id = he.Str(0x0020000D); if (!P.Values.ContainsKey(id)) { Dictionary<uint, byte[]> v = new Dictionary<uint, byte[]>(); foreach (uint x in new uint[] { 0x00080005, 0x00080020, 0x00100010, 0x00100020, 0x00100030 }) { int i = he.Find(x); if (i < 0) continue; byte[] c = new byte[he.E[i].Len]; Buffer.BlockCopy(he.B, he.E[i].Val, c, 0, c.Length); v[x] = c; } P.Values.TryAdd(id, v); } return id; } catch (Exception) { return ""; }
            }
            bool Associate(byte[] b, int n)
            {
                Interlocked.Increment(ref P.Assocs); ae = Encoding.ASCII.GetString(b, 4, 16).Trim(); int cn = Interlocked.Increment(ref P.Open); counted = true; if (P.Accept.Length > 0 && ("," + P.Accept + ",").IndexOf("," + ae + ",") < 0) { Put(new byte[] { 3, 0, 0, 0, 0, 4, 0, 1, 1, 7 }); return false; } if (cn > P.MaxConn) { Put(new byte[] { 3, 0, 0, 0, 0, 4, 0, 2, 3, 2 }); return false; } if (cn > P.MaxOpen) P.MaxOpen = cn;
                bool asks = false; MemoryStream o = new MemoryStream(); o.Write(b, 0, 68); int p = 68; while (p < n) { int k = b[p + 2] << 8 | b[p + 3]; if (b[p] == 0x10) o.Write(b, p, 4 + k); if (b[p] == 0x20) { byte id = b[p + 4]; int q = p + 8; int al = b[q + 2] << 8 | b[q + 3]; q += 4 + al; int tl = b[q + 2] << 8 | b[q + 3]; ts[id] = Encoding.ASCII.GetString(b, q + 4, tl); byte no = (byte)(P.RefuseTs.Length > 0 && ("," + P.RefuseTs + ",").IndexOf("," + ts[id] + ",") >= 0 ? 4 : 0); o.WriteByte(0x21); o.WriteByte(0); Be(o, 8 + tl, 2); o.Write(new byte[] { id, 0, no, 0 }, 0, 4); o.Write(b, q, 4 + tl); } if (b[p] == 0x50) { int q = p + 4; while (q < p + 4 + k) { if (b[q] == 0x53) asks = true; q += 4 + (b[q + 2] << 8 | b[q + 3]); } } p += 4 + k; }
                if (asks && P.NoWindow) return false; bool win = asks && P.Window >= 0;
                o.WriteByte(0x50); o.WriteByte(0); Be(o, win ? 16 : 8, 2); o.WriteByte(0x51); o.WriteByte(0); Be(o, 4, 2); Be(o, P.Pdu, 4); if (win) { o.WriteByte(0x53); o.WriteByte(0); Be(o, 4, 2); Be(o, P.Window, 2); Be(o, 1, 2); } byte[] r = o.ToArray(); MemoryStream z = new MemoryStream(); z.WriteByte(2); z.WriteByte(0); Be(z, r.Length, 4); z.Write(r, 0, r.Length); Put(z.ToArray()); return true;
            }
            void Row(byte id, Dictionary<uint, byte[]> rq, string lv, string st, int n, Dictionary<uint, byte[]> q) { MemoryStream m = new MemoryStream(); Dictionary<uint, byte[]> vs; P.Values.TryGetValue(st, out vs); Action<uint, uint> tags = delegate(uint a, uint b) { if (lv == "STUDY" && !P.NoTags) foreach (uint t in q.Keys.Where(delegate(uint x) { return x >= a && x <= b; }).OrderBy(delegate(uint x) { return x; })) { byte[] v = new byte[0]; if (vs != null && vs.ContainsKey(t)) v = vs[t]; if (v.Length % 2 == 1) { Array.Resize(ref v, v.Length + 1); v[v.Length - 1] = 32; } if (t != 0x00080005 || v.Length > 0) El(m, t, v); } }; tags(0x00080005, 0x00080051); if (lv == "STUDY") El(m, 0x00080052, As("STUDY ")); tags(0x00100010, 0x00109999); El(m, 0x0020000D, As(st)); if (lv == "SERIES") El(m, 0x0020000E, As("1.2.3")); if (!P.NoCounts) El(m, lv == "SERIES" ? 0x00201209u : 0x00201208u, As(n.ToString())); Put(Reply(id, 0x8020, rq, 0xFF00, m.ToArray(), false)); }
            void Find(byte id, Dictionary<uint, byte[]> rq, Dictionary<uint, byte[]> q)
            {
                Interlocked.Increment(ref P.Finds); if (P.DelayMs > 0) Thread.Sleep(P.DelayMs); string lv = S(q, 0x00080052), st = S(q, 0x0020000D); string[] ask = st.Split('\\'); if (P.OddTags && q.ContainsKey(0x00100010)) { Put(Reply(id, 0x8020, rq, 0xA900, null, false)); return; }
                if (st.Length == 0 || ask.Length > 1 && P.AllForLists) ask = P.Images.Values.Distinct().ToArray(); else if (ask.Length > 1 && P.NoLists) ask = new string[0];
                if (lv == "IMAGE" && P.NoImages) { Put(Reply(id, 0x8020, rq, 0xA900, null, false)); return; } if (lv == "IMAGE" && P.EmptyImages) ask = new string[0];
                foreach (string one in ask)
                {
                    int c; if (P.Fake != null) { if (P.Fake.TryGetValue(one, out c) && lv != "IMAGE") Row(id, rq, lv, one, c, q); continue; }
                    string[] im = P.Images.Where(delegate(KeyValuePair<string, string> v) { return v.Value == one; }).Select(delegate(KeyValuePair<string, string> v) { return v.Key; }).ToArray(); if (im.Length == 0) continue;
                    if (lv == "IMAGE") foreach (string i in im) { MemoryStream m = new MemoryStream(); El(m, 0x00080018, As(i)); Put(Reply(id, 0x8020, rq, 0xFF00, m.ToArray(), false)); } else Row(id, rq, lv, one, im.Length, q);
                }
                Put(Reply(id, 0x8020, rq, 0, null, false));
            }
        }
    }
}
