namespace Dm
{
    public sealed class Step : Row
    {
        string detail = "", state = "wait"; public string Name { get; private set; } public Step(string name) { Name = name; }
        public string Detail { get { return detail; } set { if (detail != value) { detail = value; P("Detail"); } } }
        public string State { get { return state; } set { if (state != value) { state = value; P("State"); } } }   // wait, run, ok, warn, bad, skip
    }
    // What to say about it. Fix: what a button can change: port, tls, plain, cert or ""
    public sealed class Verdict
    {
        public string Code { get; private set; } public string Level { get; private set; } public string Head { get; private set; } public string Do { get; private set; } public string Fix = ""; public int Port; public bool Tls; public string Thumb = "", Cert = "";
        public Verdict(string code, string level, string head, string todo) { Code = code; Level = level; Head = head; Do = todo; }
        internal Verdict With(string fix, Talk t) { Fix = fix; Port = t.Port; Tls = t.Tls; if (t.Tls && !t.Trusted) { Thumb = t.Thumb; Cert = t.Cert; } return this; }
    }

    // One try to talk DICOM on a port, with or without TLS
    public sealed class Talk
    {
        public const string Ping = "1.2.840.10008.1.1|" + Assoc.ImplicitVr; public int Port; public bool Tls, Trusted = true; public string Why = "", Thumb = "", Cert = ""; public double Ms; public volatile bool Closed; volatile Assoc a;
        // run, ok, echo (let in, but the test failed), called, calling, busy, no, abort, silent, closed, odd, gone
        public volatile string Is = "run"; public bool Over { get { return Is != "run"; } } public bool Dicom { get { string s = Is; return s == "ok" || s == "echo" || s == "called" || s == "calling" || s == "busy" || s == "no" || s == "abort"; } }
        public Talk(int port, bool tls) { Port = port; Tls = tls; }
        internal void Kill() { Assoc x = a; if (x != null) x.Kill(); }
        internal void Run(string host, string thumb, string calling, string called, int ms, Func<bool> stop)
        {
            System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); string end;
            try
            {
                if (Tls) { end = Shake(host, thumb, ms); if (end.Length > 0) { Is = end; return; } w.Restart(); }
                a = new Assoc(host, Port, Tls, Trusted ? thumb : Thumb, calling, called, new string[] { Ping }, ms, 1, Math.Min(ms, 4000)); if (stop()) { a.Kill(); Is = "gone"; return; }
                try { a.Echo(); end = "ok"; } catch (Exception e) { Why = Sender.Clean(e); end = "echo"; }
            }
            catch (Rejected e) { Why = e.Message; end = e.Ae && Why.Contains("does not know the AE") ? "calling" : (e.Ae && Why.Contains("does not accept the AE") ? "called" : (e.Ae || e.Permanent ? "no" : "busy")); }
            catch (NoDicom e) { Why = Sender.Clean(e); end = Kind(e.InnerException); }
            catch (Exception e) { Why = Sender.Clean(e); end = Sender.TimedOut(e) ? "silent" : "gone"; }
            Ms = w.Elapsed.TotalMilliseconds; Is = end; if (a != null) a.Release(); Closed = true;
        }
        static string Kind(Exception e)
        {
            if (e == null) return "odd"; if (Sender.TimedOut(e)) return "silent"; if (e is SocketException || e.InnerException is SocketException) return "closed"; return e.Message.Contains("cancelled") ? "abort" : (e.Message.Contains("closed") ? "closed" : "odd");
        }
        // Only the handshake, to see the certificate. Nothing is sent over the connection, so any certificate will do here
        string Shake(string host, string thumb, int ms)
        {
            Socket s = null; try
            {
                IPAddress one; IPAddress[] all = IPAddress.TryParse(host, out one) ? new IPAddress[] { one } : Dns.GetHostAddresses(host); Knock k = new Knock(Port); s = k.Open(all, Math.Min(ms, 4000)); if (s == null) { Why = "The port does not answer"; return "gone"; } s.ReceiveTimeout = s.SendTimeout = ms;
                using (SslStream x = new SslStream(new NetworkStream(s), false, delegate(object o, X509Certificate c, X509Chain ch, SslPolicyErrors er) { if (c != null) { Thumb = c.GetCertHashString(); Cert = c.Subject; } Trusted = er == SslPolicyErrors.None || Thumb.Length > 0 && string.Equals(Thumb, thumb.Replace(" ", "").Replace(":", ""), StringComparison.OrdinalIgnoreCase); return true; }))
                    x.AuthenticateAsClient(host, null, System.Security.Authentication.SslProtocols.Tls12, false);
                return "";
            }
            catch (Exception e)
            {
                if (Sender.TimedOut(e)) { Why = "No answer to TLS"; return "silent"; } bool gone = e.InnerException is SocketException; try { gone |= e is IOException && s.Poll(0, SelectMode.SelectRead) && s.Available == 0; } catch (Exception) { gone = true; }
                Why = gone && !(e is System.Security.Authentication.AuthenticationException) ? "The connection was cut" : "No TLS that this program can use"; return gone && !(e is System.Security.Authentication.AuthenticationException) ? "closed" : "odd";
            }
            finally { if (s != null) s.Close(); }
        }
    }

    // Is there anyone on the port? All addresses of the name are tried at the same time
    sealed class Knock
    {
        public readonly int Port; public volatile string Is = "run"; public string Own = ""; public Knock(int port) { Port = port; } public bool Over { get { return Is != "run"; } }
        public void Run(IPAddress[] all, int ms) { try { Socket s = Open(all, ms); if (s != null) s.Close(); } catch (Exception) { Is = "silent"; } }
        // Windows needs 2 seconds to believe that a port is refused, so ms should be more than that
        public Socket Open(IPAddress[] all, int ms)
        {
            Socket[] s = new Socket[all.Length]; IAsyncResult[] r = new IAsyncResult[all.Length]; string end = "silent"; Socket won = null; System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); int left = all.Length;
            for (int i = 0; i < all.Length; i++) try { s[i] = new Socket(all[i].AddressFamily, SocketType.Stream, ProtocolType.Tcp); r[i] = s[i].BeginConnect(all[i], Port, null, null); } catch (SocketException) { left--; }
            while (won == null && left > 0 && w.ElapsedMilliseconds < ms)
            {
                for (int i = 0; i < all.Length && won == null; i++) if (r[i] != null && r[i].IsCompleted) { try { s[i].EndConnect(r[i]); won = s[i]; } catch (SocketException e) { if (e.SocketErrorCode == SocketError.ConnectionRefused) end = "refused"; else if (e.SocketErrorCode == SocketError.AccessDenied && end != "refused") end = "denied"; } r[i] = null; left--; }
                if (won == null) Thread.Sleep(10);
            }
            foreach (Socket x in s) if (x != null && x != won) x.Close(); if (won != null) { Own = Facts.Text(((IPEndPoint)won.LocalEndPoint).Address); end = "open"; } Is = end; return won;
        }
    }

    // What the checks found. Apart from the checks, so that every conclusion can be tried without a network
    public sealed class Facts
    {
        public string Host = "", Calling = "", Called = "", Own = ""; public int Port; public bool Tls, Adapter = true, Gateway = true, Route = true, Ping, Alive; public string Dns = "ok", Reach = "open";   // Dns: ok, none, silent. Reach: open, refused, silent, denied. Alive: another port said yes or no
        public Talk Set, Flip, Found; public int No, Kinds; public string NoNames = "", Other = ""; const string Keeper = "the person who looks after the PACS"; public const int SlowMs = 2000;
        internal static string Text(IPAddress a) { return (a.AddressFamily == AddressFamily.InterNetworkV6 && a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).ToString(); }
        static Verdict V(string code, string level, string head, string todo) { return new Verdict(code, level, head, todo); }
        public Verdict Judge()
        {
            string me = Own.Length > 0 ? Own : "of this computer", untrusted = " Its certificate is not trusted by this computer yet.";
            if (!Adapter || Dns != "ok" && !Gateway) return V("net", "bad", "This computer has no network connection", "Check the cable, the Wi-Fi or the VPN. Then check again.");
            if (Dns == "none") return V("name", "bad", "The address was not found", "No server has the name " + Host + ". Check the spelling, or write its IP address instead.");
            if (Dns == "silent") return V("dns", "bad", "The address could not be looked up", "The network does not answer when the program asks for " + Host + ". Check the VPN, or write the IP address of the PACS instead.");
            if (!Route) return V("net", "bad", "This computer has no way to the PACS", "It is on a network that does not lead to " + Host + ". Check the cable, the Wi-Fi or the VPN.");
            Talk t = Set; if (t != null && t.Dicom) switch (t.Is)
            {
                case "called": return Called.Length == 0 ? V("called", "bad", "The PACS wants to be called by its AE title", "Ask " + Keeper + " for the AE title and fill it in.") : V("called", "bad", "Wrong AE title for the PACS", "The PACS does not answer to " + Called + ". Ask " + Keeper + " for the right one. Capital letters matter.");
                case "calling": return V("calling", "bad", "The PACS does not know this program", "Ask " + Keeper + " to add the AE title " + Calling + " with the address " + me + ".");
                case "busy": return V("busy", "warn", "The PACS is busy", "It has too many connections right now. Wait a few minutes and check again. Use fewer connections under Settings if it happens often.");
                case "no": case "abort": return V("refused", "bad", "The PACS says no to the connection", "It does not say why. Ask " + Keeper + " to check the AE titles " + Calling + " and " + (Called.Length > 0 ? Called : "of the PACS") + ", and that the address " + me + " is allowed.");
                case "echo": return V("echo", "warn", "The PACS lets the program in, but the test failed", t.Why + ". Images may still work. Ask " + Keeper + " if C-ECHO is turned off.");
                default:
                    if (t.Tls && !t.Trusted) return V("cert", "bad", "The certificate of the PACS is not trusted", "Encryption works, but this computer does not know the certificate. Trust it if the fingerprint is right.").With("cert", t);
                    if (Kinds > 0 && No == Kinds) return V("formats", "bad", "The PACS does not take the images", "The connection works, but no image format is accepted. Ask " + Keeper + " to allow storage from " + Calling + ".");
                    if (No > 0) return V("formats", "warn", "The PACS works, but not for all images", "It does not accept: " + NoNames + ". Ask " + Keeper + " to allow it. Those images will fail.");
                    if (t.Ms >= SlowMs) return V("slow", "warn", "The PACS works, but it is slow to answer", "It needed " + (t.Ms / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " seconds. Often the PACS tries to look up the name of this computer. Ask " + Keeper + " to add " + me + ".");
                    return V("works", "ok", "Everything works", "The PACS answers and accepts this program. Nothing has to be changed.");
            }
            if (Flip != null && Flip.Dicom) return Flip.Tls ? V("tls", "bad", "The PACS requires encryption (TLS)", "It closes connections without encryption. Turn on TLS." + (Flip.Trusted ? "" : untrusted)).With("tls", Flip) : V("plain", "bad", "The PACS does not use encryption", "It answers without TLS. Turn off TLS for this PACS.").With("plain", Flip);
            if (Found != null) { bool ok = Found.Is == "ok"; return V("port", "bad", "Wrong port. The PACS answers on " + Found.Port, "Use port " + Found.Port + " instead of " + Port + (Found.Tls == Tls ? "." : (Found.Tls ? ", with encryption (TLS)." : ", without encryption.")) + (Found.Trusted ? "" : untrusted) + (ok ? "" : " One more thing may have to be corrected after that.")).With("port", Found); }
            if (Reach == "denied") return V("firewall", "bad", "This computer stops the connection", "A firewall or security program on this computer blocks port " + Port + ". Ask IT to allow it.");
            if (Reach == "refused") return V("nothing", "bad", "No PACS answers on port " + Port, "The server is on, but nothing uses that port. Check the port number, and ask " + Keeper + " if the PACS is running.");
            if (Reach == "silent") return Ping || Alive ? V("firewall", "bad", "A firewall probably stops port " + Port, "The server is on, but the port gives no answer. Ask IT to open port " + Port + " from " + me + " to " + Host + ".") : V("down", "bad", "The server cannot be reached", "It may be turned off, or a firewall stops everything. Check the address, and ask " + Keeper + " if the server is on.");
            string a = t == null ? "" : t.Is, b = Flip == null ? "" : Flip.Is; if (a == "closed" && b == "closed") return V("blocked", "bad", "This computer is probably blocked by the PACS", "Every connection is closed at once. Ask " + Keeper + " to allow the address " + me + ".");
            if ((a == "silent" || a == "run") && b != "odd") return V("silent", "bad", "The port is open, but nobody says anything", "The PACS has probably hung. Ask " + Keeper + " to restart it. Also check that " + Port + " is the right port.");
            return V("other", "bad", "Something else than a PACS answers on port " + Port, "It does not speak DICOM. Check the port number with " + Keeper + ".");
        }
    }

    // Finds where it stops between this computer and a PACS. Contacts only the address it was given and sends no images
    public sealed class TroubleJob : Job
    {
        public static int[] CommonPorts = { 104, 11112, 4242, 2762, 80, 443 }; public int[] Ports = CommonPorts; public int LimitMs = 14000; public readonly Facts F = new Facts(); public readonly List<Step> Steps = new List<Step>(); public Verdict Result; public DateTime At = DateTime.Now;
        readonly string host, thumb, called; readonly Catalog cat; readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch(); readonly List<Talk> talks = new List<Talk>(); IPAddress[] ip; volatile string dns = ""; volatile bool netDone, pingDone; long pingMs = -1;
        // cat: the scanned files, null when there are none. Then the common formats are tried
        public TroubleJob(string host, int port, bool tls, string thumb, string calling, string called, Catalog cat)
        {
            this.host = F.Host = (host ?? "").Trim(); F.Port = port; F.Tls = tls; this.thumb = thumb ?? ""; F.Calling = (calling ?? "").Trim(); F.Called = (called ?? "").Trim(); this.called = F.Called.Length > 0 ? F.Called : "ANY-SCP"; this.cat = cat; Title = "PACS connection test";
            foreach (string s in new string[] { "This computer", "Address", "Server", "Port " + port, "DICOM", "AE titles", "Connection test", "Image formats" }) Steps.Add(new Step(s));
        }
        void Set(int i, string state, string detail) { Steps[i].Detail = detail; Steps[i].State = state; }
        static void Go(Action a) { Thread t = new Thread(delegate() { try { a(); } catch (Exception) { } }, 512 * 1024); t.IsBackground = true; t.Start(); }
        bool Until(Func<bool> f, int ms) { long end = Math.Min(LimitMs, clock.ElapsedMilliseconds + ms); while (!f()) { if (Stop || clock.ElapsedMilliseconds >= end) return false; Thread.Sleep(15); } return !Stop; }
        Talk Try(int port, bool tls, int ms) { Talk t = new Talk(port, tls); lock (talks) talks.Add(t); Go(delegate() { t.Run(host, thumb, F.Calling, called, ms, delegate() { return Stop; }); }); return t; }
        Knock Tap(int port) { Knock k = new Knock(port); IPAddress[] a = ip; Go(delegate() { k.Run(a, 3500); }); return k; }
        Knock[] TapAll() { return Ports.Where(delegate(int p) { return p != F.Port; }).Select(delegate(int p) { return Tap(p); }).ToArray(); }

        void Net()
        {
            bool up = false, gate = false; foreach (System.Net.NetworkInformation.NetworkInterface n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue; System.Net.NetworkInformation.IPInterfaceProperties p = n.GetIPProperties();
                foreach (System.Net.NetworkInformation.UnicastIPAddressInformation u in p.UnicastAddresses) { byte[] b = u.Address.GetAddressBytes(); if (b.Length == 4 ? !(b[0] == 169 && b[1] == 254) : !u.Address.IsIPv6LinkLocal) up = true; } foreach (System.Net.NetworkInformation.GatewayIPAddressInformation g in p.GatewayAddresses) if (!g.Address.Equals(IPAddress.Any)) gate = true;
            }
            F.Adapter = up; F.Gateway = gate; netDone = true;
        }
        void Lookup()
        {
            IPAddress one; if (IPAddress.TryParse(host, out one)) { ip = new IPAddress[] { one }; dns = "ok"; return; }
            try { ip = Dns.GetHostAddresses(host); dns = ip.Length > 0 ? "ok" : "none"; } catch (SocketException e) { dns = e.SocketErrorCode == SocketError.TryAgain ? "silent" : "none"; } catch (Exception) { dns = "none"; }
        }
        // Asks Windows which way it would take. A UDP socket that is only connected sends nothing
        static string Way(IPAddress a) { try { using (Socket u = new Socket(a.AddressFamily, SocketType.Dgram, ProtocolType.Udp)) { u.Connect(a, 9); return Facts.Text(((IPEndPoint)u.LocalEndPoint).Address); } } catch (SocketException) { return ""; } }
        void Pinging() { using (System.Net.NetworkInformation.Ping p = new System.Net.NetworkInformation.Ping()) for (int i = 0; i < 2 && pingMs < 0 && !Stop; i++) try { System.Net.NetworkInformation.PingReply r = p.Send(ip[0], 1500); if (r.Status == System.Net.NetworkInformation.IPStatus.Success) pingMs = r.RoundtripTime; } catch (Exception) { } pingDone = true; }

        protected override void Run()
        {
            clock.Start(); try { Thread.CurrentThread.Priority = ThreadPriority.AboveNormal; Look(); } catch (Exception e) { Log.Enqueue("error|" + e); if (!Stop) Result = new Verdict("error", "bad", "The check itself failed", e.Message); }
            if (Stop) Result = new Verdict("stopped", "warn", "Stopped", "The check was stopped before it was done."); else if (Result == null) Result = F.Judge();
            foreach (Step s in Steps) if (s.State == "wait" || s.State == "run") { s.Detail = "Not checked"; s.State = "skip"; } lock (talks) foreach (Talk t in talks) if (!t.Over) t.Kill(); Log.Enqueue((Result.Level == "bad" ? "warn" : "info") + "|PACS connection test, " + host + ":" + F.Port + ": " + Result.Head);
        }
        void Look()
        {
            Set(0, "run", ""); Set(1, "run", ""); Go(Net); Go(Lookup); if (!Until(delegate() { return dns.Length > 0; }, 5000) && Stop) return; F.Dns = dns.Length > 0 ? dns : "silent"; Until(delegate() { return netDone; }, 1500); if (Stop) return;
            if (F.Dns != "ok") { bool net = F.Adapter && F.Gateway; Set(0, net ? "ok" : "bad", net ? "Has a network connection" : "No network connection"); if (net) Set(1, "bad", F.Dns == "none" ? host + " was not found" : "No answer about " + host); return; }
            IPAddress[] all = ip; foreach (IPAddress a in all) { F.Own = Way(a); if (F.Own.Length > 0) break; } F.Route = F.Own.Length > 0; bool local = all.All(delegate(IPAddress a) { return IPAddress.IsLoopback(a); }); if (F.Route) F.Adapter = true;
            Set(0, F.Route ? "ok" : "bad", !F.Route ? "No way to " + Facts.Text(all[0]) : (local ? "The PACS is on this computer" : "Connected with the address " + F.Own)); Set(1, "ok", string.Join(", ", all.Take(3).Select(delegate(IPAddress a) { return Facts.Text(a); }))); if (!F.Route) return;

            // Other ports are left alone when the right one answers, so nobody takes this for an attack
            Set(2, "run", ""); Set(3, "run", ""); Go(Pinging); Knock k = Tap(F.Port); Knock[] more = null; Until(delegate() { return k.Over; }, 500); if (k.Is != "open") more = TapAll(); Until(delegate() { return k.Over; }, 3600); if (Stop) return; F.Reach = k.Over ? k.Is : "silent"; if (k.Own.Length > 0) F.Own = k.Own;
            if (F.Reach == "open") Tell(k, null); else Talking(ref more);
            if (F.Reach == "open")
            {
                Set(4, "run", ""); Talk t = F.Set = Try(F.Port, F.Tls, 7000), u = null; Until(delegate() { return t.Over; }, 1500);
                if (!t.Dicom) { u = F.Flip = Try(F.Port, !F.Tls, 5000); if (more == null) more = TapAll(); Until(delegate() { return t.Dicom || u.Dicom || t.Over && u.Over; }, 7500); } if (Stop) return;
                if (t.Dicom) F.Flip = null; else if (!u.Dicom) Talking(ref more); if (Stop) return; Tell(k, more); Meet();
            }
            else { if (F.Reach == "silent" && F.Found == null) Until(delegate() { return pingDone; }, 3200); if (!Stop) Tell(k, more); }
        }
        // Is the PACS on another port?
        void Talking(ref Knock[] more)
        {
            Knock[] m = more; if (!Until(delegate() { return m.All(delegate(Knock x) { return x.Over; }); }, 3700) && Stop) return; F.Alive = m.Any(delegate(Knock x) { return x.Is == "open" || x.Is == "refused"; }); int[] open = m.Where(delegate(Knock x) { return x.Is == "open"; }).Select(delegate(Knock x) { return x.Port; }).ToArray(); F.Other = string.Join(", ", open); if (open.Length == 0) return;
            Talk[] last = new Talk[open.Length]; int left = open.Length; List<Talk> got = new List<Talk>(); for (int i = 0; i < open.Length; i++) { int p = open[i]; Go(delegate() { bool tls = p == 2762 || p == 443; foreach (bool way in new bool[] { tls, !tls }) { Talk t = new Talk(p, way); lock (talks) talks.Add(t); if (Stop) break; t.Run(host, thumb, F.Calling, called, 2500, delegate() { return Stop; }); if (t.Dicom) { lock (got) got.Add(t); break; } } Interlocked.Decrement(ref left); }); }
            Until(delegate() { lock (got) return Volatile.Read(ref left) == 0 || got.Any(delegate(Talk t) { return t.Is == "ok"; }); }, 6000); lock (got) F.Found = got.OrderBy(delegate(Talk t) { return t.Is == "ok" ? 0 : 1; }).ThenBy(delegate(Talk t) { return Array.IndexOf(Ports, t.Port); }).FirstOrDefault();
        }
        void Tell(Knock k, Knock[] more)
        {
            F.Ping = pingMs >= 0; bool open = F.Reach == "open", alive = open || F.Alive || F.Reach == "refused" || F.Ping; string ping = F.Ping ? "Answers ping in " + (pingMs < 1 ? "less than 1" : pingMs.ToString()) + " ms" : (pingDone ? "Does not answer ping, which is common" : "");
            Set(2, alive ? "ok" : "bad", alive ? (ping.Length > 0 ? ping : "Answers") : "No answer to ping or on any port"); string other = F.Found != null ? ". The PACS answers on port " + F.Found.Port : (F.Other.Length > 0 && !open ? (F.Other.Contains(",") ? ". Ports " + F.Other + " answer" : ". Port " + F.Other + " answers") + ", but not with DICOM" : "");
            Set(3, open && F.Found == null ? "ok" : "bad", (open ? "Answers" : (F.Reach == "refused" ? "Refused, nothing listens there" : (F.Reach == "denied" ? "Blocked on this computer" : "No answer"))) + other);
        }
        void Meet()
        {
            Talk t = F.Set, u = F.Flip; if (!t.Dicom)
            {
                Set(4, "bad", u.Dicom ? (u.Tls ? "The PACS answers only with TLS" : "The PACS answers only without TLS") : (t.Is == "closed" ? "The connection is closed at once" : (t.Is != "odd" && u.Is != "odd" ? "No answer" : "The answer is not DICOM")) + ", with and without TLS"); return;
            }
            Set(4, t.Tls && !t.Trusted ? "bad" : "ok", t.Tls ? (t.Trusted ? "Answers with TLS, the certificate is trusted" : "Answers with TLS, but the certificate is not trusted") : "Answers, without encryption"); bool inn = t.Is == "ok" || t.Is == "echo";
            Set(5, inn ? "ok" : (t.Is == "busy" ? "warn" : "bad"), inn ? (F.Called.Length > 0 ? F.Called : "The PACS") + " accepts " + F.Calling : t.Why); if (!inn) return; Set(6, t.Is == "ok" ? (t.Ms < Facts.SlowMs ? "ok" : "warn") : "warn", t.Is == "ok" ? "Answered in " + (t.Ms < Facts.SlowMs ? Math.Max(1, Math.Round(t.Ms)) + " ms" : (t.Ms / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " seconds") : t.Why); if (t.Is == "ok") Formats(t);
        }

        static string Plain(string ts) { string s = ts.StartsWith("1.2.840.10008.1.2", StringComparison.Ordinal) ? ts.Substring(17) : ts; switch (s) { case "": case ".1": case ".2": case ".1.99": return "uncompressed"; case ".5": return "RLE"; case ".4.50": case ".4.51": return "JPEG"; case ".4.57": case ".4.70": return "JPEG lossless"; case ".4.80": case ".4.81": return "JPEG-LS"; case ".4.90": case ".4.91": return "JPEG 2000"; } return s.StartsWith(".4.10", StringComparison.Ordinal) ? "video" : ts; }
        void Formats(Talk t)
        {
            // Some PACS allow only one connection, so the first one has to be closed
            Set(7, "run", ""); Until(delegate() { return t.Closed; }, 2000); if (Stop) return; List<string> want = cat == null ? new List<string>() : cat.Pairs(); bool own = want.Count > 0; if (!own) foreach (string c in new string[] { "2", "4", "1", "1.1", "6.1", "7" }) foreach (string s in new string[] { "", ".1", ".4.50", ".4.70", ".4.90", ".5" }) want.Add("1.2.840.10008.5.1.4.1.1." + c + "|1.2.840.10008.1.2" + s);
            List<string> ask = want.Take(100).ToList(); foreach (string x in want.Take(100)) if (x.EndsWith("|" + Assoc.ExplicitVr, StringComparison.Ordinal)) ask.Add(x.Substring(0, x.IndexOf('|') + 1) + Assoc.ImplicitVr); ask = ask.Distinct().Take(128).ToList();
            HashSet<string> yes = null; string why = ""; asked = false; Go(delegate() { Assoc a = null; try { a = new Assoc(host, F.Port, F.Tls, t.Trusted ? thumb : t.Thumb, F.Calling, called, ask, 5000, 1, 4000); yes = new HashSet<string>(ask.Where(a.Accepts)); } catch (Exception e) { why = Sender.Clean(e); } asked = true; if (a != null) a.Release(); });
            if (!Until(delegate() { return asked; }, 6000) || yes == null) { if (!Stop) Set(7, "warn", "Could not be checked" + (why.Length > 0 ? ": " + why : "")); return; }
            List<string> good = new List<string>(), bad = new List<string>(); int no = 0, n = 0; foreach (string x in want.Take(100)) { n++; int cut = x.IndexOf('|'); string name = Plain(x.Substring(cut + 1)); bool ok = yes.Contains(x) || x.EndsWith("|" + Assoc.ExplicitVr, StringComparison.Ordinal) && yes.Contains(x.Substring(0, cut + 1) + Assoc.ImplicitVr); if (!ok) no++; List<string> l = ok ? good : bad; if (!l.Contains(name)) l.Add(name); }
            // A format that nobody has asked for is no fault, but every PACS must take uncompressed images
            if (own) { F.Kinds = n; F.No = no; F.NoNames = string.Join(", ", bad); Set(7, no == 0 ? "ok" : (no == n ? "bad" : "warn"), no == 0 ? "Accepts everything in your files" : no + " of " + n + " kinds of images in your files are not accepted: " + F.NoNames); return; }
            F.Kinds = n; F.No = good.Contains("uncompressed") ? 0 : (good.Count == 0 ? n : no); F.NoNames = string.Join(", ", bad); bad = bad.Except(good).ToList(); Set(7, F.No == 0 ? "ok" : "bad", good.Count == 0 ? "None of the common formats is accepted" : "Accepts " + string.Join(", ", good) + (bad.Count > 0 ? ". Not " + string.Join(", ", bad) : ""));
        }
        volatile bool asked;

        public string Report()
        {
            StringBuilder s = new StringBuilder(); Verdict r = Result; Action<string> l = delegate(string x) { s.Append(x).Append("\r\n"); }; l("DICOM Migrator - PACS connection test"); l(""); l("Time:            " + At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)); l("PACS:            " + host + ", port " + F.Port + ", " + (F.Tls ? "TLS" : "no encryption") + ", AE title " + (F.Called.Length > 0 ? F.Called : "(not set)")); l("This computer:   " + (F.Own.Length > 0 ? F.Own : "address unknown") + ", AE title " + F.Calling); l("");
            if (r != null) { l("Result:          " + r.Head); l("What to do:      " + r.Do); if (r.Thumb.Length > 0) { l("Certificate:     " + r.Cert); l("Fingerprint:     " + r.Thumb + " (SHA-1)"); } l(""); }
            foreach (Step x in Steps) l((x.State == "ok" ? "OK      " : (x.State == "warn" ? "NOTE    " : (x.State == "bad" ? "FAILED  " : "-       "))) + x.Name.PadRight(17) + x.Detail); l("");
            l("Details"); lock (talks) foreach (Talk t in talks) l("  Port " + t.Port + (t.Tls ? " with TLS: " : " without TLS: ") + (t.Is == "ok" ? "C-ECHO answered in " + Math.Round(t.Ms) + " ms" : (t.Over ? (t.Why.Length > 0 ? t.Why : t.Is) : "no answer before the check ended"))); l("  Time used: " + Seconds.ToString("0.0", CultureInfo.InvariantCulture) + " seconds"); l(""); l("No images were sent. Only this address was contacted."); return s.ToString();
        }
    }
}
