// DICOM Migrator engine. C# 5 only: it is compiled by the compiler that is part of Windows.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Dm
{
    public sealed class DmException : Exception { public readonly int Code; public DmException(string m) : base(m) { } public DmException(string m, int code) : base(m) { Code = code; } }   // Code: the Windows error, if there is one

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct FindData
    {
        public uint Attr; public uint CtLow, CtHigh, AtLow, AtHigh, WtLow, WtHigh; public uint SizeHigh, SizeLow; public uint Reserved0, Reserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Alt;
    }

    // One name in a folder. The name is UTF-16 in b, so no string has to be made for it. id: the place in the table of the disk, 0 if not asked for. Return false to stop
    public delegate bool OnEntry(byte[] b, int at, int chars, uint attr, uint tag, long size, long time);
    // The same with id: the place in the table of the disk, 0 if not asked for
    public delegate bool OnPlace(byte[] b, int at, int chars, uint attr, uint tag, long size, long time, long id);

    // Thin layer over the Windows file functions. Handles paths longer than 260 characters.
    public static class Win
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstFileExW(string p, int level, out FindData d, int op, IntPtr f, int flags);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool FindNextFileW(IntPtr h, out FindData d);
        [DllImport("kernel32")] static extern bool FindClose(IntPtr h);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string p, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr t);
        [DllImport("kernel32", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileC([In] char[] p, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr t);
        [DllImport("kernel32", SetLastError = true)] static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int kind, [Out] byte[] b, int n);
        [DllImport("kernel32", SetLastError = true)] static extern bool FlushFileBuffers(SafeFileHandle h);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern int GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder b, int n, int flags);
        [DllImport("kernel32", SetLastError = true)] static extern bool ReadFile(SafeFileHandle h, ref byte b, int n, out int got, IntPtr o);
        [DllImport("kernel32", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, ref byte b, int n, out int got, IntPtr o);
        [DllImport("kernel32", SetLastError = true)] static extern bool GetFileSizeEx(SafeFileHandle h, out long n);
        [DllImport("kernel32", SetLastError = true)] static extern bool SetFilePointerEx(SafeFileHandle h, long to, IntPtr now, int how);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool DeleteFileW(string p);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool RemoveDirectoryW(string p);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateDirectoryW(string p, IntPtr s);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileExW(string a, string b, int f);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CopyFileExW(string a, string b, IntPtr p, IntPtr d, IntPtr c, int f);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetFileAttributesW(string p, uint a);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern uint GetFileAttributesW(string p);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetDiskFreeSpaceExW(string p, out ulong free, out ulong total, out ulong all);
        [DllImport("kernel32")] public static extern uint SetThreadExecutionState(uint f);
        [DllImport("mpr", CharSet = CharSet.Unicode)] static extern int WNetGetConnectionW(string local, StringBuilder remote, ref int len);

        public static string Lp(string p)
        {
            if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) return p;
            if (p.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + p.Substring(2);
            return @"\\?\" + p;
        }
        public static string Join(string a, string b) { return a.EndsWith("\\", StringComparison.Ordinal) ? a + b : a + "\\" + b; }
        public static string Parent(string p) { int i = p.LastIndexOf('\\'); return i <= 0 ? "" : (i == 2 && p[1] == ':' ? p.Substring(0, 3) : p.Substring(0, i)); }
        public static string Text(int err)
        {
            switch (err)
            {
                case 2: case 3: return "Not found"; case 5: return "Access denied"; case 32: case 33: return "The file is in use"; case 53: case 67: return "The server or share was not found";
                case 112: case 39: return "The disk is full"; case 23: case 1117: return "The disk cannot read the file"; case 64: case 59: case 121: return "The network was interrupted";
                default: return new System.ComponentModel.Win32Exception(err).Message;
            }
        }
        // The disk or server is away, or does not answer for the moment. It says nothing about the file itself
        public static bool Gone(int e)
        {
            switch (e)
            {
                case 6: case 21: case 31: case 51: case 52: case 53: case 54: case 55: case 56: case 58: case 59: case 64: case 65: case 67: case 68: case 70: case 71: case 88: case 121: case 170: case 233: case 240: case 433: case 995: case 1006: case 1117: case 1167: case 1203: case 1219: case 1222: case 1225: case 1231: case 1232: case 1233: case 1235: case 1236: case 1237: case 1256: case 1311: case 1326: case 1450: case 1453: case 1460: case 2404: return true;
            }
            return false;
        }
        public static string Str(byte[] b, int at, int chars) { char[] c = new char[chars]; Buffer.BlockCopy(b, at, c, 0, chars * 2); return new string(c); }
        static uint I32(byte[] b, int p) { return (uint)(b[p] | b[p + 1] << 8 | b[p + 2] << 16 | b[p + 3] << 24); }
        static long I64(byte[] b, int p) { return (long)((ulong)I32(b, p + 4) << 32 | I32(b, p)); }
        static readonly ConcurrentBag<byte[]> lists = new ConcurrentBag<byte[]>();
        // Goes through one folder with few and large requests. Returns 0 or the Windows error
        public static int Each(string dir, OnEntry on) { return Each(dir, false, delegate(byte[] b, int at, int chars, uint attr, uint tag, long size, long time, long id) { return on(b, at, chars, attr, tag, size, time); }); }
        public static int Each(string dir, bool ids, OnPlace on)
        {
            int kind = ids ? 10 : 14, name = ids ? 104 : 68;
            byte[] b; if (!lists.TryTake(out b)) b = new byte[64 * 1024];
            try
            {
                using (SafeFileHandle h = CreateFileW(Lp(Join(dir, "")), 1, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
                {
                    if (h.IsInvalid) { int e = Marshal.GetLastWin32Error(); return e == 2 ? 3 : (e == 1 || e == 50 || e == 87 ? Slow(dir, on) : e); }
                    for (bool first = true; ; first = false)
                    {
                        if (!GetFileInformationByHandleEx(h, kind, b, b.Length)) { int e = Marshal.GetLastWin32Error(); if (e == 18) return 0; return first && !Gone(e) && e != 5 ? Slow(dir, on) : (e == 0 ? 31 : e); }
                        for (int p = 0; ; )
                        {
                            int next = (int)I32(b, p), n = (int)I32(b, p + 60); if (n < 0 || p + name + n > b.Length) return 1117; uint attr = I32(b, p + 56);
                            int q = p + name; bool dot = b[q] == 46 && b[q + 1] == 0 && (n == 2 || (n == 4 && b[q + 2] == 46 && b[q + 3] == 0));
                            if (!dot && !on(b, q, n / 2, attr, (attr & 0x400) != 0 ? I32(b, p + 64) : 0, I64(b, p + 40), I64(b, p + 24), ids ? I64(b, p + 96) & 0xFFFFFFFFFFFF : 0)) return 0; if (next <= 0) break; p += next;
                        }
                    }
                }
            }
            finally { lists.Add(b); }
        }
        // The same for the few servers that do not know the fast way
        static int Slow(string dir, OnPlace on)
        {
            FindData d; IntPtr h = FindFirstFileExW(Lp(Join(dir, "*")), 1, out d, 0, IntPtr.Zero, 2);
            if (h == new IntPtr(-1)) { int e = Marshal.GetLastWin32Error(); if (e == 87) { h = FindFirstFileExW(Lp(Join(dir, "*")), 0, out d, 0, IntPtr.Zero, 0); if (h == new IntPtr(-1)) e = Marshal.GetLastWin32Error(); } if (h == new IntPtr(-1)) return e == 2 ? 0 : e; }
            try
            {
                byte[] b = new byte[1024];
                do { if (d.Name == "." || d.Name == "..") continue; int n = d.Name.Length; for (int i = 0; i < n; i++) { b[2 * i] = (byte)d.Name[i]; b[2 * i + 1] = (byte)(d.Name[i] >> 8); } if (!on(b, 0, n, d.Attr, d.Reserved0, (long)d.SizeHigh << 32 | d.SizeLow, (long)d.WtHigh << 32 | d.WtLow, 0)) return 0; } while (FindNextFileW(h, out d));
                int e2 = Marshal.GetLastWin32Error(); return e2 == 18 || e2 == 0 ? 0 : e2;
            }
            finally { FindClose(h); }
        }
        // Lists one folder. Returns 0 or the Windows error
        public static int List(string dir, Action<FindData> on)
        {
            return Each(dir, delegate(byte[] b, int at, int chars, uint attr, uint tag, long size, long time)
            {
                FindData d = new FindData(); d.Attr = attr; d.Reserved0 = tag; d.SizeHigh = (uint)(size >> 32); d.SizeLow = (uint)size; d.WtHigh = (uint)(time >> 32); d.WtLow = (uint)time; d.Name = Str(b, at, chars); d.Alt = ""; on(d); return true;
            });
        }
        [DllImport("kernel32", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, [In] byte[] a, int an, [Out] byte[] b, int bn, out int got, IntPtr o);
        // 1 = a hard disk, where it takes time to move between files. 0 = no such disk. -1 = not known, for example a server
        public static int Seeks(string path)
        {
            string p = Real(path); if (p.Length < 2 || p[1] != ':') return -1;
            using (SafeFileHandle h = CreateFileW(@"\\.\" + p.Substring(0, 2), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) { byte[] q = new byte[12], o = new byte[12]; q[0] = 7; int got; return h.IsInvalid || !DeviceIoControl(h, 0x2D1400, q, 12, o, 12, out got, IntPtr.Zero) || got < 9 ? -1 : (o[8] != 0 ? 1 : 0); }
        }
        // Only looks if the folder answers
        public static int Look(string dir) { return Each(dir, delegate(byte[] b, int at, int chars, uint attr, uint tag, long size, long time) { return false; }); }
        public static SafeFileHandle OpenRead(string p, out int err)
        {
            // Never locks the file for other programs
            SafeFileHandle h = CreateFileW(Lp(p), 0x80000000, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero); err = h.IsInvalid ? Marshal.GetLastWin32Error() : 0; return h;
        }
        // path ends with a zero. hint: 0x10000000 = only the beginning is read, 0x08000000 = all of it
        public static SafeFileHandle OpenRead(char[] path, uint hint, out int err)
        {
            SafeFileHandle h = CreateFileC(path, 0x80000000, 7, IntPtr.Zero, 3, 0x02000000 | hint, IntPtr.Zero); err = h.IsInvalid ? Marshal.GetLastWin32Error() : 0; return h;
        }
        public static SafeFileHandle OpenNew(string p, out int err)
        {
            SafeFileHandle h = CreateFileW(Lp(p), 0x40000000, 0, IntPtr.Zero, 2, 0x80, IntPtr.Zero); err = h.IsInvalid ? Marshal.GetLastWin32Error() : 0; return h;
        }
        public static long Size(SafeFileHandle h) { long n; return GetFileSizeEx(h, out n) ? n : -1; }
        public static bool Seek(SafeFileHandle h, long p) { return SetFilePointerEx(h, p, IntPtr.Zero, 0); }
        // Reads until count bytes or the end. Throws when the disk or network fails
        public static int Read(SafeFileHandle h, byte[] b, int off, int count)
        {
            if (off < 0 || count < 0 || off > b.Length - count) throw new ArgumentOutOfRangeException("count");   // Windows would write outside the array
            int all = 0; while (all < count) { int got; if (!ReadFile(h, ref b[off + all], count - all, out got, IntPtr.Zero)) { int e = Marshal.GetLastWin32Error(); throw new DmException(Text(e), e); } if (got == 0) break; all += got; }
            return all;
        }
        public static void Write(SafeFileHandle h, byte[] b, int off, int count)
        {
            if (off < 0 || count < 0 || off > b.Length - count) throw new ArgumentOutOfRangeException("count");
            while (count > 0) { int got; if (!WriteFile(h, ref b[off], count, out got, IntPtr.Zero)) { int e = Marshal.GetLastWin32Error(); throw new DmException(Text(e), e); } off += got; count -= got; }
        }
        // Waits until everything that was written is on the disk itself, so that a power failure cannot take it
        public static void Flush(SafeFileHandle h) { if (!FlushFileBuffers(h)) { int e = Marshal.GetLastWin32Error(); if (e != 1 && e != 50) throw new DmException(Text(e), e); } }
        public static int Delete(string p)
        {
            string l = Lp(p); if (DeleteFileW(l)) return 0; int e = Marshal.GetLastWin32Error(); if (e != 5) return e;
            SetFileAttributesW(l, 0x80); return DeleteFileW(l) ? 0 : Marshal.GetLastWin32Error();
        }
        public static int DeleteDir(string p)
        {
            string l = Lp(p); if (RemoveDirectoryW(l)) return 0; int e = Marshal.GetLastWin32Error(); if (e != 5) return e;
            SetFileAttributesW(l, 0x80); return RemoveDirectoryW(l) ? 0 : Marshal.GetLastWin32Error();
        }
        static readonly ConcurrentDictionary<string, byte> made = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        public static void ForgetFolders() { made.Clear(); }
        public static void MakeDir(string p)
        {
            if (p.Length < 3 || made.ContainsKey(p)) return; uint a = GetFileAttributesW(Lp(p)); if (a != 0xFFFFFFFF && (a & 16) != 0) { made[p] = 1; return; }
            string up = Parent(p); if (up.Length > 2 && up != p) MakeDir(up);
            if (!CreateDirectoryW(Lp(p), IntPtr.Zero)) { int e = Marshal.GetLastWin32Error(); if (e != 183) throw new DmException(Text(e) + ": " + p, e); }
            made[p] = 1;
        }
        public static bool Exists(string p) { return GetFileAttributesW(Lp(p)) != 0xFFFFFFFF; }
        public static void Move(string a, string b, bool replace)
        {
            // Returns first when the move is on the disk, if a file is replaced or copied to another disk
            int f = 2 | (replace ? 1 : 0) | (replace || !string.Equals(Disk(a), Disk(b), StringComparison.OrdinalIgnoreCase) ? 8 : 0); if (!MoveFileExW(Lp(a), Lp(b), f)) { int e = Marshal.GetLastWin32Error(); throw new DmException(Text(e) + ": " + b, e); }
        }
        static string Disk(string p) { if (!p.StartsWith(@"\\", StringComparison.Ordinal)) return p.Length > 0 ? p.Substring(0, 1) : ""; int i = p.IndexOf('\\', 2), k = i < 0 ? -1 : p.IndexOf('\\', i + 1); return k < 0 ? p : p.Substring(0, k); }
        // Where a path really leads, through links, short names and mapped folders. "" when it cannot be opened
        public static string Real(string path)
        {
            using (SafeFileHandle h = CreateFileW(Lp(path), 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
            {
                if (h.IsInvalid) return ""; StringBuilder b = new StringBuilder(1024); int n = GetFinalPathNameByHandleW(h, b, b.Capacity, 0); if (n > b.Capacity) { b = new StringBuilder(n + 1); n = GetFinalPathNameByHandleW(h, b, b.Capacity, 0); } if (n <= 0) return ""; string s = b.ToString();
                return s.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + s.Substring(8) : (s.StartsWith(@"\\?\", StringComparison.Ordinal) && s.Length > 5 && s[5] == ':' ? s.Substring(4) : s);
            }
        }
        // The path itself is a link (symbolic link, junction or mounted folder)
        public static bool IsLink(string path) { uint a = GetFileAttributesW(Lp(path.Length > 3 ? path.TrimEnd('\\') : path)); return a != 0xFFFFFFFF && (a & 0x400) != 0; }
        public static void Copy(string a, string b)
        {
            if (!CopyFileExW(Lp(a), Lp(b), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1)) { int e = Marshal.GetLastWin32Error(); throw new DmException(Text(e) + ": " + b, e); }
        }
        public static long Free(string p)
        {
            string x = p; ulong f, t, a; while (x.Length > 2) { if (GetDiskFreeSpaceExW(x.EndsWith("\\") ? x : x + "\\", out f, out t, out a)) return (long)Math.Min(f, (ulong)long.MaxValue); string u = Parent(x); if (u == x || u.Length == 0) break; x = u; }
            return -1;
        }
        // Network drives like Z: are not there for an administrator, the real address is
        public static string Unc(string p)
        {
            if (p.Length < 2 || p[1] != ':') return p; StringBuilder sb = new StringBuilder(1024); int n = 1024;
            return WNetGetConnectionW(p.Substring(0, 2), sb, ref n) == 0 ? sb.ToString().TrimEnd('\\') + p.Substring(2) : p;
        }
        // Tries to read, and to write if asked. Returns "" or what is wrong
        public static string Access(string dir, bool write)
        {
            int e = Look(dir); if (e != 0) return Text(e); if (!write) return "";
            string t = Join(dir, ".dm-" + Guid.NewGuid().ToString("N")); int er; using (SafeFileHandle h = OpenNew(t, out er)) { if (h.IsInvalid) return Text(er); }
            Delete(t); return "";
        }
        public static bool Inside(string child, string parent)
        {
            string c = child.TrimEnd('\\') + "\\", p = parent.TrimEnd('\\') + "\\"; return p.Length > 1 && c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        }
    }

    // Everything that takes time runs as a job on its own threads. The window only looks at the numbers.
    public abstract class Job
    {
        public string Title = ""; public long Done, Total, Bytes, Failed; public volatile bool Stop; public volatile bool Paused; public volatile bool Running; public volatile string Wait = ""; public string Error = "", Now = "";
        public DateTime Began, Ended; readonly System.Diagnostics.Stopwatch sw = new System.Diagnostics.Stopwatch();
        public readonly ConcurrentQueue<string> Log = new ConcurrentQueue<string>();
        public double Seconds { get { return sw.Elapsed.TotalSeconds; } }
        public string Name { get { return GetType().Name; } }
        public Job Start()
        {
            Running = true; Began = DateTime.Now; sw.Start();
            Thread t = new Thread(delegate()
            {
                Win.SetThreadExecutionState(0x80000001);   // the computer does not fall asleep
                try { Run(); } catch (Exception e) { Error = e is DmException ? e.Message : e.GetType().Name + ": " + e.Message; Log.Enqueue("error|" + e); }
                finally { Win.SetThreadExecutionState(0x80000000); sw.Stop(); Ended = DateTime.Now; Running = false; }
            });
            t.IsBackground = true; t.Start(); return this;
        }
        public bool Join(int ms) { System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); while (Running && w.ElapsedMilliseconds < ms) Thread.Sleep(5); return !Running; }
        protected abstract void Run();
        protected bool Hold() { while ((Paused || Wait.Length > 0) && !Stop) Thread.Sleep(40); return !Stop; }
        protected internal static void All(int n, Action<int> work)
        {
            Thread[] t = new Thread[n]; Exception bad = null;
            for (int i = 0; i < n; i++) { int k = i; t[i] = new Thread(delegate() { try { work(k); } catch (Exception e) { bad = e; } }, 512 * 1024); t[i].IsBackground = true; t[i].Start(); }
            for (int i = 0; i < n; i++) t[i].Join(); if (bad != null) throw bad;
        }
        // Pauses the job while the disk is almost full and continues by itself
        protected IDisposable GuardDisk(string dir)
        {
            return new Timer(delegate(object o) { long f = Win.Free(dir); if (f >= 0 && f < 2L << 30) { if (Wait.Length == 0) Log.Enqueue("warn|The disk is almost full. Paused: " + dir); Wait = "The disk is almost full. Continues when there is room."; } else if (Wait.Length > 0 && f > 3L << 30) Wait = ""; }, null, 0, 1000);
        }
    }

    // Finds the fastest number of simultaneous files by measuring while it runs. First it climbs quickly. Then it now and then tries
    // one step up or down and compares with the speed both before and after, so noise and other users on the disk do not fool it.
    public sealed class Tuner : IDisposable
    {
        public volatile int Target; readonly Func<double> count; readonly Timer t; double last, at; readonly System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); readonly int[] steps; int i;
        double basis, sum, probe; int phase, n, win = 1, rest = 4, wait, dir = 1, failed, stall;   // phase: 0 climb, 1 rest, 2 try, 3 check
        public Tuner(int start, int min, int max, int everyMs, Func<double> count)
        {
            min = Math.Max(1, min); max = Math.Max(min, max); start = Math.Max(min, Math.Min(start, max)); this.count = count; SortedSet<int> l = new SortedSet<int>(); for (int x = 1; x <= max; x = x < 4 ? x + 1 : (IsTwo(x) ? x * 3 / 2 : x * 4 / 3)) if (x >= min) l.Add(x); l.Add(min); l.Add(max); l.Add(start);
            steps = l.ToArray(); i = Array.IndexOf(steps, start); Target = start; if (max > min && count != null) { last = count(); t = new Timer(Tick, null, everyMs, everyMs); }
        }
        static bool IsTwo(int x) { return (x & x - 1) == 0; }
        void Tick(object o)
        {
            if (!Monitor.TryEnter(this)) return; try { double c = count(), s = sw.Elapsed.TotalSeconds, v = (c - last) / Math.Max(0.01, s - at); last = c; at = s; Feed(v); } finally { Monitor.Exit(this); }
        }
        // One measurement with the present number
        public void Feed(double v)
        {
            if (v <= 0) return;   // the disk does not answer, or the job is paused
            if (basis > 0 && v < basis * 0.25 && ++stall < 12) return; if (stall >= 12) { basis = v; phase = 1; wait = 4; rest = 4; n = 0; } stall = 0;
            switch (phase)
            {
                case 0:
                    if (basis == 0) { basis = v; if (!Go(1)) { dir = -1; Go(-1); } return; }
                    if (v > basis * 1.05) { basis = v; if (Go(dir)) return; } else { Go(-dir); if (dir > 0 && failed == 0 && i > 0 && v < basis * 0.95) { failed = 1; dir = -1; Go(-1); return; } }
                    phase = 1; wait = rest; dir = 1; failed = 0; return;
                case 1:
                    if (Math.Abs(v - basis) > basis * 0.4) wait = Math.Min(wait, 4); basis += (v - basis) * 0.25; if (--wait > 0) return; if (!Go(dir)) { dir = -dir; if (!Go(dir)) return; } phase = 2; n = 0; sum = 0; return;
                case 2:
                    if (++n == 1) return; sum += v; if (n <= win) return; probe = sum / win; Go(-dir); phase = 3; n = 0; sum = 0; return;   // the first measurement belongs to both numbers
                default:
                    if (++n == 1) return; sum += v; if (n <= win) return; double after = sum / win, b = (basis + after) / 2, noise = Math.Abs(basis - after) / b; basis = b; phase = 1;
                    if (noise > 0.08 && win < 8) win *= 2; else if (noise < 0.02 && win > 1) win /= 2;
                    if (probe > b * (dir > 0 ? 1.03 : 1.0) && noise < 0.25) { Go(dir); basis = probe; failed = 0; rest = 4; } else { dir = -dir; if (++failed >= 2) { failed = 0; rest = Math.Min(60, rest * 2); } } wait = rest; return;
            }
        }
        bool Go(int d) { int k = i + d; if (k < 0 || k >= steps.Length) return false; i = k; Target = steps[k]; return true; }
        public void Dispose() { if (t != null) t.Dispose(); }
    }

    public static class Speed
    {
        public static int Files = 0;        // 0 = automatic
        public static bool Low = false;     // leave room for others on the same disk
        public static int Max { get { int n = Files > 0 ? Files : 64; return Math.Max(1, Low ? Math.Max(1, n / 4) : n); } }
        public static int Start { get { return Files > 0 ? Max : Math.Min(Max, Math.Max(4, Environment.ProcessorCount)); } }
        public static Tuner Tune(Func<double> count) { return new Tuner(Start, Files > 0 ? Max : Math.Min(2, Max), Max, 500, count); }
    }
}
