namespace Dm
{
    // The mark that the program is running, with what it does. It is taken away when the program is closed. When it is still there afterwards the program ended without being closed.
    // When Windows signs out or shuts down the mark gets another name, because that is not a crash
    public static class Life
    {
        delegate IntPtr Proc(IntPtr w, uint m, IntPtr a, IntPtr b);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr Set64(IntPtr w, int i, Proc p); [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern IntPtr Set32(IntPtr w, int i, Proc p); [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CallWindowProcW(IntPtr old, IntPtr w, uint m, IntPtr a, IntPtr b);
        static readonly object gate = new object(); static string file = "", ended = ""; static bool over; static IntPtr old; static Proc keep; static string last = "";
        public static void Begin(string mark, string signedOut) { lock (gate) { file = mark; ended = signedOut; over = false; last = ""; } }
        public static string Say(string text) { lock (gate) { if (over || file.Length == 0 || text == last) return ""; try { Saver.Write(file, text); last = text; return ""; } catch (Exception e) { return e.Message; } } }
        public static void Clear() { lock (gate) { over = true; if (file.Length > 0) Gone(file); } }
        static void Gone(string f) { foreach (string s in new string[] { "", ".bak", ".tmp" }) try { File.Delete(f + s); } catch (Exception) { } }
        public static void SignOut() { lock (gate) { if (over || file.Length == 0) return; over = true; try { File.Delete(ended); File.Move(file, ended); } catch (Exception) { } Gone(file); } }
        // Windows says to the window itself that the session ends
        public static void Follow(IntPtr window) { if (keep != null || window == IntPtr.Zero) return; keep = delegate(IntPtr w, uint m, IntPtr a, IntPtr b) { if (m == 0x16 && a != IntPtr.Zero) SignOut(); return CallWindowProcW(old, w, m, a, b); }; old = IntPtr.Size == 8 ? Set64(window, -4, keep) : Set32(window, -4, keep); }
    }
}
