// Parámetro de lanzamiento de Stardew Valley en la configuración local de Steam.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

// Edición puntual de un archivo VDF de Steam: solo cambia el valor pedido, el resto queda byte a byte igual.
static class Vdf
{
    class Hit { public int ValStart = -1, ValEnd = -1; public Dictionary<int, int> Open = new Dictionary<int, int>(); }

    static Hit Scan(string s, string[] path)
    {
        Hit h = new Hit();
        List<string> stack = new List<string>();
        string key = null;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (c == '"')
            {
                int start = i + 1;
                for (i++; i < s.Length && s[i] != '"'; i++) if (s[i] == '\\') i++;
                if (i >= s.Length) throw Bad();
                if (key == null) { key = s.Substring(start, i - start); continue; }
                if (stack.Count == path.Length - 1 && Match(stack, path, stack.Count) && Eq(key, path[path.Length - 1]) && h.ValStart < 0) { h.ValStart = start; h.ValEnd = i; }
                key = null;
            }
            else if (c == '{')
            {
                if (key == null) throw Bad();
                stack.Add(key);
                key = null;
                if (stack.Count < path.Length && Match(stack, path, stack.Count) && !h.Open.ContainsKey(stack.Count)) h.Open[stack.Count] = i + 1;
            }
            else if (c == '}')
            {
                if (key != null || stack.Count == 0) throw Bad();
                stack.RemoveAt(stack.Count - 1);
            }
            else if (!char.IsWhiteSpace(c) && c != '\0' && c != '\uFEFF') throw Bad();
        }
        if (stack.Count != 0 || key != null) throw Bad();
        return h;
    }

    static bool Eq(string a, string b) { return a.Equals(b, StringComparison.OrdinalIgnoreCase); }
    static bool Match(List<string> st, string[] path, int n) { for (int i = 0; i < n; i++) if (!Eq(st[i], path[i])) return false; return true; }
    static UserException Bad() { return new UserException(L.T("La configuración de Steam tiene un formato inesperado; no se modificó. Usa \"Copiar parámetro\" y pégalo a mano en Steam.")); }

    public static string Get(string s, string[] path)
    {
        Hit h = Scan(s, path);
        return h.ValStart < 0 ? "" : Regex.Replace(s.Substring(h.ValStart, h.ValEnd - h.ValStart), @"\\(.)", "$1");
    }

    public static string Set(string s, string[] path, string value)
    {
        Hit h = Scan(s, path);
        string esc = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        string r;
        if (h.ValStart >= 0) r = s.Substring(0, h.ValStart) + esc + s.Substring(h.ValEnd);
        else
        {
            // crear lo que falte, pero solo a partir de "apps" (path.Length - 2)
            int depth = path.Length - 1;
            while (depth > 0 && !h.Open.ContainsKey(depth)) depth--;
            if (depth < path.Length - 2) throw Bad();
            string t1 = new string('\t', depth), ins = "\n";
            if (depth == path.Length - 1) ins += t1 + "\"" + path[depth] + "\"\t\t\"" + esc + "\"";
            else ins += t1 + "\"" + path[depth] + "\"\n" + t1 + "{\n" + t1 + "\t\"" + path[depth + 1] + "\"\t\t\"" + esc + "\"\n" + t1 + "}";
            int at = h.Open[depth];
            r = s.Substring(0, at) + ins + s.Substring(at);
        }
        if (Get(r, path) != value) throw Bad();
        return r;
    }
}

class SteamConfig
{
    static readonly string[] OptPath = { "UserLocalConfigStore", "Software", "Valve", "Steam", "apps", SteamLocator.AppId, "LaunchOptions" };

    public readonly string Dir, File_;

    SteamConfig(string dir, string file) { Dir = dir; File_ = file; }

    // Configuración de la cuenta de Steam en uso, o null si no se encuentra.
    public static SteamConfig Find(string over)
    {
        foreach (string dir in over != null ? new List<string> { over } : SteamLocator.SteamRoots())
        {
            string ud = Path.Combine(dir, "userdata");
            if (!Directory.Exists(ud)) continue;
            List<string> ids = new List<string>();
            if (over == null)
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess"))
                        if (k != null && k.GetValue("ActiveUser") is int && (int)k.GetValue("ActiveUser") != 0) ids.Add(((uint)(int)k.GetValue("ActiveUser")).ToString());
                }
                catch { }
            string lu = Path.Combine(dir, "config", "loginusers.vdf");
            if (File.Exists(lu))
            {
                // MostRecent si existe; si no, AutoLogin; si no, el de timestamp mayor
                var users = Regex.Matches(File.ReadAllText(lu), "\"(7656\\d{13})\"\\s*\\{([^}]*)\\}").Cast<Match>().Select(m => new
                {
                    Id = (ulong.Parse(m.Groups[1].Value) - 76561197960265728UL).ToString(),
                    Recent = Regex.IsMatch(m.Groups[2].Value, "\"MostRecent\"\\s+\"1\"", RegexOptions.IgnoreCase),
                    Auto = Regex.IsMatch(m.Groups[2].Value, "\"AutoLogin\"\\s+\"1\"", RegexOptions.IgnoreCase),
                    Time = Regex.Match(m.Groups[2].Value, "\"timestamp\"\\s+\"(\\d{1,18})\"", RegexOptions.IgnoreCase).Groups[1].Value
                }).OrderByDescending(u => u.Recent).ThenByDescending(u => u.Auto).ThenByDescending(u => u.Time.PadLeft(18, '0')).ToList();
                ids.AddRange(users.Select(u => u.Id));
            }
            foreach (string id in ids)
            {
                string f = Path.Combine(ud, id, "config", "localconfig.vdf");
                if (File.Exists(f)) return new SteamConfig(dir, f);
            }
        }
        return null;
    }

    public string Options { get { return Vdf.Get(File.ReadAllText(File_, Encoding.UTF8), OptPath); } }

    // Steam debe estar cerrado: al salir reescribe este archivo.
    public void Write(string value)
    {
        string text = File.ReadAllText(File_, Encoding.UTF8), neu = Vdf.Set(text, OptPath, value);
        if (neu == text) return;
        string tmp = File_ + ".launcher.tmp";
        File.WriteAllText(tmp, neu, new UTF8Encoding(false));
        File.Replace(tmp, File_, File_ + ".launcher.bak");
    }

    public static bool Running { get { return Process.GetProcessesByName("steam").Length > 0; } }

    public void Shutdown()
    {
        Process.Start(new ProcessStartInfo(Path.Combine(Dir, "steam.exe"), "-shutdown") { UseShellExecute = false });
        for (int i = 0; i < 90; i++)
        {
            if (!Running) { Thread.Sleep(1500); return; }
            Thread.Sleep(500);
        }
        throw new UserException(L.T("Steam no se cerró a tiempo. Ciérralo desde Steam > Salir y vuelve a intentarlo."));
    }

    public void Start()
    {
        // por el explorador: Steam no queda como hijo del launcher
        Process.Start("explorer.exe", "\"" + Path.Combine(Dir, "steam.exe") + "\"");
    }
}
