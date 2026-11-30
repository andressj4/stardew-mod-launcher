// Localiza Stardew Valley en las bibliotecas de Steam.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

static class SteamLocator
{
    public const string AppId = "413150";

    public static bool IsGameDir(string dir)
    {
        try
        {
            return !string.IsNullOrEmpty(dir)
                && File.Exists(Path.Combine(dir, "Stardew Valley.dll"))
                && Directory.Exists(Path.Combine(dir, "Content"));
        }
        catch { return false; }
    }

    static string Reg(RegistryHive hive, RegistryView view, string key, string value)
    {
        try
        {
            using (RegistryKey b = RegistryKey.OpenBaseKey(hive, view))
            using (RegistryKey k = b.OpenSubKey(key))
                return k == null ? null : k.GetValue(value) as string;
        }
        catch { return null; }
    }

    static void Add(List<string> list, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try { path = Path.GetFullPath(path.Trim().Replace('/', '\\')).TrimEnd('\\'); }
        catch { return; }
        if (path.EndsWith(":")) path += "\\";
        if (!list.Contains(path, StringComparer.OrdinalIgnoreCase) && Directory.Exists(path)) list.Add(path);
    }

    public static List<string> SteamRoots()
    {
        List<string> roots = new List<string>();
        Add(roots, Reg(RegistryHive.CurrentUser, RegistryView.Default, @"Software\Valve\Steam", "SteamPath"));
        Add(roots, Reg(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath"));
        Add(roots, Reg(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "InstallPath"));
        Add(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        Add(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam"));
        return roots;
    }

    static string FromLibrary(string lib)
    {
        string apps = Path.Combine(lib, "steamapps");
        string acf = Path.Combine(apps, "appmanifest_" + AppId + ".acf");
        string name = "Stardew Valley";
        if (File.Exists(acf))
        {
            Match m = Regex.Match(File.ReadAllText(acf), "\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
            if (m.Success) name = m.Groups[1].Value;
        }
        string dir = Path.Combine(apps, "common", name);
        return IsGameDir(dir) ? dir : null;
    }

    // Devuelve la carpeta del juego, o null. steamOverride solo se usa en pruebas.
    public static string Find(string steamOverride)
    {
        List<string> roots = new List<string>();
        if (steamOverride != null) Add(roots, steamOverride); else roots = SteamRoots();

        // 1) todas las bibliotecas declaradas por Steam
        List<string> libs = new List<string>();
        foreach (string root in roots)
        {
            Add(libs, root);
            foreach (string vdf in new[] { Path.Combine(root, "steamapps", "libraryfolders.vdf"), Path.Combine(root, "config", "libraryfolders.vdf") })
            {
                try
                {
                    if (!File.Exists(vdf)) continue;
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"(?:path|\\d+)\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase))
                    {
                        string p = m.Groups[1].Value.Replace(@"\\", @"\");
                        if (p.IndexOf(':') > 0 || p.StartsWith(@"\\")) Add(libs, p);
                    }
                }
                catch { }
            }
        }
        // primero la biblioteca que tiene el appmanifest (instalación real), después el resto
        foreach (bool withManifest in new[] { true, false })
            foreach (string lib in libs)
            {
                try
                {
                    bool has = File.Exists(Path.Combine(lib, "steamapps", "appmanifest_" + AppId + ".acf"));
                    if (has != withManifest) continue;
                    string g = FromLibrary(lib);
                    if (g != null) return g;
                }
                catch { }
            }
        if (steamOverride != null) return null;

        // 2) entrada de desinstalación de Windows
        foreach (RegistryView v in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            string loc = Reg(RegistryHive.LocalMachine, v, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + AppId, "InstallLocation");
            if (IsGameDir(loc)) return loc.TrimEnd('\\');
        }

        // 3) rutas habituales en cada disco
        foreach (DriveInfo d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                foreach (string p in new[] { "", "Steam", "SteamLibrary", @"Games\Steam", @"Games\SteamLibrary", @"Juegos\Steam", @"Juegos\SteamLibrary", @"Program Files (x86)\Steam", @"Program Files\Steam" })
                {
                    string g = FromLibrary(Path.Combine(d.RootDirectory.FullName, p));
                    if (g != null) return g;
                }
            }
            catch { }
        }
        return null;
    }
}

