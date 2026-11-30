// Carpeta "activo": ahí están los mods y la configuración del perfil en uso. Al cambiar de perfil se mueven (no se copian):
// los del anterior vuelven a su carpeta en "perfiles" y los del nuevo pasan a "activo".
using System;
using System.IO;
using System.Linq;
using System.Text;

partial class Profile
{
    public bool IsActive { get { return lib.ActiveId == Id && Directory.Exists(lib.ActiveMods); } }

    public string StoredMods { get { return Path.Combine(Dir, "Mods"); } }

    public string ModsDir { get { return IsActive ? lib.ActiveMods : StoredMods; } }
}

partial class Library
{
    public string ActiveId = "";
    public string ActiveDir { get { return Path.Combine(Root, "activo"); } }
    public string ActiveMods { get { return Path.Combine(ActiveDir, "Mods"); } }
    string ActiveFile { get { return Path.Combine(ActiveDir, "perfil.txt"); } }

    static bool Empty(string dir) { return !Directory.EnumerateFileSystemEntries(dir).Any(); }

    void MarkActive(string id)
    {
        Directory.CreateDirectory(ActiveDir);
        File.WriteAllText(ActiveFile, "perfil=" + id + "\r\n", Encoding.UTF8);
        ActiveId = id;
        foreach (Profile p in Profiles) p.Rescan();
    }

    // Al abrir: qué perfil está activo. Si un cambio quedó a medias (corte de luz...), la carpeta existe en un solo sitio y manda ella.
    void LoadActive()
    {
        ActiveId = Fs.Get(Fs.ReadInfo(ActiveFile), "perfil");
        if (!Directory.Exists(ActiveMods)) { ActiveId = ""; return; }
        if (Profiles.Any(p => p.Id == ActiveId)) return;
        ActiveId = "";
        if (Empty(ActiveMods)) { Directory.Delete(ActiveMods); return; }
        // mods de un perfil que ya no existe: se recuperan en uno nuevo
        string name = L.T("Perfil recuperado"), n = name;
        for (int i = 2; Profiles.Any(p => p.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)); i++) n = name + " " + i;
        Profile r = Create(n);
        PutBack(r);
    }

    // mueve "activo\Mods" a la carpeta guardada del perfil
    void PutBack(Profile p)
    {
        if (Directory.Exists(p.StoredMods))
        {
            if (Empty(p.StoredMods)) Directory.Delete(p.StoredMods);
            else Fs.Move(p.StoredMods, p.StoredMods + " anterior " + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        }
        Fs.Move(ActiveMods, p.StoredMods);
        ActiveId = "";
        p.Rescan();
    }

    // Pone en uso los mods del perfil; null = ninguno (juego sin mods).
    public void Activate(Profile p)
    {
        if (p != null && p.IsActive) return;
        Profile cur = Profiles.FirstOrDefault(x => x.IsActive);
        if (p == null && cur == null) return;
        if (Game != null && IsRunning(Game)) throw new UserException(L.T("Stardew Valley está abierto. Ciérralo y vuelve a intentarlo."));
        try
        {
            if (cur != null) PutBack(cur);
            if (p == null) { MarkActive(""); return; }
            Directory.CreateDirectory(p.StoredMods);
            if (Directory.Exists(ActiveMods)) Directory.Delete(ActiveMods); // solo si está vacía
            MarkActive(p.Id);
            Fs.Move(p.StoredMods, ActiveMods);
            p.Rescan();
        }
        catch (Exception ex)
        {
            if (!(ex is IOException) && !(ex is UnauthorizedAccessException)) throw;
            LoadActive();
            throw new UserException(L.T("No se pudo cambiar de perfil: algún archivo está en uso. Cierra las carpetas o programas que lo usen y vuelve a intentarlo.") + "\n\n" + Fs.Short(ex.Message));
        }
    }
}
