namespace Dm
{
    // Code never changes, the text may: calling (does not know our AE title), called (does not know its own), busy, refused, program
    public sealed class Rejected : Exception { public bool Permanent, Ae; public string Code = "refused"; public Rejected(string m, bool p) : base(m) { Permanent = p; } public Rejected(string m, bool p, string code) : this(m, p) { Code = code; } }
    // The question was understood but not answered. The connection still works
    public sealed class NoSearch : IOException { public NoSearch(string m) : base(m) { } }
    // The port answered, but the conversation never got started
    // Code: notdicom (something else answers, or nothing is said), cut (closed or cancelled)
    public sealed class NoDicom : IOException { public string Code { get { return InnerException == null || Sender.TimedOut(InnerException) ? "notdicom" : "cut"; } } public NoDicom(string m, Exception e) : base(m, e) { } }

    // The time for everything that is waited for. It never jumps, even if the clock of the computer is set
    static class Mono { static readonly DateTime zero = DateTime.UtcNow; static readonly System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); public static DateTime Now { get { return zero + sw.Elapsed; } } }

    // Memory for files that are read ahead. The same blocks are used again and again, whatever number of files there is.
    static class Pool
    {
        const int Low = 16, High = 24, Extra = 4096; const long Keep = 256L << 20; public const long Ahead = 384L << 20;
        static readonly Stack<byte[]>[] free = new Stack<byte[]>[High + 1]; static long kept, used; static readonly object gate = new object();
        public static long Used { get { return Interlocked.Read(ref used); } }
        static int Class(int n) { int c = Low; while (c <= High && (1 << c) + Extra < n) c++; return c; }
        public static byte[] Rent(int n)
        {
            int c = Class(n); if (c > High) { Interlocked.Add(ref used, n); return new byte[n]; } int size = (1 << c) + Extra; Interlocked.Add(ref used, size);
            lock (gate) { Stack<byte[]> s = free[c]; if (s != null && s.Count > 0) { kept -= size; return s.Pop(); } } return new byte[size];
        }
        public static void Return(byte[] b)
        {
            if (b == null) return; Interlocked.Add(ref used, -b.Length); int c = Class(b.Length); if (c > High || (1 << c) + Extra != b.Length) return;
            lock (gate) { if (kept + b.Length > Keep) return; if (free[c] == null) free[c] = new Stack<byte[]>(); free[c].Push(b); kept += b.Length; }
        }
        public static void Clear() { lock (gate) { Array.Clear(free, 0, free.Length); kept = 0; } }
    }

    // One DICOM connection (association) to a PACS
    public sealed class Assoc : IDisposable
    {
        Socket s; Stream tls; public string Called; public int MaxPdu = 16384; public int Window = 1; readonly Dictionary<string, byte> ctx = new Dictionary<string, byte>(); readonly HashSet<string> asked = new HashSet<string>(); ushort msg; readonly byte[] h6 = new byte[6]; byte[] rx = new byte[4096]; readonly byte[] ib = new byte[32768]; int ip, il, pp, pn; byte[] st = new byte[4096]; int sn; int waits, wait; public const string ImplicitVr = "1.2.840.10008.1.2", ExplicitVr = "1.2.840.10008.1.2.1", Deflated = "1.2.840.10008.1.2.1.99";
        const int Most = 256 * 1024; public DateTime Used = Mono.Now;
        static void Be16(byte[] b, int p, int v) { b[p] = (byte)(v >> 8); b[p + 1] = (byte)v; } static void Be32(byte[] b, int p, int v) { b[p] = (byte)(v >> 24); b[p + 1] = (byte)(v >> 16); b[p + 2] = (byte)(v >> 8); b[p + 3] = (byte)v; }
        static void Item(MemoryStream m, byte type, byte[] v) { m.WriteByte(type); m.WriteByte(0); m.WriteByte((byte)(v.Length >> 8)); m.WriteByte((byte)v.Length); m.Write(v, 0, v.Length); }
        static byte[] A(string s) { return Encoding.ASCII.GetBytes(s); }

        // Every address the name has is tried, all together within the given time
        static Socket Open(string host, int port, int ms, out double trip)
        {
            trip = 0; IPAddress[] all; IPAddress one; System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); Exception last = null; string none = "No answer from " + host + ":" + port;
            if (IPAddress.TryParse(host, out one)) all = new IPAddress[] { one }; else { IAsyncResult ar = Dns.BeginGetHostAddresses(host, null, null); if (!ar.AsyncWaitHandle.WaitOne(ms)) throw new IOException("The address " + host + " could not be looked up in time"); all = Dns.EndGetHostAddresses(ar); }
            for (int i = 0; i < all.Length; i++)
            {
                int left = ms - (int)sw.ElapsedMilliseconds; if (left < 100 && i > 0) break; left = Math.Max(100, left / (all.Length - i)); Socket x = null; double began = sw.Elapsed.TotalMilliseconds;
                try { x = new Socket(all[i].AddressFamily, SocketType.Stream, ProtocolType.Tcp); IAsyncResult ar = x.BeginConnect(all[i], port, null, null); if (!ar.AsyncWaitHandle.WaitOne(left)) { x.Close(); last = new IOException(none); continue; } x.EndConnect(ar); trip = sw.Elapsed.TotalMilliseconds - began; return x; }
                catch (SocketException e) { if (x != null) x.Close(); last = e; }
            }
            throw last ?? new IOException(none);
        }
        // pairs: "SOP class|transfer syntax". window: more than 1 asks the PACS to take several images before it answers
        public Assoc(string host, int port, bool useTls, string thumb, string calling, string called, IList<string> pairs, int timeoutMs, int window = 1, int connectMs = 10000)
        {
            Called = called; wait = waits = timeoutMs; double trip; s = Open(host, port, Math.Min(timeoutMs, connectMs), out trip);
            try
            {
                s.NoDelay = true; s.SendBufferSize = trip >= 20 ? 8 << 20 : (trip >= 4 ? 4 << 20 : 1 << 20);   // enough for a fast line over a long distance
                s.SendTimeout = timeoutMs; s.ReceiveTimeout = timeoutMs;
                if (useTls) { SslStream ssl = new SslStream(new NetworkStream(s), false, delegate(object o, X509Certificate c, X509Chain ch, SslPolicyErrors er) { return er == SslPolicyErrors.None || (c != null && thumb.Length > 0 && string.Equals(c.GetCertHashString(), thumb.Replace(" ", "").Replace(":", ""), StringComparison.OrdinalIgnoreCase)); }); tls = ssl; ssl.AuthenticateAsClient(host, null, System.Security.Authentication.SslProtocols.Tls12, false); }
                MemoryStream v = new MemoryStream(); v.Write(new byte[] { 0, 1, 0, 0 }, 0, 4); byte[] ae = A(called.PadRight(16).Substring(0, 16) + calling.PadRight(16).Substring(0, 16)); v.Write(ae, 0, 32); v.Write(new byte[32], 0, 32); Item(v, 0x10, A("1.2.840.10008.3.1.1.1")); int id = 1; string[] byId = new string[256];
                foreach (string p in pairs) { if (id > 255) break; if (!asked.Add(p)) continue; string[] x = p.Split('|'); MemoryStream c = new MemoryStream(); c.Write(new byte[] { (byte)id, 0, 0, 0 }, 0, 4); Item(c, 0x30, A(x[0])); Item(c, 0x40, A(x[1])); Item(v, 0x20, c.ToArray()); byId[id] = p; id += 2; }
                MemoryStream u = new MemoryStream(); Item(u, 0x51, new byte[] { 0, 1, 0, 0 }); Item(u, 0x52, A("1.2.826.0.1.3680043.10.1457.1")); if (window > 1) Item(u, 0x53, new byte[] { 0, 0, 0, 1 }); Item(u, 0x55, A("DICOMMIGRATOR1")); Item(v, 0x50, u.ToArray());
                byte[] body = v.ToArray(), pdu = new byte[body.Length + 6]; pdu[0] = 1; Be32(pdu, 2, body.Length); Buffer.BlockCopy(body, 0, pdu, 6, body.Length); int n; byte t;
                try { Raw(pdu, 0, pdu.Length); t = ReadPdu(out n); } catch (Exception e) { if (e is SocketException || e is IOException) throw new NoDicom(Sender.TimedOut(e) ? "The port answers, but not with DICOM" : Sender.Clean(e), e); throw; }
                if (t == 3 && n >= 4)
                {
                    int src = rx[2], r = rx[3]; if (src == 3) throw new Rejected(r == 2 ? "The PACS has too many connections" : "The PACS is busy", false, "busy"); if (src == 2) throw new Rejected("The PACS refused the connection", rx[1] == 1);
                    string why = r == 2 ? "The PACS does not support this program" : (r == 3 ? "The PACS does not know the AE title " + calling : (r == 7 ? "The PACS does not accept the AE title " + called : "The PACS refused the connection without a reason")); Rejected x = new Rejected(why, rx[1] == 1, r == 2 ? "program" : (r == 3 ? "calling" : (r == 7 ? "called" : "refused"))); x.Ae = r == 3 || r == 7 || r == 2; throw x;
                }
                if (t != 2) throw new NoDicom("The port answers, but not with DICOM", null); int pos = 68;
                while (pos + 4 <= n)
                {
                    byte it = rx[pos]; int len = rx[pos + 2] << 8 | rx[pos + 3]; if (pos + 4 + len > n) break;
                    if (it == 0x21 && len >= 4) { if (rx[pos + 6] == 0 && byId[rx[pos + 4]] != null) ctx[byId[rx[pos + 4]]] = rx[pos + 4]; }
                    else if (it == 0x50) { int q = pos + 4, e = pos + 4 + len; while (q + 4 <= e) { int l2 = rx[q + 2] << 8 | rx[q + 3]; if (q + 4 + l2 > e) break; if (rx[q] == 0x51 && l2 == 4) { long m = (uint)(rx[q + 4] << 24 | rx[q + 5] << 16 | rx[q + 6] << 8 | rx[q + 7]); MaxPdu = m == 0 ? Most : (int)Math.Min(m, Most); } else if (rx[q] == 0x53 && l2 == 4 && window > 1) { int w = rx[q + 4] << 8 | rx[q + 5]; Window = w == 0 ? window : Math.Min(w, window); } q += 4 + l2; } }
                    pos += 4 + len;
                }
                if (MaxPdu < 1024) MaxPdu = 1024;
            }
            catch { Close(); throw; }
        }
        public bool Accepts(string pair) { return ctx.ContainsKey(pair); } public bool Asked(string pair) { return asked.Contains(pair); }

        // ---- sending. Small parts are collected, large ones go directly from the file buffer
        // At most 1 MB in one call: the time limit is for one call, and a slow line must be able to keep it
        void Raw(byte[] b, int off, int n) { if (tls != null) { tls.Write(b, off, n); tls.Flush(); return; } while (n > 0) { int k = s.Send(b, off, Math.Min(n, 1 << 20), SocketFlags.None); off += k; n -= k; } }
        void Flush() { if (sn > 0) { int n = sn; sn = 0; Raw(st, 0, n); } }
        void Room(int n) { if (sn + n > st.Length && sn > 0 && st.Length >= Most) Flush(); if (sn + n > st.Length) Array.Resize(ref st, Math.Max(sn + n, Math.Min(Most, Math.Max(65536, st.Length * 2)))); }
        void Head12(byte[] b, int p, int k, byte id, byte flags) { b[p] = 4; b[p + 1] = 0; Be32(b, p + 2, k + 6); Be32(b, p + 6, k + 2); b[p + 10] = id; b[p + 11] = flags; }
        // Splits data into PDUs. The 12 bytes in front of every part are written over bytes in b that have already been sent, so nothing is copied
        void Data(byte id, byte[] b, int off, int n, bool last)
        {
            int max = (MaxPdu - 6) & ~1;
            do
            {
                int k = Math.Min(max, n); n -= k; byte f = (byte)(last && n == 0 ? 2 : 0); int at = off - 12 - sn;
                if (k >= 32768 && at >= 0) { byte[] was = null; if (Keep) { was = new byte[off - at]; Buffer.BlockCopy(b, at, was, 0, was.Length); } try { Head12(b, off - 12, k, id, f); if (sn > 0) { Buffer.BlockCopy(st, 0, b, at, sn); sn = 0; } Raw(b, at, off + k - at); } finally { if (was != null) Buffer.BlockCopy(was, 0, b, at, was.Length); } }
                else { Room(k + 12); Head12(st, sn, k, id, f); Buffer.BlockCopy(b, off, st, sn + 12, k); sn += k + 12; }
                off += k;
            } while (n > 0);
        }
        static int Put(byte[] b, int p, uint tag, int len) { b[p] = (byte)(tag >> 16); b[p + 1] = (byte)(tag >> 24); b[p + 2] = (byte)tag; b[p + 3] = (byte)(tag >> 8); b[p + 4] = (byte)len; b[p + 5] = (byte)(len >> 8); b[p + 6] = b[p + 7] = 0; return p + 8; }
        static int PutS(byte[] b, int p, uint tag, string v) { p = Put(b, p, tag, v.Length + 1 & ~1); for (int i = 0; i < v.Length; i++) b[p++] = (byte)v[i]; if ((v.Length & 1) == 1) b[p++] = 0; return p; }
        static int PutU(byte[] b, int p, uint tag, int v) { p = Put(b, p, tag, 2); b[p] = (byte)v; b[p + 1] = (byte)(v >> 8); return p + 2; }
        // The command goes in front of the data
        ushort Command(byte id, int field, string cls, string sop, bool data)
        {
            if (++msg == 0) msg = 1; Room(400); int s0 = sn, p = sn + 12 + 12; p = PutS(st, p, 0x00000002, cls); p = PutU(st, p, 0x00000100, field); p = PutU(st, p, 0x00000110, msg); if (field != 0x30) p = PutU(st, p, 0x00000700, 0); p = PutU(st, p, 0x00000800, data ? 1 : 0x0101); if (sop != null) p = PutS(st, p, 0x00001000, sop);
            int len = p - s0 - 24; Put(st, s0 + 12, 0, 4); st[s0 + 20] = (byte)len; st[s0 + 21] = (byte)(len >> 8); st[s0 + 22] = st[s0 + 23] = 0; Head12(st, s0, len + 12, id, 3); sn = p; return msg;
        }
        // Sends one image without waiting for the answer. Returns the number that the answer will have
        internal ushort Store(Loaded l)
        {
            byte id = ctx[l.Pair]; if (l.Sop.Length > 64 || l.Cls.Length > 64) throw new DmException("The ID of the image is too long"); ushort m = Command(id, 1, l.Cls, l.Sop, true); long all = (long)l.N - l.Start + l.RestLen; Data(id, l.B, l.Start, l.N - l.Start, l.Rest == null);
            if (l.Rest != null) { while (true) { bool last; int n; byte[] x = l.More(out n, out last); Data(id, x, Loaded.Front, n, last); if (last) break; } }
            Flush(); Used = Mono.Now; wait = (int)Math.Min(3600000, waits + all / 10000); return m;   // very large images take time to save
        }

        // Keep: the image is the same in memory after it has been sent, so that it can be sent again
        internal bool Keep; byte going;
        // An image that is sent while it still comes from somewhere else. Every part but the last has an even number of bytes, and 12 free bytes in front of it
        internal ushort Begin(Loaded l) { going = ctx[l.Pair]; ushort m = Command(going, 1, l.Cls, l.Sop, true); Data(going, l.B, l.Start, l.N - l.Start, false); return m; }
        internal void Part(byte[] b, int off, int n, bool last, long all) { Data(going, b, off, n, last); if (!last) return; Flush(); Used = Mono.Now; wait = (int)Math.Min(3600000, waits + all / 10000); }
        // How long an answer may take. The first conversation has a shorter limit
        internal void Limit(int ms) { wait = waits = ms; s.SendTimeout = ms; }

        // ---- receiving
        void Fill() { ip = il = 0; if (s.ReceiveTimeout != wait) s.ReceiveTimeout = wait; int k = tls != null ? tls.Read(ib, 0, ib.Length) : s.Receive(ib, 0, ib.Length, SocketFlags.None); if (k <= 0) throw new IOException("The PACS closed the connection"); il = k; }
        void Get(byte[] b, int off, int n) { while (n > 0) { if (ip == il) Fill(); int k = Math.Min(n, il - ip); Buffer.BlockCopy(ib, ip, b, off, k); ip += k; off += k; n -= k; } }
        byte ReadPdu(out int n)
        {
            Get(h6, 0, 6); long l = (uint)(h6[2] << 24 | h6[3] << 16 | h6[4] << 8 | h6[5]); if (l > 16 << 20 || h6[0] < 1 || h6[0] > 7) throw new IOException("Unexpected answer from the PACS"); n = (int)l; if (rx.Length < n) rx = new byte[n]; Get(rx, 0, n); if (h6[0] == 7) throw new IOException("The PACS cancelled the connection"); return h6[0];
        }
        // Something can be read without waiting
        public bool Ready { get { return pp < pn || ip < il || s.Available > 0; } }
        // The PACS has closed the connection or says something that nobody asked for. Only when no answer is expected
        public bool Gone { get { try { return pp < pn || ip < il || s.Poll(0, SelectMode.SelectRead); } catch (Exception) { return true; } } }
        readonly MemoryStream mc = new MemoryStream(), md = new MemoryStream();
        Dictionary<uint, byte[]> Answer(out byte[] data)
        {
            mc.SetLength(0); md.SetLength(0); Dictionary<uint, byte[]> r = null; data = null;
            while (true)
            {
                if (pp >= pn) { pp = 0; pn = 0; int n; byte t = ReadPdu(out n); if (t != 4) throw new IOException(t == 5 ? "The PACS closed the connection" : "Unexpected answer from the PACS"); pn = n; continue; }
                if (pp + 6 > pn) throw new IOException("Unexpected answer from the PACS"); int l = rx[pp] << 24 | rx[pp + 1] << 16 | rx[pp + 2] << 8 | rx[pp + 3]; if (l < 2 || l > pn - pp - 4) throw new IOException("Unexpected answer from the PACS"); byte f = rx[pp + 5]; ((f & 1) == 1 ? mc : md).Write(rx, pp + 6, l - 2); pp += 4 + l; if (mc.Length + md.Length > 64 << 20) throw new IOException("Unexpected answer from the PACS"); if ((f & 2) == 0) continue;
                if ((f & 1) == 1) { r = Parse(mc.ToArray()); int z = Num(r, 0x00000800); if (z >= 0 && z != 0x0101) continue; } else if (r == null) throw new IOException("Unexpected answer from the PACS"); else data = md.ToArray();
                Used = Mono.Now; return r;
            }
        }
        static Dictionary<uint, byte[]> Parse(byte[] b) { Dictionary<uint, byte[]> r = new Dictionary<uint, byte[]>(); int p = 0; while (p + 8 <= b.Length) { uint t = (uint)(b[p] | b[p + 1] << 8) << 16 | (uint)(b[p + 2] | b[p + 3] << 8); int l = BitConverter.ToInt32(b, p + 4); if (l < 0 || l > b.Length - p - 8) break; byte[] v = new byte[l]; Buffer.BlockCopy(b, p + 8, v, 0, l); r[t] = v; p += 8 + l; } return r; }
        static int Num(Dictionary<uint, byte[]> r, uint tag) { byte[] v; return r.TryGetValue(tag, out v) && v.Length >= 2 ? v[0] | v[1] << 8 : -1; }
        // The answer to one of the images. Which one is only decided by the number
        internal int Stored(out int id, out string comment)
        {
            byte[] d, v; Dictionary<uint, byte[]> r = Answer(out d); if (Num(r, 0x00000100) != 0x8001) throw new IOException("Unexpected answer from the PACS"); id = Num(r, 0x00000120); comment = r.TryGetValue(0x00000902, out v) ? Encoding.ASCII.GetString(v).Trim('\0', ' ') : ""; return Num(r, 0x00000900);
        }
        Dictionary<uint, byte[]> Reply(int field, ushort m, out byte[] d) { Dictionary<uint, byte[]> r = Answer(out d); if (Num(r, 0x00000100) != field || Num(r, 0x00000120) != m) throw new IOException("Unexpected answer from the PACS"); return r; }
        public static string Text(int st, string c) { string t = st >= 0xA700 && st < 0xA800 ? "The PACS is out of space" : (st >= 0xA800 && st < 0xAA00 ? "The PACS says the image does not match its type" : (st >= 0xC000 && st < 0xD000 ? "The PACS does not understand the image" : (st == 0x0122 ? "The PACS does not support the image type" : (st == 0x0124 ? "The PACS does not allow it" : (st == 0x0110 ? "The PACS had an internal error" : (st < 0 ? "The PACS did not say if it saved the image" : "The PACS refused the image")))))); return t + (st < 0 ? "" : " (" + st.ToString("X4") + ")") + (c.Length > 0 ? ": " + c : ""); }
        // The same in a few words, for the list of servers
        internal static string Short(int st) { return st >= 0xA700 && st < 0xA800 ? "out of space" : (st >= 0xA800 && st < 0xAA00 ? "does not match its type" : (st >= 0xC000 && st < 0xD000 ? "not understood" : (st == 0x0122 ? "type not supported" : (st == 0x0124 ? "not allowed" : (st == 0x0110 ? "internal error" : (st < 0 ? "no status" : "code " + st.ToString("X4"))))))); }
        public void Echo() { string p = "1.2.840.10008.1.1|" + ImplicitVr; if (!Accepts(p)) throw new IOException("The PACS does not accept a connection test"); ushort m = Command(ctx[p], 0x30, "1.2.840.10008.1.1", null, false); Flush(); byte[] d; if (Num(Reply(0x8030, m, out d), 0x00000900) != 0) throw new IOException("The PACS did not accept the connection test"); }
        public const string FindClass = "1.2.840.10008.5.1.4.1.2.2.1";
        // At most max answers: a PACS that misunderstands the question could send its whole archive
        public List<Dictionary<uint, byte[]>> Find(SortedDictionary<uint, string> q, int max = int.MaxValue)
        {
            byte id = ctx[FindClass + "|" + ImplicitVr]; MemoryStream m = new MemoryStream(); byte[] h = new byte[8];
            foreach (KeyValuePair<uint, string> k in q) { byte[] v = A(k.Value); if (v.Length % 2 == 1) { Array.Resize(ref v, v.Length + 1); v[v.Length - 1] = (byte)(k.Key == 0x00080018 || k.Key == 0x0020000D || k.Key == 0x0020000E ? 0 : 32); } Put(h, 0, k.Key, v.Length); m.Write(h, 0, 8); m.Write(v, 0, v.Length); }
            byte[] b = m.ToArray(); ushort no = Command(id, 0x20, FindClass, null, true); Data(id, b, 0, b.Length, true); Flush(); List<Dictionary<uint, byte[]>> o = new List<Dictionary<uint, byte[]>>();
            while (true) { byte[] d; int st = Num(Reply(0x8020, no, out d), 0x00000900); if (st == 0xFF00 || st == 0xFF01) { if (d != null) o.Add(Parse(d)); if (o.Count > max) throw new IOException("The PACS sent too many answers"); continue; } if (st == 0) return o; throw new NoSearch("The PACS could not search (" + st.ToString("X4") + ")"); }
        }
        public void Release() { try { if (s != null) { wait = 3000; Raw(new byte[] { 5, 0, 0, 0, 0, 4, 0, 0, 0, 0 }, 0, 10); int n; ReadPdu(out n); } } catch (Exception) { } Close(); }
        // Tells the PACS to forget an image that was not finished
        public void Abort() { try { if (s != null) { s.SendTimeout = 500; if (s.Poll(0, SelectMode.SelectWrite)) Raw(new byte[] { 7, 0, 0, 0, 0, 4, 0, 0, 0, 0 }, 0, 10); } } catch (Exception) { } Close(); }
        // From another thread: whatever the connection waits for ends with an error
        public void Kill() { Socket x = s; if (x != null) try { x.Close(); } catch (Exception) { } }
        void Close() { try { if (tls != null) tls.Dispose(); } catch (Exception) { } tls = null; Socket x = s; if (x != null) { try { x.Close(); } catch (Exception) { } s = null; } }
        public void Dispose() { Close(); }
    }

    // A file that is read while the one before it is being sent. Large files are read in parts, always one part ahead of the network
    sealed class Loaded
    {
        public const int Front = 1024; const int Whole = 8 << 20, Part = 2 << 20;
        public Work W; public byte[] B; public int Start, N; public string Error = "", Cls = "", Ts = "", Sop = "", Pair = ""; public SafeFileHandle Rest; public long RestLen; public bool Retry, Disk, Cutoff, Need, Spoiled, Bare, Copy; public string Veil = "", Bar = ""; public readonly ManualResetEventSlim Ready = new ManualResetEventSlim(false);
        readonly Head H = new Head(); static readonly byte[] none = new byte[0]; bool pad; long pixels; uint pixelLen; Ahead a1, a2;
        sealed class Ahead { public byte[] B; public int N; public string Error; public readonly ManualResetEventSlim Ready = new ManualResetEventSlim(false); }
                // CHECKSUM OF A CORRECTED COPY. Known: State has a checksum of the file, Should: what it is. It covers the bytes of the file from the first to the last, before anything is changed or converted.
        // Up to 8 MB it has been compared when Press is called. For larger files the parts are added when they are read, and the last part is never handed out if it is wrong.
        // Code that reads the rest of a large file by itself (instead of More) must do the same: Reset, Add every byte, compare with Should, and set Spoiled and Error when they differ
        public bool Known; public ulong Should; readonly Hash64 sum = new Hash64(); int again; public const string SpoiledWhy = "The corrected copy is damaged. Run the correction again.";
        void Spoil() { Spoiled = true; Error = SpoiledWhy; }
        public void Read(string path, Key want)
        {
            Error = ""; back = again = 0; Spoiled = Bare = false; Cutoff = frag = Retry = Disk = pad = Pressed = false; Start = N = 0; RestLen = 0; int err; SafeFileHandle f = null;
            try
            {
                f = Win.OpenRead(path, out err); if (f.IsInvalid) { Error = Win.Text(err); Disk = true; Retry = err != 2 && err != 3 && err != 5; return; } if (!Stamp(f, out size0, out time0)) { Error = "The file cannot be read"; Disk = Retry = true; return; }
                long len = size0; bool big = len > Whole; int n = (int)Math.Min(len, big ? Part : Whole); Kind k;
                if (big) { H.B = new byte[65536]; k = H.Load(f); if (k != Kind.Ok && Known) { Spoil(); return; } if (k != Kind.Ok) { Error = H.Why.Length > 0 ? H.Why : "The file is damaged"; return; } if (!Win.Seek(f, 0)) { Error = "The file cannot be read"; Disk = Retry = true; return; } }
                B = Pool.Rent(n + 16); N = Win.Read(f, B, 0, n); if (N < n || !big && !Untouched(f)) { Error = "The file is being changed"; Retry = true; return; }
                if (Known && !big) { sum.Reset(); sum.Add(B, 0, N); if (sum.Value != Should) { Spoil(); return; } }
                if (!big) { k = H.Load(B, N); if (k != Kind.Ok) { Error = H.Why.Length > 0 ? H.Why : "The file is damaged"; return; } }
                if (H.Guessed || H.Find(0x00020010) < 0 && H.PixelLen == 0xFFFFFFFF) { Error = "The file does not say correctly how the image is stored"; return; }
                Ts = H.Ts; Start = H.DataStart; if (H.Deflated) { Ts = Assoc.Deflated; int p = 132; while (p + 12 < N && B[p] == 2 && B[p + 1] == 0) { bool lg = B[p + 4] == 79 || B[p + 4] == 85 && B[p + 5] == 78; p += lg ? 12 + BitConverter.ToInt32(B, p + 8) : 8 + (B[p + 6] | B[p + 7] << 8); if (p < 0) break; } Start = p; }
                if (Start < 0 || Start >= N) { Error = "The file header is too large"; return; }
                Cls = H.Str(0x00080016); Sop = H.Str(0x00080018); pixels = H.Deflated ? -1 : H.PixelPos; pixelLen = H.PixelLen; if (Cls.Length == 0 || Sop.Length == 0) { Error = "The image has no type or ID"; return; }
                if (!Scanner.SopOf(H).Equals(want)) { Error = "The file has changed since the scan"; return; } if (Veil.Length > 0 && H.Str(0x00120063) != Veil) { Bare = true; Error = State.BareWhy; return; } if (Copy && Veil.Length == 0 && Anon.Stale(H.Str(0x00120063))) { Bare = true; Error = State.OldWhy; return; }
                RestLen = len - N; if (big && (N - Start & 1) == 1) { N--; RestLen++; } if (big) { Win.Seek(f, N); Rest = f; f = null; }
                if (!H.Deflated && pixelLen == 0xFFFFFFFF && pixels > 0) { frag = true; ended = false; have = 0; skip = Math.Max(0, pixels - N); if (pixels < N && !Walk(B, (int)pixels, N - (int)pixels) || !big && !ended) { Cutoff = true; Error = "The image is cut off or damaged: its end is missing"; if (Known) Spoil(); return; } }
                if (Known && big) { sum.Reset(); sum.Add(B, 0, N); }
                pad = (N - Start + RestLen & 1) == 1; if (pad && !big) B[N++] = 0; Pair = Cls + "|" + Ts;
            }
            catch (DmException e) { Error = e.Message; Disk = Retry = true; }
            catch (OutOfMemoryException) { Error = "There is not enough memory for the file"; Retry = true; }
            catch (Exception) { Error = "The file is damaged"; }
            finally { H.B = none; if (f != null) f.Dispose(); if (Error.Length > 0) Free(); }
        }
        // An image that is already in memory, read by h. b: a whole file with at least 16 free bytes after n, start: where the tags begin
        internal void Hold(byte[] b, int start, int n, Head h, string cls, string sop, string ts) { Error = ""; Cutoff = frag = Retry = Disk = Pressed = Need = Spoiled = Known = false; Rest = null; RestLen = 0; B = b; Start = start; N = n; Cls = cls; Sop = sop; Ts = ts; Pair = cls + "|" + ts; pixels = h.Deflated ? -1 : h.PixelPos; pixelLen = h.PixelLen; pad = (n - start & 1) == 1; if (pad) B[N++] = 0; }
        // Size and time when the file was opened. A file that is written to while it is sent would become a mix of two images
        [DllImport("kernel32", SetLastError = true)] static extern bool GetFileInformationByHandle(SafeFileHandle h, [Out] byte[] b);
        long size0, time0; readonly byte[] info = new byte[52];
        bool Stamp(SafeFileHandle f, out long size, out long time) { size = time = 0; if (!GetFileInformationByHandle(f, info)) return false; time = BitConverter.ToInt64(info, 20); size = (long)BitConverter.ToUInt32(info, 32) << 32 | BitConverter.ToUInt32(info, 36); return true; }
        bool Untouched(SafeFileHandle f) { long s, t; return Stamp(f, out s, out t) && s == size0 && t == time0; }
        // Follows the parts of a compressed image to the mark at the end. An image without that mark is never sent completely
        bool frag, ended; long skip; int have, back; readonly byte[] hd = new byte[8];
        bool Walk(byte[] b, int p, int n)
        {
            while (n > 0 && !ended)
            {
                if (skip > 0) { int k = (int)Math.Min(skip, n); p += k; n -= k; skip -= k; continue; } hd[have++] = b[p++]; n--; if (have < 8) continue; have = 0; uint len = BitConverter.ToUInt32(hd, 4);
                if (hd[0] != 0xFE || hd[1] != 0xFF || hd[3] != 0xE0) return false; if (hd[2] == 0xDD) ended = true; else if (hd[2] == 0 && len != 0xFFFFFFFF) skip = len; else return false;
            }
            return true;
        }
        void Fetch(Ahead a)
        {
            if (a.B == null) a.B = Pool.Rent(Front + Part + 16); a.Ready.Reset(); a.Error = null; int n = (int)Math.Min(Part, RestLen); a.N = n; RestLen -= n; SafeFileHandle f = Rest; bool end = RestLen == 0;
            ThreadPool.UnsafeQueueUserWorkItem(delegate(object o) { try { if (Win.Read(f, a.B, Front, n) < n) a.Error = "The file became shorter while it was sent"; else if (end && !Untouched(f)) a.Error = "The file was changed while it was sent"; else if (Known && Summed(a.B, n, end)) { Spoiled = true; a.Error = SpoiledWhy; } } catch (Exception e) { a.Error = e is DmException ? e.Message : "The file cannot be read"; } finally { a.Ready.Set(); } }, null);
        }
        // The parts are read one after the other, so they come in the right order. True when the file is not what it should be
        bool Summed(byte[] b, int n, bool end) { sum.Add(b, Front + again, n - again); again = 0; return end && sum.Value != Should; }
        // The next part of a large file, with room for headers in front of it
        internal byte[] More(out int n, out bool last)
        {
            if (a1 == null) { a1 = new Ahead(); a2 = new Ahead(); } if (first) { first = false; Fetch(a1); } a1.Ready.Wait(); if (a1.Error != null) throw new DmException(a1.Error);
            Ahead x = a1; last = RestLen == 0; n = x.N; int b0 = back; back = 0; if (frag && (!Walk(x.B, Front + b0, n - b0) || last && !ended)) { Cutoff = true; if (Known) Spoil(); throw new DmException(Known ? SpoiledWhy : "The image is cut off or damaged: its end is missing"); } if (last) { if (pad) x.B[Front + n++] = 0; first = true; } else Fetch(a2); a1 = a2; a2 = x; return x.B;
        }
        bool first = true;
        public void Free() { foreach (Ahead a in new Ahead[] { a1, a2 }) if (a != null) { if (a.B != null) { a.Ready.Wait(); Pool.Return(a.B); a.B = null; } a.Error = null; } first = true; if (Rest != null) { Rest.Dispose(); Rest = null; } Pool.Return(B); B = null; RestLen = 0; }

        // THE PLACE TO CHANGE AN IMAGE BEFORE IT IS SENT. Target.Press is called here, on the thread that reads ahead, when the file has been read and checked.
        // It may read B from Start to N (and Rest, for a file over 8 MB) and calls Replace with the new data set, or does nothing. Takes(ts): does this server accept that format? Unknown counts as no
        public Func<string, bool> Takes; public bool Pressed;
        // b: from Pool.Rent (it is given back by itself) with at least 512 free bytes in front of start, so that nothing has to be copied, and 1 byte after the end
        public void Replace(byte[] b, int start, int n, string ts) { if (Rest != null) { Rest.Dispose(); Rest = null; } if (b != B) Pool.Return(B); B = b; Start = start; N = start + n; RestLen = 0; pad = false; if ((n & 1) == 1) B[N++] = 0; pixels = -1; Ts = ts; Pair = Cls + "|" + ts; Pressed = true; }

        // The same for changed tags: head takes the place of everything in B before from, the pixels after it are kept and still read in parts. from may not be after the pixels
        public void ReplaceHead(byte[] head, int count, int from)
        {
            if (from < Start || from > N) throw new DmException("The tags cannot be changed"); int n = N - from; if (pad && Rest == null) n--; int to = from - count;
            if (to >= 0) Buffer.BlockCopy(head, 0, B, to, count); else { byte[] b = Pool.Rent(512 + count + n + 16); Buffer.BlockCopy(head, 0, b, 512, count); Buffer.BlockCopy(B, from, b, 512 + count, n); Pool.Return(B); B = b; to = 512; }
            if (pixels >= 0) pixels += to + count - from; Start = to; N = to + count + n; if (Rest != null && (N - Start & 1) == 1) { N--; RestLen++; if (!Win.Seek(Rest, Win.Size(Rest) - RestLen)) throw new DmException("The file cannot be read"); again = 1; if (frag) back = 1; }
            pad = (N - Start + RestLen & 1) == 1; if (pad && Rest == null) B[N++] = 0;
        }
        // For a PACS that only takes the simplest format: the tags are written again without their types. The pixels are not touched
        public bool Simplify() { return Simplify(false); }
        // part: the rest of the image has not come yet. The one who sends it checks that nothing follows the pixels
        internal long Pixels { get { return pixels < 0 || pixelLen == 0xFFFFFFFF ? -1 : pixels + pixelLen - Start; } }
        internal bool Simplify(bool part)
        {
            if (Ts != Assoc.ExplicitVr || pixels <= Start || pixels > N || pixelLen == 0xFFFFFFFF) return false; long after = N + RestLen + (Rest != null && pad ? 1 : 0) - pixels; if (!part && after != pixelLen && after != (long)pixelLen + (pixelLen & 1)) return false;
            using (MemoryStream o = new MemoryStream()) { if (!Plain(o, Start, (int)pixels, 0) || o.Length > pixels) return false; Start = (int)(pixels - o.Length); Buffer.BlockCopy(o.GetBuffer(), 0, B, Start, (int)o.Length); } Ts = Assoc.ImplicitVr; Pair = Cls + "|" + Ts; return true;
        }
        static void Out(MemoryStream o, byte[] b, int tag, uint len) { o.Write(b, tag, 4); o.Write(BitConverter.GetBytes(len), 0, 4); }
        static readonly byte[] itemEnd = { 0xFE, 0xFF, 0x0D, 0xE0 }, seqEnd = { 0xFE, 0xFF, 0xDD, 0xE0 };
        bool Plain(MemoryStream o, int p, int end, int depth) { return Tags(o, ref p, end, depth, false) && p == end; }
        bool Tags(MemoryStream o, ref int p, int end, int depth, bool open)
        {
            if (depth > 40) return false;
            while (p < end)
            {
                if (p + 8 > end) return false; int g = B[p] | B[p + 1] << 8, e = B[p + 2] | B[p + 3] << 8; if (g == 0xFFFE) { if (!open || e != 0xE00D) return false; p += 8; return true; }
                int at = p; int vr = B[p + 4] << 8 | B[p + 5]; if (B[p + 4] < 65 || B[p + 4] > 90) return false; uint len; bool lg; switch (vr) { case 0x4F42: case 0x4F44: case 0x4F46: case 0x4F4C: case 0x4F56: case 0x4F57: case 0x5351: case 0x5356: case 0x5543: case 0x554E: case 0x5552: case 0x5554: case 0x5556: lg = true; break; default: lg = false; break; }
                if (lg) { if (p + 12 > end) return false; len = BitConverter.ToUInt32(B, p + 8); p += 12; } else { len = (uint)(B[p + 6] | B[p + 7] << 8); p += 8; }
                if (depth == 0 && g == 0x7FE0) { if (p != end) return false; Out(o, B, at, len); return true; }
                if (vr == 0x5351) { Out(o, B, at, 0xFFFFFFFF); int stop = len == 0xFFFFFFFF ? end : p + (int)Math.Min(len, int.MaxValue / 2); if (stop > end || !Items(o, ref p, stop, depth, len == 0xFFFFFFFF)) return false; Out(o, seqEnd, 0, 0); continue; }
                if (len > (uint)(end - p)) return false; if (e != 0) { Out(o, B, at, len); o.Write(B, p, (int)len); } p += (int)len;   // group lengths would be wrong now and are not needed
            }
            return !open;
        }
        bool Items(MemoryStream o, ref int p, int end, int depth, bool open)
        {
            while (p < end)
            {
                if (p + 8 > end || (B[p] | B[p + 1] << 8) != 0xFFFE) return false; int e = B[p + 2] | B[p + 3] << 8; uint len = BitConverter.ToUInt32(B, p + 4); int at = p; p += 8; if (e == 0xE0DD) return open; if (e != 0xE000) return false;
                Out(o, B, at, 0xFFFFFFFF); bool un = len == 0xFFFFFFFF; if (!un && len > (uint)(end - p)) return false; int stop = un ? end : p + (int)len; if (!Tags(o, ref p, stop, depth + 1, un)) return false; Out(o, itemEnd, 0, 0);
            }
            return !open;
        }
    }

    // Is it an ordinary hard disk, that has to move its arm between files? Not known for a network folder: no
    static class Disk
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string p, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr t);
        [DllImport("kernel32", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] a, int an, byte[] b, int bn, out int got, IntPtr o);
        public static bool Seeks(string path)
        {
            try { if (path.Length < 2 || path[1] != ':') return false; using (SafeFileHandle h = CreateFileW(@"\\.\" + path.Substring(0, 2), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) { if (h.IsInvalid) return false; byte[] q = new byte[12], r = new byte[12]; q[0] = 7; int n; return DeviceIoControl(h, 0x2D1400, q, 12, r, 12, out n, IntPtr.Zero) && n >= 9 && r[8] != 0; } } catch (Exception) { return false; }
        }
    }

    // Finds the number of connections that gives the best speed. Doubles while it helps, then tries more or fewer now and then, more and more seldom while nothing changes.
    // The speed jumps up and down on a computer that has other things to do, so a try that did not help is soon made again, and it never goes below Low by itself. Only a PACS that says that it has too much to do gets fewer
    sealed class Flow
    {
        const int Low = 8; public volatile int Target; readonly int min, max; double from, work, best, until, hold = 2; long done; int phase, before; bool up = true; double slowed = -9;
        public Flow(int start, int min, int max) { this.min = min; this.max = max; Target = Math.Max(min, Math.Min(start, max)); }
        void Set(int n, double now) { Target = Math.Max(min, Math.Min(max, n)); from = now + 0.3; }
        void Rest(double now, bool changed) { phase = 1; hold = changed ? 2 : Math.Min(300, hold * 1.6); until = now + hold; }
        // steady: the connections are what limits the speed, not a limit, a pause or an empty queue
        public void Tick(double now, double w, long d, bool steady)
        {
            if (min >= max) return; if (!steady) { from = now + 0.2; work = w; done = d; return; } if (now < from) { work = w; done = d; return; }
            double s = now - from; if (s < (phase == 0 ? 0.6 : 1.5) || d - done < 3 * Target && s < 30) return; double v = (w - work) / s; from = now; work = w; done = d; if (v <= 0) return; int t = Target;
            if (phase == 0) { if (v > best * 1.1) { best = v; if (t >= max) Rest(now, true); else { before = t; Set(t * 2, now); } } else { Set(before, now); Rest(now, true); } }
            else if (phase == 1)
            {
                bool slow = v < best * 0.6; best = best == 0 || slow ? v : best * 0.6 + v * 0.4; if (!slow && now < until) return; if (slow) { hold = 2; up = true; }
                before = t; if (up && t >= max) up = false; if (!up && t <= Math.Max(min, Low)) up = true; if (up && t >= max) { Rest(now, false); return; } phase = up ? 2 : 3; Set(up ? t + Math.Max(1, t / 2) : t - Math.Max(1, t / 4), now); up = !up;
            }
            else if (phase == 2) { if (v > best * 1.05) { best = v; up = true; if (t >= max) Rest(now, true); else { before = t; Set(t + Math.Max(1, t / 2), now); } } else { Set(before, now); Rest(now, false); } }
            else { if (v > best * 1.02) { best = v; Rest(now, true); } else { Set(before, now); Rest(now, false); } }
        }
        // The PACS says that it has too much to do
        public void Slow(double now) { if (min >= max || now - slowed < 2) return; slowed = now; Set(Target * 3 / 4, now); best = 0; Rest(now, true); hold = 10; until = now + hold; up = true; }
    }

    // One of the servers in a PACS. Several servers share the same work.
    public sealed class Node
    {
        public string Host; public int Port; public double Weight = 50; public double MaxPerSecond, MaxGbDay; public volatile bool Down; public string Message = "", Note = ""; public long Sent, Bytes, DayBytes; public DateTime Day = DateTime.Today, RetryAt; public volatile int Open; public int Index; public double Rate, MbRate;
        public string Address { get { return Host + ":" + Port; } } public int Connections { get { return Flow == null ? 0 : Math.Min(Limit, Math.Min(Flow.Target, Cap)); } } public volatile int Limit = int.MaxValue; public int Start;   // Limit: may be changed at any time. Start: connections to begin with, from an earlier job
        // Trouble: it answers but does not save anything. One image at a time is tried until that works again
        public volatile bool Trouble; internal double Taken; internal double Tokens = 1; internal DateTime TokenAt = Mono.Now; internal readonly Dictionary<string, DateTime> AeNo = new Dictionary<string, DateTime>(); internal readonly HashSet<string> BadAe = new HashSet<string>(), GoodAe = new HashSet<string>(), Plain = new HashSet<string>(); internal readonly Dictionary<string, bool> Takes = new Dictionary<string, bool>(); internal Flow Flow; internal volatile int Cap = int.MaxValue; internal DateTime CapAt, CapNo; internal double CapWait = 3; internal int CapStep = 1; internal bool Idle, WasDown; internal volatile bool NoWindow, WindowOk;
        internal int Fails, Streak, Patience = 50, Flying; internal long FlyBytes, lastS, lastB; internal double Backoff; internal DateTime Starved, LastOk, BadSince, DownSince, Reached, ProbeAt; internal bool Full; internal readonly Dictionary<int, long> Codes = new Dictionary<int, long>(); internal string AnyAe = "";
        public static Node Make(string host, int port, double weight, double perSecond, double gbDay, long dayBytes) { Node n = new Node(); n.Host = host; n.Port = port; n.Weight = weight; n.MaxPerSecond = perSecond; n.MaxGbDay = gbDay; n.DayBytes = dayBytes; return n; }
    }
    // One common count of the connections to each server, for everything that shares the user's limit (Auto send and PACS to PACS). A place is taken before a connection is opened and given back when it is closed,
    // so the limit cannot be passed however late anybody hears about a change. Share only says who may have how many, and who has too many closes what is too much
    public sealed class Seats
    {
        static readonly Dictionary<string, Seats> all = new Dictionary<string, Seats>(StringComparer.OrdinalIgnoreCase); public static volatile int Most = -1;   // the user's limit now, 0 = none. -1: what each of them was started with
        public static volatile int TurnMs = 3000; public static volatile ConcurrentQueue<string> Trace; static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        internal readonly List<Seat> L = new List<Seat>(); internal string Name; internal int Open; internal bool Tight; long nr; internal long Next() { return ++nr; } static long Ms { get { return clock.ElapsedMilliseconds; } }
        public static Seat Join(string host, int port, string who, int most, bool rest) { string k = host.Trim() + ":" + port; Seats s; lock (all) if (!all.TryGetValue(k, out s)) { s = new Seats(); s.Name = k; all[k] = s; } Seat x = new Seat(); x.S = s; x.Who = who; x.Own = most; x.Rest = rest; lock (s.L) s.L.Add(x); return x; }
        public static int OpenAt(string host, int port) { Seats s; lock (all) if (!all.TryGetValue(host + ":" + port, out s)) return 0; lock (s.L) return s.Open; }
        // The user's limit now, for somebody that was started with own. 0 = none
        public static int Now(int own) { int m = Most; return m >= 0 ? m : Math.Max(0, own); }
        internal static void Note(Seat x, string what) { ConcurrentQueue<string> q = Trace; if (q != null) q.Enqueue(clock.ElapsedMilliseconds + "|" + x.S.Name + "|" + x.Who + "|" + what + "|" + x.Open + "|" + x.S.Open); }
        internal int Limit() { int m = Most; if (m >= 0) return m; m = 0; foreach (Seat x in L) if (x.Own > 0 && (m == 0 || x.Own < m)) m = x.Own; return m; }
        internal int Share(Seat s)
        {
            int most = Limit(), n = 0, at = -1; Tight = false; if (most <= 0) return int.MaxValue; foreach (Seat x in L) if (x.Wants && !x.Gone) { if (x == s) at = n; n++; } if (at < 0) return n > 0 ? 0 : most; if (n == 1) return most;
            if (most >= n) { int part = most / n; return s.Rest ? most - part * (n - 1) : part; }
            Tight = true; return Turn(s, most);
        }
        // Fewer places than those who want one: they take turns. A turn begins when somebody gets a place, not by the clock: what is on its way when it is over can take longer than a turn to finish.
        // Whoever has had its turn gives the place back before it can have it again, and the one that has waited longest is next. Nobody gives a place back for nothing: only as many do as there are others that wait
        int Turn(Seat s, int most)
        {
            long now = Ms, turn = Math.Max(1, TurnMs); int held = 0, waits = 0, free = most - Open; foreach (Seat x in L) if (x.Wants && !x.Gone && x.Open > 0) held++;
            foreach (Seat x in L)
            {
                if (!x.Wants || x.Gone || x.Open > 0) continue; if (x.Empty || Before(x, false) >= free) x.Offer = -1; else if (x.Offer < 0) x.Offer = now;
                else if (now - x.Offer >= turn) { x.Offer = -1; x.Missed = now; x.Nr = Next(); Note(x, "missed"); }   // it was its turn, but it did not take the place. The next one gets it, and for a while nobody gives a place back for its sake
                if (!x.Empty && (x.Missed < 0 || now - x.Missed >= 10 * turn)) waits++;
            }
            if (s.Open == 0) return !s.Empty && Before(s, false) < free ? 1 : 0; int older = Before(s, true); if (held - 1 - older >= most) return 0;   // the limit is lower than it was
            return now - s.Since >= turn && older < waits - Math.Max(0, most - held) ? 0 : 1;
        }
        // How many there are before it: of those that have a place, or of those that wait for one
        int Before(Seat s, bool open) { int n = 0; foreach (Seat x in L) if (x != s && x.Wants && !x.Gone && x.Open > 0 == open && (open || !x.Empty) && x.Nr < s.Nr) n++; return n; }
        internal void Took(Seat x) { if (x.Open++ == 0) { x.Nr = Next(); x.Since = Ms; x.Offer = x.Missed = -1; } Open++; }
        internal void Gave(Seat x, int left) { Open += left - x.Open; x.Open = left; if (left == 0) { x.Nr = Next(); x.Offer = -1; } }
    }
    // What one job has at one server. Wants: it is running. Empty: right now it could not use a place, because nothing has come yet or the server is down, so nobody takes turns with it. Rest: gets what is left when the limit cannot be divided evenly
    public sealed class Seat
    {
        internal Seats S; public string Who; public int Own, Open; public bool Rest, Gone; internal long Nr, Since, Offer = -1, Missed = -1; public volatile bool Empty; volatile bool wants; int told = -1; public bool Wants { get { return wants; } set { if (wants == value) return; lock (S.L) { wants = value; if (value && Open == 0) { Nr = S.Next(); Offer = Missed = -1; } Seats.Note(this, value ? "wants" : "rests"); } } }
        public int Share { get { lock (S.L) { int n = S.Share(this); if (n != told) { told = n; Seats.Note(this, "share " + (n == int.MaxValue ? "all" : n.ToString())); } return n; } } }
        bool Fits() { int m = S.Limit(); return m <= 0 || S.Open < m && Open < S.Share(this); }
        public bool May { get { lock (S.L) return Fits(); } }
        public bool Enter() { lock (S.L) { if (Gone || !Fits()) return false; S.Took(this); Seats.Note(this, "open"); return true; } }
        public void Leave() { lock (S.L) { if (Open == 0) return; S.Gave(this, Open - 1); Seats.Note(this, "close"); if (Gone && Open == 0) S.L.Remove(this); } }
        // For Auto send, whose connections are opened by the ordinary sending: places are taken before it is told that it may use them, and given back when it has no more connections than it may have.
        // A connection that is just being opened is not in open yet, so it is half a second before a place is given back. Returns how many it may have now
        // When turns are taken, one that was never seen open since the place was taken can still be on its way, so it is given a turn to come
        int calm = -1; bool seen; internal int Hold(int open)
        {
            lock (S.L)
            {
                int most = S.Limit(), was = Open, may; if (most <= 0) { if (Open == 0) Nr = S.Next(); S.Open += open - Open; Open = open; calm = -1; return int.MaxValue; } may = Share; if (Open <= may) { calm = -1; while (Open < may && S.Open < most) { S.Took(this); seen = false; } if (open >= Open) seen = true; }
                else if (open >= Open) { calm = -1; seen = true; } else if (calm < 0) calm = Environment.TickCount & int.MaxValue; else if ((Environment.TickCount & int.MaxValue) - calm > (seen || !S.Tight ? 500 : Math.Max(500, Seats.TurnMs))) { S.Gave(this, Math.Max(may, open)); calm = -1; }
                if (Open != was) Seats.Note(this, "holds"); return Math.Min(may, Open);
            }
        }
        // The job is over. What is still open counts until it is closed
        public void Quit() { lock (S.L) { if (Gone) return; Gone = true; wants = false; Seats.Note(this, "gone"); if (Open == 0) S.L.Remove(this); } }
    }
    public sealed class Target { public string Calling = "", Thumb = ""; public bool Tls; public int Timeout = 60, Retries = 3, Connections = 0; public double MaxPerSecond; public string Share = "auto"; public List<Node> Nodes = new List<Node>(); internal Action<Loaded> Press; internal string PressTs = ""; public int Window = 16, RetrySeconds = 30; public double EndMinutes = 10; }
    // Share: auto, even, weight, reserve. Window: images on their way on one connection, only if the PACS offers it. EndMinutes: how long the very last images may be refused before they are given up

    // Images Next to End in the list belong to the same study and AE title
    sealed class Unit { public string Ae; public int Next, End; }
    sealed class Work { public Rec R; public string Ae; public int Tries, Cuts, Avoid = -1; public ulong No; public DateTime AvoidTo; public long Mark = -1; public bool Full, Was, Maybe; public ulong Out; public string Why = ""; public long Size { get { return R.Size; } } }

    // Sorts millions of images into studies with one small number per image
    sealed class Groups
    {
        public Rec[] Recs = new Rec[0]; public Unit[] Units = new Unit[0]; public readonly Dictionary<string, int> Pairs = new Dictionary<string, int>(); public long NoAe;
        // Files with the same image ID as another file. Differ: those that are not the same image although the ID says so. Alone: the other file is not in the list
        public long Same, Alone; public readonly List<Rec> Differ = new List<Rec>();
        static bool Alike(Rec a, Rec b) { return a.Size == b.Size && (a.M == b.M || a.M != null && b.M != null && a.M.Study == b.M.Study && a.M.PatientId == b.M.PatientId && a.M.Patient == b.M.Patient && a.M.Ts == b.M.Ts && a.M.Sop == b.M.Sop); }
        void Twins(IEnumerable<Rec> files, List<Rec> dup, Func<bool> stop)
        {
            if (dup.Count == 0) return; Dictionary<Key, Rec> first = new Dictionary<Key, Rec>(); foreach (Rec r in dup) first[r.Sop] = null; int looked = 0; foreach (Rec r in files) { if ((++looked & 0xFFFF) == 0 && stop()) return; if (r.Ok && !r.Dup && first.ContainsKey(r.Sop)) first[r.Sop] = r; }
            foreach (Rec r in dup) { Rec o = first[r.Sop]; if (o == null) Alone++; else if (Alike(r, o)) Same++; else Differ.Add(r); }
        }
       
        public Groups(IEnumerable<Rec> files, Func<Rec, bool> use, Dictionary<string, string> ae, string defaultAe, bool needAe, Func<bool> stop, Action<long> seen)
        {
            List<Rec[]> parts = new List<Rec[]>(); Rec[] part = null; int at = 0; long total = 0, looked = 0; List<string> aes = new List<string>(); List<int> count = new List<int>(); Dictionary<string, Dictionary<string, int>> by = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal); Dictionary<Meta, int> unit = new Dictionary<Meta, int>(); Meta last = null; int u = -1; List<Rec> dup = new List<Rec>();
            foreach (Rec r in files)
            {
                if ((++looked & 0xFFFF) == 0) { if (stop()) return; seen(looked); } if (r.Kind == Kind.Clash) { if (!r.HasCopy) Differ.Add(r); continue; } if (r.Dup) { if (r.Ok) dup.Add(r); continue; } if (!use(r)) continue;
                if (r.M != last)
                {
                    last = r.M; if (!unit.TryGetValue(last, out u))
                    {
                        string a; if (!ae.TryGetValue(last.Place, out a) || a.Length == 0) a = defaultAe; if (a.Length == 0 && needAe) u = -1;
                        else { Dictionary<string, int> d; if (!by.TryGetValue(a, out d)) by[a] = d = new Dictionary<string, int>(StringComparer.Ordinal); if (!d.TryGetValue(last.Study, out u)) { u = count.Count; d[last.Study] = u; count.Add(0); aes.Add(a); } string p = last.Sop + "|" + last.Ts; int c; Pairs.TryGetValue(p, out c); Pairs[p] = c + 1; }
                        unit[last] = u;
                    }
                }
                if (u < 0) { NoAe++; continue; } if (part == null || at == part.Length) { part = new Rec[1 << 16]; at = 0; parts.Add(part); } part[at++] = r; count[u]++; total++;
            }
            Twins(files, dup, stop); by = null; int[] order = Enumerable.Range(0, count.Count).OrderBy(delegate(int i) { return aes[i]; }, StringComparer.Ordinal).ToArray(); int[] pos = new int[count.Count]; Units = new Unit[count.Count]; int sum = 0;
            for (int i = 0; i < order.Length; i++) { int k = order[i]; Unit x = new Unit(); x.Ae = aes[k]; x.Next = sum; pos[k] = sum; sum += count[k]; x.End = sum; Units[i] = x; }
            Recs = new Rec[total]; last = null; for (int i = 0; i < parts.Count; i++) { part = parts[i]; parts[i] = null; int n = i == parts.Count - 1 ? at : part.Length; for (int k = 0; k < n; k++) { Rec r = part[k]; if (r.M != last) { last = r.M; u = unit[last]; } Recs[pos[u]++] = r; } if (stop()) return; }
        }
    }

    public sealed class Reason { public string Text { get; set; } public long Count { get; set; } public Reason(string t, long n) { Text = t; Count = n; } }

    // Something that sends images. Done, Failed and Bytes of the Job are about images. What: the word in the report, "Send" or "Trial round". Answers: what the PACS said afterwards when the job also asked, otherwise null
    public interface ISending { string What { get; } IEnumerable<StudyRow> Answers { get; } }

    public sealed class Sender : Job, ISending
    {
        public string What { get { return "Send"; } } public IEnumerable<StudyRow> Answers { get { return null; } }
        // All studies for one AE title, in order. Studies that were only partly sent come back in Back
        sealed class Line { public string Ae; public int Head, Tail; public readonly Stack<Unit> Back = new Stack<Unit>(); }
        sealed class Bucket { public string Ae; public ulong No; public int Avoid; public readonly Queue<Work> Q = new Queue<Work>(); }
        struct Flight { public Work W; public int Id; }
        sealed class Lane { public volatile Assoc A; public Unit Cur; }
        const int Auto = 48;
        readonly Target t; readonly State state; readonly string root; IEnumerable<Rec> files; readonly Dictionary<string, string> ae; readonly string defaultAe; readonly object gate = new object();
        Rec[] recs = new Rec[0]; Unit[] units = new Unit[0]; readonly List<Line> lines = new List<Line>(); readonly List<Lane> lanes = new List<Lane>(); int studies = int.MaxValue; readonly Dictionary<string, Bucket> ready = new Dictionary<string, Bucket>(); readonly SortedDictionary<long, List<Work>> later = new SortedDictionary<long, List<Work>>(); long fresh, waiting, flying, confirmed; double average = 1e5; string[] pairs = new string[0]; double tokens = 1; DateTime tokenAt = Mono.Now, lastOk = Mono.Now; readonly HashSet<string> deadAe = new HashSet<string>(); volatile bool sourceGone, stuck; volatile string gone = "", lost = ""; DateTime goneAt; public int CopyWait = 600; readonly Random rnd = new Random(); readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        public double Rate, MbRate; public readonly List<double> History = new List<double>(); public Target Target { get { return t; } }
        // Prepared: the list is ready and Total is right. NoAe: images that are left out because no AE title is chosen for their clinic name
        public volatile bool Prepared; public long NoAe, Retried;
        public int Clinics { get { HashSet<string> h = new HashSet<string>(StringComparer.Ordinal); lock (gate) foreach (Lane l in lanes) { Unit u = l.Cur; if (l.A == null || u == null) continue; Rec r = recs[Math.Max(0, Math.Min(u.Next, u.End) - 1)]; if (r != null && r.M != null) h.Add(r.M.Place); } return h.Count; } }
        // Left: images that are still unsent when the job is done, because the PACS had no room for them. They are not errors
        public long Left;
        // Held: images that need a correction that is not done yet, or whose corrected copy is missing. They are never sent and are not in Total. Kept: corrected images that the PACS did not take because it already had an older version
        public long Held, Kept;
        // Of Kept: the PACS may have the corrected version already, because it was sent before without an answer. They do not count as sent: Verify only compares IDs, so it cannot tell the versions apart
        public long Unsure;
        // Out: checksum of a corrected version that is sent and not answered. Before the first one of a job a mark is saved on the disk, and it is taken away when all have been answered. If it is still there the program was stopped in between
        const string Going = "Corrected images are being sent"; readonly Rec mark = new Rec(); readonly object marking = new object(); volatile bool marked, before; int open;
        bool Mark() { if (marked) return true; lock (marking) { if (marked) return true; Key k = Key.New(); byte[] b = Encoding.ASCII.GetBytes(Going); k.Add(b, 0, b.Length); mark.Sop = k; before = state.WhyBad(mark) == Going; state.Bad(mark, Going); return marked = state.Safe(); } }
        void Leaves(Work w, ulong sum) { if (sum == 0) sum = 1; w.Maybe = w.Out == sum; if (w.Out == 0) Interlocked.Increment(ref open); w.Out = sum; }
        void Answered(Work w) { if (w.Out != 0) { w.Out = 0; Interlocked.Decrement(ref open); } w.Maybe = false; }
        // Files that are not sent because another file has the same image ID. Twins: they look the same (size and details, the pixels are not compared). Differ: they are not the same image. Lone: the other file is not among the chosen ones
        public long Twins, Lone; public List<Rec> Differ = new List<Rec>();
        readonly Dictionary<string, long> reasons = new Dictionary<string, long>();
        // Why images failed and how many, the most common first
        public List<Reason> Reasons { get { lock (reasons) return reasons.OrderByDescending(delegate(KeyValuePair<string, long> x) { return x.Value; }).Select(delegate(KeyValuePair<string, long> x) { return new Reason(x.Key, x.Value); }).ToList(); } }

        // ae: the AE title to send to for each clinic name in the files, "" = the default. The files are not looked at until the job runs
        public Sender(Target t, IEnumerable<Rec> files, Dictionary<string, string> ae, string defaultAe, string root, State state)
        {
            this.t = t; this.state = state; this.root = root; this.files = files; this.ae = ae; this.defaultAe = defaultAe ?? ""; Title = "Sending"; for (int i = 0; i < t.Nodes.Count; i++) t.Nodes[i].Index = i;
        }
        void Prepare()
        {
            Now = "Preparing the list"; Groups g = new Groups(files, delegate(Rec r) { if (!r.Ok || r.Dup || r.Sent) return false; if (Needs(r)) { Held++; return false; } return true; }, ae, defaultAe, true, delegate() { return Stop; }, delegate(long n) { Now = "Preparing the list: " + n.ToString("N0", CultureInfo.InvariantCulture) + " files"; }); files = null; if (Stop) return;
            recs = g.Recs; units = g.Units; NoAe = g.NoAe; Twins = g.Same; Lone = g.Alone; Differ = g.Differ; pairs = g.Pairs.OrderByDescending(delegate(KeyValuePair<string, int> x) { return x.Value; }).Select(delegate(KeyValuePair<string, int> x) { return x.Key; }).ToArray();
            for (int i = 0; i < units.Length; i++) { Line l = lines.Count > 0 ? lines[lines.Count - 1] : null; if (l == null || l.Ae != units[i].Ae) { l = new Line(); l.Ae = units[i].Ae; l.Head = i; lines.Add(l); } l.Tail = i + 1; }
            double sum = 0; foreach (Rec r in recs) sum += r.Size; average = Math.Max(1000, sum / Math.Max(1, recs.Length)); fresh = recs.Length; Total = recs.Length; if (NoAe > 0) Log.Enqueue("warn|" + NoAe + " images are left out: no AE title is chosen for their clinic name"); if (Held > 0) Log.Enqueue("warn|" + Held + " images are not sent: they still need a correction");
            if (Differ.Count > 0) Log.Enqueue("error|" + Differ.Count + " files are not sent: they have the same image ID as another file, but they are not the same image"); foreach (Rec r in Differ.Take(20)) Log.Enqueue("error|Not sent, same ID as another image: " + r.Path);
            if (Lone > 0) Log.Enqueue("warn|" + Lone + " files are not sent: they are duplicates of images that are not among the chosen ones"); if (Twins > 0) Log.Enqueue("info|" + Twins + " duplicates are left out (same ID, size and details)");
            Now = Total == 0 ? "There is nothing to send" : ""; Prepared = true;
        }
        bool Needs(Rec r) { return r.Need || state.Holds(r); }
        internal HashSet<Rec> Copies;   // On a computer that helps: which files are corrected copies. The images there are not marked as changed
        public Func<Rec, string> Bar;   // "" or why this image must not be sent, for reasons outside its own folder. Asked just before it is read
        // The copy was made before anonymising was chosen, or with other choices. The next correction makes it again
        void Bare(Work w, Node n, string why) { if (w.R.Changed != w.Was) { Back(w, n); return; } Keep(w, n, why); state.Need(w.R, why); }
        // The corrected copy is not there. The original has the old values, so it is never sent instead. The image is marked in the lists, so the next correction makes the copy again, also after a restart.
        // When the whole drive or share is away the copies are most likely fine: nothing is marked. Wait for it for CopyWait seconds, then go on with the other images and hold these, with the reason
        void Miss(Work w, Node n, string why)
        {
            if (w.R.Changed != w.Was) { Back(w, n); return; } string away = Away(w); if (away.Length > 0 && away != lost) { Off(away); Back(w, n); return; }
            if (away.Length > 0) { Keep(w, n, "The drive or share " + away + " with the corrected copy cannot be read. Connect it and send again"); return; }
            Keep(w, n, why); state.Need(w.R, NoCopy);
        }
        // The folder, drive or share that is away and has the file of this image, "" if it is there
        string Away(Work w)
        {
            if (root.Length > 0 && !Win.Exists(root)) return root; string p; try { p = state.PathOf(w.R, root); } catch (DmException e) { p = e.Message.StartsWith(NoCopy + ": ", StringComparison.Ordinal) ? e.Message.Substring(NoCopy.Length + 2) : ""; }
            string top = ""; if (p.StartsWith("\\\\", StringComparison.Ordinal)) { int i = p.IndexOf('\\', 2); if (i > 0) { i = p.IndexOf('\\', i + 1); if (i > 0) top = p.Substring(0, i + 1); } } else if (p.Length > 2 && p[1] == ':') top = p.Substring(0, 2) + "\\";
            return top.Length > 0 && !Win.Exists(top) ? top : "";
        }
        void Off(string folder) { lock (gate) if (!sourceGone) { gone = folder; goneAt = Mono.Now; sourceGone = true; } Say("source", "warn", "The folder cannot be read: " + folder + ". Continues when it is back", 5); }
        // It turned out during the job that the image needs a correction
        void Keep(Work w, Node n, string why) { lock (gate) { n.Taken -= w.Size; Landed(w, n); Held++; Interlocked.Decrement(ref Total); } if (why.Length > 0) lock (reasons) { string key = why.StartsWith(NoCopy, StringComparison.Ordinal) ? NoCopy : why; long k; reasons.TryGetValue(key, out k); reasons[key] = k + 1; } Say(why.Length > 0 ? "nocopy" : "held", "warn", w.R.Path + " is not sent: " + (why.Length > 0 ? why : state.WhyNeed(w.R)), 5); }
        internal const string NoCopy = "The corrected copy is missing";

        // ---- messages. The same thing is only told now and then, with how many times it has happened
        sealed class Note { public int N, Held; public DateTime Next; public string Last, Level; }
        readonly Dictionary<string, Note> notes = new Dictionary<string, Note>();
        void Say(string key, string level, string text, int free)
        {
            lock (notes)
            {
                Note n; if (!notes.TryGetValue(key, out n)) { if (notes.Count >= 200) key = "other"; if (!notes.TryGetValue(key, out n)) { n = new Note(); notes[key] = n; } }
                n.Last = text; n.Level = level; if (++n.N <= free || Mono.Now >= n.Next) { n.Next = Mono.Now.AddMinutes(10); Log.Enqueue(level + "|" + text + (n.Held > 0 ? " (and " + n.Held + " more of the same kind)" : "")); n.Held = 0; } else n.Held++;
            }
        }
        void SayRest() { lock (notes) foreach (Note n in notes.Values) if (n.Held > 0) { Log.Enqueue(n.Level + "|" + n.Held + " more of the same kind, the last one: " + n.Last); n.Held = 0; } }

        // ---- who does what. Everything here is called with the lock held
        static bool Take(ref double tok, ref DateTime at, double rate, bool take) { if (rate <= 0) return true; DateTime now = Mono.Now; tok = Math.Min(Math.Max(1, rate / 4), tok + Math.Max(0, (now - at).TotalSeconds) * rate); at = now; if (tok < 1) return false; if (take) tok -= 1; return true; }
        bool DayFull(Node n) { if (n.Day != DateTime.Today) { n.Day = DateTime.Today; n.DayBytes = 0; } return n.MaxGbDay > 0 && n.DayBytes + n.FlyBytes >= n.MaxGbDay * 1e9; }
        bool Works(Node n) { return !n.Down && !n.Trouble && !DayFull(n); }
        // It has not been possible to use this server for so long that nothing waits for it any more
        bool Lost(Node n) { return n.Down && (Mono.Now - n.DownSince).TotalMinutes > t.EndMinutes; }
        static bool Never(Node n, string ae, ulong no) { return (no >> n.Index & 1) != 0 || n.BadAe.Contains(ae); }
        double Part(Node n) { return t.Share == "weight" ? n.Weight : 1; }
        // Which server may take the next image. Starved: its own speed limit has stopped it lately, so the others do not wait for it
        bool Turn(Node n)
        {
            if (!Works(n)) return false; if (t.Nodes.Count == 1 || t.Share == "auto") return true; if (t.Share == "reserve") { for (int i = 0; i < n.Index; i++) if (Works(t.Nodes[i])) return false; return true; }
            double w = Part(n); if (w <= 0) { foreach (Node o in t.Nodes) if (o != n && o.Weight > 0 && Works(o)) return false; return true; }
            double low = double.MaxValue; DateTime now = Mono.Now; foreach (Node o in t.Nodes) if (o != n && Part(o) > 0 && Works(o) && !o.Idle && !(o.Flying > 0 && (now - o.LastOk).TotalSeconds > 5) && (now - o.Starved).TotalSeconds > 2) low = Math.Min(low, o.Taken / Part(o)); return low == double.MaxValue || n.Taken / w <= low + 2.0 * Math.Max(4, n.Connections) * average / w;   // a lead of what the connections hold
        }
        // No other server that works can take it, so the rules for sharing do not matter
        bool Only(Node n, string ae, ulong no) { foreach (Node o in t.Nodes) if (o != n && !Never(o, ae, no) && Works(o)) return false; return true; }
        // After a break: a server does not have to catch up with what the others did meanwhile
        void Level(Node n) { double low = double.MaxValue; foreach (Node o in t.Nodes) if (o != n && Works(o) && Part(o) > 0) low = Math.Min(low, o.Taken / Part(o)); if (low < double.MaxValue && Part(n) > 0) n.Taken = Math.Max(n.Taken, low * Part(n)); }
        void Ready(Work w) { string k = w.No + "|" + w.Avoid + "|" + w.Ae; Bucket b; if (!ready.TryGetValue(k, out b)) { b = new Bucket(); b.Ae = w.Ae; b.No = w.No; b.Avoid = w.Avoid; ready[k] = b; } b.Q.Enqueue(w); }
        void Due() { long now = Mono.Now.Ticks; while (later.Count > 0) { KeyValuePair<long, List<Work>> f = later.First(); if (f.Key > now) return; later.Remove(f.Key); foreach (Work w in f.Value) Ready(w); } }
        Work Again(Node n, bool turn)
        {
            DateTime now = Mono.Now; foreach (KeyValuePair<string, Bucket> x in ready)
            {
                Bucket b = x.Value; if (Never(n, b.Ae, b.No) || !turn && !Only(n, b.Ae, b.No)) continue;
                if (b.Avoid == n.Index && b.Q.Peek().AvoidTo > now) { bool other = false; foreach (Node o in t.Nodes) if (o != n && !Never(o, b.Ae, b.No) && Turn(o)) other = true; if (other) continue; }
                Work w = b.Q.Dequeue(); if (b.Q.Count == 0) ready.Remove(x.Key); waiting--; return w;
            }
            return null;
        }
        Work Make(Unit u, int i) { Work w = new Work(); w.Ae = u.Ae; w.R = recs[i]; fresh--; return w; }
        // Every connection has its own study, because many PACS can only save one image at a time in a study
        Work New(Node n, Lane me, bool turn)
        {
            if (fresh == 0) return null; while (true)
            {
                Unit u = me.Cur; if (u != null && u.Next < u.End) { if (!Never(n, u.Ae, 0) && (turn || Only(n, u.Ae, 0))) return Make(u, u.Next++); PutBack(me); if (!Never(n, u.Ae, 0)) return null; } me.Cur = null;
                if (studies < int.MaxValue) { int open = 0; foreach (Lane o in lanes) if (o.Cur != null && o.Cur.Next < o.Cur.End) open++; if (open >= studies) Share(n, me, turn); }
                if (me.Cur == null) foreach (Line l in lines) { if (l.Head >= l.Tail && l.Back.Count == 0 || Never(n, l.Ae, 0) || !turn && !Only(n, l.Ae, 0)) continue; if (l.Back.Count > 0) me.Cur = l.Back.Pop(); else { me.Cur = units[l.Head]; units[l.Head++] = null; } break; }
                // Every study is started: help the others with the ones they are working on
                if (me.Cur == null) Share(n, me, turn); if (me.Cur == null) return null;
            }
        }
        void Share(Node n, Lane me, bool turn) { int most = 0; foreach (Lane o in lanes) { Unit c = o.Cur; if (o != me && c != null && c.End - c.Next > most && !Never(n, c.Ae, 0) && (turn || Only(n, c.Ae, 0))) { most = c.End - c.Next; me.Cur = c; } } }
        void PutBack(Lane me) { Unit u = me.Cur; me.Cur = null; if (u == null || u.Next >= u.End) return; foreach (Lane o in lanes) if (o.Cur == u) return; foreach (Line l in lines) if (l.Ae == u.Ae) { l.Back.Push(u); return; } }
        // An image from anywhere in the list, so that a group of bad images does not look like a broken server
        Work Some(Node n, Lane me)
        {
            for (int i = 0; i < 8 && fresh > 0; i++) { Line l = lines[rnd.Next(lines.Count)]; if (l.Head >= l.Tail || Never(n, l.Ae, 0)) continue; Unit u = units[l.Head + rnd.Next(l.Tail - l.Head)]; if (u.Next < u.End) return Make(u, --u.End); }
            return New(n, me, true) ?? Again(n, true);
        }
        Work Next(Node n, Lane me, bool probe)
        {
            lock (gate)
            {
                Due(); Work w; if (probe) { if (DayFull(n)) return null; w = Some(n, me); }
                else
                {
                    if (!Works(n)) return null; if (!Take(ref n.Tokens, ref n.TokenAt, n.MaxPerSecond, false)) { n.Starved = Mono.Now; return null; } if (!Take(ref tokens, ref tokenAt, t.MaxPerSecond, false)) return null; bool turn = Turn(n);
                    w = (waiting > 0 ? Again(n, turn) : null) ?? New(n, me, turn); if (w == null) { if (turn) n.Idle = true; return null; }
                }
                if (w == null) return null; if (n.Idle) { n.Idle = false; Level(n); }
                Take(ref n.Tokens, ref n.TokenAt, n.MaxPerSecond, true); Take(ref tokens, ref tokenAt, t.MaxPerSecond, true); if (n.Flying == 0) n.LastOk = Mono.Now > n.LastOk.AddSeconds(5) ? Mono.Now : n.LastOk; n.Taken += w.Size; n.Flying++; n.FlyBytes += w.Size; flying++; return w;
            }
        }
        void Landed(Work w, Node n) { flying--; n.Flying--; n.FlyBytes -= w.Size; }
        bool Finished() { lock (gate) return flying == 0 && waiting == 0 && fresh == 0; }
        bool Ending() { if (t.Nodes.Count < 2) return false; int c = 0; foreach (Node n in t.Nodes) c += n.Open; lock (gate) return fresh + waiting < 2 * c; }

        // ---- what happened to an image. Every image that Next has handed out ends in exactly one of Confirm, Lose, Back and Hold
        // For Auto send, null otherwise: images that the PACS saved with a remark
        internal ConcurrentDictionary<Rec, KeyValuePair<int, string>> Remarks;
        void Confirm(Work w, Node n, int st, string note)
        {
            // It is saved in the PACS whatever happens here, so it is never sent again
            bool old = st == 0x0111, newer = false, doubt = false; try { if (w.R.Changed != w.Was || Needs(w.R)) newer = true; else if (old) { state.Kept(w.R, w.Maybe || before); doubt = !w.R.Sent && State.IsDoubt(state.WhyBad(w.R)); } else state.Sent(w.R, note); } catch (Exception e) { w.R.Set(8, true); w.R.Set(16, false); Say("state", "error", "What has been sent could not be written down: " + e.Message + ". Those images may be sent once more after a restart", 1); } Answered(w);
            // It was corrected while it was on its way, so the PACS has the old version. The new one is sent
            if (newer) { if (Needs(w.R)) Keep(w, n, ""); else Back(w, n); return; }
            bool missed = old && !w.R.Sent; if (missed) { string why = doubt ? state.WhyBad(w.R) : State.KeptWhy; Interlocked.Increment(ref Kept); if (doubt) Interlocked.Increment(ref Unsure); lock (reasons) { long k; reasons.TryGetValue(why, out k); reasons[why] = k + 1; } Say("kept", "error", w.R.Path + ": " + why + (doubt ? " (0111): it may have been sent before without an answer. Look at it in the PACS. If it is the old one, remove it there and send again" : " of a corrected image (0111). Remove it in the PACS and send again"), 20); }
            bool back = false; lock (gate)
            {
                Landed(w, n); long size = w.Size; if (!missed) n.Sent++; n.Bytes += size; if (n.Day == DateTime.Today) n.DayBytes += size; Interlocked.Add(ref Bytes, size); Interlocked.Increment(ref Done); confirmed++; lastOk = n.LastOk = Mono.Now; n.Fails = n.Streak = 0; n.Backoff = 0; n.BadSince = DateTime.MinValue;
                if (n.Trouble) { if (!n.Full && n.Patience < 10000) n.Patience *= 2; n.Trouble = n.Full = false; n.Message = ""; Level(n); back = true; }
            }
            if (back) { Say("back" + n.Index, "info", n.Address + (n.WasDown ? " answers again" : " saves images again"), 5); n.WasDown = false; }
        }
        // The image could not be sent and is not tried any more
        void Lose(Work w, Node n, string why)
        {
            try { state.Bad(w.R, why); } catch (Exception) { w.R.Set(16, true); } int c = why.IndexOf("): ", StringComparison.Ordinal); string key = c > 0 ? why.Substring(0, c + 1) : why; lock (reasons) { if (reasons.Count >= 50 && !reasons.ContainsKey(key)) key = "Other reasons"; long k; reasons.TryGetValue(key, out k); reasons[key] = k + 1; } Say("lose" + key, "error", w.R.Path + ": " + why, 20);
            Interlocked.Increment(ref Failed); lock (gate) { Interlocked.Increment(ref Done); if (n != null) { n.Taken -= w.Size; Landed(w, n); } else flying--; }
        }
        // The PACS had no room for it time after time, although other images were saved. It stays unsent and is not an error
        void Park(Work w, Node n) { lock (gate) { n.Taken -= w.Size; Landed(w, n); Left++; } }
        // Not sent and not the fault of the image
        void Back(Work w, Node n) { bool dead; lock (gate) { dead = deadAe.Contains(w.Ae); if (!dead) { n.Taken -= w.Size; Landed(w, n); waiting++; Ready(w); } } if (dead) Lose(w, n, "The PACS does not accept the AE title " + w.Ae); }
        void Hold(Work w, Node n, double seconds)
        {
            bool dead; lock (gate)
            {
                dead = deadAe.Contains(w.Ae); if (!dead) { n.Taken -= w.Size; Landed(w, n); waiting++; w.Avoid = t.Nodes.Count > 1 ? n.Index : -1; long at = Mono.Now.AddSeconds(seconds).Ticks / 2000000 * 2000000; w.AvoidTo = new DateTime(at).AddSeconds(3); List<Work> l; if (!later.TryGetValue(at, out l)) later[at] = l = new List<Work>(); l.Add(w); }
            }
            if (dead) Lose(w, n, w.Why);
        }
        // A try only counts if something else has been saved since the last one. Otherwise it is the PACS that has a problem, not the image
        bool Counts(Work w, bool full) { bool c = w.Mark != confirmed || fresh == 0 && !full; w.Mark = confirmed; return c; }
        void Refused(Work w, Node n, int st, string text)
        {
            bool full = st >= 0xA700 && st < 0xA800, over, began = false; w.Why = Assoc.Text(st, text); w.Full = full; lock (gate)
            {
                if (Counts(w, full)) w.Tries++; int most = full ? Math.Max(20, t.Retries) : (st >= 0xA800 && st < 0xAA00 || st == 0x0122 || st == 0x0124 ? 1 : Math.Max(1, t.Retries)); DateTime now = Mono.Now; n.Reached = now; if (n.BadSince == DateTime.MinValue) n.BadSince = now; n.Streak++; n.Fails = 0; if (full) n.Flow.Slow(clock.Elapsed.TotalSeconds);
                if (n.Trouble) { if (now >= n.ProbeAt) n.Backoff = Math.Min(full ? 300 : 60, Math.Max(1, n.Backoff * 2)); if (now >= n.ProbeAt) n.ProbeAt = now.AddSeconds(n.Backoff); n.Full = full; n.Message = w.Why; }
                else if (n.Streak >= (full ? Math.Max(6, 2 * n.Connections) : n.Patience)) { n.Trouble = began = true; n.Full = full; n.Backoff = 1; n.ProbeAt = now.AddSeconds(1); n.Message = w.Why; }
                over = w.Tries > most && (n.Streak <= 3 || fresh == 0); long c; n.Codes.TryGetValue(st, out c); n.Codes[st] = c + 1; n.Note = (c + 1) + " refused: " + Assoc.Short(st);
            }
            if (began) Say("trouble" + n.Index, "warn", n.Address + " does not save any images: " + w.Why + ". One at a time is tried until it works", 5); if (over && full) Park(w, n); else if (over) Lose(w, n, w.Why); else { Interlocked.Increment(ref Retried); Hold(w, n, Math.Min(60, 2 * Math.Max(1, w.Tries))); }
        }
        // This server can never take the image. The others may
        void Unfit(Work w, Node n, string why) { bool all = true; w.Why = why; lock (gate) { w.No |= 1UL << n.Index; foreach (Node o in t.Nodes) if (!Never(o, w.Ae, w.No) && !Lost(o)) all = false; } if (all) Lose(w, n, why); else Back(w, n); }
        void BadFile(Work w, Node n, Loaded l, string why, bool again)
        {
            if (l != null && l.Spoiled && state.SumOf(w.R) == l.Should) { Lose(w, n, Loaded.SpoiledWhy); state.Need(w.R, Loaded.SpoiledWhy); return; }   // the next correction makes the copy again. If it already has, the new copy is sent
            if (l != null && l.Spoiled) again = true;
            w.Why = why; if (l != null && l.Disk && !l.Cutoff) { string away = Away(w); if (away.Length > 0 && away != lost) { Off(away); Back(w, n); return; } }
            bool over; lock (gate) over = ++w.Tries > t.Retries; if (over || !again) Lose(w, n, why); else Hold(w, n, 2 * w.Tries);
        }
        // The connection broke while the image was on its way. Nobody knows if it was saved, so it is sent again
        void Cut(Work w, Node n, string why) { bool over; w.Why = why; lock (gate) { if (Counts(w, false)) w.Cuts++; over = w.Cuts > t.Retries + 2; } if (over) { Lose(w, n, why); return; } Interlocked.Increment(ref Retried); if (w.Cuts > 1) Hold(w, n, 1); else Back(w, n); }
        void Broken(Node n, Exception e, bool reached, bool served)
        {
            string why = Clean(e); bool drop; lock (gate)
            {
                DateTime now = Mono.Now; if (reached) n.Reached = now; if (n.BadSince == DateTime.MinValue) n.BadSince = now; if (n.Down || served && !n.Trouble && !TimedOut(e)) return; n.Fails++; if (TimedOut(e)) n.Flow.Slow(clock.Elapsed.TotalSeconds);
                drop = n.Trouble || n.Fails >= Math.Max(3, Math.Min(6, n.Connections)) || TimedOut(e) && (now - n.LastOk).TotalSeconds > t.Timeout * 0.8;
            }
            if (drop) Drop(n, why);
        }
        void Drop(Node n, string why)
        {
            lock (gate) { n.Message = why; n.RetryAt = Mono.Now.AddSeconds(t.RetrySeconds); if (n.Down) return; n.Down = true; n.Trouble = false; if (!n.WasDown) n.DownSince = Mono.Now; if (n.WasDown) return; n.WasDown = true; }
            Say("down" + n.Index, "warn", n.Address + " stopped answering: " + why + (t.Nodes.Count > 1 ? ". The other servers take over" : ". It is tried again every 30 seconds"), 5);
        }
        // Is a server that stopped answering back? It gets one image first, and the rest when that is saved
        void Probe(Node n)
        {
            n.RetryAt = Mono.Now.AddSeconds(t.RetrySeconds); string ae = ""; lock (gate) { foreach (Line l in lines) if ((l.Head < l.Tail || l.Back.Count > 0) && !n.BadAe.Contains(l.Ae)) { ae = l.Ae; break; } if (ae.Length == 0) foreach (Bucket b in ready.Values) if (!n.BadAe.Contains(b.Ae)) { ae = b.Ae; break; } if (ae.Length == 0) ae = n.AnyAe.Length > 0 ? n.AnyAe : (lines.Count > 0 ? lines[0].Ae : ""); }
            try { Assoc a = Connect(n, ae, null); try { if (a.Accepts("1.2.840.10008.1.1|" + Assoc.ImplicitVr)) a.Echo(); a.Release(); } finally { a.Dispose(); } }
            catch (Rejected e) { if (!e.Ae) { n.Message = e.Message; n.RetryAt = Mono.Now.AddSeconds(t.RetrySeconds); return; } } catch (Exception e) { n.Message = Clean(e); n.RetryAt = Mono.Now.AddSeconds(t.RetrySeconds); return; }
            lock (gate) { n.Reached = Mono.Now; n.Trouble = true; n.Full = false; n.Fails = 0; n.ProbeAt = Mono.Now; n.Backoff = 0; n.Down = false; n.Message = ""; }
        }
        void Refuses(Node n, string ae, Rejected e)
        {
            string say = null; bool drop = false; lock (gate)
            {
                DateTime now = Mono.Now, since; n.Reached = now; if (n.BadSince == DateTime.MinValue) n.BadSince = now;
                if (!e.Permanent) { int c = n.Open; if (c > 0) { n.Cap = Math.Max(1, c >= 4 ? c - 1 : c); if ((now - n.CapNo).TotalSeconds > 1) { n.CapWait = n.CapStep > 1 || n.CapNo == DateTime.MinValue ? 3 : Math.Min(20, n.CapWait * 1.5); n.CapNo = now; } n.CapStep = 1; n.CapAt = now.AddSeconds(n.CapWait); } else if (++n.Fails > 5) drop = true; }   // one place is left for others
                else { if (!n.AeNo.TryGetValue(ae, out since)) { since = now; n.AeNo[ae] = now; } if (e.Ae && !n.GoodAe.Contains(ae) || (now - since).TotalSeconds > (n.GoodAe.Contains(ae) ? 600 : 60)) { if (n.BadAe.Add(ae)) say = e.Message; } }
            }
            if (drop) Drop(n, e.Message); if (!e.Permanent) Say("busy" + n.Index, "info", n.Address + ": " + e.Message + ". Fewer connections are used", 1);
            if (say != null) { Say("ae" + n.Index + ae, "warn", n.Address + ": " + say, 1); CheckAe(ae, say); } else Thread.Sleep(e.Permanent ? 1000 : 300);
        }
        // No server accepts this AE title: its images are reported as errors at once
        void CheckAe(string ae, string why)
        {
            List<Work> l = new List<Work>(); lock (gate)
            {
                bool any = false; foreach (Node n in t.Nodes) { if (n.BadAe.Contains(ae)) any = true; else if (!Lost(n)) return; } if (!any || !deadAe.Add(ae)) return;
                foreach (Line x in lines) if (x.Ae == ae) { while (x.Back.Count > 0) Rest(x.Back.Pop(), l); for (; x.Head < x.Tail; x.Head++) { Rest(units[x.Head], l); units[x.Head] = null; } } foreach (Lane o in lanes) if (o.Cur != null && o.Cur.Ae == ae) { Rest(o.Cur, l); o.Cur = null; }
                List<Work> old = Pull(delegate(Work w) { return w.Ae == ae; }); l.AddRange(old); flying += l.Count;
            }
            if (l.Count > 0) Log.Enqueue("error|" + why + ". " + l.Count + " images were not sent"); foreach (Work w in l) Lose(w, null, why);
        }
        void Rest(Unit u, List<Work> l) { while (u.Next < u.End) l.Add(Make(u, u.Next++)); }
        // Takes images out of the waiting lists
        List<Work> Pull(Func<Work, bool> which)
        {
            List<Work> l = new List<Work>(); foreach (string k in ready.Keys.ToArray()) { Work[] q = ready[k].Q.ToArray(); ready.Remove(k); foreach (Work w in q) if (which(w)) l.Add(w); else Ready(w); }
            foreach (long k in later.Keys.ToArray()) { List<Work> q = later[k]; for (int i = q.Count - 1; i >= 0; i--) if (which(q[i])) { l.Add(q[i]); q.RemoveAt(i); } if (q.Count == 0) later.Remove(k); } waiting -= l.Count; return l;
        }
        // Once a second: things that would otherwise wait for ever
        void Sweep()
        {
            DateTime now = Mono.Now; List<Work> l = null; List<string> bad = new List<string>(); lock (gate)
            {
                Due(); foreach (Node n in t.Nodes) { if (Paused) { if (n.BadSince != DateTime.MinValue) n.BadSince = now; if (n.Down) n.DownSince = now; } DayFull(n); if (n.Cap < int.MaxValue && now >= n.CapAt) { if (n.Cap >= n.Flow.Target) n.Cap = int.MaxValue; else { n.Cap += n.CapStep; n.CapStep *= 2; n.CapAt = now.AddSeconds(1); } } foreach (string a in n.BadAe) if (!deadAe.Contains(a)) bad.Add(a); }
                if (waiting > 0 && fresh == 0 && flying == 0)
                {
                    // Only images that have failed before are left and no server has saved anything for a long time
                    bool end = false; foreach (Node n in t.Nodes) { if (n.BadSince != DateTime.MinValue && (now - n.BadSince).TotalMinutes > t.EndMinutes && (now - n.Reached).TotalMinutes < 2) end = true; else if (Works(n)) { end = false; break; } }
                    l = Pull(delegate(Work w) { if (end && (w.Why.Length > 0)) return true; foreach (Node n in t.Nodes) if (!Never(n, w.Ae, w.No) && !Lost(n)) return false; return w.No != 0; }); flying += l.Count;
                }
            }
            if (l != null) foreach (Work w in l) if (w.Full) lock (gate) { flying--; Left++; } else Lose(w, null, w.Why.Length > 0 ? w.Why : "No server can take the image"); foreach (string a in bad.Distinct()) CheckAe(a, "The PACS does not accept the AE title " + a);
        }

        // The computer has slept or stood still. What happened before says nothing about the servers now
        internal void Woke()
        {
            lock (gate) { DateTime now = Mono.Now; lastOk = now; foreach (Node n in t.Nodes) { n.LastOk = n.DownSince = now; n.BadSince = n.CapNo = DateTime.MinValue; n.RetryAt = n.ProbeAt = now; n.Backoff = 0; n.Fails = 0; n.Cap = int.MaxValue; n.CapStep = 1; n.AeNo.Clear(); } }
            foreach (Lane l in lanes.ToArray()) { Assoc a = l.A; if (a != null) a.Kill(); } Log.Enqueue("info|The computer has been asleep or stood still. All servers are tried again");
        }
        // ---- connections
        Assoc Connect(Node n, string ae, string first)
        {
            List<string> p = new List<string>(); if (first != null) p.Add(first); else p.Add("1.2.840.10008.1.1|" + Assoc.ImplicitVr); lock (n.Plain) p.AddRange(n.Plain); p.AddRange(pairs); if (t.PressTs.Length > 0) foreach (string x in pairs) p.Add(x.Substring(0, x.IndexOf((char)124) + 1) + t.PressTs); int w = n.NoWindow ? 1 : Math.Max(1, Math.Min(64, t.Window)), ms = Math.Min(t.Timeout, 30) * 1000; Assoc a;
            try { a = new Assoc(n.Host, n.Port, t.Tls, t.Thumb, t.Calling, ae, p, ms, w); if (w > 1) n.WindowOk = true; }
            // An old PACS may cancel the connection because it is asked about several images at a time
            catch (NoDicom e) { if (w == 1 || n.WindowOk || TimedOut(e.InnerException)) throw; a = new Assoc(n.Host, n.Port, t.Tls, t.Thumb, t.Calling, ae, p, ms, 1); n.NoWindow = true; }
            a.Limit(t.Timeout * 1000); if (t.PressTs.Length > 0) lock (n.Takes) foreach (string x in p) if (a.Asked(x)) n.Takes[x] = a.Accepts(x); lock (gate) { n.GoodAe.Add(ae); n.AeNo.Remove(ae); n.AnyAe = ae; } return a;
        }
        void Begin(Loaded l, Work w, Node n) { l.W = w; l.Ready.Reset(); ThreadPool.UnsafeQueueUserWorkItem(delegate(object o) { try { string p; l.Need = false; l.Bar = ""; if (Needs(w.R)) { l.Need = true; l.Error = "Needs a correction"; return; } if (Bar != null && (l.Bar = Bar(w.R)).Length > 0) { l.Need = true; l.Error = l.Bar; return; } w.Was = w.R.Changed; try { p = state.PathOf(w.R, root); } catch (DmException e) { l.Need = true; l.Error = e.Message; return; } l.Should = state.SumOf(w.R); l.Known = l.Should != 0; l.Veil = state.Veil; l.Copy = w.Was || Copies != null && Copies.Contains(w.R); l.Read(p, w.R.Sop); if (l.Error.Length == 0 && t.Press != null) { l.Takes = delegate(string ts) { bool yes; lock (n.Takes) return n.Takes.TryGetValue(l.Cls + "|" + ts, out yes) && yes; }; t.Press(l); } } catch (Exception e) { l.Error = e.Message; l.Retry = l.Disk = false; } finally { l.Ready.Set(); } }, null); }
        static bool Network(Exception e) { return e is SocketException || e is IOException || e is ObjectDisposedException || e is System.Security.Authentication.AuthenticationException; }

        void Worker(Node n, int idx, Lane lane)
        {
            Assoc a = null; Queue<Loaded> line = new Queue<Loaded>(); Stack<Loaded> spare = new Stack<Loaded>(); List<Flight> outs = new List<Flight>(); bool open = false; int empty = 0, served = 0; string note = n.Address;
            Action<bool> close = delegate(bool nice) { if (a != null) { if (nice) a.Release(); else a.Abort(); a = null; lane.A = null; } if (open) { open = false; lock (gate) n.Open--; } };
            Action give = delegate() { while (line.Count > 0) { Loaded l = line.Dequeue(); l.Ready.Wait(); l.Free(); Back(l.W, n); l.W = null; spare.Push(l); } };
            // One answer. The connection is useless if it belongs to nothing that was sent
            Action answer = delegate() { int id; string text; int st = a.Stored(out id, out text), k = outs.FindIndex(delegate(Flight f) { return f.Id == id; }); if (k < 0) throw new IOException("The PACS answered about an image that was not sent"); Work w = outs[k].W; outs.RemoveAt(k); served++; if (st != 0 && st != 0x0111 && (st < 0xB000 || st >= 0xC000) && !w.Maybe) Answered(w); if (st == 0 || st == 0x0111 || st >= 0xB000 && st < 0xC000) { if (st >= 0xB000 && Remarks != null) Remarks[w.R] = new KeyValuePair<int, string>(st, text); Confirm(w, n, st, st == 0 ? note : note + " " + st.ToString("X4")); if (st != 0 && (st != 0x0111 || w.R.Sent)) Say("st" + st, "warn", (st == 0x0111 ? "The PACS already has the image (0111) and keeps what it has: " : "The PACS saved the image with a remark (" + st.ToString("X4") + (text.Length > 0 ? ", " + text : "") + "): ") + w.R.Path, 1); } else Refused(w, n, st, text); };
            Action<Exception> broken = delegate(Exception e) { bool had = a != null; close(false); string why = Clean(e); Flight[] left = outs.ToArray(); outs.Clear(); foreach (Flight f in left) if (Stop) Back(f.W, n); else Cut(f.W, n, why); if (!Stop) Broken(n, e, had, served > 0); if (!Stop && served == 0) Thread.Sleep(Math.Min(1000, 100 * Math.Max(1, n.Fails))); served = 0; };
            try
            {
                while (!Stop)
                {
                    bool rest = Paused || sourceGone || stuck || idx >= n.Connections || n.Down || n.Trouble && (idx != 0 || Mono.Now < n.ProbeAt);
                    if (rest)
                    {
                        give(); if (lane.Cur != null) lock (gate) PutBack(lane); try { while (outs.Count > 0) answer(); } catch (Exception e) { broken(e); } if (n.Down) close(false); else if (a == null || Paused || idx >= n.Connections || (Mono.Now - a.Used).TotalSeconds > 8) close(true);
                        if (Finished()) return; if (n.Down && idx == 0 && !Paused && Mono.Now >= n.RetryAt) { Probe(n); continue; } Thread.Sleep(idx == 0 ? 30 : 100); continue;
                    }
                    bool probe = n.Trouble; int window = a == null ? 1 : a.Window, want = probe ? 1 : (window > 1 ? 4 : 2); if (want > 1 && Ending()) want = 1;
                    while (line.Count < want) { if (line.Count > 0 && Pool.Used > Pool.Ahead) break; Work w = Next(n, lane, probe); if (w == null) break; Loaded l = spare.Count > 0 ? spare.Pop() : new Loaded(); Begin(l, w, n); line.Enqueue(l); }
                    if (line.Count == 0)
                    {
                        if (outs.Count > 0) { try { answer(); } catch (Exception e) { broken(e); } continue; } if (Finished()) return;
                        if (a != null && (Mono.Now - a.Used).TotalSeconds > 8) close(true); Thread.Sleep(Math.Min(60, 2 << Math.Min(5, empty++))); continue;
                    }
                    empty = 0; Loaded cur = line.Peek(); Work me = cur.W;
                    try { while (outs.Count > 0 && !cur.Ready.IsSet) if (a.Ready) answer(); else cur.Ready.Wait(1); } catch (Exception e) { broken(e); continue; }
                    cur.Ready.Wait(); if (cur.Error.Length > 0) { line.Dequeue(); if (cur.Bare) Bare(me, n, cur.Error); else if (cur.Need) { if (Needs(me.R)) Keep(me, n, ""); else if (cur.Bar.Length > 0) Keep(me, n, cur.Bar); else Miss(me, n, cur.Error); } else BadFile(me, n, cur, cur.Error, cur.Retry); cur.W = null; spare.Push(cur); continue; }
                    bool sending = false; try
                    {
                        string simple = cur.Ts == Assoc.ExplicitVr ? cur.Cls + "|" + Assoc.ImplicitVr : null; bool plain = false; if (simple != null) lock (n.Plain) plain = n.Plain.Contains(simple); string pair = plain ? simple : cur.Pair;
                        if (a != null && (a.Called != me.Ae || !a.Asked(pair))) { while (outs.Count > 0) answer(); close(true); } if (a != null && outs.Count == 0 && a.Gone) close(false);
                        if (a == null) { served = 0; a = Connect(n, me.Ae, pair); lane.A = a; open = true; lock (gate) n.Open++; if (Stop) break; }
                        if (cur.Pressed && !a.Accepts(pair)) { line.Dequeue(); lock (n.Takes) n.Takes[pair] = false; cur.Free(); cur.W = null; spare.Push(cur); Back(me, n); continue; }   // read again and sent as it is
                        if (!a.Accepts(pair))
                        {
                            if (!plain && simple != null) { lock (n.Plain) n.Plain.Add(simple); continue; }   // the simplest format is tried instead
                            line.Dequeue(); Unfit(me, n, "The PACS does not accept the image format " + cur.Pair); cur.Free(); cur.W = null; spare.Push(cur); continue;
                        }
                        if (plain && cur.Pair != simple && !cur.Simplify()) { line.Dequeue(); Unfit(me, n, "The PACS does not accept the image format " + cur.Ts); cur.Free(); cur.W = null; spare.Push(cur); continue; }
                        // An image that has broken a connection is sent alone
                        bool alone = probe || me.Cuts > 0; int max = alone ? 1 : a.Window; while (outs.Count > 0 && (outs.Count >= max || a.Ready)) answer();
                        // It has been in the memory for a while. Meanwhile it can have been held, corrected or anonymised, so that is asked once more
                        string bar = ""; bool wait = Needs(me.R), other = !wait && (cur.Veil != state.Veil || me.R.Changed != me.Was); if (!wait && !other && Bar != null) bar = Bar(me.R);
                        if (wait || other || bar.Length > 0) { line.Dequeue(); cur.Free(); cur.W = null; spare.Push(cur); if (other) Back(me, n); else Keep(me, n, bar); continue; }
                        if (State.Corrected(me.R)) { if (!Mark()) { stuck = true; line.Dequeue(); cur.Free(); cur.W = null; spare.Push(cur); Back(me, n); continue; } Leaves(me, cur.Should); }
                        sending = true; Flight f = new Flight(); f.W = me; f.Id = a.Store(cur); line.Dequeue(); outs.Add(f); sending = false; cur.Free(); cur.W = null; spare.Push(cur); if (max == 1) answer();
                    }
                    catch (Rejected e) { close(false); give(); Refuses(n, me.Ae, e); }
                    catch (Exception e)
                    {
                        if (!Network(e))
                        {
                            // The file is the problem, not the server. What was on its way is sent again
                            close(false); Flight[] left = outs.ToArray(); outs.Clear(); foreach (Flight f in left) Back(f.W, n); if (line.Count > 0 && line.Peek() == cur) { line.Dequeue(); cur.Free(); cur.Disk = e is DmException; BadFile(me, n, cur, e is DmException ? e.Message : "The image could not be sent: " + e.Message, !cur.Cutoff); cur.W = null; spare.Push(cur); }
                        }
                        else { if (sending) { line.Dequeue(); cur.Free(); cur.W = null; spare.Push(cur); Flight f = new Flight(); f.W = me; f.Id = -1; outs.Add(f); } else if (n.Trouble) give(); broken(e); }
                    }
                }
                // Stopped: images that are on their way are waited for, so what the PACS has is also marked
                try { while (outs.Count > 0) answer(); } catch (Exception e) { broken(e); }
            }
            finally { give(); lock (gate) PutBack(lane); foreach (Flight f in outs) Back(f.W, n); outs.Clear(); close(true); }
        }
        internal static bool TimedOut(Exception e) { SocketException s = e as SocketException ?? (e == null ? null : e.InnerException as SocketException); return s != null && s.SocketErrorCode == SocketError.TimedOut || e is IOException && e.Message.StartsWith("No answer from", StringComparison.Ordinal); }
        public static string Clean(Exception e) { SocketException s = e as SocketException ?? e.InnerException as SocketException; if (s != null) switch (s.SocketErrorCode) { case SocketError.ConnectionRefused: return "Nothing answers on that port"; case SocketError.TimedOut: return e is NoDicom ? e.Message : "No answer in time"; case SocketError.HostNotFound: case SocketError.NoData: return "The address was not found"; case SocketError.ConnectionReset: case SocketError.ConnectionAborted: return "The connection was cut"; case SocketError.HostUnreachable: case SocketError.NetworkUnreachable: return "There is no route to the server"; } if (e is System.Security.Authentication.AuthenticationException) return "The certificate of the PACS is not trusted on this computer"; return e.Message; }

        string Waiting()
        {
            string p = state.Problem; stuck = p.Length > 0; if (stuck) return "What has been sent cannot be saved: " + p + ". Continues when it can";
            if (sourceGone) return gone == root ? "The folder with the files cannot be read. Continues when it is back" : "The drive or share " + gone + " cannot be read. Continues when it is back"; if (Paused || (Mono.Now - lastOk).TotalSeconds < 4) return ""; int down = 0, full = 0, day = 0, bad = 0; string why = "";
            lock (gate) foreach (Node n in t.Nodes) if (n.Down) { down++; if (why.Length == 0) why = n.Message; } else if (n.Trouble) { if (n.Full) full++; else bad++; why = n.Message; } else if (DayFull(n)) day++;
            if (down + full + day + bad < t.Nodes.Count) return ""; if (day == t.Nodes.Count) return "Today's limit is reached. Continues at 00:00."; if (down == t.Nodes.Count) return "No PACS server answers. Tried again every 30 seconds."; if (full > 0 && bad == 0) return "The PACS is out of space. Paused, tried again every 5 minutes."; if (bad > 0) return "The PACS refuses every image: " + why + ". Paused, tried again every minute."; return "The limit for today is reached or the servers do not answer. Continues when one of them can be used";
        }
        protected override void Run()
        {
            if (state.Problem.Length > 0) throw new DmException("Nothing is sent: " + state.Problem); Prepare(); if (Stop || Total == 0) return; if (t.Nodes.Count == 0 || t.Nodes.Count > 60) throw new DmException("There is no server to send to"); ThreadPool.SetMinThreads(Math.Max(64, Math.Min(256, 96 * t.Nodes.Count)), 64); int max = t.Connections > 0 ? t.Connections : Auto; List<Thread> th = new List<Thread>(); double at = 0; long lastN = 0, lastB = 0; clock.Restart();
            foreach (Node n in t.Nodes) { n.Flow = new Flow(t.Connections > 0 ? max : Math.Max(8, n.Start), t.Connections > 0 ? max : 1, max); n.LastOk = Mono.Now; n.Reached = n.BadSince = n.CapNo = DateTime.MinValue; n.ProbeAt = n.RetryAt = Mono.Now; n.Down = n.Trouble = n.Full = n.WasDown = n.Idle = false; n.Backoff = n.Taken = 0; n.Fails = n.Streak = n.Flying = n.Open = 0; n.FlyBytes = 0; n.Patience = 50; n.Cap = int.MaxValue; n.CapStep = 1; n.CapWait = 3; n.BadAe.Clear(); n.AeNo.Clear(); n.Message = n.Note = ""; n.Codes.Clear(); } lastOk = Mono.Now; if (Disk.Seeks(root)) studies = 4;
            // A thread for every connection, started when it is needed: first one for every server, then the second one, and so on
            int[] started = new int[t.Nodes.Count]; Action grow = delegate()
            {
                for (int i = 0; i < max; i++) foreach (Node n in t.Nodes) if ((i == 0 || i < n.Connections) && started[n.Index] <= i)
                {
                    Node m = n; int k = i; started[n.Index] = i + 1; Lane lane = new Lane(); lock (gate) lanes.Add(lane); Thread x = new Thread(delegate() { while (true) { try { Worker(m, k, lane); return; } catch (Exception e) { Say("worker", "error", e.ToString(), 1); if (Stop) return; Thread.Sleep(1000); } } }, 512 * 1024); x.IsBackground = true; th.Add(x); x.Start();
                }
            }; grow();
            double sweep = 0, stopped = 0, source = 0; DateTime seen = Mono.Now; while (th.Any(delegate(Thread x) { return x.IsAlive; }))
            {
                Thread.Sleep(100); double s = clock.Elapsed.TotalSeconds; if (Stop) { if (stopped == 0) stopped = s; else if (s - stopped > 10) { stopped = s; foreach (Lane l in lanes.ToArray()) { Assoc a = l.A; if (a != null) a.Kill(); } } continue; }
                if ((Mono.Now - seen).TotalSeconds > 20) Woke(); seen = Mono.Now; grow(); foreach (Node n in t.Nodes) n.Flow.Tick(s, Interlocked.Read(ref n.Bytes) + 1e5 * Interlocked.Read(ref n.Sent), Interlocked.Read(ref n.Sent), !Paused && !sourceGone && !stuck && !n.Down && !n.Trouble && !n.Idle && n.Open >= n.Flow.Target && n.MaxPerSecond <= 0 && t.MaxPerSecond <= 0);
                if (sourceGone && s - source > 3) { if (Win.Exists(gone)) { lost = ""; sourceGone = false; } else if (gone != root && (Mono.Now - goneAt).TotalSeconds > CopyWait) { lost = gone; sourceGone = false; } source = clock.Elapsed.TotalSeconds; } if (s - sweep >= 1) { sweep = s; Sweep(); Wait = Waiting(); } if (s - at < 1) continue; double d = s - at; at = s; long nn = Done, bb = Bytes; Rate = (nn - lastN) / d; MbRate = (bb - lastB) / d / 1e6; lastN = nn; lastB = bb; lock (History) { History.Add(Rate); if (History.Count > 3600) History.RemoveRange(0, 600); }
                foreach (Node n in t.Nodes) { n.Rate = (n.Sent - n.lastS) / d; n.MbRate = (n.Bytes - n.lastB) / d / 1e6; n.lastS = n.Sent; n.lastB = n.Bytes; }
            }
            foreach (Node n in t.Nodes) n.Rate = n.MbRate = 0; Rate = MbRate = 0; Wait = ""; SayRest(); Pool.Clear(); try { if (marked && !before && open == 0) state.Bad(mark, ""); state.Flush(); } catch (Exception e) { Log.Enqueue("error|What has been sent could not be written down: " + e.Message); }
            if (!Stop && Left > 0 && Done + Left == Total) throw new DmException(Left + " images are not sent: the PACS is out of space. Send again when there is room"); if (!Stop && Done != Total) throw new DmException((Total - Done) + " images were not handled. Start again to send them");
        }
    }

    public sealed class Check { public string Text { get; set; } public string Detail { get; set; } public string Level { get; set; } public Check(string t, string d, string l) { Text = t; Detail = d; Level = l; } }

    public static class Pacs
    {
        // Step by step from this computer to the PACS. Stops at the first thing that fails
        public static List<Check> Test(string host, int port, bool tls, string thumb, string calling, string called, IList<string> pairs, int timeout)
        {
            List<Check> o = new List<Check>(); string at = host + ":" + port;
            try
            {
                IPAddress one; IPAddress[] ip; if (IPAddress.TryParse(host, out one)) ip = new IPAddress[] { one }; else { IAsyncResult ar = Dns.BeginGetHostAddresses(host, null, null); if (!ar.AsyncWaitHandle.WaitOne(5000)) { o.Add(new Check("Address", host + " could not be looked up in time. Check the DNS.", "bad")); return o; } ip = Dns.EndGetHostAddresses(ar); }
                o.Add(new Check("Address", string.Join(", ", ip.Select(delegate(IPAddress x) { return x.ToString(); }).Take(3)), "ok"));
            }
            catch (Exception) { o.Add(new Check("Address", host + " was not found. Check the spelling and the DNS.", "bad")); return o; }
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); Assoc a = null;
            try
            {
                List<string> p = new List<string>(); p.Add("1.2.840.10008.1.1|" + Assoc.ImplicitVr); if (pairs != null) { p.AddRange(pairs.Take(127)); foreach (string x in pairs.Take(127)) if (x.EndsWith("|" + Assoc.ExplicitVr, StringComparison.Ordinal)) p.Add(Simple(x)); }
                // A computer in the same building answers at once, so 4 seconds is enough to know that nobody is there
                a = new Assoc(host, port, tls, thumb, calling, called, p, timeout * 1000, 1, 4000); o.Add(new Check("Connection", "Port " + port + " answers", "ok")); o.Add(new Check("AE title", called + " accepts " + calling, "ok")); sw.Restart(); a.Echo(); o.Add(new Check("DICOM", "The PACS answered in " + sw.ElapsedMilliseconds + " ms", "ok"));
                if (pairs != null && pairs.Count > 0) { int no = pairs.Take(127).Count(delegate(string x) { return !a.Accepts(x) && !(x.EndsWith("|" + Assoc.ExplicitVr, StringComparison.Ordinal) && a.Accepts(Simple(x))); }); o.Add(no == 0 ? new Check("Image formats", "The PACS accepts all formats in the files", "ok") : new Check("Image formats", no + " of " + Math.Min(127, pairs.Count) + " formats are not accepted. Those images will be reported as errors.", "warn")); }
            }
            catch (Rejected e) { o.Add(new Check("Connection", "Port " + port + " answers", "ok")); o.Add(new Check("AE title", e.Message, e.Permanent ? "bad" : "warn")); }
            catch (System.Security.Authentication.AuthenticationException) { o.Add(new Check("Encryption", "The certificate of the PACS is not trusted on this computer", "bad")); }
            catch (Exception e) { o.Add(new Check(o.Count > 1 ? "DICOM" : "Connection", at + ": " + Sender.Clean(e), "bad")); }
            finally { if (a != null) a.Release(); } return o;
        }
        static string Simple(string pair) { return pair.Substring(0, pair.IndexOf('|') + 1) + Assoc.ImplicitVr; }
    }

    // Files is a part of one list that all rows share
    public sealed class StudyRow { public string Study; public string Patient { get; set; } public string PatientId { get; set; } public string Date { get; set; } public string Clinic { get; set; } public int Here { get; set; } public int There { get; set; } public string Status { get; set; } public ArraySegment<Rec> Files; public string Ae; public List<Rec> Gone;   // Gone: images that the PACS does not have, null when it is not known which
        // Values: what the comparison of the tags said, "" = not compared
        public string Values { get; set; } public string Shown { get { return string.IsNullOrEmpty(Values) || Status != "Complete" && Status != VerifyJob.OtherValues ? Status : Status == "Complete" ? (Values == "The same" ? "Complete, the same values" : "Complete. " + Values) : Values; } } internal int OtherN; internal bool Other;   /* the PACS has another patient ID, name, birth date or study date */ internal Dictionary<uint, byte[]> Told;
        // Differ: files here with the same image ID as another file but other content. Only one of them can be in the PACS
        public int Differ { get; set; } }

    // Asks the PACS how many images it has of every study
    public sealed class VerifyJob : Job
    {
        const int Batch = 32; readonly Target t; IEnumerable<Rec> files; readonly Dictionary<string, string> ae, clinic; readonly string defaultAe; readonly bool onlySent; public readonly List<StudyRow> Rows = new List<StudyRow>(); public int Complete, Missing, Absent; public volatile bool Prepared; public Action<StudyRow> Found;   // Found: gets every study when the PACS has answered
        // Unsure: the number of images matches, but the PACS does not tell which images it has. Do not delete anything because of that
        // Tags: also compares patient ID, name, birth date and study date with what the PACS answers. Others: it has all images, but other values. Silent: it did not tell all of the values. St: finds the corrected copies, Root: the scanned folder
        public bool Tags; public State St; public string Root = ""; public int Others, Silent; volatile bool noTags; public const string OtherValues = "All images, but other values";
        public int Unsure; public const string NotCompared = "The number matches, the images are not compared";
        // Can the PACS answer about several studies at a time? 0 = not known yet. noCount: it never says how many images a study has
        volatile int lists, lies; volatile bool noCount; volatile string fatal; DateTime lastOk;
        // The files are not looked at until the job runs
        public VerifyJob(Target t, IEnumerable<Rec> files, Dictionary<string, string> ae, string defaultAe, Dictionary<string, string> clinic, bool onlySent) { this.t = t; this.files = files; this.ae = ae; this.defaultAe = defaultAe ?? ""; this.clinic = clinic; this.onlySent = onlySent; Title = "Comparing with the PACS"; }
        void Prepare()
        {
            Now = "Preparing the list"; Groups g = new Groups(files, delegate(Rec r) { return r.Ok && !r.Dup && (!onlySent || r.Sent || Late(r)); }, ae, defaultAe, false, delegate() { return Stop; }, delegate(long n) { Now = "Preparing the list: " + n.ToString("N0", CultureInfo.InvariantCulture) + " files"; }); files = null; if (Stop) return; Rows.Capacity = g.Units.Length;
            foreach (Unit u in g.Units)
            {
                // Of what is sent: images that wait or are held are missing in a study that the PACS has something of. Studies that nothing has been sent of are left out
                if (onlySent) { bool any = false; for (int i = u.Next; i < u.End && !any; i++) any = g.Recs[i].Sent || g.Recs[i].Kept; if (!any) continue; }
                Meta m = g.Recs[u.Next].M; StudyRow s = new StudyRow(); s.Study = m.Study; s.Patient = m.Patient; s.PatientId = m.PatientId; s.Date = m.Date; string c; s.Clinic = clinic.TryGetValue(m.Place, out c) ? c : m.Institution; s.Ae = u.Ae; s.Files = new ArraySegment<Rec>(g.Recs, u.Next, u.End - u.Next); s.Here = s.Files.Count; s.Status = "Error: Not checked"; Rows.Add(s);
            }
            if (g.Differ.Count > 0) { Dictionary<string, StudyRow> by = new Dictionary<string, StudyRow>(StringComparer.Ordinal); foreach (StudyRow s in Rows) by[s.Study] = s; foreach (Rec r in g.Differ) { StudyRow s; if (r.M != null && by.TryGetValue(r.M.Study, out s)) s.Differ++; } Log.Enqueue("error|" + g.Differ.Count + " files have the same image ID as another file, but are not the same image. Only one of them can be in the PACS"); }
            Total = Rows.Count; Now = Total == 0 ? "There is nothing to compare" : ""; Prepared = true;
        }
        static string Txt(Dictionary<uint, byte[]> r, uint tag) { byte[] v; return r.TryGetValue(tag, out v) ? Encoding.ASCII.GetString(v).Trim('\0', ' ') : ""; }
        static int Num(Dictionary<uint, byte[]> r, uint tag) { int n; return int.TryParse(Txt(r, tag), out n) ? n : -1; }
        static SortedDictionary<uint, string> Ask(string level, string study) { SortedDictionary<uint, string> q = new SortedDictionary<uint, string>(); q[0x00080052] = level; q[0x0020000D] = study; return q; }
        // ---- the values of the tags. They come with the answer about the number of images, so it costs no more questions
        static readonly uint[] asked = { 0x00100020, 0x00100010, 0x00100030, 0x00080020 }; static readonly string[] called = { "patient ID", "patient name", "birth date", "study date" };
        void More(SortedDictionary<uint, string> q) { if (!Tags || noTags) return; q[0x00080005] = ""; foreach (uint t in asked) q[t] = ""; }
        // A PACS that does not like the longer question gets the short one
        List<Dictionary<uint, byte[]>> Studies(Assoc a, SortedDictionary<uint, string> q, int max) { if (!Tags || noTags) return a.Find(q, max); More(q); try { return a.Find(q, max); } catch (NoSearch) { noTags = true; q.Remove(0x00080005); foreach (uint t in asked) q.Remove(t); return a.Find(q, max); } }
        // The same form for both sides: a name without empty parts at the end and without difference between capital and small letters, a date without dots
        static string Even(int i, string v)
        {
            v = (v ?? "").Trim(' ', '\0'); if (i >= 2) return v.Replace(".", "").Replace("-", ""); if (i == 0) return v; string[] g = v.Split('='); for (int k = 0; k < g.Length; k++) g[k] = string.Join("^", g[k].Split('^').Select(delegate(string x) { return System.Text.RegularExpressions.Regex.Replace(x, @"\s+", " ").Trim(); })).TrimEnd('^'); return string.Join("=", g).TrimEnd('=').ToUpperInvariant();
        }
        // The values that were sent. Corrected copies are read, one for every series and those with typed values
        List<string[]> Mine(StudyRow s, out bool gap)
        {
            List<string[]> l = new List<string[]>(); gap = false; HashSet<Meta> plain = new HashSet<Meta>(), copy = new HashSet<Meta>(); int typed = 0; Head h = null; foreach (Rec r in s.Files)
            {
                if (Late(r) || r.M == null) continue; if (!r.Changed) { if (plain.Add(r.M)) l.Add(asked.Select(delegate(uint t) { return r.M.Get(t) ?? ""; }).ToArray()); continue; }
                if (St == null) { gap = true; continue; } if (!copy.Add(r.M) && !(St.Typed.Has(r.Sop) && ++typed <= 20)) continue; try { if (h == null) h = new Head(); if (h.Load(St.PathOf(r, Root)) != Kind.Ok) { gap = true; continue; } l.Add(asked.Select(delegate(uint t) { return h.Str(t); }).ToArray()); } catch (DmException) { gap = true; }
            }
            return l;
        }
        // Gives true when the PACS has another value
        bool OtherTags(Assoc a, StudyRow s)
        {
            Dictionary<uint, byte[]> told = s.Told; s.Told = null; if (told == null && !noTags) try { foreach (Dictionary<uint, byte[]> x in Studies(a, Ask("STUDY", s.Study), int.MaxValue)) if (Txt(x, 0x0020000D) == s.Study) told = x; } catch (NoSearch) { }
            if (told == null || noTags) { s.Values = "The PACS does not tell the values"; Interlocked.Increment(ref Silent); return false; } bool gap; List<string[]> mine = Mine(s, out gap); if (mine.Count == 0) { s.Values = "The copies could not be read"; Interlocked.Increment(ref Silent); return false; }
            List<string> other = new List<string>(), quiet = new List<string>(); string cs = Txt(told, 0x00080005);
            for (int i = 0; i < asked.Length; i++)
            {
                byte[] b; told.TryGetValue(asked[i], out b); if (b == null || Encoding.ASCII.GetString(b).Trim('\0', ' ').Length == 0) { if (mine.Any(delegate(string[] m) { return Even(i, m[i]).Length > 0; })) quiet.Add(called[i]); continue; }
                List<string> say = new List<string>(); if (cs.Length > 0) say.Add(Dm.Tags.Enc(cs).GetString(b)); else { try { say.Add(new UTF8Encoding(false, true).GetString(b)); } catch (ArgumentException) { } say.Add(Dm.Tags.Latin.GetString(b)); }   // without a character set the PACS may have used any of them
                if (!say.Any(delegate(string v) { return mine.Any(delegate(string[] m) { return Even(i, m[i]) == Even(i, v); }); })) { string v = say[0].Trim('\0', ' '); other.Add(called[i] + " " + (v.Length > 40 ? v.Substring(0, 40) + "..." : v)); }
            }
            if (other.Count > 0) s.Values = "The PACS has " + string.Join(", ", other); else if (quiet.Count > 0) s.Values = "The PACS does not tell the " + string.Join(", ", quiet); else s.Values = gap ? "The same, but not all copies could be read" : "The same"; if (other.Count == 0 && (quiet.Count > 0 || gap)) Interlocked.Increment(ref Silent); return other.Count > 0;
        }
        // How many images the PACS says that it has
        int Count(Assoc a, StudyRow s)
        {
            SortedDictionary<uint, string> q; if (!noCount) { q = Ask("STUDY", s.Study); q[0x00201208] = ""; List<Dictionary<uint, byte[]>> r = Studies(a, q, int.MaxValue); if (r.Count == 0) return 0; int most = 0; foreach (Dictionary<uint, byte[]> x in r) { string id = Txt(x, 0x0020000D); if (id == s.Study && Tags) s.Told = x; if (id.Length == 0 || id == s.Study) most = Math.Max(most, Num(x, 0x00201208)); } if (most > 0) return most; }
            // Some PACS do not count images per study. -1: it has the study, but does not say how many images
            q = Ask("SERIES", s.Study); q[0x0020000E] = ""; q[0x00201209] = ""; int sum = 0; List<Dictionary<uint, byte[]>> all = a.Find(q); if (all.Count > 0) noCount = true; foreach (Dictionary<uint, byte[]> x in all) { int k = Num(x, 0x00201209); if (k < 0) return -1; sum += k; } return sum;
        }
        // What the PACS has with this ID may be an old version: it needs a correction, or its corrected values have not been sent
        static bool Late(Rec r) { return r.Need || (State.Corrected(r) || r.Kept || r.HasTwins) && !r.Sent; }
        // Compares the ID of every image. has: images here that the PACS has. listed: images that the PACS told about
        static void Compare(Assoc a, StudyRow s, out int has, out int listed)
        {
            has = listed = 0; s.Gone = null; SortedDictionary<uint, string> q = Ask("SERIES", s.Study); q[0x0020000E] = ""; List<Dictionary<uint, byte[]>> series; HashSet<Key> here = new HashSet<Key>(); foreach (Rec r in s.Files) if (!Late(r)) here.Add(r.Sop);
            try
            {
                series = a.Find(q); HashSet<string> did = new HashSet<string>(StringComparer.Ordinal); foreach (Dictionary<uint, byte[]> x in series)
                {
                    string id = Txt(x, 0x0020000E); if (id.Length == 0 || !did.Add(id)) continue; q = Ask("IMAGE", s.Study); q[0x00080018] = ""; q[0x0020000E] = id;
                    foreach (Dictionary<uint, byte[]> i in a.Find(q)) { byte[] b = Encoding.ASCII.GetBytes(Txt(i, 0x00080018)); if (b.Length == 0) continue; string of = Txt(i, 0x0020000D); if (of.Length > 0 && of != s.Study) continue; listed++; Key k = Key.New(); k.Add(b, 0, b.Length); if (here.Remove(k)) has++; }
                }
                if (listed > 0) { s.Gone = new List<Rec>(); foreach (Rec r in s.Files) if (Late(r) || here.Contains(r.Sop)) s.Gone.Add(r); }
            }
            catch (NoSearch) { }
        }
        // Complete means that the PACS has told that it has every single image. People delete their originals after this
        void Set(StudyRow s, int there, Assoc a)
        {
            int has = 0, listed = 0, late = 0; if (there != 0) Compare(a, s, out has, out listed); foreach (Rec r in s.Files) if (Late(r)) late++;
            string status; if (there == 0) status = "Not in the PACS"; else if (listed == 0) status = there >= s.Here ? (late > 0 ? late + " missing" : NotCompared) : (there > 0 ? (s.Here - there) + " missing" : "Error: The PACS does not tell which images it has"); else if (has == s.Here) status = "Complete"; else if (has == 0 && late == 0) { status = "Not in the PACS"; there = 0; } else { status = (s.Here - has) + " missing"; there = has; }
            if (status == "Complete" && s.Differ > 0) status = s.Differ + " not sent: same ID as another image"; if (Tags && there != 0 && !status.StartsWith("Error", StringComparison.Ordinal) && (s.Other = OtherTags(a, s)) && status == "Complete") status = OtherValues; s.There = Math.Max(0, there); s.Status = status;
            if (status == "Complete") Interlocked.Increment(ref Complete); else if (status == OtherValues) Interlocked.Increment(ref Others); else if (status == "Not in the PACS") Interlocked.Increment(ref Absent); else if (status == NotCompared) Interlocked.Increment(ref Unsure); else if (status.StartsWith("Error", StringComparison.Ordinal)) Interlocked.Increment(ref Failed); else Interlocked.Increment(ref Missing); if (Found != null) Found(s); Interlocked.Increment(ref Done);
        }
        void Bad(StudyRow s, string why) { s.Status = "Error: " + why; if (Found != null) Found(s); Interlocked.Increment(ref Failed); Interlocked.Increment(ref Done); }
        // Asks about many studies at once. Studies that are not in the answer are asked about one at a time until the PACS has shown that it understands lists
        void Many(Assoc a, List<StudyRow> todo)
        {
            SortedDictionary<uint, string> q = Ask("STUDY", string.Join("\\", todo.Select(delegate(StudyRow s) { return s.Study; }))); q[0x00201208] = ""; Dictionary<string, int> got = new Dictionary<string, int>(StringComparer.Ordinal); bool odd = false;
            foreach (Dictionary<uint, byte[]> r in Studies(a, q, Batch * 4)) { string id = Txt(r, 0x0020000D); if (Tags) foreach (StudyRow s in todo) if (s.Study == id) s.Told = r; int n, o = Num(r, 0x00201208); got.TryGetValue(id, out n); got[id] = Math.Max(n, o); }
            foreach (string k in got.Keys) if (!todo.Any(delegate(StudyRow s) { return s.Study == k; })) odd = true; if (odd) { lists = -1; return; } if (got.Count > 1 && lists == 0) lists = 1;
            for (int i = todo.Count - 1; i >= 0 && !Stop; i--)
            {
                StudyRow s = todo[i]; int n; if (!got.TryGetValue(s.Study, out n)) { if (lists != 1 || got.Count == 0) { n = Count(a, s); if (n != 0 && ++lies >= 3) lists = -1; } else n = 0; } else if (n <= 0) n = Count(a, s); Set(s, n, a); todo.RemoveAt(i); if (lists < 0) return;
            }
        }
        protected override void Run()
        {
            Prepare(); if (Stop || Total == 0) return; if (t.Nodes.Count == 0) throw new DmException("There is no server to ask"); int next = 0; object gate = new object(); string[] pair = { Assoc.FindClass + "|" + Assoc.ImplicitVr }; lastOk = Mono.Now; string down = "";
            All(Math.Min(t.Connections > 0 ? Math.Min(8, t.Connections) : 8, Rows.Count), delegate(int i)
            {
                Assoc a = null; int node = i, wait = 0; List<StudyRow> todo = new List<StudyRow>(); int tries = 0;
                try
                {
                    while (!Stop && fatal == null)
                    {
                        if (todo.Count == 0)
                        {
                            tries = 0; lock (gate) while (next < Rows.Count && todo.Count < (lists < 0 || noCount ? 1 : Batch)) { StudyRow s = Rows[next]; if (todo.Count > 0 && todo[0].Ae != s.Ae) break; next++; if (s.Study.Length == 0) Bad(s, "Cannot be checked, the images have no study ID"); else if (s.Study.IndexOfAny(new char[] { '*', '?', '\\' }) >= 0 || s.Study.Length > 64) Bad(s, "Cannot be checked, the study ID is not valid"); else if (s.Ae.Length == 0) Bad(s, "No AE title is chosen"); else todo.Add(s); }
                            if (todo.Count == 0) { lock (gate) if (next >= Rows.Count) break; continue; }
                        }
                        string ae = todo[0].Ae; bool linked = false; Node n = t.Nodes[node % t.Nodes.Count]; try
                        {
                            if (a != null && a.Called != ae) { a.Release(); a = null; }
                            if (a == null) { a = new Assoc(n.Host, n.Port, t.Tls, t.Thumb, t.Calling, ae, pair, t.Timeout * 1000); if (!a.Accepts(pair[0])) { fatal = "The PACS does not let this program search. Ask for query rights (C-FIND) for " + t.Calling + "."; break; } }
                            linked = true; lock (gate) { lastOk = Mono.Now; Wait = ""; } if (todo.Count > 1 && lists >= 0) Many(a, todo); while (todo.Count > 0 && !Stop) { StudyRow s = todo[todo.Count - 1]; int c = Count(a, s); Set(s, c, a); todo.RemoveAt(todo.Count - 1); tries = 0; } wait = 0;
                        }
                        catch (Rejected e) { a = null; node++; down = e.Message; if (e.Permanent && ++tries >= t.Nodes.Count) { foreach (StudyRow s in todo) Bad(s, e.Message); todo.Clear(); } else if (!e.Permanent) Pause(ref wait, gate, down); }
                        catch (Exception e)
                        {
                            if (a != null) a.Dispose(); a = null; node++; down = Sender.Clean(e); if (!linked) { Pause(ref wait, gate, down); continue; }
                            // The question itself failed: first without lists, then the study is given up
                            if (todo.Count > 1 && lists >= 0) { if (++lies >= 3) lists = -1; } else if (++tries >= 3 * t.Nodes.Count) { StudyRow s = todo[todo.Count - 1]; Bad(s, down); todo.RemoveAt(todo.Count - 1); tries = 0; }
                        }
                    }
                }
                finally { if (a != null) a.Release(); }
            }); Wait = ""; if (fatal != null) throw new DmException(fatal);
        }
        // No server could be reached. After three minutes there is no point in going on
        void Pause(ref int wait, object gate, string why) { wait = Math.Min(5000, Math.Max(200, wait * 2)); lock (gate) { double s = (Mono.Now - lastOk).TotalSeconds; if (s > 180) { fatal = "No server answers: " + why; return; } if (s > 5) Wait = "No server answers: " + why + ". Trying again"; } for (int k = 0; k < wait / 50 && !Stop; k++) Thread.Sleep(50); }
    }
}
