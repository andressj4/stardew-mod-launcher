// Acciones sobre partidas y sobre los mods de un perfil (menús de clic derecho).
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;

partial class Profile
{
    // carpeta del mod en este perfil (activo o no), o null
    public string ModDir(string folder)
    {
        string d = IsOn(folder) ? On(folder) : Off(folder);
        return Directory.Exists(Fs.Long(d)) ? d : null;
    }

    // archivos config.json del mod en este perfil
    public List<string> Configs(string folder)
    {
        string d = ModDir(folder);
        return d == null ? new List<string>() : Directory.GetFiles(Fs.Long(d), "config.json", SearchOption.AllDirectories).Select(Fs.Short).ToList();
    }

    // vuelve a la configuración que trae el mod; si no trae, se borra y el mod la crea al jugar
    public void ResetConfig(string folder)
    {
        string d = ModDir(folder), src = Path.Combine(lib.ModsDir, folder);
        foreach (string f in Configs(folder))
        {
            string orig = src + f.Substring(d.Length);
            if (File.Exists(Fs.Long(orig))) File.Copy(Fs.Long(orig), Fs.Long(f), true); else File.Delete(Fs.Long(f));
        }
    }
}

partial class Library
{
    void NotPlaying()
    {
        if (Game != null && IsRunning(Game)) throw new UserException(L.T("Stardew Valley está abierto. Ciérralo y vuelve a intentarlo."));
    }

    static string Aside(string who) { return Path.Combine(SavesRoot, "_eliminados", Fs.SafeName(who) + " " + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")); }

    // copia a otra carpeta de partidas; nunca reemplaza una existente
    public void CopySave(SaveInfo s, string savesDir)
    {
        string dst = Path.Combine(savesDir, Path.GetFileName(s.Dir));
        if (Directory.Exists(dst)) throw new UserException(L.T("Allí ya hay una partida \"") + s.Name + "\".");
        Directory.CreateDirectory(savesDir);
        try { Fs.CopyTree(s.Dir, dst, false); }
        catch { try { Fs.Delete(dst); } catch { } throw; }
    }

    public void MoveSave(SaveInfo s, string savesDir)
    {
        NotPlaying();
        string dst = Path.Combine(savesDir, Path.GetFileName(s.Dir));
        if (Directory.Exists(dst)) throw new UserException(L.T("Allí ya hay una partida \"") + s.Name + "\".");
        Fs.Move(s.Dir, dst);
    }

    // Borra la partida definitivamente (las copias de seguridad no se tocan).
    public void DeleteSave(Profile p, SaveInfo s)
    {
        NotPlaying();
        string dir = Path.GetFullPath(s.Dir);
        if (!Path.GetDirectoryName(dir).Equals(Path.GetFullPath(p.SavesDir), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(dir);
        Fs.Delete(dir);
    }

    public void ExportSave(SaveInfo s, string zip)
    {
        string tmp = zip + ".tmp";
        try
        {
            if (File.Exists(tmp)) File.Delete(tmp);
            ZipFile.CreateFromDirectory(s.Dir, tmp, CompressionLevel.Optimal, true);
            if (File.Exists(zip)) File.Delete(zip);
            File.Move(tmp, zip);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    // Trae las partidas que haya en un zip. Devuelve sus nombres.
    public List<string> ImportSaveZip(Profile p, string zip)
    {
        string tmp = Path.Combine(Root, "_partidas");
        try
        {
            Fs.Delete(tmp);
            using (FileStream f = File.OpenRead(zip)) Fs.Unzip(f, tmp, delegate { });
            // una partida es una carpeta con un archivo de su mismo nombre
            List<SaveInfo> found = Directory.GetDirectories(tmp, "*", SearchOption.AllDirectories).Where(d => File.Exists(Path.Combine(d, Path.GetFileName(d))))
                .Select(d => new SaveInfo { Dir = d, Name = Regex.Replace(Path.GetFileName(d), @"_\d+$", "") }).ToList();
            if (found.Count == 0) throw new UserException(L.T("El zip no contiene ninguna partida."));
            foreach (SaveInfo s in found)
                if (Directory.Exists(Path.Combine(p.SavesDir, Path.GetFileName(s.Dir)))) throw new UserException(L.T("Allí ya hay una partida \"") + s.Name + "\".");
            foreach (SaveInfo s in found) CopySave(s, p.SavesDir);
            return found.Select(s => s.Name).ToList();
        }
        catch (InvalidDataException) { throw new UserException(L.T("El zip está dañado o no es un zip.")); }
        finally { try { Fs.Delete(tmp); } catch { } }
    }

    // copias de seguridad (más nuevas primero) que contienen esa partida
    public List<string> BackupsOf(Profile p, SaveInfo s)
    {
        if (!Directory.Exists(p.BackupsDir)) return new List<string>();
        string n = Path.GetFileName(s.Dir);
        return Directory.GetFiles(p.BackupsDir, "*.zip").OrderByDescending(f => f, StringComparer.Ordinal).Where(f =>
        {
            try { using (ZipArchive z = ZipFile.OpenRead(f)) return z.Entries.Any(e => e.FullName.Replace('\\', '/') == n + "/" + n); }
            catch { return false; }
        }).ToList();
    }

    // Restaura esa partida desde la copia; la actual se aparta en "Perfiles\_eliminados".
    public void RestoreSave(Profile p, SaveInfo s, string zip)
    {
        NotPlaying();
        string n = Path.GetFileName(s.Dir), tmp = Path.Combine(p.DataDir, "_restaurar");
        try
        {
            Fs.Delete(tmp);
            Directory.CreateDirectory(Path.Combine(tmp, n));
            using (ZipArchive z = ZipFile.OpenRead(zip))
                foreach (ZipArchiveEntry e in z.Entries)
                {
                    string[] q = e.FullName.Replace('\\', '/').Split('/');
                    // solo los archivos de esa partida (no tienen subcarpetas)
                    if (q.Length != 2 || q[0] != n || q[1] == "" || q[1] == ".." || q[1].IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                    e.ExtractToFile(Path.Combine(tmp, n, q[1]));
                }
            if (!File.Exists(Path.Combine(tmp, n, n))) throw new UserException(L.T("La copia de seguridad está incompleta; no se cambió nada."));
            string aside = Directory.Exists(s.Dir) ? Path.Combine(Aside(p.Name), n) : null;
            if (aside != null) Fs.Move(s.Dir, aside);
            try { Fs.Move(Path.Combine(tmp, n), s.Dir); }
            catch { if (aside != null) Fs.Move(aside, s.Dir); throw; }
        }
        catch (InvalidDataException) { throw new UserException(L.T("La copia de seguridad está incompleta; no se cambió nada.")); }
        finally { try { Fs.Delete(tmp); } catch { } }
    }
}
