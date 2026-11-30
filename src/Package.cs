// Perfiles compartibles: zip con perfil.txt + mods\, suelto o añadido al final de una copia del propio launcher.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;

// Ventana de solo lectura sobre un tramo de un archivo.
class SubStream : Stream
{
    readonly Stream s; readonly long start, len; long pos;
    public SubStream(Stream s, long start, long len) { this.s = s; this.start = start; this.len = len; }
    public override bool CanRead { get { return true; } }
    public override bool CanSeek { get { return true; } }
    public override bool CanWrite { get { return false; } }
    public override long Length { get { return len; } }
    public override long Position { get { return pos; } set { if (value < 0) throw new IOException(); pos = value; } }
    public override int Read(byte[] b, int o, int n)
    {
        n = (int)Math.Max(0, Math.Min(n, len - pos));
        if (n == 0) return 0;
        s.Position = start + pos;
        n = s.Read(b, o, n);
        pos += n;
        return n;
    }
    public override long Seek(long o, SeekOrigin w)
    {
        Position = w == SeekOrigin.Begin ? o : w == SeekOrigin.Current ? pos + o : len + o;
        return pos;
    }
    public override void Flush() { }
    public override void SetLength(long v) { throw new NotSupportedException(); }
    public override void Write(byte[] b, int o, int n) { throw new NotSupportedException(); }
    protected override void Dispose(bool d) { if (d) s.Dispose(); base.Dispose(d); }
}

class PackageInfo { public string Name, Id, Stamp; public int Mods; }

// Formato: [launcher.exe][zip][longitud del zip, 8 bytes][marca, 16 bytes]
static class Package
{
    static readonly byte[] Mark = Encoding.ASCII.GetBytes("SDVLAUNCHPERFIL1");

    public static string Self { get { return Assembly.GetExecutingAssembly().Location; } }

    static long ZipLength(FileStream f)
    {
        if (f.Length < 24) return 0;
        byte[] b = new byte[24];
        f.Position = f.Length - 24;
        int n = 0, r;
        while (n < 24 && (r = f.Read(b, n, 24 - n)) > 0) n += r;
        if (!b.Skip(8).SequenceEqual(Mark)) return 0;
        long len = BitConverter.ToInt64(b, 0);
        return len > 0 && len <= f.Length - 24 ? len : 0;
    }

    // zip incluido en el exe, o null
    public static Stream Embedded()
    {
        FileStream f = new FileStream(Self, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long n = ZipLength(f);
        if (n > 0) return new SubStream(f, f.Length - 24 - n, n);
        f.Dispose();
        return null;
    }

    public static PackageInfo Read(Stream zip)
    {
        if (zip == null) return null;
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
                return new PackageInfo { Name = Fs.Get(d, "nombre"), Id = Fs.Get(d, "paquete"), Stamp = Fs.Get(d, "sello"), Mods = mods };
            }
        }
        catch (InvalidDataException) { return null; }
    }

    public static PackageInfo ReadFile(string file)
    {
        if (!file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return null;
        using (FileStream f = File.OpenRead(file)) return Read(f);
    }

    // Añade a otro exe base el perfil que trae este (para no perderlo al actualizar el launcher).
    public static void KeepProfile(string exe)
    {
        using (FileStream me = new FileStream(Self, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            long n = ZipLength(me);
            if (n == 0) return;
            using (FileStream o = new FileStream(exe, FileMode.Append))
            using (SubStream tail = new SubStream(me, me.Length - 24 - n, n + 24)) tail.CopyTo(o);
        }
    }

    // Copia de este launcher (sin el perfil que pudiera traer) + zip.
    public static void BuildExe(string zip, string exe)
    {
        if (Path.GetFullPath(exe).Equals(Self, StringComparison.OrdinalIgnoreCase)) throw new UserException(L.T("Elige otro nombre: ese archivo es el launcher que está abierto."));
        string tmp = exe + ".tmp";
        try
        {
            using (FileStream me = new FileStream(Self, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (FileStream z = File.OpenRead(zip))
            using (FileStream o = File.Create(tmp))
            {
                long n = ZipLength(me), baseLen = n > 0 ? me.Length - 24 - n : me.Length;
                using (SubStream b = new SubStream(me, 0, baseLen)) b.CopyTo(o);
                z.CopyTo(o);
                o.Write(BitConverter.GetBytes(z.Length), 0, 8);
                o.Write(Mark, 0, 16);
            }
            if (File.Exists(exe)) File.Delete(exe);
            File.Move(tmp, exe);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}

partial class Library
{
    // zip del perfil: exactamente sus mods activos, con su configuración y sin datos de partidas
    public void Export(Profile p, string zipFile)
    {
        List<ModEntry> on = Mods.Where(m => p.IsOn(m.Folder)).ToList();
        if (on.Count == 0) throw new UserException(L.T("Este perfil no tiene mods activos."));
        if (string.IsNullOrEmpty(p.PackageId)) { p.PackageId = Guid.NewGuid().ToString("N"); p.SaveInfoFile(); }
        string tmp = zipFile + ".tmp";
        try
        {
            if (File.Exists(tmp)) File.Delete(tmp);
            using (ZipArchive zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                using (StreamWriter w = new StreamWriter(zip.CreateEntry("perfil.txt").Open(), new UTF8Encoding(false)))
                    w.Write("nombre=" + p.Name + "\npaquete=" + p.PackageId + "\nsello=" + Guid.NewGuid().ToString("N") + "\n");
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

    public void Share(Profile p, string exe)
    {
        string zip = Path.Combine(Root, "_compartir.zip");
        try { Export(p, zip); Package.BuildExe(zip, exe); }
        finally { try { File.Delete(zip); } catch { } }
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

            // a la biblioteca solo entra lo que falta o es más nuevo
            string forLib = Path.Combine(tmp, "biblioteca");
            Fs.CopyTree(src, forLib, true);
            AbsorbPackage(forLib, log);
            progress(80);

            Profile prof = Profiles.FirstOrDefault(p => SameId(p.PackageId, id));
            if (prof == null)
            {
                string n = name;
                for (int i = 2; Profiles.Any(p => p.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)); i++) n = name + " " + i;
                prof = created = Create(n, new string[0]);
                prof.PackageId = id;
                prof.SaveInfoFile();
            }
            HashSet<string> wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] tops = Directory.GetDirectories(Fs.Long(src));
            for (int i = 0; i < tops.Length; i++)
            {
                ModEntry m = ModEntry.Read(tops[i]);
                if (m == null) continue;
                ModEntry inLib = Mods.FirstOrDefault(x => x.Parts.Any(a => m.Parts.Any(b => a.Id.Equals(b.Id, StringComparison.OrdinalIgnoreCase))));
                if (inLib == null) continue;
                prof.Replace(inLib.Folder, Fs.Short(tops[i]));
                prof.Set(inLib.Folder, true);
                wanted.Add(inLib.Folder);
                progress(80 + 20 * (i + 1) / tops.Length);
            }
            foreach (ModEntry m in Mods) if (!wanted.Contains(m.Folder)) prof.Set(m.Folder, false);
            return prof;
        }
        catch (InvalidDataException) { throw new UserException(L.T("El perfil está dañado; vuelve a descargarlo.")); }
        catch { if (created != null) { try { Delete(created); } catch { } } throw; }
        finally { try { Fs.Delete(tmp); } catch { } }
    }

    // Trae los mods de la carpeta Mods del juego (se copian) y crea un perfil con ellos.
    public Profile ImportGameMods(string name, Action<string> log)
    {
        List<string> added = Add(Path.Combine(Game, "Mods"), log);
        string n = name;
        for (int i = 2; Profiles.Any(p => p.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)); i++) n = name + " " + i;
        return Create(n, added);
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
