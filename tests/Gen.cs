// Makes invented DICOM files for tests and speed measurements
namespace Dm
{
    public static class Gen
    {
        static void E(MemoryStream m, uint t, string vr, byte[] v, bool ex, bool big, uint len)
        {
            Action<int> w2 = delegate(int x) { if (big) { m.WriteByte((byte)(x >> 8)); m.WriteByte((byte)x); } else { m.WriteByte((byte)x); m.WriteByte((byte)(x >> 8)); } }; Action<uint> w4 = delegate(uint x) { if (big) { w2((int)(x >> 16)); w2((int)(x & 0xFFFF)); } else { w2((int)(x & 0xFFFF)); w2((int)(x >> 16)); } };
            w2((int)(t >> 16)); w2((int)(t & 0xFFFF)); if (ex && t >> 16 != 0xFFFE) { m.WriteByte((byte)vr[0]); m.WriteByte((byte)vr[1]); if (vr == "OB" || vr == "OW" || vr == "SQ" || vr == "UN") { w2(0); w4(len); } else w2((int)len); } else w4(len); if (v != null) m.Write(v, 0, v.Length);
        }
        static byte[] S(string s, bool uid) { byte[] b = Encoding.GetEncoding(28591).GetBytes(s); if (b.Length % 2 == 1) { Array.Resize(ref b, b.Length + 1); b[b.Length - 1] = (byte)(uid ? 0 : 32); } return b; }
        static void T(MemoryStream m, uint t, string vr, string s, bool ex, bool big) { byte[] b = S(s, vr == "UI"); E(m, t, vr, b, ex, big, (uint)b.Length); }
        public static string Address = "", Vet = "", Station = "", Serial = "";   // written by One when they have a value
        // kind: explicit, implicit, big, jpeg, nometa
        public static byte[] One(string kind, string sop, string study, string series, string pid, string name, string inst, string date, int pixels, string charset)
        {
            bool ex = kind != "implicit", big = kind == "big"; string ts = kind == "implicit" ? "1.2.840.10008.1.2" : (big ? "1.2.840.10008.1.2.2" : (kind == "jpeg" ? "1.2.840.10008.1.2.4.70" : "1.2.840.10008.1.2.1")); MemoryStream m = new MemoryStream(); string cls = "1.2.840.10008.5.1.4.1.1.1.1";
            if (kind != "nometa") { m.Write(new byte[128], 0, 128); m.Write(Encoding.ASCII.GetBytes("DICM"), 0, 4); MemoryStream g = new MemoryStream(); E(g, 0x00020001, "OB", new byte[] { 0, 1 }, true, false, 2); T(g, 0x00020002, "UI", cls, true, false); T(g, 0x00020003, "UI", sop, true, false); T(g, 0x00020010, "UI", ts, true, false); E(m, 0x00020000, "UL", BitConverter.GetBytes((int)g.Length), true, false, 4); g.WriteTo(m); }
            if (charset.Length > 0) T(m, 0x00080005, "CS", charset, ex, big); T(m, 0x00080016, "UI", cls, ex, big); T(m, 0x00080018, "UI", sop, ex, big); T(m, 0x00080020, "DA", date, ex, big); T(m, 0x00080050, "SH", "A" + pid, ex, big); T(m, 0x00080060, "CS", "DX", ex, big); T(m, 0x00080070, "LO", "Example Imaging", ex, big); if (inst != null) T(m, 0x00080080, "LO", inst, ex, big); if (Address.Length > 0) T(m, 0x00080081, "ST", Address, ex, big); if (Vet.Length > 0) T(m, 0x00080090, "PN", Vet, ex, big); if (Station.Length > 0) T(m, 0x00081010, "SH", Station, ex, big); T(m, 0x00081030, "LO", "Thorax", ex, big);
            // a sequence with unknown length that has another one inside
            E(m, 0x00081140, "SQ", null, ex, big, 0xFFFFFFFF); E(m, 0xFFFEE000, "", null, ex, big, 0xFFFFFFFF); T(m, 0x00081150, "UI", cls, ex, big); E(m, 0x00081199, "SQ", null, ex, big, 0xFFFFFFFF); E(m, 0xFFFEE0DD, "", null, ex, big, 0); E(m, 0xFFFEE00D, "", null, ex, big, 0); E(m, 0xFFFEE0DD, "", null, ex, big, 0);
            T(m, 0x00100010, "PN", name, ex, big); T(m, 0x00100020, "LO", pid, ex, big); T(m, 0x00102201, "LO", "Canine", ex, big); E(m, 0x00111001, "UN", new byte[300], ex, big, 300); if (Serial.Length > 0) T(m, 0x00181000, "LO", Serial, ex, big); T(m, 0x0020000D, "UI", study, ex, big); T(m, 0x0020000E, "UI", series, ex, big); T(m, 0x00200013, "IS", "1", ex, big);
            byte[] us = big ? new byte[] { 0, 16 } : new byte[] { 16, 0 }; E(m, 0x00280010, "US", us, ex, big, 2); E(m, 0x00280011, "US", us, ex, big, 2); byte[] px = new byte[pixels]; new Random(pixels + sop.Length).NextBytes(px);
            if (kind == "jpeg") { E(m, 0x7FE00010, "OB", null, ex, big, 0xFFFFFFFF); E(m, 0xFFFEE000, "", null, ex, big, 0); E(m, 0xFFFEE000, "", px, ex, big, (uint)px.Length); E(m, 0xFFFEE0DD, "", null, ex, big, 0); } else E(m, 0x7FE00010, "OW", px, ex, big, (uint)px.Length); return m.ToArray();
        }
        // A catalogue without files, for measuring very large archives
        public static Catalog Big(int images, string home)
        {
            Directory.CreateDirectory(home); Catalog c = new Catalog(); c.Root = @"D:\DICOM"; c.Home = home; c.Scanned = DateTime.Now; Meta m = null; string dir = "";
            for (int i = 0; i < images; i++)
            {
                if (i % 10 == 0) { int s = i / 10; m = new Meta(); m.V = new string[Meta.T.Length]; for (int k = 0; k < m.V.Length; k++) { uint t = Meta.T[k]; m.V[k] = t == 0x00080080 ? "Example clinic " + s % 500 : (t == 0x0020000D ? "1.2.826.0.1.8." + s : (t == 0x00100010 ? "Pet " + s / 3 : (t == 0x00100020 ? (100000 + s / 3).ToString() : (t == 0x00080020 ? "20190114" : (t == 0x00080016 ? "1.2.840.10008.5.1.4.1.1.1.1" : (t == 0x00020010 ? "1.2.840.10008.1.2.1" : "")))))); } c.Metas.Add(m); dir = @"D:\DICOM\" + (s / 1000).ToString("d5") + "\\" + s.ToString("d7"); }
                Rec r = new Rec(); r.Dir = dir; r.Name = "IM" + i.ToString("d8") + ".dcm"; r.Size = 3000000; r.Time = i; r.M = m; r.Sop.A = (ulong)i * 0x9E3779B97F4A7C15UL + 1; r.Sop.B = (ulong)i * 0xC2B2AE3D27D4EB4FUL + 7; r.Kind = i % 5000 == 4999 ? Kind.CutOff : Kind.Ok; c.Files.Add(r);
            }
            c.Count(); return c;
        }
        public static void SendAll(State st, Catalog c) { foreach (Rec r in c.Files) if (r.Ok) st.Sent(r, "bench"); } public static void Reset(Catalog c) { foreach (Rec r in c.Files) r.F = 0; }
        static readonly string[] kinds = { "explicit", "implicit", "explicit", "jpeg", "big", "explicit" }; public static readonly string[] Clinics = { "Example Animal Hospital", "EXAMPLE ANIMAL HOSP.", "Example  animal hospital", "Demo Veterinary Clinic", "Demo Vet", "Test Clinic North", "" };
        public static void Many(string root, int count, int pixels, bool mixed)
        {
            int next = -1; Thread[] t = new Thread[12]; for (int i = 0; i < t.Length; i++) { t[i] = new Thread(delegate() { while (true) { int k = Interlocked.Increment(ref next); if (k >= count) return; int st = k / 8; string dir = Path.Combine(root, (st / 100).ToString("d4"), st.ToString("d6")); Directory.CreateDirectory(dir); string c = Clinics[st % Clinics.Length]; File.WriteAllBytes(Path.Combine(dir, "IM" + k.ToString("d7") + (mixed && k % 11 == 0 ? "" : ".dcm")), One(mixed ? kinds[k % kinds.Length] : "explicit", "1.2.826.0.1.9." + (k + 1), "1.2.826.0.1.8." + (st + 1), "1.2.826.0.1.7." + (st + 1), (100000 + st / 3).ToString(), "Pet " + st / 3, c, "20190" + (1 + st % 9) + "14", pixels, "ISO_IR 100")); } }); t[i].Start(); } foreach (Thread x in t) x.Join();
        }
    }
    // Kills the process at the n:th time Auto send comes to a step, like a power failure does
    public static class AutoKill { [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, uint code); static int n; public static void At(string step, int nth) { AutoHooks.Step = delegate(string s) { if (s == step && Interlocked.Increment(ref n) == nth) { TerminateProcess(new IntPtr(-1), 9); Thread.Sleep(20000); } }; } }
    // What lies in some folders, whatever the names are: the number of files and one checksum of all contents. The small text files of Auto send are left out
    public static class Census
    {
        public static string Of(params string[] dirs)
        {
            List<string> all = new List<string>(); foreach (string d in dirs) if (Directory.Exists(d)) all.AddRange(Files.Tree(d, delegate() { return false; })); all.RemoveAll(delegate(string p) { return p.EndsWith(".why.txt", StringComparison.OrdinalIgnoreCase); }); string[] o = new string[all.Count]; int next = -1;
            ThreadStart work = delegate() { byte[] b = new byte[1 << 16]; using (System.Security.Cryptography.SHA256 h = System.Security.Cryptography.SHA256.Create()) while (true) { int k = Interlocked.Increment(ref next); if (k >= o.Length) return; int e; using (SafeFileHandle f = Win.OpenRead(all[k], out e)) { if (f.IsInvalid) { o[k] = "cannot be read: " + all[k]; continue; } h.Initialize(); int n; while ((n = Win.Read(f, b, 0, b.Length)) > 0) h.TransformBlock(b, 0, n, null, 0); h.TransformFinalBlock(b, 0, 0); o[k] = BitConverter.ToString(h.Hash); } } }; Thread[] w = new Thread[8]; for (int i = 0; i < 8; i++) { w[i] = new Thread(work); w[i].Start(); } foreach (Thread x in w) x.Join();
            Array.Sort(o, StringComparer.Ordinal); Key z = Key.New(); foreach (string x in o) z.Add(x); return o.Length + " files " + z;
        }
        public static ulong Sum(SafeFileHandle h) { Hash64 s = new Hash64(); byte[] b = new byte[1 << 20]; int n; Win.Seek(h, 0); while ((n = Win.Read(h, b, 0, b.Length)) > 0) s.Add(b, 0, n); return s.Value; } public static string Id(Rec r) { Head h = new Head(); return h.Load(r.Path) == Kind.Ok ? h.Str(0x00080018) : ""; }
        public static int Count(string dir, string end) { if (!Win.Exists(dir)) return 0; int n = 0; foreach (string p in Files.Tree(dir, delegate() { return false; })) if (p.EndsWith(".why.txt", StringComparison.OrdinalIgnoreCase) == (end == "why")) n++; return n; }
    }
}
