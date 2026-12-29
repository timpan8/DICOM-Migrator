// A small web server for tests only, on this computer. Every path has its own answer. With a certificate it uses TLS 1.2 and nothing else
namespace Dm
{
    public sealed class TestWeb
    {
        public sealed class Page { public int Code = 200, Wait, Drip; public string To = ""; public byte[] Body = new byte[0]; public long Length = -1; }   // Length: -1 = the right one, -2 = not told, others = a lie
        readonly TcpListener l; readonly X509Certificate2 cert; public readonly ConcurrentDictionary<string, Page> Pages = new ConcurrentDictionary<string, Page>(); public readonly ConcurrentQueue<string> Asked = new ConcurrentQueue<string>(); public string Tls = "";
        public TestWeb(int port, X509Certificate2 cert) { this.cert = cert; l = new TcpListener(IPAddress.Loopback, port); l.Start(); Thread t = new Thread(delegate() { while (true) { TcpClient c; try { c = l.AcceptTcpClient(); } catch (Exception) { return; } Thread w = new Thread(delegate() { try { using (c) One(c); } catch (Exception) { } }); w.IsBackground = true; w.Start(); } }); t.IsBackground = true; t.Start(); }
        public void Put(string path, string text) { Page p = new Page(); p.Body = Encoding.UTF8.GetBytes(text); Pages[path] = p; }
        public void Put(string path, Page p) { Pages[path] = p; }
        void One(TcpClient c)
        {
            Stream s = c.GetStream(); if (cert != null) { SslStream x = new SslStream(s, false); x.AuthenticateAsServer(cert, false, (System.Security.Authentication.SslProtocols)3072, false); Tls = x.SslProtocol.ToString(); s = x; }
            StringBuilder b = new StringBuilder(); int k; while (b.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0 && (k = s.ReadByte()) >= 0) b.Append((char)k); string path = b.ToString().Split(' ')[1]; Asked.Enqueue(b.ToString()); Page p; if (!Pages.TryGetValue(path, out p)) { p = new Page(); p.Code = 404; }
            if (p.Wait > 0) Thread.Sleep(p.Wait); byte[] h = Encoding.ASCII.GetBytes("HTTP/1.1 " + p.Code + " X\r\n" + (p.To.Length > 0 ? "Location: " + p.To + "\r\n" : "") + (p.Length == -2 ? "" : "Content-Length: " + (p.Length >= 0 ? p.Length : p.Body.Length) + "\r\n") + "Content-Type: application/json\r\nConnection: close\r\n\r\n"); s.Write(h, 0, h.Length);
            if (p.Drip > 0) foreach (byte y in p.Body) { s.WriteByte(y); s.Flush(); Thread.Sleep(p.Drip); } else s.Write(p.Body, 0, p.Body.Length); s.Flush(); if (cert != null) s.Dispose(); else { c.Client.Shutdown(SocketShutdown.Send); Thread.Sleep(50); }
        }
        public void Close() { l.Stop(); }
    }
    // Holds a file, so that the next one who opens it gets no answer until it is let go: the way a share behaves when the other computer is gone
    public sealed class TestHold : IDisposable
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string p, uint a, uint s, IntPtr x, uint c, uint f, IntPtr t);
        [DllImport("kernel32", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr i, int il, IntPtr o, int ol, IntPtr r, IntPtr ov);
        [DllImport("kernel32")] static extern IntPtr CreateEventW(IntPtr a, bool m, bool i, IntPtr n);
        readonly SafeFileHandle h; public readonly bool On;
        public TestHold(string file)
        {
            h = CreateFileW(file, 0x80000000, 7, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero); IntPtr ov = Marshal.AllocHGlobal(64); for (int i = 0; i < 64; i++) Marshal.WriteByte(ov, i, 0); Marshal.WriteIntPtr(ov, 8 + 2 * IntPtr.Size, CreateEventW(IntPtr.Zero, true, false, IntPtr.Zero));
            bool r = DeviceIoControl(h, 0x00090000, IntPtr.Zero, 0, IntPtr.Zero, 0, IntPtr.Zero, ov); On = !h.IsInvalid && !r && Marshal.GetLastWin32Error() == 997;   // an exclusive oplock that is never given back
        }
        public void Dispose() { h.Dispose(); }
    }
}
