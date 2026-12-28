<#
A small DICOM receiver for speed tests against another computer. It counts the images and throws them away.
  powershell -ExecutionPolicy Bypass -File Start-TestServer.ps1 -Allow <address of the computer that sends>
Run as administrator with -Allow: opens the two ports in the firewall for that address only, and closes them when it ends (Ctrl+C or -Minutes).
The next port answers questions as text: LIST (all image UIDs), COUNT, RESET, DELAY <ms>, STOP.
#>
param([int]$Port = 11112, [string]$Allow = '', [int]$Minutes = 720, [int]$DelayMs = 0)
$ErrorActionPreference = 'Stop'
$p = New-Object CodeDom.Compiler.CompilerParameters; $cs = @'
using System; using System.Collections.Concurrent; using System.Collections.Generic; using System.IO; using System.Net; using System.Net.Sockets; using System.Text; using System.Threading;
public sealed class Sink {
    public readonly ConcurrentDictionary<string, long> Images = new ConcurrentDictionary<string, long>(); public long Got, Bytes; public int Open, Delay; public volatile bool End; TcpListener a, b;
    public Sink(int port, bool any) { IPAddress ip = any ? IPAddress.Any : IPAddress.Loopback; a = new TcpListener(ip, port); a.Start(500); b = new TcpListener(ip, port + 1); b.Start(5); Loop(a, Dicom); Loop(b, Ask); }
    void Loop(TcpListener l, Action<Socket> f) { Thread t = new Thread(delegate() { while (!End) { Socket s; try { s = l.AcceptSocket(); } catch (Exception) { return; } Thread w = new Thread(delegate() { try { using (s) f(s); } catch (Exception) { } }); w.IsBackground = true; w.Start(); } }); t.IsBackground = true; t.Start(); }
    public void Close() { End = true; a.Stop(); b.Stop(); }
    void Ask(Socket s) { using (StreamReader r = new StreamReader(new NetworkStream(s))) using (StreamWriter w = new StreamWriter(new NetworkStream(s))) { string q; while ((q = r.ReadLine()) != null) { if (q == "LIST") { foreach (string k in Images.Keys) w.WriteLine(k); } else if (q == "COUNT") w.WriteLine(Images.Count + " " + Interlocked.Read(ref Got) + " " + Interlocked.Read(ref Bytes) + " " + Open); else if (q == "RESET") { Images.Clear(); Got = 0; Bytes = 0; } else if (q.StartsWith("DELAY ")) Delay = int.Parse(q.Substring(6)); else if (q == "STOP") End = true; w.WriteLine("."); w.Flush(); } } }
    static void Full(Socket s, byte[] d, int at, int n) { while (n > 0) { int k = s.Receive(d, at, n, SocketFlags.None); if (k <= 0) throw new EndOfStreamException(); at += k; n -= k; } }
    static int B4(byte[] d, int i) { return d[i] << 24 | d[i + 1] << 16 | d[i + 2] << 8 | d[i + 3]; } static int B2(byte[] d, int i) { return d[i] << 8 | d[i + 1]; }
    static void Item(MemoryStream m, byte type, byte[] v) { m.WriteByte(type); m.WriteByte(0); m.WriteByte((byte)(v.Length >> 8)); m.WriteByte((byte)v.Length); m.Write(v, 0, v.Length); }
    static void Send(Socket s, byte type, byte[] v) { byte[] o = new byte[v.Length + 6]; o[0] = type; o[2] = (byte)(v.Length >> 24); o[3] = (byte)(v.Length >> 16); o[4] = (byte)(v.Length >> 8); o[5] = (byte)v.Length; Buffer.BlockCopy(v, 0, o, 6, v.Length); s.Send(o); }
    static void El(MemoryStream m, int e, byte[] v) { m.Write(new byte[] { 0, 0, (byte)e, (byte)(e >> 8), (byte)v.Length, (byte)(v.Length >> 8), 0, 0 }, 0, 8); m.Write(v, 0, v.Length); }
    static byte[] U2(int v) { return new byte[] { (byte)v, (byte)(v >> 8) }; }
    void Dicom(Socket s) {
        s.NoDelay = true; s.ReceiveBufferSize = 4 << 20; Interlocked.Increment(ref Open); byte[] h = new byte[6], buf = new byte[1 << 20]; MemoryStream cmd = new MemoryStream(); string sop = "", cls = ""; int msg = 0, field = 0; long bytes = 0;
        try { while (true) {
            Full(s, h, 0, 6); int len = B4(h, 2); if (len < 0 || len > 1 << 26) return; if (len > buf.Length) buf = new byte[len]; Full(s, buf, 0, len);
            if (h[0] == 1) {
                MemoryStream m = new MemoryStream(); m.Write(buf, 0, 68); int at = 68; byte[] user = new byte[0];
                while (at + 4 <= len) { int t = buf[at], n = B2(buf, at + 2), q = at + 4; if (t == 0x10) { byte[] v = new byte[n]; Buffer.BlockCopy(buf, q, v, 0, n); Item(m, 0x10, v); } else if (t == 0x20) { byte id = buf[q]; int i = q + 4; string ts = null; while (i < q + n) { int k = B2(buf, i + 2); if (buf[i] == 0x40 && ts == null) ts = Encoding.ASCII.GetString(buf, i + 4, k); i += 4 + k; } MemoryStream c = new MemoryStream(); c.Write(new byte[] { id, 0, 0, 0 }, 0, 4); Item(c, 0x40, Encoding.ASCII.GetBytes(ts)); Item(m, 0x21, c.ToArray()); } else if (t == 0x50) { int i = q; while (i < q + n) { int k = B2(buf, i + 2); if (buf[i] == 0x53) { user = new byte[k]; Buffer.BlockCopy(buf, i + 4, user, 0, k); } i += 4 + k; } } at = q + n; }
                MemoryStream u = new MemoryStream(); int pdu = 1 << 20; Item(u, 0x51, new byte[] { (byte)(pdu >> 24), (byte)(pdu >> 16), (byte)(pdu >> 8), (byte)pdu }); Item(u, 0x52, Encoding.ASCII.GetBytes("1.2.826.0.1.3680043.9.9999.1")); if (user.Length == 4) Item(u, 0x53, user); Item(m, 0x50, u.ToArray()); Send(s, 2, m.ToArray());
            }
            else if (h[0] == 4) { int at = 0; while (at + 6 <= len) { int n = B4(buf, at), id = buf[at + 4], f = buf[at + 5]; if ((f & 1) == 1) cmd.Write(buf, at + 6, n - 2); else bytes += n - 2; at += 4 + n;
                bool data = true; if ((f & 3) == 3) { byte[] c = cmd.ToArray(); cmd.SetLength(0); bytes = 0; int i = 0; while (i + 8 <= c.Length) { int e = c[i + 2] | c[i + 3] << 8, k = BitConverter.ToInt32(c, i + 4); i += 8; if (e == 0x100) field = c[i] | c[i + 1] << 8; else if (e == 0x110) msg = c[i] | c[i + 1] << 8; else if (e == 0x800) data = (c[i] | c[i + 1] << 8) != 0x101; else if (e == 0x1000) sop = Encoding.ASCII.GetString(c, i, k).TrimEnd('\0', ' '); else if (e == 2) cls = Encoding.ASCII.GetString(c, i, k); i += k; } if (data) continue; } else if ((f & 3) != 2) continue;
                if (field == 1) { if (Delay > 0) Thread.Sleep(Delay); Images[sop] = bytes; Interlocked.Increment(ref Got); Interlocked.Add(ref Bytes, bytes); }
                MemoryStream r = new MemoryStream(); El(r, 2, Encoding.ASCII.GetBytes(cls)); El(r, 0x100, U2(field | 0x8000)); El(r, 0x120, U2(msg)); El(r, 0x800, U2(0x101)); El(r, 0x900, U2(0)); if (field == 1) El(r, 0x1000, Encoding.ASCII.GetBytes(sop.Length % 2 == 1 ? sop + "\0" : sop)); MemoryStream g = new MemoryStream(); El(g, 0, BitConverter.GetBytes((int)r.Length)); r.WriteTo(g); byte[] o = new byte[g.Length + 6]; int w = (int)g.Length + 2; o[0] = (byte)(w >> 24); o[1] = (byte)(w >> 16); o[2] = (byte)(w >> 8); o[3] = (byte)w; o[4] = (byte)id; o[5] = 3; g.ToArray().CopyTo(o, 6); Send(s, 4, o); } }
            else if (h[0] == 5) { Send(s, 6, new byte[4]); return; } else return;
        } } finally { Interlocked.Decrement(ref Open); }
    }
}
'@
$p.CompilerOptions = '/optimize+'; $p.GenerateInMemory = $true; [void]$p.ReferencedAssemblies.AddRange(@('System.dll', 'System.Core.dll')); Add-Type -TypeDefinition $cs -CompilerParameters $p
$rule = 'DICOM test server (temporary)'; $s = $null
try {
    # The rule comes first. Otherwise Windows asks to open PowerShell for every network.
    if ($Allow) { [void](New-NetFirewallRule -DisplayName $rule -Direction Inbound -Action Allow -Protocol TCP -LocalPort $Port, ($Port + 1) -RemoteAddress $Allow -Profile Any) }
    $s = New-Object Sink($Port, [bool]$Allow); $s.Delay = $DelayMs
    Write-Host "Listening on port $Port. Ctrl+C stops it."; $end = (Get-Date).AddMinutes($Minutes); $last = 0
    while (-not $s.End -and (Get-Date) -lt $end) { Start-Sleep 1; $g = $s.Got; if ($g -ne $last) { Write-Host ("`r{0:N0} images, {1:N0}/s, {2} connections, {3:N1} GB     " -f $g, ($g - $last), $s.Open, ($s.Bytes / 1e9)) -NoNewline; $last = $g } }
} finally { if ($s) { $s.Close() }; if ($Allow) { Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue | Remove-NetFirewallRule }; Write-Host "`nStopped. The ports are closed." }
