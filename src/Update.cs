// Actualización del propio launcher desde las releases de GitHub.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

class Release
{
    public Version Version;
    public string Url, Sha256, Page;
    public long Size;
}

static class Updater
{
    public const string Asset = "Launcher-Stardew.exe";
    public static string Api = "https://api.github.com"; // solo cambia en pruebas (/api:, y solo a este equipo)

    public static string Repo { get { return Res.Text("REPO"); } }
    public static Version Current { get { Version v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, v.Build); } }

    static bool Local(Uri u) { return u.IsLoopback && Api.StartsWith("http://127.0.0.1:"); }

    // solo GitHub, por https, también en las redirecciones
    static void CheckHost(Uri u)
    {
        bool ok = u.Scheme == "https" && (u.Host == "api.github.com" || u.Host == "github.com" || u.Host.EndsWith(".githubusercontent.com"));
        if (!ok && !Local(u)) throw new UserException(L.T("La actualización apunta a un sitio inesperado (") + u.Host + L.T("); no se descarga."));
    }

    static HttpWebResponse Open(string url, string accept)
    {
        for (int i = 0; i < 6; i++)
        {
            Uri u = new Uri(url);
            CheckHost(u);
            HttpWebRequest r = (HttpWebRequest)WebRequest.Create(u);
            r.UserAgent = "StardewModLauncher/" + Current;
            r.Accept = accept;
            r.AllowAutoRedirect = false;
            r.Timeout = r.ReadWriteTimeout = 20000;
            HttpWebResponse p = (HttpWebResponse)r.GetResponse();
            int code = (int)p.StatusCode;
            if (code < 300 || code >= 400) return p;
            url = new Uri(u, p.Headers["Location"]).AbsoluteUri;
            p.Close();
        }
        throw new UserException(L.T("Demasiadas redirecciones al descargar la actualización."));
    }

    // La versión más nueva publicada, o null si ya se tiene. Lanza si no se puede consultar.
    public static Release Check()
    {
        if (Repo == "") return null;
        string json;
        using (HttpWebResponse p = Open(Api + "/repos/" + Repo + "/releases/latest", "application/vnd.github+json"))
        using (StreamReader s = new StreamReader(p.GetResponseStream(), Encoding.UTF8)) json = s.ReadToEnd();
        Dictionary<string, object> o = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = 5000000 }.DeserializeObject(json);
        Match m = Regex.Match(Convert.ToString(o["tag_name"]), @"^v?(\d+\.\d+\.\d+)$");
        if (!m.Success) return null;
        Release rel = new Release { Version = new Version(m.Groups[1].Value), Page = Convert.ToString(o["html_url"]) };
        if (rel.Version <= Current) return null;
        foreach (Dictionary<string, object> a in ((object[])o["assets"]).OfType<Dictionary<string, object>>())
        {
            if (Convert.ToString(a["name"]) != Asset) continue;
            rel.Url = Convert.ToString(a["browser_download_url"]);
            rel.Size = Convert.ToInt64(a["size"]);
            Match d = Regex.Match(a.ContainsKey("digest") ? Convert.ToString(a["digest"]) : "", "^sha256:([0-9a-f]{64})$", RegexOptions.IgnoreCase);
            rel.Sha256 = d.Success ? d.Groups[1].Value.ToLowerInvariant() : "";
        }
        return rel.Url == null ? null : rel;
    }

    // Descarga, comprueba y sustituye este exe. Si algo falla, queda el que había.
    public static void Install(Release rel, Action<int> progress)
    {
        if (rel.Sha256 == "") throw new UserException(L.T("La actualización no trae su huella de comprobación; no se instala."));
        if (rel.Size < 100000 || rel.Size > 200L * 1024 * 1024) throw new UserException(L.T("El tamaño de la actualización no es normal; no se instala."));
        string self = Package.Self, neu = self + ".nuevo", old = self + ".viejo";
        try
        {
            using (SHA256 sha = SHA256.Create())
            using (HttpWebResponse p = Open(rel.Url, "application/octet-stream"))
            using (Stream s = p.GetResponseStream())
            using (FileStream f = File.Create(neu))
            {
                byte[] buf = new byte[81920];
                long done = 0;
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    done += n;
                    if (done > rel.Size) break;
                    f.Write(buf, 0, n);
                    sha.TransformBlock(buf, 0, n, null, 0);
                    progress((int)(done * 100 / rel.Size));
                }
                sha.TransformFinalBlock(buf, 0, 0);
                if (done != rel.Size || string.Concat(sha.Hash.Select(b => b.ToString("x2"))) != rel.Sha256)
                    throw new UserException(L.T("La actualización llegó incompleta o alterada; no se instala. Vuelve a intentarlo."));
            }
            FileVersionInfo v = FileVersionInfo.GetVersionInfo(neu);
            if (new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart) != rel.Version) throw new UserException(L.T("El archivo publicado no corresponde a la versión ") + rel.Version + L.T("; no se instala."));

            Package.KeepProfile(neu); // si este exe trae un perfil, el nuevo también
            if (File.Exists(old)) File.Delete(old);
            File.Move(self, old); // Windows deja renombrar un exe en uso
            try { File.Move(neu, self); }
            catch { File.Move(old, self); throw; }
        }
        catch (UnauthorizedAccessException) { throw new UserException(L.T("No se puede escribir en la carpeta del launcher. Muévelo a otra (por ejemplo Documentos) o descarga la versión nueva a mano.")); }
        catch (WebException ex) { throw new UserException(L.T("No se pudo descargar la actualización: ") + ex.Message); }
        finally { try { if (File.Exists(neu)) File.Delete(neu); } catch { } }
    }

    public static void Restart(string[] args)
    {
        string a = string.Join(" ", args.Where(x => x != "/updated").Select(x => "\"" + x.TrimEnd('\\') + "\"").ToArray());
        Process.Start(new ProcessStartInfo(Package.Self, (a + " /updated").Trim()) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Package.Self) });
    }

    // al arrancar: borra lo que dejó la actualización anterior
    public static void CleanUp()
    {
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            for (int i = 0; i < 20; i++)
            {
                try
                {
                    foreach (string f in new[] { Package.Self + ".viejo", Package.Self + ".nuevo" }) if (File.Exists(f)) File.Delete(f);
                    return;
                }
                catch { System.Threading.Thread.Sleep(1000); }
            }
        });
    }
}
