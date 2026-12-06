// Nexus Mods sin clave de API: páginas en el navegador, vigilancia de Descargas y actualizaciones por el servicio de SMAPI.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

static class Nexus
{
    public static string Base = "https://www.nexusmods.com"; // solo cambia en pruebas (/web:)
    public static string Home { get { return Base + "/games/stardewvalley/mods"; } }

    public static string Page(string id) { return Base + "/stardewvalley/mods/" + id + "?tab=files"; }

    public static void Open(string url)
    {
        Uri u;
        if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "https" && u.Scheme != "http")) throw new UserException(L.T("Dirección no válida: ") + url);
        Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
    }

    // página del mod según sus UpdateKeys ("Nexus:1915"), o null
    public static string PageOf(ModEntry m) { string id = IdOf(m); return id == null ? null : Page(id); }

    // páginas de mods cuyo manifest no la indica: las conocidas y las que añada el usuario (paginas.txt)
    public static readonly Dictionary<string, string> Pages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { "BundleIndicator.CommunityCenter", "56224" }
    };

    // acepta el número o la dirección de la página
    public static string ParsePage(string s)
    {
        Match x = Regex.Match(s.Trim(), @"^(?:https?://(?:www\.)?nexusmods\.com/(?:games/)?stardewvalley/mods/)?(\d{1,9})(?:[/?#].*)?$", RegexOptions.IgnoreCase);
        if (!x.Success) throw new UserException(L.T("Pega la dirección del mod en Nexus, por ejemplo:\nhttps://www.nexusmods.com/stardewvalley/mods/1915"));
        return x.Groups[1].Value;
    }

    public static string IdOf(ModEntry m)
    {
        string known = m.Parts.Select(p => Pages.ContainsKey(p.Id) ? Pages[p.Id] : null).FirstOrDefault(x => x != null);
        if (known != null) return known;
        foreach (string k in m.Parts.SelectMany(p => p.UpdateKeys))
        {
            Match x = Regex.Match(k, @"^\s*nexus\s*:\s*(\d+)", RegexOptions.IgnoreCase);
            if (x.Success) return x.Groups[1].Value;
        }
        return null;
    }

    public class Update { public string Id, Version, Url, NexusId, Name, Main; }

    // Consulta smapi.io. Solo se envían identificadores y versiones de mods. Es un servicio público no garantizado.
    public static List<Update> Query(IEnumerable<Manifest> mods, Version smapi, Version game, bool metadata)
    {
        Dictionary<string, object> body = new Dictionary<string, object>();
        body["mods"] = mods.Select(m =>
        {
            Dictionary<string, object> o = new Dictionary<string, object>();
            o["id"] = m.Id;
            // si el manifest no dice su página de Nexus pero el launcher la conoce, se usa esa
            List<string> keys = m.UpdateKeys.ToList();
            string page;
            if (m.Id != null && !keys.Any(k => Regex.IsMatch(k, @"^\s*nexus\s*:", RegexOptions.IgnoreCase)) && Pages.TryGetValue(m.Id, out page)) keys.Add("Nexus:" + page);
            if (keys.Count > 0) o["updateKeys"] = keys;
            if (!string.IsNullOrEmpty(m.Version)) o["installedVersion"] = m.Version;
            return o;
        }).ToList();
        body["apiVersion"] = smapi.ToString();
        body["gameVersion"] = game.ToString();
        body["platform"] = "Windows";
        body["includeExtendedMetadata"] = metadata;

        JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 20000000 };
        byte[] data = Encoding.UTF8.GetBytes(js.Serialize(body));
        string json;
        try
        {
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create("https://smapi.io/api/v" + smapi + "/mods");
            r.Method = "POST";
            r.ContentType = "application/json";
            r.UserAgent = "StardewModLauncher/1.1";
            r.Timeout = r.ReadWriteTimeout = 20000;
            using (Stream s = r.GetRequestStream()) s.Write(data, 0, data.Length);
            using (WebResponse resp = r.GetResponse())
            using (StreamReader rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) json = rd.ReadToEnd();
        }
        catch (WebException ex) { throw new UserException(L.T("No se pudo consultar las versiones de los mods (smapi.io): ") + ex.Message); }
        return Parse(json);
    }

    public static List<Update> Parse(string json)
    {
        List<Update> list = new List<Update>();
        object[] arr = null;
        try { arr = new JavaScriptSerializer { MaxJsonLength = 20000000 }.DeserializeObject(json) as object[]; } catch { }
        if (arr == null) throw new UserException(L.T("smapi.io devolvió una respuesta que no se entiende."));
        foreach (object o in arr)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>;
            if (d == null) continue;
            Update u = new Update { Id = Val(d, "id") };
            Dictionary<string, object> s = Obj(d, "suggestedUpdate"), m = Obj(d, "metadata");
            if (s != null) { u.Version = Val(s, "version"); u.Url = Val(s, "url"); }
            if (m != null) { u.NexusId = Val(m, "nexusID"); u.Name = Val(m, "name"); Dictionary<string, object> v = Obj(m, "main"); if (v != null) u.Main = Val(v, "version"); }
            list.Add(u);
        }
        return list;
    }

    static Dictionary<string, object> Obj(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null; }
    static string Val(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : ""; }
}

// Archivos comprimidos: zip propio; 7z y rar con el tar.exe de Windows (libarchive).
static class Archive
{
    public static readonly string[] Ext = { ".zip", ".7z", ".rar" };

    public static bool Is(string file) { return Ext.Contains(Path.GetExtension(file).ToLowerInvariant()); }

    static string Tar(string args, string file)
    {
        string exe = Path.Combine(Environment.SystemDirectory, "tar.exe");
        if (!File.Exists(exe)) throw new UserException(L.T("Este Windows no puede abrir ") + Path.GetExtension(file) + L.T(". Descomprímelo y usa \"Añadir carpeta\"."));
        ProcessStartInfo si = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using (Process p = Process.Start(si))
        {
            StringBuilder err = new StringBuilder();
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) err.AppendLine(e.Data); };
            p.BeginErrorReadLine();
            string o = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) throw new UserException(L.T("No se pudo abrir ") + Path.GetFileName(file) + L.T(". Descomprímelo a mano y usa \"Añadir carpeta\"."));
            return o;
        }
    }

    static List<string> Names(string file)
    {
        if (Path.GetExtension(file).ToLowerInvariant() == ".zip")
            using (FileStream fs = File.OpenRead(file))
            using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Read)) return z.Entries.Select(e => e.FullName).ToList();
        return Tar("-tf \"" + file + "\"", file).Split('\n').Select(l => l.Trim()).ToList();
    }

    // ¿contiene algún mod de SMAPI?
    public static bool HasMod(string file)
    {
        try { return Names(file).Any(n => Regex.IsMatch(n, @"(^|[/\\])manifest\.json$", RegexOptions.IgnoreCase)); }
        catch { return false; }
    }

    // id de Nexus en el nombre del archivo ("Nombre-1915-2-9-1-1699999999.zip"), o null
    public static string NexusId(string file)
    {
        Match m = Regex.Match(Path.GetFileNameWithoutExtension(file), @"-(\d{1,9})-[\w-]*-\d{9,}(\s*\(\d+\))?$");
        return m.Success ? m.Groups[1].Value : null;
    }

    // versión del archivo según su nombre de Nexus ("Mod-1234-1-3-0-1764904560.zip" -> "1.3.0"), o null
    public static string NexusVersion(string file, string nexus)
    {
        if (nexus == null) return null;
        Match m = Regex.Match(Path.GetFileNameWithoutExtension(file), "-" + Regex.Escape(nexus) + @"-([A-Za-z0-9][\w-]*?)-\d{9,12}(\s*\(\d+\))?$");
        return m.Success ? Regex.Replace(m.Groups[1].Value, @"(?<=\d)-(?=\d)", ".") : null;
    }

    // fecha del archivo en Nexus, que va al final de su nombre (0 si no está)
    public static long NexusDate(string file)
    {
        Match m = Regex.Match(Path.GetFileNameWithoutExtension(file), @"-(\d{9,12})(\s*\(\d+\))?$");
        return m.Success ? long.Parse(m.Groups[1].Value) : 0;
    }

    // mods que contiene, sin instalarlos
    public static List<Manifest> Manifests(string file)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "launcher-mod-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            if (Path.GetExtension(file).ToLowerInvariant() == ".zip")
            {
                // basta con extraer los manifest, cada uno en su carpeta numerada
                int n = 0;
                using (FileStream fs = File.OpenRead(file))
                using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Read))
                    foreach (ZipArchiveEntry e in z.Entries.Where(e => e.Name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase) && e.Length < 1000000))
                    {
                        string d = Path.Combine(tmp, (n++).ToString());
                        Directory.CreateDirectory(d);
                        e.ExtractToFile(Path.Combine(d, "manifest.json"));
                    }
            }
            else Extract(file, tmp);
            List<string> dirs = new List<string>();
            ModEntry.Find(Fs.Long(tmp), dirs);
            return dirs.Select(d => Manifest.Read(Path.Combine(d, "manifest.json"))).Where(m => m != null).ToList();
        }
        catch { return new List<Manifest>(); }
        finally { try { Fs.Delete(tmp); } catch { } }
    }

    public static void Extract(string file, string tmp)
    {
        // con el manifest en la raíz, el nombre del archivo hace de carpeta
        string into = Names(file).Any(n => Regex.IsMatch(n, @"^(\./)?manifest\.json$", RegexOptions.IgnoreCase))
            ? Path.Combine(tmp, CleanName(Path.GetFileNameWithoutExtension(file))) : tmp;
        Directory.CreateDirectory(into);
        if (Path.GetExtension(file).ToLowerInvariant() == ".zip")
        {
            using (FileStream fs = File.OpenRead(file)) Fs.Unzip(fs, into, delegate { });
            return;
        }
        // tar ya rechaza rutas con ".." y absolutas; además, no se aceptan enlaces
        Tar("-xf \"" + file + "\" -C \"" + into + "\"", file);
        foreach (string f in Directory.EnumerateFileSystemEntries(Fs.Long(into), "*", SearchOption.AllDirectories))
            if ((File.GetAttributes(f) & FileAttributes.ReparsePoint) != 0) throw new UserException(L.T("El archivo contiene enlaces no permitidos."));
    }

    // los archivos de Nexus acaban en "-<id>-<versión>-<fecha>": quitarlo
    public static string CleanName(string n)
    {
        string c = Fs.SafeName(Regex.Replace(n, @"-\d{2,}-[\w-]*-\d{9,}(\s*\(\d+\))?$", ""));
        return c == "" ? "mod" : c;
    }
}

// Avisa cuando aparece en Descargas un archivo nuevo que contiene mods.
class DownloadWatcher : IDisposable
{
    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    readonly FileSystemWatcher w;
    readonly Action<string> found;
    readonly HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public static string Folder()
    {
        Guid id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        IntPtr p;
        if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out p) != 0) return null;
        try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
    }

    public DownloadWatcher(string dir, Action<string> found)
    {
        this.found = found;
        w = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName, InternalBufferSize = 65536 };
        w.Created += (s, e) => Check(e.FullPath);
        w.Renamed += (s, e) => Check(e.FullPath); // el navegador renombra al terminar (.crdownload, .part)
        w.EnableRaisingEvents = true;
    }

    void Check(string file)
    {
        if (!Archive.Is(file)) return;
        lock (seen) if (!seen.Add(file)) return;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                // esperar a que termine de escribirse: se abre en exclusiva y el tamaño no cambia
                long last = -1;
                for (int i = 0; i < 600; i++)
                {
                    Thread.Sleep(1000);
                    if (!File.Exists(file)) return;
                    long len = -1;
                    try { using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) len = f.Length; } catch (IOException) { }
                    if (len > 0 && len == last) { if (Archive.HasMod(file)) found(file); return; }
                    last = len;
                }
            }
            catch { }
            finally { lock (seen) seen.Remove(file); }
        });
    }

    public void Dispose() { w.Dispose(); }
}
