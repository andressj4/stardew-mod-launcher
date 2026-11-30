// Carpeta donde viven los perfiles con sus mods: por defecto junto al exe; se puede mover a otro sitio.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

partial class Library
{
    // lo que se traslada; launcher.txt se queda siempre junto al exe
    static readonly string[] StoreItems = { "perfiles", "paginas.txt", "nexus.txt" };

    public bool CustomStore { get { return !Same(Root, Base); } }

    static string Full(string p)
    {
        p = Path.GetFullPath(p).TrimEnd('\\');
        return p.EndsWith(":") ? p + "\\" : p;
    }

    static bool Same(string a, string b) { return Full(a).Equals(Full(b), StringComparison.OrdinalIgnoreCase); }

    static bool Inside(string child, string parent)
    {
        return (Full(child).TrimEnd('\\') + "\\").StartsWith(Full(parent).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    static bool Filled(string dir) { return Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any(); }

    // ¿hay ahí mods o perfiles? (las carpetas vacías no cuentan)
    public static bool HasStore(string dir) { return Filled(Path.Combine(dir, "perfiles")) || Filled(Path.Combine(dir, "biblioteca")); }

    // Carpeta final a partir de la elegida: ella misma si está vacía o ya es del launcher; si no, una subcarpeta.
    public string StoreTarget(string chosen)
    {
        chosen = Full(chosen);
        if (Same(chosen, Base) || Same(chosen, Path.GetDirectoryName(Base))) return Base;
        if (!Directory.Exists(chosen) || HasStore(chosen) || !Directory.EnumerateFileSystemEntries(chosen).Any()) return chosen;
        return Path.Combine(chosen, "Launcher mods");
    }

    // Comprueba que se pueda usar; lanza con el motivo si no.
    public void CheckStore(string target)
    {
        if (Same(target, Root)) throw new UserException(L.T("Ya se usa esa carpeta."));
        if (Inside(target, Root) && !Same(target, Base) || Inside(Root, target) && !Same(Root, target) && !Same(target, Base))
            throw new UserException(L.T("Elige una carpeta que no esté dentro de la actual ni la contenga."));
        if (Game != null && Inside(target, Path.Combine(Game, "Mods"))) throw new UserException(L.T("No puede ser la carpeta Mods del juego."));
        if (Game != null && IsRunning(Game)) throw new UserException(L.T("Stardew Valley está abierto. Ciérralo y vuelve a intentarlo."));
        try
        {
            Directory.CreateDirectory(target);
            string t = Path.Combine(target, "_prueba_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(t);
            Directory.Delete(t);
        }
        catch (Exception ex)
        {
            if (ex is UnauthorizedAccessException || ex is IOException) throw new UserException(L.T("No se puede escribir en esta carpeta:\n") + target);
            throw;
        }
    }

    // Usa los datos que ya hay en otra carpeta, sin mover los actuales.
    public void UseStore(string target)
    {
        CheckStore(target);
        Activate(null);
        SetStore(target);
    }

    void SetStore(string target)
    {
        Setting("carpeta", Same(target, Base) ? "" : target);
        Root = target;
        pages = null;
        Load();
    }

    // Traslada los perfiles. Hasta que todo está copiado no se toca lo actual.
    public void MoveStore(string target, Action<int> progress)
    {
        CheckStore(target);
        if (HasStore(target)) throw new UserException(L.T("Esa carpeta ya tiene datos del launcher."));
        // restos sin mods ni perfiles
        foreach (string i in StoreItems) Fs.Delete(Path.Combine(target, i));
        Activate(null); // los mods en uso vuelven a su perfil
        string from = Root;
        List<string> items = StoreItems.Where(i => Directory.Exists(Path.Combine(from, i)) || File.Exists(Path.Combine(from, i))).ToList();
        bool sameDisk = Path.GetPathRoot(Full(from)).Equals(Path.GetPathRoot(Full(target)), StringComparison.OrdinalIgnoreCase);
        List<string> done = new List<string>();
        try
        {
            if (sameDisk)
                foreach (string i in items) { Fs.Move(Path.Combine(from, i), Path.Combine(target, i)); done.Add(i); }
            else
            {
                CheckSpace(from, target);
                done.AddRange(items);
                CopyStore(from, target, items, progress);
            }
            SetStore(target);
        }
        catch
        {
            // deshacer: devolver lo movido, o borrar la copia a medias
            foreach (string i in done)
                try
                {
                    if (sameDisk) Fs.Move(Path.Combine(target, i), Path.Combine(from, i));
                    else Fs.Delete(Path.Combine(target, i));
                }
                catch { }
            if (!Same(Root, from)) { Setting("carpeta", Same(from, Base) ? "" : from); Root = from; pages = null; }
            throw;
        }
        if (!sameDisk) foreach (string i in items) try { Fs.Delete(Path.Combine(from, i)); } catch { }
        foreach (string i in new[] { "descargas", "activo" }) try { Fs.Delete(Path.Combine(from, i)); } catch { }
        try { if (!Same(from, Base) && !Directory.EnumerateFileSystemEntries(from).Any()) Directory.Delete(from); } catch { }
    }

    // Archivos iguales en varios perfiles (enlazados): clave para volver a enlazarlos en otro disco.
    static string TwinKey(string profilesDir, string file)
    {
        string[] p = file.Substring(profilesDir.Length + 1).Split(new[] { '\\' }, 4); // id \ Mods \ carpeta \ resto
        if (p.Length < 4 || p[1] != "Mods") return null;
        FileInfo a = new FileInfo(file);
        return (p[2].TrimStart('.') + "\\" + p[3]).ToLowerInvariant() + "|" + a.Length + "|" + a.LastWriteTimeUtc.Ticks;
    }

    void CheckSpace(string from, string target)
    {
        long need = 50L * 1024 * 1024;
        string prof = Fs.Long(Path.Combine(from, "perfiles"));
        HashSet<string> seen = new HashSet<string>();
        if (Directory.Exists(prof))
            foreach (string f in Directory.EnumerateFiles(prof, "*", SearchOption.AllDirectories))
            {
                string k = TwinKey(prof, f);
                if (k == null || seen.Add(k)) need += new FileInfo(f).Length;
            }
        string root = Path.GetPathRoot(Full(target));
        if (root.StartsWith(@"\\")) return; // red: no se puede consultar
        DriveInfo d = new DriveInfo(root);
        if (d.AvailableFreeSpace < need) throw new UserException(L.T("No hay espacio suficiente en el disco ") + d.Name + " (" + (need >> 20) + " MB).");
    }

    static void CopyStore(string from, string target, List<string> items, Action<int> progress)
    {
        string prof = Fs.Long(Path.Combine(from, "perfiles"));
        List<KeyValuePair<string, string>> files = new List<KeyValuePair<string, string>>();
        foreach (string i in items)
        {
            string a = Fs.Long(Path.Combine(from, i)), b = Fs.Long(Path.Combine(target, i));
            if (File.Exists(a)) { files.Add(new KeyValuePair<string, string>(a, b)); continue; }
            Directory.CreateDirectory(b);
            foreach (string d in Directory.GetDirectories(a, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(b + d.Substring(a.Length));
            files.AddRange(Directory.GetFiles(a, "*", SearchOption.AllDirectories).Select(f => new KeyValuePair<string, string>(f, b + f.Substring(a.Length))));
        }
        Dictionary<string, string> first = new Dictionary<string, string>();
        for (int n = 0; n < files.Count; n++)
        {
            string a = files[n].Key, b = files[n].Value, twin = null;
            File.Copy(a, b, true);
            if (new FileInfo(a).Length != new FileInfo(b).Length) throw new UserException(L.T("La copia quedó incompleta; no se cambió nada."));
            string key = a.StartsWith(prof + "\\", StringComparison.OrdinalIgnoreCase) ? TwinKey(prof, a) : null;
            if (key != null && first.TryGetValue(key, out twin)) Fs.LinkIfSame(twin, b);
            else if (key != null) first[key] = b;
            if (n % 100 == 0) progress(n * 100 / files.Count);
        }
    }
}
