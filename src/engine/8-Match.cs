namespace Dm
{
    // How alike two names must be. Level: 0 strict, 1 normal, 2 generous. Rings: a ring or dots over a letter may be left out. Fixed: clinic names that are used by AE titles or corrections, they are never replaced by a better spelled one
    public sealed class MatchRule
    {
        public int Level = 1; public bool Rings = true, Short = true, Typos = true; public readonly HashSet<string> Fixed = new HashSet<string>(StringComparer.Ordinal);
        internal double From { get { return Level == 0 ? 0.92 : (Level == 1 ? 0.78 : 0.6); } }
    }

    // A clinic name that was found in the files. How: Linked = by itself or its own clinic, Chosen = by the user, Suggestion = looks like Clinic but is not linked, Apart = the user has said that it is not linked, "" = no name in the files and no clinic
    public sealed class NameRow : Row
    {
        string clinic = "", how = "", why = "", like = "", likeWhy = ""; int files; bool on, sure, pick, main; internal bool Touched; internal Phrase Words; internal double Near; internal Action<NameRow> Ticked;
        public string Name { get; set; } public string Shown { get { return Name.Length == 0 ? "(no name in the files)" : Splits.Text(Name); } } internal string Own { get { return Splits.Text(Name).Trim(); } } public bool Part { get { return Splits.IsPart(Name); } }
        // How sure the clue is: 0 = none, 3 or more = strong
        public int Clue { get; internal set; } public int Files { get { return files; } set { if (files != value) { files = value; P("Files"); } } }
        public string Clinic { get { return clinic; } set { value = (value ?? "").Trim(); if (value == clinic && how == "Chosen") return; clinic = value; how = value.Length > 0 ? "Chosen" : ""; on = false; All(); C("Clinic"); } }
        public string How { get { return how; } } public void Set(string c, string h) { if (c == clinic && h == how) return; clinic = c; how = h; All(); P("Clinic"); }
        void All() { P("How"); P("State"); P("Kind"); P("On"); }
        // What differs from the name of the clinic, and if that is certain enough to be ticked from the beginning
        public string Why { get { return why; } } public bool Sure { get { return sure; } }
        internal void Found(string w, bool s) { why = w; sure = s; if (!Touched) on = s && how == "Suggestion"; P("State"); P("Kind"); P("On"); }
        // The same name again with a new answer. A tick that the user has changed stays as long as the suggestion is the same
        internal void Take(NameRow r) { bool same = how == r.how && clinic == r.clinic; if (!same) Touched = false; Set(r.clinic, r.how); Found(r.why, r.sure); if (how != "Suggestion" && !same) { on = false; P("On"); } }
        public bool On { get { return on; } set { if (on == value) return; on = value; Touched = true; P("On"); if (Ticked != null) Ticked(this); } }
        public bool Pick { get { return pick; } set { if (pick == value) return; pick = value; P("Pick"); if (Ticked != null) Ticked(this); } }
        internal void Clear() { on = false; Touched = false; pick = false; P("On"); P("Pick"); }
        public bool Main { get { return main; } internal set { if (main == value) return; main = value; P("Main"); P("State"); P("Kind"); } }
        public string State { get { return how == "Suggestion" ? (why.Length > 0 ? why : "Alike") : (main ? "Main name" : "Linked"); } }
        public string Kind { get { return how == "Suggestion" ? (sure ? "sure" : "unsure") : (main ? "main" : "linked"); } }
        // Among those that are not matched: the clinic it may belong to and why
        public string Like { get { return like; } } public string LikeWhy { get { return likeWhy; } } internal void SetLike(string c, string w) { if (c == like && w == likeWhy) return; like = c; likeWhy = w; P("Like"); P("LikeWhy"); }
    }

    // One word of a name
    sealed class Word
    {
        public string T, F; public bool Common, Number, Form, Chain; public ulong Has; public HashSet<Word> With; public readonly List<Main> In = new List<Main>(); public List<Word> Near; public int Round;
        // The words that tell which clinic it is
        public bool Key { get { return !Common && !Number && !Form && !Chain; } } public double Weight { get { return Form ? 0 : (Key && T.Length > 1 ? 3 : 1); } } public double Alone { get { return Form ? 0 : (Chain ? 0.25 : Weight); } }
    }
    // A name in words
    sealed class Phrase { public string Name, Low, Flat, Fold, Mark; public Word[] W; public int Letters; public bool HasKey; }
    // Something names can look like: a clinic that is known, or the first name of its kind
    sealed class Main { public Phrase P; public string Clinic; public NameRow Root; public int Round; public bool Gone; public readonly List<NameRow> In = new List<NameRow>(); }

    // Compares names word by word. A place or another word of its own counts three times as much as words like clinic, so two clinics in different places are not taken for the same one
    public sealed class Likeness
    {
        readonly Dictionary<string, Word> words = new Dictionary<string, Word>(StringComparer.Ordinal); List<Word>[] byLength; Word[] sorted; string[] sortedF; int[] d0 = new int[80], d1 = new int[80], d2 = new int[80];
        static readonly System.Text.RegularExpressions.Regex common = new System.Text.RegularExpressions.Regex("^((region|reg|sma|hus|stor)*djurs?(klin\\w*|kl|sj|sjh|sju\\w*|vard\\w*|mott\\w*|dokt\\w*|halso\\w*|vet\\w*|prakt\\w*|spec\\w*|amb\\w*|hosp\\w*)?|hast(en|ar|s)?(klin\\w*|kl|sj|sju\\w*|vard\\w*|mott\\w*)?|vets?|veter\\w*|vet(klin|mott|prakt|hosp|sta)\\w*|klin|klinik\\w*|kl|clin|clinic\\w*|mott|mottag\\w*|sjukhus\\w*|hosp\\w*|animals?|pets?|equine|small|large|practice|centre|center|centrum|region\\w*|reg|distrikt\\w*|rontgen\\w*|xray|radiolog\\w*|department|dept|avd|avdelning\\w*|and|och|the|of|i|vid|at|for|group|gruppen|services?|care|surgery|referrals?)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        static readonly HashSet<string> forms = new HashSet<string>(StringComparer.Ordinal) { "ab", "hb", "kb", "inc", "ltd", "llc", "as", "oy", "aps", "gmbh" };
        internal static string Fold(string s) { StringBuilder b = new StringBuilder(); foreach (char c in s.ToLowerInvariant().Normalize(NormalizationForm.FormD)) if (char.IsLetterOrDigit(c)) b.Append(c == '\u00f8' ? 'o' : (c == '\u00e6' ? 'a' : c)); return b.ToString(); }
        static ulong Has(string s) { ulong m = 0; foreach (char c in s) m |= 1UL << (c < 128 ? c & 63 : (c * 31) & 63); return m; }
        static int Bits(ulong v) { int n = 0; while (v != 0) { v &= v - 1; n++; } return n; }
        Word Of(string t, bool number) { Word w; if (words.TryGetValue(t, out w)) return w; w = new Word(); w.T = t; w.F = Fold(t); w.Number = number; if (!number) { w.Form = forms.Contains(t); w.Common = !w.Form && common.IsMatch(w.F); } w.Has = Has(w.F); return words[t] = w; }
        internal Phrase Split(string name)
        {
            Phrase p = new Phrase(); p.Name = name; string s = name.Normalize(NormalizationForm.FormC).ToLowerInvariant(); p.Low = Names.Strict(name); p.Mark = Names.Mark(name); p.Fold = Fold(name); List<Word> l = new List<Word>(); StringBuilder flat = new StringBuilder();
            for (int i = 0; i < s.Length; )
            {
                if (!char.IsLetterOrDigit(s[i])) { i++; continue; } bool n = char.IsDigit(s[i]); int j = i; while (j < s.Length && char.IsLetterOrDigit(s[j]) && char.IsDigit(s[j]) == n) j++; string t = s.Substring(i, j - i); flat.Append(t); if (!n) p.Letters += t.Length; else { t = t.TrimStart('0'); if (t.Length == 0) t = "0"; } l.Add(Of(t, n)); i = j;
            }
            p.Flat = flat.ToString(); p.W = l.ToArray(); return p;
        }
        // A word that stands together with many different words of their own is the name of a chain or a large town and says little
        internal void Learn(IEnumerable<Phrase> all)
        {
            foreach (Phrase p in all) foreach (Word a in p.W) { if (a.Common || a.Number || a.Form || a.T.Length < 2) continue; if (a.With == null) a.With = new HashSet<Word>(); if (a.With.Count < 6) foreach (Word b in p.W) if (b != a && !b.Common && !b.Number && !b.Form && b.T.Length > 2 && Typos(a.F, b.F) > 2) a.With.Add(b); }
            // A misspelled word like clinic is still such a word, and not the name of a place
            List<Word> usual = words.Values.Where(delegate(Word w) { return w.Common && w.F.Length >= 6; }).ToList(); foreach (Word w in words.Values) if (!w.Common && !w.Number && !w.Form && w.F.Length >= 6) foreach (Word x in usual) { int few = Math.Max(w.F.Length, x.F.Length) < 9 ? 1 : 2; if (Math.Abs(x.F.Length - w.F.Length) <= few && Bits(x.Has ^ w.Has) <= 2 * few && Typos(w.F, x.F) <= few) { w.Common = true; break; } }
            foreach (Word w in words.Values) { w.Chain = w.With != null && w.With.Count >= 6; w.With = null; } foreach (Phrase p in all) p.HasKey = p.W.Any(delegate(Word w) { return w.Key; });
            List<Word> k = words.Values.Where(delegate(Word w) { return w.Key; }).OrderBy(delegate(Word w) { return w.F; }, StringComparer.Ordinal).ToList(); sorted = k.ToArray(); sortedF = k.Select(delegate(Word w) { return w.F; }).ToArray(); int most = 0; foreach (Word w in k) most = Math.Max(most, w.F.Length); byLength = new List<Word>[most + 3]; for (int i = 0; i < byLength.Length; i++) byLength[i] = new List<Word>(); foreach (Word w in k) byLength[w.F.Length].Add(w);
        }
        // Words that can mean the same as this one
        internal List<Word> Near(Word w, MatchRule r)
        {
            if (w.Near != null) return w.Near; List<Word> l = new List<Word>(); int n = w.F.Length, at = Array.BinarySearch(sortedF, w.F, StringComparer.Ordinal); if (at < 0) at = ~at; else while (at > 0 && sortedF[at - 1] == w.F) at--;
            for (int i = at; i < sorted.Length && (sortedF[i] == w.F || (r.Short && n >= 4 && sortedF[i].StartsWith(w.F, StringComparison.Ordinal))); i++) l.Add(sorted[i]);
            if (r.Short) for (int k = 4; k < n; k++) { string x = w.F.Substring(0, k); int i = Array.BinarySearch(sortedF, x, StringComparer.Ordinal); if (i < 0) continue; while (i > 0 && sortedF[i - 1] == x) i--; for (; i < sorted.Length && sortedF[i] == x; i++) l.Add(sorted[i]); }
            if (r.Typos && n >= 4) for (int k = Math.Max(4, n - 2); k <= n + 2 && k < byLength.Length; k++) { int most = Allowed(Math.Max(k, n)); if (Math.Abs(k - n) > most) continue; foreach (Word x in byLength[k]) if (x.F != w.F && Bits(x.Has ^ w.Has) <= 2 * most && Typos(w.F, x.F) <= most) l.Add(x); }
            return w.Near = l;
        }
        static int Allowed(int length) { return length < 5 ? 0 : (length < 8 ? 1 : 2); }
        // Letters that are wrong. Two that have changed places count as one. Stops at 3
        int Typos(string a, string b)
        {
            int n = b.Length; if (Math.Abs(a.Length - n) > 2) return 3; if (d0.Length <= n) { d0 = new int[n + 40]; d1 = new int[n + 40]; d2 = new int[n + 40]; } for (int j = 0; j <= n; j++) d1[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                d2[0] = i; int low = i; for (int j = 1; j <= n; j++) { int v = Math.Min(Math.Min(d1[j], d2[j - 1]) + 1, d1[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1)); if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, d0[j - 2] + 1); d2[j] = v; if (v < low) low = v; }
                if (low > 2) return 3; int[] t = d0; d0 = d1; d1 = d2; d2 = t;
            }
            return Math.Min(3, d1[n]);
        }
        // Known short forms. The first is written for the second, also at the end of a longer word such as djurkl
        static readonly string[] forms2 = { "kl", "klinik", "klin", "klinik", "clin", "clinic", "sj", "sjukhus", "sjh", "sjukhus", "sjukh", "sjukhus", "mott", "mottagning", "hosp", "hospital", "vet", "veterin\u00e4r", "vet", "veterinary", "avd", "avdelning", "dept", "department" };
        static bool Known(string a, string b) { if (a.Length > b.Length) { string t = a; a = b; b = t; } for (int i = 0; i < forms2.Length; i += 2) { string s = forms2[i], f = forms2[i + 1]; if (a.EndsWith(s, StringComparison.Ordinal) && b.EndsWith(f, StringComparison.Ordinal) && a.Length - s.Length == b.Length - f.Length && string.CompareOrdinal(a, 0, b, 0, a.Length - s.Length) == 0) return true; } return false; }
        // A sign that may stand for a letter that was lost, such as ? in H?lsta, which is one of two places
        static bool Odd(string s) { foreach (char c in s) if (!char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c) && !char.IsHighSurrogate(c) && char.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && ".,;:-/&+()[]'\"\u2019\u00b4`\u2013".IndexOf(c) < 0) return true; return false; }
        // The only thing that is ticked from the beginning: the same name in another writing. Capitals, spaces, signs, the order of the words and known short forms may differ, nothing else.
        // Solberg and Solberga, Lindesberg and Lindsberg, or two names where one has another word, can be two clinics however alike they are
        internal static bool Certain(Phrase a, Phrase b, MatchRule r)
        {
            if (a.Mark != b.Mark || a.Letters <= 2 || b.Letters <= 2) return false; if (a.Low == b.Low) return true; if (Odd(a.Name) || Odd(b.Name)) return false; if (a.Flat == b.Flat) return true; if (a.W.Length != b.W.Length) return false;
            bool[] used = new bool[b.W.Length]; List<Word> left = new List<Word>(); foreach (Word x in a.W) { int k = -1; for (int j = 0; j < used.Length && k < 0; j++) if (!used[j] && b.W[j].Number == x.Number && b.W[j].T == x.T) k = j; if (k < 0) left.Add(x); else used[k] = true; }
            if (left.Count > 0 && !r.Short) return false; foreach (Word x in left) { int k = -1; for (int j = 0; j < used.Length && k < 0; j++) if (!used[j] && x.Common && b.W[j].Common && Known(x.T, b.W[j].T)) k = j; if (k < 0) return false; used[k] = true; } return true;
        }
        const int Ring = 1, Shorter = 2, Typo = 4, Weak = 8;   // Weak: another place, perhaps
        double Pair(Word x, Word y, MatchRule r, out int how)
        {
            how = 0; if (x == y) return 1; if (x.Number || y.Number || x.Form || y.Form) return 0; if (x.F == y.F) { how = Ring; return r.Rings ? 1 : 0; }
            string a = r.Rings ? x.F : x.T, b = r.Rings ? y.F : y.T; int n = Math.Min(a.Length, b.Length), m = Math.Max(a.Length, b.Length);
            if (r.Short && x.Common == y.Common && n >= (x.Common ? 2 : 4) && string.CompareOrdinal(a, 0, b, 0, n) == 0) { how = Shorter | (x.Common || n >= 6 ? 0 : Weak); return x.Common ? 0.98 : 0.96; }
            if (!r.Typos || n < 4) return 0; int most = Allowed(m), k = Typos(a, b); if (k > most) return 0; how = Typo; if (!x.Common && !y.Common) { how |= Weak; } return 1 - 0.05 * k;
        }
        // From 0 to 1. why: what differs. sure: see Certain. Names with different numbers or another lone last letter are never alike
        internal double Score(Phrase a, Phrase b, MatchRule r, out string why, out bool sure)
        {
            why = ""; sure = false; if (a.Mark != b.Mark || a.W.Length == 0 || b.W.Length == 0) return 0; bool same0 = Certain(a, b, r); if (a.Low == b.Low) { sure = true; why = a.Name == b.Name ? "" : (a.Name.ToLowerInvariant() == b.Name.ToLowerInvariant() ? "Capitals" : "Spaces"); return 1; }
            if (a.Fold == b.Fold) { bool ring = a.Flat != b.Flat; if (ring && !r.Rings) return 0; why = ring ? "\u00e5 \u00e4 \u00f6" : (a.W.Length != b.W.Length ? "Spaces" : "Punctuation"); sure = same0; return 0.98; }
            Word[] A = a.W, B = b.W; int[] to = new int[A.Length]; bool[] used = new bool[B.Length]; double hit = 0, all = 0; int kinds = 0, pairs = 0; bool key = false, same = true;
            for (int i = 0; i < A.Length; i++) { to[i] = -1; for (int j = 0; j < B.Length; j++) if (!used[j] && A[i] == B[j]) { used[j] = true; to[i] = j; break; } if (to[i] < 0) continue; double w = 2 * A[i].Weight; hit += w; all += w; if (w > 0) pairs++; if (A[i].Key && A[i].T.Length > 1) key = true; }
            for (int i = 0; i < A.Length; i++)
            {
                if (to[i] >= 0) continue; double top = 0; int at = -1, how = 0; for (int j = 0; j < B.Length; j++) { if (used[j]) continue; int h; double v = Pair(A[i], B[j], r, out h); if (v > top) { top = v; at = j; how = h; } } if (at < 0) continue;
                used[at] = true; to[i] = at; double w = 2 * Math.Min(A[i].Weight, B[at].Weight); hit += top * w; all += w; kinds |= how; pairs++; same = false; if (A[i].Key && B[at].Key) key = true;
            }
            bool restA = false, restB = false, keyLeft = false; for (int i = 0; i < A.Length; i++) if (to[i] < 0 && !A[i].Form) { restA = true; all += A[i].Alone; keyLeft |= A[i].Key; } for (int j = 0; j < B.Length; j++) if (!used[j] && !B[j].Form) { restB = true; all += B[j].Alone; keyLeft |= B[j].Key; }
            if (all == 0) return 0; double s = hit / all; if (same && !restA && !restB) { why = "Punctuation"; for (int i = 0; i < A.Length; i++) if (to[i] < 0) why = "Extra word"; for (int j = 0; j < B.Length; j++) if (!used[j]) why = "Missing word"; sure = same0; return 0.97; }
            bool split = false;
            // "Vet. klin." against "Veterinarkliniken": one word written as two
            if (r.Short && s < 0.9 && A.Length != B.Length && key && !keyLeft) { Word[] x = A.Length > B.Length ? A : B, y = A.Length > B.Length ? B : A; Word[] c1 = x.Where(delegate(Word w) { return w.Common; }).ToArray(), c2 = y.Where(delegate(Word w) { return w.Common; }).ToArray(); if (c2.Length == 1 && c1.Length > 1 && c1.All(delegate(Word w) { return w.F.Length > 1 && c2[0].F.Contains(w.F); })) { s = 0.94; split = true; kinds = kinds & ~Typo | Shorter; restA = restB = false; } }
            // Everything in one of the names is also in the other one
            if (key && restA != restB && s < 0.8 && (kinds & Weak) == 0) s = 0.8;
            if (r.Typos && s < 0.9 && A.Length != B.Length && Math.Min(a.Fold.Length, b.Fold.Length) >= 10 && Typos(a.Fold, b.Fold) < 2) { s = 0.93; why = "Spaces"; return s; }
            if (!key && !split) s *= 0.6; if (a.Letters <= 2 || b.Letters <= 2) return 0;
            List<string> l = new List<string>(); if (restA && restB) l.Add("Other words"); else if (restB) l.Add("Missing word"); else if (restA) l.Add("Extra word"); if ((kinds & Typo) != 0) l.Add("Misspelling"); if ((kinds & Shorter) != 0) l.Add("Abbreviation"); if (l.Count == 0 && (kinds & Ring) != 0) l.Add("\u00e5 \u00e4 \u00f6"); why = l.Count == 0 ? "Alike" : l[0] + (l.Count > 1 ? ", " + l[1].ToLowerInvariant() : "");
            sure = same0; return Math.Min(s, 0.96);
        }
        internal double Score(NameRow r, Phrase b, MatchRule rule, out string why, out bool sure) { if (r.Words == null) r.Words = Split(r.Name); return Score(r.Words, b, rule, out why, out sure); }
        // Words that point at one clinic, for finding it in addresses and folders
        internal static List<string> Telling(Likeness l, string s) { List<string> o = new List<string>(); foreach (Word w in l.Split(s).W) if (w.Key && w.F.Length >= 4) o.Add(w.F); return o; }
    }

    public static class Names
    {
        public static string Everything = "All files";   // what the one group is called when clinics are skipped
        // Only upper and lower case and extra spaces may differ. Everything else, like "Klinik 12" and "Klinik 1.2" or a and a-ring, can be another clinic
        internal static string Strict(string s) { StringBuilder b = new StringBuilder(); bool gap = false; foreach (char c in s.Normalize(NormalizationForm.FormC).ToLowerInvariant()) if (char.IsWhiteSpace(c)) gap = b.Length > 0; else { if (gap) b.Append(' '); gap = false; b.Append(c); } return b.ToString(); }
        // The numbers in a name, in order and without leading zeros: "Klinik 01" gives 1, "Klinik 1.2" gives 1.2. Names with different numbers are different clinics, however alike they are
        static string Numbers(string s)
        {
            StringBuilder b = null; bool on = false, zero = false; foreach (char c in s.Normalize(NormalizationForm.FormKD))
            {
                if (!char.IsDigit(c)) { if (zero) b.Append('0'); on = zero = false; continue; } int d = (int)char.GetNumericValue(c); if (!on) { if (b == null) b = new StringBuilder(); else b.Append('.'); on = true; zero = true; }
                if (d == 0 && zero) continue; zero = false; b.Append((char)('0' + d));
            }
            if (zero) b.Append('0'); return b == null ? "" : b.ToString();
        }
        // The last word when it is a single letter, like b in "Klinik Nord B", otherwise "". It tells clinics apart in the same way as a number
        static string Letter(string s)
        {
            s = s.Normalize(NormalizationForm.FormKC).ToLowerInvariant(); int i = s.Length - 1; while (i >= 0 && !char.IsLetterOrDigit(s[i])) i--;
            return i > 0 && char.IsLetter(s[i]) && !char.IsLetterOrDigit(s[i - 1]) ? s.Substring(i, 1) : "";
        }
        // Two names can only be the same clinic when this is the same
        internal static string Mark(string s) { return Numbers(s) + "/" + Letter(s); }
        static readonly System.Text.RegularExpressions.Regex whole = new System.Text.RegularExpressions.Regex("klinik|sjukhus|mottagning|hospital|clinic|veterin", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        // The best spelled name has small and capital letters, letters with rings and dots, whole words and no signs
        internal static int Nice(string s) { int n = 0; foreach (char c in s) if (c > 191 && char.IsLetter(c)) { n += 4; break; } if (s != s.ToUpperInvariant() && s != s.ToLowerInvariant()) n += 5; if (s.IndexOfAny(new char[] { '.', '?', '_', '\uFFFD' }) >= 0 || s.Contains("  ")) n -= 4; if (s.Trim().IndexOf(' ') > 0) n += 3; if (whole.IsMatch(s)) n += 2; return n; }
        public static void Suggest(IList<NameRow> rows, System.Collections.IDictionary known) { Suggest(rows, known, new MatchRule()); }
        // Names that only differ in case and extra spaces are linked. Names that look alike and have the same numbers and the same lone last letter are only suggested. known: name to clinic, "" = the user has said that the name is not linked
        public static Likeness Suggest(IList<NameRow> rows, System.Collections.IDictionary known, MatchRule rule)
        {
            Likeness eye = new Likeness(); Dictionary<string, Phrase> split = new Dictionary<string, Phrase>(StringComparer.Ordinal); List<Phrase> all = new List<Phrase>(rows.Count);
            Func<string, Phrase> of = delegate(string s) { Phrase p; if (!split.TryGetValue(s, out p)) { split[s] = p = eye.Split(s); all.Add(p); } return p; };
            foreach (System.Collections.DictionaryEntry e in known) { if (!Splits.IsPart((string)e.Key)) of((string)e.Key); of((string)e.Value); } foreach (NameRow r in rows) { r.Words = of(r.Shown); if (!r.Part) { r.Words = of(r.Name); of(r.Name.Trim()); } } eye.Learn(all);
            Dictionary<string, Main> exact = new Dictionary<string, Main>(StringComparer.Ordinal), same = new Dictionary<string, Main>(StringComparer.Ordinal); Dictionary<string, List<Main>> plain = new Dictionary<string, List<Main>>(StringComparer.Ordinal); List<Main> mine = new List<Main>(), maybe = new List<Main>(); int round = 0;
            Func<string, string, NameRow, Main> add = delegate(string name, string clinic, NameRow root)
            {
                Main m = new Main(); m.P = of(name); m.Clinic = clinic; m.Root = root; if (m.P.W.Length == 0) return m; string k = m.P.Fold + "\n" + m.P.Mark; if (!exact.ContainsKey(k)) exact[k] = m; if (m.P.Letters <= 2) return m;
                if (m.P.HasKey) { foreach (Word w in m.P.W) if (w.Key && (w.In.Count == 0 || w.In[w.In.Count - 1] != m)) w.In.Add(m); } else { List<Main> l; if (!plain.TryGetValue(m.P.Mark, out l)) plain[m.P.Mark] = l = new List<Main>(); l.Add(m); } return m;
            };
            foreach (System.Collections.DictionaryEntry e in known)
            {
                string n = (string)e.Key, c = (string)e.Value; if (c.Length == 0) continue; if (Splits.IsPart(n)) n = c; Main m = add(n, c, null); string s = m.P.Low; if (s.Length > 0 && !same.ContainsKey(s)) same[s] = m; if (c != n) { m = add(c, c, null); s = m.P.Low; if (!same.ContainsKey(s)) same[s] = m; }
            }
            foreach (NameRow r in rows)
            {
                if (known.Contains(r.Name)) { string c = (string)known[r.Name]; if (c.Length > 0) { r.Set(c, "Chosen"); r.Found("", false); continue; } if (r.Name.Length > 0) { r.Set(r.Own, "Apart"); r.Found("", false); if (!r.Part) add(r.Name, r.Own, null); continue; } } if (r.Name.Length == 0) continue; if (r.Part) { r.Set(r.Own, "Linked"); r.Found("", false); continue; }
                Phrase p = r.Words; Main best; if (same.TryGetValue(p.Low, out best)) { r.Set(best.Clinic, "Linked"); r.Found("", false); if (best.Root != null) best.In.Add(r); continue; }
                string why = "", w1; bool sure = false, s1; double top = 0; best = null; Main hit; if (exact.TryGetValue(p.Fold + "\n" + p.Mark, out hit)) { top = eye.Score(p, hit.P, rule, out why, out sure); if (top >= rule.From) best = hit; else top = 0; } if (best == null) sure = false;
                if (!sure && p.Letters > 2)
                {
                    round++; Action<Main> look = delegate(Main m) { if (m.Round == round || m.Gone) return; m.Round = round; if (m.P.Mark != p.Mark) return; double v = eye.Score(p, m.P, rule, out w1, out s1); if (v < rule.From) return; if (best == null || (s1 && !sure) || (s1 == sure && v > top)) { best = m; top = v; why = w1; sure = s1; } };
                    if (p.HasKey) { foreach (Word w in p.W) if (w.Key) foreach (Word n in eye.Near(w, rule)) foreach (Main m in n.In) look(m); } else { List<Main> l; if (plain.TryGetValue(p.Mark, out l)) foreach (Main m in l) look(m); }
                }
                if (best != null && sure) { r.Set(best.Clinic, "Suggestion"); r.Found(why, sure); if (best.Root != null) best.In.Add(r); continue; }
                r.Set(r.Name.Trim(), "Linked"); r.Found("", false); Main own = add(r.Name, r.Name.Trim(), r); if (p.Low.Length > 0) same[p.Low] = own; mine.Add(own); if (best != null) maybe.Add(own);
            }
            // What is unsure waits until the sure ones are done. A name that has names of its own, more than capitals and spaces, is a clinic and is only suggested to another one when a word is missing or extra
            foreach (Main m in maybe)
            {
                Phrase p = m.P; round++; m.Round = round; Main best = null; double top = 0; string why = "", w1; bool sure = false, s1; Action<Main> look = delegate(Main x) { if (x.Round == round || x.Gone) return; x.Round = round; if (x.P.Mark != p.Mark) return; double v = eye.Score(p, x.P, rule, out w1, out s1); if (v < rule.From) return; if (best == null || (s1 && !sure) || (s1 == sure && v > top)) { best = x; top = v; why = w1; sure = s1; } };
                Main hit; if (exact.TryGetValue(p.Fold + "\n" + p.Mark, out hit)) look(hit); if (p.HasKey) { foreach (Word w in p.W) if (w.Key) foreach (Word n in eye.Near(w, rule)) foreach (Main x in n.In) look(x); } else { List<Main> l; if (plain.TryGetValue(p.Mark, out l)) foreach (Main x in l) look(x); }
                if (best == null) continue; if (m.In.Exists(delegate(NameRow x) { return x.Words.Low != p.Low; }) && !sure && !why.StartsWith("Missing word", StringComparison.Ordinal) && !why.StartsWith("Extra word", StringComparison.Ordinal)) continue;
                List<NameRow> all1 = new List<NameRow>(m.In); all1.Add(m.Root); if (rule.Fixed.Contains(m.Clinic) || all1.Any(delegate(NameRow x) { string w2; bool s2; return eye.Score(x.Words, best.P, rule, out w2, out s2) < rule.From; })) continue;
                m.Gone = true; foreach (NameRow x in all1) { string w2; bool s2; eye.Score(x.Words, best.P, rule, out w2, out s2); x.Set(best.Clinic, "Suggestion"); x.Found(w2, s2); if (best.Root != null) best.In.Add(x); } m.In.Clear();
            }
            foreach (Main m in mine)   // names that belong together and have no clinic yet get the best spelled one as their clinic
            {
                if (m.Gone || m.In.Count == 0 || rule.Fixed.Contains(m.Clinic)) continue; NameRow best = m.In.FirstOrDefault(delegate(NameRow x) { return rule.Fixed.Contains(x.Name.Trim()); }); if (best == null) { best = m.Root; int n = Nice(best.Name); List<NameRow> pool = m.In.FindAll(delegate(NameRow x) { return Likeness.Certain(x.Words, m.P, rule); }); foreach (NameRow x in pool.Count > 0 ? pool : m.In) { int k = Nice(x.Name); if (k > n) { n = k; best = x; } } } if (best == m.Root) continue;
                string c = best.Name.Trim(); m.In.Add(m.Root); foreach (NameRow x in m.In) { if (x.Words.Low == best.Words.Low) { x.Set(c, "Linked"); x.Found("", false); continue; } string why; bool sure; double v = eye.Score(x.Words, best.Words, rule, out why, out sure); x.Set(c, "Suggestion"); x.Found(why, sure && v >= rule.From); }
            }
            return eye;
        }
        public static List<NameRow> Of(Catalog c, System.Collections.IDictionary known) { Likeness eye; return Of(c, known, null, out eye); }
        public static List<NameRow> Of(Catalog c, System.Collections.IDictionary known, MatchRule rule, out Likeness eye) { List<NameRow> l = new List<NameRow>(); foreach (KeyValuePair<string, int> k in c.Names()) { NameRow r = new NameRow(); r.Name = k.Key; r.Files = k.Value; l.Add(r); } eye = Suggest(l, known, rule ?? new MatchRule()); return l; }
    }
    // Compares the names again after a change. The rows of the window are not touched
    public sealed class SuggestJob : Job
    {
        readonly Dictionary<string, string> links; readonly MatchRule rule; public readonly List<NameRow> Names; public Likeness Eye; readonly int version, age;
        public SuggestJob(Board b, MatchRule rule) { Title = "Comparing the names"; this.rule = rule; version = b.Version; age = b.Age; links = new Dictionary<string, string>(b.Links, StringComparer.Ordinal); Names = new List<NameRow>(b.Names.Count); foreach (NameRow r in b.Names) { NameRow n = new NameRow(); n.Name = r.Name; n.Files = r.Files; Names.Add(n); } }
        public bool Fits(Board b) { return b.Version == version && b.Age == age; }
        protected override void Run() { Eye = Dm.Names.Suggest(Names, links, rule); }
    }

    // What is sent: the names in the files, their AE titles and how many images it is
    public sealed class SendList { public Dictionary<string, string> Ae = new Dictionary<string, string>(StringComparer.Ordinal); public List<string> Names = new List<string>(); public string[] Used; public int Missing, Off; public long Images, Sent; }   // Off: clinics that are not ticked and have images that are not sent

    // One row in the list of clinics, or a heading when Head has a text
    public sealed class GroupRow : Row
    {
        public string Name { get; internal set; } public string Head { get; internal set; } public bool IsHead { get { return Head.Length > 0; } } internal readonly List<NameRow> In = new List<NameRow>(), Sug = new List<NameRow>(); internal Board Board; internal int Part; internal long Key; string sub = "", badge = ""; bool check, any, has;
        public GroupRow() { Name = ""; Head = ""; } public string Sub { get { return sub; } } public string Badge { get { return badge; } } public bool Check { get { return check; } } public bool HasSug { get { return has; } }
        public bool Any { get { return any; } set { if (value != any) Board.TickAll(this, value); } }
        public int Count { get { return In.Count; } } public int Suggested { get { return Sug.Count; } } public long Files { get { long n = 0; foreach (NameRow r in In) n += r.Files; return n; } } public int Ticked { get { int n = 0; foreach (NameRow r in Sug) if (r.On) n++; return n; } } public int Unsure { get { return Sug.Count - Ticked; } }
        internal static string N(long n) { return n.ToString("N0", CultureInfo.InvariantCulture); } internal static string Many(long n, string one) { return N(n) + " " + one + (n == 1 ? "" : "s"); }
        internal void Tell()
        {
            int t = Ticked, u = Sug.Count - t; string s = In.Count == 0 ? (Sug.Count == 0 ? "No names in these files" : "No names linked") : Many(In.Count, "name") + (t > 0 ? ", " + N(t) + " suggested" : "") + ", " + Many(Files, "file"), b = u > 0 ? N(u) + " to check" : "";
            if (s != sub) { sub = s; P("Sub"); } if (b != badge) { badge = b; P("Badge"); } if (check != u > 0) { check = u > 0; P("Check"); } if (has != Sug.Count > 0) { has = Sug.Count > 0; P("HasSug"); } if (any != t > 0) { any = t > 0; } P("Any");
        }
        internal void SetHead(string s) { if (Head == s) return; Head = s; P("Head"); }
    }

    // Names, clinics and AE titles. The window only shows it. All methods are called by the window.
    public sealed class Board
    {
        sealed class Step { public string What, Old, New, OldAe, NewAe; public bool OldOff, NewOff; public object Tag; public Dictionary<string, string> Links; public Dictionary<string, KeyValuePair<string, string>> Rows = new Dictionary<string, KeyValuePair<string, string>>(StringComparer.Ordinal); }
        public RowList<NameRow> Names { get; private set; } public RowList<ClinicRow> Clinics { get; private set; } public Action NameChanged, ClinicChanged, TickChanged; public int Version, Age;
        public Dictionary<string, string> Links = new Dictionary<string, string>(StringComparer.Ordinal), Aes = new Dictionary<string, string>(StringComparer.Ordinal); public HashSet<string> Off = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal); Dictionary<string, ClinicRow> by = new Dictionary<string, ClinicRow>(StringComparer.Ordinal); bool still;
        public Board() { Names = new RowList<NameRow>(); Clinics = new RowList<ClinicRow>(); Groups = new RowList<GroupRow>(); Shown = new RowList<NameRow>(); Loose = new RowList<NameRow>(); for (int i = 0; i < heads.Length; i++) heads[i] = new GroupRow(); }
        public void Clear() { Age++; Names.Fill(new NameRow[0]); Clinics.Fill(new ClinicRow[0]); by.Clear(); map = new Dictionary<string, string>(StringComparer.Ordinal); steps.Clear(); at = null; Eye = null; clues = null; SetParts(null); Regroup(); }
        // Rows that are already shown stay the same objects, so what is selected stays selected. True when a name got another clinic than before
        public bool SetNames(IList<NameRow> l)
        {
            Age++; Dictionary<string, NameRow> old = new Dictionary<string, NameRow>(StringComparer.Ordinal); foreach (NameRow r in Names) old[r.Name] = r; List<NameRow> o = new List<NameRow>(l.Count);
            foreach (NameRow r in l) { NameRow x; if (old.TryGetValue(r.Name, out x)) { x.Files = r.Files; x.Words = r.Words; x.Take(r); o.Add(x); } else { r.Changed = One; r.Ticked = Tick; o.Add(r); } }
            Dictionary<string, string> was = map; Remap(o); bool other = was.Count != map.Count; if (!other) foreach (KeyValuePair<string, string> k in map) { string c; if (!was.TryGetValue(k.Key, out c) || c != k.Value) { other = true; break; } } if (other) Version++; Names.Fill(o); Regroup(); return other;
        }
        void One() { if (still) return; Commit(); if (NameChanged != null) NameChanged(); }
        void Commit() { foreach (NameRow r in Names) if (r.Clinic.Length > 0 && r.How == "Chosen") Links[r.Name] = r.Clinic; else if (r.Clinic.Length == 0) Links.Remove(r.Name); Changed(); }
        void Changed() { Version++; Remap(Names); Regroup(); }
        void Remap(IEnumerable<NameRow> l) { Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal); foreach (NameRow r in l) d[r.Name] = r.Clinic.Length > 0 && r.How != "Suggestion" ? r.Clinic : (r.Name.Length > 0 ? r.Name : "(no clinic)");
            // Suggestions that only differ in case are one clinic until they are accepted, like all such names
            Dictionary<string, string> first = new Dictionary<string, string>(StringComparer.Ordinal); foreach (NameRow r in l) if (r.How == "Suggestion") { string k = Dm.Names.Strict(r.Name), f; if (!first.TryGetValue(k, out f) || (Aes.ContainsKey(r.Name) && !Aes.ContainsKey(f))) first[k] = r.Name; }
            foreach (NameRow r in l) if (r.How == "Suggestion") d[r.Name] = first[Dm.Names.Strict(r.Name)]; map = d;
        }
        // Names that look like a clinic but are not linked to it
        public int Suggestions { get { int n = 0; foreach (NameRow r in Names) if (r.How == "Suggestion") n++; return n; } }
        public int TickedNames { get { int n = 0; foreach (NameRow r in Names) if (r.On && r.How == "Suggestion") n++; return n; } }

        // ---- the page Clinics: the clinics to the left, the names of one of them, and the names that have no clinic
        public RowList<GroupRow> Groups { get; private set; } public RowList<NameRow> Shown { get; private set; } public RowList<NameRow> Loose { get; private set; } public Likeness Eye; public int GroupCount, LooseCount, LinkedCount, StrongCount; int filter; bool byName; public int Filter { get { return filter; } set { filter = value; Fill(); } } public bool ByName { get { return byName; } set { byName = value; Fill(); } }   // Filter: 0 = all, 1 = to check, 2 = linked
        readonly GroupRow[] heads = new GroupRow[4];
        Dictionary<string, GroupRow> groups = new Dictionary<string, GroupRow>(StringComparer.Ordinal); GroupRow at; string q = "", looseQ = ""; readonly List<Step> steps = new List<Step>(); Dictionary<string, CluePoint> clues; string orderBy = "", looseBy = ""; bool down, looseDown;
        public GroupRow At { get { return at; } } public string Q { get { return q; } set { q = (value ?? "").Trim(); Fill(); } } public string LooseQ { get { return looseQ; } set { looseQ = (value ?? "").Trim(); FillLoose(); } }
        static bool Hit(string s, string q) { return s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0; }
        void Regroup()
        {
            Dictionary<string, GroupRow> now = new Dictionary<string, GroupRow>(StringComparer.Ordinal); Func<string, GroupRow> of = delegate(string c) { GroupRow g; if (!now.TryGetValue(c, out g)) { if (!groups.TryGetValue(c, out g)) { g = new GroupRow(); g.Name = c; g.Board = this; g.Part = -1; } g.In.Clear(); g.Sug.Clear(); now[c] = g; } return g; };
            foreach (NameRow r in Names) if (r.How == "Suggestion") of(r.Clinic).Sug.Add(r); else of(map[r.Name]).In.Add(r); if (Names.Count > 0) foreach (string c in Links.Values) if (c.Length > 0) of(c);
            foreach (GroupRow g in now.Values)
            {
                bool chosen = false; foreach (NameRow r in g.In) if (r.How == "Chosen") { chosen = true; break; } int part = g.Name == "(no clinic)" && g.In.Count < 2 ? 2 : g.Sug.Count > 0 ? 0 : (g.In.Count == 0 ? 3 : (g.In.Count > 1 || chosen ? 1 : 2)); long key = 0; foreach (NameRow r in g.In) key += r.Files; foreach (NameRow r in g.Sug) key += r.Files; g.Tell(); if (part == 0 && g.Unsure > 0) key += 1L << 40;
                if (g != at || g.Part < 0) { g.Part = part; g.Key = key; }   // the clinic that is being worked with stays where it is in the list
            }
            groups = now; if (at != null && !now.TryGetValue(at.Name, out at)) at = null; Count(); Fill(); FillShown(); FillLoose();
        }
        static bool Alone(NameRow r, GroupRow g) { return r.How == "Suggestion" ? !r.On : r.How != "Chosen" && g.In.Count == 1 && g.Sug.Count == 0; }
        GroupRow Mine(NameRow r) { GroupRow g; groups.TryGetValue(r.How == "Suggestion" ? r.Clinic : map[r.Name], out g); return g; }
        void Count() { int n = 0, l = 0; foreach (NameRow r in Names) { GroupRow g = Mine(r); if (Alone(r, g)) n++; if (r.How != "Suggestion" && (r.How == "Chosen" || g.In.Count > 1)) l++; } LooseCount = n; LinkedCount = l; n = 0; foreach (GroupRow g in groups.Values) if (g.In.Count + g.Sug.Count > 0) n++; GroupCount = n; }
        void Fill()
        {
            List<GroupRow>[] p = new List<GroupRow>[4]; for (int i = 0; i < 4; i++) p[i] = new List<GroupRow>(); foreach (GroupRow g in groups.Values) if (filter == 1 && g.Unsure == 0 || filter == 2 && !g.In.Any(delegate(NameRow r) { return r.How == "Chosen" || g.In.Count > 1; })) continue; else if (q.Length == 0 || Hit(g.Name, q) || g.In.Any(delegate(NameRow r) { return Hit(r.Shown, q); }) || g.Sug.Any(delegate(NameRow r) { return Hit(r.Name, q); })) p[g.Part].Add(g);
            string[] t = { "With suggestions", "Clinics", "One name only", "Not in these files" }; List<GroupRow> o = new List<GroupRow>(); for (int i = 0; i < 4; i++) { if (p[i].Count == 0) continue; heads[i].SetHead(t[i] + " (" + GroupRow.N(p[i].Count) + ")"); o.Add(heads[i]); p[i].Sort(delegate(GroupRow a, GroupRow b) { int c = byName ? 0 : b.Key.CompareTo(a.Key); return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); }); o.AddRange(p[i]); }
            Groups.Fill(o);
        }
        // The first clinic in the list when none is chosen
        public GroupRow Start() { if (at == null || !Groups.Contains(at)) foreach (GroupRow g in Groups) if (!g.IsHead) { Show(g); break; } return at; }
        public GroupRow Find(string clinic) { GroupRow g; groups.TryGetValue(clinic ?? "", out g); return g; }
        public void Show(GroupRow g) { if (g != null && g.IsHead) return; bool other = g != at; if (!other) return; if (at != null) foreach (NameRow r in at.In) if (r.On) r.Clear(); at = g; orderBy = ""; looseBy = ""; Regroup(); }
        static int Rank(NameRow r) { return r.Main ? 0 : (r.How == "Suggestion" ? (r.Sure ? 2 : 1) : 3); }
        static List<NameRow> Sorted(List<NameRow> l, string by, bool down) { if (by.Length == 0) return l; Func<NameRow, string> t = delegate(NameRow r) { return by == "Name" ? r.Shown : (by == "State" ? r.State : r.Like); }; IOrderedEnumerable<NameRow> o = by == "Files" ? (down ? l.OrderByDescending(delegate(NameRow r) { return r.Files; }) : l.OrderBy(delegate(NameRow r) { return r.Files; })) : (down ? l.OrderByDescending(t, StringComparer.OrdinalIgnoreCase) : l.OrderBy(t, StringComparer.OrdinalIgnoreCase)); return o.ToList(); }
        void FillShown()
        {
            List<NameRow> l = new List<NameRow>(); if (at != null) { foreach (NameRow r in at.In) { r.Main = r.Name.Length > 0 && r.Own == at.Name; l.Add(r); } foreach (NameRow r in at.Sug) { r.Main = false; l.Add(r); } l = orderBy.Length > 0 ? Sorted(l, orderBy, down) : l.OrderBy(delegate(NameRow r) { return Rank(r); }).ThenByDescending(delegate(NameRow r) { return r.Files; }).ToList(); } Shown.Fill(l);
        }
        void FillLoose()
        {
            List<NameRow> l = new List<NameRow>(); Phrase p = at == null || Eye == null ? null : Eye.Split(at.Name); MatchRule easy = new MatchRule(); easy.Level = 2; int strong = 0;
            foreach (NameRow r in Names)
            {
                GroupRow g = Mine(r); if (g == at && r.How != "Suggestion" || !Alone(r, g)) { r.Pick = false; continue; } string c = "", w = ""; CluePoint k = null; if (clues != null) clues.TryGetValue(r.Name, out k); if (k != null && (k.Clinic == map[r.Name] || !groups.ContainsKey(k.Clinic))) k = null; r.Clue = 0; if (r.How == "Suggestion") { c = r.Clinic; w = r.Why; if (k != null && k.Clinic == c) { w = k.Why; r.Clue = k.Strong ? k.Weight : Math.Min(2, k.Weight); } } else if (k != null) { c = k.Clinic; w = k.Why; r.Clue = k.Strong ? k.Weight : Math.Min(2, k.Weight); } r.SetLike(c, w); if (r.Clue > 2 && r.How != "Apart") strong++;
                r.Near = 0; if (p != null && r.Name.Length > 0 && !r.Part) { string why; bool sure; double v = Eye.Score(r, p, easy, out why, out sure); if (v >= 0.4) r.Near = v; } if (at != null && c == at.Name) r.Near = Math.Max(r.Near, 0.7); if (looseQ.Length == 0 || Hit(r.Shown, looseQ) || Hit(c, looseQ)) l.Add(r);
            }
            StrongCount = strong; Loose.Fill(looseBy.Length > 0 ? Sorted(l, looseBy, looseDown) : l.OrderByDescending(delegate(NameRow r) { return r.Near >= 0.7 ? 2 : (r.Clue > 0 ? 1 : 0); }).ThenByDescending(delegate(NameRow r) { return r.Clue; }).ThenByDescending(delegate(NameRow r) { return r.Near; }).ThenByDescending(delegate(NameRow r) { return r.Files; }).ToList());
        }
        public bool Order(bool loose, string by) { if (loose) { looseDown = looseBy == by ? !looseDown : by == "Files"; looseBy = by; FillLoose(); return looseDown; } down = orderBy == by ? !down : by == "Files"; orderBy = by; FillShown(); return down; }
        // Which clinic the devices, stations and addresses in the files point at
        public void SetClues(Dictionary<string, CluePoint> d) { clues = d; FillLoose(); }
        // Links every name that has a strong clue. Only when the user asks for it
        public int LinkStrong() { List<NameRow> l = Names.Where(delegate(NameRow r) { CluePoint k; return Alone(r, Mine(r)) && r.How != "Apart" && r.Clue > 2 && r.Like.Length > 0 && clues != null && clues.TryGetValue(r.Name, out k) && k.Strong && k.Clinic == r.Like; }).ToList(); if (l.Count == 0) return 0; Dictionary<NameRow, string> to = l.ToDictionary(delegate(NameRow r) { return r; }, delegate(NameRow r) { return r.Like; }); Begin("linked " + Count(l) + " with strong clues", null); Move(l, delegate(NameRow r) { string t; return to.TryGetValue(r, out t) ? t : r.Own; }); End(); return l.Count; }
        // ---- names that the user has split by device. Their links belong to this archive and are never among the saved names
        public Dictionary<string, string> Parts() { Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal); foreach (KeyValuePair<string, string> k in Links) if (Splits.IsPart(k.Key)) d[k.Key] = k.Value; return d; }
        public void SetParts(Splits s) { foreach (string k in Links.Keys.Where(Splits.IsPart).ToArray()) Links.Remove(k); if (s != null) foreach (KeyValuePair<string, string> k in s.Links) Links[k.Key] = k.Value; }
        // ---- the saved names, also those that are only in other archives
        public List<SavedRow> Saved(string q)
        {
            q = (q ?? "").Trim(); Dictionary<string, NameRow> here = new Dictionary<string, NameRow>(StringComparer.Ordinal); foreach (NameRow r in Names) here[r.Name] = r; List<SavedRow> l = new List<SavedRow>();
            foreach (KeyValuePair<string, string> k in Links) { if (Splits.IsPart(k.Key)) continue; if (q.Length > 0 && !Hit(k.Key, q) && !Hit(k.Value, q)) continue; SavedRow s = new SavedRow(); s.Name = k.Key; s.Clinic = k.Value.Length > 0 ? k.Value : "(never linked)"; NameRow r; s.Files = here.TryGetValue(k.Key, out r) ? r.Files : 0; l.Add(s); }
            l.Sort(delegate(SavedRow a, SavedRow b) { int c = string.Compare(a.Clinic, b.Clinic, StringComparison.OrdinalIgnoreCase); if (c == 0) c = string.CompareOrdinal(a.Clinic, b.Clinic); if (c == 0) c = (b.Name == b.Clinic).CompareTo(a.Name == a.Clinic); return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); }); string last = null; foreach (SavedRow s in l) { s.First = s.Clinic != last; last = s.Clinic; } return l;
        }
        public void Forget(System.Collections.IEnumerable names) { List<string> l = names.Cast<string>().Where(delegate(string n) { return Links.ContainsKey(n); }).ToList(); if (l.Count == 0) return; Begin("removed " + (l.Count == 1 ? "1 saved name" : GroupRow.N(l.Count) + " saved names"), null); HashSet<string> set = new HashSet<string>(l, StringComparer.Ordinal); foreach (string n in l) Links.Remove(n); foreach (NameRow r in Names) if (set.Contains(r.Name)) { r.Set(r.Own, r.Name.Length > 0 ? "Linked" : ""); r.Clear(); } End(); }
        public void Save(string name, string clinic) { clinic = (clinic ?? "").Trim(); if (clinic.Length == 0) return; Begin("added a saved name", null); NameRow r = Names.FirstOrDefault(delegate(NameRow x) { return x.Name == name; }); if (r != null) Move(new List<NameRow> { r }, delegate(NameRow x) { return clinic; }); else Links[name] = clinic; End(); }
        public List<string> LooseNames() { return Names.Where(delegate(NameRow r) { return Alone(r, Mine(r)); }).Select(delegate(NameRow r) { return r.Name; }).ToList(); }
        void Tick(NameRow r) { if (still) return; GroupRow g = Mine(r); if (g != null) g.Tell(); Count(); if (TickChanged != null) TickChanged(); }
        void Quiet(Action a) { still = true; try { a(); } finally { still = false; } }
        // All that are certain, or all when none is
        internal void TickAll(GroupRow g, bool on) { Quiet(delegate { bool any = g.Sug.Any(delegate(NameRow r) { return r.Sure; }); foreach (NameRow r in g.Sug) r.On = on && (!any || r.Sure); }); g.Tell(); Count(); if (TickChanged != null) TickChanged(); }
        public void TickRows(bool loose, System.Collections.IEnumerable rows, bool on) { List<object> l = rows.Cast<object>().ToList(); Quiet(delegate { foreach (NameRow r in l) if (loose) r.Pick = on; else r.On = on; }); if (at != null) at.Tell(); Count(); if (TickChanged != null) TickChanged(); }
        public void TickRange(bool loose, int a, int b, bool on) { RowList<NameRow> s = loose ? Loose : Shown; List<NameRow> l = new List<NameRow>(); for (int i = Math.Max(0, Math.Min(a, b)); i <= Math.Max(a, b) && i < s.Count; i++) l.Add(s[i]); TickRows(loose, l, on); }
        public List<NameRow> TickedRows(bool loose) { return (loose ? Loose : Shown).Where(delegate(NameRow r) { return loose ? r.Pick : r.On; }).ToList(); }

        // ---- changes. Each one can be undone
        public int Undos { get { return steps.Count; } } public string UndoText { get { return steps.Count == 0 ? "" : steps[steps.Count - 1].What; } }
        void Begin(string what, object tag)
        {
            Step s = new Step(); s.What = what; s.Tag = tag; s.Links = new Dictionary<string, string>(Links, StringComparer.Ordinal); foreach (NameRow r in Names) s.Rows[r.Name] = new KeyValuePair<string, string>(r.Clinic, r.How); steps.Add(s); if (steps.Count > 20) steps.RemoveAt(0);
        }
        void End() { Changed(); if (NameChanged != null) NameChanged(); }
        // Gives back what was sent along when the step began
        public object Undo()
        {
            if (steps.Count == 0) return null; Step s = steps[steps.Count - 1]; steps.RemoveAt(steps.Count - 1); Links.Clear(); foreach (KeyValuePair<string, string> k in s.Links) Links[k.Key] = k.Value; if (s.Old != null) Back(s);
            foreach (NameRow r in Names) { KeyValuePair<string, string> k; if (!s.Rows.TryGetValue(r.Name, out k) || (r.Clinic == k.Key && r.How == k.Value)) continue; r.Set(k.Key, k.Value); r.Clear(); if (k.Value == "Suggestion") r.Found(r.Why, r.Sure); } End(); return s.Tag;
        }
        // The AE title goes back to the old name. A title that was changed after the step is kept
        void Back(Step s) { string now; Aes.TryGetValue(s.New, out now); if (s.OldAe != null) { if (s.NewAe != null) Aes[s.Old] = s.OldAe; else { Aes.Remove(s.New); if (now != null) Aes[s.Old] = now; } } if (s.OldOff) { Off.Add(s.Old); if (!s.NewOff) Off.Remove(s.New); } }
        // The links or AE titles come from somewhere else now, so earlier steps cannot be undone
        public void Forget() { steps.Clear(); }
        // Before the saved names are read from somewhere else. The parts of split names belong to the archive and stay
        public void ClearSaved() { foreach (string k in Links.Keys.Where(delegate(string x) { return !Splits.IsPart(x); }).ToArray()) Links.Remove(k); }
        static string Count(List<NameRow> l) { return l.Count == 1 ? "1 name" : GroupRow.N(l.Count) + " names"; }
        void Put(NameRow r, string clinic) { Links[r.Name] = clinic; r.Set(clinic, "Chosen"); r.Clear(); }
        // Names that are linked by themselves to one that goes away are written down, so that they stay where they are
        void Keep(IEnumerable<string> clinics, HashSet<NameRow> but) { HashSet<string> c = new HashSet<string>(clinics, StringComparer.Ordinal); foreach (NameRow r in Names) if (r.How == "Linked" && c.Contains(r.Clinic) && !but.Contains(r)) Put(r, r.Clinic); }
        void Move(List<NameRow> l, Func<NameRow, string> to)
        {
            HashSet<NameRow> set = new HashSet<NameRow>(l); List<string> left = new List<string>(); foreach (NameRow r in l) if (r.How != "Suggestion" && r.Name.Length > 0 && map[r.Name] == r.Own && to(r) != r.Own) { GroupRow g = Mine(r); if (g.In.Any(delegate(NameRow x) { return !set.Contains(x); })) left.Add(g.Name); else foreach (NameRow s in g.Sug) if (!set.Contains(s)) s.Set(to(r), "Suggestion"); }
            Keep(left, set); foreach (NameRow r in l) Put(r, to(r));
        }
        public void Accept() { List<NameRow> l = Names.Where(delegate(NameRow r) { return r.On && r.How == "Suggestion"; }).ToList(); if (l.Count == 0) return; Begin("linked " + Count(l), null); foreach (NameRow r in l) Put(r, r.Clinic); End(); }
        public void Join(System.Collections.IEnumerable rows, string clinic) { clinic = (clinic ?? "").Trim(); List<NameRow> l = rows.Cast<NameRow>().ToList(); if (l.Count == 0 || clinic.Length == 0) return; Begin("linked " + Count(l), null); Move(l, delegate(NameRow r) { return clinic; }); End(); }
        // Every name becomes a clinic
        public void Own(System.Collections.IEnumerable rows) { List<NameRow> l = rows.Cast<NameRow>().Where(delegate(NameRow r) { return r.Name.Length > 0; }).ToList(); if (l.Count == 0) return; Begin("made " + (l.Count == 1 ? "a clinic" : GroupRow.N(l.Count) + " clinics"), null); Move(l, delegate(NameRow r) { return r.Own; }); End(); }
        // The main name cannot leave its clinic while there are others in it
        public static bool CanUnlink(NameRow r) { return r.How == "Suggestion" || !(r.Main || r.Clinic.Length == 0); }
        public int Unlink(System.Collections.IEnumerable rows)
        {
            List<NameRow> l = rows.Cast<NameRow>().Where(CanUnlink).ToList(); if (l.Count == 0) return 0; Begin("unlinked " + Count(l), null);
            foreach (NameRow r in l) { if (r.Name.Length == 0) { Links.Remove(""); r.Set("", ""); } else { Links[r.Name] = ""; r.Set(r.Own, "Apart"); } r.Clear(); } End(); return l.Count;
        }
        // Another main name. The old one stays as one of the names. A clinic that has the new name already gets the names of both
        public void Rename(string old, string name, object tag)
        {
            name = (name ?? "").Trim(); if (name.Length == 0 || name == old) return; Begin("changed a main name", tag); Step me = steps[steps.Count - 1]; me.Old = old; me.New = name; Aes.TryGetValue(old, out me.OldAe); Aes.TryGetValue(name, out me.NewAe); me.OldOff = Off.Contains(old); me.NewOff = Off.Contains(name); GroupRow g = Find(old); if (g != null) { foreach (NameRow r in g.In.ToArray()) Put(r, name); foreach (NameRow r in g.Sug) r.Set(name, "Suggestion"); } foreach (string k in Links.Where(delegate(KeyValuePair<string, string> x) { return x.Value == old; }).Select(delegate(KeyValuePair<string, string> x) { return x.Key; }).ToArray()) Links[k] = name;
            string a; if (Aes.TryGetValue(old, out a)) { if (!Aes.ContainsKey(name)) Aes[name] = a; Aes.Remove(old); } if (Off.Remove(old) && !groups.ContainsKey(name)) Off.Add(name); if (at == g && g != null) { GroupRow n; if (!groups.TryGetValue(name, out n)) { n = new GroupRow(); n.Name = name; n.Board = this; n.Part = g.Part; n.Key = g.Key; groups[name] = n; } at = n; } End();
        }
        public bool CanRemove(string clinic) { return Links.ContainsValue(clinic); }
        // The names are free again. No files and no names go away
        public void Remove(string clinic) { if (!CanRemove(clinic)) return; Begin("removed a clinic", null); foreach (string k in Links.Where(delegate(KeyValuePair<string, string> x) { return x.Value == clinic; }).Select(delegate(KeyValuePair<string, string> x) { return x.Key; }).ToArray()) Links.Remove(k); GroupRow g = Find(clinic); if (g != null) foreach (NameRow r in g.In.Concat(g.Sug).ToArray()) { r.Set(r.Own, r.Name.Length > 0 ? "Linked" : ""); r.Clear(); } End(); }
        // A clinic of the user. It is saved as a link to itself
        public void Add(string name) { name = (name ?? "").Trim(); if (name.Length == 0) return; Begin("added a clinic", null); NameRow r = Names.FirstOrDefault(delegate(NameRow x) { return x.Own == name; }); if (r != null) Move(new List<NameRow> { r }, delegate(NameRow x) { return name; }); else Links[name] = name; End(); }
        // The best spelled of some names
        public static string Best(System.Collections.IEnumerable rows) { List<NameRow> l = rows.Cast<NameRow>().Where(delegate(NameRow r) { return r.Name.Length > 0 && !r.Part; }).OrderByDescending(delegate(NameRow r) { return r.Files; }).ToList(); return l.Count == 0 ? "" : l.OrderByDescending(delegate(NameRow r) { return Dm.Names.Nice(r.Name); }).First().Name.Trim(); }
        // Clinics for the list where one is chosen: those that look like the name first
        public List<GroupRow> Choices(string text, NameRow like, string not, int max)
        {
            text = (text ?? "").Trim(); MatchRule easy = new MatchRule(); easy.Level = 2; IEnumerable<GroupRow> l = groups.Values.Where(delegate(GroupRow g) { return g.Name != not && g.Name != "(no clinic)" && (text.Length == 0 || Hit(g.Name, text)); });
            Func<GroupRow, double> near = delegate(GroupRow g) { if (like == null || Eye == null || like.Name.Length == 0) return 0; if (like.How == "Suggestion" && like.Clinic == g.Name || like.Like == g.Name) return 2; string w; bool s; double v = Eye.Score(like, Eye.Split(g.Name), easy, out w, out s); return v >= 0.4 && v < 1 ? v : 0; };
            return l.OrderByDescending(near).ThenBy(delegate(GroupRow g) { return g.Part == 2 ? 1 : 0; }).ThenByDescending(delegate(GroupRow g) { return g.Files; }).Take(max).ToList();
        }
        // Names that AE titles or corrections use are kept as names of clinics
        public MatchRule Fix(MatchRule r, IDictionary<string, string> corrected) { foreach (string s in Aes.Keys) r.Fixed.Add(s); foreach (string s in Off) r.Fixed.Add(s); if (corrected != null) foreach (string s in corrected.Values) r.Fixed.Add(s); return r; }

        // The clinic of every name. Suggestions count first when they are accepted. The dictionary is never changed afterwards, so a job may read it
        public Dictionary<string, string> Map { get { return map; } }
        public Dictionary<string, string> Changes(bool on, out long files) { Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal); files = 0; if (on) foreach (NameRow r in Names) { string c = map[r.Name]; if (c != r.Name && c != "(no clinic)" && !(r.Part && c == r.Own)) { d[r.Name] = c; files += r.Files; } } return d; }
        public bool SetClinics(Dictionary<string, int[]> p)
        {
            Dictionary<string, ClinicRow> now = new Dictionary<string, ClinicRow>(StringComparer.Ordinal); Dictionary<ClinicRow, int[]> sum = new Dictionary<ClinicRow, int[]>(); List<ClinicRow> l = new List<ClinicRow>();
            foreach (NameRow n in Names)
            {
                string c = map[n.Name]; ClinicRow r; if (!now.TryGetValue(c, out r)) { if (!by.TryGetValue(c, out r)) { r = new ClinicRow(); r.Name = c; } r.Changed = null; string a; r.Start(Aes.TryGetValue(c, out a) ? a : "", !Off.Contains(c)); ClinicRow me = r; r.Changed = delegate { Touch(me); }; now[c] = r; sum[r] = new int[3]; l.Add(r); }
                int[] x, s = sum[r]; if (p.TryGetValue(n.Name, out x)) { s[0] += x[0]; s[1] += x[1]; s[2] += x[2]; }
            }
            foreach (KeyValuePair<ClinicRow, int[]> k in sum) { k.Key.Files = k.Value[0]; k.Key.Sent = k.Value[1]; k.Key.Errors = k.Value[2]; } by = now; return Clinics.Fill(l.OrderByDescending(delegate(ClinicRow r) { return r.Files; }).ToList());
        }
        void Touch(ClinicRow r) { if (r.Ae.Length > 0) Aes[r.Name] = r.Ae; else Aes.Remove(r.Name); if (r.On) Off.Remove(r.Name); else Off.Add(r.Name); if (!many && ClinicChanged != null) ClinicChanged(); }
        // Many clinics are changed at once, and the window is told once
        bool many; public void Many(Action what) { many = true; try { what(); } finally { many = false; } if (ClinicChanged != null) ClinicChanged(); }
        // Clinics that are only a part of a split name, not linked to any clinic
        public HashSet<string> LooseParts() { HashSet<string> h = new HashSet<string>(StringComparer.Ordinal); foreach (NameRow r in Names) if (r.Part && map[r.Name] == r.Own) h.Add(r.Own); foreach (NameRow r in Names) if (!r.Part) h.Remove(map[r.Name]); return h; }
        public void Progress(Dictionary<string, int[]> p) { Dictionary<string, int[]> a = new Dictionary<string, int[]>(StringComparer.Ordinal); foreach (KeyValuePair<string, int[]> k in p) { string c; if (!map.TryGetValue(k.Key, out c)) continue; int[] x; if (!a.TryGetValue(c, out x)) a[c] = x = new int[2]; x[0] += k.Value[1]; x[1] += k.Value[2]; } foreach (ClinicRow r in Clinics) { int[] x; if (a.TryGetValue(r.Name, out x)) { r.Sent = x[0]; r.Errors = x[1]; } } }
        // images, sent and errors of the clinics that are chosen
        public long[] Sum(bool all) { long[] s = new long[3]; foreach (ClinicRow r in Clinics) if (all || r.On) { s[0] += r.Files; s[1] += r.Sent; s[2] += r.Errors; } return s; }
        public SendList ToSend(bool one, string def)
        {
            SendList s = new SendList(); SortedSet<string> used = new SortedSet<string>(StringComparer.Ordinal); HashSet<string> none = new HashSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> k in map) { ClinicRow c; by.TryGetValue(k.Value, out c); string a = one || c == null || c.Ae.Length == 0 ? def : c.Ae; s.Ae[k.Key] = a; if (!one && (c == null || !c.On)) continue; if (a.Length == 0) { none.Add(k.Value); continue; } s.Names.Add(k.Key); if (c != null && c.Files > 0) used.Add(a); }
            foreach (ClinicRow c in Clinics) if ((one || c.On) && !none.Contains(c.Name)) { s.Images += c.Files; s.Sent += c.Sent; } else if (!one && !c.On && c.Files > c.Sent) s.Off++; s.Used = used.ToArray(); s.Missing = none.Count; return s;
        }
        // Names in the files of the clinics that are chosen
        public List<string> Chosen(bool one) { List<string> l = new List<string>(); foreach (KeyValuePair<string, string> k in map) { ClinicRow c; if (one || (by.TryGetValue(k.Value, out c) && c.On)) l.Add(k.Key); } return l; }
        static string J(string s) { StringBuilder b = new StringBuilder("\""); foreach (char c in s ?? "") if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 32) b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c); return b.Append('"').ToString(); }
        static void Pairs(StringBuilder b, string name, string value, IEnumerable<KeyValuePair<string, string>> d) { b.Append("[") ; bool f = true; foreach (KeyValuePair<string, string> k in d) { b.Append(f ? "\r\n    " : ",\r\n    ").Append("{\"" + name + "\": ").Append(J(k.Key)).Append(", \"" + value + "\": ").Append(J(k.Value)).Append('}'); f = false; } b.Append("]"); }
        // The settings that can be long, as a part of the settings file
        public string Json() { StringBuilder b = new StringBuilder("\"links\": "); Pairs(b, "n", "c", Links.Where(delegate(KeyValuePair<string, string> k) { return !Splits.IsPart(k.Key); })); b.Append(",\r\n    \"aes\": "); Pairs(b, "c", "a", Aes); b.Append(",\r\n    \"off\": [").Append(string.Join(", ", Off.Select(delegate(string x) { return J(x); }))).Append("]"); return b.ToString(); }
    }

    // Looks for clues for all names that have no clinic: first in the list of files, then in a few files of each name. Reads at most three files of a name and five of a clinic
    public sealed class StationJob : Job
    {
        readonly Catalog c; readonly Dictionary<string, string> map; readonly HashSet<string> loose; readonly bool deep; public readonly Dictionary<string, CluePoint> Found = new Dictionary<string, CluePoint>(StringComparer.Ordinal);
        public StationJob(Catalog c, Board b, bool deep) { this.c = c; map = b.Map; this.deep = deep; loose = new HashSet<string>(b.LooseNames(), StringComparer.Ordinal); Title = "Looking for clues"; }
        internal static bool Useful(string s) { return s.Length >= 4 && s.Any(char.IsDigit) || s.Length >= 7; }
        sealed class One { public string Name; public readonly List<Meta> Stations = new List<Meta>(); public int Many; public readonly List<string[]> Read = new List<string[]>(); public readonly Dictionary<string, HashSet<string>> Why = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal); }
        internal static void Put(Dictionary<string, HashSet<string>> d, string v, string k) { if (v.Length < 3) return; HashSet<string> h; if (!d.TryGetValue(v, out h)) d[v] = h = new HashSet<string>(StringComparer.Ordinal); if (h.Count < 8) h.Add(k); }
        static readonly System.Text.RegularExpressions.Regex nothing = new System.Text.RegularExpressions.Regex("^(\\W|_|\\d|test\\w*|demo|unknown|okand|none|null|default|na|no|name|clinic|klinik\\w*|dicom|x+)*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        // Names like TEST, or a part of a split name that has no clinic, say nothing about where a device is
        internal static bool Says(string place, string clinic) { return clinic != "(no clinic)" && !(Splits.IsPart(place) && clinic == Splits.Text(place).Trim()) && !nothing.IsMatch(clinic); }
        internal static Dictionary<string, int> Count(Dictionary<string, string> map) { Dictionary<string, int> d = new Dictionary<string, int>(StringComparer.Ordinal); foreach (string k in map.Values) { int n; d.TryGetValue(k, out n); d[k] = n + 1; } return d; }
        protected override void Run()
        {
            Dictionary<string, One> of = new Dictionary<string, One>(StringComparer.Ordinal); Dictionary<string, long> size = new Dictionary<string, long>(StringComparer.Ordinal); Dictionary<string, HashSet<string>> st = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase), ser = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase), adr = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase), vet = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase), word = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            Dictionary<string, List<Meta>> theirs = new Dictionary<string, List<Meta>>(StringComparer.Ordinal); HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Meta m in c.Metas)
            {
                if (Stop) return; string n = m.Place, k; if (m.Files == 0 || !map.TryGetValue(n, out k)) continue; long z; size.TryGetValue(k, out z); size[k] = z + m.Files; bool says = Says(n, k); if (Useful(m.Station) && says) Put(st, m.Station, k);
                if (loose.Contains(n)) { One o; if (!of.TryGetValue(n, out o)) { of[n] = o = new One(); o.Name = n; } if (seen.Add(n + "\n" + m.Station)) { o.Many++; if (o.Stations.Count < 3) o.Stations.Add(m); } }
                if (says) { List<Meta> l; if (!theirs.TryGetValue(k, out l)) theirs[k] = l = new List<Meta>(); if (l.Count < 5 && seen.Add("\n" + k + "\n" + m.Station) || l.Count == 0) l.Add(m); }
            }
            Likeness eye = new Likeness(); eye.Learn(theirs.Keys.Select(delegate(string x) { return eye.Split(x); }).ToList()); foreach (string k in theirs.Keys) foreach (string w in Likeness.Telling(eye, k)) Put(word, w, k);
            Dictionary<Meta, string[]> got = new Dictionary<Meta, string[]>();
            if (deep)
            {
                HashSet<Meta> want = new HashSet<Meta>(); foreach (One o in of.Values) foreach (Meta m in o.Stations) want.Add(m); foreach (List<Meta> l in theirs.Values) foreach (Meta m in l) want.Add(m); List<Rec> read = new List<Rec>(want.Count); foreach (Rec r in c.Files) { if (Stop) return; if (want.Count == 0) break; if (r.Ok && !r.Dup && want.Remove(r.M)) read.Add(r); } Total = read.Count;
                string[][] v = new string[read.Count][]; int next = -1; All(Math.Min(8, Math.Max(1, read.Count)), delegate(int q) { Head h = new Head(); while (!Stop) { int i = Interlocked.Increment(ref next); if (i >= read.Count) return; v[i] = ClueJob.Values(read[i], h); Interlocked.Increment(ref Done); } }); if (Stop) return;
                for (int i = 0; i < read.Count; i++) if (v[i] != null) { got[read[i].M] = v[i]; string k; if (!map.TryGetValue(read[i].M.Place, out k) || !Says(read[i].M.Place, k)) continue; Put(ser, v[i][3], k); Put(adr, v[i][0], k); Put(vet, v[i][4], k); }
            }
            Dictionary<string, int> many = Count(map); string[] kinds = { "same device", "address", "same station", "same vet", "town" };
            foreach (One o in of.Values)
            {
                if (Stop) return; string own = map[o.Name]; bool all = deep && o.Many == o.Stations.Count; HashSet<string> strong = new HashSet<string>(StringComparer.Ordinal);
                foreach (Meta m in o.Stations)
                {
                    bool firm = false; Action<string, string> hit = delegate(string k, string why) { if (k == null) return; HashSet<string> h; if (!o.Why.TryGetValue(k, out h)) o.Why[k] = h = new HashSet<string>(StringComparer.Ordinal); h.Add(why); if (why == "same device" || why == "address") { firm = true; strong.Add(k); } };
                    if (Useful(m.Station)) hit(Other(st, m.Station, own, size, many, false), "same station"); string[] v; if (got.TryGetValue(m, out v)) { hit(Other(ser, v[3], own, size, many, false), "same device"); string a = Other(adr, v[0], own, size, many, false); hit(a, Street(v[0]) ? "address" : "town"); if (a == null) foreach (string w in Likeness.Telling(eye, v[0])) { a = Other(word, w, own, size, many, false); if (a != null) { hit(a, "town"); break; } } hit(Other(vet, v[4], own, size, many, false), "same vet"); } if (!firm) all = false;
                }
                CluePoint best = null; foreach (KeyValuePair<string, HashSet<string>> k in o.Why) { CluePoint p = new CluePoint(); p.Clinic = k.Key; string[] f = kinds.Where(delegate(string x) { return k.Value.Contains(x); }).ToArray(); p.Why = "Same: " + string.Join(", ", f).Replace("same ", ""); foreach (string x in f) p.Weight += x == "same device" || x == "address" ? 3 : (x == "same station" ? 2 : 1); if (best == null || p.Weight > best.Weight) best = p; }
                // Strong only when every device with this name says the same, and when the names do not have different numbers
                if (best == null) continue; string n1 = Names.Mark(Splits.Text(o.Name)), n2 = Names.Mark(best.Clinic); best.Strong = all && strong.Count == 1 && strong.Contains(best.Clinic) && (o.Name.Length > 0) && (Splits.IsPart(o.Name) || n1 == "/" || n2 == "/" || n1 == n2); Found[o.Name] = best;
            }
        }
        // A street with a number. A town or a postcode alone is a weak clue, because there can be several clinics in a town
        static readonly System.Text.RegularExpressions.Regex street = new System.Text.RegularExpressions.Regex("\\p{L}{2,}[^\\p{L}\\d]{0,3}\\b\\d{1,3}\\s?[a-z]?\\b(?!\\s?\\d)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        internal static bool Street(string s) { return street.IsMatch(s); }
        // The only other clinic that has the value. A clinic with several names comes before single names, unless a single name has more files. When two single names share it, the one with fewer files belongs to the other
        internal static string Other(Dictionary<string, HashSet<string>> d, string v, string own, Dictionary<string, long> size, Dictionary<string, int> names, bool ask)
        {
            HashSet<string> h; if (v.Length == 0 || !d.TryGetValue(v, out h)) return null; string[] o = h.Where(delegate(string x) { return x != own; }).ToArray(), firm = o.Where(delegate(string x) { int n; return names.TryGetValue(x, out n) && n > 1; }).ToArray(); long a, b; size.TryGetValue(own, out a);
            if (firm.Length == 1) { size.TryGetValue(firm[0], out b); foreach (string x in o) { long z; size.TryGetValue(x, out z); if (z > b) return null; } return firm[0]; } if (o.Length != 1) return null; int mine; if (ask || (!Splits.IsPart(own) && nothing.IsMatch(own))) return o[0]; size.TryGetValue(o[0], out b); return names.TryGetValue(own, out mine) && mine > 1 ? null : (a < b || (a == b && string.CompareOrdinal(o[0], own) < 0) ? o[0] : null);
        }
    }

    // Names that stand for several clinics, like an empty name or TEST. The user splits such a name by device or by another clue, and every part is linked by itself.
    // A part is written as the name, a sign that no name has, what it was split by and the value. This belongs to one archive and is saved next to its list of files
    public sealed class Splits
    {
        public const char Sep = '\u001f'; public static readonly string[] Kinds = { "station", "serial", "address", "vet", "folder" }; static readonly string[] none = { "no station name", "no serial number", "no address", "no vet", "no folder" }; const string Several = "\u0001several", Unread = "\u0001unread";
        public string Home = ""; public readonly Dictionary<string, string> By = new Dictionary<string, string>(StringComparer.Ordinal); public Dictionary<string, string> Links = new Dictionary<string, string>(StringComparer.Ordinal); readonly Dictionary<Key, string> values = new Dictionary<Key, string>(); public bool Changed; bool applied;
        public bool Any { get { return By.Count > 0 || applied; } } // Where the part begins, or -1. A file can have the same sign in its own text, and then it is not a part
        static int Cut(string name) { int i = name.IndexOf(Sep); if (i < 0) return -1; foreach (string k in Kinds) if (string.CompareOrdinal(name, i + 1, k, 0, k.Length) == 0 && i + 1 + k.Length < name.Length && name[i + 1 + k.Length] == ':') return i; return -1; }
        public static bool IsPart(string name) { return Cut(name) >= 0; } public static string Base(string name) { int i = Cut(name); return i < 0 ? name : name.Substring(0, i); }
        public static string Text(string name)
        {
            int i = Cut(name); if (i < 0) return name.IndexOf(Sep) < 0 ? name : name.Replace(Sep, ' '); string b = name.Substring(0, i).Trim(), p = name.Substring(i + 1); int j = p.IndexOf(':'); string kind = p.Substring(0, j), v = p.Substring(j + 1);
            return (b.Length == 0 ? "No name" : b) + ", " + (v.Length == 0 ? none[Array.IndexOf(Kinds, kind)] : (v == Several ? "several values" : (v == Unread ? "not read" : v)));
        }
        static Key KeyOf(Meta m, string kind) { Key k = Key.New(); k.Add(kind); foreach (string s in new string[] { m.Study, m.Series, m.Station, m.Get(0x00080070), m.Modality, m.Date, m.PatientId, m.Patient, m.Sop, m.Ts, m.Description }) { k.Add(s); k.Add("|"); } return k; }
        string Place(Meta m) { string kind, v; if (!By.TryGetValue(m.Named, out kind)) return null; if (kind == "station") v = m.Station; else if (!values.TryGetValue(KeyOf(m, kind), out v)) v = Unread; return m.Named + Sep + kind + ":" + v.Replace(Sep, ' '); }
        // Marks the files in the list. Nothing may be sent meanwhile
        public void Apply(Catalog c) { if (!Any) return; Dictionary<string, string> same = new Dictionary<string, string>(StringComparer.Ordinal); foreach (Meta m in c.Metas) { string p = Place(m), o; if (p != null) { if (!same.TryGetValue(p, out o)) same[p] = o = p; p = o; } m.place = p; } c.Resum(); applied = By.Count > 0; }
        // Reads what is not known yet. Up to three images of a series, or all when the series has no ID. A series with different values becomes a part of its own
        public void Read(Catalog c, Job job)
        {
            Dictionary<Meta, string> want = new Dictionary<Meta, string>(); foreach (Meta m in c.Metas) { string kind; if (m.Files > 0 && By.TryGetValue(m.Named, out kind) && kind != "station" && !values.ContainsKey(KeyOf(m, kind))) want[m] = kind; } if (want.Count == 0) return;
            Dictionary<Meta, int> at = new Dictionary<Meta, int>(); List<Rec> read = new List<Rec>(); List<string> kinds = new List<string>(); Dictionary<Meta, string> got = new Dictionary<Meta, string>(); string root = c.Root.TrimEnd('\\') + "\\", twins = c.Picks == null || c.Picks.Folder.Length == 0 ? "" : Win.Join(c.Picks.Folder, "");   // copies with new image IDs have the same folders as their originals
            foreach (Rec r in c.Files)
            {
                string kind; if (job.Stop) return; if (!r.Ok || r.M == null || !want.TryGetValue(r.M, out kind)) continue; if (kind == "folder") { if (twins.Length > 0 && c.Picks.Inside(r.Dir)) { string e = Win.Join(r.Dir, "").Substring(twins.Length); int f = e.IndexOf('\\'); Join(got, r.M, f < 0 ? "" : e.Substring(0, f)); continue; } string d = r.Dir.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? r.Dir.Substring(root.Length) : (r.Dir.Length < root.Length ? "" : r.Dir); int i = d.IndexOf('\\', Math.Min(d.Length, d.StartsWith("\\\\") ? 2 : 0)); if (i > 0 && !d.StartsWith("\\\\") && d.IndexOf(':') != 1) d = d.Substring(0, i); Join(got, r.M, d); continue; }
                int n; at.TryGetValue(r.M, out n); at[r.M] = n + 1; if (r.M.Series.Length == 0 || n == 0 || n == r.M.Files / 2 || n == r.M.Files - 1) { read.Add(r); kinds.Add(kind); }
            }
            string[] v = new string[read.Count]; int next = -1; job.Done = 0; job.Total = read.Count; Job.All(Math.Min(16, Math.Max(1, read.Count)), delegate(int q) { Head h = new Head(); while (!job.Stop) { int i = Interlocked.Increment(ref next); if (i >= read.Count) return; string[] x = ClueJob.Values(read[i], h); if (x != null) v[i] = x[kinds[i] == "serial" ? 3 : (kinds[i] == "address" ? 0 : 4)].Replace(Sep, ' '); Interlocked.Increment(ref job.Done); } });
            if (job.Stop) return; HashSet<Meta> bad = new HashSet<Meta>(); for (int i = 0; i < read.Count; i++) if (v[i] == null) bad.Add(read[i].M); else Join(got, read[i].M, v[i]);
            foreach (KeyValuePair<Meta, string> k in got) if (!bad.Contains(k.Key)) values[KeyOf(k.Key, want[k.Key])] = k.Value; Changed = true;
        }
        static void Join(Dictionary<Meta, string> d, Meta m, string v) { string o; if (!d.TryGetValue(m, out o)) d[m] = v; else if (o != v) d[m] = Several; }
        static string FileOf(string home) { return Win.Join(home, "split names.txt"); } static string E(string s) { return s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n"); }
        static string D(string s) { if (s.IndexOf('\\') < 0) return s; StringBuilder b = new StringBuilder(); for (int i = 0; i < s.Length; i++) { if (s[i] != '\\') { b.Append(s[i]); continue; } char n = s[++i]; b.Append(n == 't' ? '\t' : (n == 'r' ? '\r' : (n == 'n' ? '\n' : n))); } return b.ToString(); }
        public string Pack() { StringBuilder b = new StringBuilder(); foreach (KeyValuePair<string, string> k in By) b.Append("split\t").Append(E(k.Key)).Append('\t').Append(k.Value).Append("\r\n"); foreach (KeyValuePair<string, string> k in Links) b.Append("link\t").Append(E(k.Key)).Append('\t').Append(E(k.Value)).Append("\r\n"); foreach (KeyValuePair<Key, string> k in values) b.Append("value\t").Append(k.Key.ToString()).Append('\t').Append(E(k.Value)).Append("\r\n"); return b.Append("end\r\n").ToString(); }
        public void Save() { if (Home.Length == 0) return; if (By.Count == 0 && Links.Count == 0 && !File.Exists(FileOf(Home))) { Changed = false; return; } Saver.Write(FileOf(Home), Pack()); Changed = false; }
        // Names that are split in any archive. root has one folder for each. The links of the parts belong to that archive, but elsewhere the name alone does not tell which clinic it is either
        internal static HashSet<string> Everywhere(string root)
        {
            HashSet<string> o = new HashSet<string>(StringComparer.Ordinal); if (root.Length == 0 || !Directory.Exists(root)) return o;
            foreach (string d in Directory.GetDirectories(root)) { string f = FileOf(d); if (!File.Exists(f)) continue; string t; try { t = File.ReadAllText(f); } catch (Exception e) { throw new DmException("The list of split clinic names cannot be read: " + f + ". " + e.Message); } foreach (string x in t.Split('\n')) { string[] p = x.TrimEnd('\r').Split('\t'); if (p[0] == "split" && p.Length > 1) o.Add(D(p[1])); } } return o;
        }
        // The clinic of one file, when the name and the part it belongs to are known here. null = not known
        internal string ClinicOf(Head h, string name, string rel)
        {
            string kind, c; if (!By.TryGetValue(name, out kind)) return null; string v; if (kind == "folder") { int i = rel.IndexOf('\\'); v = i > 0 ? rel.Substring(0, i) : ""; } else v = h.Str(kind == "station" ? 0x00081010u : (kind == "serial" ? 0x00181000u : (kind == "address" ? 0x00080081u : 0x00080090u)));
            v = (v ?? "").Replace("\r", " ").Replace("\n", " ").Replace(Sep, ' ').Trim(); return Links.TryGetValue(name + Sep + kind + ":" + v, out c) && c.Length > 0 ? c : null;
        }
        // A damaged file is an error: without it images could get the wrong clinic
        public static Splits Load(string home)
        {
            Splits s = new Splits(); s.Home = home; string f = FileOf(home); return File.Exists(f) ? Parse(home, File.ReadAllText(f), f) : s;
        }
        // The same text from somewhere else, such as the database. Nothing is saved
        public static Splits Parse(string home, string text, string f)
        {
            Splits s = new Splits(); s.Home = home; bool end = false; try { foreach (string x in text.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None)) { string[] p = x.Split('\t'); if (p[0] == "split") { if (Array.IndexOf(Kinds, p[2]) < 0) throw new InvalidDataException(); s.By[D(p[1])] = p[2]; } else if (p[0] == "link") s.Links[D(p[1])] = D(p[2]); else if (p[0] == "value") s.values[Key.Parse(p[1])] = D(p[2]); else if (p[0] == "end") end = true; } } catch (Exception) { end = false; }
            if (!end) throw new DmException("The list of split clinic names is damaged: " + f + ". Without it images could get the wrong clinic. Delete the file and split the names under Clinics again"); return s;
        }
        // The parts of a name with their number of files, for choosing how to split it. Only what is in the list of files
        public static int Stations(Catalog c, string name) { HashSet<string> h = new HashSet<string>(StringComparer.Ordinal); foreach (Meta m in c.Metas) if (m.Files > 0 && m.Named == name) h.Add(m.Station); return h.Count; }
        internal void Drop(string name) { By.Remove(name); foreach (string k in Links.Keys.Where(delegate(string x) { return IsPart(x) && Base(x) == name; }).ToArray()) Links.Remove(k); }
        internal Splits Copy() { Splits s = new Splits(); s.Home = Home; s.applied = applied; foreach (KeyValuePair<string, string> k in By) s.By[k.Key] = k.Value; foreach (KeyValuePair<string, string> k in Links) s.Links[k.Key] = k.Value; foreach (KeyValuePair<Key, string> k in values) s.values[k.Key] = k.Value; return s; }
    }
    // Splits a name, or puts it together again when by is empty. The list on the disk is written before the files are marked
    public sealed class SplitJob : Job
    {
        readonly Catalog c; readonly string name, by; public Splits Result; public List<NameRow> Names; public Dictionary<string, int[]> Now2; public Likeness Eye; readonly MatchRule rule; readonly Dictionary<string, string> links;
        public SplitJob(Catalog c, Splits s, Board b, string name, string by, MatchRule rule) { this.c = c; this.name = name; this.by = by; this.rule = rule; Result = s.Copy(); Result.Links = b.Parts(); links = new Dictionary<string, string>(b.Links, StringComparer.Ordinal); Title = by.Length > 0 ? "Splitting the name" : "Putting the name together"; }
        protected override void Run()
        {
            if (by.Length > 0 && Array.IndexOf(Splits.Kinds, by) < 0) throw new DmException("Unknown way to split"); Result.Drop(name); if (by.Length > 0) Result.By[name] = by; Result.Read(c, this); if (Stop) return; Result.Save(); Result.Apply(c);
            foreach (string k in links.Keys.Where(Splits.IsPart).ToArray()) links.Remove(k); foreach (KeyValuePair<string, string> k in Result.Links) links[k.Key] = k.Value; Names = Dm.Names.Of(c, links, rule, out Eye); Now2 = c.Progress();
        }
    }
    // One study in the table of clues. The texts that end with T say which clinic a value points at
    public sealed class ClueRow
    {
        public string Date { get; internal set; } public string Address { get; internal set; } public string Station { get; internal set; } public string Device { get; internal set; } public string Serial { get; internal set; } public string Vet { get; internal set; } public string Department { get; internal set; } public string Operator { get; internal set; } public string Performer { get; internal set; } public string Study { get; internal set; } public string Kind { get; internal set; } public string Folder { get; internal set; } public string Path { get; internal set; }
        public string AddressT { get; internal set; } public string StationT { get; internal set; } public string SerialT { get; internal set; } public string VetT { get; internal set; } public string FolderT { get; internal set; } public bool Any { get { return AddressT != null || StationT != null || SerialT != null || VetT != null || FolderT != null; } }
    }
    // A name that is saved for all archives, for the list of them
    public sealed class SavedRow : Row { bool on; public bool On { get { return on; } set { if (on == value) return; on = value; P("On"); } } public string Name { get; internal set; } public string Clinic { get; internal set; } public int Files { get; internal set; } public bool First { get; internal set; } public string Shown { get { return Name.Length == 0 ? "(no name in the files)" : Name; } } public string Here { get { return Files > 0 ? GroupRow.Many(Files, "file") : "Not in these files"; } } }
    public sealed class CluePoint { public string Clinic { get; internal set; } public string Why { get; internal set; } public int Weight; public bool Strong { get; internal set; } }
    // Reads the tags of some images with one name, spread over dates, devices and folders, and of some images of the clinics it may belong to. No images are shown and nothing is changed
    public sealed class ClueJob : Job
    {
        static readonly uint[] tags = { 0x00080081, 0x00081010, 0x00081090, 0x00181000, 0x00080090, 0x00081040, 0x00081070, 0x00081050 }; static readonly ConcurrentDictionary<string, string[]> cache = new ConcurrentDictionary<string, string[]>(StringComparer.Ordinal);
        readonly Catalog c; readonly string name; readonly Dictionary<string, string> map; readonly int most; public readonly List<ClueRow> Rows = new List<ClueRow>(); public readonly List<CluePoint> Points = new List<CluePoint>(); public int Studies, Images, Read, Devices, Unread; public volatile bool Enough;   /* the user does not want to wait: use what has been read */
        public ClueJob(Catalog c, string name, Dictionary<string, string> map, int most) { this.c = c; this.name = name; this.map = map; this.most = most; Title = "Looking for clues"; }
        internal static string[] Values(Rec r, Head h) { string p = r.Path; string[] v; if (cache.TryGetValue(p, out v)) return v; if (h.Load(p) == Kind.NoAccess) return null; v = new string[tags.Length]; for (int i = 0; i < v.Length; i++) v[i] = (h.Str(tags[i]) ?? "").Replace("\r", " ").Replace("\n", " ").Trim(); if (cache.Count > 20000) cache.Clear(); cache[p] = v; return v; }
        void ReadAll(List<Rec> l, string[][] v, int from, int to) { int next = from - 1; All(Math.Min(8, Math.Max(1, to - from)), delegate(int k) { Head h = new Head(); while (!Stop) { int i = Interlocked.Increment(ref next); if (i >= to) return; v[i] = Values(l[i], h); } }); }
        // One study from each device in turn, with the dates of each device spread out
        static List<Meta> Spread(List<Meta> l, int max)
        {
            List<List<Meta>> by = l.GroupBy(delegate(Meta m) { return m.Station + "\n" + m.Get(0x00080070); }).Select(delegate(IGrouping<string, Meta> g) { List<Meta> s = g.OrderBy(delegate(Meta m) { return m.Date; }, StringComparer.Ordinal).ToList(), o = new List<Meta>(s.Count); int n = s.Count, step = Math.Max(1, (int)(n * 0.618)); while (n > 1 && Gcd(step, n) != 1) step++; for (int i = 0, k = 0; i < n; i++, k = (k + step) % n) o.Add(s[k]); return o; }).OrderByDescending(delegate(List<Meta> x) { return x.Count; }).ToList();
            List<Meta> r = new List<Meta>(); for (int i = 0; r.Count < max; i++) { bool any = false; foreach (List<Meta> g in by) if (i < g.Count && r.Count < max) { r.Add(g[i]); any = true; } if (!any) break; } return r;
        }
        static int Gcd(int a, int b) { while (b != 0) { int t = a % b; a = b; b = t; } return a; }
        protected override void Run()
        {
            string own; if (!map.TryGetValue(name, out own)) own = ""; Dictionary<string, HashSet<string>> places = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase), adr = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase), ser = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase), vet = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase), word = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal); Dictionary<string, int> many = StationJob.Count(map); Dictionary<Key, Meta> mine = new Dictionary<Key, Meta>(); List<Meta> parts = new List<Meta>(); Dictionary<string, List<Meta>> others = new Dictionary<string, List<Meta>>(StringComparer.Ordinal); HashSet<string> st = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Meta m in c.Metas) { if (m.Files == 0 || m.Place != name) continue; Images += m.Files; parts.Add(m); Key k = m.StudyKey; if (!mine.ContainsKey(k)) mine[k] = m; if (StationJob.Useful(m.Station)) st.Add(m.Station); } Studies = mine.Count; Dictionary<string, long> size = new Dictionary<string, long>(StringComparer.Ordinal); HashSet<string> shares = new HashSet<string>(StringComparer.Ordinal);
            foreach (Meta m in c.Metas) { if (Stop) return; if (m.Files == 0 || m.Place == name) continue; string k; if (!map.TryGetValue(m.Place, out k)) continue; long n; size.TryGetValue(k, out n); size[k] = n + m.Files; if (!StationJob.Says(m.Place, k)) continue; if (StationJob.Useful(m.Station)) StationJob.Put(places, m.Station, k); bool near = st.Count > 0 && st.Contains(m.Station); if (near) shares.Add(k); List<Meta> l; if (!others.TryGetValue(k, out l)) others[k] = l = new List<Meta>(); if (l.Count < 3) { if (l.Count == 0 || n % 7 == 0) l.Add(m); } else if (near && !st.Contains(l[2].Station)) l[2] = m; }
            // Which images are read: all when they are few, one of each study when there are many studies, otherwise some of each
            Dictionary<Meta, int> want = new Dictionary<Meta, int>(), back = new Dictionary<Meta, int>(); List<Meta> order = Images <= 10 ? parts : (Studies >= 10 ? Spread(mine.Values.ToList(), most) : Spread(parts, 40)); int each = Images <= 10 ? 10 : (Studies >= 10 ? 1 : Math.Max(1, (int)Math.Ceiling(10.0 / order.Count))); foreach (Meta m in order) want[m] = each;
            Dictionary<Meta, string> whose = new Dictionary<Meta, string>(); foreach (string k in others.Keys.OrderByDescending(delegate(string x) { return (shares.Contains(x) ? 1L << 40 : 0) + (x == own ? 1L << 41 : 0) + size[x]; }).Take(30)) foreach (Meta m in others[k]) { back[m] = 1; whose[m] = k; }
            Dictionary<Meta, List<Rec>> got = new Dictionary<Meta, List<Rec>>(); List<Rec> theirs = new List<Rec>(); int left = want.Values.Sum() + back.Count; foreach (Rec r in c.Files) { if (Stop) return; if (left <= 0) break; if (!r.Ok || r.Dup) continue; int n; if (want.TryGetValue(r.M, out n)) { if (n == 0) continue; want[r.M] = n - 1; left--; List<Rec> l; if (!got.TryGetValue(r.M, out l)) got[r.M] = l = new List<Rec>(); l.Add(r); } else if (back.TryGetValue(r.M, out n) && n > 0) { back[r.M] = 0; left--; theirs.Add(r); } }
            List<Rec> read = new List<Rec>(); foreach (Meta m in order) { List<Rec> l; if (got.TryGetValue(m, out l)) read.AddRange(l); } if (read.Count > Math.Max(most, 10)) read.RemoveRange(Math.Max(most, 10), read.Count - Math.Max(most, 10)); Total = read.Count;
            string[][] v = new string[read.Count][], w = new string[theirs.Count][]; int done = 0; while (done < read.Count && !Stop && !Enough) { int to = Math.Min(read.Count, done == 0 ? 12 : done + 8); ReadAll(read, v, done, to); done = to; Done = done; int useful = 0; for (int i = 0; i < done; i++) if (v[i] != null && (v[i][0].Length > 0 || v[i][3].Length > 0)) useful++; if (most <= 40 && done >= 12 && useful >= 8) break; } Read = done; ReadAll(theirs, w, 0, theirs.Count); if (Stop) return;
            // What the other clinics have. A value that several clinics have says nothing
            for (int i = 0; i < theirs.Count; i++) if (w[i] != null) { string k = whose[theirs[i].M]; StationJob.Put(adr, w[i][0], k); StationJob.Put(ser, w[i][3], k); StationJob.Put(vet, w[i][4], k); }
            Likeness eye = new Likeness(); List<string> clinics = others.Keys.ToList(); eye.Learn(clinics.Select(delegate(string x) { return eye.Split(x); }).ToList()); foreach (string k in clinics) foreach (string x in Likeness.Telling(eye, k)) StationJob.Put(word, x, k); Func<Dictionary<string, HashSet<string>>, string, string> At = delegate(Dictionary<string, HashSet<string>> map2, string value) { return StationJob.Other(map2, value, "", size, many, true); };
            Dictionary<string, HashSet<string>> why = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal); HashSet<string> dev = new HashSet<string>(StringComparer.OrdinalIgnoreCase); Func<string, string, string> hit = delegate(string clinic, string what) { if (clinic == null) return null; HashSet<string> h; if (!why.TryGetValue(clinic, out h)) why[clinic] = h = new HashSet<string>(StringComparer.Ordinal); h.Add(what); return "Points at " + clinic; };
            Func<string, string> words = delegate(string s) { foreach (string x in Likeness.Telling(eye, s)) { string k = At(word, x); if (k != null) return k; } return null; }; string root = c.Root.TrimEnd('\\') + "\\";
            for (int i = 0; i < done; i++)
            {
                Rec r = read[i]; string[] x = v[i]; if (x == null) { Unread++; x = tags.Select(delegate(uint t) { return ""; }).ToArray(); } ClueRow o = new ClueRow(); string d = r.M.Date; o.Date = d.Length == 8 ? d.Substring(0, 4) + "-" + d.Substring(4, 2) + "-" + d.Substring(6) : d; o.Address = x[0]; o.Station = x[1].Length > 0 ? x[1] : r.M.Station; o.Device = (r.M.Get(0x00080070) + " " + x[2]).Trim(); o.Serial = x[3]; o.Vet = x[4].Replace("^", " ").Trim(); o.Department = x[5]; o.Operator = x[6].Replace("^", " ").Trim(); o.Performer = x[7].Replace("^", " ").Trim(); o.Study = r.M.Description; o.Kind = r.M.Modality; o.Path = r.Path; o.Folder = r.Dir.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? r.Dir.Substring(root.Length) : r.Dir; if (x[3].Length > 0) dev.Add(x[3]);
                o.SerialT = hit(At(ser, x[3]), "same device"); string full = At(adr, x[0]); o.AddressT = full != null ? hit(full, StationJob.Street(x[0]) ? "address" : "town") : hit(words(x[0]), "town"); o.StationT = StationJob.Useful(o.Station) ? hit(At(places, o.Station), "same station") : null; o.VetT = hit(At(vet, x[4]), "same vet"); o.FolderT = hit(words(o.Folder), "folder name"); Rows.Add(o);
            }
            Devices = dev.Count; string[] kinds = { "same device", "address", "same station", "same vet", "town", "folder name" }; foreach (KeyValuePair<string, HashSet<string>> k in why) { CluePoint p = new CluePoint(); p.Clinic = k.Key; string[] f = kinds.Where(delegate(string x) { return k.Value.Contains(x); }).ToArray(); p.Why = string.Join(", ", f); foreach (string x in f) p.Weight += x == "same device" || x == "address" ? 3 : (x == "same station" ? 2 : 1); p.Strong = k.Value.Contains("same device") || k.Value.Contains("address"); Points.Add(p); } Points.Sort(delegate(CluePoint a, CluePoint b) { return b.Weight.CompareTo(a.Weight); });
        }
    }
}
