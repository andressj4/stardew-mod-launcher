// Código de perfil: ids de Nexus y, solo si no es la última, la versión de cada mod.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

class CodeItem
{
    public string NexusId = "", Uid = "";          // uno de los dos; Uid solo si el mod no tiene página conocida
    public string Version = "";                    // vacía = la última
    public string Latest = "", Title = "";         // se averiguan al usar el código

    public string Show { get { return Title != "" ? Title : NexusId != "" ? L.T("Mod de Nexus ") + NexusId : Uid; } }
    public string Want { get { return Version != "" ? Version : Latest; } }

    public string Line() { return NexusId + ";" + Uid + ";" + Version + ";" + Latest + ";" + Title; }

    public static CodeItem Parse(string line)
    {
        string[] p = line.Split(new[] { ';' }, 5);
        if (p.Length != 5) return null;
        CodeItem i = new CodeItem { NexusId = Regex.IsMatch(p[0], @"^\d{1,9}$") ? p[0] : "", Uid = Clean(p[1], 120), Version = Clean(p[2], 40), Latest = Clean(p[3], 40), Title = Clean(p[4], 80) };
        return i.NexusId == "" && i.Uid == "" ? null : i;
    }

    public static string Clean(string s, int max)
    {
        s = Regex.Replace(s ?? "", @"[\x00-\x1F;]+", " ").Trim();
        return s.Length > max ? s.Substring(0, max) : s;
    }
}

class ProfileCode
{
    public string Name, Id; // Id: 8 cifras hexadecimales, identifica el perfil para poder actualizarlo
    public List<CodeItem> Items = new List<CodeItem>();
    const string Prefix = "SDV-";

    static byte[] Sum(byte[] b) { using (SHA256 h = SHA256.Create()) return h.ComputeHash(b).Take(2).ToArray(); }

    static void Num(Stream s, uint n) { while (n > 127) { s.WriteByte((byte)(n & 127 | 128)); n >>= 7; } s.WriteByte((byte)n); }
    static uint Num(Stream s)
    {
        uint n = 0;
        for (int shift = 0; shift < 35; shift += 7)
        {
            int b = s.ReadByte();
            if (b < 0) break;
            n |= (uint)(b & 127) << shift;
            if (b < 128) return n;
        }
        throw new InvalidDataException();
    }
    static void Str(Stream s, string t) { byte[] b = Encoding.UTF8.GetBytes(t); Num(s, (uint)b.Length); s.Write(b, 0, b.Length); }
    static string Str(Stream s)
    {
        uint n = Num(s);
        if (n > 500) throw new InvalidDataException();
        byte[] b = new byte[n];
        if (s.Read(b, 0, b.Length) != b.Length) throw new InvalidDataException();
        return Encoding.UTF8.GetString(b);
    }

    // control(2) id(4) nombre, nº de mods, por cada uno: (diferencia con el id anterior × 2 + ¿lleva versión?) [versión]; y los que no tienen página
    public string Encode()
    {
        MemoryStream m = new MemoryStream();
        for (int i = 0; i < 4; i++) m.WriteByte(Convert.ToByte(Id.Substring(i * 2, 2), 16));
        Str(m, CodeItem.Clean(Name, 30));
        List<CodeItem> nx = Items.Where(i => i.NexusId != "").OrderBy(i => uint.Parse(i.NexusId)).ToList(), other = Items.Where(i => i.NexusId == "").ToList();
        Num(m, (uint)nx.Count);
        uint last = 0;
        foreach (CodeItem i in nx)
        {
            uint n = uint.Parse(i.NexusId);
            Num(m, (n - last) * 2 + (i.Version != "" ? 1u : 0));
            if (i.Version != "") Str(m, i.Version);
            last = n;
        }
        foreach (CodeItem i in other) { Str(m, i.Uid); Str(m, i.Version); }
        byte[] body = m.ToArray();
        // sin "_" ni "*" para que los chats no lo alteren
        return Prefix + Convert.ToBase64String(Sum(body).Concat(body).ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '.');
    }

    public static bool Looks(string s) { return s != null && s.Length < 20000 && s.IndexOf(Prefix, StringComparison.Ordinal) >= 0; }

    public static ProfileCode Decode(string s)
    {
        if (Looks(s))
        {
            string joined = Regex.Replace(s, @"[\s​­`]+", "");
            // tal cual dentro de un mensaje; y, si el chat lo partió en líneas, quitando los espacios
            foreach (string t in new[] { s, joined })
                foreach (Match m in Regex.Matches(t, Prefix + "([A-Za-z0-9.-]+)"))
                    foreach (string b in new[] { m.Groups[1].Value, m.Groups[1].Value.TrimEnd('.') })
                    {
                        ProfileCode c = Try(b);
                        if (c != null) return c;
                    }
        }
        throw new UserException(L.T("El código no es válido o está incompleto. Cópialo entero y vuelve a pegarlo."));
    }

    static ProfileCode Try(string b)
    {
        try
        {
            b = b.Replace('-', '+').Replace('.', '/');
            byte[] raw = Convert.FromBase64String(b.PadRight((b.Length + 3) / 4 * 4, '='));
            byte[] body = raw.Skip(2).ToArray();
            if (body.Length < 6 || !Sum(body).SequenceEqual(raw.Take(2))) return null;
            MemoryStream m = new MemoryStream(body);
            byte[] id = new byte[4];
            m.Read(id, 0, 4);
            ProfileCode c = new ProfileCode { Id = string.Concat(id.Select(x => x.ToString("x2"))), Name = CodeItem.Clean(Str(m), 30) };
            uint n = Num(m), last = 0;
            for (uint i = 0; i < n; i++)
            {
                uint v = Num(m);
                last = checked(last + v / 2);
                c.Items.Add(new CodeItem { NexusId = last.ToString(), Version = v % 2 == 1 ? CodeItem.Clean(Str(m), 40) : "" });
            }
            while (m.Position < m.Length) c.Items.Add(new CodeItem { Uid = CodeItem.Clean(Str(m), 120), Version = CodeItem.Clean(Str(m), 40) });
            return c.Name != "" && c.Items.Count > 0 ? c : null;
        }
        catch (Exception) { return null; }
    }
}

class Pending
{
    public CodeItem Item;
    public string Have; // versión que ya se tiene, o null si falta
    public bool Newer;  // se tiene una más nueva que la pedida: solo informativo
}

class ShareNotes
{
    public List<string> NoPage = new List<string>(), Fixed = new List<string>(); // sin página; con versión concreta en el código
}

class ShareDraft
{
    public List<KeyValuePair<ModEntry, string>> List;
    public Dictionary<string, string> Latest = new Dictionary<string, string>();
    public List<string> Unknown = new List<string>();
    public bool Offline;
}

// Datos leídos de la página de un mod en Nexus.
class PageInfo
{
    public string Id, Name = "", Version = "", MainName = "", Installed = "";
    public long MainDate; // fecha del archivo principal más reciente (pestaña Files)
    public DateTime Seen;

    public string Line() { return string.Join("|", new[] { Name, Version, MainName, MainDate.ToString(), Installed, Seen.Ticks.ToString() }); }

    static string C(string s, int n) { return CodeItem.Clean(s, n).Replace("|", "/"); }

    public static PageInfo Parse(string id, string line)
    {
        string[] f = line.Split('|');
        long date, seen;
        if (f.Length != 6 || !Regex.IsMatch(id, @"^\d{1,9}$") || !long.TryParse(f[3], out date) || !long.TryParse(f[5], out seen) || seen < 0 || seen > DateTime.MaxValue.Ticks) return null;
        return new PageInfo { Id = id, Name = f[0], Version = f[1], MainName = f[2], MainDate = date, Installed = f[4], Seen = new DateTime(seen, DateTimeKind.Utc) };
    }

    // lo que se ejecuta en la página: metadatos públicos y, en Files, los archivos principales
    public const string Script = @"(function(){var q=function(s){var e=document.querySelector(s);return e?(e.content||''):''};
var l=q('meta[property=""twitter:label1""],meta[name=""twitter:label1""]');
var f=[].slice.call(document.querySelectorAll('#file-container-main-files dt[data-date]')).map(function(e){return {n:e.getAttribute('data-name')||'',d:e.getAttribute('data-date')||'0'}});
return {name:q('meta[property=""og:title""]'),version:l==='Version'?q('meta[property=""twitter:data1""],meta[name=""twitter:data1""]'):'',files:f}})()";

    public static PageInfo FromJson(string id, string json)
    {
        try
        {
            Dictionary<string, object> o = new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            PageInfo i = new PageInfo { Id = id, Name = C(Convert.ToString(o["name"]), 80), Version = C(Convert.ToString(o["version"]), 40), Seen = DateTime.UtcNow };
            foreach (object f in (object[])o["files"])
            {
                Dictionary<string, object> x = (Dictionary<string, object>)f;
                long d;
                if (long.TryParse(Convert.ToString(x["d"]), out d) && d > i.MainDate) { i.MainDate = d; i.MainName = C(Convert.ToString(x["n"]), 80); }
            }
            return i.Name == "" ? null : i;
        }
        catch { return null; }
    }
}

partial class Library
{
    public static bool SameId(string a, string b) { return !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && a.Length >= 8 && b.Length >= 8 && a.Substring(0, 8) == b.Substring(0, 8); }

    static bool SameVersion(string a, string b) { return ModEntry.SameVersion(a, b); }

    static Manifest Fake(string nexus) { Manifest m = new Manifest { Id = "FAKE.Nexus." + nexus, Version = "" }; m.UpdateKeys.Add("Nexus:" + nexus); return m; }

    // última versión publicada por id de Nexus (solo las que se conocen)
    Dictionary<string, string> LatestOf(IEnumerable<string> ids)
    {
        Dictionary<string, string> d = new Dictionary<string, string>();
        List<Manifest> q = ids.Distinct().Select(Fake).ToList();
        if (q.Count > 0)
            foreach (Nexus.Update u in Nexus.Query(q, SmapiVersion, GameVersion, true))
                if (!string.IsNullOrEmpty(u.Main)) d[u.Id.Substring("FAKE.Nexus.".Length)] = u.Main;
        return d;
    }

    // Mods del perfil con su página y la última versión conocida. Unknown: páginas cuya última versión no da smapi.io.
    public ShareDraft Draft(Profile p)
    {
        // los mods que acompañan a SMAPI no están en Nexus ni hacen falta para jugar igual
        List<ModEntry> on = p.Active.Where(m => !m.Parts.All(x => x.Id.StartsWith("SMAPI.", StringComparison.OrdinalIgnoreCase))).ToList();
        if (on.Count == 0) throw new UserException(L.T("Este perfil no tiene mods activos."));
        if (string.IsNullOrEmpty(p.PackageId)) { p.PackageId = Guid.NewGuid().ToString("N"); p.SaveInfoFile(); }

        ShareDraft d = new ShareDraft();
        d.List = on.Select(m => new KeyValuePair<ModEntry, string>(m, Nexus.IdOf(m) ?? "")).ToList();
        try
        {
            List<ModEntry> blind = d.List.Where(x => x.Value == "").Select(x => x.Key).ToList();
            if (blind.Count > 0)
            {
                List<Nexus.Update> info = Lookup(blind.SelectMany(m => m.Parts).Select(x => x.Id));
                d.List = d.List.Select(x => x.Value != "" ? x : new KeyValuePair<ModEntry, string>(x.Key,
                    info.Where(u => !string.IsNullOrEmpty(u.NexusId) && x.Key.Parts.Any(q => q.Id.Equals(u.Id, StringComparison.OrdinalIgnoreCase))).Select(u => u.NexusId).FirstOrDefault() ?? "")).ToList();
            }
            d.Latest = LatestOf(d.List.Where(x => x.Value != "").Select(x => x.Value));
        }
        catch (UserException) { d.Offline = true; } // sin conexión: van las versiones que no se puedan comprobar
        d.Unknown = d.List.Where(x => x.Value != "" && !d.Latest.ContainsKey(x.Value) && !IsLastOnPage(x.Key, x.Value)).Select(x => x.Value).Distinct().ToList();
        return d;
    }

    public string MakeCode(Profile p, ShareDraft d, ShareNotes notes)
    {
        ProfileCode c = new ProfileCode { Name = p.Name, Id = p.PackageId.Substring(0, 8) };
        foreach (KeyValuePair<ModEntry, string> x in d.List)
        {
            ModEntry m = x.Key;
            string top;
            if (x.Value == "")
            {
                notes.NoPage.Add(m.Title);
                c.Items.Add(new CodeItem { Uid = m.Parts[0].Id, Version = CodeItem.Clean(m.Version, 40) });
                continue;
            }
            if (c.Items.Any(i => i.NexusId == x.Value)) continue; // varias carpetas de la misma página
            bool known = d.Latest.TryGetValue(x.Value, out top), isLast = known ? m.IsVersion(top) || (m.Downloaded == "" && m.Parts.Any(q => SameVersion(q.Version, top))) : IsLastOnPage(m, x.Value);
            if (!isLast) notes.Fixed.Add(m.Title + " " + m.ShownVersion + (known ? L.T(" (la última es ") + top + ")" : L.T(" (no se pudo saber si es la última)")));
            c.Items.Add(new CodeItem { NexusId = x.Value, Version = isLast ? "" : CodeItem.Clean(m.ShownVersion, 40) });
        }
        return c.Encode();
    }

    // Completa nombres (los ya conocidos) y últimas versiones (si hay conexión).
    public void Describe(ProfileCode c)
    {
        // mods instalados que no indican su página: se averigua para reconocerlos en el código
        List<ModEntry> blind = AllMods.Where(m => Nexus.IdOf(m) == null && !m.Parts.All(x => x.Id.StartsWith("SMAPI.", StringComparison.OrdinalIgnoreCase))).ToList();
        if (blind.Count > 0)
            try
            {
                foreach (Nexus.Update u in Lookup(blind.SelectMany(m => m.Parts).Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase)).Where(x => !string.IsNullOrEmpty(x.NexusId)))
                    foreach (ModEntry m in blind.Where(m => Nexus.IdOf(m) == null && m.Parts.Any(x => x.Id.Equals(u.Id, StringComparison.OrdinalIgnoreCase)))) SetPage(m, u.NexusId);
            }
            catch (UserException) { }
        Dictionary<string, string> latest = new Dictionary<string, string>();
        try { latest = LatestOf(c.Items.Where(i => i.NexusId != "" && i.Version == "").Select(i => i.NexusId)); } catch (UserException) { }
        foreach (CodeItem i in c.Items)
        {
            string v;
            if (i.NexusId != "") i.Title = NameOf(i.NexusId);
            if (latest.TryGetValue(i.NexusId, out v)) i.Latest = CodeItem.Clean(v, 40);
        }
    }

    // ---- lo que se sabe de cada página de Nexus (se lee al abrirla en el navegador del launcher) ----

    string PagesInfoFile { get { return Path.Combine(Root, "nexus.txt"); } }
    Dictionary<string, PageInfo> pages;

    Dictionary<string, PageInfo> PagesInfo
    {
        get
        {
            if (pages == null)
                pages = Fs.ReadInfo(PagesInfoFile).Select(k => PageInfo.Parse(k.Key, k.Value)).Where(x => x != null).ToDictionary(x => x.Id);
            return pages;
        }
    }

    public string NameOf(string nexus)
    {
        ModEntry m = AllMods.FirstOrDefault(x => Nexus.IdOf(x) == nexus);
        PageInfo i;
        return m != null ? m.Title : PagesInfo.TryGetValue(nexus, out i) ? i.Name : "";
    }

    public void SawPage(PageInfo n)
    {
        PageInfo old;
        // si sigue siendo el mismo archivo principal, vale lo que se sabía de la versión instalada
        if (PagesInfo.TryGetValue(n.Id, out old) && old.Installed != "" && (n.MainDate == 0 || n.MainDate == old.MainDate)) n.Installed = old.Installed;
        if (n.MainDate == 0 && old != null) { n.MainDate = old.MainDate; n.MainName = old.MainName; }
        PagesInfo[n.Id] = n;
        SavePages();
    }

    void SavePages() { File.WriteAllLines(PagesInfoFile, PagesInfo.Values.Select(x => x.Id + "=" + x.Line()).ToArray(), Encoding.UTF8); }

    // El archivo bajado era el principal más reciente: la versión de su manifest es la última.
    void NoteInstalled(Profile p, List<string> added, string nexus, long fileDate)
    {
        PageInfo i;
        if (nexus == null || fileDate == 0 || !PagesInfo.TryGetValue(nexus, out i) || i.MainDate == 0 || fileDate < i.MainDate) return;
        ModEntry m = p.Mods.FirstOrDefault(x => added.Contains(x.Folder) && Nexus.IdOf(x) == nexus);
        if (m == null) return;
        i.Installed = CodeItem.Clean(m.ShownVersion, 40);
        SavePages();
    }

    bool IsLastOnPage(ModEntry m, string nexus)
    {
        PageInfo i;
        if (!PagesInfo.TryGetValue(nexus, out i) || i.Seen < DateTime.UtcNow.AddDays(-2)) return false;
        if (m.Downloaded != "") return m.IsVersion(i.Version) || m.Downloaded == i.Installed;
        return m.Parts.Any(x => x.Version != "" && (SameVersion(x.Version, i.Version) || x.Version == i.Installed
            || Regex.IsMatch(i.MainName, @"(?<![\d.])v?" + Regex.Escape(x.Version) + @"(?![\d.]*\d)", RegexOptions.IgnoreCase)));
    }

    // ---- uso del código ----

    string ListFile(Profile p) { return Path.Combine(p.Dir, "lista.txt"); }

    static bool Is(ModEntry m, CodeItem i)
    {
        return i.NexusId != "" ? Nexus.IdOf(m) == i.NexusId : m.Parts.Any(x => x.Id.Equals(i.Uid, StringComparison.OrdinalIgnoreCase));
    }

    // Crea (o pone al día) el perfil del código: activa los mods que ya tiene, copia los que tenga otro perfil y anota la lista.
    public Profile ApplyCode(ProfileCode c)
    {
        Profile p = Profiles.FirstOrDefault(x => SameId(x.PackageId, c.Id));
        if (p == null)
        {
            string n = c.Name;
            for (int i = 2; Profiles.Any(x => x.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)); i++) n = c.Name + " " + i;
            p = Create(n);
            p.PackageId = c.Id + Guid.NewGuid().ToString("N").Substring(8);
            p.SaveInfoFile();
        }
        File.WriteAllLines(ListFile(p), c.Items.Select(i => i.Line()).ToArray(), Encoding.UTF8);
        foreach (ModEntry m in p.Mods.ToList())
        {
            if (c.Items.Any(i => Is(m, i))) p.Set(m.Folder, true);
            else if (!m.Parts.All(x => x.Id.StartsWith("SMAPI.", StringComparison.OrdinalIgnoreCase))) p.Set(m.Folder, false);
        }
        // lo que ya tiene otro perfil, en la versión pedida, no hace falta descargarlo
        foreach (CodeItem i in c.Items.Where(x => !p.Mods.Any(m => Is(m, x))))
        {
            ModSource s = Profiles.Where(o => o.Id != p.Id).SelectMany(o => o.Mods.Where(m => Is(m, i)).Select(m => new ModSource { Mod = m, From = o }))
                .FirstOrDefault(x => i.Version != "" ? x.Mod.Parts.Any(q => SameVersion(q.Version, i.Version)) : i.Latest == "" || ModEntry.CompareVersions(x.Mod.Version, i.Latest) >= 0);
            if (s != null) p.CopyFrom(s.From, s.Mod, false);
        }
        return p;
    }

    public void ForgetList(Profile p) { File.Delete(ListFile(p)); }

    // Mods de la lista del código que faltan o no coinciden con la versión pedida.
    public List<Pending> PendingOf(Profile p)
    {
        List<Pending> r = new List<Pending>();
        if (!File.Exists(ListFile(p))) return r;
        foreach (CodeItem i in File.ReadAllLines(ListFile(p), Encoding.UTF8).Select(CodeItem.Parse).Where(x => x != null))
        {
            if (i.Title == "" && i.NexusId != "") i.Title = NameOf(i.NexusId);
            ModEntry m = p.Mods.FirstOrDefault(x => Is(x, i));
            if (m == null) { r.Add(new Pending { Item = i }); continue; }
            if (i.Want == "" || m.IsVersion(i.Want) || (m.Downloaded == "" && m.Parts.Any(x => SameVersion(x.Version, i.Want)))) continue;
            int cmp = ModEntry.CompareVersions(m.ShownVersion, i.Want);
            if (cmp > 0 && i.Version == "") continue; // pide la última y ya se tiene algo más nuevo
            r.Add(new Pending { Item = i, Have = m.ShownVersion, Newer = cmp > 0 });
        }
        return r;
    }

    // ¿estos mods (aún sin instalar) son alguno de los que faltan?
    public static bool Covers(List<Manifest> mods, string nexus, List<Pending> need)
    {
        ModEntry e = new ModEntry { Folder = "x", Parts = mods };
        return mods.Count > 0 && need.Any(n => (n.Item.NexusId != "" && n.Item.NexusId == nexus) || Is(e, n.Item));
    }

    // Recuerda la página de la que se bajó un mod cuyo manifest no la indica (o indica otra) y que el perfil esperaba.
    public void LearnPage(Profile p, List<string> added, string nexus, long fileDate, string fileVersion = null)
    {
        if (nexus == null) return;
        foreach (ModEntry m in p.Mods.Where(m => added.Contains(m.Folder) && Nexus.IdOf(m) == null)) SetPage(m, nexus);
        if (added.Count > 0 && PendingOf(p).Any(x => x.Have == null && x.Item.NexusId == nexus))
            SetPage(p.Mods.First(m => added.Contains(m.Folder)), nexus);
        // la versión que dice Nexus del archivo bajado, por si su manifest dice otra
        if (fileVersion != null)
        {
            PageInfo i;
            if (PagesInfo.TryGetValue(nexus, out i) && ModEntry.Slug(i.Version) == ModEntry.Slug(fileVersion)) fileVersion = i.Version;
            foreach (ModEntry m in p.Mods.Where(m => added.Contains(m.Folder) && Nexus.IdOf(m) == nexus)) SetDownloaded(p, m, fileVersion);
        }
        NoteInstalled(p, added, nexus, fileDate);
    }

    public void SetDownloaded(Profile p, ModEntry m, string version)
    {
        string dir = p.ModDir(m.Folder);
        if (dir != null) m.SetDownloaded(dir, version);
    }
}
