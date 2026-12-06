// Motor del launcher: perfiles, partidas y arranque del juego.
// C# 5 (compilador incluido en Windows), sin dependencias externas.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

[assembly: TargetFramework(".NETFramework,Version=v4.7.2")]
[assembly: AssemblyTitle("Stardew mod launcher")]

class UserException : Exception { public UserException(string m) : base(m) { } }

// Utilidades de archivos. Long() añade el prefijo que permite rutas de más de 260 caracteres.
static class Fs
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLink(string newFile, string existing, IntPtr security);

    // tipos que los mods no modifican: se enlazan en vez de copiarse para no duplicar espacio
    static readonly HashSet<string> Static = new HashSet<string>(
        new[] { ".png", ".ogg", ".wav", ".dll", ".pdb", ".tmx", ".tbin", ".tsx", ".xnb" }, StringComparer.OrdinalIgnoreCase);

    static bool SameContent(string a, string b)
    {
        using (FileStream x = File.OpenRead(a))
        using (FileStream y = File.OpenRead(b))
        {
            if (x.Length != y.Length) return false;
            byte[] p = new byte[65536], q = new byte[65536];
            int n;
            while ((n = x.Read(p, 0, p.Length)) > 0)
            {
                int m = 0, r;
                while (m < n && (r = y.Read(q, m, n - m)) > 0) m += r;
                if (m != n) return false;
                for (int i = 0; i < n; i++) if (p[i] != q[i]) return false;
            }
            return true;
        }
    }

    // sustituye file por un enlace a existing si son estáticos e idénticos
    public static bool LinkIfSame(string existing, string file)
    {
        if (!Static.Contains(Path.GetExtension(file)) || !File.Exists(existing) || new FileInfo(existing).Length != new FileInfo(file).Length || !SameContent(existing, file)) return false;
        string tmp = file + ".enlace";
        if (!CreateHardLink(tmp, existing, IntPtr.Zero)) return false;
        try { File.Delete(file); File.Move(tmp, file); }
        catch { if (File.Exists(file)) File.Delete(tmp); else File.Move(tmp, file); throw; }
        return true;
    }

    public static bool Link(string existing, string newFile) { return Static.Contains(Path.GetExtension(existing)) && CreateHardLink(newFile, existing, IntPtr.Zero); }

    public static string Long(string p)
    {
        return Regex.IsMatch(p, @"^[A-Za-z]:\\") ? @"\\?\" + p : p;
    }

    public static string Short(string p) { return p.StartsWith(@"\\?\") ? p.Substring(4) : p; }

    public static void Delete(string path)
    {
        path = Long(path);
        if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); return; }
        if (!Directory.Exists(path)) return;
        foreach (string f in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            if ((File.GetAttributes(f) & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(path, true);
    }

    public static void Move(string src, string dst)
    {
        src = Long(src); dst = Long(dst);
        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        if (Directory.Exists(src)) Directory.Move(src, dst); else File.Move(src, dst);
    }

    // Copia un árbol; con link=true enlaza los archivos estáticos (mismo disco) y copia el resto.
    public static void CopyTree(string src, string dst, bool link)
    {
        src = Long(src); dst = Long(dst);
        Directory.CreateDirectory(dst);
        foreach (string d in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dst + d.Substring(src.Length));
        foreach (string f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            string to = dst + f.Substring(src.Length);
            if (link && Static.Contains(Path.GetExtension(f)) && CreateHardLink(to, f, IntPtr.Zero)) continue;
            File.Copy(f, to, true);
        }
    }

    public static string SafeName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim().TrimEnd('.');
    }

    // Extrae un zip comprobando que nada salga de la carpeta de destino.
    public static void Unzip(Stream stream, string dir, Action<int> progress)
    {
        dir = Long(Path.GetFullPath(dir));
        using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read, false, Encoding.UTF8))
        {
            long total = Math.Max(1, zip.Entries.Sum(e => e.Length)), done = 0;
            foreach (ZipArchiveEntry e in zip.Entries)
            {
                string rel = e.FullName.Replace('/', '\\');
                if (rel.Split('\\').Any(p => p == "..") || rel.Contains(":") || rel.StartsWith("\\"))
                    throw new UserException(L.T("El archivo zip contiene rutas no válidas."));
                string dst = dir + "\\" + rel;
                if (rel.EndsWith("\\")) { Directory.CreateDirectory(dst.TrimEnd('\\')); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                e.ExtractToFile(dst, true);
                if (new FileInfo(dst).Length != e.Length) throw new UserException(L.T("El archivo está dañado; vuelve a descargarlo."));
                done += e.Length;
                progress((int)(done * 100 / total));
            }
        }
    }

    public static Dictionary<string, string> ReadInfo(string file)
    {
        return ParseInfo(File.Exists(file) ? File.ReadAllLines(file, Encoding.UTF8) : new string[0]);
    }

    public static Dictionary<string, string> ParseInfo(IEnumerable<string> lines)
    {
        Dictionary<string, string> d = new Dictionary<string, string>();
        foreach (string line in lines)
        {
            int i = line.IndexOf('=');
            if (i > 0) d[line.Substring(0, i).Trim().TrimStart('\uFEFF')] = line.Substring(i + 1).Trim();
        }
        return d;
    }

    public static string Get(Dictionary<string, string> d, string k) { string v; return d.TryGetValue(k, out v) ? v : ""; }
}

class Manifest
{
    public string Id, Name, Version, Author, Description;
    public List<string> Requires = new List<string>(), UpdateKeys = new List<string>();
    public string Dir; // carpeta que contiene el manifest.json

    public static Manifest Read(string file)
    {
        try
        {
            string json = Clean(File.ReadAllText(Fs.Long(file)));
            Dictionary<string, object> o = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (o == null) return null;
            o = new Dictionary<string, object>(o, StringComparer.OrdinalIgnoreCase);
            Manifest m = new Manifest
            {
                Id = Str(o, "UniqueID"), Name = Str(o, "Name"), Version = Str(o, "Version"), Author = Str(o, "Author"), Description = Str(o, "Description")
            };
            if (m.Id == "") return null;
            m.Dir = Path.GetDirectoryName(Fs.Long(file));
            object keys;
            if (o.TryGetValue("UpdateKeys", out keys) && keys is IEnumerable && !(keys is string))
                foreach (object k in (IEnumerable)keys) if (k != null) m.UpdateKeys.Add(Convert.ToString(k, CultureInfo.InvariantCulture));
            if (o.ContainsKey("ContentPackFor")) AddDep(m, o["ContentPackFor"]);
            object deps;
            if (o.TryGetValue("Dependencies", out deps) && deps is IEnumerable && !(deps is string))
                foreach (object d in (IEnumerable)deps) AddDep(m, d);
            return m;
        }
        catch { return null; }
    }

    static void AddDep(Manifest m, object o)
    {
        Dictionary<string, object> d = o as Dictionary<string, object>;
        if (d == null) return;
        d = new Dictionary<string, object>(d, StringComparer.OrdinalIgnoreCase);
        if (d.ContainsKey("IsRequired") && Str(d, "IsRequired").ToLowerInvariant() == "false") return;
        string id = Str(d, "UniqueID");
        if (id != "") m.Requires.Add(id);
    }

    static string Str(Dictionary<string, object> o, string k)
    {
        object v;
        if (!o.TryGetValue(k, out v) || v == null) return "";
        return Convert.ToString(v, CultureInfo.InvariantCulture).Trim();
    }

    // quita comentarios y comas finales, que los manifest.json de mods permiten
    static string Clean(string s)
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '"')
            {
                int start = i;
                for (i++; i < s.Length && s[i] != '"'; i++) if (s[i] == '\\') i++;
                sb.Append(s, start, Math.Min(i + 1, s.Length) - start);
            }
            else if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; sb.Append('\n'); }
            else if (c == '/' && i + 1 < s.Length && s[i + 1] == '*') { int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal); i = e < 0 ? s.Length : e + 1; }
            else if (c == '}' || c == ']')
            {
                int k = sb.Length - 1;
                while (k >= 0 && char.IsWhiteSpace(sb[k])) k--;
                if (k >= 0 && sb[k] == ',') sb.Remove(k, 1);
                sb.Append(c);
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }
}

// Una carpeta de mod de un perfil; puede agrupar varios mods (p. ej. código + paquetes de contenido).
class ModEntry
{
    public string Folder;
    public List<Manifest> Parts = new List<Manifest>();

    public string Title { get { return Parts.Count == 1 ? Parts[0].Name : Folder; } }
    // la del mod principal (el que dice su página de Nexus), no la del primer paquete que aparezca
    public string Version
    {
        get
        {
            Manifest main = Parts.FirstOrDefault(p => p.UpdateKeys.Any(k => Regex.IsMatch(k, @"^\s*nexus\s*:", RegexOptions.IgnoreCase))) ?? Parts.FirstOrDefault();
            return main == null ? "" : main.Version ?? "";
        }
    }

    // Versión del archivo de Nexus que se instaló, cuando su manifest dice otra (el autor no lo actualizó). "" si no se sabe.
    public string Downloaded = "";
    public const string Marker = "launcher-version.txt";
    string Fingerprint { get { return string.Join(",", Parts.Select(p => p.Id + "@" + p.Version)); } }
    public string ShownVersion { get { return Downloaded != "" ? Downloaded : Version; } }
    public static string Slug(string v) { return Regex.Replace((v ?? "").ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-'); }

    // ¿es esta la versión instalada?
    public bool IsVersion(string v)
    {
        if (Downloaded != "") return Slug(v) == Slug(Downloaded);
        return Parts.Any(p => Slug(p.Version) == Slug(v) || SameVersion(p.Version, v));
    }

    // Anota en la carpeta del mod qué versión de Nexus es; viaja con el mod al copiarlo a otro perfil.
    public void SetDownloaded(string dir, string v)
    {
        string f = Fs.Long(Path.Combine(dir, Marker));
        if (File.Exists(f)) File.Delete(f); // borrar y crear: puede estar enlazado con el de otro perfil
        Downloaded = "";
        if (string.IsNullOrEmpty(v) || Parts.Any(p => Slug(p.Version) == Slug(v))) return; // el manifest ya lo dice
        File.WriteAllLines(f, new[] { "version=" + CodeItem.Clean(v, 40), "manifest=" + Fingerprint }, Encoding.UTF8);
        Downloaded = CodeItem.Clean(v, 40);
    }
    public string Author { get { return Parts.Select(p => p.Author).FirstOrDefault() ?? ""; } }
    public string Description { get { return Parts.Select(p => p.Description).OrderByDescending(d => d.Length).FirstOrDefault() ?? ""; } }

    public static ModEntry Read(string dir)
    {
        ModEntry m = new ModEntry { Folder = Path.GetFileName(dir).TrimStart('.') };
        List<string> dirs = new List<string>();
        Find(Fs.Long(dir), dirs);
        foreach (string d in dirs)
        {
            Manifest x = Manifest.Read(Path.Combine(d, "manifest.json"));
            if (x != null) m.Parts.Add(x);
        }
        if (m.Parts.Count == 0) return null;
        // si el manifest cambió desde que se anotó (se instaló otra cosa encima), la nota ya no vale
        Dictionary<string, string> note = Fs.ReadInfo(Path.Combine(Fs.Long(dir), Marker));
        if (Fs.Get(note, "manifest") == m.Fingerprint) m.Downloaded = Fs.Get(note, "version") ?? "";
        return m;
    }

    // carpetas con manifest.json bajo dir (dir incluido)
    public static void Find(string dir, List<string> found)
    {
        if (File.Exists(Path.Combine(dir, "manifest.json"))) { found.Add(dir); return; }
        foreach (string sub in Directory.GetDirectories(dir))
            if (!Path.GetFileName(sub).StartsWith(".")) Find(sub, found);
    }

    // mismos números y mismo sufijo ("1.2" = "1.2.0", pero "2.0.2-unofficial.18" no es "2.0.2-unofficial.19")
    public static bool SameVersion(string a, string b)
    {
        Func<string, string> pre = v => v.Contains("-") ? v.Substring(v.IndexOf('-')).ToLowerInvariant() : "";
        return CompareVersions(a ?? "", b ?? "") == 0 && pre(a ?? "") == pre(b ?? "");
    }

    public static int CompareVersions(string a, string b)
    {
        Func<string, int[]> nums = v => Regex.Matches(v.Split('-', '+')[0], @"\d{1,8}").Cast<Match>().Select(m => int.Parse(m.Value)).ToArray();
        int[] x = nums(a), y = nums(b);
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            int c = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
            if (c != 0) return c;
        }
        return 0;
    }
}

class SaveInfo
{
    public string Dir, Name;
    public DateTime Date;
}

partial class Profile
{
    public string Id, Name, PackageId = ""; // PackageId: identifica el perfil al compartirlo y actualizarlo
    readonly Library lib;

    public Profile(Library lib, string id, string name) { this.lib = lib; Id = id; Name = name; }

    public string Dir { get { return Path.Combine(lib.ProfilesDir, Id); } }
    public string DataDir { get { return Path.Combine(Library.SavesRoot, Id); } }
    public string SavesDir { get { return Path.Combine(DataDir, "Saves"); } }
    public string BackupsDir { get { return Path.Combine(DataDir, "Respaldos"); } }

    string On(string folder) { return Path.Combine(ModsDir, folder); }
    string Off(string folder) { return Path.Combine(ModsDir, "." + folder); } // SMAPI ignora lo que empieza por punto

    public bool IsOn(string folder) { return Directory.Exists(Fs.Long(On(folder))); }
    public bool Has(string folder) { return IsOn(folder) || Directory.Exists(Fs.Long(Off(folder))); }

    public void Set(string folder, bool on)
    {
        bool isOn = IsOn(folder);
        if (on == isOn) return;
        if (on)
        {
            if (!Directory.Exists(Fs.Long(Off(folder)))) return; // no está en este perfil
            Fs.Move(Off(folder), On(folder));
        }
        else
        {
            Fs.Delete(Off(folder));
            Fs.Move(On(folder), Off(folder));
        }
        Rescan();
    }

    // Pone en el perfil el mod que hay en src; si ya estaba, conserva su configuración, sus datos y si está activo.
    public void Replace(string folder, string src)
    {
        Rescan();
        string cur = IsOn(folder) ? On(folder) : Off(folder);
        string tmp = Path.Combine(Dir, "_nuevo"), old = Path.Combine(Dir, "_viejo");
        Fs.Delete(tmp); Fs.Delete(old);
        Fs.CopyTree(src, tmp, true);
        if (!Has(folder)) { Fs.Move(tmp, On(folder)); return; }
        string lcur = Fs.Long(cur), ltmp = Fs.Long(tmp);
        foreach (string f in Directory.GetFiles(lcur, "*", SearchOption.AllDirectories))
        {
            string rel = f.Substring(lcur.Length), to = ltmp + rel;
            bool config = Path.GetFileName(f).Equals("config.json", StringComparison.OrdinalIgnoreCase);
            bool data = rel.IndexOf("\\data\\", StringComparison.OrdinalIgnoreCase) >= 0 && !File.Exists(to);
            if (!config && !data) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(f, to, true);
        }
        Fs.Move(cur, old);
        try { Fs.Move(tmp, cur); }
        catch { Fs.Move(old, cur); throw; }
        Fs.Delete(old);
    }

    public void Remove(string folder) { Fs.Delete(On(folder)); Fs.Delete(Off(folder)); Rescan(); }

    public void SaveInfoFile()
    {
        Directory.CreateDirectory(Dir);
        Directory.CreateDirectory(ModsDir);
        File.WriteAllText(Path.Combine(Dir, "perfil.txt"), "nombre=" + Name.Replace("\n", " ").Replace("\r", " ") + "\r\npaquete=" + PackageId + "\r\n", Encoding.UTF8);
    }

    public static List<SaveInfo> ListSaves(string dir)
    {
        List<SaveInfo> list = new List<SaveInfo>();
        if (!Directory.Exists(dir)) return list;
        foreach (string d in Directory.GetDirectories(dir))
        {
            string main = Path.Combine(d, Path.GetFileName(d));
            if (!File.Exists(main)) continue;
            list.Add(new SaveInfo { Dir = d, Name = Regex.Replace(Path.GetFileName(d), @"_\d+$", ""), Date = File.GetLastWriteTime(main) });
        }
        return list.OrderByDescending(s => s.Date).ToList();
    }

    // Copia de seguridad de las partidas antes de jugar (solo si cambiaron); conserva las 10 últimas.
    public void BackupSaves()
    {
        if (ListSaves(SavesDir).Count == 0) return;
        Directory.CreateDirectory(BackupsDir);
        string[] zips = Directory.GetFiles(BackupsDir, "*.zip").OrderByDescending(f => f, StringComparer.Ordinal).ToArray();
        DateTime last = Directory.GetFiles(SavesDir, "*", SearchOption.AllDirectories).Max(f => File.GetLastWriteTimeUtc(f));
        if (zips.Length > 0 && File.GetLastWriteTimeUtc(zips[0]) >= last) return;
        string zip = Path.Combine(BackupsDir, DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss") + ".zip");
        ZipFile.CreateFromDirectory(SavesDir, zip + ".tmp", CompressionLevel.Optimal, false);
        File.Move(zip + ".tmp", zip);
        foreach (string f in zips.Skip(9)) File.Delete(f);
    }
}

partial class Library
{
    public const string BridgeId = "LauncherMods.PerfilPartidas", BridgeFolder = "_PerfilPartidas";

    public string Game; // null si aún no se ha encontrado
    public readonly string Base; // junto al exe: ajustes
    public string Root;          // biblioteca y perfiles; la misma que Base salvo que se haya movido
    Dictionary<string, string> settings = new Dictionary<string, string>();
    public List<Profile> Profiles = new List<Profile>();

    public Library(string dir, string game)
    {
        Base = dir;
        settings = Fs.ReadInfo(Path.Combine(dir, "launcher.txt"));
        Root = Fs.Get(settings, "carpeta") != "" ? Fs.Get(settings, "carpeta") : dir;
        string saved = Fs.Get(settings, "juego");
        Game = game ?? (SteamLocator.IsGameDir(saved) ? saved : SteamLocator.Find(null));
    }

    public string Setting(string k) { return Fs.Get(settings, k); }
    public void Setting(string k, string v)
    {
        settings[k] = v;
        File.WriteAllLines(Path.Combine(Base, "launcher.txt"), settings.Select(x => x.Key + "=" + x.Value).ToArray(), Encoding.UTF8);
    }

    // fuera de la carpeta Saves normal: Steam Cloud no las toca y no se mezclan
    public static string SavesRoot
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StardewValley", "Perfiles"); }
    }
    public static string VanillaSaves
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StardewValley", "Saves"); }
    }

    public string ProfilesDir { get { return Path.Combine(Root, "perfiles"); } }
    public string Exe { get { return Package.Self; } }
    public string SmapiExe { get { return Path.Combine(Game, "StardewModdingAPI.exe"); } }
    public string Vanilla { get { return Path.Combine(Game, "Stardew Valley.exe"); } }
    public string SteamParam { get { return "\"" + Exe + "\" %command%"; } }

    public void Load()
    {
        Directory.CreateDirectory(ProfilesDir);
        foreach (KeyValuePair<string, string> k in Fs.ReadInfo(PagesFile)) Nexus.Pages[k.Key] = k.Value;
        Profiles = new List<Profile>();
        foreach (string d in Directory.GetDirectories(ProfilesDir))
        {
            string file = Path.Combine(d, "perfil.txt");
            if (!File.Exists(file)) continue;
            Profiles.Add(new Profile(this, Path.GetFileName(d), Fs.Get(Fs.ReadInfo(file), "nombre")) { PackageId = Fs.Get(Fs.ReadInfo(file), "paquete") });
        }
        Profiles = Profiles.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        LoadActive();
        MigrateLibrary();
    }

    // ---- perfiles ----

    void CheckName(string name, Profile except)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new UserException(L.T("Escribe un nombre para el perfil."));
        if (Profiles.Any(p => p != except && p.Name.Equals(name.Trim(), StringComparison.CurrentCultureIgnoreCase)))
            throw new UserException(L.T("Ya hay un perfil llamado \"") + name.Trim() + "\".");
    }

    public Profile Create(string name)
    {
        CheckName(name, null);
        Profile p = new Profile(this, Guid.NewGuid().ToString("N").Substring(0, 6), name.Trim());
        try
        {
            p.SaveInfoFile();
            Directory.CreateDirectory(p.SavesDir);
        }
        catch { Fs.Delete(p.Dir); throw; }
        Profiles.Add(p);
        Profiles = Profiles.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return p;
    }

    public Profile Duplicate(Profile src, string name, bool withSaves)
    {
        Profile p = Create(name);
        try
        {
            foreach (string d in Directory.GetDirectories(src.ModsDir))
                if (Path.GetFileName(d) != BridgeFolder) Fs.CopyTree(d, Path.Combine(p.ModsDir, Path.GetFileName(d)), true);
            if (withSaves && Directory.Exists(src.SavesDir)) Fs.CopyTree(src.SavesDir, p.SavesDir, false);
        }
        catch { Profiles.Remove(p); Fs.Delete(p.Dir); Fs.Delete(p.DataDir); throw; }
        return p;
    }

    public void Rename(Profile p, string name)
    {
        CheckName(name, p);
        p.Name = name.Trim();
        p.SaveInfoFile();
    }

    // Las partidas no se borran: pasan a "Perfiles\_eliminados".
    public void Delete(Profile p)
    {
        if (p.IsActive) Activate(null);
        if (Directory.Exists(p.DataDir))
        {
            if (Profile.ListSaves(p.SavesDir).Count > 0)
                Fs.Move(p.DataDir, Path.Combine(SavesRoot, "_eliminados", Fs.SafeName(p.Name) + " " + DateTime.Now.ToString("yyyyMMdd-HHmmss")));
            else Fs.Delete(p.DataDir);
        }
        Fs.Delete(p.Dir);
        Profiles.Remove(p);
    }

    // ---- mods ----

    string PagesFile { get { return Path.Combine(Root, "paginas.txt"); } }

    public void SetPage(ModEntry m, string page)
    {
        string id = Nexus.ParsePage(page);
        Dictionary<string, string> d = Fs.ReadInfo(PagesFile);
        foreach (Manifest x in m.Parts) d[x.Id] = Nexus.Pages[x.Id] = id;
        File.WriteAllLines(PagesFile, d.Select(k => k.Key + "=" + k.Value).ToArray(), Encoding.UTF8);
    }

    // datos ligados a una partida concreta que algunos mods dejan en su carpeta data
    public static bool IsSaveData(string f)
    {
        return Path.GetFileName(Path.GetDirectoryName(f)).Equals("data", StringComparison.OrdinalIgnoreCase)
            && Regex.IsMatch(Path.GetFileName(f), @"_\d{5,}(_SaveData)?\.(save|json)$", RegexOptions.IgnoreCase);
    }

    public void ImportSave(Profile p, SaveInfo s)
    {
        string dst = Path.Combine(p.SavesDir, Path.GetFileName(s.Dir));
        if (Directory.Exists(dst)) throw new UserException(L.T("El perfil ya tiene la partida \"") + s.Name + "\".");
        Directory.CreateDirectory(p.SavesDir);
        Fs.CopyTree(s.Dir, dst, false);
    }

    // ---- arranque ----

    // Actualizaciones disponibles: carpeta del mod -> actualización.
    public Dictionary<string, Nexus.Update> CheckUpdates(Profile p)
    {
        List<Nexus.Update> all = Nexus.Query(p.Mods.SelectMany(m => m.Parts).Where(x => !x.Id.StartsWith("SMAPI.", StringComparison.OrdinalIgnoreCase)), SmapiVersion, GameVersion, false);
        Dictionary<string, Nexus.Update> d = new Dictionary<string, Nexus.Update>();
        foreach (Nexus.Update u in all.Where(u => !string.IsNullOrEmpty(u.Version)))
        {
            ModEntry m = p.Mods.FirstOrDefault(e => e.Parts.Any(x => x.Id.Equals(u.Id, StringComparison.OrdinalIgnoreCase)));
            if (m != null && !d.ContainsKey(m.Folder) && !m.IsVersion(u.Version)) d[m.Folder] = u;
        }
        return d;
    }

    public List<Nexus.Update> Lookup(IEnumerable<string> ids)
    {
        return Nexus.Query(ids.Select(i => new Manifest { Id = i }), SmapiVersion, GameVersion, true);
    }

    Version SmapiVersion { get { return Smapi.Installed(Game) ?? Smapi.Bundled; } }
    Version GameVersion { get { return (Game == null ? null : Smapi.FileVer(Path.Combine(Game, "Stardew Valley.dll"))) ?? Res.Info("GAME"); } }

    public static bool IsRunning(string game)
    {
        foreach (Process p in Process.GetProcessesByName("StardewModdingAPI").Concat(Process.GetProcessesByName("Stardew Valley")))
        {
            try { if (p.MainModule.FileName.StartsWith(game + "\\", StringComparison.OrdinalIgnoreCase)) return true; }
            catch { return true; } // no se puede consultar su ruta: suponer que es este
        }
        return false;
    }

    // p == null: juego original, sin mods y con las partidas normales.
    public Process Play(Profile p)
    {
        if (!SteamLocator.IsGameDir(Game)) throw new UserException(L.T("No se encontró Stardew Valley. Elige su carpeta en la pestaña \"SMAPI y Steam\"."));
        if (IsRunning(Game)) throw new UserException(L.T("Stardew Valley ya está abierto."));
        ProcessStartInfo si = new ProcessStartInfo { WorkingDirectory = Game, UseShellExecute = false };
        si.EnvironmentVariables["SteamAppId"] = SteamLocator.AppId;
        si.EnvironmentVariables.Remove("SMAPI_MODS_PATH");
        si.EnvironmentVariables.Remove("SDV_PERFIL_SAVES");
        if (p == null)
        {
            Activate(null);
            si.FileName = Vanilla;
            return Process.Start(si);
        }

        if (Smapi.Installed(Game) == null) throw new UserException(L.T("Falta SMAPI. Instálalo en la pestaña \"SMAPI y Steam\"."));
        // tras una actualización del juego, SMAPI necesita la copia nueva del deps.json
        string deps = Path.Combine(Game, "Stardew Valley.deps.json"), mine = Path.Combine(Game, "StardewModdingAPI.deps.json");
        if (!File.Exists(mine) || !File.ReadAllBytes(deps).SequenceEqual(File.ReadAllBytes(mine)))
            try { File.Copy(deps, mine, true); }
            catch (UnauthorizedAccessException) { throw new UserException(L.T("El juego se actualizó. Pulsa \"Reinstalar\" en la pestaña \"SMAPI y Steam\".")); }

        p.BackupSaves();
        Activate(p);

        // mod que separa las partidas; si no se puede preparar, no se abre el juego
        string bridge = Path.Combine(p.ModsDir, BridgeFolder);
        Directory.CreateDirectory(bridge);
        Directory.CreateDirectory(p.SavesDir);
        Res.Save("PerfilPartidas.dll", Path.Combine(bridge, "PerfilPartidas.dll"));
        Res.Save("PerfilPartidas.json", Path.Combine(bridge, "manifest.json"));
        File.WriteAllText(Path.Combine(bridge, "partidas.txt"), p.SavesDir, new UTF8Encoding(false));
        string cfg = Path.Combine(p.ModsDir, "SMAPI-config.json");
        if (!File.Exists(cfg)) File.WriteAllText(cfg, "{\r\n    \"ModsToLoadEarly\": [ \"" + BridgeId + "\" ]\r\n}\r\n");

        si.FileName = SmapiExe;
        si.Arguments = "--mods-path \"" + p.ModsDir + "\"";
        si.EnvironmentVariables["SDV_PERFIL_SAVES"] = p.SavesDir;
        si.EnvironmentVariables["SDV_PERFIL_LANG"] = L.En ? "en" : "es";
        return Process.Start(si);
    }
}

