// A PACS with an archive, for tests only: searches (study, series, image), C-MOVE and C-GET. Faults can be switched on at any time. Listens only on 127.0.0.1
namespace Dm
{
    public sealed class ArchivePacs
    {
        public sealed class Img { public string Path, Sop, Cls, Ts, Study, Series, Date, Time, Mod; public int Start; public long Size; }
        readonly TcpListener l; readonly List<Socket> live = new List<Socket>(); public readonly Dictionary<string, List<Img>> Studies = new Dictionary<string, List<Img>>(StringComparer.Ordinal); public volatile bool On = true; public string LastError = "";
        public string Me = "NYA_PACS", Knows = "MIGRATOR";      // its own AE title, and who may talk to it
        public string MoveTo = "MIGRATOR", MoveHost = "127.0.0.1", SendAs = "NYA_PACS"; public int MovePort;   // what it believes about the receiver
        public int Limit, DelayMs, CutEvery, ImageLimit; public bool Says, NoCounts, NoLists, LoseAnswer, NoGet, NoMove, HangFind, NoDates; public readonly HashSet<string> Hide = new HashSet<string>(); List<Img> Told(List<Img> l) { return Hide.Count == 0 ? l : l.FindAll(delegate(Img i) { return !Hide.Contains(i.Sop); }); }   // Says: tells that there are more answers than Limit. NoDates: does not look at dates. Hide: images that no answer mentions
        public readonly HashSet<string> Missing = new HashSet<string>(); public long Finds, Moves, Gets, SentN, Cuts, Assocs; public int Open, MaxOpen; public readonly ConcurrentDictionary<string, int> SentOf = new ConcurrentDictionary<string, int>();
        public ArchivePacs(int port) { l = new TcpListener(IPAddress.Loopback, port); l.Start(100); Thread t = new Thread(delegate() { while (true) { Socket s; try { s = l.AcceptSocket(); } catch (Exception) { return; } if (!On) { s.Close(); continue; } lock (live) live.Add(s); Thread w = new Thread(delegate() { int n = Interlocked.Increment(ref Open); if (n > MaxOpen) MaxOpen = n; try { new Talk(this, s).Run(); } catch (Exception e) { LastError = e.Message; } finally { Interlocked.Decrement(ref Open); lock (live) live.Remove(s); s.Close(); } }, 256 * 1024); w.IsBackground = true; w.Start(); } }); t.IsBackground = true; t.Start(); }
        public void Down() { On = false; lock (live) foreach (Socket s in live) try { s.Close(); } catch (Exception) { } } public void Up() { On = true; } public void Close() { Down(); l.Stop(); }
        public void Add(string folder)
        {
            foreach (string p in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) { Head h = new Head(); if (h.Load(p) != Kind.Ok || !h.HasMeta) continue; Img i = new Img(); i.Path = p; i.Sop = h.Str(0x00080018); i.Cls = h.Str(0x00080016); i.Ts = h.Ts; i.Study = h.Str(0x0020000D); i.Series = h.Str(0x0020000E); i.Date = h.Str(0x00080020); i.Time = ""; i.Mod = h.Str(0x00080060); i.Start = h.DataStart; i.Size = h.FileLen; List<Img> o; lock (Studies) { if (!Studies.TryGetValue(i.Study, out o)) Studies[i.Study] = o = new List<Img>(); if (!o.Exists(delegate(Img x) { return x.Sop == i.Sop; })) o.Add(i); } }
        }
        // Studies that exist only in searches
        public void Fake(int n, string date, string time) { lock (Studies) for (int i = 0; i < n; i++) { Img x = new Img(); x.Study = "1.2.9." + Studies.Count; x.Sop = x.Study + ".1"; x.Series = x.Study + ".0"; x.Date = date; x.Time = time.Length > 0 ? time : (i * 86399L / n / 3600).ToString("00") + (i * 86399L / n / 60 % 60).ToString("00") + (i * 86399L / n % 60).ToString("00"); x.Mod = "CT"; x.Cls = "1.2.840.10008.5.1.4.1.1.2"; Studies[x.Study] = new List<Img>(new Img[] { x }); } }
        public int Images { get { int n = 0; lock (Studies) foreach (List<Img> i in Studies.Values) n += i.Count; return n; } }
        // "" when the folder has every image of the archive exactly once and the data is the same byte for byte
        public string Compare(string folder, bool part)
        {
            Dictionary<string, Img> all = new Dictionary<string, Img>(); foreach (List<Img> l2 in Studies.Values) foreach (Img i in l2) all[i.Sop] = i; int twice = 0, wrong = 0, other = 0; HashSet<string> had = new HashSet<string>();
            foreach (string p in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) { Head h = new Head(); if (h.Load(p) != Kind.Ok) { other++; continue; } string s = h.Str(0x00080018); Img i; if (!all.TryGetValue(s, out i)) { other++; continue; } if (!had.Add(s)) { twice++; continue; } byte[] a = File.ReadAllBytes(p), b = File.ReadAllBytes(i.Path); int n = a.Length - h.DataStart; bool same = n == b.Length - i.Start; for (int k = 0; same && k < n; k++) if (a[h.DataStart + k] != b[i.Start + k]) same = false; if (!same || h.Ts != i.Ts) wrong++; }
            int gone = all.Count - had.Count; return (gone > 0 && !part ? gone + " missing " : "") + (twice > 0 ? twice + " twice " : "") + (wrong > 0 ? wrong + " wrong " : "") + (other > 0 ? other + " unknown" : "");
        }

        sealed class Talk
        {
            readonly ArchivePacs P; readonly Socket s; readonly string[] cls = new string[256], ts = new string[256]; int max = 16384; string from = ""; public Talk(ArchivePacs p, Socket s) { P = p; this.s = s; s.NoDelay = true; }
            void Get(byte[] b, int at, int n) { while (n > 0) { int k = s.Receive(b, at, n, SocketFlags.None); if (k <= 0) throw new IOException("closed"); at += k; n -= k; } }
            byte Pdu(out byte[] b) { byte[] h = new byte[6]; Get(h, 0, 6); b = new byte[h[2] << 24 | h[3] << 16 | h[4] << 8 | h[5]]; Get(b, 0, b.Length); return h[0]; }
            static void Be(Stream m, int v, int n) { for (int i = n - 1; i >= 0; i--) m.WriteByte((byte)(v >> 8 * i)); }
            void Put(byte type, byte[] v) { MemoryStream m = new MemoryStream(); m.WriteByte(type); m.WriteByte(0); Be(m, v.Length, 4); m.Write(v, 0, v.Length); s.Send(m.ToArray()); }
            static string S(byte[] b, int at, int n) { return Encoding.ASCII.GetString(b, at, n).Trim('\0', ' '); }
            static void El(MemoryStream m, uint t, byte[] v) { m.WriteByte((byte)(t >> 16)); m.WriteByte((byte)(t >> 24)); m.WriteByte((byte)t); m.WriteByte((byte)(t >> 8)); m.Write(BitConverter.GetBytes(v.Length), 0, 4); m.Write(v, 0, v.Length); }
            static byte[] T(string x) { return Encoding.ASCII.GetBytes(x.Length % 2 == 1 ? x + "\0" : x); } static byte[] U(int v) { return new byte[] { (byte)v, (byte)(v >> 8) }; }
            static Dictionary<uint, byte[]> Parse(byte[] b) { Dictionary<uint, byte[]> r = new Dictionary<uint, byte[]>(); for (int p = 0; p + 8 <= b.Length; ) { uint t = (uint)(b[p] | b[p + 1] << 8) << 16 | (uint)(b[p + 2] | b[p + 3] << 8); int n = BitConverter.ToInt32(b, p + 4); byte[] v = new byte[n]; Buffer.BlockCopy(b, p + 8, v, 0, n); r[t] = v; p += 8 + n; } return r; }
            static string V(Dictionary<uint, byte[]> d, uint t) { byte[] v; return d.TryGetValue(t, out v) ? S(v, 0, v.Length) : ""; } static int N(Dictionary<uint, byte[]> d, uint t) { byte[] v; return d.TryGetValue(t, out v) ? v[0] | v[1] << 8 : 0; }
            void Send(byte id, MemoryStream c, byte[] data, int at) { MemoryStream f = new MemoryStream(); El(f, 0, BitConverter.GetBytes((int)c.Length)); c.WriteTo(f); byte[] a = f.ToArray(); MemoryStream o = new MemoryStream(); for (int part = 0; part < 2; part++) { byte[] b = part == 0 ? a : data; if (b == null) break; int p = part == 0 ? 0 : at; do { int k = Math.Min(b.Length - p, max - 6); o.WriteByte(4); o.WriteByte(0); Be(o, k + 6, 4); Be(o, k + 2, 4); o.WriteByte(id); o.WriteByte((byte)((part == 0 ? 1 : 0) | (p + k == b.Length ? 2 : 0))); o.Write(b, p, k); p += k; } while (p < b.Length); } byte[] all = o.ToArray(); for (int p = 0; p < all.Length; ) p += s.Send(all, p, all.Length - p, SocketFlags.None); }
            void Reply(byte id, Dictionary<uint, byte[]> q, int status, byte[] data, int left, int good, int bad) { MemoryStream c = new MemoryStream(); El(c, 2, q[2]); El(c, 0x100, U(N(q, 0x100) | 0x8000)); El(c, 0x120, q[0x110]); El(c, 0x800, U(data != null ? 1 : 0x101)); El(c, 0x900, U(status)); if (good >= 0) { El(c, 0x1020, U(left)); El(c, 0x1021, U(good)); El(c, 0x1022, U(bad)); El(c, 0x1023, U(0)); } Send(id, c, data, 0); }
            readonly Queue<byte[]> parts = new Queue<byte[]>();
            // One whole message
            bool Msg(out byte id, out Dictionary<uint, byte[]> c, out byte[] data)
            {
                id = 0; c = null; data = null; MemoryStream a = new MemoryStream(), b = new MemoryStream(); while (true)
                {
                    byte[] p; byte t = Pdu(out p); if (t == 5) { Put(6, new byte[4]); return false; } if (t != 4) return false;
                    for (int at = 0; at < p.Length; ) { int k = p[at] << 24 | p[at + 1] << 16 | p[at + 2] << 8 | p[at + 3]; id = p[at + 4]; byte f = p[at + 5]; ((f & 1) == 1 ? a : b).Write(p, at + 6, k - 2); at += 4 + k; if ((f & 2) == 0) continue; if ((f & 1) == 1) { c = Parse(a.ToArray()); if (N(c, 0x800) == 0x101) return true; } else { data = b.ToArray(); return true; } }
                }
            }
            bool Hello()
            {
                byte[] b; if (Pdu(out b) != 1) return false; Interlocked.Increment(ref P.Assocs); from = S(b, 20, 16); string to = S(b, 4, 16); if (to != P.Me) { Put(3, new byte[] { 0, 1, 1, 7 }); return false; } if (("," + P.Knows + ",").IndexOf("," + from + ",") < 0) { Put(3, new byte[] { 0, 1, 1, 3 }); return false; }
                MemoryStream o = new MemoryStream(); o.Write(b, 0, 68); HashSet<string> roles = new HashSet<string>(); MemoryStream u = new MemoryStream(); for (int p = 68; p < b.Length; ) { int k = b[p + 2] << 8 | b[p + 3]; if (b[p] == 0x10) o.Write(b, p, 4 + k); if (b[p] == 0x50) for (int q = p + 4; q < p + 4 + k; ) { int n = b[q + 2] << 8 | b[q + 3]; if (b[q] == 0x51) { max = b[q + 4] << 24 | b[q + 5] << 16 | b[q + 6] << 8 | b[q + 7]; if (max == 0 || max > 131072) max = 131072; } if (b[q] == 0x54) { int m = b[q + 4] << 8 | b[q + 5]; if (b[q + 7 + m] == 1) roles.Add(S(b, q + 6, m)); u.Write(b, q, 4 + n); } q += 4 + n; } p += 4 + k; }
                for (int p = 68; p < b.Length; ) { int k = b[p + 2] << 8 | b[p + 3]; if (b[p] == 0x20) { byte id = b[p + 4]; int q = p + 8, n = b[q + 2] << 8 | b[q + 3]; cls[id] = S(b, q + 4, n); q += 4 + n; n = b[q + 2] << 8 | b[q + 3]; ts[id] = S(b, q + 4, n); bool ok = cls[id] == "1.2.840.10008.5.1.4.1.2.2.1" || cls[id] == "1.2.840.10008.5.1.4.1.2.2.2" && !P.NoMove || cls[id] == "1.2.840.10008.5.1.4.1.2.2.3" && !P.NoGet || roles.Contains(cls[id]); if (!ok) cls[id] = ""; o.WriteByte(0x21); o.WriteByte(0); Be(o, 8 + n, 2); o.Write(new byte[] { id, 0, (byte)(ok ? 0 : 3), 0 }, 0, 4); o.Write(b, q, 4 + n); } p += 4 + k; }
                byte[] r = u.ToArray(); o.WriteByte(0x50); o.WriteByte(0); Be(o, 8 + r.Length, 2); o.WriteByte(0x51); o.WriteByte(0); Be(o, 4, 2); Be(o, 131072, 4); o.Write(r, 0, r.Length); Put(2, o.ToArray()); return true;
            }
            public void Run() { if (!Hello()) return; byte id; Dictionary<uint, byte[]> c; byte[] d; while (Msg(out id, out c, out d)) { if (N(c, 0x100) == 0xFFF) continue; Dictionary<uint, byte[]> q = Parse(d ?? new byte[0]); switch (N(c, 0x100)) { case 0x20: Find(id, c, q); break; case 0x21: Move(id, c, q); break; case 0x10: GetAll(id, c, q); break; } } }
            static bool In(string v, string range) { if (range.Length == 0 || range == "*") return true; int i = range.IndexOf('-'); if (i < 0) return v == range; string a = range.Substring(0, i), b = range.Substring(i + 1); return v.Length > 0 && string.CompareOrdinal(v, a) >= 0 && (b.Length == 0 || string.CompareOrdinal(v, b) <= 0); }
            void Find(byte id, Dictionary<uint, byte[]> c, Dictionary<uint, byte[]> q)
            {
                Interlocked.Increment(ref P.Finds); if (P.DelayMs > 0) Thread.Sleep(P.DelayMs); while (P.HangFind && P.On) Thread.Sleep(20); string lv = V(q, 0x00080052), st = V(q, 0x0020000D), se = V(q, 0x0020000E), so = V(q, 0x00080018), da = V(q, 0x00080020), ti = V(q, 0x00080030); int n = 0; List<List<Img>> all; lock (P.Studies) all = P.Studies.Where(delegate(KeyValuePair<string, List<Img>> x) { return st.Length == 0 || x.Key == st; }).Select(delegate(KeyValuePair<string, List<Img>> x) { return P.Told(x.Value); }).ToList(); if (P.NoDates) da = ti = ""; List<byte[]> rows = new List<byte[]>();
                foreach (List<Img> im in all)
                {
                    if (lv == "STUDY") { if (!In(im[0].Date, da) || !In(im[0].Time, ti)) continue; MemoryStream m = new MemoryStream(); El(m, 0x00080020, T(im[0].Date)); El(m, 0x00080052, T("STUDY ")); El(m, 0x00080061, T(im[0].Mod)); El(m, 0x0020000D, T(im[0].Study)); if (!P.NoCounts) El(m, 0x00201208, T(im.Count.ToString())); rows.Add(m.ToArray()); }
                    if (lv == "SERIES") foreach (IGrouping<string, Img> g in im.GroupBy(delegate(Img i) { return i.Series; })) { MemoryStream m = new MemoryStream(); El(m, 0x0020000D, T(im[0].Study)); El(m, 0x0020000E, T(g.Key)); if (!P.NoCounts) El(m, 0x00201209, T(g.Count().ToString())); rows.Add(m.ToArray()); }
                    if (lv == "IMAGE" && !P.NoLists) foreach (Img i in im) if ((se.Length == 0 || i.Series == se) && (so.Length == 0 || so.Split('\\').Contains(i.Sop))) { MemoryStream m = new MemoryStream(); El(m, 0x00080016, T(i.Cls)); El(m, 0x00080018, T(i.Sop)); El(m, 0x0020000D, T(i.Study)); El(m, 0x0020000E, T(i.Series)); rows.Add(m.ToArray()); }
                }
                int limit = lv == "IMAGE" ? P.ImageLimit : (lv == "STUDY" ? P.Limit : 0); foreach (byte[] r in rows) { if (limit > 0 && n >= limit) break; n++; Reply(id, c, 0xFF00, r, 0, -1, 0); } Reply(id, c, limit > 0 && rows.Count > n && P.Says ? 0xA700 : 0, null, 0, -1, 0);
            }
            List<Img> Pick(Dictionary<uint, byte[]> q) { string st = V(q, 0x0020000D), se = V(q, 0x0020000E); string[] so = V(q, 0x00080018).Split('\\'); List<Img> l; lock (P.Studies) if (!P.Studies.TryGetValue(st, out l)) return new List<Img>(); return l.FindAll(delegate(Img i) { return (se.Length == 0 || i.Series == se) && (so[0].Length == 0 || so.Contains(i.Sop)); }); }
            void Count(Img i) { Interlocked.Increment(ref P.SentN); P.SentOf.AddOrUpdate(i.Sop, 1, delegate(string k, int n) { return n + 1; }); }
            bool Cut() { return P.CutEvery > 0 && (P.SentN + 1) % P.CutEvery == 0; }
            void Move(byte id, Dictionary<uint, byte[]> c, Dictionary<uint, byte[]> q)
            {
                Interlocked.Increment(ref P.Moves); if (V(c, 0x600) != P.MoveTo) { Reply(id, c, 0xA801, null, 0, -1, 0); return; } List<Img> l = Pick(q); int good = 0, bad = 0; List<string> pairs = l.Select(delegate(Img i) { return i.Cls + "|" + i.Ts; }).Distinct().ToList(); Assoc a = null;
                try { a = new Assoc(P.MoveHost, P.MovePort, false, "", P.SendAs, P.MoveTo, pairs, 15000); } catch (Exception e) { P.LastError = e.Message; }
                foreach (Img i in l)
                {
                    if (P.DelayMs > 0) Thread.Sleep(P.DelayMs); if (a == null || P.Missing.Contains(i.Sop)) { bad++; Reply(id, c, 0xFF00, null, l.Count - good - bad, good, bad); continue; }
                    if (Cut()) { Interlocked.Increment(ref P.SentN); Interlocked.Increment(ref P.Cuts); a.Kill(); try { a = new Assoc(P.MoveHost, P.MovePort, false, "", P.SendAs, P.MoveTo, pairs, 15000); } catch (Exception) { a = null; } bad++; if (P.Cuts % 2 == 0) { if (a != null) a.Dispose(); throw new IOException("cut on purpose"); } continue; }
                    Loaded d = new Loaded(); try { byte[] ub = Encoding.ASCII.GetBytes(i.Sop); Key k = Key.New(); k.Add(ub, 0, ub.Length); d.Read(i.Path, k); if (d.Error.Length > 0) throw new IOException(d.Error); a.Store(d); int re; string why; int st = a.Stored(out re, out why); if (st == 0) { good++; Count(i); } else { bad++; P.LastError = why; } } catch (Exception e) { bad++; P.LastError = e.Message; a.Dispose(); try { a = new Assoc(P.MoveHost, P.MovePort, false, "", P.SendAs, P.MoveTo, pairs, 15000); } catch (Exception) { a = null; } } finally { d.Free(); }
                    Reply(id, c, 0xFF00, null, l.Count - good - bad, good, bad);
                }
                if (a != null) a.Release(); if (P.LoseAnswer) { while (P.On && P.LoseAnswer) Thread.Sleep(20); return; } Reply(id, c, bad > 0 ? (good > 0 ? 0xB000 : 0xA702) : 0, null, 0, good, bad);
            }
            void GetAll(byte id, Dictionary<uint, byte[]> c, Dictionary<uint, byte[]> q)
            {
                Interlocked.Increment(ref P.Gets); List<Img> l = Pick(q); int good = 0, bad = 0; ushort num = 100;
                foreach (Img i in l)
                {
                    if (P.DelayMs > 0) Thread.Sleep(P.DelayMs); int k = 0; for (int x = 1; x < 256; x += 2) if (cls[x] == i.Cls && ts[x] == i.Ts) k = x; if (k == 0 || P.Missing.Contains(i.Sop)) { bad++; continue; } byte[] f = File.ReadAllBytes(i.Path); MemoryStream m = new MemoryStream(); El(m, 2, T(i.Cls)); El(m, 0x100, U(1)); El(m, 0x110, U(++num)); El(m, 0x700, U(0)); El(m, 0x800, U(1)); El(m, 0x1000, T(i.Sop));
                    if (Cut()) { Interlocked.Increment(ref P.SentN); Interlocked.Increment(ref P.Cuts); byte[] half = new byte[Math.Max(i.Start + 2, f.Length / 2 & ~1)]; Buffer.BlockCopy(f, 0, half, 0, half.Length); max = 4096; MemoryStream z = new MemoryStream(); El(z, 0, BitConverter.GetBytes((int)m.Length)); m.WriteTo(z); byte[] cm = z.ToArray(); MemoryStream o = new MemoryStream(); o.WriteByte(4); o.WriteByte(0); Be(o, cm.Length + 6, 4); Be(o, cm.Length + 2, 4); o.WriteByte((byte)k); o.WriteByte(3); o.Write(cm, 0, cm.Length); int n = Math.Min(3000, half.Length - i.Start); o.WriteByte(4); o.WriteByte(0); Be(o, n + 6, 4); Be(o, n + 2, 4); o.WriteByte((byte)k); o.WriteByte(0); o.Write(half, i.Start, n); s.Send(o.ToArray()); throw new IOException("cut on purpose"); }
                    Send((byte)k, m, f, i.Start); byte rid; Dictionary<uint, byte[]> r; byte[] d; do { if (!Msg(out rid, out r, out d)) throw new IOException("closed"); } while (N(r, 0x100) != 0x8001); if (N(r, 0x900) == 0) { good++; Count(i); } else bad++; if (good % 5 == 0) Reply(id, c, 0xFF00, null, l.Count - good - bad, good, bad);
                }
                if (P.LoseAnswer) { while (P.On && P.LoseAnswer) Thread.Sleep(20); return; } Reply(id, c, bad > 0 ? (good > 0 ? 0xB000 : 0xA702) : 0, null, 0, good, bad);
            }
        }
    }

    // Things that the tests need in C#: what is in two folders, and a stop at a certain step
    public static class CloneTest
    {
        public static string Sum(string p) { using (System.Security.Cryptography.SHA256 h = System.Security.Cryptography.SHA256.Create()) using (FileStream f = new FileStream(Win.Lp(p).Length > 250 ? Win.Lp(p) : p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) return BitConverter.ToString(h.ComputeHash(f)); }
        static void Walk(string d, string rel, List<string> o) { Win.List(d, delegate(FindData x) { string r = rel.Length == 0 ? x.Name : rel + "\\" + x.Name; if ((x.Attr & 16) != 0) Walk(Win.Join(d, x.Name), r, o); else o.Add(r); }); }
        public static List<string> Files(string d) { List<string> o = new List<string>(); if (Win.Exists(d)) Walk(d, "", o); o.Sort(StringComparer.Ordinal); return o; }
        static byte[] All(string p) { int e; using (SafeFileHandle h = Win.OpenRead(p, out e)) { if (h.IsInvalid) throw new IOException(Win.Text(e)); byte[] b = new byte[Win.Size(h)]; Win.Read(h, b, 0, b.Length); return b; } }
        // Everything about a folder: names, sizes, times, attributes and contents
        public static string Snap(string d) { Key k = Key.New(); int n = 0; foreach (string r in Files(d)) { string p = Win.Join(d, r); Info i; Fs.Stat(p, out i); k.Add(r); k.Add(i.Size + "|" + i.Written + "|" + i.Attr); byte[] b = All(p); k.Add(b, 0, b.Length); n++; } return n + " " + k; }
        // "" when b has exactly the files of a with the same contents
        public static string Compare(string a, string b) { HashSet<string> x = new HashSet<string>(Files(a)), y = new HashSet<string>(Files(b)); int gone = 0, more = 0, wrong = 0; string one = ""; foreach (string r in x) { if (!y.Remove(r)) { gone++; one = r; continue; } if (!All(Win.Join(a, r)).SequenceEqual(All(Win.Join(b, r)))) { wrong++; one = r; } } more = y.Count; foreach (string r in y) one = r; return (gone > 0 ? gone + " missing " : "") + (more > 0 ? more + " extra " : "") + (wrong > 0 ? wrong + " wrong " : "") + one; }
        public static void Write(string p, byte[] b) { Win.MakeDir(Win.Parent(p)); int e; using (SafeFileHandle h = Win.OpenNew(p, out e)) { if (h.IsInvalid) throw new IOException(Win.Text(e) + ": " + p); Win.Write(h, b, 0, b.Length); } }
        // The process ends in the middle of its work, exactly like when the power goes for the program
        public static void Die(string step, int after) { int n = 0; CloneHooks.At = delegate(string s) { if (s == step && Interlocked.Increment(ref n) == after) System.Diagnostics.Process.GetCurrentProcess().Kill(); }; }
        // Small random files, quickly
        public static void Many(string root, int count, int perDir, int size) { int next = -1, seed = 0; Thread[] t = new Thread[8]; for (int i = 0; i < t.Length; i++) { t[i] = new Thread(delegate() { Random r = new Random(Interlocked.Increment(ref seed) * 7919 + 1); int k; byte[] b = new byte[size]; while ((k = Interlocked.Increment(ref next)) < count) { r.NextBytes(b); BitConverter.GetBytes(k).CopyTo(b, 0); Write(Path.Combine(root, "d" + (k / perDir).ToString("d5"), "f" + k.ToString("d8")), b); } }); t[i].Start(); } foreach (Thread x in t) x.Join(); }
        // Changes a file again and again while it is read
        public sealed class Off : IDisposable { public void Dispose() { CloneHooks.At = null; } } public static Off Restless(string p) { CloneHooks.At = delegate(string s) { if (s != "fetch") return; lock (p) using (FileStream f = new FileStream(p, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) f.WriteByte(65); }; return new Off(); }
        // A list with this many files that do not exist, to measure memory
        public static void BigList(Clone c, long n) { long left = n; using (Clone.Writer w = new Clone.Writer(c)) { int d = 0; while (left > 0) { Pen p = w.Begin(); long k = 0, b = 0; while (k < 8000 && left > 0) { p.Byte(1); p.Str("archive\\" + (d / 1000).ToString("d5") + "\\" + d.ToString("d8")); d++; for (int i = 0; i < 100 && left > 0; i++, left--, k++) { p.Byte(2); p.Str("IM" + left.ToString("d9") + ".dcm"); p.Var(500000); p.Long((ulong)left); b += 500000; } } w.Put(p, k, b, k); } w.Flush(); } c.SaveList(1, 0, 0, new List<string>()); }
        public static int KnownCount(Clone c) { return c.Known().Count; }
        public static void Status(Clone c, int files, int batches) { for (int b = 0; b < batches; b++) { CloneBatch x = c.New(c.Next, c.Next + files, null, files, files * 500000L); int k = 0; foreach (CloneItem i in c.Read(x)) { CFile f = new CFile(); f.N = k++; f.Item = i.Nr; f.Rel = i.Rel; f.Size = i.Size; f.Time = i.Time; f.Sop = "1.2.826.0.1.3680043.8.498." + (b * (long)files + k).ToString("d12"); f.Sum.A = (ulong)k; f.Sum.B = 1; Clone.Fetched(x, f); Clone.Mark(x, f, 'U', i.Rel, new Key()); Clone.Mark(x, f, 'V', "", new Key()); Clone.Mark(x, f, 'R', "", new Key()); if (k % 20000 == 0) c.Sure(x); } if (b < batches - 2) { x.Phase = Phase.Done; c.Save(x); c.Sure(x); c.Close(x); } else { x.Phase = Phase.Rest; c.Save(x); c.Sure(x); } } }
        public static int SopCount(Clone c) { c.LoadSops(); return c.Sops.Count; }
    }
}
