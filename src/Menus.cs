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
        Draggable(mods, DragMods, () => SelMods);
        Draggable(saves, DragSaves, () => SelSaves);
        DropTarget();
        mods.KeyDown += (s, e) => { if (e.Key == Key.Delete && Cur != null) { e.Handled = true; Try(RemoveHere); } };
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
            Add(m, L.T("Activar todos"), () => SetAll(p.Mods, true), p.Mods.Count > 0);
            Add(m, L.T("Desactivar todos"), () => SetAll(p.Mods, false), p.Mods.Count > 0);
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
        Sep(m);
        MenuItem to = Add(m, N(L.T("Copiar a otro perfil"), sel.Count), null);
        foreach (Profile o in lib.Profiles) if (o != p) { Profile dst = o; Add(to.Items, o.Name, () => CopyMods(p, dst, sel)); }
        if (to.Items.Count > 0) to.Items.Add(new Separator());
        Add(to.Items, L.T("Nuevo perfil..."), () => CopyToNew(p, sel));
        Sep(m);
        if (one != null)
        {
            Nexus.Update up;
            if (updatesFor == p.Id && updates.TryGetValue(one.Folder, out up) && !one.IsVersion(up.Version))
            {
                string u = up.Url, v = up.Version;
                Add(m, L.T("Actualizar a ") + v, () => Browse(u));
                // el manifest del mod no dice la versión que se bajó: se anota a mano
                Add(m, L.T("Ya tengo la ") + v, () => HaveVersion(p, one, v));
            }
            Add(m, L.T("Ver página en Nexus"), OpenPage, Nexus.PageOf(one) != null);
            Add(m, L.T("Indicar página de Nexus..."), SetPage);
            Sep(m);
            Add(m, L.T("Abrir carpeta"), () => Open(p.ModDir(one.Folder) ?? p.ModsDir));
            Add(m, L.T("Editar configuración"), () => EditConfig(p, one), p.Configs(one.Folder).Count > 0);
        }
        Add(m, L.T("Restablecer configuración"), () => ResetConfigs(p, sel), sel.Any(x => p.Configs(x.Folder).Count > 0));
        if (one != null) Add(m, L.T("Información"), () => ModInfo(p, one));
        Sep(m);
        Add(m, N(L.T("Quitar de este perfil"), sel.Count), RemoveHere);
        Add(m, N(L.T("Eliminar de todos los perfiles"), sel.Count), RemoveEverywhere);
    }

    async void HaveVersion(Profile p, ModEntry m, string v)
    {
        if (!await Work(L.T("Guardando..."), () => lib.SetDownloaded(p, m, v))) return;
        updates.Remove(m.Folder);
        Reload();
        status.Text = m.Title + ": " + L.T("versión ") + v + ".";
    }

    async void SetAll(List<ModEntry> list, bool on)
    {
        Profile p = Cur;
        await Work(on ? L.T("Activando mods...") : L.T("Desactivando mods..."), () => { foreach (ModEntry x in list) p.Set(x.Folder, on); });
        Reload();
    }

    static string Names(List<ModEntry> l) { return string.Join("\n", l.Take(12).Select(x => "- " + x.Title)) + (l.Count > 12 ? "\n... +" + (l.Count - 12) : ""); }

    // Copia los mods (con su configuración) a otro perfil.
    async void CopyMods(Profile from, Profile to, List<ModEntry> list)
    {
        List<ModEntry> over = list.Where(x => to.Mods.Any(y => y.Parts.Any(a => x.Parts.Any(b => a.Id.Equals(b.Id, StringComparison.OrdinalIgnoreCase))))).ToList();
        if (over.Count > 0 && !Ui.Ask(W, "\"" + to.Name + L.T("\" ya tiene estos mods; se reemplazarán con su configuración:\n") + Names(over) + L.T("\n\n¿Continuar?"))) return;
        int n = 0;
        bool ok = await Work(L.T("Copiando mods..."), () =>
        {
            foreach (ModEntry x in list)
            {
                W.Dispatcher.BeginInvoke(new Action(() => busyText.Text = L.T("Copiando mods...") + " " + (++n) + "/" + list.Count));
                to.CopyFrom(from, x, true);
                if (!from.IsOn(x.Folder)) to.Set(x.Folder, false); // si estaba desactivado, sigue así
            }
        });
        Reload();
        if (ok) status.Text = N(L.T("Mods copiados"), list.Count) + ": " + to.Name + ".";
    }

    // "Más" > copiar todos los mods del perfil (salvo los que trae SMAPI) a otro perfil
    MenuItem copyAll;
    void FillCopyAll()
    {
        copyAll.Items.Clear();
        Profile p = Cur;
        List<ModEntry> all = p == null ? new List<ModEntry>() : p.Mods.Where(x => !x.Parts.All(q => q.Id.StartsWith("SMAPI.", StringComparison.OrdinalIgnoreCase))).ToList();
        copyAll.IsEnabled = all.Count > 0;
        if (all.Count == 0) return;
        foreach (Profile o in lib.Profiles) if (o != p) { Profile dst = o; Add(copyAll.Items, o.Name, () => CopyMods(p, dst, all)); }
        if (copyAll.Items.Count > 0) copyAll.Items.Add(new Separator());
        Add(copyAll.Items, L.T("Nuevo perfil..."), () => CopyToNew(p, all));
    }

    async void CopyToNew(Profile from, List<ModEntry> list)
    {
        string name = Ui.Prompt(W, L.T("Nuevo perfil"), L.T("Nombre del perfil:"), "", null) as string;
        if (name == null) return;
        Profile to = null;
        if (await Work(L.T("Creando perfil..."), () => to = lib.Create(name))) CopyMods(from, to, list);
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

    async void RemoveHere()
    {
        Profile p = Cur;
        List<ModEntry> list = SelMods;
        if (list.Count == 0) throw new UserException(L.T("Selecciona primero un mod de la lista."));
        if (!Ui.Ask(W, L.T("¿Quitar de este perfil? También se borra su configuración aquí; los demás perfiles no cambian.\n") + Names(list))) return;
        await Work(L.T("Quitando mod..."), () => { foreach (ModEntry x in list) p.Remove(x.Folder); });
        Reload();
    }

    async void RemoveEverywhere()
    {
        List<ModEntry> list = SelMods;
        if (list.Count == 0) throw new UserException(L.T("Selecciona primero un mod de la lista."));
        string detail = string.Join("\n", list.Take(12).Select(x => "- " + x.Title + " (" + string.Join(", ", lib.ProfilesWith(x).Select(p => p.Name)) + ")")) + (list.Count > 12 ? "\n... +" + (list.Count - 12) : "");
        if (!Ui.Ask(W, L.T("¿Eliminar permanentemente de todos los perfiles, con su configuración?\n") + detail + L.T("\n\nNo se puede deshacer."))) return;
        bool ok = await Work(L.T("Quitando mod..."), () => lib.RemoveEverywhere(list));
        Reload();
        if (ok) status.Text = L.T("Eliminado de todos los perfiles.");
    }

    // ---- arrastrar mods o partidas a otro perfil ----

    const string DragMods = "LauncherMods", DragSaves = "LauncherPartidas";

    static ListBoxItem ItemAt(object source)
    {
        DependencyObject o = source as DependencyObject;
        while (o != null && !(o is ListBoxItem))
        {
            if (o is System.Windows.Controls.Primitives.ButtonBase || o is System.Windows.Controls.Primitives.ScrollBar) return null; // casillas, botones y barras no arrastran
            o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o);
        }
        return o as ListBoxItem;
    }

    void Draggable(ListBox list, string format, Func<object> data)
    {
        Point start = new Point();
        ListBoxItem down = null;
        bool collapse = false;
        list.PreviewMouseLeftButtonDown += (s, e) =>
        {
            down = ItemAt(e.OriginalSource);
            start = e.GetPosition(list);
            // al pulsar sobre uno de varios seleccionados no se pierde la selección: puede empezar un arrastre
            collapse = down != null && down.IsSelected && list.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None;
            if (collapse) { down.Focus(); e.Handled = true; }
        };
        list.PreviewMouseLeftButtonUp += (s, e) =>
        {
            if (collapse && down != null) { list.SelectedItems.Clear(); down.IsSelected = true; }
            down = null;
            collapse = false;
        };
        list.PreviewMouseMove += (s, e) =>
        {
            if (down == null || e.LeftButton != MouseButtonState.Pressed || working) return;
            Vector d = e.GetPosition(list) - start;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            if (!down.IsSelected) { list.SelectedItems.Clear(); down.IsSelected = true; }
            down = null;
            collapse = false;
            DragDrop.DoDragDrop(list, new DataObject(format, data()), DragDropEffects.Copy);
        };
    }

    void DropTarget()
    {
        profiles.AllowDrop = true;
        ListBoxItem lit = null;
        Action off = () => { if (lit != null) { lit.ClearValue(Control.OpacityProperty); lit = null; } };
        Func<DragEventArgs, ListBoxItem> target = e => ItemAt(e.OriginalSource);
        profiles.DragOver += (s, e) =>
        {
            off();
            e.Handled = true;
            ListBoxItem i = target(e);
            Profile p = i == null ? null : i.Tag as Profile;
            bool ok = !working && i != null && (e.Data.GetDataPresent(DragSaves) ? i != profiles.SelectedItem
                : p != null && (e.Data.GetDataPresent(DragMods) ? p != Cur : e.Data.GetDataPresent(DataFormats.FileDrop)));
            e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
            if (ok) { lit = ItemAt(e.OriginalSource); lit.Opacity = 0.6; }
        };
        profiles.DragLeave += delegate { off(); };
        profiles.Drop += (s, e) =>
        {
            off();
            e.Handled = true;
            ListBoxItem i = target(e);
            Profile p = i == null ? null : i.Tag as Profile, from = Cur;
            if (working || i == null) return;
            List<ModEntry> m = e.Data.GetData(DragMods) as List<ModEntry>;
            List<SaveInfo> v = e.Data.GetData(DragSaves) as List<SaveInfo>;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            // después de que termine el arrastre: los diálogos no deben abrirse dentro de él
            W.Dispatcher.BeginInvoke(new Action(() => Try(() =>
            {
                if (v != null) { if (p != from) SendSaves(v, from, p, false); }
                else if (p == null) return;
                else if (m != null) { if (p != from) CopyMods(from, p, m); }
                else if (files != null) DropFiles(p, files);
            })));
        };
    }

    async void DropFiles(Profile p, string[] files) { await AddTo(p, files); }

    // ---- partidas ----

    List<SaveInfo> SelSaves { get { return saves.SelectedItems.OfType<ListBoxItem>().Select(i => i.Tag as SaveInfo).Where(s => s != null).ToList(); } }

    void SaveMenu(ItemCollection m)
    {
        Profile p = Cur;
        List<SaveInfo> sel = SelSaves;
        if (sel.Count > 0)
        {
            SaveInfo one = sel.Count == 1 ? sel[0] : null;
            if (one != null) Add(m, L.T("Abrir carpeta"), () => Open(one.Dir));
            MenuItem copy = Add(m, N(L.T("Copiar a"), sel.Count), null), move = Add(m, N(L.T("Mover a"), sel.Count), null);
            foreach (Profile o in lib.Profiles)
                if (o != p) { Profile d = o; Add(copy.Items, o.Name, () => SendSaves(sel, p, d, false)); Add(move.Items, o.Name, () => SendSaves(sel, p, d, true)); }
            if (p != null)
            {
                if (copy.Items.Count > 0) { copy.Items.Add(new Separator()); move.Items.Add(new Separator()); }
                Add(copy.Items, L.T("Sin mods"), () => SendSaves(sel, p, null, false));
                Add(move.Items, L.T("Sin mods"), () => SendSaves(sel, p, null, true));
            }
            copy.IsEnabled = move.IsEnabled = copy.Items.Count > 0;
            if (one != null && p == null) Add(m, L.T("Exportar (.zip)..."), () => ExportSave(one));
            if (one != null && p != null)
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
        if (p != null) Add(m, L.T("Crear copia de seguridad ahora"), BackupNow, saves.Items.Count > 0);
        if (sel.Count == 0) Add(m, L.T("Abrir carpeta"), () => Open(Library.SavesOf(p)));
        if (p != null) Add(m, L.T("Ver copias de seguridad"), () => Open(p.BackupsDir));
    }

    static string Names(List<SaveInfo> l) { return string.Join(", ", l.Select(s => s.Name)); }

    // Pasa partidas de un perfil (o del juego sin mods, from == null) a otro. Si vienen de un perfil con mods, ofrece vanillizarlas.
    async void SendSaves(List<SaveInfo> list, Profile from, Profile to, bool move)
    {
        if (from == to) return;
        string name = to == null ? L.T("Sin mods") : to.Name;
        int mode = 0; // 0 tal cual (viene del juego sin mods), 1 smart, 2 vanilla
        if (from != null)
        {
            int r = Ui.Choose(W, L.T("¿Cómo pasar ") + Names(list) + L.T(" a \"") + name + "\"?\n\n"
                + (to == null
                    ? L.T("Smart y Vanilla: se quita de la copia todo lo que añadieron los mods (objetos, cultivos, árboles, edificios, animales y lugares). El juego original no los tiene.")
                    : L.T("Smart: se quita solo lo de los mods que \"") + name + L.T("\" no tiene activos; lo de los que sí tiene se conserva.\nVanilla: se quita todo lo de mods."))
                + L.T("\n\nLa partida original no cambia."), "Smart", "Vanilla", L.T("Cancelar"));
            if (r < 0) return;
            mode = r + 1;
        }
        bool clean = mode > 0;
        if (move && !Ui.Ask(W, L.T("¿Mover a ") + "\"" + name + "\"?\n" + Names(list) + (clean ? L.T("\n\nLa original no se borra: se aparta en\n") + System.IO.Path.Combine(Library.SavesRoot, "_eliminados") : ""))) return;
        int removed = 0; bool farm = false;
        bool ok = await Work(move ? L.T("Moviendo partida...") : L.T("Copiando partida..."), () =>
        {
            foreach (SaveInfo s in list)
            {
                SaveCleaner c = lib.TransferSave(s, from, to, move, mode);
                if (c != null) { removed += c.Removed; farm |= c.FarmReset; }
            }
        });
        Reload();
        if (ok) status.Text = (move ? L.T("Movida a ") : L.T("Copiado a ")) + name + "." + (clean ? L.T(" Vanillizada: se quitaron ") + removed + L.T(" cosas de mods.") + (farm ? L.T(" El tipo de granja era de un mod: vuelve a la granja normal.") : "") : "");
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

    async void Use(Profile p)
    {
        bool ok = await Work(L.T("Cambiando de perfil..."), () => lib.Activate(p));
        Reload();
        if (ok) status.Text = L.T("En uso: ") + p.Name + ". " + lib.ActiveMods;
    }

    void ProfileMenu(ItemCollection m)
    {
        Profile p = Cur;
        Add(m, L.T("Jugar"), Play);
        if (p == null) { Add(m, L.T("Abrir carpeta de partidas"), () => Open(Library.VanillaSaves)); return; }
        Sep(m);
        Add(m, L.T("Usar este perfil"), () => Use(p), !p.IsActive);
        Sep(m);
        Add(m, L.T("Renombrar"), Rename);
        Add(m, L.T("Duplicar"), Duplicate);
        Add(m, L.T("Copiar código (lista de mods)"), ShareCode);
        Add(m, L.T("Exportar con los mods (.zip)..."), Export);
        Sep(m);
        Add(m, L.T("Abrir carpeta de mods"), () => Open(p.ModsDir));
        Add(m, L.T("Abrir carpeta de partidas"), () => Open(p.SavesDir));
        Sep(m);
        Add(m, L.T("Eliminar"), Delete);
    }
}
