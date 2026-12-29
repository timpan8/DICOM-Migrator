namespace Dm
{
    // Damages the tags of a good file in random ways and repairs them. What the repair lets through must be right or told
    public static class RepairFuzz
    {
        static string Str(Head h, uint t) { return h.Str(t); }
        // Gives: tried, readable from the beginning, repaired, refused, and then every error in words
        public static List<string> Run(string dir, byte[] good, int times, int seed, int from, int to)
        {
            Random r = new Random(seed); int fine = 0, fixd = 0, no = 0; List<string> bad = new List<string>(); Head g = new Head(); if (g.Load(good, good.Length) != Kind.Ok) throw new Exception("not good"); string name = Str(g, 0x00100010), id = Str(g, 0x00100020), sop = Str(g, 0x00080018), ser = Str(g, 0x0020000E); int px = (int)g.PixelPos; bool open = g.PixelLen == 0xFFFFFFFF; int plen = open ? good.Length - px : (int)g.PixelLen; Head h = new Head(); Tray w = new Tray(); string p = Path.Combine(dir, "f.dcm"); List<int> tags = new List<int>(); for (int i = 0; i < g.Count; i++) if (g.E[i].Pos >= from && g.E[i].Pos < to) tags.Add(g.E[i].Pos);
            for (int t = 0; t < times; t++)
            {
                List<byte> b = new List<byte>(good); int how = r.Next(6), at = from + r.Next(to - from), n = 1 + r.Next(12); string what = how + " at " + at + " " + n; if (how == 0) b[at] = (byte)r.Next(256); else if (how == 1) for (int i = 0; i < n; i++) b[at + i] = (byte)r.Next(256); else if (how == 2) b.RemoveRange(at, n); else if (how == 3) for (int i = 0; i < n; i++) b.Insert(at, (byte)r.Next(256)); else { int q = tags[r.Next(tags.Count)]; what = how + " tag at " + q; if (how == 4) { b[q + 6] = (byte)r.Next(256); b[q + 7] = (byte)(r.Next(3) == 0 ? r.Next(256) : 0); } else { b[q + 4] = (byte)r.Next(256); b[q + 5] = (byte)r.Next(256); } }
                byte[] d = b.ToArray(); System.IO.File.WriteAllBytes(p, d); Fix x; try { int e; using (SafeFileHandle f = Win.OpenRead(p, out e)) { Kind k = h.Load(f); if (k == Kind.Ok) k = h.CheckEnd(f); bool was = k == Kind.Ok; x = Medic.Look(f, h, "f.dcm", false, delegate(string s) { return ""; }); if (x.Ill == Ill.None) { fine++; continue; } if (!x.Can) { no++; if (x.Why.Length == 0) bad.Add(what + ": no reason"); continue; }
                    string o = p + ".new"; Head y = new Head(); using (NewFile z = new NewFile(o, 0)) { z.Hash = new Hash64(); Medic.Write(z, f, x, h, w); z.Name(Path.Combine(dir, "o.dcm"), true); } o = Path.Combine(dir, "o.dcm"); if (y.Load(o) != Kind.Ok) { bad.Add(what + ": cannot be read"); continue; } fixd++;
                    // a change inside a value looks right and cannot be seen by anybody, so only values that the damage has not touched are compared
                    byte[] res = System.IO.File.ReadAllBytes(o); if (!x.Part) { int yl = open ? res.Length - (int)y.PixelPos : (int)y.PixelLen; if (yl != plen) bad.Add(what + ": the image has another length: " + x.After); else for (int i = 0; i < plen; i++) if (res[y.PixelPos + i] != good[px + i]) { bad.Add(what + ": the image is not the same: " + x.After); break; } }
                    if (!was || how >= 4) { El a = g.E[g.Find(0x00100010)], c = g.E[g.Find(0x00100020)]; bool ta = how >= 4 || at > a.End || at + n < a.Pos, tc = how >= 4 || at > c.End || at + n < c.Pos; if (ta && Str(y, 0x00100010) != name) bad.Add(what + ": the name is '" + Str(y, 0x00100010) + "': " + x.After); if (tc && Str(y, 0x00100020) != id) bad.Add(what + ": the ID is '" + Str(y, 0x00100020) + "': " + x.After); if (y.Find(0x00100010) < 0 || y.Find(0x00100020) < 0) bad.Add(what + ": a patient tag is gone: " + x.After); }
                } } catch (DmException e) { if (e.Message.StartsWith("The check of the new file failed")) no++; else bad.Add(what + ": " + e.Message); } catch (Exception e) { bad.Add(what + ": " + e.GetType().Name + " " + e.Message); }
            }
            bad.Insert(0, times + " tried, " + fine + " fine, " + fixd + " repaired, " + no + " refused"); return bad;
        }
    }
}
