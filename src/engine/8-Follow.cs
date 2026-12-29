namespace Dm
{
    // The hours when images may be sent. The clock on the wall decides, also on days when the clocks change. Nothing is remembered between the questions, so a clock that is set by hand is right at once
    public sealed class Hours
    {
        public readonly int From, To; public readonly bool Weekend; public TimeZoneInfo Zone; TimeZoneInfo Z { get { return Zone ?? TimeZoneInfo.Local; } }
        // from and to: 18:00, 18.00, 1800 or 18. The same time twice = the whole day. weekend: all of Saturday and Sunday
        public Hours(string from, string to, bool weekend) { From = Minute(from); To = Minute(to); Weekend = weekend; if (From < 0 || To < 0) throw new DmException("Write the time like 18:00."); }
        // Minutes after midnight, -1 when it is not a time
        public static int Minute(string s)
        {
            s = (s ?? "").Trim().Replace('.', ':'); int i = s.IndexOf(':'), h, m = 0; if (i < 0 && s.Length > 2) { i = s.Length - 2; s = s.Insert(i, ":"); } string a = i < 0 ? s : s.Substring(0, i), b = i < 0 ? "00" : s.Substring(i + 1);
            if (a.Length < 1 || a.Length > 2 || b.Length != 2 || !int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out h) || !int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out m) || m > 59 || h > 24 || h == 24 && m > 0) return -1; return h % 24 * 60 + m;
        }
        public static string Clock(int minute) { return (minute / 60).ToString("00") + ":" + (minute % 60).ToString("00"); }
        public bool Always { get { return From == To; } }
        public string Text { get { return Always ? "all day" : Clock(From) + "-" + Clock(To) + (Weekend ? " and all weekend" : ""); } }
        DateTime Local(DateTime utc) { return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Z); }
        bool Wall(DateTime t) { if (Always || Weekend && (t.DayOfWeek == DayOfWeek.Saturday || t.DayOfWeek == DayOfWeek.Sunday)) return true; double m = t.TimeOfDay.TotalMinutes; return From < To ? m >= From && m < To : m >= From || m < To; }
        public bool Open(DateTime utc) { return Wall(Local(utc)); }
        // When it opens or closes the next time. DateTime.MaxValue = never
        public DateTime Next(DateTime utc)
        {
            if (Always) return DateTime.MaxValue; utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc); TimeZoneInfo z = Z; bool now = Open(utc); DateTime day = Local(utc).Date, best = DateTime.MaxValue; int found = 99;
            for (int d = -1; d <= 9 && d <= found + 1; d++)
            {
                DateTime a = day.AddDays(d); foreach (int m in new int[] { 0, From, To })
                {
                    DateTime w = DateTime.SpecifyKind(a.AddMinutes(m), DateTimeKind.Unspecified); if (z.IsInvalidTime(w)) continue;
                    if (z.IsAmbiguousTime(w)) foreach (TimeSpan o in z.GetAmbiguousTimeOffsets(w)) Try(w - o, utc, now, ref best); else Try(w - z.GetUtcOffset(w), utc, now, ref best);
                }
                // The minute when the clocks change can also open or close
                DateTime u = DateTime.SpecifyKind(a, DateTimeKind.Utc); TimeSpan o1 = z.GetUtcOffset(u); if (o1 != z.GetUtcOffset(u.AddDays(1))) { int lo = 0, hi = 1440; while (hi - lo > 1) { int k = (lo + hi) / 2; if (z.GetUtcOffset(u.AddMinutes(k)) == o1) lo = k; else hi = k; } Try(u.AddMinutes(hi), utc, now, ref best); }
                if (best < DateTime.MaxValue && found == 99) found = d;
            }
            return best;
        }
        void Try(DateTime u, DateTime utc, bool now, ref DateTime best) { u = DateTime.SpecifyKind(u, DateTimeKind.Utc); if (u > utc && u < best && Open(u) != now) best = u; }
        // When work of that many seconds is done if only the open hours are used. until: sending goes on until then whatever the hours say. DateTime.MaxValue = more than about two years
        public DateTime Finish(DateTime utc, double seconds, DateTime until)
        {
            utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc); if (seconds > 7e7) return DateTime.MaxValue; if (until > utc && until < DateTime.MaxValue) { double s = (until - utc).TotalSeconds; if (seconds <= s) return utc.AddSeconds(seconds); seconds -= s; utc = until; }
            for (int i = 0; i < 1600; i++) { DateTime n = Next(utc); if (Open(utc)) { double s = n == DateTime.MaxValue ? double.MaxValue : (n - utc).TotalSeconds; if (seconds <= s) return utc.AddSeconds(seconds); seconds -= s; } else if (n == DateTime.MaxValue) return n; utc = n; } return DateTime.MaxValue;
        }
        public DateTime Finish(DateTime utc, double seconds) { return Finish(utc, seconds, DateTime.MinValue); }
        // A time as people say it: 22:00, 06:00 tomorrow, Monday 06:00
        public static string Say(DateTime utc, DateTime now, TimeZoneInfo zone)
        {
            if (utc == DateTime.MaxValue) return "never"; TimeZoneInfo z = zone ?? TimeZoneInfo.Local; CultureInfo c = CultureInfo.InvariantCulture; DateTime t = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), z), n = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(now, DateTimeKind.Utc), z); int d = (t.Date - n.Date).Days;
            return d == 0 ? t.ToString("HH:mm", c) : (d == 1 ? t.ToString("HH:mm", c) + " tomorrow" : (d > 1 && d < 7 ? t.ToString("dddd HH:mm", c) : t.ToString("yyyy-MM-dd HH:mm", c)));
        }
        public string Say(DateTime utc, DateTime now) { return Say(utc, now, Zone); }
    }

    // Pauses a job outside the send hours and lets it continue by itself. Images that are on their way are finished first. A pause that the user made is never ended.
    // Make it before the job is started, then nothing is sent too early
    public sealed class SendClock
    {
        readonly Job j; Hours h; readonly Func<DateTime> utc; readonly object gate = new object(); bool shut, mine, forced; DateTime since, until; public static int Every = 250;   // milliseconds
        public SendClock(Job j, Hours h) : this(j, h, null) { }
        public SendClock(Job j, Hours h, Func<DateTime> clock)
        {
            this.j = j; this.h = h; utc = clock ?? delegate() { return DateTime.UtcNow; }; Look();
            Thread t = new Thread(delegate() { int n = 0; while (!j.Running && j.Began == default(DateTime) && n < 60000) { Thread.Sleep(20); n += 20; } n = 0; while (j.Running) { Thread.Sleep(Every); if (++n % 2400 == 0) TimeZoneInfo.ClearCachedData(); try { Look(); } catch (Exception e) { j.Log.Enqueue("error|" + e); } } }, 256 * 1024); t.IsBackground = true; t.Start();
        }
        // It is outside the send hours and nobody has said that sending should go on anyway
        public bool Shut { get { lock (gate) return shut; } } public bool Forced { get { lock (gate) return forced; } }
        // The user paused the job, so it does not continue by itself
        public bool Held { get { lock (gate) return shut ? !mine : j.Paused; } }
        // "" or what the window says while it waits
        public string Text { get { lock (gate) { if (h == null || !shut || j.Stop) return ""; if (!mine) return "Paused"; DateTime n = utc(); return "Outside the send hours. Continues " + h.Say(h.Next(n), n); } } }
        public Hours Hours { get { lock (gate) return h; } }
        // New hours while the job runs. null = any time
        public void Change(Hours to) { lock (gate) { h = to; forced = false; } Look(); }
        // Goes on until the hours open and close again
        public void SendNow() { lock (gate) { if (!shut) return; Force(utc()); shut = mine = false; j.Paused = false; } }
        void Force(DateTime now) { forced = true; since = now; until = h.Next(now); j.Log.Enqueue("info|Sending goes on outside the send hours"); }
        public void Look()
        {
            lock (gate)
            {
                DateTime now = utc(); bool open = h == null || h.Open(now); if (open || forced && now >= until) forced = false; else if (forced && now < since) { since = now; until = h.Next(now); }   // the clock was set back
                bool no = !open && !forced; if (no && !shut) { shut = true; mine = !j.Paused; j.Paused = true; if (mine) j.Log.Enqueue("info|Outside the send hours. Sending continues " + h.Say(h.Next(now), now)); }
                else if (!no && shut) { shut = false; if (mine) { j.Paused = false; j.Log.Enqueue("info|" + (h == null ? "Sending continues" : "The send hours have begun. Sending continues")); } mine = false; }
                // Continue was pressed: a pause by the user is over, or the user wants to send now anyway
                else if (shut && !j.Paused && !j.Stop) { if (mine) { Force(now); shut = mine = false; } else { mine = true; j.Paused = true; } }
            }
        }
        // When the job is done if it needs that many seconds of sending
        public DateTime Finish(double seconds) { lock (gate) { DateTime n = utc(); return h == null ? n.AddSeconds(Math.Min(seconds, 1e9)) : h.Finish(n, seconds, forced ? until : DateTime.MinValue); } }
    }

    // What one computer has done so far in this run. Sent: images that the PACS has confirmed. Retries: -1 = not known
    public sealed class PcNow { public string Name = "", State = ""; public long Sent, Failed, Kept, Bytes, Retries = -1; public int Connections, Clinics; public bool Rests; }
    public sealed class PcRow : Row
    {
        string state = "", now = "", mb = "", avg = "", conn = "", sent = "", share = "", again = ""; public string Name { get; set; }
        public string State { get { return state; } set { if (state != value) { state = value; P("State"); } } } public string Now { get { return now; } set { if (now != value) { now = value; P("Now"); } } } public string Mb { get { return mb; } set { if (mb != value) { mb = value; P("Mb"); } } } public string Average { get { return avg; } set { if (avg != value) { avg = value; P("Average"); } } }
        public string Connections { get { return conn; } set { if (conn != value) { conn = value; P("Connections"); } } } public string Sent { get { return sent; } set { if (sent != value) { sent = value; P("Sent"); } } } public string Share { get { return share; } set { if (share != value) { share = value; P("Share"); } } } public string Retries { get { return again; } set { if (again != value) { again = value; P("Retries"); } } }
    }

    // The figures of one run. The window asks for them once a second and calls Add first; the sender itself does nothing for this. Everything is called by the window.
    public sealed class Stats
    {
        // The speed of the last ten seconds
        sealed class Pace { readonly Queue<double[]> q = new Queue<double[]>(); double was; public double Files, Mb; public void Add(double t, bool rests, double n, double b) { if (rests || t - was > 30) q.Clear(); was = t; Files = Mb = 0; if (rests) return; q.Enqueue(new double[] { t, n, b }); while (q.Count > 2 && t - q.Peek()[0] > 10.5) q.Dequeue(); double[] a = q.Peek(); double s = t - a[0]; if (s > 0.5) { Files = (n - a[1]) / s; Mb = (b - a[2]) / s / 1e6; } } }
        sealed class Pc { public PcRow Row; public Pace M = new Pace(); public long S0, F0, B0, R0, K0, S, F, B, K, R = -1; public double Active; public bool Here; public int Conn, Clinics; public double Files, Mb; }
        // The curve always has the whole run. When it is full two points become one, so a run of many weeks needs no more memory than one of an hour
        public const int Points = 480; readonly double[] im = new double[Points], by = new double[Points], act = new double[Points]; double step = 2, first = -1, last; int n;
        readonly Meter m = new Meter(); readonly Dictionary<string, Pc> pcs = new Dictionary<string, Pc>(StringComparer.OrdinalIgnoreCase); readonly PcRow all = new PcRow(); readonly System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); long sent, failed, kept, bytes; bool rests; double active, seen;
        public RowList<PcRow> Rows { get; private set; } public DateTime Began { get; private set; }
        // Kept: the PACS had an older version of the image and kept that. Not in Sent and not in Failed
        public long Sent { get { return sent; } } public long Failed { get { return failed; } } public long Kept { get { return kept; } } public long Bytes { get { return bytes; } } public long Total { get; private set; } public double TotalBytes { get; private set; }
        public double Rate { get { return rests ? 0 : m.Files; } } public double Mb { get { return rests ? 0 : m.Mb; } } public double Seconds { get { return active; } } public double Average { get { return active > 0 ? sent / active : 0; } } public double AverageMb { get { return active > 0 ? bytes / active / 1e6 : 0; } }
        public int Computers { get; private set; } public int Connections { get; private set; } public int Clinics { get; private set; } public int Names { get { return pcs.Count; } }
        public Stats(DateTime utc) { Began = utc; Rows = new RowList<PcRow>(); all.Name = "All computers"; }

        static string F(double v) { return v.ToString(v > 0 && v < 10 ? "0.0" : "N0", CultureInfo.InvariantCulture); }
        // A computer that was restarted begins from 0 again. What it did before is kept
        static long Up(long now, ref long old, ref long before) { if (now < old) before += old; old = now; return before + now; }
        public void Add(bool rests, long total, double totalBytes, IList<PcNow> now) { Add(sw.Elapsed.TotalSeconds, rests, total, totalBytes, now); }
        // t: seconds from any clock that cannot be set. total: images in the run. totalBytes: 0 = not known
        public void Add(double t, bool rests, long total, double totalBytes, IList<PcNow> now)
        {
            this.rests = rests; Total = total; TotalBytes = totalBytes; if (first < 0) first = last = seen = t; double d = Math.Max(0, t - seen); seen = t; long s = 0, f = 0, b = 0, o = 0; int c = 0, k = 0, on = 0; foreach (Pc p in pcs.Values) p.Here = false; bool more = false;
            foreach (PcNow x in now)
            {
                Pc p; if (!pcs.TryGetValue(x.Name, out p)) { pcs[x.Name] = p = new Pc(); p.Row = new PcRow(); p.Row.Name = x.Name; more = true; } long was = p.S0 + p.S; p.Here = true; long si = Up(x.Sent, ref p.S, ref p.S0), bi = Up(x.Bytes, ref p.B, ref p.B0); Up(x.Failed, ref p.F, ref p.F0); Up(x.Kept, ref p.K, ref p.K0); if (x.Retries >= 0) { if (p.R < 0) p.R = 0; Up(x.Retries, ref p.R, ref p.R0); }
                bool r = rests || x.Rests; p.M.Add(t, r, si, bi); p.Files = p.M.Files; p.Mb = p.M.Mb; if (!r) p.Active += Lasted(d, si - was, p.M.Files); p.Conn = x.Connections; p.Clinics = x.Clinics; p.Row.State = x.State;
            }
            foreach (Pc p in pcs.Values) { s += p.S0 + p.S; f += p.F0 + p.F; o += p.K0 + p.K; b += p.B0 + p.B; if (p.Here) { c += p.Conn; k += p.Clinics; if (p.Conn > 0) on++; } else { p.Conn = 0; p.Files = p.Mb = 0; p.Row.State = "No contact"; } }
            m.Add(t, rests, s, b); double a = Lasted(d, s - sent, m.Files); if (!rests || s > sent) { active += a; Mark(t, s - sent, b - bytes, a); } else Mark(t, 0, 0, 0); sent = s; failed = f; kept = o; bytes = b; Connections = c; Clinics = k; Computers = on;
            foreach (Pc p in pcs.Values) Show(p.Row, p.Files, p.Mb, p.S0 + p.S, p.Active, p.Conn, p.R < 0 ? -1 : p.R0 + p.R); long ra = 0; foreach (Pc p in pcs.Values) if (p.R < 0) ra = -1; else if (ra >= 0) ra += p.R0 + p.R; Show(all, Rate, Mb, sent, active, c, ra); all.State = on + " sending";
            if (more) { List<PcRow> l = pcs.Values.Select(delegate(Pc p) { return p.Row; }).OrderBy(delegate(PcRow r) { return r.Name; }, StringComparer.OrdinalIgnoreCase).ToList(); if (l.Count > 1) l.Add(all); Rows.Fill(l); }
        }
        // After a long time without a question the computer was asleep, or the window was busy while images were sent
        static double Lasted(double d, long moved, double rate) { return d <= 30 ? d : (moved <= 0 ? 0 : (rate > 0 ? Math.Min(d, Math.Max(1, moved / rate)) : 1)); }
        void Show(PcRow r, double files, double mb, long s, double sec, int c, long again) { r.Now = F(files); r.Mb = F(mb); r.Average = F(sec > 0 ? s / sec : 0); r.Connections = c.ToString(); r.Sent = s.ToString("N0", CultureInfo.InvariantCulture); r.Share = sent > 0 ? Math.Round(100.0 * s / sent) + " %" : ""; r.Retries = again < 0 ? "" : again.ToString("N0", CultureInfo.InvariantCulture); }
        // This computer alone. retries: -1 = not known
        public void Add(Sender j, double totalBytes, long retries, int clinics)
        {
            PcNow p = new PcNow(); p.Name = Environment.MachineName; foreach (Node x in j.Target.Nodes) { p.Sent += Interlocked.Read(ref x.Sent); p.Connections += x.Open; } p.Failed = Interlocked.Read(ref j.Failed); p.Kept = Interlocked.Read(ref j.Kept); p.Bytes = Interlocked.Read(ref j.Bytes); p.Retries = retries; p.Clinics = clinics; p.Rests = j.Paused || j.Wait.Length > 0; p.State = j.Paused ? "Paused" : (j.Wait.Length > 0 ? "Waits" : "Sending"); Add(p.Rests, j.Total, totalBytes, new PcNow[] { p });
        }
        // Seconds of sending that are left, from the last ten minutes. -1 = not known yet
        public double Left { get { return m.Left(Total - sent - failed - kept, TotalBytes > 0 ? Math.Max(0, TotalBytes - bytes) : -1); } }
        // When it is done. Only the send hours count, and the limits per day. DateTime.MinValue = not known yet. clock and t may be null
        // The time when everything is sent. Clock and Target are set once, Clock may be null
        public SendClock Clock { get; set; } public Target Target { get; set; } public DateTime Ends { get { return End(DateTime.UtcNow, Clock, Target); } }
        public DateTime End(DateTime utc, SendClock clock, Target t)
        {
            double s = Left; if (s < 0) return DateTime.MinValue; DateTime e = clock != null ? clock.Finish(s) : utc.AddSeconds(Math.Min(s, 1e9)); double cap = 0; if (t != null) foreach (Node x in t.Nodes) { if (x.MaxGbDay <= 0) { cap = 0; break; } cap += x.MaxGbDay * 1e9; }
            if (cap > 0 && TotalBytes > bytes) { DateTime d = utc.AddSeconds(Math.Min(1e9, 86400 * (TotalBytes - bytes) / cap)); if (d > e) e = d; } return e;
        }

        // ---- the curve
        void Mark(double t, double images, double b, double a)
        {
            last = Math.Max(last, t); while ((last - first) / step >= Points) { for (int i = 0; i < Points; i++) { int k = i / 2; if (i % 2 == 0) { im[k] = im[i]; by[k] = by[i]; act[k] = act[i]; } else { im[k] += im[i]; by[k] += by[i]; act[k] += act[i]; } } for (int i = Points / 2; i < Points; i++) im[i] = by[i] = act[i] = 0; step *= 2; }
            int at = (int)((last - first) / step); n = at + 1; im[at] += images; by[at] += b; act[at] += a;
        }
        public double Span { get { return Math.Max(step, last - first); } } public double Step { get { return step; } }
        bool Has(int i) { return i >= 0 && i < n && act[i] > 0 && (act[i] >= Math.Min(1.5, step / 2) || n < 3 || im[i] > 0 && i < n - 1); } double V(int i) { return im[i] / act[i]; }
        // The highest value on the scale: 1, 2 or 5 and zeros
        public double Top { get { double v = Average; for (int i = 0; i < n; i++) if (Has(i)) v = Math.Max(v, V(i)); double p = 1; while (p * 10 <= v) p *= 10; return v <= p ? p : (v <= 2 * p ? 2 * p : (v <= 5 * p ? 5 * p : 10 * p)); } }
        double X(int i, double w) { return Math.Min(w, (i + 0.5) * step / Span * w); }
        static string D(double v) { return v.ToString("0.#", CultureInfo.InvariantCulture); }
        // The curve as the path text of WPF. Pauses are gaps
        public string Line(double w, double h) { StringBuilder s = new StringBuilder(); double top = Top; bool pen = false; for (int i = 0; i < n; i++) { if (!Has(i)) { pen = false; continue; } string x = D(X(i, w)), y = D(h - h * V(i) / top); s.Append(pen ? " L" : " M").Append(x).Append(',').Append(y); if (!pen && !Has(i + 1)) s.Append(" L").Append(D(X(i, w) + 1)).Append(',').Append(y); pen = true; } return s.Length == 0 ? "M0,0" : s.ToString().Substring(1); }
        public double AverageY(double h) { return h - h * Average / Top; }
        string When(double sec) { return Began.AddSeconds(sec).ToLocalTime().ToString(Span > 86400 ? "ddd d MMM HH:mm" : (Span < 600 ? "HH:mm:ss" : "HH:mm"), CultureInfo.InvariantCulture); }
        public string FromText { get { return When(0); } } public string ToText { get { return When(Span); } }
        // x: 0 to 1 along the curve. Returns the nearest point: x, y (0 to 1 from the top, -1 in a pause) and the text for it
        public CurvePoint At(double x)
        {
            CurvePoint p = new CurvePoint(); p.Text = ""; p.Y = -1; if (n == 0) return p; int i = Math.Max(0, Math.Min(n - 1, (int)(x * Span / step))); if (i == n - 1 && !Has(i) && Has(i - 1)) i--; p.X = X(i, 1); string at = When(Math.Min(Span, (i + 0.5) * step)); if (!Has(i)) { p.Text = at + "  Not sending"; return p; }
            p.Y = 1 - V(i) / Top; p.Text = at + "  " + F(V(i)) + " images/s, " + F(by[i] / act[i] / 1e6) + " MB/s"; return p;
        }
    }
    public sealed class CurvePoint { public double X { get; set; } public double Y { get; set; } public string Text { get; set; } }

    // One time that images were sent
    public sealed class Run : Row
    {
        internal DateTime At; internal double Sec, B; internal long N, Bad; internal int Pcs; string result = ""; public DateTime Start { get { return At; } } public long Count { get { return N; } } public long Failed { get { return Bad; } } public double Bytes { get { return B; } } public double Seconds { get { return Sec; } }
        internal bool Sum; public string StartText { get { return Sum ? "All runs" : At.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); } } public string Time { get { return Sec < 1 ? "" : Meter.Text(Sec); } } public string Images { get { return N.ToString("N0", CultureInfo.InvariantCulture); } }
        public string Average { get { if (Sec < 1) return ""; double a = N / Sec, m = B / Sec / 1e6; return a.ToString(a < 10 ? "0.0" : "N0", CultureInfo.InvariantCulture) + " images/s, " + m.ToString(m < 10 ? "0.0" : "N0", CultureInfo.InvariantCulture) + " MB/s"; } }
        public string Computers { get { return Pcs > 0 ? Pcs.ToString() : ""; } } public string Pacs { get; internal set; } public string Result { get { return result; } internal set { result = value; } }
        internal void Tell() { P("Time"); P("Images"); P("Average"); P("Computers"); P("Result"); } internal void Add(Run r) { N += r.N; Bad += r.Bad; B += r.B; Sec += r.Sec; }
    }
    // The earlier runs, in a small file that is written again a few times an hour. A run that never got an end was interrupted
    public sealed class RunBook
    {
        public const int Most = 500; const string Head = "DM-RUNS 1", Now = "Sending"; readonly string file; readonly Saver saver; readonly Run old = new Run(), sum = new Run(); readonly List<Run> runs = new List<Run>(); long oldRuns; readonly bool locked; DateTime saved; string problem = "";
        // The newest first, with the total of all runs above them
        public RowList<Run> Rows { get; private set; } public Run Total { get { return sum; } } public long Runs { get { return oldRuns + runs.Count; } }
        // Note: what the user should know after a damaged file. Problem: why the list cannot be saved now
        public string Note { get; private set; } public string Problem { get { return problem.Length > 0 ? problem : saver.Problem; } }
        public RunBook(string file)
        {
            this.file = file; Note = ""; saver = new Saver(file); Rows = new RowList<Run>(); sum.Sum = true; sum.Pacs = ""; Exception e = null; bool any = File.Exists(file), ok = !any && !File.Exists(file + ".bak");
            for (int i = 0; any && i < 5; i++) try { ok = Read(file); e = null; break; } catch (Exception x) { e = x; Thread.Sleep(100); }   // an antivirus may hold the file for a moment
            if (e != null) { locked = true; problem = "The list of earlier runs cannot be read: " + e.Message; ok = true; }   // it may be whole, so it is never written over
            if (!ok) { if (any) { Aside(); Note = "The list of earlier runs was damaged. "; } bool bak = false; try { bak = File.Exists(file + ".bak") && Read(file + ".bak"); } catch (Exception) { } if (any) Note += bak ? "The copy before the last change is used." : "A new list is started."; }
            foreach (Run r in runs) if (r.Result == Now) r.Result = "Interrupted"; Fill();
        }
        void Aside() { try { File.Delete(file + ".damaged"); File.Move(file, file + ".damaged"); } catch (Exception) { } }
        static string Esc(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }
        static string Mark(string s) { byte[] b = Encoding.UTF8.GetBytes(s); Key k = Key.New(); k.Add(b, 0, b.Length); return k.ToString(); }
        static string I(double v) { return v.ToString("R", CultureInfo.InvariantCulture); } static double Num(string s) { return double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture); }
        static string Line(string kind, Run r, long more) { return string.Join("\t", new string[] { kind, r.At.Ticks.ToString(), I(Math.Round(r.Sec, 1)), r.N.ToString(), r.Bad.ToString(), I(r.B), more.ToString(), Esc(r.Pacs), Esc(r.Result) }) + "\n"; }
        // False when it is damaged
        bool Read(string f)
        {
            string s = File.ReadAllText(f, Encoding.UTF8); runs.Clear(); int e = s.LastIndexOf("END\t", StringComparison.Ordinal); if (e < 0 || !s.StartsWith(Head + "\n", StringComparison.Ordinal) || s.Substring(e + 4).Trim() != Mark(s.Substring(0, e))) return false;
            foreach (string l in s.Substring(0, e).Split('\n')) { string[] x = l.Split('\t'); if (x.Length < 9) continue; try { Run r = x[0] == "T" ? old : new Run(); r.At = new DateTime(long.Parse(x[1]), DateTimeKind.Utc); r.Sec = Num(x[2]); r.N = long.Parse(x[3]); r.Bad = long.Parse(x[4]); r.B = Num(x[5]); r.Pacs = x[7]; r.Result = x[8]; if (x[0] == "T") oldRuns = long.Parse(x[6]); else { r.Pcs = int.Parse(x[6]); runs.Add(r); } } catch (FormatException) { runs.Clear(); return false; } } return true;
        }
        void Fill() { while (runs.Count > Most) { old.Add(runs[0]); oldRuns++; runs.RemoveAt(0); } Add(); List<Run> l = new List<Run>(); if (runs.Count > 0) { l.Add(sum); for (int i = runs.Count - 1; i >= 0; i--) l.Add(runs[i]); } Rows.Fill(l); }
        void Add() { sum.N = sum.Bad = 0; sum.B = sum.Sec = 0; sum.Add(old); foreach (Run r in runs) sum.Add(r); sum.Result = Runs + (Runs == 1 ? " run" : " runs"); sum.Tell(); }
        void Save() { saved = DateTime.UtcNow; if (locked) return; StringBuilder s = new StringBuilder(Head + "\n"); if (oldRuns > 0) s.Append(Line("T", old, oldRuns)); foreach (Run r in runs) s.Append(Line("R", r, r.Pcs)); string t = s.ToString(); saver.Put(t + "END\t" + Mark(t) + "\n"); }
        // A run has begun. It is saved at once, so it is in the list also after a power failure
        public Run Begin(DateTime utc, string pacs) { Run r = new Run(); r.At = DateTime.SpecifyKind(utc, DateTimeKind.Utc); r.Pacs = pacs; r.Result = Now; r.Pcs = 1; runs.Add(r); Fill(); Save(); return r; }
        static void Take(Run r, Stats s) { r.N = s.Sent; r.Bad = s.Failed; r.B = s.Bytes; r.Sec = s.Seconds; r.Pcs = Math.Max(1, s.Names); r.Tell(); }
        // Once a second. Written to the disk once a minute
        public void Update(Run r, Stats s) { Take(r, s); Add(); if ((DateTime.UtcNow - saved).TotalSeconds >= 60 || saved > DateTime.UtcNow) Save(); }
        // result: Done, Stopped or what went wrong
        public void End(Run r, Stats s, string result) { r.Result = result; Take(r, s); if (r.N == 0 && r.Bad == 0 && s.Kept == 0) { runs.Remove(r); Fill(); } else Add(); Save(); }
        public bool Wait(int ms) { return saver.Wait(ms); }
    }

    // A few whole studies that show if everything works before the rest is sent
    public sealed class TrialPick
    {
        public string Clinic { get; internal set; } public string Ae { get; internal set; } public bool Whole { get; internal set; } public int Studies { get; internal set; } public long Bytes { get; internal set; } public readonly List<Rec> Files = new List<Rec>(); public int Images { get { return Files.Count; } }
    }
    // Finds a clinic with enough images to mean something and few enough to be quick, without broken files and unsure names. When all are large, some studies of the smallest one are used.
    // Pick is null when something has been sent already or when there is so little to send that a trial says nothing
    public sealed class TrialFind : Job
    {
        sealed class Sum { public string Name; public HashSet<string> Names = new HashSet<string>(StringComparer.Ordinal); public long Images, Bytes; public bool Bad; public HashSet<Key> Three = new HashSet<Key>(); }
        const int Least = 30, Good = 150, Largest = 500, Worth = 500; const long MostBytes = 4L << 30; readonly Catalog c; readonly SendList l; readonly Dictionary<string, string> map; readonly HashSet<string> unsure; readonly bool one; readonly HashSet<string> sick = new HashSet<string>(StringComparer.Ordinal); public TrialPick Pick;
        public string Want; public readonly List<KeyValuePair<string, long>> Fits = new List<KeyValuePair<string, long>>();   // Want: this clinic and no other. Fits: clinics to choose from, the best ones first
        // rows: the names in the files, as in Board.Names. one: clinics are not used
        public TrialFind(Catalog c, SendList l, Dictionary<string, string> map, IEnumerable<NameRow> rows, bool one) { this.c = c; this.l = l; this.map = map; this.one = one; unsure = new HashSet<string>(StringComparer.Ordinal); foreach (NameRow r in rows) if (r.How == "Suggestion" || r.Clinic.Length == 0) unsure.Add(r.Name); Title = "Looking for a small clinic"; }
        // Needs a correction, has the same ID as another image, or could not be sent or read
        static bool Unfit(Rec r) { return r.Ok ? r.Error || r.Need : r.Kind == Kind.Clash || Broken(r.Kind); }
        static bool Broken(Kind k) { return k == Kind.CutOff || k == Kind.Damaged || k == Kind.NoAccess || k == Kind.Empty; }
        protected override void Run()
        {
            foreach (int[] x in c.Progress().Values) if (x[1] > 0) return; Dictionary<string, Sum> by = new Dictionary<string, Sum>(StringComparer.Ordinal), names = new Dictionary<string, Sum>(StringComparer.Ordinal); long all = 0;
            foreach (string n in l.Names) { string k; if (one) k = Dm.Names.Everything; else if (!map.TryGetValue(n, out k)) continue; Sum s; if (!by.TryGetValue(k, out s)) { by[k] = s = new Sum(); s.Name = k; } s.Names.Add(n); names[n] = s; if (!one && unsure.Contains(n)) s.Bad = true; }
            // A broken file seldom says which clinic it belongs to. Then the folder decides
            foreach (Rec r in c.Files) if (r.M == null && Broken(r.Kind)) sick.Add(r.Dir); Folder dir = null; bool ill = false;
            Meta last = null; Sum at = null; List<Rec> f = c.Files; for (int i = 0; i < f.Count; i++)
            {
                if ((i & 0xFFFF) == 0 && Stop) return; Rec r = f[i]; if (r.M == null) continue; if (r.M != last) { last = r.M; names.TryGetValue(last.Place, out at); if (at != null && at.Three.Count < 3) at.Three.Add(last.StudyKey); } if (at == null) continue;
                if (sick.Count > 0 && r.D != dir) { dir = r.D; ill = sick.Contains(r.Dir); } if (ill || Unfit(r)) at.Bad = true; if (r.Ok && !r.Dup && !r.Need) { at.Images++; at.Bytes += r.Size; all++; }
            }
            if (all < Worth) return; foreach (Sum s in by.Values.Where(delegate(Sum x) { return x.Images > 0; }).OrderBy(delegate(Sum x) { return x.Bad ? 2 : (x.Images > Largest || x.Bytes > MostBytes ? 1 : 0); }).ThenBy(delegate(Sum x) { return Math.Abs(Math.Log((double)x.Images / Good)); }).Take(200)) Fits.Add(new KeyValuePair<string, long>(s.Name, s.Images)); Sum best = null; double low = 0; foreach (Sum s in by.Values) if (!s.Bad && s.Images >= Least && s.Images <= Largest && s.Bytes <= MostBytes && s.Three.Count >= 3) { double d = Math.Abs(Math.Log((double)s.Images / Good)); if (best == null || d < low) { best = s; low = d; } }
            bool whole = best != null; if (Want != null) { if (!by.TryGetValue(Want, out best) || best.Images == 0) return; whole = best.Images <= Largest && best.Bytes <= MostBytes; } else if (!whole) best = by.Values.Where(delegate(Sum s) { return s.Images >= Least; }).OrderBy(delegate(Sum s) { return (s.Bad ? 2 : 0) + (s.Three.Count < 3 ? 1 : 0); }).ThenBy(delegate(Sum s) { return s.Images; }).FirstOrDefault(); if (best == null) return;
            HashSet<Key> use = whole ? null : Some(best); if (use != null && use.Count == 0) return; TrialPick p = new TrialPick(); p.Clinic = best.Name; p.Whole = whole; string ae = ""; foreach (string n in best.Names) if (l.Ae.TryGetValue(n, out ae) && ae.Length > 0) break; p.Ae = ae ?? "";
            HashSet<Key> st = new HashSet<Key>(); last = null; bool yes = false; foreach (Rec r in c.For(best.Names)) { if (Stop) return; if (r.M != last) { last = r.M; Key k = last.StudyKey; yes = use == null || use.Contains(k); if (yes) st.Add(k); } if (yes && !r.Need && r.Kind != Kind.Clash) { p.Files.Add(r); p.Bytes += r.Size; } } p.Studies = st.Count; if (p.Images == best.Images) p.Whole = true; if (p.Images > 0) Pick = p;
        }
        sealed class Study { public int N; public long B; public bool Bad, Ill; }
        // Whole studies from the beginning of the list, until it is enough
        HashSet<Key> Some(Sum s)
        {
            Dictionary<Key, Study> d = new Dictionary<Key, Study>(); List<Key> order = new List<Key>(); Meta last = null; Study at = null; int seen = 0;
            // Only the first 100 studies are looked at, but all of the list, because the files of a study may be in several places
            for (int i = 0; i < c.Files.Count; i++) { if ((i & 0xFFFF) == 0 && Stop) break; Rec r = c.Files[i]; if (r.M == null) continue; if (r.M != last) { last = r.M; at = null; if (s.Names.Contains(last.Place)) { Key k = last.StudyKey; if (!d.TryGetValue(k, out at) && seen < 100) { seen++; d[k] = at = new Study(); order.Add(k); } } } if (at == null) continue; if (Unfit(r)) at.Bad = true; if (sick.Count > 0 && !at.Ill && sick.Contains(r.Dir)) at.Ill = true; if (r.Ok && !r.Dup) { at.N++; at.B += r.Size; } }
            HashSet<Key> o = new HashSet<Key>(); int n = 0; long b = 0; foreach (Key k in order.OrderBy(delegate(Key y) { return d[y].Ill ? 1 : 0; })) { Study x = d[k]; if (n >= Good) break; if (x.Bad || x.N == 0 || n + x.N > 2 * Good || b + x.B > MostBytes / 2) continue; o.Add(k); n += x.N; b += x.B; }
            if (o.Count == 0) { Key? small = null; foreach (Key k in order) if (!d[k].Bad && d[k].N > 0 && (small == null || d[k].N < d[small.Value].N)) small = k; if (small != null) o.Add(small.Value); } return o;
        }
    }

    // Sends the images of a TrialPick and asks the PACS at once if it has them
    public sealed class Trial : Job, ISending
    {
        readonly Target t; readonly TrialPick p; readonly Dictionary<string, string> ae, clinic; readonly string def, root; readonly State st; volatile Sender s; public static int[] Waits = { 0, 2, 4, 8, 15 };   // seconds. A PACS may need a moment before it can be asked about new images
        public static int Patience = 60;   // seconds without a saved image. The sender itself never gives up a PACS that has trouble, but a trial has to end
        // The sender while it works, for the statistics
        public Sender Sending { get { return s; } } public string What { get { return "Trial round"; } } public IEnumerable<StudyRow> Answers { get { return Rows.Count > 0 ? Rows : null; } } public TrialPick Pick { get { return p; } }
        // Level: ok, warn or bad. Text: one sentence. Detail: what to do
        public Check Result { get; private set; } public long Sent { get; private set; } public long Found { get; private set; } public long Kept { get; private set; } public readonly List<StudyRow> Rows = new List<StudyRow>();
        // t is only used by this job. ae, def and clinic: as for Sender and VerifyJob
        public Trial(Target t, TrialPick p, Dictionary<string, string> ae, string def, string root, State st, Dictionary<string, string> clinic) { this.t = t; this.p = p; this.ae = ae; this.def = def ?? ""; this.root = root; this.st = st; this.clinic = clinic; t.EndMinutes = Math.Min(1, t.EndMinutes); t.RetrySeconds = Math.Min(10, t.RetrySeconds); Title = "Trial round"; Total = p.Images; }
        static string C(long n, string one) { return n.ToString("N0", CultureInfo.InvariantCulture) + " " + one + (n == 1 ? "" : "s"); }
        void Say(string level, string text, string detail) { Result = new Check(text, detail, level); Log.Enqueue((level == "ok" ? "info" : (level == "warn" ? "warn" : "error")) + "|Trial round: " + text + " " + detail); }
        void Copy(Job j) { string x; while (j.Log.TryDequeue(out x)) Log.Enqueue(x); }
        // Runs a job inside this one
        void Inside(Job j, Action each) { j.Paused = Paused; j.Start(); while (j.Running) { Thread.Sleep(50); j.Paused = Paused && !Stop; if (Stop) j.Stop = true; Wait = j.Wait; Copy(j); each(); } Copy(j); each(); Wait = ""; }
        protected override void Run()
        {
            Now = "Testing the connection"; List<string> pairs = p.Files.Select(delegate(Rec r) { return r.M; }).Distinct().Select(delegate(Meta m) { return m.Sop + "|" + m.Ts; }).Distinct().ToList(); Check bad = null; int works = 0;
            foreach (Node n in t.Nodes) { if (Stop) break; Check b = Pacs.Test(n.Host, n.Port, t.Tls, t.Thumb, t.Calling, p.Ae.Length > 0 ? p.Ae : def, pairs, Math.Min(15, t.Timeout)).Find(delegate(Check x) { return x.Level == "bad"; }); if (b == null) works++; else bad = b; }
            if (Stop) { Say("warn", "The trial round was stopped.", "Nothing was sent."); return; } if (works == 0) { Say("bad", "Nothing was sent.", (bad == null ? "There is no server to send to" : bad.Detail).TrimEnd('.') + "."); return; }
            Now = ""; Sender j = s = new Sender(t, p.Files, ae, def, root, st); bool gave = false; long had = 0; System.Diagnostics.Stopwatch idle = System.Diagnostics.Stopwatch.StartNew(); string said = "";
            Inside(j, delegate() { if (j.Prepared) Total = j.Total; Done = j.Done; Bytes = j.Bytes; Failed = j.Failed; if (j.Done - j.Failed != had || Paused) { had = j.Done - j.Failed; idle.Restart(); } foreach (Node n in t.Nodes) if (n.Message.Length > 0) said = n.Message; if (idle.Elapsed.TotalSeconds > Patience) { gave = true; j.Stop = true; } }); long same = 0; foreach (Rec r in p.Files) if (r.Kept) { Kept++; if (r.Sent) same++; } else if (r.Sent) Sent++;
            if (Stop) { Say("warn", "The trial round was stopped.", C(Sent, "image") + (Sent == 1 ? " was" : " were") + " sent and not compared with the PACS."); return; }
            string why = ""; foreach (Rec r in p.Files) if (r.Error) { why = st.WhyBad(r); break; } else if (r.Need && why.Length == 0) why = "Needs a correction: " + st.WhyNeed(r); if (gave || why.Length == 0) { List<Reason> l = j.Reasons; why = said.Length > 0 ? said : (j.Error.Length > 0 || l.Count == 0 ? j.Error : l[0].Text); } long not = p.Images - Sent - Kept; string old = Kept > 0 ? "The PACS already had " + C(Kept, "image") + " with the same ID and kept its old version. Remove " + (Kept == 1 ? "it" : "them") + " in the PACS and send again. " : "";
            if (Sent == 0 && Kept > 0) { Say("bad", "The PACS did not take any new image.", old.TrimEnd()); return; } if (Sent == 0) { Say("bad", "No image was sent.", (why.Length > 0 ? why : "The PACS did not take any").TrimEnd('.') + "."); return; }
            IEnumerable<Rec> left = p.Files.Where(delegate(Rec r) { return r.Sent; }).ToList(); string no = ""; int unsure = 0; List<StudyRow> open = null; for (int i = 0; i < Waits.Length && !Stop; i++)
            {
                Now = "Asking the PACS if it has the images"; for (int k = 0; k < Waits[i] * 20 && !Stop; k++) Thread.Sleep(50); if (Stop) break; VerifyJob v = new VerifyJob(t, left, ae, def, clinic, true); Inside(v, delegate() { }); no = v.Error; if (no.Length > 0) break;
                open = new List<StudyRow>(); foreach (StudyRow r in v.Rows) if (r.Status == "Complete") Rows.Add(r); else if (r.Status == VerifyJob.NotCompared) { Rows.Add(r); unsure++; } else open.Add(r); if (open.Count == 0) break; left = open.SelectMany(delegate(StudyRow r) { return (IEnumerable<Rec>)r.Files; }).ToList(); if (v.Failed == open.Count) break;
            }
            Now = ""; if (Stop) { Say("warn", "The trial round was stopped.", C(Sent, "image") + (Sent == 1 ? " was" : " were") + " sent, but the comparison with the PACS is not done."); return; }
            int miss = 0, odd = 0; if (open != null) foreach (StudyRow r in open) { Rows.Add(r); if (r.Status.StartsWith("Error", StringComparison.Ordinal)) { odd += r.Here; no = r.Status.Substring(7); } else miss += r.Here - r.There; } foreach (StudyRow r in Rows) Found += Math.Min(r.Here, r.There); Found = Math.Max(0, Found - same); if (miss == 0 && no.Length == 0 && open != null && open.Count > 0) no = open[0].Status;
            StudyRow e = Rows.Count > 0 ? Rows[0] : null; string look = e == null ? "Open one of the studies in the PACS and look at the images." : "Open patient " + (e.PatientId.Length > 0 ? e.PatientId : e.Patient) + (e.Date.Length > 0 ? ", study " + e.Date : "") + ", in the PACS and look at the images."; string f = not > 0 ? C(not, "image") + (not == 1 ? " was" : " were") + " not sent: " + (why.Length > 0 ? why : "no reason was given").TrimEnd('.') + ". " : ""; f += old;
            if (miss > 0) Say("bad", N(Found) + " of " + C(Sent, "image") + " are in the PACS.", f + "The PACS confirmed the other " + N(miss) + ", but does not show them. Ask the person who runs the PACS before you send the rest.");
            else if (no.Length > 0) Say("warn", C(Sent, "image") + (Sent == 1 ? " was" : " were") + " sent, but " + (Found > 0 ? "not all of them" : "they") + " could not be checked.", f + no.TrimEnd('.') + ". " + look);
            else if (not > 0) Say("warn", N(Found) + " of " + C(p.Images, "image") + " are in the PACS.", f + "Find out why before you send the rest.");
            else if (Kept > 0) Say("warn", C(Kept, "image") + (Kept == 1 ? " was" : " were") + " not replaced in the PACS.", old + "The other " + N(Found) + " are there.");
            else if (unsure > 0) Say("ok", "The number of images matches: " + N(Found) + ".", "This PACS does not tell which images it has. " + look + " If they look right, send the rest."); else Say("ok", "All " + C(Found, "image") + " are in the PACS.", look + " If they look right, send the rest.");
        }
        static string N(long n) { return n.ToString("N0", CultureInfo.InvariantCulture); }
    }
}
