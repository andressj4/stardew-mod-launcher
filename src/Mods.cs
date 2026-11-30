// Mods de cada perfil: cada uno tiene los suyos en su carpeta; nada se comparte entre perfiles salvo el espacio en disco.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

partial class Profile
{
    List<ModEntry> mods;

    // mods instalados en este perfil, activos o no
    public List<ModEntry> Mods
    {
        get
        {
            if (mods != null) return mods;
            List<ModEntry> l = new List<ModEntry>();
            if (Directory.Exists(ModsDir))
                foreach (string d in Directory.GetDirectories(Fs.Long(ModsDir)))
                {
                    string n = Path.GetFileName(d);
                    if (n == Library.BridgeFolder || n == "." + Library.BridgeFolder) continue;
                    if (n.StartsWith(".") && IsOn(n.TrimStart('.'))) continue; // resto de una versión anterior: manda el activo
                    ModEntry m = ModEntry.Read(d);
                    if (m != null && !m.Parts.Any(x => x.Id == Library.BridgeId)) l.Add(m);
                }
            return mods = l.OrderBy(m => m.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    public List<ModEntry> Active { get { return Mods.Where(m => IsOn(m.Folder)).ToList(); } }

    public void Rescan() { mods = null; }

    public static bool Same(ModEntry a, ModEntry b) { return a.Parts.Any(x => Has(b, x)); }
    static bool Has(ModEntry e, Manifest x) { return e.Parts.Any(y => y.Id.Equals(x.Id, StringComparison.OrdinalIgnoreCase)); }

    // Instala en este perfil los mods que haya bajo dir y los activa. Si ya estaban, conserva su configuración.
    public List<string> Install(string dir, Action<string> log)
    {
        List<string> tops = new List<string>(), added = new List<string>();
        Tops(dir, tops);
        if (tops.Count == 0) throw new UserException(L.T("No se encontró ningún mod (falta manifest.json)."));
        string mix = Path.Combine(Dir, "_mezcla");
        try
        {
            foreach (string top in tops)
            {
                ModEntry m = ModEntry.Read(top);
                if (m == null || m.Parts.Any(x => x.Id == Library.BridgeId)) continue;
                Rescan();
                // si el mismo mod ya está con otro nombre de carpeta, se conserva ese nombre
                ModEntry same = Mods.FirstOrDefault(x => Same(x, m));
                string folder = same != null ? same.Folder : Fs.SafeName(m.Folder), name = folder;
                for (int i = 2; same == null && Has(folder); i++) folder = name + " " + i; // otro mod con el mismo nombre de carpeta
                string source = Fs.Short(top);
                if (same != null && same.Parts.Any(x => !Has(m, x)))
                {
                    // el archivo trae solo parte de un mod compuesto (p. ej. un arreglo): se reemplaza esa parte y se conserva el resto
                    Fs.Delete(mix);
                    Fs.CopyTree(ModDir(folder), mix, false);
                    string baseDir = Fs.Long(ModDir(folder));
                    foreach (Manifest x in m.Parts)
                    {
                        Manifest cur = same.Parts.FirstOrDefault(y => y.Id.Equals(x.Id, StringComparison.OrdinalIgnoreCase));
                        string into = cur != null ? mix + cur.Dir.Substring(baseDir.Length) : Path.Combine(mix, Path.GetFileName(x.Dir));
                        Fs.Delete(into);
                        Fs.CopyTree(x.Dir, into, false);
                    }
                    source = mix;
                }
                // otras carpetas cuyo contenido ya viene en este mod: SMAPI no carga duplicados
                List<ModEntry> dups = Mods.Where(e => e != same && e.Parts.All(x => Has(m, x))).ToList();
                Replace(folder, source);
                Set(folder, true);
                foreach (ModEntry e in dups) Remove(e.Folder);
                Dedupe(folder);
                added.Add(folder);
                log("  + " + m.Title + " " + m.Version);
            }
        }
        finally { try { Fs.Delete(mix); } catch { } Rescan(); }
        return added;
    }

    // Decide qué carpeta es "un mod": la del manifest, o la que agrupa varias partes de un mismo mod (p. ej. [CP] + código).
    static void Tops(string dir, List<string> tops)
    {
        foreach (string sub in Directory.GetDirectories(Fs.Long(dir)))
        {
            if (Path.GetFileName(sub).StartsWith(".") || Path.GetFileName(sub) == "__MACOSX") continue;
            List<string> found = new List<string>();
            ModEntry.Find(sub, found);
            if (found.Count == 0) continue;
            // carpeta contenedora que solo envuelve (p. ej. "Mods"): bajar un nivel
            if (!File.Exists(Path.Combine(sub, "manifest.json")) && Path.GetFileName(sub).Equals("Mods", StringComparison.OrdinalIgnoreCase)) Tops(sub, tops);
            else tops.Add(sub);
        }
    }

    // Copia un mod de otro perfil. Con config, también su configuración (reemplaza la que hubiera aquí).
    public void CopyFrom(Profile from, ModEntry m, bool config)
    {
        string src = from.ModDir(m.Folder), tmp = Path.Combine(Dir, "_copia");
        if (src == null) throw new UserException(L.T("Ese mod ya no está en el perfil."));
        try
        {
            Fs.Delete(tmp);
            string t = Path.Combine(tmp, m.Folder);
            Fs.CopyTree(src, t, true);
            foreach (string f in Directory.GetFiles(Fs.Long(t), "*", SearchOption.AllDirectories))
                if (Library.IsSaveData(f) || (!config && Path.GetFileName(f).Equals("config.json", StringComparison.OrdinalIgnoreCase))) File.Delete(f);
            if (config)
                // la configuración de destino se sustituye por la de origen
                foreach (ModEntry old in Mods.Where(x => Same(x, m)).ToList())
                    foreach (string c in Configs(old.Folder)) File.Delete(Fs.Long(c));
            Install(tmp, delegate { });
        }
        finally { try { Fs.Delete(tmp); } catch { } }
    }

    // Si otro perfil tiene los mismos archivos, se enlazan para no ocupar el doble. Los perfiles siguen siendo independientes:
    // al actualizar o quitar un mod nunca se escribe sobre un archivo enlazado.
    void Dedupe(string folder)
    {
        string mine = ModDir(folder);
        if (mine == null) return;
        mine = Fs.Long(mine);
        foreach (Profile o in lib.Profiles.Where(x => x.Id != Id))
        {
            string other = o.ModDir(folder);
            if (other == null) continue;
            other = Fs.Long(other);
            foreach (string f in Directory.GetFiles(mine, "*", SearchOption.AllDirectories))
                try { Fs.LinkIfSame(other + f.Substring(mine.Length), f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return;
        }
    }
}

// De dónde sale un mod que le falta a un perfil: él mismo (desactivado) u otro perfil.
class ModSource { public ModEntry Mod; public Profile From; }

partial class Library
{
    public IEnumerable<ModEntry> AllMods { get { return Profiles.SelectMany(p => p.Mods); } }

    // perfiles que tienen ese mod (por identificador, aunque la carpeta se llame distinto)
    public List<Profile> ProfilesWith(ModEntry m) { return Profiles.Where(p => p.Mods.Any(x => Profile.Same(x, m))).ToList(); }

    // Borra los mods, con su configuración, de todos los perfiles.
    public void RemoveEverywhere(List<ModEntry> list)
    {
        NotPlaying();
        foreach (Profile p in Profiles)
            foreach (ModEntry x in p.Mods.Where(x => list.Any(m => Profile.Same(x, m))).ToList()) p.Remove(x.Folder);
    }

    // Instala un archivo o carpeta en el perfil. Devuelve las carpetas añadidas.
    public List<string> Add(Profile p, string path, Action<string> log)
    {
        string tmp = Path.Combine(Root, "_tmp");
        Fs.Delete(tmp);
        Directory.CreateDirectory(tmp);
        try
        {
            if (Directory.Exists(path))
            {
                if (Path.GetFullPath(path).StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase)) throw new UserException(L.T("Esa carpeta ya pertenece al launcher."));
                // una carpeta Mods completa, o la carpeta de un mod
                if (Path.GetFileName(path).Equals("Mods", StringComparison.OrdinalIgnoreCase)) Fs.CopyTree(path, tmp, false);
                else Fs.CopyTree(path, Path.Combine(tmp, Path.GetFileName(path)), false);
            }
            else
            {
                if (!Archive.Is(path)) throw new UserException(L.T("Solo se admiten carpetas o archivos .zip, .7z y .rar."));
                Archive.Extract(path, tmp);
            }
            return p.Install(tmp, log);
        }
        catch (InvalidDataException) { throw new UserException(L.T("El zip está dañado o no es un zip.")); }
        finally { try { Fs.Delete(tmp); } catch { } }
    }

    // Dependencias obligatorias que le faltan al perfil: id -> de dónde puede salir (o null).
    public Dictionary<string, ModSource> Missing(Profile p)
    {
        List<ModEntry> on = p.Active;
        HashSet<string> have = new HashSet<string>(on.SelectMany(m => m.Parts).Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
        Dictionary<string, ModSource> miss = new Dictionary<string, ModSource>(StringComparer.OrdinalIgnoreCase);
        Queue<ModEntry> todo = new Queue<ModEntry>(on);
        while (todo.Count > 0)
            foreach (string id in todo.Dequeue().Parts.SelectMany(x => x.Requires))
            {
                if (have.Contains(id) || miss.ContainsKey(id)) continue;
                Func<ModEntry, bool> gives = m => m.Parts.Any(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                ModEntry own = p.Mods.FirstOrDefault(gives);
                ModSource src = own != null ? new ModSource { Mod = own, From = p }
                    : Profiles.Where(o => o.Id != p.Id).SelectMany(o => o.Mods.Where(gives).Select(m => new ModSource { Mod = m, From = o }))
                        .OrderByDescending(s => s.Mod.Version, Comparer<string>.Create(ModEntry.CompareVersions)).FirstOrDefault();
                miss[id] = src;
                if (src != null) todo.Enqueue(src.Mod); // sus propias dependencias también cuentan
            }
        return miss;
    }

    // activa en el perfil un mod suyo, o lo copia de otro (sin la configuración de aquel)
    public void Bring(Profile p, ModSource s)
    {
        if (s.From.Id == p.Id) p.Set(s.Mod.Folder, true); else p.CopyFrom(s.From, s.Mod, false);
    }

    // Versiones anteriores tenían una biblioteca común. Los mods que ya usa algún perfil se quedan en él;
    // los que no usaba ninguno van, desactivados, a un perfil nuevo para no perderlos.
    void MigrateLibrary()
    {
        string old = Path.Combine(Root, "biblioteca");
        if (!Directory.Exists(old)) return;
        List<string> orphans = Directory.GetDirectories(Fs.Long(old)).Where(d => !Path.GetFileName(d).StartsWith(".") && ModEntry.Read(d) != null
            && !Profiles.Any(p => p.Has(Path.GetFileName(d)))).ToList();
        if (orphans.Count > 0)
        {
            string name = L.T("Mods sin usar"), n = name;
            for (int i = 2; Profiles.Any(p => p.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)); i++) n = name + " " + i;
            Profile p2 = Create(n);
            foreach (string d in orphans) Fs.Move(Fs.Short(d), Path.Combine(p2.ModsDir, "." + Path.GetFileName(d)));
            p2.Rescan();
        }
        Fs.Delete(old);
    }
}
