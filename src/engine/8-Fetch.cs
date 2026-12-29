namespace Dm
{
    // Asks a PACS or a modality what it has and fetches it. The server is only asked: nothing here can send, change or delete anything in it.
    // C-FIND for studies, series and images, C-GET, C-MOVE with an own receiver, and the receiver alone.

    // The server images are fetched from
    public sealed class Source
    {
        public string Host = "", Called = "", Calling = "", Thumb = "", Bind = "", Also = ""; public int Port = 104, Listen = 11112, Timeout = 60, Connections = 4; public bool Tls;
        public bool Get;   // true: C-GET, the images come on the same connection. false: C-MOVE, the server connects to this computer
        // Bind: only listen on this address of the computer, "" = all. Also: other servers the images may come from, as "AE title|address" with ; between
        public string Name { get { return Called + " (" + Host + ":" + Port + ")"; } }
    }
    public sealed class PacsStudy { public string Uid = "", Date = "", Modality = "", Time = "", PatientId = "", Patient = "", Accession = "", Text = "", Clinic = "", Station = ""; public int Images; }   // Images: 0 = the server does not say
    public sealed class Picture { public string Sop = "", Cls = "", Series = "", Number = "", Rows = "", Columns = "", Frames = ""; internal bool Twin; }   // the last four only when Fetcher.More is on. Twin: the study has the same ID in another series too
    // One image that is safely on the disk
    public sealed class Got { public string Sop = "", Ts = "", Study = "", Path = ""; public long Size, Time; public Key Sum; }
    // The server cannot be reached or does not talk. It says nothing about the images
    public sealed class ServerAway : Exception { public ServerAway(string m, Exception e) : base(m, e) { } }

    // Speed limit: images per second, GB per day and the hours that are allowed
    public sealed class FetchPace
    {
        public double PerSecond, GbDay; public long DayBytes; public DateTime Day = DateTime.Today; public Func<DateTime, bool> Open; public volatile string Why = ""; DateTime next = Mono.Now; readonly object gate = new object();
        // What another part of the program has sent to the same PACS
        public void Add(long bytes) { lock (gate) if (Day == DateTime.Today) DayBytes += bytes; }
        public bool Shut { get { Func<DateTime, bool> o = Open; return o != null && !o(DateTime.UtcNow); } }
        string Now(bool take, long bytes)
        {
            lock (gate)
            {
                if (Day != DateTime.Today) { Day = DateTime.Today; DayBytes = 0; } if (Shut) return "Outside the hours that are set under Speed. Continues by itself."; if (GbDay > 0 && DayBytes >= GbDay * 1e9) return "The limit of " + GbDay.ToString("0.#", CultureInfo.InvariantCulture) + " GB per day is reached. Continues tomorrow.";
                if (PerSecond > 0) { DateTime n = Mono.Now; if (next > n) return "."; if (take) next = (n - next).TotalSeconds > 1 ? n.AddSeconds(1 / PerSecond) : next.AddSeconds(1 / PerSecond); } if (take) DayBytes += bytes; return "";
            }
        }
        // Waits until one more file is allowed. False = stopped
        public bool Take(long bytes, Func<bool> stop) { bool said = false; try { while (true) { string w = Now(true, bytes); if (w.Length == 0) return true; if (w.Length > 1) { Why = w; said = true; } if (stop()) return false; Thread.Sleep(w.Length > 1 ? 200 : 2); } } finally { if (said) Why = ""; } }
    }

    // A checksum of 128 bits that costs almost nothing beside the disk. Add: every part but the last is a multiple of 8 bytes
    sealed class Summer
    {
        public const int Block = 1 << 20; ulong a, b; long n; readonly long[] w = new long[Block / 8]; public Summer() { Clear(); } public void Clear() { a = 14695981039346656037UL; b = 0x9E3779B97F4A7C15UL; n = 0; }
        public void Add(byte[] d, int count) { if (count == 0) return; int k = (count + 7) / 8; w[k - 1] = 0; Buffer.BlockCopy(d, 0, w, 0, count); Mix(k, count); }
        public void Add(IntPtr d, int count) { if (count == 0) return; int k = (count + 7) / 8; for (int i = count; i % 8 != 0; i++) Marshal.WriteByte(d, i, 0); Marshal.Copy(d, w, 0, k); Mix(k, count); }
        void Mix(int k, int count) { ulong x = a, y = b; long[] v = w; for (int i = 0; i < k && i < v.Length; i++) { ulong c = (ulong)v[i]; x = (x ^ c) * 0xD6E8FEB86659FD93UL; x ^= x >> 32; y = (y + c) * 0x9FB21C651E98DF25UL; y ^= y >> 29; } a = x; b = y; n += count; }
        public Key End() { Key k; k.A = a ^ (ulong)n; k.B = b + (ulong)n * 0x9E3779B97F4A7C15UL; if (k.A == 0 && k.B == 0) k.A = 1; return k; }
    }

    // One message: the command part
    sealed class Msg { public byte Ctx; public int Field, Num, Re, Status = -1, Left = -1, Good = -1, Bad = -1, Warn = -1; public bool Data; public string Cls = "", Sop = "", Text = ""; }
    delegate void Bytes(byte[] b, int at, int n);

    // One DICOM connection in either direction
    sealed class DicomLine : IDisposable
    {
        public const string FindUid = "1.2.840.10008.5.1.4.1.2.2.1", MoveUid = "1.2.840.10008.5.1.4.1.2.2.2", GetUid = "1.2.840.10008.5.1.4.1.2.2.3", EchoUid = "1.2.840.10008.1.1", Plain = "1.2.840.10008.1.2", Impl = "1.2.826.0.1.3680043.10.1457.1", ImplName = "DICOMMIGRATOR1"; const int Largest = 256 * 1024;
        Socket s; Stream tls; readonly byte[] ib = new byte[256 * 1024], h = new byte[6]; int ip, il, pdu, pdv; byte id, flag; int max = 16384; ushort num; readonly object put = new object(); readonly string[] cls = new string[256], ts = new string[256]; readonly Dictionary<string, byte> byCls = new Dictionary<string, byte>(StringComparer.Ordinal);
        public string Calling = "", Called = "", Mine = "", Kinds = ""; public IPAddress Peer; public bool Broken; public DateTime Used = Mono.Now;
        static void Be(MemoryStream m, int v, int n) { for (int i = n - 1; i >= 0; i--) m.WriteByte((byte)(v >> 8 * i)); } static byte[] A(string t) { return Encoding.ASCII.GetBytes(t); }
        static void Item(MemoryStream m, int type, byte[] v) { m.WriteByte((byte)type); m.WriteByte(0); Be(m, v.Length, 2); m.Write(v, 0, v.Length); }
        static string Ae(byte[] b, int at) { return Encoding.ASCII.GetString(b, at, 16).Trim(' ', '\0'); } static byte[] Ae(string t) { return A(t.PadRight(16).Substring(0, 16)); }
        static string Uid(byte[] b, int at, int n) { return Encoding.ASCII.GetString(b, at, n).Trim('\0', ' '); }

        public static IPAddress[] Look(string host, int ms) { IPAddress one; if (IPAddress.TryParse(host, out one)) return new IPAddress[] { one }; IAsyncResult r = Dns.BeginGetHostAddresses(host, null, null); if (!r.AsyncWaitHandle.WaitOne(ms)) throw new IOException("The address " + host + " could not be looked up in time"); return Dns.EndGetHostAddresses(r); }
        static Socket Open(string host, int port, int ms)
        {
            Exception last = null; IPAddress[] all = Look(host, ms); foreach (IPAddress a in all)
            {
                Socket x = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp); try { IAsyncResult r = x.BeginConnect(a, port, null, null); if (!r.AsyncWaitHandle.WaitOne(ms / all.Length)) { x.Close(); last = new IOException("No answer from " + host + ":" + port); continue; } x.EndConnect(r); return x; } catch (SocketException e) { x.Close(); last = e; }
            }
            throw last ?? new IOException("No answer from " + host + ":" + port);
        }
        // Connects. ctx: the kind and then the forms, one for each line. take: kinds that the server sends to us (C-GET)
        public DicomLine(Source w, List<string[]> ctx, ICollection<string> take)
        {
            s = Open(w.Host, w.Port, Math.Min(10000, w.Timeout * 1000));
            try
            {
                s.NoDelay = true; s.ReceiveBufferSize = 4 << 20; s.SendTimeout = s.ReceiveTimeout = w.Timeout * 1000; Mine = ((IPEndPoint)s.LocalEndPoint).Address.ToString(); Peer = ((IPEndPoint)s.RemoteEndPoint).Address;
                if (w.Tls) { SslStream x = new SslStream(new NetworkStream(s), false, delegate(object o, X509Certificate c, X509Chain ch, SslPolicyErrors er) { return er == SslPolicyErrors.None || (c != null && w.Thumb.Length > 0 && string.Equals(c.GetCertHashString(), w.Thumb.Replace(" ", "").Replace(":", ""), StringComparison.OrdinalIgnoreCase)); }); tls = x; x.AuthenticateAsClient(w.Host, null, System.Security.Authentication.SslProtocols.Tls12, false); }
                MemoryStream v = new MemoryStream(); Be(v, 1, 2); Be(v, 0, 2); v.Write(Ae(w.Called), 0, 16); v.Write(Ae(w.Calling), 0, 16); v.Write(new byte[32], 0, 32); Item(v, 0x10, A("1.2.840.10008.3.1.1.1")); int n = 1; string[] asked = new string[256];
                foreach (string[] c in ctx) { if (n > 255) break; MemoryStream p = new MemoryStream(); p.WriteByte((byte)n); Be(p, 0, 3); Item(p, 0x30, A(c[0])); for (int i = 1; i < c.Length; i++) Item(p, 0x40, A(c[i])); Item(v, 0x20, p.ToArray()); asked[n] = c[0]; n += 2; }
                MemoryStream u = new MemoryStream(); MemoryStream q = new MemoryStream(); Be(q, Largest, 4); Item(u, 0x51, q.ToArray()); Item(u, 0x52, A(Impl)); if (take != null) foreach (string c in take) { q = new MemoryStream(); Be(q, c.Length, 2); q.Write(A(c), 0, c.Length); q.WriteByte(0); q.WriteByte(1); Item(u, 0x54, q.ToArray()); } Item(u, 0x55, A(ImplName)); Item(v, 0x50, u.ToArray());
                Pdu(1, v.ToArray()); byte t; byte[] b; try { t = Whole(out b); } catch (IOException e) { throw new IOException(Sender.TimedOut(e) ? "The port answers, but not with DICOM" : "The server closed the connection before the conversation began", e); }
                if (t == 3 && b.Length >= 4) { int src = b[2], r = b[3]; if (src == 3) throw new Rejected("The server is busy", false, "busy"); throw new Rejected(src == 1 && r == 3 ? "The server does not know the AE title " + w.Calling + ". IT must add it to the server, with permission to search and fetch" : (src == 1 && r == 7 ? "The server does not accept the AE title " + w.Called + ". Check the AE title of the server" : "The server refused the connection. IT can see the reason in the log of the server"), b[1] == 1, src == 1 && r == 3 ? "calling" : (src == 1 && r == 7 ? "called" : "refused")); }
                if (t != 2) throw new IOException("The port answers, but not with DICOM");
                Items(b, delegate(int type, int at, int len) { if (type == 0x21 && len >= 4 && b[at + 2] == 0 && asked[b[at]] != null) { byte k = b[at]; cls[k] = asked[k]; if (len > 8) ts[k] = Uid(b, at + 8, b[at + 6] << 8 | b[at + 7]); if (!byCls.ContainsKey(cls[k])) byCls[cls[k]] = k; } else if (type == 0x51 && len == 4) Limit(b, at); });
            }
            catch { Dispose(); throw; }
        }
        void Limit(byte[] b, int at) { long m = (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]); max = m == 0 ? 65536 : (int)Math.Max(1024, Math.Min(65536, m)); }
        // Goes through the parts of the first message in either direction, also the ones inside the user information
        static void Items(byte[] b, Action<int, int, int> on) { Items(b, 68, b.Length, on); }
        static void Items(byte[] b, int p, int end, Action<int, int, int> on) { while (p + 4 <= end) { int len = b[p + 2] << 8 | b[p + 3]; if (p + 4 + len > end) return; if (b[p] == 0x50) Items(b, p + 4, p + 4 + len, on); else on(b[p], p + 4, len); p += 4 + len; } }

        // The other direction: somebody connects to us
        public DicomLine(Socket s, int timeoutMs) { this.s = s; s.NoDelay = true; s.ReceiveBufferSize = 4 << 20; s.SendTimeout = s.ReceiveTimeout = timeoutMs; Peer = ((IPEndPoint)s.RemoteEndPoint).Address; }
        // may: 0 = welcome, 3 = unknown AE title, 7 = not our AE title. known: forms that can be saved. False = refused
        public bool Welcome(Func<string, string, int> may)
        {
            byte[] b; if (Whole(out b) != 1 || b.Length < 68) return false; Called = Ae(b, 4); Calling = Ae(b, 20); int no = may(Calling, Called); if (no != 0) { Pdu(3, new byte[] { 0, 1, 1, (byte)no }); return false; }
            MemoryStream v = new MemoryStream(); v.Write(b, 0, 68); Item(v, 0x10, A("1.2.840.10008.3.1.1.1")); List<byte[]> roles = new List<byte[]>();
            Items(b, delegate(int type, int at, int len)
            {
                if (type == 0x51 && len == 4) Limit(b, at); if (type != 0x20 || len < 8) return; byte k = b[at]; string c = "", t = ""; int p = at + 4, end = at + len; while (p + 4 <= end) { int l = b[p + 2] << 8 | b[p + 3]; if (p + 4 + l > end) break; string x = Uid(b, p + 4, l); if (b[p] == 0x30) c = x; else if (b[p] == 0x40 && (t.Length == 0 || t == Plain && x == Assoc.ExplicitVr)) t = x; p += 4 + l; }
                // Every kind of image is taken, also those that are newer than this program. The first form is the one the sender prefers
                bool ok = t.Length > 0 && (c == EchoUid || c.StartsWith("1.2.840.10008.5.1.4.1.1.", StringComparison.Ordinal) || !c.StartsWith("1.2.840.10008.", StringComparison.Ordinal) && c.Length > 0); if (ok) { cls[k] = c; ts[k] = t; }
                MemoryStream a = new MemoryStream(); a.WriteByte(k); a.WriteByte(0); a.WriteByte((byte)(ok ? 0 : 3)); a.WriteByte(0); Item(a, 0x40, A(t.Length > 0 ? t : Plain)); Item(v, 0x21, a.ToArray());
            });
            MemoryStream u = new MemoryStream(), q = new MemoryStream(); Be(q, Largest, 4); Item(u, 0x51, q.ToArray()); Item(u, 0x52, A(Impl)); Item(u, 0x55, A(ImplName)); Item(v, 0x50, u.ToArray()); Pdu(2, v.ToArray()); return true;
        }
        public bool Can(string c) { return byCls.ContainsKey(c); } public string Ts(byte ctx) { return ts[ctx] ?? ""; }

        // ---- bytes
        void Raw(byte[] b, int n) { if (tls != null) { tls.Write(b, 0, n); tls.Flush(); } else for (int at = 0; at < n; ) at += s.Send(b, at, n - at, SocketFlags.None); }
        void Pdu(int type, byte[] v) { MemoryStream m = new MemoryStream(); m.WriteByte((byte)type); m.WriteByte(0); Be(m, v.Length, 4); m.Write(v, 0, v.Length); byte[] b = m.ToArray(); lock (put) Raw(b, b.Length); }
        void Fill() { ip = il = 0; int k = tls != null ? tls.Read(ib, 0, ib.Length) : s.Receive(ib); if (k <= 0) throw new IOException("The connection was closed"); il = k; Used = Mono.Now; }
        void Take(byte[] b, int at, int n) { while (n > 0) { if (ip == il) Fill(); int k = Math.Min(n, il - ip); Buffer.BlockCopy(ib, ip, b, at, k); ip += k; at += k; n -= k; } }
        int Header() { Take(h, 0, 6); long n = (uint)(h[2] << 24 | h[3] << 16 | h[4] << 8 | h[5]); if (n > 64 << 20) throw new IOException("The answer is not DICOM"); return (int)n; }
        byte Whole(out byte[] b) { int n = Header(); byte t = h[0]; if (t < 1 || t > 7 || n > 4 << 20) throw new IOException("The answer is not DICOM"); b = new byte[n]; Take(b, 0, n); return t; }
        // Something can be read without waiting longer than this. With encryption it is not known, so the answer is yes
        public bool Ready(int ms) { return ip < il || pdu > 0 || tls != null || s.Poll(ms * 1000, SelectMode.SelectRead); }
        // The next part of a message. False = the other side said goodbye
        bool Part()
        {
            while (pdu == 0)
            {
                int n = Header(); if (h[0] == 4) { pdu = n; continue; } byte t = h[0]; byte[] x = new byte[Math.Min(n, 1024)]; Take(x, 0, x.Length); if (t == 5) { try { Pdu(6, new byte[4]); } catch (Exception) { } return false; } if (t == 6) return false; throw new IOException(t == 7 ? "The server cancelled the connection" : "The answer is not DICOM");
            }
            Take(h, 0, 6); int l = h[0] << 24 | h[1] << 16 | h[2] << 8 | h[3]; id = h[4]; flag = h[5]; pdv = l - 2; pdu -= 4 + l; if (pdv < 0 || pdu < 0) throw new IOException("The answer is not DICOM"); return true;
        }

        // ---- messages
        static int U2(byte[] b, int p) { return b[p] | b[p + 1] << 8; }
        // Waits for the next command. null = the other side said goodbye
        public Msg Next()
        {
            byte[] c = new byte[512]; int n = 0; while (true) { if (!Part()) return null; if ((flag & 1) == 0) throw new IOException("The answer is not DICOM"); if (c.Length < n + pdv) { if (n + pdv > 1 << 20) throw new IOException("The answer is not DICOM"); Array.Resize(ref c, n + pdv + 512); } Take(c, n, pdv); n += pdv; pdv = 0; if ((flag & 2) != 0) break; }
            Msg m = new Msg(); m.Ctx = id; for (int p = 0; p + 8 <= n; )
            {
                int g = U2(c, p), e = U2(c, p + 2), l = BitConverter.ToInt32(c, p + 4); p += 8; if (l < 0 || p + l > n) throw new IOException("The answer is not DICOM"); int v = l >= 2 ? U2(c, p) : -1;
                if (g == 0) switch (e) { case 0x100: m.Field = v; break; case 0x110: m.Num = v; break; case 0x120: m.Re = v; break; case 0x800: m.Data = v != 0x101; break; case 0x900: m.Status = v; break; case 0x1020: m.Left = v; break; case 0x1021: m.Good = v; break; case 0x1022: m.Bad = v; break; case 0x1023: m.Warn = v; break; case 2: m.Cls = Uid(c, p, l); break; case 0x1000: m.Sop = Uid(c, p, l); break; case 0x902: m.Text = Tags.Latin.GetString(c, p, l).Trim('\0', ' '); break; } p += l;
            }
            return m;
        }
        // The data that belongs to the command that came last
        public void Data(Bytes on) { while (true) { if (!Part() || (flag & 1) != 0) throw new IOException("The connection was closed in the middle of an image"); while (pdv > 0) { if (ip == il) Fill(); int k = Math.Min(pdv, il - ip); if (on != null) on(ib, ip, k); ip += k; pdv -= k; } if ((flag & 2) != 0) return; } }
        static void El(MemoryStream m, uint tag, byte[] v) { m.WriteByte((byte)(tag >> 16)); m.WriteByte((byte)(tag >> 24)); m.WriteByte((byte)tag); m.WriteByte((byte)(tag >> 8)); m.Write(BitConverter.GetBytes(v.Length), 0, 4); m.Write(v, 0, v.Length); }
        static byte[] Text(string t, char pad) { return A(t.Length % 2 == 1 ? t + pad : t); } static byte[] U(int v) { return new byte[] { (byte)v, (byte)(v >> 8) }; }
        void Send(byte ctx, MemoryStream command, byte[] data)
        {
            MemoryStream c = new MemoryStream(), o = new MemoryStream(); El(c, 0, BitConverter.GetBytes((int)command.Length)); command.WriteTo(c); byte[] a = c.ToArray();
            for (int part = 0; part < 2; part++) { byte[] b = part == 0 ? a : data; if (b == null) break; int at = 0; do { int k = Math.Min(b.Length - at, max - 6); o.WriteByte(4); o.WriteByte(0); Be(o, k + 6, 4); Be(o, k + 2, 4); o.WriteByte(ctx); o.WriteByte((byte)((part == 0 ? 1 : 0) | (at + k == b.Length ? 2 : 0))); o.Write(b, at, k); at += k; } while (at < b.Length); }
            byte[] all = o.ToArray(); lock (put) Raw(all, all.Length);
        }
        public static byte[] Keys(SortedDictionary<uint, string> q) { MemoryStream m = new MemoryStream(); foreach (KeyValuePair<uint, string> k in q) El(m, k.Key, Text(k.Value, Tags.Vr(k.Key) == "UI" ? '\0' : ' ')); return m.ToArray(); }
        // Asks something: 0x20 search, 0x21 move, 0x10 get
        public int Ask(string c, int field, string dest, SortedDictionary<uint, string> q)
        {
            byte k; if (!byCls.TryGetValue(c, out k)) throw new DmException(c == FindUid ? "The server does not allow searching from this program" : (c == MoveUid ? "The server does not support C-MOVE. Try C-GET" : "The server does not support C-GET. Try C-MOVE")); if (++num == 0) num = 1;
            MemoryStream m = new MemoryStream(); El(m, 2, Text(c, '\0')); El(m, 0x100, U(field)); El(m, 0x110, U(num)); if (dest != null) El(m, 0x600, Text(dest, ' ')); El(m, 0x700, U(0)); El(m, 0x800, U(1)); Send(k, m, Keys(q)); return num;
        }
        public void Cancel(int asked) { MemoryStream m = new MemoryStream(); El(m, 0x100, U(0xFFF)); El(m, 0x120, U(asked)); El(m, 0x800, U(0x101)); foreach (byte k in byCls.Values) { Send(k, m, null); return; } }
        public void Reply(Msg q, int status, string why)
        {
            MemoryStream m = new MemoryStream(); if (q.Cls.Length > 0) El(m, 2, Text(q.Cls, '\0')); El(m, 0x100, U(q.Field | 0x8000)); El(m, 0x120, U(q.Num)); El(m, 0x800, U(0x101)); El(m, 0x900, U(status)); if (why.Length > 0) { StringBuilder b = new StringBuilder(); foreach (char x in why) if (b.Length < 64) b.Append(x < 32 || x > 126 ? '?' : x); El(m, 0x902, Text(b.ToString(), ' ')); } if (q.Sop.Length > 0) El(m, 0x1000, Text(q.Sop, '\0')); Send(q.Ctx, m, null);
        }
        // Answers to a search are always in the plain form. Sequences are passed over
        public static Dictionary<uint, string> Parse(byte[] b, int n)
        {
            Dictionary<uint, string> r = new Dictionary<uint, string>(); int p = 0; while (p + 8 <= n)
            {
                uint t = (uint)U2(b, p) << 16 | (uint)U2(b, p + 2), l = BitConverter.ToUInt32(b, p + 4); p += 8; if (l == 0xFFFFFFFF) { p = Past(b, p, n, 0); continue; } if (l > n - p) break; if (l <= 65536) r[t] = Tags.Latin.GetString(b, p, (int)l).Trim('\0', ' '); p += (int)l;
            }
            return r;
        }
        static int Past(byte[] b, int p, int n, int deep) { while (p + 8 <= n) { uint t = (uint)U2(b, p) << 16 | (uint)U2(b, p + 2), l = BitConverter.ToUInt32(b, p + 4); p += 8; if (t == 0xFFFEE0DD || t == 0xFFFEE00D) return p; if (l == 0xFFFFFFFF) { if (deep > 50) return n; p = Past(b, p, n, deep + 1); } else if (l > n - p) return n; else p += (int)l; } return n; }
        // Searches. on: false = enough. Returns the last status
        public int Find(SortedDictionary<uint, string> q, Func<Dictionary<uint, string>, bool> on, Func<bool> stop)
        {
            int asked = Ask(FindUid, 0x20, null, q); bool enough = false; MemoryStream d = new MemoryStream();
            while (true) { Msg m = Next(); if (m == null) throw new IOException("The server closed the connection"); d.SetLength(0); if (m.Data) Data(delegate(byte[] b, int at, int n) { if (d.Length + n > 16 << 20) throw new IOException("The answer is not DICOM"); d.Write(b, at, n); }); if (m.Field != 0x8020) continue; if (m.Status != 0xFF00 && m.Status != 0xFF01) return m.Status; if (!enough && (!on(Parse(d.GetBuffer(), (int)d.Length)) || stop())) { enough = true; Cancel(asked); } }
        }
        public void Release() { if (!Broken && s != null) try { s.ReceiveTimeout = 2000; Pdu(5, new byte[4]); byte[] b; Whole(out b); } catch (Exception) { } Dispose(); }
        public void Kill() { Broken = true; Socket x = s; if (x != null) try { x.Close(); } catch (Exception) { } }
        public void Dispose() { if (tls != null) { try { tls.Dispose(); } catch (Exception) { } tls = null; } if (s != null) { try { s.Close(); } catch (Exception) { } } }
    }

    // Writes one image that comes from the network. It has a temporary name until it is complete, checked and on the disk itself
    sealed class Taker : IDisposable
    {
        static readonly ConcurrentBag<byte[]> bufs = new ConcurrentBag<byte[]>(); readonly byte[] b; int n; NewFile f; readonly Summer sum = new Summer(); public string Error = ""; public bool Full; public long Size; readonly string tmp;
        public Taker(string tmp) { this.tmp = tmp; if (!bufs.TryTake(out b)) b = new byte[Summer.Block]; try { f = new NewFile(tmp, 0); } catch (DmException e) { Bad(e); } }
        void Bad(DmException e) { Error = e.Message; Full = e.Message.StartsWith(Win.Text(112), StringComparison.Ordinal); }
        void Out() { if (n == 0 || Error.Length > 0) { n = 0; return; } try { sum.Add(b, n); f.Write(b, n); Size += n; } catch (DmException e) { Bad(e); } n = 0; }
        public void Add(byte[] x, int at, int count) { while (count > 0) { int k = Math.Min(count, b.Length - n); Buffer.BlockCopy(x, at, b, n, k); n += k; at += k; count -= k; if (n == b.Length) Out(); } }
        // The beginning of the file: what kind of image it is and in which form
        public void Top(string cls, string sop, string ts, string from) { byte[] a = TopOf(cls, sop, ts, from); Add(a, 0, a.Length); }
        public static byte[] TopOf(string cls, string sop, string ts, string from)
        {
            MemoryStream g = new MemoryStream(); E(g, 1, "OB", new byte[] { 0, 1 }); E(g, 2, "UI", T(cls, '\0')); E(g, 3, "UI", T(sop, '\0')); E(g, 0x10, "UI", T(ts, '\0')); E(g, 0x12, "UI", T(DicomLine.Impl, '\0')); E(g, 0x13, "SH", T(DicomLine.ImplName, ' ')); if (from.Length > 0) E(g, 0x16, "AE", T(from, ' '));
            MemoryStream m = new MemoryStream(); m.Write(new byte[128], 0, 128); m.Write(Encoding.ASCII.GetBytes("DICM"), 0, 4); E(m, 0, "UL", BitConverter.GetBytes((int)g.Length)); g.WriteTo(m); return m.ToArray();
        }
        static byte[] T(string s, char pad) { return Encoding.ASCII.GetBytes(s.Length % 2 == 1 ? s + pad : s); }
        static void E(MemoryStream m, int el, string vr, byte[] v) { m.WriteByte(2); m.WriteByte(0); m.WriteByte((byte)el); m.WriteByte((byte)(el >> 8)); m.WriteByte((byte)vr[0]); m.WriteByte((byte)vr[1]); if (vr == "OB") { m.WriteByte(0); m.WriteByte(0); m.Write(BitConverter.GetBytes(v.Length), 0, 4); } else { m.WriteByte((byte)v.Length); m.WriteByte((byte)(v.Length >> 8)); } m.Write(v, 0, v.Length); }
        // Everything has come. Reads it again as an image. "" = it is right
        public string Check(Head h, string sop)
        {
            Out(); if (Error.Length > 0) return Error; try { Win.Flush(f.H); Win.Seek(f.H, 0); if (Win.Size(f.H) != Size) return "The file is not complete on the disk"; Kind k = h.Load(f.H); if (k == Kind.Ok) k = h.CheckEnd(f.H); if (k != Kind.Ok) return "The image that came is not complete: " + h.Why; if (h.Str(0x00080018) != sop) return "The image has another ID than the server said"; return ""; } catch (DmException e) { Bad(e); return Error; }
        }
        public Key Sum { get { return sum.End(); } }
        // Gives it its name. False = the name is taken
        public bool Name(string to) { return f.TryName(to, false); } public long Time { get { Info i; return Fs.Get(f.H, out i) ? (long)i.WtHigh << 32 | i.WtLow : 0; } }
        public bool Same(string p) { int e; using (SafeFileHandle o = Win.OpenRead(p, out e)) return !o.IsInvalid && Fs.Equal(f.H, o, new byte[1 << 20]); }
        public void Settle() { Win.Flush(f.H); }
        public void Dispose() { if (f != null) f.Dispose(); f = null; bufs.Add(b); }
    }

    // Takes images from the servers that are expected and from nobody else. Listens only between Start and Dispose, and never changes the firewall
    public sealed class Receiver : IDisposable
    {
        internal delegate string Saver2(DicomLine w, Msg m, string from); readonly string bind, me; readonly int port, wait; readonly List<KeyValuePair<string, IPAddress>> from = new List<KeyValuePair<string, IPAddress>>(); readonly Saver2 save; TcpListener l; readonly List<DicomLine> live = new List<DicomLine>(); volatile bool off;
        public long Came, Refused, Images; public volatile string Last = ""; public readonly ConcurrentQueue<string> Log = new ConcurrentQueue<string>();   // Last: who was refused and why
        internal Receiver(Source s, Saver2 save)
        {
            bind = s.Bind; port = s.Listen; me = s.Calling; wait = s.Timeout * 1000; this.save = save; Allow(s.Called, s.Host); foreach (string x in s.Also.Split(';')) { string[] p = x.Split('|'); if (p.Length == 2 && p[0].Trim().Length > 0) Allow(p[0].Trim(), p[1].Trim()); }
        }
        void Allow(string ae, string host) { foreach (IPAddress a in DicomLine.Look(host, 10000)) from.Add(new KeyValuePair<string, IPAddress>(ae, V4(a))); }
        static IPAddress V4(IPAddress a) { return a.AddressFamily == AddressFamily.InterNetworkV6 && a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a; }
        public void Start()
        {
            try { l = new TcpListener(bind.Length > 0 ? IPAddress.Parse(bind) : IPAddress.Any, port); l.ExclusiveAddressUse = true; l.Start(50); } catch (SocketException e) { l = null; throw new DmException(e.SocketErrorCode == SocketError.AddressAlreadyInUse || e.SocketErrorCode == SocketError.AccessDenied ? "Port " + port + " is used by another program on this computer. Choose another port to receive on, and tell IT" : "This computer cannot receive on port " + port + ": " + e.Message); }
            TcpListener me2 = l; Thread t = new Thread(delegate() { while (!off) { Socket s; try { s = me2.AcceptSocket(); } catch (Exception) { return; } Interlocked.Increment(ref Came); lock (live) if (off || live.Count >= 64) { s.Close(); continue; } Thread w = new Thread(delegate() { Serve(s); }, 512 * 1024); w.IsBackground = true; w.Start(); } }); t.IsBackground = true; t.Start();
        }
        void No(string s) { Interlocked.Increment(ref Refused); if (Last != s) { Last = s; Log.Enqueue("warn|" + s); } }
        void Serve(Socket s)
        {
            DicomLine w = null; try
            {
                w = new DicomLine(s, wait); lock (live) { if (off) return; live.Add(w); } IPAddress a = V4(w.Peer); bool near = false; foreach (KeyValuePair<string, IPAddress> f in from) if (f.Value.Equals(a)) near = true; if (!near) { No("A connection from " + a + " was refused. Images are only taken from " + from[0].Value); return; }
                DicomLine x = w; if (!w.Welcome(delegate(string calling, string called) { if (called != me) { No("The server at " + a + " asked for the AE title " + called + ", but this program is " + me); return 7; } foreach (KeyValuePair<string, IPAddress> f in from) if (f.Key == calling && f.Value.Equals(a)) return 0; No("The server at " + a + " sends the images with the AE title " + calling + ", but " + from[0].Key + " was expected"); return 3; })) return;
                Msg m; while (!off && (m = w.Next()) != null) { if (m.Field == 0x30) { if (m.Data) w.Data(null); w.Reply(m, 0, ""); continue; } if (m.Field != 1) { if (m.Data) w.Data(null); if (m.Field == 0xFFF) continue; w.Reply(m, 0x211, ""); continue; } Interlocked.Increment(ref Images); string e = save(w, m, w.Calling); w.Reply(m, e.Length == 0 ? 0 : 0xA700, e); }
            }
            catch (Exception) { }   // the sender tries again, and what did not come is noticed by the one who asked for it
            finally { if (w != null) { lock (live) live.Remove(w); w.Dispose(); } else s.Close(); }
        }
        public void Dispose() { off = true; if (l != null) try { l.Stop(); } catch (Exception) { } lock (live) foreach (DicomLine w in live) w.Kill(); }
    }

    // What came of one study
    public sealed class Order
    {
        // Counted: the server has said how many images there are, and its list has that many
        public PacsStudy Study; public List<Picture> Want; public bool Listed, Counted; internal bool Force; internal readonly ConcurrentDictionary<string, string> Why = new ConcurrentDictionary<string, string>(StringComparer.Ordinal); internal readonly ConcurrentDictionary<string, byte> Have = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal); internal long At = Mono.Now.Ticks; public int Rounds; internal HashSet<string> Skip;   // Force: ask for the whole study although everything in the list is here, because the server could not send something the last time. Skip: images that are not wanted, although the server has them
       
        // What is wrong with the study as a whole, "" when nothing is. Missing: images that the server has but that did not come, with the reason
        public string Error = ""; public readonly List<KeyValuePair<string, string>> Missing = new List<KeyValuePair<string, string>>(); public int Came { get { return Have.Count; } }
        internal List<Picture> Left() { return Want.FindAll(delegate(Picture p) { return !Have.ContainsKey(p.Sop); }); }
    }

    // Searches in a server and fetches studies from it. Fetch may be called by many threads at the same time
    public sealed class Fetcher : IDisposable
    {
        readonly Source s; readonly Func<bool> stop; readonly Stack<DicomLine> idle = new Stack<DicomLine>(); readonly ConcurrentDictionary<string, Order> orders = new ConcurrentDictionary<string, Order>(StringComparer.Ordinal); readonly SortedDictionary<string, byte> kinds = new SortedDictionary<string, byte>(StringComparer.Ordinal); Receiver r; readonly object gate = new object(); readonly HashSet<string> came = new HashSet<string>(StringComparer.Ordinal); string dir = ""; long tmp; string mine = "";
        internal delegate string Catcher(DicomLine w, Msg m, string ts, string from); internal Catcher Into;   // takes the images instead of the folder. "" = it is taken
        internal Func<bool> Waits;              // we are the ones that wait, so a server that says nothing is not to blame
        public bool More, Adopt;                // More: ask for everything that can be shown about a study and an image. Adopt: the same file may be there from an earlier try
        public Func<Head, string> Place;        // the name of the file in the folder, from the tags. "" or null = study\image.dcm
        public Action<Order, Got> Saved;        // the image is on the disk. Called before the server is told so. May throw DmException
        public Action<string> Folder = Win.MakeDir;   // makes a folder. May refuse it with DmException
        public Func<string, bool> Known;        // this image is there already
        public Func<long, bool> Room;           // waits until there is space. false = stopped
        public FetchPace Pace = new FetchPace(); public long Files, Bytes; public readonly ConcurrentQueue<string> Log = new ConcurrentQueue<string>();
        public volatile string Setup = ""; public int LimitSeen = int.MaxValue; public readonly List<string> Cut = new List<string>(), Odd = new List<string>();   // Cut: what the server did not list completely. Odd: studies that cannot be fetched, because their ID is missing or not valid. Setup: something that IT has to change in the server or the firewall before anything can come
        public Fetcher(Source s, Func<bool> stop) { this.s = s; this.stop = stop ?? delegate() { return false; }; if (s.Called.Length == 0 || s.Called.Length > 16 || s.Calling.Length == 0 || s.Calling.Length > 16) throw new DmException("An AE title has 1 to 16 characters"); }

        // ---- connections
        static readonly string[] forms = { "1.2.840.10008.1.2.1", "1.2.840.10008.1.2", "1.2.840.10008.1.2.4.70", "1.2.840.10008.1.2.4.90", "1.2.840.10008.1.2.4.50", "1.2.840.10008.1.2.4.91", "1.2.840.10008.1.2.4.80", "1.2.840.10008.1.2.5", "1.2.840.10008.1.2.4.51", "1.2.840.10008.1.2.4.57", "1.2.840.10008.1.2.4.81", "1.2.840.10008.1.2.2", "1.2.840.10008.1.2.1.99", "1.2.840.10008.1.2.4.100", "1.2.840.10008.1.2.4.102", "1.2.840.10008.1.2.4.103", "1.2.840.10008.1.2.4.201", "1.2.840.10008.1.2.4.202", "1.2.840.10008.1.2.4.203" };
        // Used when the server does not say what kind of images it has
        static readonly string[] usual = { "1.2.840.10008.5.1.4.1.1.1", "1.2.840.10008.5.1.4.1.1.1.1", "1.2.840.10008.5.1.4.1.1.1.2", "1.2.840.10008.5.1.4.1.1.2", "1.2.840.10008.5.1.4.1.1.2.1", "1.2.840.10008.5.1.4.1.1.4", "1.2.840.10008.5.1.4.1.1.4.1", "1.2.840.10008.5.1.4.1.1.6.1", "1.2.840.10008.5.1.4.1.1.3.1", "1.2.840.10008.5.1.4.1.1.7", "1.2.840.10008.5.1.4.1.1.12.1", "1.2.840.10008.5.1.4.1.1.12.2", "1.2.840.10008.5.1.4.1.1.20", "1.2.840.10008.5.1.4.1.1.128", "1.2.840.10008.5.1.4.1.1.11.1", "1.2.840.10008.5.1.4.1.1.88.11", "1.2.840.10008.5.1.4.1.1.88.22", "1.2.840.10008.5.1.4.1.1.88.59", "1.2.840.10008.5.1.4.1.1.88.67", "1.2.840.10008.5.1.4.1.1.104.1" };
        // need: kinds of images that must be possible to get. alone: a connection for only these
        DicomLine Rent(ICollection<string> need, bool alone)
        {
            string key = ""; List<string> all = null; if (need != null) lock (kinds) { if (!alone) foreach (string c in need) kinds[c] = 1; all = new List<string>(alone ? need : kinds.Keys); all.Sort(StringComparer.Ordinal); key = string.Join(" ", all); }
            while (true) { DicomLine w = null; lock (idle) if (idle.Count > 0) w = idle.Pop(); if (w == null) break; if (!w.Broken && (need == null || w.Kinds == key) && (Mono.Now - w.Used).TotalSeconds < 20 && !w.Ready(0)) return w; w.Release(); }
            List<string[]> ctx = new List<string[]>(); ctx.Add(new string[] { DicomLine.FindUid, DicomLine.Plain }); if (all == null) ctx.Add(new string[] { DicomLine.MoveUid, DicomLine.Plain }); else { ctx.Add(new string[] { DicomLine.GetUid, DicomLine.Plain }); int each = Math.Max(1, Math.Min(forms.Length, 126 / Math.Max(1, all.Count))); foreach (string c in all) for (int i = 0; i < each; i++) ctx.Add(new string[] { c, forms[i] }); }
            try { DicomLine w = new DicomLine(s, ctx, all); w.Kinds = key; if (mine.Length == 0) mine = w.Mine; return w; } catch (Rejected e) { if (e.Permanent && e.Code != "busy") throw new DmException(e.Message); throw new ServerAway(e.Message, e); } catch (Exception e) { if (e is IOException || e is SocketException || e is System.Security.Authentication.AuthenticationException) throw new ServerAway(Say(e), e); throw; }
        }
        static string Say(Exception e) { return e is SocketException || e.InnerException is SocketException ? Sender.Clean(e).Replace("PACS", "server") : e.Message; }
        // Closes the connections that have not been used for a while. A PACS that takes few connections needs them for something else
        internal int Held { get { lock (idle) return idle.Count + closing; } } internal int Closing { get { lock (idle) return closing; } } int closing;   // Held: open without being used. Closing: those of them that are just being closed
        internal void Tidy(double seconds) { List<DicomLine> old = null; lock (idle) { if (idle.Count == 0) return; DicomLine[] a = idle.ToArray(); if (!Array.Exists(a, delegate(DicomLine w) { return (Mono.Now - w.Used).TotalSeconds >= seconds; })) return; idle.Clear(); old = new List<DicomLine>(); for (int i = a.Length - 1; i >= 0; i--) if ((Mono.Now - a[i].Used).TotalSeconds >= seconds) old.Add(a[i]); else idle.Push(a[i]); closing += old.Count; } ThreadPool.QueueUserWorkItem(delegate(object o) { foreach (DicomLine w in old) { try { w.Release(); } catch (Exception) { } lock (idle) closing--; } }); }
        void Back(DicomLine w) { if (w == null) return; if (w.Broken) { w.Dispose(); return; } lock (idle) if (idle.Count < 32) { idle.Push(w); return; } w.Release(); }
        // Something that is asked again on a new connection when the old one is lost
        T With<T>(Func<DicomLine, T> work, ICollection<string> need, bool alone)
        {
            for (int i = 0; ; i++) { DicomLine w = Rent(need, alone); try { T x = work(w); Back(w); return x; } catch (DmException) { Back(w); throw; } catch (Exception e) { w.Broken = true; w.Dispose(); if (!(e is IOException || e is SocketException || e is ObjectDisposedException)) throw; if (i >= 2 || stop()) throw new ServerAway(Say(e), e); Pause(300 << i); } }
        }
        void Pause(int ms) { for (int i = 0; i < ms && !stop(); i += 20) Thread.Sleep(20); }
        // Tries the search. "" = it works
        public string Test() { try { return With<string>(delegate(DicomLine w) { SortedDictionary<uint, string> q = Q("STUDY"); q[0x00080020] = "19000101"; int st = w.Find(q, delegate(Dictionary<uint, string> d) { return false; }, stop); return st == 0 || st == 0xFE00 ? "" : "The server does not answer searches: " + Status(st); }, null, false); } catch (DmException e) { return e.Message; } catch (ServerAway e) { return e.Message; } }
        // One study, whichever comes first. null = there is none
        internal PacsStudy Any() { return With<PacsStudy>(delegate(DicomLine w) { PacsStudy one = null; SortedDictionary<uint, string> q = Q("STUDY"); q[0x00080020] = "18000101-22000101"; q[0x00080061] = ""; q[0x0020000D] = ""; q[0x00201208] = ""; w.Find(q, delegate(Dictionary<uint, string> d) { if (V(d, 0x0020000D).Length > 0) { one = new PacsStudy(); Fill(one, d); } return one == null; }, stop); return one; }, null, false); }
        static string Status(int st) { return st < 0 ? "no status" : "status " + st.ToString("X4"); }

        // ---- what the server has
        static SortedDictionary<uint, string> Q(string level) { SortedDictionary<uint, string> q = new SortedDictionary<uint, string>(); q[0x00080052] = level; return q; }
        static string V(Dictionary<uint, string> d, uint t) { string v; return d.TryGetValue(t, out v) ? v : ""; } static int Num(string v) { int n; return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n > 0 ? n : 0; }
        static readonly uint[] extra = { 0x00080050, 0x00080080, 0x00081010, 0x00081030, 0x00100010, 0x00100020 };
        void Fill(PacsStudy x, Dictionary<uint, string> d) { x.Uid = V(d, 0x0020000D); x.Date = V(d, 0x00080020); x.Modality = V(d, 0x00080061); x.Images = Num(V(d, 0x00201208)); if (!More) return; x.Time = V(d, 0x00080030); x.Accession = V(d, 0x00080050); x.Clinic = V(d, 0x00080080); x.Station = V(d, 0x00081010); x.Text = V(d, 0x00081030); x.Patient = V(d, 0x00100010); x.PatientId = V(d, 0x00100020); }
        // Some servers do not look at the date in a question and answer with everything they have
        static bool Beyond(string date, string asked) { if (asked.Length == 0 || date.Length != 8) return false; int i = asked.IndexOf('-'); return i < 0 ? date != asked : string.CompareOrdinal(date, asked.Substring(0, i)) < 0 || string.CompareOrdinal(date, asked.Substring(i + 1)) > 0; }
        // One question about studies. False = it was not answered completely
        bool Ask(string date, string time, List<PacsStudy> l) { return Ask(date, time, l, 0); }
        bool Ask(string date, string time, List<PacsStudy> l, int most)
        {
            for (int i = 0; ; i++) try { l.Clear(); return With<bool>(delegate(DicomLine w) { l.Clear(); SortedDictionary<uint, string> q = Q("STUDY"); q[0x00080020] = date; q[0x00080030] = time; q[0x00080061] = ""; q[0x0020000D] = ""; q[0x00201208] = ""; if (More) foreach (uint t in extra) q[t] = ""; answers = 0; int st = w.Find(q, delegate(Dictionary<uint, string> d) { answers++; PacsStudy x = new PacsStudy(); Fill(x, d); if (date.Length == 0 && seen.Contains(K(x.Uid))) return true; if (Beyond(x.Date, date)) beyond++; l.Add(x); return most == 0 || l.Count < most; }, stop); return st == 0; }, null, false); }
                catch (ServerAway e) { if (e.InnerException != null && Sender.TimedOut(e.InnerException) && l.Count > 0) return false; throw; }
        }
        long answers, beyond; int safe = 100; HashSet<Key> seen; static Key K(string uid) { Key k = Key.New(); byte[] b = Encoding.ASCII.GetBytes(uid); k.Add(b, 0, b.Length); return k; } internal static Key KeyOf(string uid) { return K(uid); }
        void Tell(List<PacsStudy> l, Action<PacsStudy> on) { foreach (PacsStudy x in l) if (x.Uid.Length == 0) Strange(x); else if (seen.Add(K(x.Uid))) on(x); }
        // What is said about a part is kept until the part is finished, so that a question that is asked again never says it twice, and never forgets what was said about the parts before it
        readonly List<string> cutNow = new List<string>(), oddNow = new List<string>(); readonly HashSet<Key> odd = new HashSet<Key>(), oddKeys = new HashSet<Key>();
        void Short(string s) { if (!cutNow.Contains(s)) cutNow.Add(s); }
        internal void Strange(PacsStudy x) { Key k = K(x.Uid + "|" + x.Date + "|" + x.Time + "|" + x.PatientId + "|" + x.Accession + "|" + x.Modality); if (odd.Contains(k) || !oddKeys.Add(k)) return; if (oddNow.Count < 5) oddNow.Add((x.Date.Length > 0 ? "from " + x.Date : "without a date") + (x.PatientId.Length > 0 ? ", patient " + x.PatientId : "") + (x.Accession.Length > 0 ? ", accession number " + x.Accession : "")); }
        void Settle() { foreach (string s in cutNow) if (!Cut.Contains(s)) Cut.Add(s); cutNow.Clear(); int n = oddKeys.Count; if (n == 0) return; Odd.Add(n + (n == 1 ? " study has" : " studies have") + " no valid study ID in the server, so " + (n == 1 ? "it" : "they") + " cannot be fetched: " + string.Join("; ", oddNow) + (n > oddNow.Count ? " and " + (n - oddNow.Count) + " more" : "")); Log.Enqueue("warn|" + Odd[Odd.Count - 1]); odd.UnionWith(oddKeys); oddKeys.Clear(); oddNow.Clear(); }
        static string D(DateTime d) { return d.ToString("yyyyMMdd", CultureInfo.InvariantCulture); }
        // Some servers give only the first hundred or so answers, and not all of them say so. First everything is asked for at once: the number of answers is either all there is or the limit. An answer with that many is asked again in two halves
        int Days(DateTime a, DateTime b, Action<PacsStudy> on)
        {
            if (stop()) return 0; List<PacsStudy> l = new List<PacsStudy>(); bool all = Ask(a == b ? D(a) : D(a) + "-" + D(b), "", l); if (all && (l.Count <= safe && l.Count < LimitSeen)) { Tell(l, on); return l.Count; } int n;
            if (a == b) { n = Times(D(a), 0, 86400, on); Tell(l, on); if (all && n < l.Count) n = l.Count; } else { DateTime m = a.AddDays(Math.Floor((b - a).TotalDays / 2)); n = Days(a, m, on) + Days(m.AddDays(1), b, on); Tell(l, on); } Judge(all, l.Count, n); return Math.Max(n, l.Count);
        }
        void Judge(bool all, int whole, int parts) { if (stop()) return; if (all && parts <= whole) safe = Math.Max(safe, whole); else if (whole > 0 && whole < LimitSeen) { LimitSeen = whole; Log.Enqueue("info|The server gives at most " + whole + " answers to a question. More and smaller questions are used"); } }
        static string T(int s) { return (s / 3600).ToString("00") + (s / 60 % 60).ToString("00") + (s % 60).ToString("00"); }
        int Times(string day, int from, int to, Action<PacsStudy> on)
        {
            if (stop()) return 0; List<PacsStudy> l = new List<PacsStudy>(); bool all = Ask(day, T(from) + "-" + T(to - 1) + ".999999", l); if (all && l.Count <= safe && l.Count < LimitSeen) { Tell(l, on); return l.Count; } if (to - from <= 1) { Tell(l, on); if (!all || l.Count >= LimitSeen) Short("Studies from " + day + " at " + T(from) + ": the server does not list all of them"); return l.Count; }
            int m = (from + to) / 2, n = Times(day, from, m, on) + Times(day, m, to, on); Tell(l, on); Judge(all, l.Count, n); return Math.Max(n, l.Count);
        }
        // All studies, a month at a time
        public long Studies(Action<PacsStudy> on, Action<string> now) { return Studies(on, now, null, null, null); }
        // did: this part is not needed (a year, a month, before, after or none). ready: a part is finished. had: studies that are known from an earlier time, they are not told again
        internal long Studies(Action<PacsStudy> on, Action<string> now, Func<string, bool> did, Action<string> ready, HashSet<Key> had)
        {
            seen = had ?? new HashSet<Key>(); cutNow.Clear(); oddKeys.Clear(); oddNow.Clear(); long n = seen.Count; if (did == null) did = delegate(string x) { return false; }; Action<string> tell = ready; ready = delegate(string x) { Settle(); if (tell != null) tell(x); }; Action<PacsStudy> one = delegate(PacsStudy x) { n++; on(x); }; DateTime end = DateTime.Today.AddDays(1), a = new DateTime(1990, 1, 1);
            const int most = 2000; if (now != null) now("the number of answers"); List<PacsStudy> p0 = new List<PacsStudy>(); Ask("18000101-22000101", "", p0, most); int first = p0.Count; if (first >= most) { first = 0; safe = most - 1; } else if (first > 0) { LimitSeen = first; safe = first - 1; }
            List<PacsStudy> odd = new List<PacsStudy>(); beyond = 0; if (!stop()) Ask("18010101-18010102", "", odd, 50); if (beyond > 0 && !stop())
            {
                if (now != null) now("all studies at once"); Log.Enqueue("info|The server does not look at dates in a question, so all studies are asked for at once"); List<PacsStudy> l = new List<PacsStudy>(); bool all = Ask("", "", l); if (stop()) { seen = null; return n; } Tell(l, one); LimitSeen = int.MaxValue; bool less = !all || first > 0 && l.Count < first;
                // The number of answers can be a limit that the server does not tell about, and there is no other question that shows it
                Short(less ? "The server does not look at dates and did not list everything. It listed " + n + " studies. Ask IT how many there are" : "The server does not look at dates, so nothing shows whether it listed everything. It listed " + n + " studies. Compare the number with IT"); if (less) Settle(); else ready("*"); seen = null; return n;
            }
            if (!did("before")) { if (now != null) now("before 1990"); Days(new DateTime(1800, 1, 1), a.AddDays(-1), one); if (!stop()) ready("before"); }
            while (a <= end && !stop()) { DateTime b = a.Year < 2000 ? a.AddYears(1) : a.AddMonths(1); string part = a.ToString(a.Year < 2000 ? "yyyy" : "yyyy-MM", CultureInfo.InvariantCulture); if (!did(part)) { if (now != null) now(part); Days(a, b.AddDays(-1), one); if (!stop()) ready(part); } a = b; } if (!stop() && !did("after")) { Days(a, new DateTime(2200, 1, 1), one); if (!stop()) ready("after"); }
            if (!stop() && first > 0) { if (n <= first && LimitSeen == first) { LimitSeen = int.MaxValue; Cut.Clear(); } else if (n > first) Log.Enqueue("info|The server gives at most " + LimitSeen + " answers to a question. More and smaller questions are used"); }   // the first answer had everything
            // Studies without a date answer to no date at all
            if (!stop() && !did("none"))
            {
                if (now != null) now("without a date"); List<PacsStudy> l = new List<PacsStudy>(); long was = n; bool all = false; try { all = Ask("", "", l); } catch (ServerAway) { } if (stop()) { seen = null; return n; } Tell(l, one); if (n > was) Log.Enqueue("info|" + (n - was) + " studies have no date or a wrong one");
                if (!all || LimitSeen != int.MaxValue || answers < was) { Short("Studies without a date: the server cannot list them. Ask IT whether there are any"); Log.Enqueue("warn|The server cannot list studies without a date, because the number of answers is limited. Ask IT whether there are any"); }
            }
            if (!stop()) Settle(); seen = null; return n;
        }
        // All images of a study. whole: the list is known to be complete
        public List<Picture> Pictures(PacsStudy st, out bool whole) { bool counted; return Pictures(st, out whole, out counted); }
        public List<Picture> Pictures(PacsStudy st, out bool whole, out bool counted)
        {
            bool ok = true, sure = false; List<Picture> l = With<List<Picture>>(delegate(DicomLine w)
            {
                ok = true; List<Picture> o = new List<Picture>(); Dictionary<string, Picture> had = new Dictionary<string, Picture>(StringComparer.Ordinal); List<KeyValuePair<string, int>> series = new List<KeyValuePair<string, int>>(); SortedDictionary<uint, string> q = Q("SERIES"); q[0x0020000D] = st.Uid; q[0x0020000E] = ""; q[0x00201209] = "";
                int c = w.Find(q, delegate(Dictionary<uint, string> d) { string u = V(d, 0x0020000E); if (u.Length > 0) series.Add(new KeyValuePair<string, int>(u, Num(V(d, 0x00201209)))); return true; }, stop); if (c != 0) ok = false; int total = 0; bool counts = true;
                foreach (KeyValuePair<string, int> x in series)
                {
                    if (stop()) { ok = false; break; } int was = o.Count; q = Q("IMAGE"); q[0x00080016] = ""; q[0x00080018] = ""; q[0x0020000D] = st.Uid; q[0x0020000E] = x.Key; if (More) { q[0x00200013] = ""; q[0x00280008] = ""; q[0x00280010] = ""; q[0x00280011] = ""; } c = w.Find(q, delegate(Dictionary<uint, string> d) { Picture p = new Picture(); p.Sop = V(d, 0x00080018); p.Cls = V(d, 0x00080016); p.Series = x.Key; if (More) { p.Number = V(d, 0x00200013); p.Frames = V(d, 0x00280008); p.Rows = V(d, 0x00280010); p.Columns = V(d, 0x00280011); } Picture was0; if (p.Sop.Length == 0) return true; if (!had.TryGetValue(p.Sop, out was0)) { had[p.Sop] = p; o.Add(p); } else if (was0.Series != p.Series) { was0.Twin = true; ok = false; } return true; }, stop); if (c != 0 || o.Count - was < x.Value || x.Value == 0 && o.Count - was >= LimitSeen || o.Count == was) ok = false; if (x.Value == 0) counts = false; total += x.Value;
                }
                if (series.Count == 0 || series.Count >= LimitSeen || o.Count < st.Images || counts && o.Count < total) ok = false; sure = ok && (st.Images > 0 || counts); return o;
            }, null, false); whole = ok; counted = sure; return l;
        }
        // The IDs among these that the server has. Used to confirm what has been sent to it
        // before: nothing of ours has been sent yet. Then most studies are not there at all, which one question tells, and an answer that is no answer is an error
        public HashSet<string> Has(string study, ICollection<string> sops, bool before)
        {
            if (before) { int n = 0, a = With<int>(delegate(DicomLine w) { n = 0; SortedDictionary<uint, string> q = Q("SERIES"); q[0x0020000D] = study; q[0x0020000E] = ""; return w.Find(q, delegate(Dictionary<uint, string> d) { n++; return true; }, stop); }, null, false); if (a != 0) throw new DmException("The PACS does not answer searches: " + Status(a)); if (n == 0) return new HashSet<string>(StringComparer.Ordinal); }
            PacsStudy st = new PacsStudy(); st.Uid = study; bool whole; HashSet<string> have = new HashSet<string>(StringComparer.Ordinal); foreach (Picture p in Pictures(st, out whole)) have.Add(p.Sop); if (whole) return have;
            // The list was not complete: every image that was not in it is asked for by itself
            foreach (string u in sops) if (!have.Contains(u) && !stop()) { int a = With<int>(delegate(DicomLine w) { SortedDictionary<uint, string> q = Q("IMAGE"); q[0x00080018] = u; q[0x0020000D] = study; q[0x0020000E] = ""; return w.Find(q, delegate(Dictionary<uint, string> d) { if (V(d, 0x00080018) == u) have.Add(u); return true; }, stop); }, null, false); if (before && a != 0) throw new DmException("The PACS does not answer searches for images: " + Status(a)); } return have;
        }

        // What the server has of a study, asked before anything is sent to it. An answer that is no answer is an error. all: nothing is left out
        internal Dictionary<string, Picture> There(string study, out bool all)
        {
            Dictionary<string, Picture> o = new Dictionary<string, Picture>(StringComparer.Ordinal); int n = 0, a = With<int>(delegate(DicomLine w) { n = 0; SortedDictionary<uint, string> q = Q("SERIES"); q[0x0020000D] = study; q[0x0020000E] = ""; return w.Find(q, delegate(Dictionary<uint, string> d) { n++; return true; }, stop); }, null, false); if (a != 0) throw new DmException("The new PACS does not answer searches: " + Status(a)); all = true; if (n == 0) return o;
            PacsStudy st = new PacsStudy(); st.Uid = study; foreach (Picture p in Pictures(st, out all)) o[p.Sop] = p; if (o.Count == 0 && !all && !stop()) throw new DmException("The new PACS has something of this study, but it does not tell which images"); return o;
        }

        // ---- fetching
        // Images are put in this folder. For C-MOVE this computer listens from now until Dispose
        public void Begin(string folder) { dir = folder ?? ""; if (dir.Length > 0) Folder(Win.Join(dir, ".in")); if (!s.Get && r == null) { Receiver x = new Receiver(s, Take); x.Start(); r = x; } }
        public void End() { if (r != null) { string t; while (r.Log.TryDequeue(out t)) Log.Enqueue(t); r.Dispose(); r = null; } if (dir.Length > 0) { Win.DeleteDir(Win.Join(dir, ".in")); Win.ForgetFolders(); } }
        public bool Listening { get { return r != null; } }
        // One image comes, on our own connection or on one that the server made. "" = it is saved
        string Take(DicomLine w, Msg m, string from)
        {
            if (!m.Data) return "There is no image"; string ts = w.Ts(m.Ctx); bool ok = m.Sop.Length > 0 && m.Sop.Length <= 64 && ts.Length > 0; foreach (char c in m.Sop) if (c != '.' && (c < '0' || c > '9')) ok = false; if (ok && Room != null) ok = Room(1 << 20); if (!ok) { w.Data(null); return "The image cannot be taken"; } if (r != null) { string t; while (r.Log.TryDequeue(out t)) Log.Enqueue(t); }
            if (Into != null) { string no = Into(w, m, ts, from); if (no == NotAsked) Interlocked.Increment(ref foreign); return no; }
            using (Taker f = new Taker(Win.Join(Win.Join(dir, ".in"), Interlocked.Increment(ref tmp).ToString("x") + "-" + Guid.NewGuid().ToString("N") + ".dmtmp")))
            {
                f.Top(m.Cls, m.Sop, ts, from); w.Data(f.Add); Head h = new Head(); string e = f.Check(h, m.Sop); Order o; string study = e.Length == 0 ? h.Str(0x0020000D) : ""; if (e.Length > 0) return Refuse(null, m.Sop, e);
                if (!orders.TryGetValue(study, out o)) { Interlocked.Increment(ref foreign); return NotAsked; } Touch(o); if (o.Have.ContainsKey(m.Sop) || o.Skip != null && o.Skip.Contains(m.Sop) || Known != null && Known(m.Sop)) { o.Have[m.Sop] = 1; return ""; }
                if (!Pace.Take(f.Size, stop)) return "Stopped"; if (Room != null && !Room(f.Size)) return "Stopped"; Touch(o);
                try
                {
                    string rel = Place == null ? null : Place(h); if (string.IsNullOrEmpty(rel)) rel = SortJob.Safe(study) + "\\" + SortJob.Safe(m.Sop) + ".dcm"; string to = Win.Join(dir, rel); Folder(Win.Parent(to)); int nr = 1; while (!f.Name(Fs.NumberedPath(to, nr))) if (Adopt && f.Same(Fs.NumberedPath(to, nr))) break; else if (++nr > 10000) throw new DmException("There is no free name for the file"); f.Settle();
                    Got g = new Got(); g.Sop = m.Sop; g.Ts = ts; g.Study = study; g.Path = Fs.NumberedPath(to, nr).Substring(Win.Join(dir, "").Length); g.Size = f.Size; g.Time = f.Time; g.Sum = f.Sum; if (Saved != null) Saved(o, g); o.Have[m.Sop] = 1; string no; o.Why.TryRemove(m.Sop, out no); lock (came) came.Add(m.Cls); Interlocked.Increment(ref Files); Interlocked.Add(ref Bytes, f.Size); return "";
                }
                catch (DmException x) { o.Why[m.Sop] = x.Message; return x.Message; }
            }
        }
        internal const string NotAsked = "This image was not asked for"; long foreign, excused;   // images of other studies that the server sent, and how many of its failures they have explained
        // For the one who takes the images instead of the folder
        internal Order Of(string study) { Order o; return orders.TryGetValue(study, out o) ? o : null; }
        internal void Arrived(Order o, string sop, string kind, long size) { Touch(o); o.Have[sop] = 1; string no; o.Why.TryRemove(sop, out no); lock (came) came.Add(kind); Interlocked.Increment(ref Files); Interlocked.Add(ref Bytes, size); }
        internal string Refuse(Order o, string sop, string why) { if (o == null) { foreach (Order x in orders.Values) if (x.Want != null && x.Want.Exists(delegate(Picture p) { return p.Sop == sop; })) o = x; if (o == null) { ICollection<Order> all = orders.Values; if (all.Count == 1) foreach (Order x in all) o = x; } } if (o != null) { o.Why[sop] = why; Touch(o); } return why; }
        internal void TouchAll() { foreach (Order o in orders.Values) Touch(o); }
        static void Touch(Order o) { Interlocked.Exchange(ref o.At, Mono.Now.Ticks); }
        static bool Done(Order o) { return o.Listed && o.Left().Count == 0; }
        // Fetches everything of a study that is not here yet. What did not come is in Missing. Throws ServerAway when the server does not answer
        public Order Fetch(PacsStudy st) { Order o = new Order(); o.Study = st; o.Want = Pictures(st, out o.Listed, out o.Counted); return Fetch(o); }
        // The list of images has been asked for already
        internal Order Fetch(Order o)
        {
            if (dir.Length == 0 && Into == null) throw new DmException("There is no folder for the images"); PacsStudy st = o.Study; if (o.Skip != null) foreach (Picture p in o.Want) if (o.Skip.Contains(p.Sop)) o.Have[p.Sop] = 1; o.At = Mono.Now.Ticks; if (Known != null) foreach (Picture p in o.Want) if (Known(p.Sop)) o.Have[p.Sop] = 1; if (stop() || Done(o) && o.Counted && !o.Force) return o;
            while (!orders.TryAdd(st.Uid, o)) { if (stop()) return o; Thread.Sleep(50); } string why = ""; bool proven = o.Counted; int odd = o.Force ? 1 : 0;   // odd: images that the server could not send and that are not in its list. the same study can be in the list twice, when images have been added to it
            try
            {
                for (o.Rounds = 0; o.Rounds < 4 && !stop(); o.Rounds++)
                {
                    if (o.Rounds > 1) Pause(500 << o.Rounds); List<Picture> left = o.Left(); if (o.Listed && left.Count == 0 && proven && odd == 0) break; bool all = false; long strangers = Interlocked.Read(ref foreign); int had = o.Have.Count; Msg m = null; ServerAway away = null;
                    // Everything at once, or only what is missing when something is here already
                    if (o.Rounds == 0 && (had == 0 || !proven) || (!o.Listed || !proven || odd > 0) && left.Count == 0) try { all = true; m = Round(o, Q("STUDY"), left.Count > 0 ? left : o.Want, o.Rounds > 0); } catch (ServerAway e) { away = e; }
                    else foreach (IGrouping<string, Picture> g in left.GroupBy(delegate(Picture p) { return p.Series; }).ToList()) { List<Picture> l = g.ToList(); for (int i = 0; i < l.Count && !stop() && away == null; i += 50) { List<Picture> some = l.GetRange(i, Math.Min(50, l.Count - i)); SortedDictionary<uint, string> q = Q("IMAGE"); q[0x0020000E] = g.Key; q[0x00080018] = string.Join("\\", some.Select(delegate(Picture p) { return p.Sop; })); try { m = Round(o, q, some, true); } catch (ServerAway e) { away = e; } } }
                    if (away != null) { if (o.Have.Count == had) { if (o.Rounds > 0) throw away; } why = away.Message; continue; } if (all) odd = m == null ? 0 : Unsaid(m, o, strangers); if (all && m != null && m.Status == 0 && m.Bad <= 0 && (m.Good < 0 || o.Have.Count >= m.Good)) proven = true; if (m == null || Done(o) && (proven && odd == 0 || o.Rounds > 0)) break; why = Explain(m, o); if (!o.Listed && m.Status == 0 && m.Bad <= 0) break;
                }
            }
            finally { Order x; orders.TryRemove(st.Uid, out x); }
            if (stop()) return o; if (o.Why.Count > 0) { HashSet<string> listed = new HashSet<string>(o.Want.Select(delegate(Picture p) { return p.Sop; }), StringComparer.Ordinal); foreach (KeyValuePair<string, string> x in o.Why) if (!listed.Contains(x.Key) && !o.Have.ContainsKey(x.Key)) o.Missing.Add(x); } foreach (Picture p in o.Left()) { string w; o.Missing.Add(new KeyValuePair<string, string>(p.Sop, o.Why.TryGetValue(p.Sop, out w) ? w : (why.Length > 0 ? why : "The server lists the image but did not send it"))); }
            if (!o.Listed && o.Have.Count < Math.Max(1, st.Images)) o.Error = o.Have.Count + " of " + st.Images + " images came. " + (why.Length > 0 ? why : "The server does not say which are missing"); else if (!proven && o.Missing.Count == 0) o.Error = o.Have.Count + " images came, but the server does not say how many there are, so it is not certain that these are all. " + why; if (odd > 0 && o.Error.Length == 0) o.Error = "The server says that " + odd + (odd == 1 ? " image" : " images") + " could not be sent, but not which. " + (odd == 1 ? "It is" : "They are") + " not in its list of images"; return o;
        }
        // The failures that no named image explains. An image of another study that was refused explains one of them
        int Unsaid(Msg m, Order o, long before)
        {
            int named = o.Left().Count; HashSet<string> left = new HashSet<string>(o.Want.Select(delegate(Picture p) { return p.Sop; }), StringComparer.Ordinal); foreach (string s in o.Why.Keys) if (!left.Contains(s) && !o.Have.ContainsKey(s)) named++; int n = m.Bad > 0 ? Math.Max(0, m.Bad - named) : (m.Status != 0 && (m.Status & 0xF000) != 0xB000 && named == 0 ? 1 : 0);
            for (; n > 0; n--) { long x = Interlocked.Read(ref excused); if (Interlocked.Read(ref foreign) <= Math.Max(x, before) || Interlocked.CompareExchange(ref excused, Math.Max(x, before) + 1, x) != x) break; } return n;
        }
        // Only these images, at most 50 of one series. What did not come is in Missing with the reason. Throws ServerAway when the server does not answer
        public Order Only(string study, List<Picture> want)
        {
            if (dir.Length == 0) throw new DmException("There is no folder for the images"); Order o = new Order(); o.Study = new PacsStudy(); o.Study.Uid = study; o.Want = want; o.Listed = o.Counted = true; if (!orders.TryAdd(study, o)) throw new DmException("The study is being fetched already"); string why = "";
            try { SortedDictionary<uint, string> q = Q("IMAGE"); q[0x0020000E] = want[0].Series; q[0x00080018] = string.Join("\\", want.Select(delegate(Picture p) { return p.Sop; })); Msg m = Round(o, q, want, true); if (m != null) why = Explain(m, o); } finally { Order x; orders.TryRemove(study, out x); }
            foreach (Picture p in o.Left()) { string w; o.Missing.Add(new KeyValuePair<string, string>(p.Sop, o.Why.TryGetValue(p.Sop, out w) ? w : why.Length > 0 ? why : "The server did not send it")); } return o;
        }
        Msg Round(Order o, SortedDictionary<uint, string> q, List<Picture> want, bool alone)
        {
            q[0x0020000D] = o.Study.Uid; HashSet<string> need = null; if (s.Get) { need = new HashSet<string>(StringComparer.Ordinal); foreach (Picture p in want) if (p.Cls.Length > 0) need.Add(p.Cls); if (need.Count == 0) { if (alone) lock (came) foreach (string c in came.Take(6)) need.Add(c); if (need.Count == 0) foreach (string c in usual) need.Add(c); } }   // the kinds that have come are asked for in every form the second time
            DicomLine w = Rent(need, alone && s.Get); bool good = false; try
            {
                int asked = s.Get ? w.Ask(DicomLine.GetUid, 0x10, null, q) : w.Ask(DicomLine.MoveUid, 0x21, s.Calling, q); Touch(o); bool told = false; Msg last = null;
                while (true)
                {
                    // The images can come on other connections, so the time without an answer is counted from the last sign of life
                    while (!w.Ready(200)) { double quiet = new TimeSpan(Mono.Now.Ticks - Interlocked.Read(ref o.At)).TotalSeconds; if (stop() && !told) { told = true; w.Cancel(asked); Touch(o); quiet = 0; } if (told && quiet > 3) return null; if (Done(o) && quiet > (o.Counted ? 5 : s.Timeout)) { Log.Enqueue("info|All images of a study came, but the server never said that it was done"); return null; } if (quiet > s.Timeout && !Busy()) throw new IOException("The server stopped answering"); }
                    Msg m = w.Next(); if (m == null) throw new IOException("The server closed the connection"); Touch(o); if (m.Field == 1) { string e = Take(w, m, s.Called); w.Reply(m, e.Length == 0 ? 0 : 0xA700, e); continue; } if (m.Data) w.Data(null); if (m.Field != 0x8021 && m.Field != 0x8010) continue; if (m.Status == 0xFF00) { last = m; continue; } if (last != null) { if (m.Good < 0) m.Good = last.Good; if (m.Bad < 0) m.Bad = last.Bad; } good = true; return m;
                }
            }
            catch (IOException e) { throw new ServerAway(Say(e), e); } catch (SocketException e) { throw new ServerAway(Say(e), e); } catch (ObjectDisposedException e) { throw new ServerAway("The connection was closed", e); }
            finally { if (!good) w.Broken = true; Back(w); }
        }
        bool Busy() { return Pace.Why.Length > 0 || Waits != null && Waits(); }
        // Asks the server to send a study, or some images of it, to another server. alive: is asked when the server has been quiet for long. False = give up. Returns its last answer
        internal Msg Push(string study, List<Picture> some, string dest, Func<bool> alive, Action<Msg> told)
        {
            SortedDictionary<uint, string> q = Q(some == null ? "STUDY" : "IMAGE"); q[0x0020000D] = study; if (some != null) { q[0x0020000E] = some[0].Series; q[0x00080018] = string.Join("\\", some.Select(delegate(Picture p) { return p.Sop; })); } DicomLine w = Rent(null, false); bool good = false; DateTime at = Mono.Now; try
            {
                int asked = w.Ask(DicomLine.MoveUid, 0x21, dest, q); bool end = false; while (true)
                {
                    while (!w.Ready(200)) { double quiet = (Mono.Now - at).TotalSeconds; if (stop() && !end) { end = true; w.Cancel(asked); at = Mono.Now; quiet = 0; } if (end && quiet > 3) return null; if (!end && quiet > s.Timeout) { if (alive == null || !alive()) throw new IOException("The server stopped answering"); at = Mono.Now; } }
                    Msg m = w.Next(); if (m == null) throw new IOException("The server closed the connection"); at = Mono.Now; if (m.Data) w.Data(null); if (m.Field != 0x8021) continue; if (m.Status == 0xFF00) { if (told != null) told(m); continue; } good = true; return m;
                }
            }
            catch (IOException e) { throw new ServerAway(Say(e), e); } catch (SocketException e) { throw new ServerAway(Say(e), e); } catch (ObjectDisposedException e) { throw new ServerAway("The connection was closed", e); }
            finally { if (!good) w.Broken = true; Back(w); }
        }
        // The clinic and the station of a study, when the list of studies does not say. "" = the server does not tell
        internal void Clinic(PacsStudy st)
        {
            With<bool>(delegate(DicomLine w) { SortedDictionary<uint, string> q = Q("SERIES"); q[0x0020000D] = st.Uid; q[0x0020000E] = ""; q[0x00080080] = ""; q[0x00081010] = ""; w.Find(q, delegate(Dictionary<uint, string> d) { if (st.Clinic.Length == 0) st.Clinic = V(d, 0x00080080); if (st.Station.Length == 0) st.Station = V(d, 0x00081010); return true; }, stop); return true; }, null, false);
        }
        // Why the server did not send everything, in words that help the one who has to fix it
        string Explain(Msg m, Order o)
        {
            string here = "AE title " + s.Calling + ", address " + (s.Bind.Length > 0 ? s.Bind : mine) + ", port " + s.Listen; if (s.Get) return m.Status == 0 && m.Bad <= 0 ? "" : (m.Bad > 0 ? "The server could not send " + m.Bad + (m.Bad == 1 ? " image (" : " images (") : "The server did not send the images (") + Status(m.Status) + (m.Text.Length > 0 ? ", " + m.Text : "") + ")";
            if (m.Status == 0xA801) return Setup = "The server does not know where to send the images. IT must add this program to the server: " + here;
            if (r != null && r.Refused > 0 && o.Have.Count == 0) return Setup = r.Last + ". IT must register this program in the server with " + here;
            if (r != null && r.Came == 0 && (m.Bad > 0 || m.Status != 0)) return Setup = "The server could not reach this computer. IT must check that the server has " + here + ", and that the firewall of this computer lets " + s.Host + " connect to port " + s.Listen;
            if (r != null && r.Came == 0 && m.Good > 0) return Setup = "The server says that it has sent the images, but nothing came here. IT must check that the server has the right address for this program: " + here;
            return m.Status == 0 && m.Bad <= 0 ? "" : "The server did not send all images (" + Status(m.Status) + (m.Text.Length > 0 ? ", " + m.Text : "") + ")";
        }
        public void Dispose() { End(); while (true) { DicomLine w = null; lock (idle) if (idle.Count > 0) w = idle.Pop(); if (w == null) return; w.Release(); } }
    }

    // Asks a server whether it answers and may be searched. Answer: '' = yes, otherwise what is wrong
    public sealed class FetchTest : Job { readonly Source s; public string Answer = ""; public FetchTest(Source s) { this.s = s; Title = "Testing the PACS"; } protected override void Run() { using (Fetcher f = new Fetcher(s, delegate() { return Stop; })) try { Answer = f.Test(); } catch (ServerAway e) { Answer = e.Message; } } }
}
