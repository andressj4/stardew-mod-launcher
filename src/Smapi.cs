// SMAPI incrustado en el launcher: estado e instalación en la carpeta del juego.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

static class Res
{
    public static Stream Open(string n) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(n); }

    public static void Save(string n, string file)
    {
        using (Stream s = Open(n))
        using (FileStream f = File.Create(file)) s.CopyTo(f);
    }

    // datos que deja build.ps1: SMAPI=versión incluida, GAME=versión mínima del juego, REPO=dueño/repositorio de GitHub
    public static Version Info(string key) { return new Version(Text(key)); }

    public static string Text(string key)
    {
        using (StreamReader r = new StreamReader(Open("info.txt"), Encoding.UTF8))
            foreach (string l in r.ReadToEnd().Split('\n'))
                if (l.StartsWith(key + "=")) return l.Substring(key.Length + 1).Trim();
        return "";
    }
}

class Smapi
{
    readonly string game;
    readonly Stack<Action> undo = new Stack<Action>();

    public Smapi(string game) { this.game = game; }

    public static Version Bundled { get { return Res.Info("SMAPI"); } }

    public static Version FileVer(string file)
    {
        if (!File.Exists(file)) return null;
        FileVersionInfo v = FileVersionInfo.GetVersionInfo(file);
        return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart);
    }

    // versión instalada y completa, o null
    public static Version Installed(string game)
    {
        if (game == null || !File.Exists(Path.Combine(game, "StardewModdingAPI.exe")) || !File.Exists(Path.Combine(game, "smapi-internal", "0Harmony.dll"))) return null;
        return FileVer(Path.Combine(game, "StardewModdingAPI.dll"));
    }

    public static bool CanWrite(string dir)
    {
        try
        {
            string t = Path.Combine(dir, "_prueba_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(t);
            Directory.Delete(t);
            return true;
        }
        catch (UnauthorizedAccessException) { return false; }
    }

    // Instala, pidiendo permisos de administrador solo si la carpeta del juego lo exige.
    public void InstallElevating()
    {
        if (CanWrite(game)) { Install(); return; }
        Process p;
        try
        {
            p = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "/cmd:smapi \"/dir:" + game + "\"") { Verb = "runas", UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception) { throw new UserException(L.T("Hace falta permiso de administrador para instalar SMAPI en la carpeta del juego.")); }
        using (p)
        {
            p.WaitForExit();
            if (p.ExitCode != 0 || Installed(game) == null) throw new UserException(L.T("No se pudo instalar SMAPI."));
        }
    }

    public void Install()
    {
        if (!SteamLocator.IsGameDir(game)) throw new UserException(L.T("Esa carpeta no es la de Stardew Valley:\n") + game);
        if (Library.IsRunning(game)) throw new UserException(L.T("Stardew Valley está abierto. Ciérralo y vuelve a intentarlo."));
        Version gv = FileVer(Path.Combine(game, "Stardew Valley.dll")), need = Res.Info("GAME"), cur = Installed(game);
        if (gv < need) throw new UserException(L.T("Tu Stardew Valley es ") + gv + L.T(" y SMAPI ") + Bundled + L.T(" necesita ") + need + L.T(" o superior.\nActualízalo en Steam (o quita la beta/versión antigua)."));
        if (cur != null && cur > Bundled) throw new UserException(L.T("Ya tienes SMAPI ") + cur + L.T(", más nuevo que el incluido (") + Bundled + ").");

        string tmp = Path.Combine(game, "_smapi_tmp"), oldDir = Path.Combine(tmp, "_anterior"), inner = Path.Combine(game, "smapi-internal");
        try
        {
            Fs.Delete(tmp);
            Directory.CreateDirectory(tmp);
            using (Stream s = Res.Open("smapi.zip")) Fs.Unzip(s, tmp, delegate { });
            string user = Path.Combine(inner, "config.user.json");
            if (File.Exists(user)) File.Copy(user, Path.Combine(tmp, "smapi-internal", "config.user.json"), true);
            // igual que el instalador oficial: SMAPI usa una copia del deps.json del propio juego
            File.Copy(Path.Combine(game, "Stardew Valley.deps.json"), Path.Combine(tmp, "StardewModdingAPI.deps.json"), true);
            Swap(Path.Combine(tmp, "smapi-internal"), inner, oldDir);
            foreach (string f in Directory.GetFiles(tmp)) Swap(f, Path.Combine(game, Path.GetFileName(f)), oldDir);
        }
        catch
        {
            while (undo.Count > 0) try { undo.Pop()(); } catch { }
            throw;
        }
        finally { try { Fs.Delete(tmp); } catch { } }
    }

    void Swap(string src, string dst, string oldDir)
    {
        string old = Path.Combine(oldDir, Path.GetFileName(dst));
        if (Directory.Exists(dst) || File.Exists(dst)) { Fs.Move(dst, old); undo.Push(() => Fs.Move(old, dst)); }
        Fs.Move(src, dst);
        undo.Push(() => Fs.Delete(dst));
    }
}
