// Menús de clic derecho de mods, partidas y perfiles.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

partial class LauncherUi
{
    void SetupMenus()
    {
        Menu(mods, ModMenu);
        Menu(saves, SaveMenu);
        Menu(profiles, ProfileMenu);
        mods.KeyDown += (s, e) => { if (e.Key == Key.Delete && Cur != null) { e.Handled = true; Try(RemoveMods); } };
        saves.KeyDown += (s, e) => { if (e.Key == Key.Delete && Cur != null) { e.Handled = true; Try(DeleteSaves); } };
    }

    void Try(Action a) { try { a(); } catch (Exception ex) { Ui.Error(W, ex); } }

    // el menú se rellena al abrirse, según lo seleccionado
    void Menu(ListBox list, Action<ItemCollection> fill)
    {
        list.ContextMenu = new ContextMenu();
        bool onItem = false;
        list.PreviewMouseRightButtonDown += (s, e) =>
        {
            // clic derecho sobre algo no seleccionado: pasa a ser la selección; fuera de los elementos: ninguna
            DependencyObject o = e.OriginalSource as DependencyObject;
            while (o != null && !(o is ListBoxItem)) o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o);
            ListBoxItem item = o as ListBoxItem;
            onItem = item != null;
            if (item != null && !item.IsSelected) { if (list.SelectionMode != SelectionMode.Single) list.SelectedItems.Clear(); item.IsSelected = true; item.Focus(); }
            if (item == null && list != profiles) list.UnselectAll();
            if (list == profiles) e.Handled = !onItem;
        };
        list.ContextMenuOpening += (s, e) =>
        {
            list.ContextMenu.Items.Clear();
            if (!working) fill(list.ContextMenu.Items);
            // sin separadores sueltos al final
            ItemCollection it = list.ContextMenu.Items;
            while (it.Count > 0 && it[it.Count - 1] is Separator) it.RemoveAt(it.Count - 1);
            if (it.Count == 0) e.Handled = true;
        };
    }

    MenuItem Add(ItemCollection m, string text, Action a, bool enabled = true)
    {
        MenuItem i = new MenuItem { Header = text.Replace("_", "__"), IsEnabled = enabled };
        if (a != null) i.Click += (s, e) => { if (ReferenceEquals(e.OriginalSource, i)) Try(a); };
        m.Add(i);
        return i;
    }

    static void Sep(ItemCollection m) { if (m.Count > 0 && !(m[m.Count - 1] is Separator)) m.Add(new Separator()); }

    static string N(string text, int n) { return n > 1 ? text + " (" + n + ")" : text; }

    // ---- mods ----

    List<ModEntry> SelMods { get { return mods.SelectedItems.OfType<ListBoxItem>().Select(i => i.Tag as ModEntry).Where(m => m != null).ToList(); } }

    void ModMenu(ItemCollection m)
    {
        Profile p = Cur;
        if (p == null) return;
        List<ModEntry> sel = SelMods;
        if (sel.Count == 0)
        {
            Add(m, L.T("Activar todos"), () => SetAll(lib.Mods, true));
            Add(m, L.T("Desactivar todos"), () => SetAll(lib.Mods, false));
            Sep(m);
            Add(m, L.T("Buscar en Nexus Mods"), BrowseNexus);
            Add(m, L.T("Buscar actualizaciones"), CheckUpdates);
            Add(m, L.T("Añadir archivo"), AddZip);
            Add(m, L.T("Añadir carpeta de mods..."), AddDir);
            Add(m, L.T("Abrir carpeta de mods"), () => Open(p.ModsDir));
            return;
        }
        ModEntry one = sel.Count == 1 ? sel[0] : null;
        List<ModEntry> off = sel.Where(x => !p.IsOn(x.Folder)).ToList(), on = sel.Where(x => p.IsOn(x.Folder)).ToList();
        if (off.Count > 0) Add(m, N(L.T("Activar"), off.Count), () => SetAll(off, true));
        if (on.Count > 0) Add(m, N(L.T("Desactivar"), on.Count), () => SetAll(on, false));
        MenuItem all = Add(m, L.T("En todos los perfiles"), null);
        Add(all.Items, L.T("Activar"), () => SetEverywhere(sel, true));
        Add(all.Items, L.T("Desactivar"), () => SetEverywhere(sel, false));
        if (lib.Profiles.Count > 1)
        {
            MenuItem to = Add(m, L.T("Copiar con su configuración a"), null);
            foreach (Profile o in lib.Profiles) if (o != p) { Profile dst = o; Add(to.Items, o.Name, () => CopyMods(p, dst, sel), sel.All(x => p.Has(x.Folder))); }
        }
        Sep(m);
        if (one != null)
        {
            Nexus.Update up;
            if (updates.TryGetValue(one.Folder, out up) && ModEntry.CompareVersions(up.Version, one.Version) != 0) { string u = up.Url; Add(m, L.T("Actualizar a ") + up.Version, () => Browse(u)); }
            Add(m, L.T("Ver página en Nexus"), OpenPage, Nexus.PageOf(one) != null);
            Add(m, L.T("Indicar página de Nexus..."), SetPage);
            Sep(m);
            Add(m, L.T("Abrir carpeta"), () => Open(p.ModDir(one.Folder) ?? Path.Combine(lib.ModsDir, one.Folder)));
            Add(m, L.T("Editar configuración"), () => EditConfig(p, one), p.Configs(one.Folder).Count > 0);
        }
        Add(m, L.T("Restablecer configuración"), () => ResetConfigs(p, sel), sel.Any(x => p.Configs(x.Folder).Count > 0));
        Add(m, N(L.T("Reinstalar en este perfil"), sel.Count), () => Reinstall(p, sel), sel.Any(x => p.Has(x.Folder)));
        if (one != null) Add(m, L.T("Información"), () => ModInfo(p, one));
        Sep(m);
        Add(m, N(L.T("Quitar de este perfil"), sel.Count), () => RemoveHere(p, sel), sel.Any(x => p.Has(x.Folder)));
        Add(m, N(L.T("Eliminar de todos los perfiles"), sel.Count), RemoveMods);
    }

    async void SetAll(List<ModEntry> list, bool on)
    {
        Profile p = Cur;
        await Work(on ? L.T("Activando mods...") : L.T("Desactivando mods..."), () => { foreach (ModEntry x in list) p.Set(x.Folder, on); });
        Reload();
    }

    async void SetEverywhere(List<ModEntry> list, bool on)
    {
        if (!Ui.Ask(W, (on ? L.T("¿Activar en todos los perfiles?\n") : L.T("¿Desactivar en todos los perfiles?\n")) + Names(list))) return;
        await Work(on ? L.T("Activando mods...") : L.T("Desactivando mods..."), () => { foreach (Profile p in lib.Profiles) foreach (ModEntry x in list) p.Set(x.Folder, on); });
        Reload();
    }

    static string Names(List<ModEntry> l) { return string.Join("\n", l.Take(12).Select(x => "- " + x.Title)) + (l.Count > 12 ? "\n... +" + (l.Count - 12) : ""); }

    async void CopyMods(Profile from, Profile to, List<ModEntry> list)
    {
        List<ModEntry> over = list.Where(x => to.Has(x.Folder)).ToList();
        if (over.Count > 0 && !Ui.Ask(W, L.T("Se reemplazará su configuración en el perfil ") + "\"" + to.Name + "\":\n" + Names(over) + L.T("\n\n¿Continuar?"))) return;
        if (!await Work(L.T("Copiando mods..."), () =>
        {
            foreach (ModEntry x in list)
            {
                bool on = !to.Has(x.Folder) || to.IsOn(x.Folder);
                to.Remove(x.Folder);
                to.Replace(x.Folder, from.ModDir(x.Folder));
                to.Set(x.Folder, on);
            }
        })) { Reload(); return; }
        Reload();
        status.Text = L.T("Copiado a ") + to.Name + ".";
    }

    void EditConfig(Profile p, ModEntry m)
    {
        List<string> c = p.Configs(m.Folder);
        string f = c.Count == 1 ? c[0] : Ui.Prompt(W, L.T("Editar configuración"), L.T("Este mod tiene varias configuraciones:"), null, c.Select(x => (object)x.Substring(p.ModsDir.Length + 1))) as string;
        if (f == null) return;
        Process.Start("notepad.exe", "\"" + (Path.IsPathRooted(f) ? f : Path.Combine(p.ModsDir, f)) + "\"");
    }

    async void ResetConfigs(Profile p, List<ModEntry> list)
    {
        if (!Ui.Ask(W, L.T("¿Restablecer la configuración en este perfil?\n") + Names(list))) return;
        if (await Work(L.T("Restableciendo..."), () => { foreach (ModEntry x in list) p.ResetConfig(x.Folder); })) status.Text = L.T("Configuración restablecida.");
    }

    async void Reinstall(Profile p, List<ModEntry> list)
    {
        if (await Work(L.T("Reinstalando..."), () => { foreach (ModEntry x in list) p.Refresh(x.Folder); })) status.Text = L.T("Reinstalado. Se conserva su configuración.");
        Reload();
    }

    void ModInfo(Profile p, ModEntry m)
    {
        ModEntry mine = p.ModDir(m.Folder) == null ? m : ModEntry.Read(p.ModDir(m.Folder)) ?? m;
        string need = string.Join(", ", mine.Parts.SelectMany(x => x.Requires).Distinct(StringComparer.OrdinalIgnoreCase).Where(id => !mine.Parts.Any(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase))));
        MessageBox.Show(W, m.Title + " " + mine.Version + (mine.Author != "" ? "\n" + mine.Author : "") + "\n\n" + mine.Description
            + "\n\nID: " + string.Join(", ", mine.Parts.Select(x => x.Id))
            + (Nexus.IdOf(m) != null ? "\nNexus: " + Nexus.IdOf(m) : "")
            + (need != "" ? L.T("\nNecesita: ") + need : "")
            + L.T("\nPerfiles que lo usan: ") + string.Join(", ", lib.Profiles.Where(x => x.IsOn(m.Folder)).Select(x => x.Name).DefaultIfEmpty("-")), m.Title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    async void RemoveHere(Profile p, List<ModEntry> list)
    {
        if (!Ui.Ask(W, L.T("¿Quitar de este perfil? Se borra su configuración aquí; sigue en la biblioteca.\n") + Names(list))) return;
        await Work(L.T("Quitando mod..."), () => { foreach (ModEntry x in list) p.Remove(x.Folder); });
        Reload();
    }

    async void RemoveMods()
    {
        List<ModEntry> list = SelMods;
        if (list.Count == 0) throw new UserException(L.T("Selecciona primero un mod de la lista."));
        if (!Ui.Ask(W, L.T("¿Eliminar de la biblioteca y de todos los perfiles? También se borra su configuración.\n") + Names(list))) return;
        await Work(L.T("Quitando mod..."), () => { foreach (ModEntry x in list) lib.RemoveMod(x); });
        Reload();
    }

    // ---- partidas ----

    List<SaveInfo> SelSaves { get { return saves.SelectedItems.OfType<ListBoxItem>().Select(i => i.Tag as SaveInfo).Where(s => s != null).ToList(); } }

    void SaveMenu(ItemCollection m)
    {
        Profile p = Cur;
        if (p == null) return;
        List<SaveInfo> sel = SelSaves;
        if (sel.Count > 0)
        {
            SaveInfo one = sel.Count == 1 ? sel[0] : null;
            if (one != null) Add(m, L.T("Abrir carpeta"), () => Open(one.Dir));
            MenuItem copy = Add(m, N(L.T("Copiar a"), sel.Count), null), move = Add(m, N(L.T("Mover a"), sel.Count), null);
            foreach (Profile o in lib.Profiles)
                if (o != p) { Profile d = o; Add(copy.Items, o.Name, () => SendSaves(sel, d, false)); Add(move.Items, o.Name, () => SendSaves(sel, d, true)); }
            if (copy.Items.Count > 0) copy.Items.Add(new Separator());
            Add(copy.Items, L.T("Sin mods"), () => SendSaves(sel, null, false));
            move.IsEnabled = move.Items.Count > 0;
            if (one != null)
            {
                Add(m, L.T("Exportar (.zip)..."), () => ExportSave(one));
                Sep(m);
                MenuItem back = Add(m, L.T("Restaurar copia de seguridad"), null);
                foreach (string z in lib.BackupsOf(p, one)) { string f = z; Add(back.Items, File.GetLastWriteTime(z).ToString("g"), () => Restore(p, one, f)); }
                back.IsEnabled = back.Items.Count > 0;
            }
            Sep(m);
            Add(m, N(L.T("Borrar"), sel.Count), DeleteSaves);
            Sep(m);
        }
        Add(m, L.T("Copiar una partida aquí"), Import);
        Add(m, L.T("Importar partida (.zip)..."), ImportSaveZip);
        Add(m, L.T("Crear copia de seguridad ahora"), BackupNow, saves.Items.Count > 0);
        if (sel.Count == 0) Add(m, L.T("Abrir carpeta"), () => Open(p.SavesDir));
        Add(m, L.T("Ver copias de seguridad"), () => Open(p.BackupsDir));
    }

    static string Names(List<SaveInfo> l) { return string.Join(", ", l.Select(s => s.Name)); }

    async void SendSaves(List<SaveInfo> list, Profile to, bool move)
    {
        // los mods guardan cosas en la partida que el juego original no conoce
        if (to == null && !Ui.Ask(W, L.T("Una partida jugada con mods puede perder objetos o no abrir en el juego original.\nSe copia; la de este perfil no cambia. ¿Continuar?"))) return;
        string dir = to == null ? Library.VanillaSaves : to.SavesDir, name = to == null ? L.T("Sin mods") : to.Name;
        if (move && !Ui.Ask(W, L.T("¿Mover a ") + "\"" + name + "\"?\n" + Names(list))) return;
        bool ok = await Work(move ? L.T("Moviendo partida...") : L.T("Copiando partida..."), () => { foreach (SaveInfo s in list) if (move) lib.MoveSave(s, dir); else lib.CopySave(s, dir); });
        Reload();
        if (ok) status.Text = (move ? L.T("Movida a ") : L.T("Copiado a ")) + name + ".";
    }

    async void ExportSave(SaveInfo s)
    {
        Microsoft.Win32.SaveFileDialog d = new Microsoft.Win32.SaveFileDialog { Filter = "Zip (*.zip)|*.zip", FileName = Fs.SafeName(s.Name) + ".zip" };
        if (d.ShowDialog(W) != true) return;
        if (await Work(L.T("Exportando partida..."), () => lib.ExportSave(s, d.FileName))) status.Text = L.T("Partida exportada.");
    }

    async void ImportSaveZip()
    {
        Profile p = Cur;
        Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Filter = "Zip (*.zip)|*.zip", Title = L.T("Elige la partida") };
        if (d.ShowDialog(W) != true) return;
        List<string> names = null;
        bool ok = await Work(L.T("Importando partida..."), () => names = lib.ImportSaveZip(p, d.FileName));
        Reload();
        if (ok) status.Text = L.T("Partida importada: ") + string.Join(", ", names) + ".";
    }

    async void BackupNow()
    {
        Profile p = Cur;
        if (await Work(L.T("Creando copia de seguridad..."), () => p.BackupSaves())) status.Text = L.T("Copia de seguridad al día.");
    }

    async void Restore(Profile p, SaveInfo s, string zip)
    {
        if (!Ui.Ask(W, L.T("¿Volver \"") + s.Name + L.T("\" a la copia del ") + File.GetLastWriteTime(zip).ToString("g") + L.T("?\nLa actual no se borra: se aparta en\n") + Path.Combine(Library.SavesRoot, "_eliminados"))) return;
        bool ok = await Work(L.T("Restaurando partida..."), () => lib.RestoreSave(p, s, zip));
        Reload();
        if (ok) status.Text = L.T("Partida restaurada.");
    }

    async void DeleteSaves()
    {
        Profile p = Cur;
        List<SaveInfo> list = SelSaves;
        if (list.Count == 0) return;
        if (!Ui.Ask(W, L.T("¿Borrar definitivamente de este perfil?\n") + Names(list) + L.T("\n\nNo se puede deshacer."))) return;
        await Work(L.T("Eliminando partida..."), () => { foreach (SaveInfo s in list) lib.DeleteSave(p, s); });
        Reload();
    }

    // ---- perfiles ----

    void ProfileMenu(ItemCollection m)
    {
        Profile p = Cur;
        Add(m, L.T("Jugar"), Play);
        if (p == null) { Add(m, L.T("Abrir carpeta de partidas"), () => Open(Library.VanillaSaves)); return; }
        Sep(m);
        Add(m, L.T("Renombrar"), Rename);
        Add(m, L.T("Duplicar"), Duplicate);
        Add(m, L.T("Copiar código (lista de mods)"), ShareCode);
        Add(m, L.T("Crear launcher con los mods incluidos (.exe)..."), Share);
        Add(m, L.T("Exportar con los mods (.zip)..."), Export);
        Sep(m);
        Add(m, L.T("Abrir carpeta de mods"), () => Open(p.ModsDir));
        Add(m, L.T("Abrir carpeta de partidas"), () => Open(p.SavesDir));
        Sep(m);
        Add(m, L.T("Eliminar"), Delete);
    }
}
