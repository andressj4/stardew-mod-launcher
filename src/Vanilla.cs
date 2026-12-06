// Pasar partidas entre perfiles y el juego sin mods, con la opción de quitarles antes lo que añadieron los mods ("vanillizar").
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

// Quita de una partida lo que pertenece a mods que el destino no tiene. Los IDs de contenido de mods en 1.6
// llevan delante el UniqueID del mod ("Autor.Mod_Cosa"); los del juego no tienen puntos.
class SaveCleaner
{
    const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";
    // campos que identifican de qué es un objeto, árbol, cultivo, edificio...: si es de un mod, se quita lo que lo contiene
    static readonly string[] Fields = { "itemId", "treeId", "treeType", "netSeedIndex", "indexOfHarvest", "preservedParentSheetIndex", "buildingType", "petType" };
    static readonly Regex Dotted = new Regex(@"^(?=[^.]*[A-Za-z])[\w-]+(\.[\w-]+)+$");

    readonly List<string> known, keep; // UniqueID de los mods conocidos y de los que tiene el destino (minúsculas)
    readonly bool vanilla;
    public int Removed;
    public bool FarmReset;

    public SaveCleaner(IEnumerable<string> known, IEnumerable<string> keep, bool vanilla)
    {
        this.known = known.Select(x => x.ToLowerInvariant()).Distinct().ToList();
        this.keep = keep.Select(x => x.ToLowerInvariant()).Distinct().ToList();
        this.vanilla = vanilla;
    }

    // ¿es de un mod que el destino no tiene?
    public bool Foreign(string id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        id = Regex.Replace(id.Trim(), @"^\([A-Za-z]+\)", ""); // "(O)Autor.Mod_Cosa"
        string l = id.ToLowerInvariant();
        if (!Dotted.IsMatch(id) && !known.Any(k => l.StartsWith(k))) return false;
        return !keep.Any(k => l.StartsWith(k));
    }

    // Limpia los archivos de la partida que hay en dir.
    public void CleanDir(string dir)
    {
        string n = Path.GetFileName(dir);
        foreach (string f in new[] { n, n + "_old", "SaveGameInfo", "SaveGameInfo_old" })
            if (File.Exists(Path.Combine(dir, f))) CleanFile(Path.Combine(dir, f));
        // SpaceCore guarda aparte objetos de mods, por posición en el archivo: si se quitó algo ya no corresponden
        if (Removed > 0 || !keep.Contains("spacechase0.spacecore"))
            foreach (string f in Directory.GetFiles(dir, "spacecore-serialization*.json")) File.Delete(f);
    }

    void CleanFile(string file)
    {
        XmlDocument doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using (XmlReader r = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })) doc.Load(r);
        Clean(doc);
        string tmp = file + ".tmp";
        using (XmlWriter w = XmlWriter.Create(tmp, new XmlWriterSettings { Encoding = new UTF8Encoding(true), Indent = false, NewLineHandling = NewLineHandling.None })) doc.Save(w);
        File.Delete(file);
        File.Move(tmp, file);
    }

    public void Clean(XmlDocument doc)
    {
        XmlElement root = doc.DocumentElement;
        List<XmlElement> drop = new List<XmlElement>();
        foreach (string f in Fields)
            foreach (XmlElement e in doc.GetElementsByTagName(f).OfType<XmlElement>().ToList())
                if (e.ParentNode is XmlElement && e.ParentNode != root && Foreign(e.InnerText)
                    && (f != "petType" || ((XmlElement)e.ParentNode).GetAttribute("type", Xsi) == "Pet"))
                    drop.Add((XmlElement)e.ParentNode);
        // animales de granja de mods
        foreach (XmlElement e in doc.GetElementsByTagName("type").OfType<XmlElement>().ToList())
            if (e.ParentNode is XmlElement && e.ParentNode.Name == "FarmAnimal" && Foreign(e.InnerText)) drop.Add((XmlElement)e.ParentNode);
        // lugares de mods (con todo lo que tienen dentro)
        XmlElement locs = root["locations"];
        if (locs != null)
            foreach (XmlElement l in locs.ChildNodes.OfType<XmlElement>())
            {
                string name = l["name"] == null ? "" : l["name"].InnerText;
                if (Foreign(name) || (vanilla && name.StartsWith("Custom_", StringComparison.OrdinalIgnoreCase))) drop.Add(l);
            }
        // entradas de diccionarios con clave de mod (recetas, objetos enviados, modData...)
        foreach (XmlElement k in doc.GetElementsByTagName("key").OfType<XmlElement>().ToList())
        {
            XmlElement s = k["string"];
            if (s != null && k.ParentNode != null && k.ParentNode.Name == "item" && Foreign(s.InnerText)) drop.Add((XmlElement)k.ParentNode);
        }
        // y con valor de mod (piezas del museo)
        foreach (XmlElement v in doc.GetElementsByTagName("value").OfType<XmlElement>().ToList())
        {
            XmlElement s = v["string"];
            if (s != null && v.ChildNodes.Count == 1 && v.ParentNode != null && v.ParentNode.Name == "item" && Foreign(s.InnerText)) drop.Add((XmlElement)v.ParentNode);
        }
        foreach (XmlElement e in drop.Distinct()) if (Attached(e)) Drop(e);

        // tipo de granja de un mod: vuelve a la normal
        XmlElement farm = root["whichFarm"];
        if (farm != null && Foreign(farm.InnerText)) { farm.InnerText = "0"; FarmReset = true; }
        XmlElement pet = root.Name == "Farmer" ? root["whichPetType"] : root["player"] == null ? null : root["player"]["whichPetType"];
        if (pet != null && Foreign(pet.InnerText)) pet.InnerText = "Cat";
    }

    static bool Attached(XmlNode n)
    {
        for (; n != null; n = n.ParentNode) if (n is XmlDocument) return true;
        return false;
    }

    void Drop(XmlElement e)
    {
        XmlNode p = e.ParentNode;
        Removed++;
        // valor de un diccionario: se quita la entrada entera
        if (p.Name == "value" && p.ParentNode != null && p.ParentNode.Name == "item") { p.ParentNode.ParentNode.RemoveChild(p.ParentNode); return; }
        // hueco de un inventario o cofre: queda vacío para no mover lo demás
        if (e.Name == "Item" && p.Name == "items")
        {
            XmlElement nil = e.OwnerDocument.CreateElement("Item");
            XmlAttribute a = e.OwnerDocument.CreateAttribute("xsi", "nil", Xsi);
            a.Value = "true";
            nil.Attributes.Append(a);
            p.ReplaceChild(nil, e);
            return;
        }
        p.RemoveChild(e);
    }
}

partial class Library
{
    public static string SavesOf(Profile p) { return p == null ? VanillaSaves : p.SavesDir; }

    static IEnumerable<string> IdsOf(IEnumerable<ModEntry> mods) { return mods.SelectMany(m => m.Parts).Select(x => x.Id).Where(x => !x.StartsWith("SMAPI.", StringComparison.OrdinalIgnoreCase)); }

    // Copia o mueve una partida a otro perfil (o al juego sin mods; to == null). mode: 0 tal cual; 1 smart (quita lo de los
    // mods que el destino no tiene); 2 vanilla (quita todo lo de mods). Si se limpia y se mueve, la original se aparta en
    // "Perfiles\_eliminados". Devuelve el limpiador (cuánto quitó) o null.
    public SaveCleaner TransferSave(SaveInfo s, Profile from, Profile to, bool move, int mode)
    {
        NotPlaying();
        string name = Path.GetFileName(s.Dir), dir = SavesOf(to), dst = Path.Combine(dir, name);
        if (Path.GetFullPath(SavesOf(from)).Equals(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase)) throw new UserException(L.T("La partida ya está ahí."));
        if (Directory.Exists(dst)) throw new UserException(L.T("Allí ya hay una partida \"") + s.Name + "\".");
        Directory.CreateDirectory(dir);
        if (mode == 0)
        {
            if (move) Fs.Move(s.Dir, dst); else CopySave(s, dir);
            return null;
        }
        bool vanilla = to == null || mode == 2;
        SaveCleaner c = new SaveCleaner(IdsOf(AllMods), vanilla ? new string[0] : IdsOf(to.Active), vanilla);
        string tmp = Path.Combine(SavesRoot, "_vanillizar", name);
        try
        {
            Fs.Delete(Path.GetDirectoryName(tmp));
            Fs.CopyTree(s.Dir, tmp, false);
            c.CleanDir(tmp);
            Fs.Move(tmp, dst);
        }
        catch (XmlException) { throw new UserException(L.T("La partida está dañada; no se pudo vanillizar.")); }
        finally { try { Fs.Delete(Path.GetDirectoryName(tmp)); } catch { } }
        if (move) Fs.Move(s.Dir, Path.Combine(Aside(from == null ? L.T("Sin mods") : from.Name), name));
        return c;
    }
}
