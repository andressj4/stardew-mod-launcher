// Perfiles compartibles: zip con perfil.txt + mods\.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;

class PackageInfo { public string Name, Id; public int Mods; }

static class Package
{
    public static string Self { get { return Assembly.GetExecutingAssembly().Location; } }

    static PackageInfo Read(Stream zip)
    {
        try
        {
            using (ZipArchive z = new ZipArchive(zip, ZipArchiveMode.Read))
            {
                ZipArchiveEntry e = z.GetEntry("perfil.txt");
                if (e == null) return null;
                Dictionary<string, string> d = new Dictionary<string, string>();
                using (StreamReader r = new StreamReader(e.Open(), Encoding.UTF8)) d = Fs.ParseInfo(r.ReadToEnd().Split('\n'));
                if (Fs.Get(d, "nombre") == "" || Fs.Get(d, "paquete") == "") return null;
                int mods = z.Entries.Select(x => x.FullName.Split('/')).Where(p => p.Length > 2 && p[0] == "mods").Select(p => p[1]).Distinct().Count();
                return new PackageInfo { Name = Fs.Get(d, "nombre"), Id = Fs.Get(d, "paquete"), Mods = mods };
            }
        }
        catch (InvalidDataException) { return null; }
    }

    // datos del perfil exportado, o null si no lo es
    public static PackageInfo ReadFile(string file)
    {
        if (!file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return null;
        using (FileStream f = File.OpenRead(file)) return Read(f);
    }
}

partial class Library
{
    // zip del perfil: exactamente sus mods activos, con su configuración y sin datos de partidas
    public void Export(Profile p, string zipFile)
    {
        List<ModEntry> on = p.Active;
        if (on.Count == 0) throw new UserException(L.T("Este perfil no tiene mods activos."));
        if (string.IsNullOrEmpty(p.PackageId)) { p.PackageId = Guid.NewGuid().ToString("N"); p.SaveInfoFile(); }
        string tmp = zipFile + ".tmp";
        try
        {
            if (File.Exists(tmp)) File.Delete(tmp);
            using (ZipArchive zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                using (StreamWriter w = new StreamWriter(zip.CreateEntry("perfil.txt").Open(), new UTF8Encoding(false)))
                    w.Write("nombre=" + p.Name + "\npaquete=" + p.PackageId + "\n");
                foreach (ModEntry m in on)
                {
                    string dir = Fs.Long(Path.Combine(p.ModsDir, m.Folder));
                    foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                        if (!IsSaveData(f)) zip.CreateEntryFromFile(f, "mods/" + m.Folder + f.Substring(dir.Length).Replace('\\', '/'));
                }
            }
            if (File.Exists(zipFile)) File.Delete(zipFile);
            File.Move(tmp, zipFile);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    // Crea el perfil del paquete, o actualiza el que vino de una versión anterior del mismo paquete.
    // En el perfil queda exactamente la versión de cada mod que trae el paquete; las partidas no se tocan.
    public Profile ImportProfile(Stream zip, Action<int> progress, Action<string> log)
    {
        string tmp = Path.Combine(Root, "_importar");
        Profile created = null;
        try
        {
            Fs.Delete(tmp);
            Fs.Unzip(zip, tmp, p => progress(p * 70 / 100));
            Dictionary<string, string> d = Fs.ReadInfo(Path.Combine(tmp, "perfil.txt"));
            string name = Fs.Get(d, "nombre"), id = Fs.Get(d, "paquete"), src = Path.Combine(tmp, "mods");
            if (name == "" || id == "" || !Directory.Exists(src)) throw new UserException(L.T("El archivo no contiene un perfil válido."));

            Profile prof = Profiles.FirstOrDefault(p => SameId(p.PackageId, id));
            if (prof == null)
            {
                string n = name;
                for (int i = 2; Profiles.Any(p => p.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)); i++) n = name + " " + i;
                prof = created = Create(n);
                prof.PackageId = id;
                prof.SaveInfoFile();
            }
            // exactamente los mods del paquete; los demás del perfil se desactivan
            List<string> wanted = prof.Install(src, log);
            foreach (ModEntry m in prof.Mods.ToList()) if (!wanted.Contains(m.Folder, StringComparer.OrdinalIgnoreCase)) prof.Set(m.Folder, false);
            ForgetList(prof); // si venía de un código, ahora manda el zip
            progress(100);
            return prof;
        }
        catch (InvalidDataException) { throw new UserException(L.T("El perfil está dañado; vuelve a descargarlo.")); }
        catch { if (created != null) { try { Delete(created); } catch { } } throw; }
        finally { try { Fs.Delete(tmp); } catch { } }
    }

    // Trae los mods de la carpeta Mods del juego (se copian) y crea un perfil con ellos.
    public Profile ImportGameMods(string name, Action<string> log)
    {
        string n = name;
        for (int i = 2; Profiles.Any(p => p.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)); i++) n = name + " " + i;
        Profile prof = Create(n);
        try { Add(prof, Path.Combine(Game, "Mods"), log); }
        catch { try { Delete(prof); } catch { } throw; }
        return prof;
    }

    public int GameModCount()
    {
        string d = Game == null ? null : Path.Combine(Game, "Mods");
        if (d == null || !Directory.Exists(d)) return 0;
        List<string> found = new List<string>();
        try { foreach (string s in Directory.GetDirectories(Fs.Long(d))) if (!Path.GetFileName(s).StartsWith(".")) ModEntry.Find(s, found); } catch { return 0; }
        return found.Select(f => Manifest.Read(Path.Combine(f, "manifest.json"))).Count(m => m != null && !m.Id.StartsWith("SMAPI.", StringComparison.OrdinalIgnoreCase));
    }
}
