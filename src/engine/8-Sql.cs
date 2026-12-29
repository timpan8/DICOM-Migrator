namespace Dm
{
    using System.Data;
    using System.Data.Common;
    using System.Reflection;
    using System.Security;

    // The copy in SQL Server. The files of the program on this computer are always the truth for a job that runs. This follows them and never makes anyone wait
    public sealed class SqlAt
    {
        public string Server = "", Database = "", User = ""; public SecureString Password; public bool Encrypt = true, Trust;   // User: empty = the Windows account
        public string File = "";   // the built-in database. Then nothing else is used
        public string Name { get { return File.Length > 0 ? File : Database + " on " + Server; } }
        public SqlAt Copy() { return (SqlAt)MemberwiseClone(); }
        // What is wrong with what was filled in, or ""
        public string Bad()
        {
            if (File.Length > 0) { string w = SqlLite.Missing(); return w.Length > 0 ? w + "." : SqlLite.Place(File); } if (Server.Trim().Length == 0) return "Fill in the server."; if (Database.Trim().Length == 0) return "Fill in the database."; if (Server.Length > 256 || Server.IndexOfAny(new char[] { ';', '"', '\'', '=', '\r', '\n', '\0' }) >= 0) return "The server name has a character that cannot be used."; if (Database.Length > 128 || Database.IndexOf('\0') >= 0) return "The database name is too long.";
            switch (Database.Trim().ToLowerInvariant()) { case "master": case "model": case "msdb": case "tempdb": return "That database belongs to SQL Server itself. Choose one of its own for DICOM Migrator."; }
            if (User.Length > 0 && Password == null) return "Fill in the password."; return "";
        }
    }

    // Half of a letter pair, which odd file names can have, would come back as another letter. It is written as a mark and its number. So are three letters that SQLite does not keep
    public static class SqlOdd
    {
        const char Mark = '\uF8FF'; static bool Half(string s, int i) { char c = s[i]; if (c >= 0xFFFE || c == 0xFEFF) return true; return c >= 0xD800 && c <= 0xDFFF && !(c <= 0xDBFF && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) && !(c >= 0xDC00 && i > 0 && char.IsHighSurrogate(s[i - 1])); }
        public static bool Is(string s) { for (int i = 0; i < s.Length; i++) if (s[i] == Mark || Half(s, i)) return true; return false; }
        // The most that still fits in n letters when it is saved, so what comes back is what H was made from
        public static string Cut(string s, int n) { if (s.Length > n) s = s.Substring(0, n); if (s.Length * 5 <= n || !Is(s)) return s; int z = 0, i = 0; for (; i < s.Length; i++) { z += s[i] == Mark || Half(s, i) ? 5 : 1; if (z > n) break; } if (i == s.Length) return s; if (i > 0 && char.IsHighSurrogate(s[i - 1])) i--; return s.Substring(0, i); }
        public static string To(string s) { if (!Is(s)) return s; StringBuilder b = new StringBuilder(); for (int i = 0; i < s.Length; i++) if (s[i] == Mark || Half(s, i)) b.Append(Mark).Append(((int)s[i]).ToString("X4", CultureInfo.InvariantCulture)); else b.Append(s[i]); return b.ToString(); }
        public static string From(string s) { if (s.IndexOf(Mark) < 0) return s; StringBuilder b = new StringBuilder(); for (int i = 0; i < s.Length; i++) { int n; if (s[i] == Mark && i + 4 < s.Length && int.TryParse(s.Substring(i + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out n)) { b.Append((char)n); i += 4; } else b.Append(s[i]); } return b.ToString(); }
    }

    // One row on its way to or from the database. H: a number for the content, so rows that are the same are left alone
    public sealed class SqlRow { public Key K; public object[] V; public long H; public object this[int i] { get { object o = V[i]; return o is DBNull ? null : o; } } public string Text(int i) { return this[i] as string ?? ""; } public long Num(int i) { object o = this[i]; return o == null ? 0 : Convert.ToInt64(o, CultureInfo.InvariantCulture); } public Key KeyAt(int i) { return SqlTab.KeyOf(this[i] as byte[]); } }

    // One table. All tables have the archive, a key of 16 bytes, the content, H, who wrote it and a number that grows with every change
    public sealed class SqlTab
    {
        public readonly string Name; public readonly bool Pacs; public readonly string[] Cols, Types; readonly bool[] late; readonly int[] max;   // late: not part of H, and never replaced by nothing
        SqlTab(string name, bool pacs, params string[] cols)
        {
            Name = name; Pacs = pacs; int n = cols.Length; Cols = new string[n]; Types = new string[n]; late = new bool[n]; max = new int[n];
            for (int i = 0; i < n; i++) { string[] p = cols[i].Split(' '); Cols[i] = p[0]; late[i] = p.Length > 2; string t = p[1]; if (t[0] == 'n' && char.IsDigit(t[1])) { max[i] = int.Parse(t.Substring(1), CultureInfo.InvariantCulture); t = "nvarchar(" + max[i] + ")"; } else if (t == "text") t = "nvarchar(max)"; else if (t == "key") t = "binary(16)"; else if (t == "bytes") t = "varbinary(max)"; else if (t == "time") t = "datetime2(0)"; Types[i] = t; }
        }
        public string Fit(int i, string s) { return max[i] > 0 && s.Length > max[i] ? s.Substring(0, max[i]) : s; }
        public bool Late(int i) { return late[i]; }
        public Type Net(int i) { string t = Types[i]; return t.StartsWith("nvarchar", StringComparison.Ordinal) ? typeof(string) : t.StartsWith("binary", StringComparison.Ordinal) || t.StartsWith("varbinary", StringComparison.Ordinal) ? typeof(byte[]) : t == "bigint" ? typeof(long) : t == "int" ? typeof(int) : t == "tinyint" ? typeof(byte) : t == "bit" ? typeof(bool) : typeof(DateTime); }
        public static byte[] Bytes(Key k) { byte[] b = new byte[16]; BitConverter.GetBytes(k.A).CopyTo(b, 0); BitConverter.GetBytes(k.B).CopyTo(b, 8); return b; }
        public static Key KeyOf(byte[] b) { Key k = new Key(); if (b != null && b.Length == 16) { k.A = BitConverter.ToUInt64(b, 0); k.B = BitConverter.ToUInt64(b, 8); } return k; }
        public static Key KeyOf(params string[] s) { Key k = Key.New(); foreach (string x in s) k.Add(x); return k; }
        static ulong Mix(ulong h, ulong x) { h = (h ^ x) * 0x9E3779B97F4A7C15UL; return h ^ h >> 29; }
        // Texts that are too long are cut. The one who needs all of it keeps it in a column without limit
        public SqlRow Row(Key k, params object[] v)
        {
            SqlRow r = new SqlRow(); r.K = k; r.V = v; ulong h = 14695981039346656037UL;
            for (int i = 0; i < v.Length; i++)
            {
                object o = v[i]; string s = o as string; if (s != null && max[i] > 0) v[i] = s = SqlOdd.Cut(s, max[i]); if (late[i]) continue; h = Mix(h, (ulong)i + 1); if (o == null) continue; if (s != null) { Key x = Key.New(); x.Add(s); h = Mix(h, x.A ^ x.B * 3 + 1); continue; }
                byte[] b = o as byte[]; if (b != null) { Key x = Key.New(); x.Add(b, 0, b.Length); h = Mix(h, x.A ^ x.B * 5 + 2); continue; } if (o is DateTime) { h = Mix(h, (ulong)((DateTime)o).Ticks); continue; } if (o is bool) { h = Mix(h, (bool)o ? 7UL : 3UL); continue; } h = Mix(h, (ulong)Convert.ToInt64(o, CultureInfo.InvariantCulture) + 11);
            }
            r.H = (long)h; return r;
        }
        // Is it what was written? A row whose content does not fit its H was changed by something else than this program
        public bool Whole(SqlRow r) { object[] v = new object[r.V.Length]; for (int i = 0; i < v.Length; i++) v[i] = r[i]; return Row(r.K, v).H == r.H; }
        // ClinicKey and Place: the clinic name as the pages know it. A name that is split has one for each part. Institution: what the file says
        static string[] SetCols() { List<string> l = new List<string>(); l.Add("ClinicKey key"); foreach (string s in Tags19) l.Add(s + " n400"); l.Add("Full bytes"); l.Add("Place text"); l.Add("Images int"); return l.ToArray(); }
        // The same order as Meta.T
        public static readonly string[] Tags19 = { "TransferSyntax", "CharacterSet", "SopClass", "StudyDate", "AccessionNumber", "Modality", "Manufacturer", "Institution", "Station", "StudyDescription", "SeriesDescription", "PatientName", "PatientId", "BirthDate", "Sex", "PatientHistoryIds", "OtherPatientName", "StudyUid", "SeriesUid" };
        public static readonly SqlTab Folders = new SqlTab("Folders", false, "Path text", "Outside bit"), Sets = new SqlTab("Sets", false, SetCols()),
            Files = new SqlTab("Files", false, "FolderKey key", "SetKey key", "ImageKey key", "Name n1300", "Size bigint", "Written bigint", "Kind tinyint", "Marks tinyint", "Why n400", "Proof bigint"),
            ImageIds = new SqlTab("ImageIds", false, "Uid n128"), Status = new SqlTab("Status", true, "State tinyint", "Mark bigint", "Error n400", "Answer n400 late", "SentAt time late"),
            Corrections = new SqlTab("Corrections", false, "State tinyint", "Num bigint", "CopySum bigint", "Root text", "Path text late", "Proof bigint", "OverProof bigint", "OverSum bigint", "Need n400"),
            Typed = new SqlTab("TypedValues", false, "Text text"), Clinics = new SqlTab("ClinicNames", false, "Name text", "Clinic text"), Aes = new SqlTab("AeTitles", true, "Clinic text", "Ae n64", "LeftOut bit"), Rules = new SqlTab("Rules", false, "Body text"), Splits = new SqlTab("SplitNames", false, "Body text"), Holds = new SqlTab("Holds", false, "Sum bigint", "Body bytes late"),
            Jobs = new SqlTab("Jobs", true, "What n64", "Title n400", "Note text", "Result tinyint", "StartedAt time", "Seconds int", "N1 bigint", "N2 bigint", "N3 bigint", "N4 bigint", "N5 bigint", "N6 bigint"), Tags = new SqlTab("Tags", false, "BaseKey key", "Size bigint", "Written bigint", "Body bytes"), TagBases = new SqlTab("TagBases", false, "Body bytes"), Settings = new SqlTab("Settings", false, "Computer n128", "SavedAt time late", "Body text"),
            Events = new SqlTab("Events", false, "At time", "Level n16", "UserName n128", "Text text");
        public static readonly SqlTab[] All = { Folders, Sets, Files, ImageIds, Status, Corrections, Typed, Clinics, Aes, Splits, Rules, Holds, Jobs, Settings, TagBases, Tags, Events };
        static string Q(string s) { return "[" + s + "]"; }
        // Capitals and accents always count in the texts, whatever the database is set to
        public string Type(int i) { return Types[i] + (Types[i].StartsWith("nvarchar", StringComparison.Ordinal) ? " COLLATE Latin1_General_100_BIN2" : ""); }
        public string Create() { StringBuilder b = new StringBuilder("CREATE TABLE dicom." + Q(Name) + " (ArchiveNo int NOT NULL, " + (Pacs ? "PacsNo int NOT NULL, " : "") + "K binary(16) NOT NULL"); for (int i = 0; i < Cols.Length; i++) b.Append(", " + Q(Cols[i]) + " " + Type(i) + " NULL"); return b.Append(", H bigint NOT NULL, ByNo int NOT NULL, Rv rowversion NOT NULL, CONSTRAINT PK_dicom_" + Name + " PRIMARY KEY CLUSTERED (ArchiveNo, " + (Pacs ? "PacsNo, " : "") + "K))").ToString(); }
        public string Temp() { StringBuilder b = new StringBuilder("CREATE TABLE #" + Name + " (K binary(16) NOT NULL"); for (int i = 0; i < Cols.Length; i++) b.Append(", " + Q(Cols[i]) + " " + Type(i) + " NULL"); return b.Append(", H bigint NOT NULL)").ToString(); }
        string Where { get { return "t.ArchiveNo = @a" + (Pacs ? " AND t.PacsNo = @p" : ""); } }
        public string Update() { StringBuilder b = new StringBuilder("UPDATE t SET "); for (int i = 0; i < Cols.Length; i++) b.Append(late[i] ? "t." + Q(Cols[i]) + " = COALESCE(s." + Q(Cols[i]) + ", t." + Q(Cols[i]) + "), " : "t." + Q(Cols[i]) + " = s." + Q(Cols[i]) + ", "); return b.Append("t.H = s.H, t.ByNo = @me FROM dicom." + Q(Name) + " AS t INNER JOIN #" + Name + " AS s ON t.K = s.K WHERE " + Where + " AND t.H <> s.H").ToString(); }
        public string Insert() { string c = "", d = ""; foreach (string x in Cols) { c += Q(x) + ", "; d += "s." + Q(x) + ", "; } return "INSERT INTO dicom." + Q(Name) + " (ArchiveNo, " + (Pacs ? "PacsNo, " : "") + "K, " + c + "H, ByNo) SELECT @a, " + (Pacs ? "@p, " : "") + "s.K, " + d + "s.H, @me FROM #" + Name + " AS s WHERE NOT EXISTS (SELECT 1 FROM dicom." + Q(Name) + " AS t WHERE " + Where + " AND t.K = s.K)"; }
        public string Delete() { return "DELETE t FROM dicom." + Q(Name) + " AS t INNER JOIN #Gone AS s ON t.K = s.K WHERE " + Where; }
        public string Some(int n) { StringBuilder b = new StringBuilder("SELECT t.K"); foreach (string c in Cols) b.Append(", t." + Q(c)); b.Append(", t.H FROM dicom." + Q(Name) + " AS t WHERE " + Where + " AND t.K IN (@k0"); for (int i = 1; i < n; i++) b.Append(", @k" + i); return b.Append(")").ToString(); }
        public string Keys() { return "SELECT t.K, t.H FROM dicom." + Q(Name) + " AS t WHERE " + Where; }
        public string Read() { StringBuilder b = new StringBuilder("SELECT t.K"); foreach (string c in Cols) b.Append(", t." + Q(c)); return b.Append(", t.H FROM dicom." + Q(Name) + " AS t WHERE " + Where + " AND t.Rv > CAST(@rv AS binary(8)) AND t.ByNo <> @me").ToString(); }
    }

    // Everything that makes the tables and views.  Also used by the tests
    public static class SqlText
    {
        public const int Version = 1; public const string Schema = "CREATE SCHEMA dicom";
        const string T = " COLLATE Latin1_General_100_BIN2";
        public static List<string> Tables()
        {
            List<string> l = new List<string>(); l.Add("CREATE TABLE dicom.Info (One tinyint NOT NULL CONSTRAINT PK_dicom_Info PRIMARY KEY CONSTRAINT CK_dicom_Info CHECK (One = 1), Id uniqueidentifier NOT NULL, Version int NOT NULL, MadeAt datetime2(0) NOT NULL)");
            l.Add("CREATE TABLE dicom.Computers (ComputerNo int IDENTITY(1,1) NOT NULL CONSTRAINT PK_dicom_Computers PRIMARY KEY, Id nvarchar(64)" + T + " NOT NULL CONSTRAINT UQ_dicom_Computers UNIQUE, Name nvarchar(128)" + T + " NOT NULL, UserName nvarchar(128)" + T + " NOT NULL, SeenAt datetime2(0) NOT NULL)");
            l.Add("CREATE TABLE dicom.Archives (ArchiveNo int IDENTITY(1,1) NOT NULL CONSTRAINT PK_dicom_Archives PRIMARY KEY, Id nvarchar(64)" + T + " NOT NULL CONSTRAINT UQ_dicom_Archives UNIQUE, RootKey binary(16) NOT NULL CONSTRAINT UQ_dicom_ArchiveRoot UNIQUE, Root nvarchar(max)" + T + " NOT NULL, OwnerNo int NOT NULL, HolderNo int NULL, Since datetime2(0) NULL, Beat datetime2(0) NULL, Scanned bigint NOT NULL CONSTRAINT DF_dicom_Scanned DEFAULT 0, FullCheck bit NOT NULL CONSTRAINT DF_dicom_Full DEFAULT 0, Files bigint NOT NULL CONSTRAINT DF_dicom_Files DEFAULT 0, Images bigint NOT NULL CONSTRAINT DF_dicom_Images DEFAULT 0, Bytes bigint NOT NULL CONSTRAINT DF_dicom_Bytes DEFAULT 0)");
            l.Add("CREATE TABLE dicom.Pacs (PacsNo int IDENTITY(1,1) NOT NULL CONSTRAINT PK_dicom_Pacs PRIMARY KEY, K binary(16) NOT NULL CONSTRAINT UQ_dicom_Pacs UNIQUE, Name nvarchar(400)" + T + " NOT NULL, Address nvarchar(400)" + T + " NOT NULL)");
            l.Add("CREATE TABLE dicom.ArchivePacs (ArchiveNo int NOT NULL, PacsNo int NOT NULL, CONSTRAINT PK_dicom_ArchivePacs PRIMARY KEY (ArchiveNo, PacsNo))");
            l.Add("CREATE TABLE dicom.Cursors (ArchiveNo int NOT NULL, ComputerNo int NOT NULL, Name nvarchar(200)" + T + " NOT NULL, Pos bigint NOT NULL, Mark nvarchar(200)" + T + " NOT NULL, CONSTRAINT PK_dicom_Cursors PRIMARY KEY (ArchiveNo, ComputerNo, Name))");
            foreach (SqlTab t in SqlTab.All) l.Add(t.Create()); l.Add("INSERT INTO dicom.Info (One, Id, Version, MadeAt) VALUES (1, NEWID(), " + Version + ", SYSDATETIME())"); return l;
        }
        // An image counts as sent only with the same proof as in the program: the PACS has confirmed exactly this version of it
        // Same ID and Not complete are images that are held back. They are in Images and NotSent too
        public static List<string> Views()
        {
            string set = ""; foreach (string s in SqlTab.Tags19) set += "s.[" + s + "], "; const string ok = "WHERE (f.Kind = 0 AND f.Marks & 1 = 0 OR f.Kind IN (7, 9))", status = "CASE WHEN f.Kind = 7 THEN 'Same ID' WHEN f.Kind = 9 THEN 'Not complete' WHEN x.Need IS NOT NULL THEN 'Waits' WHEN t.State IN (1, 2) AND (t.Mark = 0 OR t.Mark = CASE WHEN x.State & 1 = 1 THEN x.Proof WHEN x.State & 2 = 2 THEN x.OverProof ELSE f.Proof END) THEN 'Sent' WHEN t.State = 3 THEN 'Old version kept' WHEN t.Error IS NOT NULL THEN 'Failed' WHEN t.State IN (1, 2, 4) THEN 'Send again' ELSE 'Not sent' END";
            List<string> l = new List<string>();
            l.Add("CREATE VIEW dicom.FileList AS SELECT f.ArchiveNo, a.Root AS Archive, CASE WHEN d.Outside = 1 THEN d.Path WHEN d.Path = N'' THEN a.Root ELSE a.Root + N'\\' + d.Path END AS Folder, f.Name AS FileName, f.Size, DATEADD(SECOND, CAST(f.Written / 10000000 % 86400 AS int), DATEADD(DAY, CAST(f.Written / 864000000000 AS int), CAST('16010101' AS datetime2(0)))) AS ChangedUtc, " +
                "CASE f.Kind WHEN 0 THEN CASE WHEN f.Marks & 1 = 1 THEN 'Extra copy' ELSE 'Image' END WHEN 1 THEN 'Not DICOM' WHEN 2 THEN 'Cut off' WHEN 3 THEN 'Damaged' WHEN 4 THEN 'Cannot be read' WHEN 5 THEN 'Empty' WHEN 6 THEN 'Archive file' WHEN 7 THEN 'Same ID, other content' WHEN 8 THEN 'Original of a repaired file' WHEN 9 THEN 'Held, not complete' ELSE 'Other' END AS Kind, f.Why, " +
                "COALESCE(NULLIF(c.Clinic, N''), NULLIF(s.Place, N''), CASE WHEN f.SetKey IS NULL THEN NULL ELSE N'(no clinic)' END) AS Clinic, " + set + "i.Uid AS ImageUid, CAST(CASE WHEN x.State & 3 > 0 THEN 1 ELSE 0 END AS bit) AS Corrected, x.Need AS WaitsFor, f.ImageKey, f.K AS FileKey " +
                "FROM dicom.Files AS f INNER JOIN dicom.Archives AS a ON a.ArchiveNo = f.ArchiveNo LEFT JOIN dicom.Folders AS d ON d.ArchiveNo = f.ArchiveNo AND d.K = f.FolderKey LEFT JOIN dicom.Sets AS s ON s.ArchiveNo = f.ArchiveNo AND s.K = f.SetKey LEFT JOIN dicom.ClinicNames AS c ON c.ArchiveNo = f.ArchiveNo AND c.K = s.ClinicKey LEFT JOIN dicom.ImageIds AS i ON i.ArchiveNo = f.ArchiveNo AND i.K = f.ImageKey LEFT JOIN dicom.Corrections AS x ON x.ArchiveNo = f.ArchiveNo AND x.K = f.ImageKey");
            l.Add("CREATE VIEW dicom.Sending AS SELECT f.ArchiveNo, p.PacsNo, p.Name AS Pacs, f.K AS FileKey, f.ImageKey, f.SetKey, f.Size, COALESCE(NULLIF(c.Clinic, N''), NULLIF(s.Place, N''), N'(no clinic)') AS Clinic, " + status + " AS Status, t.SentAt, t.Answer, CASE WHEN f.Kind = 7 THEN 'Another image has the same ID' WHEN f.Kind = 9 THEN f.Why ELSE COALESCE(x.Need, t.Error) END AS Reason " +
                "FROM dicom.Files AS f INNER JOIN dicom.ArchivePacs AS ap ON ap.ArchiveNo = f.ArchiveNo INNER JOIN dicom.Pacs AS p ON p.PacsNo = ap.PacsNo LEFT JOIN dicom.Sets AS s ON s.ArchiveNo = f.ArchiveNo AND s.K = f.SetKey LEFT JOIN dicom.ClinicNames AS c ON c.ArchiveNo = f.ArchiveNo AND c.K = s.ClinicKey LEFT JOIN dicom.Status AS t ON t.ArchiveNo = f.ArchiveNo AND t.PacsNo = ap.PacsNo AND t.K = f.ImageKey LEFT JOIN dicom.Corrections AS x ON x.ArchiveNo = f.ArchiveNo AND x.K = f.ImageKey " + ok);
            // First for each set of tags, then for each clinic: a million images have only some thousand sets, and the long texts are not sorted a million times
            l.Add("CREATE VIEW dicom.PerClinic AS SELECT q.ArchiveNo, p.Name AS Pacs, COALESCE(NULLIF(c.Clinic, N''), NULLIF(s.Place, N''), N'(no clinic)') AS Clinic, SUM(q.Images) AS Images, SUM(q.Sent) AS Sent, SUM(q.Failed) AS Failed, SUM(q.Images - q.Sent) AS NotSent, SUM(q.Held) AS Held, SUM(q.Bytes) AS Bytes FROM (SELECT z.ArchiveNo, z.PacsNo, z.SetKey, COUNT_BIG(*) AS Images, SUM(CASE WHEN z.Status = 'Sent' THEN 1 ELSE 0 END) AS Sent, SUM(CASE WHEN z.Status = 'Failed' THEN 1 ELSE 0 END) AS Failed, SUM(CASE WHEN z.Status IN ('Waits', 'Same ID', 'Not complete') THEN 1 ELSE 0 END) AS Held, SUM(z.Size) AS Bytes FROM (SELECT f.ArchiveNo, ap.PacsNo, f.SetKey, f.Size, " + status + " AS Status FROM dicom.Files AS f INNER JOIN dicom.ArchivePacs AS ap ON ap.ArchiveNo = f.ArchiveNo LEFT JOIN dicom.Status AS t ON t.ArchiveNo = f.ArchiveNo AND t.PacsNo = ap.PacsNo AND t.K = f.ImageKey LEFT JOIN dicom.Corrections AS x ON x.ArchiveNo = f.ArchiveNo AND x.K = f.ImageKey " + ok + ") AS z GROUP BY z.ArchiveNo, z.PacsNo, z.SetKey) AS q INNER JOIN dicom.Pacs AS p ON p.PacsNo = q.PacsNo LEFT JOIN dicom.Sets AS s ON s.ArchiveNo = q.ArchiveNo AND s.K = q.SetKey LEFT JOIN dicom.ClinicNames AS c ON c.ArchiveNo = q.ArchiveNo AND c.K = s.ClinicKey GROUP BY q.ArchiveNo, p.Name, COALESCE(NULLIF(c.Clinic, N''), NULLIF(s.Place, N''), N'(no clinic)')");
            l.Add("CREATE VIEW dicom.PerDay AS SELECT ArchiveNo, Pacs, CAST(SentAt AS date) AS SentDay, COUNT_BIG(*) AS Images, SUM(Size) AS Bytes FROM dicom.Sending WHERE Status = 'Sent' GROUP BY ArchiveNo, Pacs, CAST(SentAt AS date)");
            string more = " AS SELECT x.ArchiveNo, x.Pacs, x.Status, x.Reason, l.Clinic, l.PatientId, l.PatientName, l.StudyDate, l.Modality, l.StudyUid, l.SeriesUid, l.ImageUid, l.Folder, l.FileName FROM dicom.Sending AS x INNER JOIN dicom.FileList AS l ON l.ArchiveNo = x.ArchiveNo AND l.FileKey = x.FileKey WHERE ";
            l.Add("CREATE VIEW dicom.Missing" + more + "x.Status <> 'Sent'"); l.Add("CREATE VIEW dicom.Failures" + more + "x.Status IN ('Failed', 'Old version kept')");
            l.Add("CREATE VIEW dicom.ArchiveList AS SELECT a.ArchiveNo, a.Root, a.Files, a.Images, a.Bytes, o.Name AS MadeBy, h.Name AS UsedBy, h.UserName, a.Since AS UsedSinceUtc, a.Beat AS LastHeardUtc FROM dicom.Archives AS a LEFT JOIN dicom.Computers AS o ON o.ComputerNo = a.OwnerNo LEFT JOIN dicom.Computers AS h ON h.ComputerNo = a.HolderNo");
            return l;
        }
        static string Name(string s) { return "[" + s.Replace("]", "]]") + "]"; } static string Lit(string s) { return "N'" + s.Replace("'", "''") + "'"; }
        // For the one who looks after SQL Server. Never has a password in it
        public static string Script(string database, string user, bool windows)
        {
            database = database.Trim().Length == 0 ? "DicomMigrator" : database.Trim(); if (user.Trim().Length == 0) user = windows ? "DOMAIN\\user or group" : "dicom_migrator"; string d = Name(database), u = Name(user.Trim());
            return "-- Makes an empty database for DICOM Migrator and an account that may only use that database.\r\n-- Run it in SQL Server Management Studio as an administrator of SQL Server 2012 or newer.\r\n-- The database gets patient data. Give access only to those who may see it, and take backups of it.\r\nUSE [master];\r\nGO\r\nCREATE DATABASE " + d + ";\r\nGO\r\nALTER DATABASE " + d + " SET RECOVERY SIMPLE;   -- the log does not grow. Choose FULL if you also take backups of the log\r\nGO\r\n" +
                (windows ? "IF SUSER_ID(" + Lit(user.Trim()) + ") IS NULL CREATE LOGIN " + u + " FROM WINDOWS;\r\n" : "CREATE LOGIN " + u + " WITH PASSWORD = N'WRITE-A-LONG-PASSWORD-HERE', CHECK_POLICY = ON;\r\n") + "GO\r\nUSE " + d + ";\r\nGO\r\nCREATE USER " + u + " FOR LOGIN " + u + ";\r\nALTER ROLE db_datareader ADD MEMBER " + u + ";\r\nALTER ROLE db_datawriter ADD MEMBER " + u + ";\r\nALTER ROLE db_ddladmin ADD MEMBER " + u + ";   -- makes the tables. Can be taken away after the first start\r\nGO\r\n";
        }
        // About how large the database gets
        // All tags: measured with test files of many kinds. Real files from old machines may need more
        public static long TagSize(Catalog c) { return c == null ? 0 : (long)c.Images * 500; }
        // Measured with a million images and one PACS: 398 MB in SQL Server 2022, 256 MB in the built-in database, which saves letters in half the space
        public static long Estimate(Catalog c, int pacs, bool tags, bool lite) { return (lite ? File(c, pacs) : Estimate(c, pacs)) + (tags ? TagSize(c) : 0); }
        public static long File(Catalog c, int pacs) { return c == null ? 0 : (1L << 20) + c.Files.Count * 140L + (long)(c.Images + c.Clashes) * (60 + 70L * Math.Max(1, pacs)) + c.Metas.Count * 800L; }
        public static long Estimate(Catalog c, int pacs) { return c == null ? 0 : (8L << 20) + c.Files.Count * 210L + (long)(c.Images + c.Clashes) * (90 + 110L * Math.Max(1, pacs)) + c.Metas.Count * 1300L; }
    }

    // The classes of .NET for SQL Server. They are found when they are needed, so the program starts as fast without them
    public static class SqlNet
    {
        static Assembly net; static readonly object gate = new object();
        static Assembly Net { get { lock (gate) { if (net != null) return net; foreach (string s in new string[] { "System.Data.SqlClient.SqlConnection, System.Data, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089", "System.Data.SqlClient.SqlConnection, System.Data.SqlClient" }) { Type t = System.Type.GetType(s, false); if (t != null) return net = t.Assembly; } throw new DmException("This PowerShell has no support for SQL Server"); } } }
        static Type Get(string n) { return Net.GetType("System.Data.SqlClient." + n, true); }
        static object Call(Func<object> f) { try { return f(); } catch (TargetInvocationException e) { throw e.InnerException ?? e; } }
        public static DbConnection New(SqlAt a, int seconds)
        {
            DbConnectionStringBuilder b = new DbConnectionStringBuilder(); b["Data Source"] = a.Server.Trim(); b["Initial Catalog"] = a.Database.Trim(); b["Encrypt"] = a.Encrypt ? "True" : "False"; b["TrustServerCertificate"] = a.Trust ? "True" : "False"; b["Connect Timeout"] = seconds; b["Application Name"] = "DICOM Migrator"; b["Pooling"] = "False"; if (a.User.Length == 0) b["Integrated Security"] = "True"; string s = b.ConnectionString;
            if (a.User.Length == 0) return (DbConnection)Call(delegate() { return Activator.CreateInstance(Get("SqlConnection"), s); }); SecureString p = a.Password.Copy(); p.MakeReadOnly(); return (DbConnection)Call(delegate() { return Activator.CreateInstance(Get("SqlConnection"), s, Activator.CreateInstance(Get("SqlCredential"), a.User, p)); });
        }
        public static void Bulk(DbConnection c, DbTransaction t, string table, DataTable d, int seconds)
        {
            Type b = Get("SqlBulkCopy"); object o = Call(delegate() { return Activator.CreateInstance(b, c, Enum.ToObject(Get("SqlBulkCopyOptions"), 0), t); });
            using ((IDisposable)o)
            {
                b.GetProperty("DestinationTableName").SetValue(o, table, null); b.GetProperty("BulkCopyTimeout").SetValue(o, seconds, null); object m = b.GetProperty("ColumnMappings").GetValue(o, null); MethodInfo add = m.GetType().GetMethod("Add", new Type[] { typeof(string), typeof(string) });
                foreach (DataColumn k in d.Columns) add.Invoke(m, new object[] { k.ColumnName, k.ColumnName }); MethodInfo w = b.GetMethod("WriteToServer", new Type[] { typeof(DataTable) }); Call(delegate() { return w.Invoke(o, new object[] { d }); });
            }
        }
        public static int Number(Exception e) { for (; e != null; e = e.InnerException) if (e.GetType().Name == "SqlException") return (int)e.GetType().GetProperty("Number").GetValue(e, null); return 0; }
        // The same words whatever language Windows has
        public static string Say(Exception e)
        {
            if (e is DmException) return e.Message; int n = Number(e); switch (n)
            {
                case 18456: return "SQL Server did not accept the account"; case 18452: return "SQL Server does not know this Windows account"; case 18486: return "The account is locked in SQL Server"; case 18487: case 18488: return "The password has expired in SQL Server"; case 4060: case 4064: return "The database does not exist, or the account may not open it";
                case -2: case 258: return "SQL Server did not answer in time"; case 26: return "The server or the instance was not found"; case 11001: case 11004: return "The server name was not found"; case 53: case 2: case 1225: case 10061: case 10060: case 10065: case 1326: case -1: return "The server cannot be reached"; case 233: case 10053: case 10054: case 64: case 121: case 10058: case 109: case 232: return "The connection was lost";
                case -2146893019: case -2146762487: case -2146762481: case -2146869244: case -2146893022: case -2146885613: case -2146762495: return "The certificate of the server is not trusted by this computer"; case 20: return "The server does not support encryption"; case 1105: case 1101: return "The database is full. SQL Server Express takes 10 GB at most"; case 9002: return "The log of the database is full"; case 229: case 230: case 262: case 300: case 2760: return "The account does not have enough rights in the database"; case 3906: return "The database can only be read"; case 927: case 942: case 945: case 922: case 924: return "The database is closed in SQL Server"; case 1205: return "SQL Server was busy"; case 701: case 802: return "SQL Server is out of memory"; case 596: case 6005: case 17142: return "SQL Server is being stopped";
            }
            string m = e.Message.Replace('\r', ' ').Replace('\n', ' '); if (n == 0 && (e is InvalidOperationException || e is IOException)) return "The connection was lost"; return (n != 0 ? "SQL Server says (" + n + "): " : "") + m;
        }
        public static bool Certificate(Exception e) { return Say(e).StartsWith("The certificate", StringComparison.Ordinal); }
    }

    public sealed class SqlCursor { public long Pos; public string Mark = ""; }
    // One archive in the database. Holder: the computer that uses it now, "" = nobody. Scanned: UTC, 0 = there is no list of files yet
    public sealed class SqlArchive
    {
        public int No; public string Id { get; set; } public string Root { get; set; } public string Holder { get; set; } public string User = ""; public int HolderNo, Quiet; public DateTime Since; public long Scanned, Files, Images, Bytes; public bool Full;   // Quiet: seconds since it was heard of
        public string Text { get { return Images.ToString("N0", CultureInfo.InvariantCulture) + (Images == 1 ? " image" : " images") + (Scanned > 0 ? ", scanned " + new DateTime(Scanned, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : ", not scanned yet") + (string.IsNullOrEmpty(Holder) ? "" : ". Used now by " + Holder); } }
    }
    public sealed class SqlLost : Exception { public SqlLost() : base("Another computer has taken over the archive") { } }

    // What the program needs from a database. The tests have one of their own
    public abstract class SqlStore : IDisposable
    {
        public virtual int Batch { get { return 5000; } }   // rows at a time in the beginning
        // Rows in this order lie next to each other in the database, so few pages are written
        internal static ulong Turn(ulong x) { x = x >> 32 | x << 32; x = (x & 0xFFFF0000FFFF0000UL) >> 16 | (x & 0x0000FFFF0000FFFFUL) << 16; return (x & 0xFF00FF00FF00FF00UL) >> 8 | (x & 0x00FF00FF00FF00FFUL) << 8; }
        public const int Expire = 120;   // seconds without a sign of life before another computer may take an archive
        public abstract void Open();
        public abstract int Computer(string id, string name, string user);
        // The archive with this id, otherwise the one with this folder, otherwise a new one
        public abstract SqlArchive Archive(string id, Key root, string path, int me);
        public abstract List<SqlArchive> Archives();
        public abstract int Pacs(int archive, Key k, string name, string at);
        // True: this computer has the archive. Otherwise has tells who
        public abstract bool Take(int archive, int me, bool force, out SqlArchive has);
        public abstract void Leave(int archive, int me);
        public abstract Dictionary<string, SqlCursor> Cursors(int archive, int me);
        public abstract long Now();   // the number of the last change
        public abstract void Keys(SqlTab t, int archive, int pacs, Action<Key, long> on);
        public abstract void Read(SqlTab t, int archive, int pacs, long after, int notBy, Action<SqlRow> on);
        // All or nothing, and only while this computer has the archive. Otherwise SqlLost
        public abstract void Write(SqlTab t, int archive, int pacs, int me, List<SqlRow> rows, List<Key> gone, string cursor, SqlCursor at);
        public abstract void Stamp(int archive, int me, long scanned, bool full, long files, long images, long bytes);
        // Only these rows, in any order
        public abstract void Get(SqlTab t, int archive, int pacs, IList<Key> keys, Action<SqlRow> on);
        public abstract List<SqlHit> Find(string[] words, int archive, int most);
        public static SqlStore Make(SqlAt at) { return at.File.Length > 0 ? (SqlStore)new SqlLite(at) : new SqlServer(at); }
        public abstract void Dispose();
    }

    public sealed class SqlServer : SqlStore
    {
        readonly SqlAt at; DbConnection c; readonly HashSet<string> temps = new HashSet<string>(StringComparer.Ordinal); public static int Seconds = 60, Connect = 10; public string Version = ""; public bool Express;
        public SqlServer(SqlAt at) { this.at = at; }
        DbCommand Cmd(string sql, DbTransaction t, params object[] p)
        {
            DbCommand m = c.CreateCommand(); m.CommandText = sql; m.CommandTimeout = Seconds; m.Transaction = t;
            for (int i = 0; i + 1 < p.Length; i += 2) { DbParameter x = m.CreateParameter(); x.ParameterName = (string)p[i]; object v = p[i + 1]; if (v is string) { x.DbType = DbType.String; x.Size = ((string)v).Length > 4000 ? -1 : 4000; } else if (v is byte[]) { x.DbType = DbType.Binary; x.Size = 16; } else if (v is long) x.DbType = DbType.Int64; x.Value = v ?? DBNull.Value; m.Parameters.Add(x); } return m;
        }
        int Do(string sql, DbTransaction t, params object[] p) { using (DbCommand m = Cmd(sql, t, p)) return m.ExecuteNonQuery(); }
        object One(string sql, DbTransaction t, params object[] p) { using (DbCommand m = Cmd(sql, t, p)) { object o = m.ExecuteScalar(); return o is DBNull ? null : o; } }
        static void Back(DbTransaction t) { try { t.Rollback(); } catch (Exception) { } }
        public void Reach() { c = SqlNet.New(at, Connect); c.Open(); }
        public string Prop(string name) { return Convert.ToString(One("SELECT CAST(SERVERPROPERTY(@n) AS nvarchar(200))", null, "@n", name), CultureInfo.InvariantCulture); }
        public int Major() { int n; string s = c.ServerVersion; int.TryParse(s.Substring(0, Math.Max(0, s.IndexOf('.'))), out n); return n; }
        public int Ask(string sql) { object o = One(sql, null); return o == null ? 0 : Convert.ToInt32(o, CultureInfo.InvariantCulture); }
        public override void Open()
        {
            if (c == null) Reach(); if (Major() < 11) throw new DmException("SQL Server 2012 or newer is needed"); Do("SET XACT_ABORT ON; SET NOCOUNT OFF; SET LOCK_TIMEOUT 30000; SET DEADLOCK_PRIORITY LOW;", null); Make();
        }
        void Make()
        {
            if (Known()) return; using (DbTransaction t = c.BeginTransaction())
            {
                try
                {
                    Do("DECLARE @r int; EXEC @r = sp_getapplock @Resource = N'DICOM Migrator', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 60000; IF @r < 0 RAISERROR('SQL Server was busy', 16, 1);", t);
                    if (One("SELECT OBJECT_ID(N'dicom.Info', N'U')", t) == null) { if (One("SELECT SCHEMA_ID(N'dicom')", t) == null) Do(SqlText.Schema, t); else if (Convert.ToInt32(One("SELECT COUNT(*) FROM sys.objects WHERE schema_id = SCHEMA_ID(N'dicom')", t), CultureInfo.InvariantCulture) > 0) throw new DmException("The database already has something else named dicom. Choose another database"); foreach (string s in SqlText.Tables()) Do(s, t); foreach (string s in SqlText.Views()) Do(s, t); } t.Commit();
                }
                catch (Exception) { Back(t); throw; }
            }
            Known();
        }
        bool Known() { if (One("SELECT OBJECT_ID(N'dicom.Info', N'U')", null) == null) return false; object v = One("SELECT Version FROM dicom.Info", null); if (v == null) return false; if (Convert.ToInt32(v, CultureInfo.InvariantCulture) > SqlText.Version) throw new DmException("The database was made by a newer version of DICOM Migrator. Update this one first"); return true; }
        public override int Computer(string id, string name, string user)
        {
            if (Do("UPDATE dicom.Computers SET Name = @n, UserName = @u, SeenAt = SYSUTCDATETIME() WHERE Id = @i", null, "@i", id, "@n", name, "@u", user) == 0) Do("INSERT INTO dicom.Computers (Id, Name, UserName, SeenAt) SELECT @i, @n, @u, SYSUTCDATETIME() WHERE NOT EXISTS (SELECT 1 FROM dicom.Computers WHERE Id = @i)", null, "@i", id, "@n", name, "@u", user);
            return Convert.ToInt32(One("SELECT ComputerNo FROM dicom.Computers WHERE Id = @i", null, "@i", id), CultureInfo.InvariantCulture);
        }
        const string Arch = "SELECT a.ArchiveNo, a.Id, a.Root, a.HolderNo, h.Name, h.UserName, a.Since, DATEDIFF(SECOND, a.Beat, SYSUTCDATETIME()), a.Scanned, a.FullCheck, a.Files, a.Images, a.Bytes FROM dicom.Archives AS a LEFT JOIN dicom.Computers AS h ON h.ComputerNo = a.HolderNo ";
        List<SqlArchive> Look(string where, params object[] p)
        {
            List<SqlArchive> l = new List<SqlArchive>(); using (DbCommand m = Cmd(Arch + where, null, p)) using (DbDataReader r = m.ExecuteReader()) while (r.Read())
            {
                SqlArchive a = new SqlArchive(); a.No = r.GetInt32(0); a.Id = r.GetString(1); a.Root = r.GetString(2); a.HolderNo = r.IsDBNull(3) ? 0 : r.GetInt32(3); a.Quiet = r.IsDBNull(7) ? int.MaxValue : r.GetInt32(7); a.Holder = r.IsDBNull(4) || a.Quiet > Expire ? "" : r.GetString(4); a.User = r.IsDBNull(5) ? "" : r.GetString(5); if (!r.IsDBNull(6)) a.Since = DateTime.SpecifyKind(r.GetDateTime(6), DateTimeKind.Utc); a.Scanned = r.GetInt64(8); a.Full = r.GetBoolean(9); a.Files = r.GetInt64(10); a.Images = r.GetInt64(11); a.Bytes = r.GetInt64(12); l.Add(a);
            } return l;
        }
        public override SqlArchive Archive(string id, Key root, string path, int me)
        {
            List<SqlArchive> l = id.Length > 0 ? Look("WHERE a.Id = @i", "@i", id) : new List<SqlArchive>(); if (l.Count > 0) return l[0]; byte[] k = SqlTab.Bytes(root);
            Do("INSERT INTO dicom.Archives (Id, RootKey, Root, OwnerNo) SELECT @i, @k, @r, @me WHERE NOT EXISTS (SELECT 1 FROM dicom.Archives WITH (UPDLOCK, HOLDLOCK) WHERE RootKey = @k)", null, "@i", Guid.NewGuid().ToString("N"), "@k", k, "@r", path, "@me", me); return Look("WHERE a.RootKey = @k", "@k", k)[0];
        }
        public override List<SqlArchive> Archives() { return Look("ORDER BY a.Beat DESC, a.ArchiveNo"); }
        public override int Pacs(int archive, Key k, string name, string address)
        {
            byte[] b = SqlTab.Bytes(k); if (name.Length > 400) name = name.Substring(0, 400); if (address.Length > 400) address = address.Substring(0, 400); if (Do("UPDATE dicom.Pacs SET Name = @n WHERE K = @k", null, "@n", name, "@k", b) == 0) Do("INSERT INTO dicom.Pacs (K, Name, Address) SELECT @k, @n, @a WHERE NOT EXISTS (SELECT 1 FROM dicom.Pacs WITH (UPDLOCK, HOLDLOCK) WHERE K = @k)", null, "@k", b, "@n", name, "@a", address);
            int no = Convert.ToInt32(One("SELECT PacsNo FROM dicom.Pacs WHERE K = @k", null, "@k", b), CultureInfo.InvariantCulture); Do("INSERT INTO dicom.ArchivePacs (ArchiveNo, PacsNo) SELECT @a, @p WHERE NOT EXISTS (SELECT 1 FROM dicom.ArchivePacs WITH (UPDLOCK, HOLDLOCK) WHERE ArchiveNo = @a AND PacsNo = @p)", null, "@a", archive, "@p", no); return no;
        }
        public override bool Take(int archive, int me, bool force, out SqlArchive has)
        {
            int n = Do("UPDATE dicom.Archives SET Since = CASE WHEN HolderNo = @me THEN Since ELSE SYSUTCDATETIME() END, HolderNo = @me, Beat = SYSUTCDATETIME() WHERE ArchiveNo = @a AND (HolderNo IS NULL OR HolderNo = @me OR @f = 1 OR Beat IS NULL OR Beat < DATEADD(SECOND, @x, SYSUTCDATETIME()))", null, "@a", archive, "@me", me, "@f", force ? 1 : 0, "@x", -Expire); has = Look("WHERE a.ArchiveNo = @a", "@a", archive)[0]; return n > 0;
        }
        public override void Leave(int archive, int me) { Do("UPDATE dicom.Archives SET HolderNo = NULL WHERE ArchiveNo = @a AND HolderNo = @me", null, "@a", archive, "@me", me); }
        public override Dictionary<string, SqlCursor> Cursors(int archive, int me)
        {
            Dictionary<string, SqlCursor> d = new Dictionary<string, SqlCursor>(StringComparer.Ordinal); using (DbCommand m = Cmd("SELECT Name, Pos, Mark FROM dicom.Cursors WHERE ArchiveNo = @a AND ComputerNo = @me", null, "@a", archive, "@me", me)) using (DbDataReader r = m.ExecuteReader()) while (r.Read()) { SqlCursor x = new SqlCursor(); x.Pos = r.GetInt64(1); x.Mark = r.GetString(2); d[r.GetString(0)] = x; } return d;
        }
        public override long Now() { return Convert.ToInt64(One("SELECT CAST(@@DBTS AS bigint)", null), CultureInfo.InvariantCulture); }
        public override void Keys(SqlTab t, int archive, int pacs, Action<Key, long> on) { byte[] b = new byte[16]; using (DbCommand m = Cmd(t.Keys(), null, "@a", archive, "@p", pacs)) using (DbDataReader r = m.ExecuteReader()) while (r.Read()) { r.GetBytes(0, 0, b, 0, 16); on(SqlTab.KeyOf(b), r.GetInt64(1)); } }
        public override void Read(SqlTab t, int archive, int pacs, long after, int notBy, Action<SqlRow> on)
        {
            int n = t.Cols.Length; using (DbCommand m = Cmd(t.Read(), null, "@a", archive, "@p", pacs, "@rv", after, "@me", notBy)) using (DbDataReader r = m.ExecuteReader()) while (r.Read()) on(Row(r, n));
        }
        static SqlRow Row(DbDataReader r, int n) { SqlRow x = new SqlRow(); x.K = SqlTab.KeyOf((byte[])r.GetValue(0)); x.V = new object[n]; for (int i = 0; i < n; i++) { object o = r.GetValue(i + 1); string s = o as string; x.V[i] = s != null ? SqlOdd.From(s) : o is DBNull ? null : o; } x.H = r.GetInt64(n + 1); return x; }
        public override void Get(SqlTab t, int archive, int pacs, IList<Key> keys, Action<SqlRow> on)
        {
            const int Most = 50; for (int at = 0; at < keys.Count; at += Most) { object[] p = new object[4 + Most * 2]; p[0] = "@a"; p[1] = archive; p[2] = "@p"; p[3] = pacs; for (int i = 0; i < Most; i++) { p[4 + i * 2] = "@k" + i; p[5 + i * 2] = SqlTab.Bytes(keys[Math.Min(at + i, keys.Count - 1)]); } using (DbCommand m = Cmd(t.Some(Most), null, p)) using (DbDataReader r = m.ExecuteReader()) while (r.Read()) on(Row(r, t.Cols.Length)); }
        }
        public override List<SqlHit> Find(string[] words, int archive, int most)
        {
            List<object> v = new List<object>(); string q = SqlFind.Sql(words, archive, most, false, v); object[] p = new object[v.Count * 2]; for (int i = 0; i < v.Count; i++) { p[i * 2] = "@w" + i; p[i * 2 + 1] = v[i]; } List<SqlHit> l = new List<SqlHit>(); using (DbCommand m = Cmd(q, null, p)) using (DbDataReader r = m.ExecuteReader()) while (r.Read()) { object[] x = new object[r.FieldCount]; r.GetValues(x); l.Add(SqlFind.Hit(x)); }
            return l;
        }
        void Temp(string name, string sql) { if (!temps.Contains(name)) { Do(sql, null); temps.Add(name); } }
        static DataTable Table(SqlTab t, List<SqlRow> rows)
        {
            DataTable d = new DataTable(); d.Locale = CultureInfo.InvariantCulture; d.Columns.Add("K", typeof(byte[])); for (int i = 0; i < t.Cols.Length; i++) d.Columns.Add(t.Cols[i], t.Net(i)); d.Columns.Add("H", typeof(long)); d.MinimumCapacity = rows.Count; d.BeginLoadData();
            foreach (SqlRow r in rows) { object[] v = new object[t.Cols.Length + 2]; v[0] = SqlTab.Bytes(r.K); for (int i = 0; i < r.V.Length; i++) { string s = r.V[i] as string; v[i + 1] = s != null ? t.Fit(i, SqlOdd.To(s)) : r.V[i] ?? DBNull.Value; } v[v.Length - 1] = r.H; d.Rows.Add(v); } d.EndLoadData(); return d;
        }
        void Mine(DbTransaction t, int archive, int me) { if (Do("UPDATE dicom.Archives SET Beat = SYSUTCDATETIME() WHERE ArchiveNo = @a AND HolderNo = @me", t, "@a", archive, "@me", me) == 0) throw new SqlLost(); }
        public override void Write(SqlTab t, int archive, int pacs, int me, List<SqlRow> rows, List<Key> gone, string cursor, SqlCursor to)
        {
            bool some = rows != null && rows.Count > 0, less = gone != null && gone.Count > 0; if (some) Temp(t.Name, t.Temp()); if (less) Temp("Gone", "CREATE TABLE #Gone (K binary(16) NOT NULL)");
            using (DbTransaction x = c.BeginTransaction())
            {
                try
                {
                    Mine(x, archive, me);
                    if (some) { Do("TRUNCATE TABLE #" + t.Name, x); using (DataTable d = Table(t, rows)) SqlNet.Bulk(c, x, "#" + t.Name, d, Seconds); if (Do(t.Insert(), x, "@a", archive, "@p", pacs, "@me", me) < rows.Count) Do(t.Update(), x, "@a", archive, "@p", pacs, "@me", me); }
                    if (less) { Do("TRUNCATE TABLE #Gone", x); using (DataTable d = new DataTable()) { d.Columns.Add("K", typeof(byte[])); foreach (Key k in gone) d.Rows.Add(new object[] { SqlTab.Bytes(k) }); SqlNet.Bulk(c, x, "#Gone", d, Seconds); } Do(t.Delete(), x, "@a", archive, "@p", pacs); }
                    if (cursor != null) { if (Do("UPDATE dicom.Cursors SET Pos = @o, Mark = @m WHERE ArchiveNo = @a AND ComputerNo = @me AND Name = @n", x, "@a", archive, "@me", me, "@n", cursor, "@o", to.Pos, "@m", to.Mark) == 0) Do("INSERT INTO dicom.Cursors (ArchiveNo, ComputerNo, Name, Pos, Mark) VALUES (@a, @me, @n, @o, @m)", x, "@a", archive, "@me", me, "@n", cursor, "@o", to.Pos, "@m", to.Mark); }
                    x.Commit();
                }
                catch (Exception) { Back(x); throw; }
            }
        }
        public override void Stamp(int archive, int me, long scanned, bool full, long files, long images, long bytes) { if (Do("UPDATE dicom.Archives SET Scanned = @s, FullCheck = @f, Files = @n, Images = @i, Bytes = @b, Beat = SYSUTCDATETIME() WHERE ArchiveNo = @a AND HolderNo = @me", null, "@a", archive, "@me", me, "@s", scanned, "@f", full, "@n", files, "@i", images, "@b", bytes) == 0) throw new SqlLost(); }
        public override void Dispose() { if (c != null) try { c.Dispose(); } catch (Exception) { } c = null; }
    }

    // The test on the page, one step at a time
    public sealed class SqlTest : Job
    {
        readonly SqlAt at; public readonly List<Step> Steps = new List<Step>(); public bool Ok, Cert; public string Edition = "";
        public SqlTest(SqlAt at) { this.at = at.Copy(); Title = "Testing SQL Server"; foreach (string s in new string[] { "Reach the server", "Sign in", "Open the database", "Make tables", "Version" }) Steps.Add(new Step(s)); }
        void Set(int i, string state, string text) { Steps[i].Detail = text; Steps[i].State = state; }
        // The built-in database has fewer steps: they are the same ones with other words
        void File() { int i = 0; try { using (SqlLite s = new SqlLite(at)) { s.Reach(); Set(0, "ok", at.File); Set(1, "ok", "Not needed"); i = 2; Set(2, "run", ""); s.Open(); Set(2, "ok", ""); Set(3, "ok", ""); Set(4, "ok", "SQLite " + SqlLite.Release()); Ok = true; } } catch (Exception e) { Fail(i, SqlNet.Say(e) + "."); } }
        void Fail(int i, string text) { for (int k = 0; k < i; k++) if (Steps[k].State != "ok") Set(k, "ok", ""); Set(i, "bad", text); for (int k = i + 1; k < Steps.Count; k++) Set(k, "skip", "Not tried"); }
        protected override void Run()
        {
            string b = at.Bad(); if (b.Length > 0) { Fail(0, b); return; } Set(0, "run", "");
            if (at.File.Length > 0) { File(); return; }
            using (SqlServer s = new SqlServer(at))
            {
                try { s.Reach(); }
                catch (Exception e)
                {
                    int n = SqlNet.Number(e); string t = SqlNet.Say(e); Cert = SqlNet.Certificate(e);
                    if (n == 4060 || n == 4064) Fail(2, t + ". Copy the script below and let the one who looks after SQL Server run it."); else if (n >= 18450 && n <= 18488) Fail(1, t + (at.User.Length == 0 ? ". It was tried as " + Environment.UserDomainName + "\\" + Environment.UserName + "." : ". Check the name and the password.")); else if (Cert) Fail(0, t + ". Ask for a certificate that is trusted, or choose Trust the certificate of the server."); else Fail(0, t + ". Check the name, that TCP/IP is turned on in SQL Server and that the firewall lets it through (port 1433 is common)."); return;
                }
                Set(0, "ok", at.Server.Trim() + (at.Encrypt ? ", encrypted" : ", not encrypted")); Set(1, "ok", at.User.Length == 0 ? Environment.UserDomainName + "\\" + Environment.UserName : at.User); Set(2, "ok", at.Database.Trim()); Set(3, "run", ""); int step = 3;
                try
                {
                    int v = s.Major(); if (v < 11) { Fail(4, "SQL Server 2012 or newer is needed."); return; }
                    bool made = s.Ask("SELECT OBJECT_ID(N'dicom.Info', N'U')") != 0, may = s.Ask("SELECT CASE WHEN HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'CREATE TABLE') = 1 AND HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'CREATE VIEW') = 1 AND HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'CREATE SCHEMA') = 1 THEN 1 ELSE 0 END") == 1, use = s.Ask(made ? "SELECT CASE WHEN HAS_PERMS_BY_NAME(N'dicom.Files', 'OBJECT', 'INSERT') = 1 AND HAS_PERMS_BY_NAME(N'dicom.Files', 'OBJECT', 'SELECT') = 1 AND HAS_PERMS_BY_NAME(N'dicom.Files', 'OBJECT', 'DELETE') = 1 AND HAS_PERMS_BY_NAME(N'dicom.Files', 'OBJECT', 'UPDATE') = 1 THEN 1 ELSE 0 END" : "SELECT CASE WHEN HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'INSERT') = 1 AND HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'SELECT') = 1 THEN 1 ELSE 0 END") == 1;
                    if (!use || (!made && !may)) { Fail(3, "The account may not " + (made ? "read and write in the tables" : "make tables") + ". The script below gives it the rights."); return; } if (!made && s.Ask("SELECT CASE WHEN DATABASEPROPERTYEX(DB_NAME(), 'Updateability') = N'READ_ONLY' THEN 1 ELSE 0 END") == 1) { Fail(3, "The database can only be read."); return; }
                    int other = s.Ask("SELECT COUNT(*) FROM sys.tables WHERE schema_id <> ISNULL(SCHEMA_ID(N'dicom'), -1)"); Set(3, !made && other > 0 ? "warn" : "ok", made ? "The tables are already there" : other > 0 ? "Allowed, but the database is used for something else too. A database of its own is better" : "Allowed"); step = 4; Set(4, "run", ""); Edition = s.Prop("Edition"); if (made) s.Open(); Set(4, "ok", "SQL Server " + (v == 11 ? "2012" : v == 12 ? "2014" : v == 13 ? "2016" : v == 14 ? "2017" : v == 15 ? "2019" : v == 16 ? "2022" : v == 17 ? "2025" : "version " + v) + (Edition.StartsWith("Express", StringComparison.OrdinalIgnoreCase) ? " Express, 10 GB at most" : "")); Ok = true;
                }
                catch (Exception e) { Fail(step, SqlNet.Say(e) + "."); }
            }
        }
    }
}
