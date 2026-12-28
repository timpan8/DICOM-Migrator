namespace Dm
{
    // Settings for the tests only. The program never changes them
    public static class TestHooks
    {
        public static bool FarDisk = false;            // act as if the target is always on another disk, so files are copied and compared instead of renamed
        public static long DiskFloor = 2L << 30;       // free bytes that are always left on a disk
        public static bool NoFileNumbers = false;      // act like a server that does not number its files
    }

    // What Windows knows about a file
    [StructLayout(LayoutKind.Sequential)]
    struct Info
    {
        public uint Attr, CtLow, CtHigh, AtLow, AtHigh, WtLow, WtHigh, Volume, SizeHigh, SizeLow, Links, IdHigh, IdLow;
        public long Size { get { return (long)SizeHigh << 32 | SizeLow; } } public long Written { get { return (long)WtHigh << 32 | WtLow; } }
        // Some servers do not number their files. Then it is not known whether two names are the same file, and whoever asks must take the careful way
        public bool Numbered { get { return (IdHigh | IdLow) != 0; } }
        // Certainly the same file, also when it is reached in two ways
        public bool Same(Info o) { return Numbered && Volume == o.Volume && IdHigh == o.IdHigh && IdLow == o.IdLow; }
        public bool Unchanged(Info o) { return Size == o.Size && Written == o.Written; }
    }

    // Windows functions that only the tools that change files need. They return 0 or the Windows error
    static class Fs
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string p, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr t);
        [DllImport("kernel32", SetLastError = true)] static extern bool SetFileInformationByHandle(SafeFileHandle h, int cls, byte[] b, int n);
        [DllImport("kernel32", SetLastError = true)] static extern bool GetFileInformationByHandle(SafeFileHandle h, out Info i);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateHardLinkW(string a, string b, IntPtr s);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateDirectoryW(string p, IntPtr s);
        [DllImport("kernel32", SetLastError = true)] static extern bool ReadFile(SafeFileHandle h, IntPtr b, int n, out int got, IntPtr o);
        [DllImport("msvcrt", CallingConvention = CallingConvention.Cdecl)] static extern int memcmp(ref byte a, ref byte b, IntPtr n);
        [DllImport("ntdll")] static extern int NtFlushBuffersFileEx(SafeFileHandle h, uint f, IntPtr p, uint n, out IoStatus io);
        [DllImport("ntdll")] public static extern uint RtlComputeCrc32(uint start, byte[] b, int n);
        [StructLayout(LayoutKind.Sequential)] public struct IoStatus { public IntPtr A, B; }

        public static SafeFileHandle Open(string p, uint access, uint share, uint disp, uint flags, out int err) { SafeFileHandle h = CreateFileW(Win.Lp(p), access, share, IntPtr.Zero, disp, flags, IntPtr.Zero); err = h.IsInvalid ? Marshal.GetLastWin32Error() : 0; return h; }
        public static bool Get(SafeFileHandle h, out Info i) { bool ok = GetFileInformationByHandle(h, out i); if (TestHooks.NoFileNumbers) i.IdHigh = i.IdLow = 0; return ok; }
        public static int Stat(string p, out Info i) { int e; i = new Info(); using (SafeFileHandle h = Open(p, 0x80, 7, 3, 0x02200000, out e)) { if (h.IsInvalid) return e; return Get(h, out i) ? 0 : Marshal.GetLastWin32Error(); } }
        public static bool Set(SafeFileHandle h, int cls, byte[] b) { return SetFileInformationByHandle(h, cls, b, b.Length); }
        public static int Link(string name, string file) { return TestHooks.FarDisk ? 17 : CreateHardLinkW(Win.Lp(name), Win.Lp(file), IntPtr.Zero) ? 0 : Marshal.GetLastWin32Error(); }
        // Makes a folder. True when it was not there before, so nothing in it has to be looked at
        public static bool MakeNew(string p)
        {
            for (int i = 0; ; i++) { if (CreateDirectoryW(Win.Lp(p), IntPtr.Zero)) return true; int e = Marshal.GetLastWin32Error(); if (e == 3 && i == 0) { Win.ForgetFolders(); Win.MakeDir(Win.Parent(p)); continue; } if (e == 183) return false; if (e == 5 && Win.Exists(p)) return false; throw new DmException(Win.Text(e) + ": " + p); }
        }
        // Gives an open file a name in one step. replace: takes the place of the file that has the name, also when it is read-only or being read
        public static int Rename(SafeFileHandle h, string to, bool replace)
        {
            byte[] n = Encoding.Unicode.GetBytes(Win.Lp(to)); int at = IntPtr.Size == 8 ? 20 : 12; byte[] b = new byte[at + n.Length + 4]; BitConverter.GetBytes(n.Length).CopyTo(b, at - 4); n.CopyTo(b, at);
            if (replace) { b[0] = 0x43; if (Set(h, 22, b)) return 0; int e = Marshal.GetLastWin32Error(); if (e != 87 && e != 1 && e != 50 && e != 124) return e; b[0] = 1; }
            return Set(h, 3, b) ? 0 : Marshal.GetLastWin32Error();
        }
        public static void FlushPath(string p) { int e; using (SafeFileHandle h = Open(p, 0x40000000, 7, 3, 0x80, out e)) { if (h.IsInvalid) throw new DmException(Win.Text(e) + ": " + p); Win.Flush(h); } }
        static bool Busy(int e) { return e == 5 || e == 32 || e == 33; }
        // A virus scanner often holds a new file for a moment
        public static int RenameWait(SafeFileHandle h, string to, bool replace) { int e = 0; for (int i = 0; i < 9; i++) { e = Rename(h, to, replace); if (!Busy(e)) return e; Thread.Sleep(10 << Math.Min(i, 4)); } return e; }
        // Only within one disk. 17 = the target is on another disk
        public static int Move(string a, string b, bool replace)
        {
            if (TestHooks.FarDisk && !string.Equals(Win.Parent(a), Win.Parent(b), StringComparison.OrdinalIgnoreCase)) return 17; int e = 0; for (int i = 0; i < 9; i++) { using (SafeFileHandle h = Open(a, 0x00110080, 7, 3, 0x02200000, out e)) { if (!h.IsInvalid) { e = Rename(h, b, replace); if (e == 0) return 0; } } if (!Busy(e)) return e; Thread.Sleep(10 << Math.Min(i, 4)); } return e;
        }
        public static bool SameFolder(string a, string b) { if (string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true; Info x, y; if (Stat(Win.Real(a), out x) != 0 || Stat(Win.Real(b), out y) != 0) return false; if (x.Numbered && y.Numbered) return x.Same(y); string n = ".dm-" + Guid.NewGuid().ToString("N") + ".dmtmp", p = Win.Join(b, n); int e; using (SafeFileHandle h = Open(p, 0x40000000, 7, 1, 0x80, out e)) if (h.IsInvalid) throw new DmException(Win.Text(e) + ": " + b); try { return Win.Exists(Win.Join(a, n)); } finally { Win.Delete(p); } }   // without numbers: a new file in one is looked for in the other
        // A temporary name next to the file. Folders are listed without these names
        public static string Tmp(string p, string end) { int i = p.LastIndexOf('\\'); return p.Length - i - 1 + end.Length <= 250 ? p + end : p.Substring(0, i + 1) + ".dm-" + Guid.NewGuid().ToString("N") + end; }
        public static string Numbered(string name, int nr) { if (nr < 2) return name; int i = name.LastIndexOf('.'); if (i <= 0 || name.Length - i > 20) i = name.Length; string a = name.Substring(0, i), b = "_" + nr + name.Substring(i); if (a.Length + b.Length > 240) a = a.Substring(0, 240 - b.Length); return a + b; }
        public static string NumberedPath(string p, int nr) { int i = p.LastIndexOf('\\'); return p.Substring(0, i + 1) + Numbered(p.Substring(i + 1), nr); }
        // Checksum of a whole open file, the same as State keeps for corrected copies
        public static ulong Hash(SafeFileHandle h, byte[] buf) { Hash64 s = new Hash64(); int n; Win.Seek(h, 0); while ((n = Win.Read(h, buf, 0, buf.Length)) > 0) { s.Add(buf, 0, n); if (n < buf.Length) break; } return s.Value; }
        // Compares some places of two long parts. A quick look that can miss small holes, so it is never the proof before something is deleted or replaced. Up to 256 KB is compared completely
        public static bool Sample(SafeFileHandle a, long from, SafeFileHandle b, long at, long n, byte[] buf)
        {
            if (n <= 256 << 10) return Equal(a, from, b, at, n, buf); for (int i = 0; i < 16; i++) { long p = (n - 4096) / 15 * i; if (i == 15) p = n - 4096; if (!Equal(a, from + p, b, at + p, 4096, buf)) return false; } return true;
        }
        // Compares a part of two open files byte by byte
        public static bool Equal(SafeFileHandle a, long from, SafeFileHandle b, long at, long n, byte[] buf)
        {
            if (n == 0) return true; int half = buf.Length / 2; Win.Seek(a, from); Win.Seek(b, at);
            while (n > 0) { int c = (int)Math.Min(half, n); if (Win.Read(a, buf, 0, c) != c || Win.Read(b, buf, half, c) != c || memcmp(ref buf[0], ref buf[half], (IntPtr)c) != 0) return false; n -= c; } return true;
        }
        public static bool Equal(SafeFileHandle a, SafeFileHandle b, byte[] buf) { long n = Win.Size(a); return n == Win.Size(b) && Equal(a, 0, b, 0, n, buf); }
        // Waits until all files are on the disk. The disk itself is asked to empty its memory once, not once for each file
        public static bool[] FlushAll(List<KeyValuePair<Rec, NewFile>> l)
        {
            bool[] ok = new bool[l.Count]; IoStatus io; bool all = true; for (int i = 0; i < l.Count; i++) { ok[i] = NtFlushBuffersFileEx(l[i].Value.H, i == l.Count - 1 ? 0u : 2u, IntPtr.Zero, 0, out io) == 0; all &= ok[i]; }
            if (!all) for (int i = 0; i < l.Count; i++) { try { Win.Flush(l[i].Value.H); ok[i] = true; } catch (DmException) { ok[i] = false; } } return ok;
        }
        static void Mix(ref ulong a, long[] x, int bytes) { int n = (bytes + 7) / 8; ulong h = a; for (int i = 0; i < n; i++) { h = (h ^ (ulong)x[i]) * 0x9E3779B97F4A7C15UL; h ^= h >> 32; } a = h ^ (ulong)bytes; }
        // Reads a file from the disk, not from the memory of Windows, and gives a checksum
        static ulong SumDisk(string p, Tray w)
        {
            int e; SafeFileHandle h = Open(p, 0x80000000, 7, 3, 0x28000000, out e); if (h.IsInvalid) { h.Dispose(); h = Win.OpenRead(p, out e); }
            using (h) { if (h.IsInvalid) throw new DmException(Win.Text(e)); ulong s = 0; IntPtr m = w.Aligned(); while (true) { int got; if (!ReadFile(h, m, Tray.Block, out got, IntPtr.Zero)) { e = Marshal.GetLastWin32Error(); if (e == 38) break; throw new DmException(Win.Text(e)); } if (got == 0) break; for (int i = got; i % 8 != 0; i++) Marshal.WriteByte(m, i, 0); Marshal.Copy(m, w.Long, 0, (got + 7) / 8); Mix(ref s, w.Long, got); if (got < Tray.Block) break; } return s; }
        }
        // Copies a file under a temporary name and then gives it its name. sure: the copy is read back from the disk and compared before.
        // kernel: Windows copies, which a server or a disk with block cloning can do without moving the data. False = the name is taken
        public static bool CopyFile(string from, string to, bool replace, bool sure, bool kernel, Tray w)
        {
            int e; using (SafeFileHandle a = Win.OpenRead(from, out e))
            {
                Info was, now; if (a.IsInvalid) throw new DmException(Win.Text(e)); if (!Get(a, out was)) throw new DmException("The file cannot be read"); string tmp = Tmp(to, ".dmtmp");
                if (kernel && !sure)
                {
                    try { Win.Delete(tmp); Win.Copy(from, tmp); Info t; if (Stat(tmp, out t) != 0 || t.Size != was.Size) throw new DmException("The copy is not complete"); e = Move(tmp, to, replace); if (e == 80 || e == 183) { Win.Delete(tmp); return false; } if (e != 0) throw new DmException(Win.Text(e) + ": " + to); return true; } catch { Win.Delete(tmp); throw; }
                }
                using (NewFile n = new NewFile(tmp, was.Size))
                {
                    ulong s = 0; int got; while ((got = Win.Read(a, w.Buf, 0, w.Buf.Length)) > 0) { if (sure) { for (int i = got; i % 8 != 0; i++) w.Buf[i] = 0; Buffer.BlockCopy(w.Buf, 0, w.Long, 0, (got + 7) / 8 * 8); Mix(ref s, w.Long, got); } n.Write(w.Buf, got); if (got < w.Buf.Length) break; }
                    if (n.Size != was.Size || Win.Size(n.H) != was.Size) throw new DmException("The copy is not complete"); n.Basic(was, true); if (sure) { Win.Flush(n.H); if (SumDisk(tmp, w) != s) throw new DmException("The copy is not the same as the original"); if (!Get(a, out now) || !now.Unchanged(was)) throw new DmException("The file was changed by another program"); }
                    return n.TryName(to, replace);
                }
            }
        }
    }

    // One new file. It is written under a temporary name and gets its real name in one step when it is complete,
    // so a stop at any moment leaves the old file or the new one
    sealed class NewFile : IDisposable
    {
        public readonly SafeFileHandle H; public long Size; public Hash64 Hash; public bool ByHand; readonly string tmp; bool named;
        public NewFile(string tmp, long expect)
        {
            this.tmp = tmp; int e; H = Fs.Open(tmp, 0xC0010000, 5, 1, 0x80, out e); if (e == 80 || e == 183) { H.Dispose(); Win.Delete(tmp); H = Fs.Open(tmp, 0xC0010000, 5, 1, 0x80, out e); }   // left over after a power failure
            if (H.IsInvalid) throw new DmException(Win.Text(e) + ": " + tmp); if (expect >= 1 << 20 && !Fs.Set(H, 5, BitConverter.GetBytes(expect)) && ((e = Marshal.GetLastWin32Error()) == 112 || e == 39)) { Dispose(); throw new DmException(Win.Text(112)); }   // room for all of it at once: no fragments, and a full disk is noticed before the work
        }
        public void Write(byte[] b, int n) { Win.Write(H, b, 0, n); Size += n; if (Hash != null) Hash.Add(b, 0, n); }
        // Date and attributes of another file. The date of change is only kept for exact copies
        public void Basic(Info i, bool exact) { byte[] b = new byte[40]; BitConverter.GetBytes(i.CtLow).CopyTo(b, 0); BitConverter.GetBytes(i.CtHigh).CopyTo(b, 4); if (exact) { BitConverter.GetBytes(i.WtLow).CopyTo(b, 16); BitConverter.GetBytes(i.WtHigh).CopyTo(b, 20); } uint a = i.Attr & 0x27; BitConverter.GetBytes(a == 0 ? 0x80 : a).CopyTo(b, 32); Fs.Set(H, 0, b); }
        // False = the name is taken
        public bool TryName(string to, bool replace) { int e = Fs.RenameWait(H, to, replace); if (e == 0) { named = true; return true; } if (!replace && (e == 80 || e == 183)) return false; throw new DmException(Win.Text(e) + ": " + to); }
        public void Name(string to, bool replace) { if (!TryName(to, replace)) throw new DmException("The file already exists: " + to); }
        // Takes the first free name. False = the same file is already there
        public bool Settle(string to, byte[] buf)
        {
            for (int nr = 1; ; nr++) { string c = Fs.NumberedPath(to, nr); if (TryName(c, false)) return true; int e; using (SafeFileHandle o = Win.OpenRead(c, out e)) if (!o.IsInvalid && Fs.Equal(H, o, buf)) return false; }
        }
        public void Dispose() { H.Dispose(); if (!named) Win.Delete(tmp); }   // only the temporary name is ever deleted
    }

    // What one thread needs. Reused for all files
    sealed class Tray : IDisposable
    {
        public const int Block = 1 << 20; public readonly Head H = new Head(), Chk = new Head(); byte[] buf; long[] lng; IntPtr raw; public int Again; public readonly List<KeyValuePair<Rec, NewFile>> Held = new List<KeyValuePair<Rec, NewFile>>(); public long HeldBytes;
        public byte[] Buf { get { return buf ?? (buf = new byte[Block]); } } public long[] Long { get { return lng ?? (lng = new long[Block / 8]); } }
        public IntPtr Aligned() { if (raw == IntPtr.Zero) raw = Marshal.AllocHGlobal(Block + 4096); return (IntPtr)((raw.ToInt64() + 4095) & ~4095L); }
        public void Dispose() { foreach (KeyValuePair<Rec, NewFile> k in Held) k.Value.Dispose(); Held.Clear(); if (raw != IntPtr.Zero) Marshal.FreeHGlobal(raw); raw = IntPtr.Zero; }
    }

    sealed class Halt : Exception { }

    // Free space on one disk, shared by all threads. What is being written is set aside, so large files cannot fill the disk together
    sealed class Room
    {
        readonly Job job; readonly string dir; long free = -1; int at; bool first = true;
        public Room(Job job, string dir) { this.job = job; this.dir = dir; }
        bool Ask(long n, long floor) { lock (this) { if (first || Environment.TickCount - at > 500 || Environment.TickCount - at < 0) { free = Win.Free(dir); if (free < 0) free = long.MaxValue / 2; at = Environment.TickCount; first = false; } if (free - n < floor) return false; free -= n; return true; } }
        // Waits until there is room for n more bytes. Throws Halt when the job is stopped meanwhile
        public void Take(long n)
        {
            if (Ask(n, TestHooks.DiskFloor)) return; job.Log.Enqueue("warn|The disk is almost full. Paused: " + dir); string s = "The disk is almost full. Continues when there is room.";
            try { do { if (job.Stop) throw new Halt(); job.Wait = s; Thread.Sleep(200); } while (!Ask(n, TestHooks.DiskFloor + (1L << 30))); } finally { if (job.Wait == s) job.Wait = ""; }
        }
    }

    // Jobs that change files: a full disk or a lost network pauses the work instead of failing a million files
    public abstract class FileJob : Job
    {
        public int Threads; string[] watch = new string[0]; const string Away = "The folder cannot be reached. Continues when it is back.";
        // Must be set by the caller when the user has allowed that the original files are changed, moved or replaced. Checked here and not only in the window
        public bool MayOverwrite;
        protected void Allow(string what) { if (!MayOverwrite) throw new DmException(what + " is not allowed. The originals are protected"); }
        // New files are not put among the originals without permission
        protected void Outside(string root, string target) { if (!MayOverwrite && root.Length > 0 && Files.In(target, root)) throw new DmException("Choose a folder outside the originals"); }
        protected void Watch(params string[] dirs) { watch = dirs.Where(delegate(string d) { return Win.Exists(d); }).ToArray(); }
        protected void Fail(string p, string why) { if (Interlocked.Increment(ref Failed) <= 1000) Log.Enqueue("error|" + p + ": " + why); }
        bool Lost()
        {
            foreach (string d in watch) if (!Win.Exists(d)) { if (Wait.Length == 0) Log.Enqueue("warn|The folder cannot be reached. Paused: " + d); try { while (!Win.Exists(d)) { if (Stop) throw new Halt(); Wait = Away; Thread.Sleep(500); } } finally { if (Wait == Away) Wait = ""; } return true; }
            return false;
        }
        // One file. False = it was not finished because the job was stopped
        internal bool Try(string p, Tray w, Action work)
        {
            for (w.Again = 0; ; w.Again++)
            {
                try { work(); return true; } catch (Halt) { return false; }
                catch (Exception e)
                {
                    try { if (Stop && Wait.Length > 0) return false; if (Lost()) continue; if (w.Again < 3 && (e.Message.StartsWith(Win.Text(112), StringComparison.Ordinal) || e.Message.StartsWith(Win.Text(64), StringComparison.Ordinal))) { Thread.Sleep(500 << w.Again); continue; } } catch (Halt) { return false; }
                    Fail(p, e.Message); return true;
                }
            }
        }
        // All files with as many threads as the disk is fastest with
        internal void Each(List<Rec> files, int max, Func<double> speed, Action<Rec, Tray> work, Action<Tray> end)
        {
            int next = -1; using (Tuner tune = Speed.Tune(speed)) All(max, delegate(int i)
            {
                using (Tray w = new Tray())
                {
                    while (Hold())
                    {
                        if (i >= tune.Target) { if (end != null) end(w); if (Volatile.Read(ref next) >= files.Count) break; Thread.Sleep(30); continue; } int k = Interlocked.Increment(ref next); if (k >= files.Count) break; Rec r = files[k]; if (i == 0) { Threads = Math.Min(max, tune.Target); Now = r.Dir; }
                        if (Try(r.Path, w, delegate() { work(r, w); })) Interlocked.Increment(ref Done);
                    }
                    if (end != null) end(w);
                }
            });
        }
    }

    // Files of one folder, at most 512 at a time
    sealed class Lot { public string Dir; public List<string> Names; }
    // Lists a folder tree with several threads while others work on the files. Memory stays flat however many there are
    sealed class Walk : IDisposable
    {
        readonly BlockingCollection<Lot> q = new BlockingCollection<Lot>(1000); readonly BlockingCollection<string> dirs = new BlockingCollection<string>(new ConcurrentStack<string>()); int open = 1; volatile bool dead; readonly Func<bool> stop; readonly Action<int> found; public readonly ConcurrentQueue<string> Errors = new ConcurrentQueue<string>();
        public Walk(string root, Func<bool> stop, Action<int> found) { this.stop = stop; this.found = found; dirs.Add(root); for (int i = 0; i < 8; i++) { Thread t = new Thread(Work, 512 * 1024); t.IsBackground = true; t.Start(); } }
        bool Off { get { return dead || (stop != null && stop()); } }
        void Put(Lot l) { if (found != null) found(l.Names.Count); while (!Off && !q.TryAdd(l, 100)) { } }
        void Work()
        {
            foreach (string d in dirs.GetConsumingEnumerable())
            {
                string dir = d; Lot l = null;
                try
                {
                    if (!Off)
                    {
                        int e = Win.List(dir, delegate(FindData x) { if ((x.Attr & 16) != 0) { if ((x.Attr & 0x400) == 0) { Interlocked.Increment(ref open); dirs.Add(Win.Join(dir, x.Name)); } return; } if (l == null) { l = new Lot(); l.Dir = dir; l.Names = new List<string>(); } l.Names.Add(x.Name); if (l.Names.Count == 512) { Put(l); l = null; } });
                        if (l != null) Put(l); if (e != 0) Errors.Enqueue(dir);
                    }
                }
                catch (Exception) { Errors.Enqueue(dir); }
                finally { if (Interlocked.Decrement(ref open) == 0) { q.CompleteAdding(); dirs.CompleteAdding(); } }
            }
        }
        // False = there are no more
        public bool Next(out Lot l) { while (!q.TryTake(out l, 100)) if (q.IsCompleted || Off) { if (!Off && q.TryTake(out l)) return true; l = null; return false; } return true; }
        public bool Ended { get { return Off || q.IsCompleted; } }
        public void Dispose() { dead = true; }
    }

    public static class Files
    {
        // All files in a folder tree, sorted
        public static List<string> Tree(string root, Func<bool> stop)
        {
            Dictionary<string, List<string>> by = new Dictionary<string, List<string>>(StringComparer.Ordinal); int n = 0; using (Walk w = new Walk(root, stop, null)) { Lot l; while (w.Next(out l)) { List<string> x; n += l.Names.Count; if (by.TryGetValue(l.Dir, out x)) x.AddRange(l.Names); else by[l.Dir] = l.Names; } }
            List<string> d = by.Keys.ToList(); d.Sort(StringComparer.OrdinalIgnoreCase); List<string> all = new List<string>(n); foreach (string k in d) { List<string> x = by[k]; x.Sort(StringComparer.OrdinalIgnoreCase); foreach (string f in x) all.Add(Win.Join(k, f)); by.Remove(k); } return all;
        }
        static string Blocked(string x)
        {
            List<string> no = new List<string>(); foreach (Environment.SpecialFolder f in new Environment.SpecialFolder[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData }) no.Add(Environment.GetFolderPath(f)); no.Add(Environment.GetEnvironmentVariable("ProgramW6432") ?? ""); string prof = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (string s in no) if (s.Length > 0 && (In(x, s) || In(s, x))) return "Windows or installed programs are here"; if (In(prof, x)) return "Your own files are here"; foreach (Environment.SpecialFolder f in new Environment.SpecialFolder[] { Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData }) { string y = Environment.GetFolderPath(f); if (y.Length > 0 && In(y, x)) return "Your own files are here"; }
            foreach (string s in new string[] { "Documents", "Desktop", "Pictures", "Downloads", "OneDrive" }) if (prof.Length > 0 && In(Win.Join(prof, s), x)) return "Your own files are here";   // also when Windows keeps them somewhere else
            return "";
        }
        // By name, and by the number that the disk gives each folder. The number is the same through shares, links and short names
        // True when child is parent or lies in it. Also when links, short names, drive letters or shares lead there, and when child does not exist yet
        public static bool In(string child, string parent)
        {
            child = (child ?? "").Replace('/', '\\').TrimEnd('\\'); parent = (parent ?? "").Replace('/', '\\').TrimEnd('\\'); if (child.Length == 0 || parent.Length == 0) return false;
            if (In1(child, parent)) return true; string c = Where(child), p = Where(parent); return In1(c, p);
        }
        // The real path. What does not exist yet is added to the part that does
        static string Where(string p) { string rest = "", x = p; while (x.Length > 1) { string r = Win.Real(x); if (r.Length > 0) return rest.Length == 0 ? r.TrimEnd('\\') : Win.Join(r.TrimEnd('\\'), rest); string up = Win.Parent(x); if (up == x || up.Length < 2) break; string n = x.Substring(up.Length).Trim('\\'); rest = rest.Length == 0 ? n : n + "\\" + rest; x = up; } return p; }
        static bool In1(string child, string parent)
        {
            if (Win.Inside(child, parent)) return true; Info p, c; if (Fs.Stat(parent.Length == 2 ? parent + "\\" : parent, out p) != 0 || (p.IdHigh | p.IdLow) == 0) return false;
            for (string x = child; x.Length > 0; ) { if (Fs.Stat(x.Length == 2 ? x + "\\" : x, out c) == 0 && c.Same(p)) return true; string up = Win.Parent(x); if (up == x || up.Length < 2) break; x = up; } return false;
        }
        // The same, and also not when one of the folders in keep would lose files
        public static string MayDelete(string p, IEnumerable<string> keep) { string no = MayDelete(p); if (no.Length > 0 || keep == null) return no; foreach (string k in keep) if (!string.IsNullOrEmpty(k) && (In(k, p) || In(p, k))) return "This folder is in use by the program: " + k; return ""; }
        // "" when the folder may be emptied, otherwise why not
        public static string MayDelete(string p)
        {
            string x = (p ?? "").Replace('/', '\\').TrimEnd('\\'); if (x.Length < 2) return "Choose a folder"; if (x.StartsWith(@"\\?", StringComparison.Ordinal) || x.StartsWith(@"\\.", StringComparison.Ordinal)) return "Choose an ordinary folder"; string[] part = x.TrimStart('\\').Split('\\'); if (part.Contains("..") || part.Contains(".")) return "Choose an ordinary folder";
            if (x.StartsWith(@"\\", StringComparison.Ordinal)) { if (part.Length < 2) return "Choose a folder on the server"; if (part[1].EndsWith("$", StringComparison.Ordinal) && (part[1].Length == 2 || part[1].Equals("ADMIN$", StringComparison.OrdinalIgnoreCase))) return "This is a whole disk on the server. Choose a shared folder"; } else if (x[1] != ':' || (x.Length > 2 && x[2] != '\\')) return "Choose a folder";
            string no = Blocked(x); if (no.Length > 0) return no; string real = Win.Real(x); if (real.Length == 0) return "The folder cannot be opened"; if (x.Length > 2 && Win.IsLink(x)) return "This is a link to another folder. Choose the real folder"; real = real.TrimEnd('\\'); return real.Equals(x, StringComparison.OrdinalIgnoreCase) ? "" : Blocked(real);
        }
    }

    // Opens and deletes files by their name inside a folder that is already open. Windows then does not have to look up the whole path for each
    // file, and nothing outside the folder can be reached even if somebody replaces the folder with a link meanwhile
    sealed class Eraser : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct Attr { public int Length; public IntPtr Root, Name; public uint Flags; public IntPtr Sec, Qos; }
        [DllImport("ntdll")] static extern int NtOpenFile(out IntPtr h, uint access, ref Attr a, out Fs.IoStatus io, uint share, uint options);
        [DllImport("ntdll")] static extern int NtClose(IntPtr h);
        [DllImport("ntdll")] static extern int RtlNtStatusToDosError(int s);
        [DllImport("kernel32", SetLastError = true)] static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int cls, IntPtr b, int n);
        readonly IntPtr us = Marshal.AllocHGlobal(16); Attr a; IntPtr hold = Marshal.AllocHGlobal(1024);
        public Eraser() { a.Length = Marshal.SizeOf(typeof(Attr)); a.Name = us; a.Flags = 0x40; }
        void Name(IntPtr p, int bytes) { Marshal.WriteInt16(us, 0, (short)bytes); Marshal.WriteInt16(us, 2, (short)bytes); Marshal.WriteIntPtr(us, IntPtr.Size, p); }
        // A folder below another one. Never through a link
        public SafeFileHandle Folder(SafeFileHandle up, string name, bool delete, out int err)
        {
            err = 87; if (name.Length > 500) return null; Marshal.Copy(name.ToCharArray(), 0, hold, name.Length); Name(hold, name.Length * 2); a.Root = up.DangerousGetHandle(); IntPtr h; Fs.IoStatus io; int s = NtOpenFile(out h, delete ? 0x00110081u : 0x00100081u, ref a, out io, 7, 0x00204021); GC.KeepAlive(up); if (s != 0) { err = RtlNtStatusToDosError(s); return null; } err = 0; return new SafeFileHandle(h, true);
        }
        // Deletes one file, or a link itself. Two calls to Windows: open and close. 0 or the Windows error
        public int File(IntPtr up, IntPtr name, int bytes)
        {
            Name(name, bytes); a.Root = up; IntPtr h; Fs.IoStatus io; int s = NtOpenFile(out h, 0x00010000, ref a, out io, 7, 0x00205040); if (s == 0) { NtClose(h); return 0; } return RtlNtStatusToDosError(s);
        }
        // Names, sizes and attributes of the next files. 18 = no more
        public static int List(SafeFileHandle h, IntPtr b, int n, bool first) { return GetFileInformationByHandleEx(h, first ? 15 : 14, b, n) ? 0 : Marshal.GetLastWin32Error(); }
        // Deletes an open folder
        public static int Remove(SafeFileHandle h) { if (Fs.Set(h, 21, new byte[] { 0x13, 0, 0, 0 })) return 0; int e = Marshal.GetLastWin32Error(); if (e != 87 && e != 1 && e != 50 && e != 124) return e; return Fs.Set(h, 4, new byte[] { 1 }) ? 0 : Marshal.GetLastWin32Error(); }
        public void Dispose() { Marshal.FreeHGlobal(us); Marshal.FreeHGlobal(hold); }
    }

    // Deletes while it lists, many folders at a time. Never follows links and never uses the Recycle Bin.
    public sealed class DeleteJob : Job
    {
        sealed class Dir { public string Name; public Dir Up; public int Left = 1; public volatile bool Bad; public SafeFileHandle H; public string Path { get { return Up == null ? Name : Win.Join(Up.Path, Name); } } }
        // A folder to list (Buf is zero), or a list of files that has been read from it
        struct Work { public Dir D; public IntPtr Buf; public int N; public List<FindData> Old; }
        // Folders that must not lose anything, for example the originals when they are protected, and the work folder. Checked again just before the work
        public string[] Protect;
        const int Size = 64 * 1024; readonly string root; readonly bool keep, onlyDicom, countOnly; public long Folders; int open, lists; BlockingCollection<Work> q; readonly ConcurrentBag<IntPtr> free = new ConcurrentBag<IntPtr>(); int max;
        public DeleteJob(string root, bool keepFolder, bool onlyDicom, bool countOnly) { this.root = root.Length > 3 ? root.TrimEnd('\\') : root; keep = keepFolder || this.root.Length <= 3; this.onlyDicom = onlyDicom; this.countOnly = countOnly; Title = countOnly ? "Counting files" : "Deleting files"; }
        protected override void Run()
        {
            if (!countOnly) { string no = Files.MayDelete(root, Protect); if (no.Length > 0) throw new DmException(no); } int e0; Dir top = new Dir(); top.Name = root;
            top.H = Fs.Open(root.Length == 2 ? root + "\\" : root, countOnly || keep ? 0x00100081u : 0x00110081u, 7, 3, countOnly ? 0x02000000u : 0x02200000u, out e0); if (e0 != 0) throw new DmException(Win.Text(e0));
            q = new BlockingCollection<Work>(new ConcurrentStack<Work>()); open = 1; Work w0 = new Work(); w0.D = top; q.Add(w0); max = Math.Min(Speed.Max, 32);
            try
            {
                using (Tuner tune = new Tuner(Math.Min(max, Math.Max(4, Environment.ProcessorCount)), Math.Min(2, max), max, 500, delegate() { return Interlocked.Read(ref Done); })) All(max, delegate(int i)
                {
                    Head h = onlyDicom ? new Head() : null; Work w; using (Eraser er = new Eraser()) while (true)
                    {
                        while (i >= tune.Target && !q.IsCompleted) Thread.Sleep(20); if (!q.TryTake(out w, 100)) { if (q.IsCompleted) return; continue; }
                        try { if (w.Buf != IntPtr.Zero) { Interlocked.Decrement(ref lists); Part(w, er, h); } else if (w.Old != null) { Interlocked.Decrement(ref lists); Part(w.D, w.Old, er, h); } else List(w.D, er, h); }
                        catch (Exception e) { w.D.Bad = true; Error1(w.D.Path, e.Message); }   // one bad folder never stops the job
                        finally { if (w.Buf != IntPtr.Zero) free.Add(w.Buf); if (Stop) w.D.Bad = true; Up(w.D); if (Interlocked.Decrement(ref open) == 0) q.CompleteAdding(); }
                    }
                });
            }
            finally { IntPtr b; while (free.TryTake(out b)) Marshal.FreeHGlobal(b); if (!top.H.IsClosed) top.H.Dispose(); }
        }
        void Push(Dir d, IntPtr buf, int n, List<FindData> old) { Work w = new Work(); w.D = d; w.Buf = buf; w.N = n; w.Old = old; Interlocked.Increment(ref d.Left); Interlocked.Increment(ref open); Interlocked.Increment(ref lists); q.Add(w); }
        void Sub(Dir d, string name) { Dir c = new Dir(); c.Name = name; c.Up = d; Interlocked.Increment(ref d.Left); Interlocked.Increment(ref open); Work w = new Work(); w.D = c; q.Add(w); }
        void List(Dir d, Eraser er, Head h)
        {
            if (Stop) return; int e = 0; Interlocked.Increment(ref Folders); Now = d.Path;
            if (d.H == null) { d.H = er.Folder(d.Up.H, d.Name, !countOnly, out e); if (d.H == null && e == 5 && !countOnly) d.H = er.Folder(d.Up.H, d.Name, false, out e); if (d.H == null) { if (e == 2 || e == 3) return; d.Bad = true; Error1(d.Path, Win.Text(e)); return; } }
            IntPtr a = Take(), b = IntPtr.Zero;
            try
            {
                e = Eraser.List(d.H, a, Size, true); if (e == 87 || e == 1 || e == 50 || e == 124) { Slow(d, er, h); return; }
                while (e == 0)
                {
                    // One list ahead: while one thread reads the names in a large folder, the others delete. The number of lists that wait is limited
                    if (Stop) return; b = Take(); int e2 = Eraser.List(d.H, b, Size, false); if (e2 == 0 && lists < max * 2) { Push(d, a, 1, null); a = IntPtr.Zero; } else { Work w = new Work(); w.D = d; w.Buf = a; Part(w, er, h); free.Add(a); a = IntPtr.Zero; } a = b; b = IntPtr.Zero; e = e2;
                }
                if (e != 18 && e != 2) { d.Bad = true; Error1(d.Path, Win.Text(e)); }
            }
            finally { if (a != IntPtr.Zero) free.Add(a); if (b != IntPtr.Zero) free.Add(b); }
        }
        // For servers that cannot list the fast way
        void Slow(Dir d, Eraser er, Head h)
        {
            List<FindData> l = new List<FindData>(1024); int e = Win.List(d.Path, delegate(FindData x) { if (Stop) return; l.Add(x); if (l.Count == 1024) { if (lists < max * 2) Push(d, IntPtr.Zero, 0, l); else Part(d, l, er, h); l = new List<FindData>(1024); } }); Part(d, l, er, h); if (e != 0) { d.Bad = true; Error1(d.Path, Win.Text(e)); }
        }
        IntPtr Take() { IntPtr b; return free.TryTake(out b) ? b : Marshal.AllocHGlobal(Size); }
        void Part(Work w, Eraser er, Head h)
        {
            int at = 0, n = 0, tick = 0; long bytes = 0; Dir d = w.D; bool pin = false; d.H.DangerousAddRef(ref pin);
            try
            {
                IntPtr up = d.H.DangerousGetHandle();
                while (true)
                {
                    int next = Marshal.ReadInt32(w.Buf, at), len = Marshal.ReadInt32(w.Buf, at + 60); uint attr = (uint)Marshal.ReadInt32(w.Buf, at + 56); IntPtr name = IntPtr.Add(w.Buf, at + 68);
                    if (!(len == 2 && Marshal.ReadInt16(name) == 46) && !(len == 4 && Marshal.ReadInt32(name) == 0x2E002E))
                    {
                        if (!Hold()) { d.Bad = true; break; } long size = Marshal.ReadInt64(w.Buf, at + 40);
                        if ((attr & 16) != 0) Folder(d, Marshal.PtrToStringUni(name, len / 2), attr); else if (countOnly) { n++; bytes += size; }
                        else if (onlyDicom && !Image(d, Marshal.PtrToStringUni(name, len / 2), h)) d.Bad = true;
                        else { int e = er.File(up, name, len); if (e != 0 && e != 2 && e != 3 && e != 303) e = Hard(d, Marshal.PtrToStringUni(name, len / 2)); if (e == 0 || e == 2 || e == 3 || e == 303) { n++; bytes += size; } else Miss(d, Marshal.PtrToStringUni(name, len / 2), e); }
                        if (++tick == 64) { Interlocked.Add(ref Done, n); Interlocked.Add(ref Bytes, bytes); tick = n = 0; bytes = 0; }
                    }
                    if (next == 0) break; at += next;
                }
            }
            finally { if (pin) d.H.DangerousRelease(); Interlocked.Add(ref Done, n); Interlocked.Add(ref Bytes, bytes); }
        }
        void Part(Dir d, List<FindData> l, Eraser er, Head h)
        {
            foreach (FindData x in l)
            {
                if (!Hold()) { d.Bad = true; return; } long size = (long)x.SizeHigh << 32 | x.SizeLow; if ((x.Attr & 16) != 0) { Folder(d, x.Name, x.Attr); continue; } if (!countOnly) { if (onlyDicom && !Image(d, x.Name, h)) { d.Bad = true; continue; } int e = Hard(d, x.Name); if (e != 0 && e != 2) { Miss(d, x.Name, e); continue; } } Interlocked.Increment(ref Done); Interlocked.Add(ref Bytes, size);
            }
        }
        void Folder(Dir d, string name, uint attr)
        {
            if ((attr & 0x400) == 0) { Sub(d, name); return; } if (countOnly) return; if (onlyDicom) { d.Bad = true; return; } int e = Win.DeleteDir(Win.Join(d.Path, name)); if (e != 0 && e != 2) Miss(d, name, e);   // only the link itself
        }
        // Read-only files, and files that the fast way could not delete
        static int Hard(Dir d, string name)
        {
            string p = Win.Join(d.Path, name); int e; using (SafeFileHandle f = Fs.Open(p, 0x00010000, 7, 3, 0x02200000, out e)) { if (!f.IsInvalid && Fs.Set(f, 21, new byte[] { 0x13, 0, 0, 0 })) return 0; } return Win.Delete(p);
        }
        // Only what is certainly a DICOM image: it has the DICM mark, or it is complete and has the ID of an image
        static bool Image(Dir d, string name, Head h) { try { Kind k = h.Load(Win.Join(d.Path, name)); if (k == Kind.NoAccess || k == Kind.NotDicom || k == Kind.Empty || k == Kind.Zip) return false; if (h.HasMeta) return true; if (k != Kind.Ok) return false; string s = h.Str(0x00080018); return s.Length > 4 && s.All(delegate(char c) { return c == '.' || (c >= '0' && c <= '9'); }); } catch (Exception) { return false; } }
        void Error1(string p, string why) { if (Interlocked.Increment(ref Failed) < 1000) Log.Enqueue("error|" + p + ": " + why); }
        void Miss(Dir d, string n, int e) { d.Bad = true; Error1(Win.Join(d.Path, n), Win.Text(e)); }
        // A folder is deleted when everything in it is gone
        void Up(Dir d)
        {
            while (d != null && Interlocked.Decrement(ref d.Left) == 0)
            {
                if (d.Bad) { if (d.Up != null) d.Up.Bad = true; }
                else if (!countOnly && d.H != null && (d.Up != null || !keep))
                {
                    int e = Eraser.Remove(d.H); for (int i = 0; i < 20 && e == 145; i++) { Thread.Sleep(25); e = Eraser.Remove(d.H); }   // a file that somebody still reads disappears when they close it
                    if (e != 0) { d.H.Dispose(); e = Win.DeleteDir(d.Path); } if (e != 0 && e != 2 && e != 3) { if (d.Up != null) d.Up.Bad = true; Error1(d.Path, Win.Text(e)); }
                }
                if (d.H != null) d.H.Dispose(); d = d.Up;
            }
        }
    }

    // Copies or moves files to folders that are built from the tags
    public sealed class SortJob : FileJob
    {
        // One folder in the target and the names in it. Disk = the file was there before
        sealed class Shelf { public string Path; public volatile bool Ready; public readonly Dictionary<string, Key> Names = new Dictionary<string, Key>(StringComparer.OrdinalIgnoreCase); }
        static readonly Key Disk = new Key { A = ulong.MaxValue, B = ulong.MaxValue };
        readonly List<Rec> files; readonly string[] levels; readonly string target; readonly bool move; readonly Dictionary<string, string> clinic; readonly ConcurrentDictionary<string, Shelf> shelves = new ConcurrentDictionary<string, Shelf>(StringComparer.OrdinalIgnoreCase); readonly ConcurrentDictionary<Meta, Shelf> byMeta = new ConcurrentDictionary<Meta, Shelf>(); public long Same; volatile bool far; Room room; bool server; public string Root = "";   // Root: the folder with the originals, so copies are not put there without permission
        // Files with the same ID. They are compared, and every one with a content of its own is kept
        sealed class Twins { public Rec First; public readonly List<string> Kept = new List<string>(); }
        readonly Dictionary<Key, Twins> twins = new Dictionary<Key, Twins>();
        public SortJob(List<Rec> files, string[] levels, string target, bool move, Dictionary<string, string> clinic) { this.files = files; this.levels = levels; this.target = target; this.move = move; this.clinic = clinic; Total = files.Count; Title = move ? "Moving files" : "Copying files"; }
        static readonly char[] badChars = Path.GetInvalidFileNameChars();
        public static string Safe(string s) { return Safe(s, 80); }
        // A name that Windows can use for a file or a folder. A name that is cut gets a number, so two long names never become the same folder
        internal static string Safe(string s, int max)
        {
            StringBuilder b = new StringBuilder(); s = s.Trim(); for (int i = 0; i < s.Length; i++) { char c = s[i]; bool pair = char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]); if (pair) { b.Append(c).Append(s[++i]); continue; } b.Append(c < 32 || char.IsSurrogate(c) || Array.IndexOf(badChars, c) >= 0 ? '_' : c); }
            string r = b.ToString().TrimEnd('.', ' '); if (r.Length > max) { Key k = Key.New(); byte[] x = Encoding.Unicode.GetBytes(r); k.Add(x, 0, x.Length); int n = max - 7; if (char.IsHighSurrogate(r[n - 1])) n--; r = r.Substring(0, n).TrimEnd('.', ' ') + "~" + (k.B & 0xFFFFFF).ToString("x6"); }
            string u = r.Split('.')[0].TrimEnd(' ').ToUpperInvariant(); return u == "CON" || u == "PRN" || u == "AUX" || u == "NUL" || u == "CONIN$" || u == "CONOUT$" || (u.Length == 4 && (u.StartsWith("COM", StringComparison.Ordinal) || u.StartsWith("LPT", StringComparison.Ordinal)) && (char.IsDigit(u[3]) || u[3] == '\u00B9' || u[3] == '\u00B2' || u[3] == '\u00B3')) ? "_" + r : r;
        }
        public static string Level(Meta m, string l, Dictionary<string, string> clinic)
        {
            string v = ""; switch (l) { case "Clinic": if (!clinic.TryGetValue(m.Institution, out v)) v = m.Institution; break; case "Patient ID": v = m.PatientId; break; case "Patient": v = (m.Patient + " " + m.PatientId).Trim(); break; case "Year": v = m.Date.Length >= 4 ? m.Date.Substring(0, 4) : ""; break; case "Study date": v = m.Date.Length == 8 ? m.Date.Substring(0, 4) + "-" + m.Date.Substring(4, 2) + "-" + m.Date.Substring(6, 2) : m.Date; break; case "Modality": v = m.Modality; break; case "Study": v = m.Study; break; case "Series": v = m.Series; break; } v = Safe(v ?? ""); return v.Length == 0 ? "Unknown " + l.ToLowerInvariant() : v;
        }
        public static string Folder(Meta m, string[] levels, Dictionary<string, string> clinic) { string p = ""; foreach (string l in levels) p = p.Length == 0 ? Level(m, l, clinic) : p + "\\" + Level(m, l, clinic); return p; }
        Shelf Of(Meta m)
        {
            Shelf s; if (!byMeta.TryGetValue(m, out s)) { string f = Folder(m, levels, clinic); s = shelves.GetOrAdd(f, delegate(string x) { Shelf n = new Shelf(); n.Path = Win.Join(target, x); return n; }); byMeta[m] = s; }
            if (!s.Ready) lock (s) if (!s.Ready) { if (!Fs.MakeNew(s.Path)) { int e = Win.List(s.Path, delegate(FindData d) { s.Names[d.Name] = Disk; }); if (e != 0) throw new DmException(Win.Text(e) + ": " + s.Path); } s.Ready = true; } return s;
        }
        protected override void Run()
        {
            if (move) Allow("Moving originals"); else Outside(Root, target); Win.ForgetFolders(); Win.MakeDir(target); room = new Room(this, target); Watch(target);
            if (!move) { foreach (Rec r in files) if (r.Dup && r.Sop.A != 0 && !twins.ContainsKey(r.Sop)) twins[r.Sop] = new Twins(); if (twins.Count > 0) foreach (Rec r in files) { Twins t; if (!r.Dup && twins.TryGetValue(r.Sop, out t) && t.First == null) { t.First = r; t.Kept.Add(r.Path); } } } server = OneServer(files.Count == 0 ? "" : files[0].Dir, target);
            Each(files, Math.Min(32, Speed.Max), delegate() { return Interlocked.Read(ref Bytes) + Interlocked.Read(ref Done) * 20000.0; }, One, null);
        }
        static bool OneServer(string a, string b) { a = Win.Unc(a); b = Win.Unc(b); return a.StartsWith(@"\\", StringComparison.Ordinal) && b.StartsWith(@"\\", StringComparison.Ordinal) && string.Equals(a.Split('\\')[2], b.Split('\\')[2], StringComparison.OrdinalIgnoreCase); }
        void Skip() { Interlocked.Increment(ref Same); }
        void One(Rec r, Tray w)
        {
            if (r.M == null) throw new DmException("The tags have not been read"); Twins twin;
            if (!move && twins.TryGetValue(r.Sop, out twin) && twin.First != r)
            {
                lock (twin)
                {
                    foreach (string k in twin.Kept) { if (k == r.Path) break; int same = There(r.Path, k, w); if (same != 0) { Skip(); return; } }
                    if (twin.Kept.Count > 0 && !twin.Kept.Contains(r.Path)) Log.Enqueue("warn|Two different images have the same ID. Both are kept: " + r.Path); Store(r, w); if (!twin.Kept.Contains(r.Path)) twin.Kept.Add(r.Path); return;
                }
            }
            Store(r, w);
        }
        void Store(Rec r, Tray w)
        {
            Shelf s = Of(r.M); string p = r.Path;
            for (int nr = 1; ; nr++)
            {
                string name = Fs.Numbered(r.Name, nr), dst = Win.Join(s.Path, name); Key k; bool mine = false; lock (s.Names) if (!s.Names.TryGetValue(name, out k)) { s.Names[name] = r.Sop; mine = true; }
                if (mine)
                {
                    bool ok = false; try { ok = Put(p, dst, r.Size, w); } finally { if (!ok) lock (s.Names) s.Names[name] = Disk; } if (!ok) { nr--; continue; }   // somebody else made a file with this name just now: it is looked at like any other
                    Interlocked.Add(ref Bytes, r.Size); return;
                }
                if (string.Equals(p, dst, StringComparison.OrdinalIgnoreCase)) { lock (s.Names) s.Names[name] = r.Sop; Skip(); return; }   // it is already in the right place
                if (k.Equals(Disk)) { int same = There(p, dst, w); if (same == 0 || same == 3 && move) continue; if (same == 2) { lock (s.Names) s.Names[name] = r.Sop; Skip(); return; } if (same == 1 || same == 3) { if (move) { Fs.FlushPath(dst); int d = Win.Delete(p); if (d != 0 && d != 2) throw new DmException("The same file is already there, but this one could not be removed: " + Win.Text(d)); } lock (s.Names) s.Names[name] = r.Sop; Skip(); return; } }
            }
        }
        // Compares with a file that was there before. 0 = other content or gone, 1 = an exact copy, 2 = it is the same file, 3 = the same content, but it is not known whether it is the same file
        static int There(string p, string dst, Tray w)
        {
            int e; Info x, y; using (SafeFileHandle a = Win.OpenRead(p, out e)) { if (a.IsInvalid) throw new DmException(Win.Text(e)); using (SafeFileHandle b = Win.OpenRead(dst, out e)) { if (b.IsInvalid || !Fs.Get(a, out x) || !Fs.Get(b, out y)) return 0; if (x.Same(y)) return 2; return !Fs.Equal(a, b, w.Buf) ? 0 : (x.Numbered && y.Numbered ? 1 : 3); } }
        }
        bool Put(string p, string dst, long size, Tray w)
        {
            if (move && !far) { int e = Fs.Move(p, dst, false); if (e == 0) return true; if (e == 80 || e == 183) return false; if (e != 17) throw new DmException(Win.Text(e) + ": " + dst); far = true; }
            room.Take(size); if (!Fs.CopyFile(p, dst, false, move, !move && (server || size >= Big), w)) return false; if (!move) return true;
            Info x, y; if (Fs.Stat(p, out x) != 0 || Fs.Stat(dst, out y) != 0 || x.Same(y) || x.Size != y.Size) throw new DmException("The copy could not be checked. The file was left where it is"); int d = Win.Delete(p); if (d != 0 && d != 2) throw new DmException("The file is copied but could not be removed: " + Win.Text(d)); return true;
        }
        internal static long Big = 4L << 20;   // from this size Windows copies as fast or faster
    }

    // ext: adds .dcm. meta: writes the missing file header. zip: unpacks. move: moves the files away
    public sealed class FixJob : FileJob
    {
        readonly List<Rec> files; readonly string how, root, target; readonly bool inPlace; public long Made; Room here, there;
        public FixJob(string how, List<Rec> files, string root, string target, bool inPlace) { this.how = how; this.files = files; this.root = root; this.target = target; this.inPlace = inPlace; Total = files.Count; Title = how == "zip" ? "Unpacking" : (how == "ext" ? "Adding .dcm" : (how == "meta" ? "Repairing files" : "Moving files")); }
        protected override void Run() { if (inPlace || how == "move") Allow(how == "move" ? "Moving originals" : "Changing originals"); else Outside(root, target); Win.ForgetFolders(); if (how == "meta") Win.MakeDir(target); if (how == "meta" && Fs.SameFolder(root, target)) throw new DmException("Choose another folder. The files are in this one."); if (how == "meta" && inPlace) Origin.Set(target, root, this); here = new Room(this, root); there = new Room(this, target); Watch(root); Each(files, Math.Min(16, Speed.Max), delegate() { return Interlocked.Read(ref Done); }, One, null); }
        // Moves or copies to the first free name. A file that is already there is never replaced
        void Place(string p, string to, bool move, Tray w)
        {
            Win.MakeDir(Win.Parent(to)); for (int nr = 1; ; nr++)
            {
                string c = Fs.NumberedPath(to, nr); int e;
                if (Win.Exists(c)) { if (move) continue; using (SafeFileHandle a = Win.OpenRead(p, out e)) using (SafeFileHandle b = Win.OpenRead(c, out e)) if (!a.IsInvalid && !b.IsInvalid && Fs.Equal(a, b, w.Buf)) return; continue; }
                if (move) { e = Fs.Move(p, c, false); if (e == 0) return; if (e == 80 || e == 183) continue; if (e != 17) throw new DmException(Win.Text(e) + ": " + c); }
                Info x; if (Fs.Stat(p, out x) == 0) there.Take(x.Size); if (!Fs.CopyFile(p, c, false, move, false, w)) continue; if (move) { int d = Win.Delete(p); if (d != 0 && d != 2) throw new DmException("The file is copied but could not be removed: " + Win.Text(d)); } return;
            }
        }
        void One(Rec r, Tray w)
        {
            string p = r.Path, dst = Win.Join(target, EditJob.Rel(root, p));
            if (how == "ext") { Place(p, (inPlace ? p : dst) + ".dcm", inPlace, w); Interlocked.Increment(ref Made); }
            else if (how == "move") { Place(p, dst, true, w); Interlocked.Increment(ref Made); }
            else if (how == "meta") { Meta(r, p, dst, w); Interlocked.Increment(ref Made); }
            else if (how == "zip") Unzip(r, p, dst, w);
        }
        void Meta(Rec r, string p, string dst, Tray w)
        {
            int e; Head h = w.H; using (SafeFileHandle src = Win.OpenRead(p, out e))
            {
                if (src.IsInvalid) throw new DmException(Win.Text(e)); if (h.Load(src) != Kind.Ok) throw new DmException(h.Why); if (h.HasMeta) throw new DmException("The file already has a header"); if (h.Guessed || h.Deflated || h.Ts.Length == 0) throw new DmException("How the image is stored is not known, so a header would only be a guess"); if (r.Sop.A != 0 && !Scanner.SopOf(h).Equals(r.Sop)) throw new DmException("The file has changed since the scan"); if (h.Str(0x00080016).Length == 0 || h.Str(0x00080018).Length == 0) throw new DmException("The type or the ID of the image is missing");
                byte[] head = Editor.MetaHeader(h); int skip = h.DataStart; long size = head.Length + h.FileLen - skip;
                if (inPlace) { Editor.Overwrite(p, src, h, head, skip, null, dst, w, here, there); return; }
                there.Take(size); Win.MakeDir(Win.Parent(dst)); using (NewFile n = new NewFile(Fs.Tmp(dst, ".dmtmp"), size)) { Editor.Fill(n, src, h, head, skip, null, w); n.Settle(dst, w.Buf); }
            }
        }

        // ---- archives
        struct Item { public uint Crc; public bool Secret; public long Packed, Size; }
        static uint U4(byte[] b, long p) { return BitConverter.ToUInt32(b, (int)p); }
        static byte[] At(SafeFileHandle f, long at, long n) { if (at < 0 || n < 0 || n > 1 << 30) throw new DmException("The archive is damaged"); byte[] b = new byte[n]; Win.Seek(f, at); if (Win.Read(f, b, 0, b.Length) != b.Length) throw new DmException("The archive is damaged"); return b; }
        // The table at the end of the archive. .NET does not compare the checksums in it, and does not say when a password is needed
        static List<Item> Contents(SafeFileHandle f)
        {
            long len = Win.Size(f); int tail = (int)Math.Min(len, 65557); byte[] t = At(f, len - tail, tail); int e = tail - 22; while (e >= 0 && !(U4(t, e) == 0x06054B50 && e + 22 + BitConverter.ToUInt16(t, e + 20) <= tail)) e--; if (e < 0) throw new DmException("The archive is damaged or cut off");
            long count = BitConverter.ToUInt16(t, e + 10), size = U4(t, e + 12), at = U4(t, e + 16);
            if ((count == 0xFFFF || size == 0xFFFFFFFF || at == 0xFFFFFFFF) && e >= 20 && U4(t, e - 20) == 0x07064B50) { byte[] z = At(f, BitConverter.ToInt64(t, e - 12), 56); if (U4(z, 0) != 0x06064B50) throw new DmException("The archive is damaged"); count = BitConverter.ToInt64(z, 32); size = BitConverter.ToInt64(z, 40); at = BitConverter.ToInt64(z, 48); }
            byte[] c = At(f, at, size); List<Item> o = new List<Item>(); long p = 0;
            while (o.Count < count)
            {
                if (p + 46 > c.Length || U4(c, p) != 0x02014B50) throw new DmException("The archive is damaged"); Item i = new Item(); i.Secret = (c[p + 8] & 1) != 0; i.Crc = U4(c, p + 16); i.Packed = U4(c, p + 20); i.Size = U4(c, p + 24); int n = BitConverter.ToUInt16(c, (int)p + 28), x = BitConverter.ToUInt16(c, (int)p + 30), m = BitConverter.ToUInt16(c, (int)p + 32); if (p + 46 + n + x + m > c.Length) throw new DmException("The archive is damaged");
                for (long q = p + 46 + n, end = q + x; q + 4 <= end; ) { int id = BitConverter.ToUInt16(c, (int)q), l = BitConverter.ToUInt16(c, (int)q + 2); long v = q + 4; if (id == 1) { if (i.Size == 0xFFFFFFFF && v + 8 <= end) { i.Size = BitConverter.ToInt64(c, (int)v); v += 8; } if (i.Packed == 0xFFFFFFFF && v + 8 <= end) i.Packed = BitConverter.ToInt64(c, (int)v); } q += 4 + l; }
                o.Add(i); p += 46 + n + x + m;
            }
            return o;
        }
        static Encoding Oem() { foreach (int cp in new int[] { CultureInfo.CurrentCulture.TextInfo.OEMCodePage, 437 }) if (cp > 1) try { return Encoding.GetEncoding(cp); } catch (Exception) { } return new UTF8Encoding(false); }
        // Where a file in the archive ends up below the folder. Never outside it. The extension is kept when the name is long
        internal static string Inside(string full)
        {
            string[] x = full.Split('/', '\\').Where(delegate(string y) { y = y.Trim(); return y.Length > 0 && y != "." && y != ".."; }).ToArray(); if (x.Length == 0) return "";
            for (int i = 0; i < x.Length; i++) { string s = x[i], ext = ""; int d = s.LastIndexOf('.'); if (i == x.Length - 1 && s.Length > 180 && d > 0 && s.Length - d <= 12) { ext = SortJob.Safe(s.Substring(d + 1), 12); if (ext.Length > 0) ext = "." + ext; s = s.Substring(0, d); } s = SortJob.Safe(s, 180); x[i] = (s.Length == 0 ? "_" : s) + ext; } return string.Join("\\", x);
        }
        void Unzip(Rec r, string p, string dst, Tray w)
        {
            string dir = Win.Join(inPlace ? r.Dir : Win.Parent(dst), Path.GetFileNameWithoutExtension(r.Name).TrimEnd(' ', '.')); if (string.Equals(dir, p, StringComparison.OrdinalIgnoreCase) || dir.EndsWith("\\", StringComparison.Ordinal)) dir = p + " unpacked"; Room room = inPlace ? here : there; int er, bad = 0; string why = "";
            SafeFileHandle f = Win.OpenRead(p, out er); if (f.IsInvalid) { f.Dispose(); throw new DmException(Win.Text(er)); }
            using (FileStream fs = new FileStream(f, FileAccess.Read, 1 << 16))
            {
                List<Item> all = Contents(f); long sum = 0; foreach (Item i in all) sum += Math.Max(0, i.Size); if (sum > Win.Size(f) * 1100 + (1 << 20)) throw new DmException("The archive claims to hold far more than it can"); long free = Win.Free(inPlace ? root : target); if (free >= 0 && sum > free - (2L << 30)) throw new DmException("The archive needs " + (sum >> 30) + " GB and there is not enough room"); fs.Position = 0;
                using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Read, true, Oem()))
                {
                    if (z.Entries.Count != all.Count) throw new DmException("The archive is damaged"); int k = -1;
                    foreach (ZipArchiveEntry e in z.Entries)
                    {
                        k++; if (e.Name.Length == 0) continue; if (!Hold()) throw new Halt(); Item it = all[k];
                        try
                        {
                            if (it.Secret) throw new DmException("The archive has a password"); 
                            string to = Win.Join(dir, Inside(e.FullName)); room.Take(it.Size); Win.MakeDir(Win.Parent(to)); byte[] buf = w.Buf; uint crc = 0;
                            using (NewFile o = new NewFile(Fs.Tmp(to, ".dmtmp"), it.Size))
                            {
                                using (Stream s = e.Open()) { int n; while ((n = s.Read(buf, 0, buf.Length)) > 0) { if (Stop) throw new Halt(); if (o.Size + n > it.Size) break; crc = Fs.RtlComputeCrc32(crc, buf, n); o.Write(buf, n); Interlocked.Add(ref Bytes, n); } }
                                if (o.Size != it.Size || crc != it.Crc) throw new DmException("Damaged in the archive: " + e.FullName); o.Settle(to, buf);
                            }
                            Interlocked.Increment(ref Made);
                        }
                        catch (Halt) { throw; }
                        catch (Exception x) { if (x.Message.StartsWith(Win.Text(112), StringComparison.Ordinal)) throw; if (bad++ == 0) why = x.Message; if (bad <= 100) Log.Enqueue("error|" + p + ": " + x.Message); if (it.Secret) break; }   // the other files are still unpacked
                    }
                }
            }
            if (bad > 0) throw new DmException(bad + (bad == 1 ? " file" : " files") + " could not be unpacked. " + why);
        }
    }

    // Lists for Excel. Rows are written as they are read, so size does not matter. A sheet in Excel has at most 1,048,576 rows, so long lists continue in more sheets
    public sealed class Table : IDisposable
    {
        readonly string fmt; readonly string file, tmp; StreamWriter w; ZipArchive zip; long rows; int sheet; readonly string[] head; public const int Max = 1048575;
        public Table(string file, string fmt, string[] head) { this.file = file; this.fmt = fmt; this.head = head; tmp = file + ".tmp"; Directory.CreateDirectory(Path.GetDirectoryName(file)); if (fmt == "xlsx") zip = new ZipArchive(new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 20), ZipArchiveMode.Create); else { w = new StreamWriter(tmp, false, new UTF8Encoding(fmt == "csv"), 1 << 20); if (fmt == "json") w.Write("["); else w.Write(Line(head)); } }
        // Text for XML. Signs that XML cannot have are left out, and Excel takes at most 32,767 in a cell
        public static string X(string s)
        {
            if (s.Length > 32767) s = s.Substring(0, 32767); StringBuilder b = null;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i]; if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { if (b != null) b.Append(c).Append(s[i + 1]); i++; continue; }
                string r = c == '&' ? "&amp;" : (c == '<' ? "&lt;" : (c == '>' ? "&gt;" : (c < 32 && c != '\t' && c != '\n' && c != '\r' || c == '\uFFFE' || c == '\uFFFF' || char.IsSurrogate(c) ? "" : null))); if (r != null) { if (b == null) b = new StringBuilder(s, 0, i, s.Length + 16); b.Append(r); } else if (b != null) b.Append(c);
            }
            return b == null ? s : b.ToString();
        }
        static string J(string s) { StringBuilder b = new StringBuilder("\""); foreach (char c in s) if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 32) b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c); return b.Append('"').ToString(); }
        string Cell(string s) { s = s ?? ""; if (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '@' || s[0] == '\t' || (s[0] == '-' && s.Length > 1 && !char.IsDigit(s[1])))) s = "'" + s; return s.IndexOfAny(new char[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s; }   // text that looks like a formula is never run by Excel
        public string Line(string[] v)
        {
            StringBuilder b = new StringBuilder(); if (fmt == "json") { b.Append("{"); for (int i = 0; i < v.Length; i++) b.Append(i > 0 ? "," : "").Append(J(head[i])).Append(':').Append(J(v[i] ?? "")); return b.Append('}').ToString(); }
            if (fmt == "xlsx") { b.Append("<row>"); foreach (string s in v) b.Append("<c t=\"inlineStr\"><is><t xml:space=\"preserve\">").Append(X(s ?? "")).Append("</t></is></c>"); return b.Append("</row>").ToString(); }
            for (int i = 0; i < v.Length; i++) { if (i > 0) b.Append(';'); b.Append(Cell(v[i])); } return b.Append("\r\n").ToString();
        }
        public void Add(List<string> lines)
        {
            lock (this) foreach (string l in lines) { if (fmt == "xlsx" && (w == null || rows == Max)) { EndSheet(); sheet++; rows = 0; w = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet" + sheet + ".xml", CompressionLevel.Fastest).Open(), new UTF8Encoding(false), 1 << 16); w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>"); w.Write(Line(head)); } if (fmt == "json") w.Write(rows > 0 ? ",\r\n" : "\r\n"); w.Write(l); rows++; }
        }
        public void Row(params string[] v) { List<string> l = new List<string>(); l.Add(Line(v)); Add(l); }
        void EndSheet() { if (w != null) { w.Write("</sheetData></worksheet>"); w.Dispose(); w = null; } }
        void Part(string n, string x) { using (StreamWriter s = new StreamWriter(zip.CreateEntry(n).Open(), new UTF8Encoding(false))) s.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + x); }
        public void Finish()
        {
            if (fmt == "xlsx")
            {
                if (sheet == 0) { sheet = 1; w = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open(), new UTF8Encoding(false)); w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>" + Line(head)); } EndSheet(); string a = "", b = "", c = "";
                for (int i = 1; i <= sheet; i++) { a += "<Override PartName=\"/xl/worksheets/sheet" + i + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"; b += "<sheet name=\"List " + i + "\" sheetId=\"" + i + "\" r:id=\"r" + i + "\"/>"; c += "<Relationship Id=\"r" + i + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet" + i + ".xml\"/>"; }
                Part("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" + a + "</Types>");
                Part("_rels/.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"r1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>"); Part("xl/workbook.xml", "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>" + b + "</sheets></workbook>"); Part("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" + c + "</Relationships>"); zip.Dispose(); zip = null;
            }
            else { if (fmt == "json") w.Write("\r\n]"); w.Dispose(); w = null; } Win.Move(tmp, file, true);
        }
        public void Dispose() { if (w != null) { try { w.Dispose(); } catch (Exception) { } w = null; } if (zip != null) { try { zip.Dispose(); } catch (Exception) { } zip = null; } try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { } }
    }

    // Tags from many files to one list. per: file, study or patient. Values that the scan already has are used without reading the files again
    public sealed class ExportJob : FileJob
    {
        readonly string source; readonly List<Rec> files; readonly uint[] tags; readonly string file, fmt, per; public long RowCount, Read; readonly ConcurrentDictionary<string, byte> seen = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        // files: null = everything in the source folder
        public ExportJob(string source, List<Rec> files, uint[] tags, string file, string fmt, string per) { this.source = source; this.files = files; this.tags = tags; this.file = file; this.fmt = fmt; this.per = per; Title = "Reading tags"; }
        // Two private tags must not get the same heading
        string[] Heads() { List<string> o = new List<string>(); o.Add("File"); foreach (uint t in tags) { string n = Tags.Name(t); if (n.Length == 0 || (t >> 16 & 1) == 1 || (t & 0xFFFF) == 0 || o.Contains(n)) n = (Tags.Show(t) + " " + n).Trim(); o.Add(n); } return o.ToArray(); }
        protected override void Run()
        {
            int next = -1, max = Speed.Max; int[] at = tags.Select(delegate(uint t) { return Array.IndexOf(Meta.T, t); }).ToArray(); bool known = at.All(delegate(int x) { return x >= 0; }); if (files != null) Total = files.Count;
            using (Table tab = new Table(file, fmt, Heads())) using (Walk walk = files != null ? null : new Walk(source, delegate() { return Stop; }, delegate(int n) { Interlocked.Add(ref Total, n); })) using (Tuner tune = Speed.Tune(delegate() { return Interlocked.Read(ref Done); }))
            {
                All(max, delegate(int i)
                {
                    List<string> rows = new List<string>(); using (Tray w = new Tray()) while (Hold())
                    {
                        if (i >= tune.Target) { if (files != null ? Volatile.Read(ref next) >= files.Count : walk.Ended) break; Thread.Sleep(30); continue; }
                        if (files != null)
                        {
                            int from = Interlocked.Add(ref next, 64) - 63; if (from >= files.Count) break; int to = Math.Min(files.Count, from + 64); if (i == 0) Now = files[from].Dir;
                            for (int k = from; k < to; k++) { if (!Hold()) break; Rec r = files[k]; One(r, null, known, at, w.H, tab, rows); Interlocked.Increment(ref Done); }
                        }
                        else { Lot l; if (!walk.Next(out l)) break; if (i == 0) Now = l.Dir; foreach (string n in l.Names) { if (!Hold()) break; if (!n.EndsWith(".dmtmp", StringComparison.Ordinal) && !n.EndsWith(".dmnew", StringComparison.Ordinal)) One(null, Win.Join(l.Dir, n), false, at, w.H, tab, rows); Interlocked.Increment(ref Done); } }
                        if (rows.Count >= 500) { tab.Add(rows); rows.Clear(); }
                    }
                    tab.Add(rows);
                }); string x; if (walk != null) while (walk.Errors.TryDequeue(out x)) Fail(x, "The folder cannot be read"); if (Stop) return; tab.Finish();
            }
        }
        // False = this study or patient already has its row
        bool New(string study, string id, string name) { if (per == "file") return true; string k = per == "study" ? study : id + "|" + name; return k.Length < 2 || seen.TryAdd(k, 1); }
        void One(Rec r, string p, bool known, int[] at, Head h, Table tab, List<string> rows)
        {
            Meta m = r == null ? null : r.M; if (m != null && !New(m.Study, m.PatientId, m.Patient)) return; if (p == null) p = r.Path; string[] v = new string[tags.Length + 1]; v[0] = p;
            if (m != null && known) for (int j = 0; j < at.Length; j++) v[j + 1] = m.V[at[j]];
            else
            {
                Interlocked.Increment(ref Read); Kind k; string why; try { k = h.Load(p); why = h.Why; } catch (Exception e) { k = Kind.Damaged; h.Count = 0; why = e.Message; }
                if (h.Count == 0 || k == Kind.NotDicom) { if (k != Kind.NotDicom && k != Kind.Zip) Fail(p, why); if (m == null) return; for (int j = 0; j < at.Length; j++) v[j + 1] = at[j] >= 0 ? m.V[at[j]] : ""; }
                else { if (m == null && !New(h.Str(0x0020000D), h.Str(0x00100020), h.Str(0x00100010))) return; for (int j = 0; j < tags.Length; j++) v[j + 1] = h.Str(tags[j]); }
            }
            rows.Add(tab.Line(v)); Interlocked.Increment(ref RowCount);
        }
    }

    public sealed class TagRow : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged; void P(string n) { if (PropertyChanged != null) PropertyChanged(this, new System.ComponentModel.PropertyChangedEventArgs(n)); }
        public uint Tag; public string Number { get { return Tags.Show(Tag); } } public string Name { get; set; } public string Vr { get; set; } public string Old = ""; string v = ""; public bool Mixed { get; set; } public bool Locked { get; set; }
        public string Value { get { return v; } set { v = value ?? ""; Touched = true; P("Value"); P("Was"); P("Edited"); } } public bool Touched; public bool Edited { get { return Touched && (Mixed || v != Old); } } public string Was { get { return !Edited ? (Mixed ? "Different values" : "") : "Was " + (Mixed ? "different values" : (Old.Length == 0 ? "empty" : Old)); } } public void Start(string x) { Old = x; v = x; } public void Undo() { v = Mixed ? "" : Old; Touched = false; P("Value"); P("Was"); P("Edited"); }
        // The tags of some files in one list. Files with different values are marked
        public static List<TagRow> Read(IList<string> files, out string error)
        {
            error = ""; SortedDictionary<uint, TagRow> d = new SortedDictionary<uint, TagRow>(); Dictionary<uint, int> hits = new Dictionary<uint, int>(); Head h = new Head(); int n = 0;
            foreach (string f in files) { try { h.Load(f); } catch (Exception e) { error = e.Message; continue; } if (h.Count == 0) { error = h.Why; continue; } n++; for (int i = 0; i < h.Count; i++) { El e = h.E[i]; if ((e.Tag & 0xFFFF) == 0) continue; string vr = h.VrOf(i), s = e.Tag >> 16 == 0x7FE0 ? "(image)" : (vr == "SQ" ? "(list of tags)" : h.At(i)); TagRow r; if (!d.TryGetValue(e.Tag, out r)) { r = new TagRow(); r.Tag = e.Tag; r.Vr = vr; r.Name = Tags.Name(e.Tag); r.Locked = Tags.Locked(e.Tag, vr); r.Start(s); if (n > 1) r.Mixed = true; d[e.Tag] = r; } else if (r.Old != s) r.Mixed = true; int k; hits.TryGetValue(e.Tag, out k); hits[e.Tag] = k + 1; } }
            foreach (KeyValuePair<uint, int> k in hits) if (k.Value < n) d[k.Key].Mixed = true; foreach (TagRow r in d.Values) if (r.Mixed) { r.v = ""; } return d.Values.ToList();
        }
    }
}
