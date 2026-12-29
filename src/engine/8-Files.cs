namespace Dm
{
    // ---------------------------------------------------------------- the common list of files, with ticks
    // What the columns of a list say about a file. A page makes its own by inheriting. All of it is asked only for rows that are shown,
    // when the list is sorted or searched, and Kind once for every file when the list is made
    public class ListText
    {
        public virtual string Kind(Rec r) { return r.What; }            // the filter and its numbers come from this
        public virtual string Detail(Rec r) { return r.Why ?? ""; }
        public virtual string Extra(Rec r) { return ""; }
        public virtual long Count(Rec r) { return -1; }                 // -1 = not known
        public virtual bool Fixed(Rec r) { return false; }              // true: the row has no tick box
        public static string Date(long time) { if (time <= 0) return ""; try { return DateTime.FromFileTime(time).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); } catch (Exception) { return ""; } }
    }
    // The reason why a file cannot be used is the filter
    public sealed class ReasonText : ListText { public override string Kind(Rec r) { return Many.Reason(r.Why); } }
    // Some files under one heading. The heading can be opened, and its tick box ticks all of them
    public sealed class FileGroup { public string Title = "", Detail = "", Extra = "", Kind = ""; public object Tag; public int From, N; public long Bytes; public bool Open; }

    // One row: a file or a heading. Made when the window shows it, so millions of files cost nothing
    public sealed class PickRow : Row
    {
        readonly PickList l; internal readonly int Id; internal int At; internal PickRow(PickList l, int id, int at) { this.l = l; Id = id; At = at; }
        public bool IsGroup { get { return Id < 0; } } public bool InGroup { get { return Id >= 0 && l.Groups != null; } } public FileGroup Group { get { return l.Groups == null ? null : l.Groups[Id < 0 ? ~Id : l.GroupOf(Id)]; } } public Rec Rec { get { return Id < 0 ? null : l.Files[Id]; } }
        public bool? On { get { return l.IsOn(Id); } } public bool CanTick { get { return l.CanTick(Id) && !(l.Whole && Id >= 0); } } public bool Open { get { return Id < 0 && Group.Open; } }
        public string Name { get { return Id < 0 ? Group.Title : Rec.Name; } } public string Path { get { return Id < 0 ? Group.Title : Rec.Path; } }
        // The folder inside the scanned folder. The whole path when the file is somewhere else
        public string Folder { get { if (Id < 0) return ""; string d = Win.Join(Rec.Dir, ""); return Win.Inside(d, l.Root) ? d.Substring(Math.Min(d.Length, Win.Join(l.Root, "").Length)) : d; } }
        public string SizeText { get { return Many.Size(Id < 0 ? Group.Bytes : Rec.Size); } } public string Kind { get { return Id < 0 ? Group.Kind : l.Text.Kind(Rec); } } public string Detail { get { return Id < 0 ? Group.Detail : l.Text.Detail(Rec); } } public string Extra { get { return Id < 0 ? Group.Extra : l.Text.Extra(Rec); } }
        public string CountText { get { long n = Id < 0 ? Group.N : l.Text.Count(Rec); return n < 0 ? "" : n.ToString("N0", CultureInfo.InvariantCulture); } } public string DateText { get { return Id < 0 ? "" : ListText.Date(Rec.Time); } }
        internal void Tell() { P("On"); } internal void TellAll() { P(""); }
        public override bool Equals(object o) { PickRow x = o as PickRow; return x != null && x.l == l && x.Id == Id; } public override int GetHashCode() { return Id; }
    }

    // The rows that are shown now, for DataGrid.ItemsSource. A new one is made when the list is filtered, sorted or a heading is opened
    public sealed class PickRows : System.Collections.IList
    {
        internal readonly PickList L; internal readonly int[] Ids; internal PickRows(PickList l, int[] ids) { L = l; Ids = ids; }
        public int Count { get { return Ids.Length; } } public object this[int i] { get { return L.RowAt(Ids[i], i); } set { throw new NotSupportedException(); } }
        public int IndexOf(object o) { PickRow x = o as PickRow; if (x == null) return -1; return x.At < Ids.Length && Ids[x.At] == x.Id ? x.At : Array.IndexOf(Ids, x.Id); } public bool Contains(object o) { return IndexOf(o) >= 0; }
        public System.Collections.IEnumerator GetEnumerator() { for (int i = 0; i < Ids.Length; i++) yield return this[i]; } public bool IsReadOnly { get { return true; } } public bool IsFixedSize { get { return true; } } public bool IsSynchronized { get { return false; } } public object SyncRoot { get { return this; } }
        public int Add(object o) { throw new NotSupportedException(); } public void Clear() { throw new NotSupportedException(); } public void Insert(int i, object o) { throw new NotSupportedException(); } public void Remove(object o) { throw new NotSupportedException(); } public void RemoveAt(int i) { throw new NotSupportedException(); } public void CopyTo(Array a, int at) { for (int i = 0; i < Ids.Length; i++) a.SetValue(this[i], at + i); }
    }

    // Files with ticks, search, filter and sorting. One bit per file for the tick, so a million files are no problem.
    // Ticks belong to the file and not to the row: they stay when the list is filtered, searched or sorted.
    // Make it in a job (it asks for the kind of every file). Set, Range and the like are called by the window and are quick
    public sealed class PickList
    {
        public readonly List<Rec> Files; public readonly string Root; public readonly ListText Text; public readonly List<FileGroup> Groups; public readonly List<string> Kinds = new List<string>(); public readonly List<long> KindN = new List<long>();
        readonly ushort[] kind; readonly int[] owner; readonly ulong[] on, hold; ulong[] hit; int[] order; int anchor = -1; bool anchorOn; readonly List<WeakReference> live = new List<WeakReference>();
        public PickRows Rows { get; private set; } public int Ticked { get; private set; } public long TickedBytes { get; private set; } public int CanTickN { get; private set; } public string Query = "", KindNow = "", Column = ""; public bool Down; public Action Changed; public bool Whole;   // Changed: a tick was changed. Whole: only headings have a tick box, and the files follow
        public PickList(List<Rec> files, string root, ListText text) : this(files, root, text, null) { }
        // groups: the files of each one follow each other in files (From, N)
        public PickList(List<Rec> files, string root, ListText text, List<FileGroup> groups)
        {
            Files = files; Root = root; Text = text ?? new ListText(); Groups = groups; int n = files.Count; kind = new ushort[n]; on = new ulong[(n + 63) / 64]; hold = new ulong[on.Length]; Dictionary<string, int> by = new Dictionary<string, int>(StringComparer.Ordinal);
            if (groups != null) { owner = new int[n]; for (int g = 0; g < groups.Count; g++) { FileGroup x = groups[g]; x.Bytes = 0; for (int i = x.From; i < x.From + x.N; i++) { owner[i] = g; x.Bytes += files[i].Size; } } }
            for (int i = 0; i < n; i++) { string k = groups != null && groups[owner[i]].Kind.Length > 0 ? groups[owner[i]].Kind : Text.Kind(files[i]) ?? ""; int at; if (!by.TryGetValue(k, out at)) { if (Kinds.Count == 65535) at = 0; else { by[k] = at = Kinds.Count; Kinds.Add(k); KindN.Add(0); } } kind[i] = (ushort)at; KindN[at]++; if (Text.Fixed(files[i])) hold[i >> 6] |= 1UL << i; else CanTickN++; }
            Show(Find("", "", "", false));
        }
        static bool Bit(ulong[] b, int i) { return (b[i >> 6] >> i & 1) != 0; }
        internal int GroupOf(int i) { return owner[i]; }
        internal PickRow RowAt(int id, int at) { PickRow r = new PickRow(this, id, at); if (live.Count > 600) live.RemoveAll(delegate(WeakReference w) { return !w.IsAlive; }); live.Add(new WeakReference(r)); return r; }
        void Tell(bool all) { foreach (WeakReference w in live.ToArray()) { PickRow r = w.Target as PickRow; if (r != null) { if (all) r.TellAll(); else r.Tell(); } } if (Changed != null) Changed(); }
        // The texts of the rows that are shown have changed, for example a status
        public void Refresh() { foreach (WeakReference w in live.ToArray()) { PickRow r = w.Target as PickRow; if (r != null) r.TellAll(); } }
        // May the tick be changed or shown? Only files that the filter lets through count for a heading
        internal bool CanTick(int id) { if (id >= 0) return !Bit(hold, id); FileGroup g = Groups[~id]; for (int i = g.From; i < g.From + g.N; i++) if (!Bit(hold, i)) return true; return false; }
        internal bool? IsOn(int id) { if (id >= 0) return Bit(on, id); FileGroup g = Groups[~id]; int a = 0, n = 0; for (int i = g.From; i < g.From + g.N; i++) if (Bit(hit, i) && !Bit(hold, i)) { n++; if (Bit(on, i)) a++; if (a > 0 && a < n) return null; } return a > 0; }
        void Put(int i, bool v) { if (Bit(hold, i) || Bit(on, i) == v) return; on[i >> 6] ^= 1UL << i; Ticked += v ? 1 : -1; TickedBytes += v ? Files[i].Size : -Files[i].Size; }
        void PutRow(int id, bool v) { if (id >= 0 && Whole) id = ~owner[id]; if (id >= 0) { Put(id, v); return; } FileGroup g = Groups[~id]; for (int i = g.From; i < g.From + g.N; i++) if (Bit(hit, i)) Put(i, v); }
        // ---- ticks. at: the number of the row that is shown
        public void Toggle(int at) { if (at < 0 || at >= Rows.Count) return; int id = Rows.Ids[at]; if (id >= 0 && Whole) id = ~owner[id]; if (!CanTick(id)) return; bool v = IsOn(id) != true; PutRow(id, v); anchor = at; anchorOn = v; Tell(false); }
        // From the last row that was changed to this one, like Shift and click
        public void Range(int at) { if (anchor < 0 || anchor >= Rows.Count) { Toggle(at); return; } int a = Math.Min(anchor, at), b = Math.Min(Rows.Count - 1, Math.Max(anchor, at)); for (int i = a; i <= b; i++) PutRow(Rows.Ids[i], anchorOn); Tell(false); }
        // All that the search and the filter let through, also in headings that are closed
        public void All(bool v) { for (int i = 0; i < Files.Count; i++) if (Bit(hit, i)) Put(i, v); Tell(false); }
        public void Tick(Predicate<Rec> which, bool v) { for (int i = 0; i < Files.Count; i++) if (which(Files[i])) Put(i, v); Tell(false); }
        // Files that get or lose their tick box, for example when another copy is kept
        public void Hold(Rec r, bool v) { int i = Files.IndexOf(r); if (i >= 0) HoldAt(i, v); Tell(true); }
        public void HoldAt(int i, bool v) { if (v) Put(i, false); if (Bit(hold, i) == v) return; hold[i >> 6] ^= 1UL << i; CanTickN += v ? -1 : 1; }
        public void Told() { Tell(true); }
        // For the box in the heading of the list: true = all that are shown are ticked, null = some
        public bool? AllOn { get { int a = 0, n = 0; for (int w = 0; w < on.Length; w++) { ulong h = hit[w] & ~hold[w]; if (h == 0) continue; ulong x = h & on[w]; if (x != 0) a++; if (x != h) n++; if (a > 0 && n > 0) return null; } return a > 0; } }
        public bool IsTicked(Rec r) { int i = Files.IndexOf(r); return i >= 0 && Bit(on, i); } public bool TickedAt(int i) { return Bit(on, i); }
        public List<Rec> Chosen() { List<Rec> l = new List<Rec>(Ticked); for (int i = 0; i < Files.Count; i++) if (Bit(on, i)) l.Add(Files[i]); return l; }
        public Rec First() { for (int i = 0; i < Files.Count; i++) if (Bit(on, i)) return Files[i]; return null; }
        public List<FileGroup> ChosenGroups() { List<FileGroup> l = new List<FileGroup>(); foreach (FileGroup g in Groups) for (int i = g.From; i < g.From + g.N; i++) if (Bit(on, i)) { l.Add(g); break; } return l; }
        public HashSet<Rec> Set() { return new HashSet<Rec>(Chosen()); }
        // "12 of 86 ticked, 141 KB"
        public string Summary { get { if (Whole) return ChosenGroups().Count.ToString("N0", CultureInfo.InvariantCulture) + " of " + Groups.Count.ToString("N0", CultureInfo.InvariantCulture) + " ticked"; return Ticked.ToString("N0", CultureInfo.InvariantCulture) + " of " + CanTickN.ToString("N0", CultureInfo.InvariantCulture) + " ticked" + (Ticked > 0 ? ", " + Many.Size(TickedBytes) : ""); } }
        // ---- what is shown
        internal sealed class View { public string Q, Kind, Col; public bool Down; public ulong[] Hit; public int[] Order; public int N; }
        IComparer<int> By(string col, bool group)
        {
            Func<int, long> num = null; Func<int, string> txt = null;
            if (group) { if (col == "Size") num = delegate(int g) { return Groups[g].Bytes; }; else if (col == "Count") num = delegate(int g) { return Groups[g].N; }; else if (col == "Kind") txt = delegate(int g) { return Groups[g].Kind; }; else if (col == "Detail") txt = delegate(int g) { return Groups[g].Detail; }; else if (col == "Extra") txt = delegate(int g) { return Groups[g].Extra; }; else txt = delegate(int g) { return Groups[g].Title; }; }
            else if (col == "Size") num = delegate(int i) { return Files[i].Size; }; else if (col == "Date") num = delegate(int i) { return Files[i].Time; }; else if (col == "Count") num = delegate(int i) { return Text.Count(Files[i]); }; else if (col == "Kind") txt = delegate(int i) { return Text.Kind(Files[i]); }; else if (col == "Detail") txt = delegate(int i) { return Text.Detail(Files[i]); }; else if (col == "Extra") txt = delegate(int i) { return Text.Extra(Files[i]); }; else txt = delegate(int i) { return Files[i].Path; };
            return new Keys(num, txt, group ? Groups.Count : Files.Count);
        }
        // The value of every row is asked once and not at every comparison
        sealed class Keys : IComparer<int> { readonly long[] n; readonly string[] s; public Keys(Func<int, long> num, Func<int, string> txt, int c) { if (num != null) { n = new long[c]; for (int i = 0; i < c; i++) n[i] = num(i); } else { s = new string[c]; for (int i = 0; i < c; i++) s[i] = txt(i) ?? ""; } } public int Compare(int a, int b) { int c = n != null ? n[a].CompareTo(n[b]) : string.Compare(s[a], s[b], StringComparison.OrdinalIgnoreCase); return c != 0 ? c : a.CompareTo(b); } }
        // Slow for long lists, so ViewJob does it in the background. Changes nothing
        internal View Find(string q, string kindNow, string col, bool down)
        {
            View v = new View(); v.Q = q; v.Kind = kindNow; v.Col = col; v.Down = down; v.Hit = new ulong[on.Length]; int k = kindNow.Length == 0 ? -1 : Kinds.IndexOf(kindNow); List<int> o = new List<int>(); bool[] whole = null;
            if (Groups != null && q.Length > 0) { whole = new bool[Groups.Count]; for (int g = 0; g < whole.Length; g++) whole[g] = Groups[g].Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || Groups[g].Detail.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || Groups[g].Extra.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0; }
            for (int i = 0; i < Files.Count; i++) { if (kindNow.Length > 0 && kind[i] != k) continue; if (q.Length > 0 && !(whole != null && whole[owner[i]]) && Files[i].Path.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && Text.Detail(Files[i]).IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue; v.Hit[i >> 6] |= 1UL << i; v.N++; if (Groups == null) o.Add(i); else if (o.Count == 0 || o[o.Count - 1] != owner[i]) o.Add(owner[i]); }
            v.Order = o.ToArray(); if (col.Length > 0) { Array.Sort(v.Order, By(col, Groups != null)); if (down) Array.Reverse(v.Order); } return v;
        }
        internal void Show(View v) { hit = v.Hit; order = v.Order; Query = v.Q; KindNow = v.Kind; Column = v.Col; Down = v.Down; ShownFiles = v.N; anchor = -1; Fold(); }
        public int ShownFiles { get; private set; }
        void Fold() { if (Groups == null) { Rows = new PickRows(this, order); return; } List<int> o = new List<int>(order.Length); foreach (int g in order) { o.Add(~g); FileGroup x = Groups[g]; if (x.Open) for (int i = x.From; i < x.From + x.N; i++) if (Bit(hit, i)) o.Add(i); } Rows = new PickRows(this, o.ToArray()); }
        // Opens or closes a heading. Rows is new afterwards
        public void Open(FileGroup g, bool v) { if (g.Open == v) return; g.Open = v; anchor = -1; Fold(); }
    }
    // Searches, filters and sorts a list in the background. Then Use shows it
    public sealed class ViewJob : Job
    {
        readonly PickList l; readonly string q, kind, col; readonly bool down; PickList.View v; public ViewJob(PickList l, string q, string kind, string col, bool down) { this.l = l; this.q = (q ?? "").Trim(); this.kind = kind ?? ""; this.col = col ?? ""; this.down = down; Title = "Sorting"; } protected override void Run() { v = l.Find(q, kind, col, down); }
        public PickList List { get { return l; } } public PickRows Use() { l.Show(v); return l.Rows; }
    }
    // Makes a list in the background: the files of one kind from the scan (see Catalog.Where), or the files that find gives
    public sealed class ListFiles : Job
    {
        readonly Func<List<Rec>> find; readonly string root; readonly ListText text; readonly bool all; public PickList List; public ListFiles(Catalog c, string what, ListText text, bool ticked) : this(delegate() { return c.Where(what); }, c.Root, text, ticked) { }
        public ListFiles(Func<List<Rec>> find, string root, ListText text, bool ticked) { this.find = find; this.root = root; this.text = text; all = ticked; Title = "Finding files"; } protected override void Run() { PickList l = new PickList(find(), root, text); if (all) l.All(true); List = l; }
    }
}
