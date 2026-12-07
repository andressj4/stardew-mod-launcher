// Ventanas del launcher y del instalador (WPF).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using WF = System.Windows.Forms;

static class Ui
{
    public static Window Load(string res)
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(res))
        using (StreamReader r = new StreamReader(s))
        {
            Window w = (Window)XamlReader.Parse(L.Xaml(r.ReadToEnd()));
            w.Icon = Icon();
            return w;
        }
    }

    public static ImageSource Icon()
    {
        using (Stream s = Res.Open("icono.ico"))
            return System.Windows.Media.Imaging.BitmapFrame.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
    }

    public static T Find<T>(Window w, string name) where T : class { return (T)w.FindName(name); }

    public static void Error(Window w, Exception ex)
    {
        Exception e = ex is AggregateException ? ex.InnerException : ex;
        MessageBox.Show(w, Fs.Short(e.Message), w.Title, MessageBoxButton.OK, e is UserException ? MessageBoxImage.Warning : MessageBoxImage.Error);
    }

    public static bool Ask(Window w, string text)
    {
        return MessageBox.Show(w, text, w.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    public static TextBlock Text(string s, double size, Color color, bool bold)
    {
        return new TextBlock { Text = s, FontSize = size, Foreground = new SolidColorBrush(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, Padding = new Thickness(0, 0, 0, 2) };
    }

    // Diálogo con una caja de texto o una lista; devuelve null si se cancela.
    public static object Prompt(Window owner, string title, string label, string initial, IEnumerable<object> items)
    {
        Window d = new Window
        {
            Title = title, Owner = owner, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = owner.FontFamily, FontSize = 14, Background = owner.Background, Icon = owner.Icon
        };
        StackPanel p = new StackPanel { Margin = new Thickness(20) };
        p.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });
        TextBox box = null; ListBox list = null;
        if (items == null) { box = new TextBox { Text = initial, Padding = new Thickness(6, 5, 6, 5) }; box.SelectAll(); p.Children.Add(box); }
        else { list = new ListBox { Height = 220, ItemsSource = items, SelectedIndex = 0 }; p.Children.Add(list); }
        Button ok = new Button { Content = L.T("Aceptar"), IsDefault = true, Padding = new Thickness(20, 6, 20, 6), Margin = new Thickness(0, 0, 8, 0) };
        Button no = new Button { Content = L.T("Cancelar"), IsCancel = true, Padding = new Thickness(16, 6, 16, 6) };
        ok.Click += delegate { d.DialogResult = true; };
        StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        row.Children.Add(ok); row.Children.Add(no);
        p.Children.Add(row);
        d.Content = p;
        d.Loaded += delegate { if (box != null) box.Focus(); else list.Focus(); };
        if (d.ShowDialog() != true) return null;
        return box != null ? box.Text : list.SelectedItem;
    }

    // Pregunta con botones propios. Devuelve el índice del pulsado, o -1 si se cierra o cancela (el último es "Cancelar").
    public static int Choose(Window owner, string text, params string[] buttons)
    {
        Window d = new Window
        {
            Title = owner.Title, Owner = owner, Width = 480, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = owner.FontFamily, FontSize = 14, Background = owner.Background, Icon = owner.Icon
        };
        StackPanel p = new StackPanel { Margin = new Thickness(20) };
        p.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 21 });
        StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        int chosen = -1;
        for (int i = 0; i < buttons.Length; i++)
        {
            int n = i;
            bool cancel = i == buttons.Length - 1;
            Button b = new Button { Content = buttons[i], IsDefault = i == 0, IsCancel = cancel, Padding = new Thickness(18, 6, 18, 6), Margin = new Thickness(8, 0, 0, 0) };
            b.Click += delegate { chosen = cancel ? -1 : n; d.Close(); };
            row.Children.Add(b);
        }
        p.Children.Add(row);
        d.Content = p;
        d.ShowDialog();
        return chosen;
    }
}

partial class LauncherUi
{
    readonly Library lib;
    public readonly Window W;
    readonly ListBox profiles, mods, saves;
    readonly TextBlock title, sub, vanilla, status, busyText, noSaves, noMods;
    readonly TabControl tabs;
    readonly TabItem modsTab, savesTab, vanillaTab, setupTab;
    readonly TextBlock gameText, smapiText, steamText;
    readonly Button smapiBtn, steamOn, steamOff, share;
    readonly string steamOver;
    readonly Border pendingBox;
    readonly TextBlock pendingText;
    readonly StackPanel pendingList;
    readonly Button guide;
    BrowserWindow browser;
    Profile browserProfile; // perfil al que van las descargas del navegador
    readonly Queue<KeyValuePair<string, string>> arrived = new Queue<KeyValuePair<string, string>>();
    readonly bool fromSteam;
    bool installing;
    string guided; // perfil cuya descarga guiada está en marcha
    readonly Border busy;
    readonly Button play, dup, ren, del, backupsBtn;
    readonly Border offer;
    readonly TextBlock offerText;
    readonly List<string> offers = new List<string>(); // descargas detectadas, pendientes de respuesta
    Dictionary<string, Nexus.Update> updates = new Dictionary<string, Nexus.Update>();
    string updatesFor; // perfil al que corresponden
    DownloadWatcher watcher;
    bool loading, working;

    Release release;
    readonly string[] args;
    readonly Border updateBox;
    readonly CheckBox closeBox, hideBox;
    readonly TextBlock updateText, versionText, storeText;

    // Cambia entre español e inglés rehaciendo la ventana.
    void SwitchLanguage()
    {
        if (working) return;
        L.Set(L.En ? "es" : "en");
        lib.Setting("idioma", L.En ? "en" : "es");
        LauncherUi ui = new LauncherUi(lib, steamOver, fromSteam, args, Cur == null ? "vanilla" : Cur.Id);
        ui.W.WindowStartupLocation = WindowStartupLocation.Manual;
        ui.W.Left = W.Left; ui.W.Top = W.Top; ui.W.Width = W.ActualWidth; ui.W.Height = W.ActualHeight;
        if (updateBox.IsVisible) { ui.release = release; ui.ShowRelease(); }
        Application.Current.MainWindow = ui.W;
        if (browser != null && !browser.Closed) browser.Close();
        ui.W.Show();
        W.Close();
    }

    // select: perfil a mostrar cuando la ventana se rehace; null al arrancar
    public LauncherUi(Library lib, string steamOver, bool fromSteam, string[] args, string select = null)
    {
        this.args = args;
        this.fromSteam = fromSteam;
        this.lib = lib;
        this.steamOver = steamOver;
        W = Ui.Load("ui.xaml");
        profiles = Ui.Find<ListBox>(W, "ProfileList"); mods = Ui.Find<ListBox>(W, "ModList"); saves = Ui.Find<ListBox>(W, "SaveList");
        title = Ui.Find<TextBlock>(W, "TitleText"); sub = Ui.Find<TextBlock>(W, "SubText"); vanilla = Ui.Find<TextBlock>(W, "VanillaText");
        status = Ui.Find<TextBlock>(W, "Status"); busyText = Ui.Find<TextBlock>(W, "BusyText"); noSaves = Ui.Find<TextBlock>(W, "NoSaves"); noMods = Ui.Find<TextBlock>(W, "NoMods");
        tabs = Ui.Find<TabControl>(W, "Tabs"); busy = Ui.Find<Border>(W, "Busy");
        play = Btn("PlayBtn", Play); dup = Btn("DupBtn", Duplicate); ren = Btn("RenBtn", Rename); del = Btn("DelBtn", Delete);
        closeBox = Ui.Find<CheckBox>(W, "CloseBox");
        closeBox.IsChecked = lib.Setting("cerrar") == "1";
        RoutedEventHandler closing = delegate { try { lib.Setting("cerrar", closeBox.IsChecked == true ? "1" : ""); } catch (Exception ex) { Ui.Error(W, ex); } };
        closeBox.Checked += closing;
        closeBox.Unchecked += closing;
        // si no se cierra: ocultarlo o (por defecto) minimizarlo mientras se juega
        hideBox = Ui.Find<CheckBox>(W, "HideBox");
        hideBox.IsChecked = lib.Setting("ocultar") == "1";
        RoutedEventHandler hiding = delegate { try { lib.Setting("ocultar", hideBox.IsChecked == true ? "1" : ""); } catch (Exception ex) { Ui.Error(W, ex); } };
        hideBox.Checked += hiding;
        hideBox.Unchecked += hiding;
        // son excluyentes: marcar una bloquea la otra
        hideBox.IsEnabled = closeBox.IsChecked != true;
        closeBox.IsEnabled = hideBox.IsChecked != true;
        closeBox.Checked += delegate { hideBox.IsEnabled = false; };
        closeBox.Unchecked += delegate { hideBox.IsEnabled = true; };
        hideBox.Checked += delegate { closeBox.IsEnabled = false; };
        hideBox.Unchecked += delegate { closeBox.IsEnabled = true; };
        Btn("LangBtn", SwitchLanguage).Content = L.En ? "Español" : "English"; // el idioma al que se cambia
        Btn("NewBtn", New); share = Btn("ShareBtn", () => { });
        share.Click += delegate { share.ContextMenu.PlacementTarget = share; share.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top; share.ContextMenu.IsOpen = true; };
        Item("ShareCode", ShareCode); Btn("UseCodeBtn", UseCode); Btn("ImportZipBtn", PickProfileZip);
        pendingBox = Ui.Find<Border>(W, "PendingBox"); pendingText = Ui.Find<TextBlock>(W, "PendingText"); pendingList = Ui.Find<StackPanel>(W, "PendingList");
        guide = Btn("GuideBtn", Guide); Btn("ForgetBtn", Forget);
        modsTab = Ui.Find<TabItem>(W, "ModsTab"); savesTab = Ui.Find<TabItem>(W, "SavesTab"); vanillaTab = Ui.Find<TabItem>(W, "VanillaTab"); setupTab = Ui.Find<TabItem>(W, "SetupTab");
        gameText = Ui.Find<TextBlock>(W, "GameText"); smapiText = Ui.Find<TextBlock>(W, "SmapiText"); steamText = Ui.Find<TextBlock>(W, "SteamText");
        storeText = Ui.Find<TextBlock>(W, "StoreText"); Btn("StoreBtn", PickStore); Btn("StoreOpenBtn", () => Open(lib.Root));
        Btn("GameBtn", PickGame); smapiBtn = Btn("SmapiBtn", InstallSmapi); Btn("SmapiWebBtn", () => Nexus.Open("https://smapi.io"));
        steamOn = Btn("SteamOnBtn", () => ConfigureSteam(true)); steamOff = Btn("SteamOffBtn", () => ConfigureSteam(false)); Btn("SteamCopyBtn", CopyParam);
        tabs.SelectionChanged += (s, e) => { if (e.Source == tabs && setupTab.IsSelected) ShowSetup(); };
        Item("GameModsItem", GameMods);
        Btn("AddZipBtn", AddZip); Btn("NexusBtn", BrowseNexus); Btn("UpdatesBtn", CheckUpdates);
        offer = Ui.Find<Border>(W, "Offer"); offerText = Ui.Find<TextBlock>(W, "OfferText");
        Btn("OfferYes", AcceptOffer); Btn("OfferNo", () => { offers.RemoveAt(0); ShowOffer(); });
        Button more = Btn("MoreBtn", () => { });
        copyAll = Ui.Find<MenuItem>(W, "CopyAllItem");
        more.Click += delegate { FillCopyAll(); more.ContextMenu.PlacementTarget = more; more.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; more.ContextMenu.IsOpen = true; };
        Item("PageItem", OpenPage); Item("SetPageItem", SetPage); Item("RemoveBtn", RemoveHere); Item("AddDirBtn", AddDir); Item("ExportBtn", Export); Item("OpenModsBtn", () => Open(Cur.ModsDir));
        Btn("OpenSavesBtn", () => Open(Library.SavesOf(Cur))); backupsBtn = Btn("BackupsBtn", () => Open(Cur.BackupsDir));
        Btn("ImportBtn", Import);
        updateBox = Ui.Find<Border>(W, "UpdateBox"); updateText = Ui.Find<TextBlock>(W, "UpdateText"); versionText = Ui.Find<TextBlock>(W, "VersionText");
        Btn("UpdateNo", () => updateBox.Visibility = Visibility.Collapsed); Btn("UpdateYes", InstallUpdate); Btn("UpdateNotes", () => Nexus.Open(release.Page));
        Btn("UpdateCheckBtn", () => CheckLauncher(true)).IsEnabled = Updater.Repo != "";
        versionText.Text = L.T("Versión ") + Updater.Current + "." + (Updater.Repo != "" ? L.T(" Al abrirse comprueba si hay una nueva en github.com/") + Updater.Repo + "." : "");
        vanilla.Text = L.T("Abre Stardew Valley original, sin SMAPI ni mods, con tus partidas de siempre.\n\nLas partidas de los perfiles con mods se guardan aparte. En la pestaña Partidas puedes ver las del juego original y, con clic derecho, pasarlas a un perfil o traer aquí las de un perfil.");
        profiles.SelectionChanged += delegate { if (!loading) ShowProfile(); };
        W.DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && !working ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        W.Drop += (s, e) => { string[] f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null && !working) AddPaths(f); };
        W.Closing += (s, e) => { if (working) e.Cancel = true; };
        try
        {
            string dl = DownloadWatcher.Folder();
            if (dl != null && Directory.Exists(dl))
                watcher = new DownloadWatcher(dl, f => W.Dispatcher.BeginInvoke(new Action(() => Downloaded(f))));
        }
        catch { } // sin vigilancia se puede añadir el archivo a mano
        W.Closed += delegate { if (watcher != null) watcher.Dispose(); };
        SetupMenus();
        ShowProfiles(select ?? lib.Setting("perfil"));
        ShowSetup();
        if (select == null) W.Loaded += delegate { FirstRun(); CheckLauncher(false); };
    }

    // ---- arranque: mods ya instalados, SMAPI ----

    // ---- versión nueva del launcher ----

    async void CheckLauncher(bool asked)
    {
        Release r = null;
        Exception error = null;
        try { r = await Task.Run(() => Updater.Check()); } catch (Exception ex) { error = ex; }
        if (r != null)
        {
            release = r;
            ShowRelease();
        }
        // al abrir no se molesta si no hay conexión
        if (asked) status.Text = r != null ? "" : error != null ? L.T("No se pudo comprobar: ") + error.Message : L.T("Tienes la última versión del launcher.");
    }

    void ShowRelease()
    {
        updateText.Text = L.T("Hay una versión nueva del launcher: ") + release.Version + L.T(" (tienes la ") + Updater.Current + ").";
        updateBox.Visibility = Visibility.Visible;
    }

    async void InstallUpdate()
    {
        if (!await Work(L.T("Descargando versión ") + release.Version + "...", () => Updater.Install(release, p => W.Dispatcher.BeginInvoke(new Action(() => busyText.Text = L.T("Descargando versión ") + release.Version + "... " + p + " %"))))) return;
        Updater.Restart(args);
        W.Close();
    }

    async void FirstRun()
    {
        try
        {
            if (lib.Profiles.Count == 0 && lib.Setting("preguntado") == "")
            {
                int n = await Task.Run(() => lib.GameModCount());
                lib.Setting("preguntado", "1");
                if (n > 0 && Ui.Ask(W, L.T("Tienes ") + n + L.T(" mods en la carpeta del juego.\n¿Crear un perfil con ellos? Se copian; los originales no cambian."))) await BringGameMods();
            }
            if (Smapi.Installed(lib.Game) == null) { setupTab.IsSelected = true; ShowSetup(); }
        }
        catch (Exception ex) { Ui.Error(W, ex); }
    }

    void Progress(int p) { W.Dispatcher.BeginInvoke(new Action(() => busyText.Text = L.T("Instalando perfil... ") + p + " %")); }

    async Task BringGameMods()
    {
        Profile p = null;
        if (await Work(L.T("Copiando mods del juego..."), () => p = lib.ImportGameMods(L.T("Mis mods"), delegate { }))) ShowProfiles(p.Id);
    }

    async void GameMods()
    {
        if (lib.GameModCount() == 0) throw new UserException(L.T("No hay mods en la carpeta Mods del juego."));
        await BringGameMods();
    }

    // ---- SMAPI y Steam ----

    void ShowSetup()
    {
        Version v = Smapi.Installed(lib.Game);
        bool game = SteamLocator.IsGameDir(lib.Game);
        storeText.Text = lib.Root + (lib.CustomStore ? "" : L.T(" (junto al launcher)"));
        gameText.Text = game ? lib.Game : L.T("No se encontró Stardew Valley en Steam. Elige la carpeta donde está \"Stardew Valley.exe\".");
        smapiText.Text = !game ? L.T("Primero hay que indicar dónde está el juego.")
            : v == null ? L.T("No está instalado. Casi todos los mods lo necesitan. Se instalará la versión ") + Smapi.Bundled + L.T(" (incluida en el launcher).")
            : L.T("Instalada la versión ") + v + "." + (v < Smapi.Bundled ? L.T(" El launcher incluye la ") + Smapi.Bundled + "." : "");
        smapiBtn.IsEnabled = game && !(v != null && v > Smapi.Bundled);
        smapiBtn.Content = v == null ? L.T("Instalar SMAPI") : v < Smapi.Bundled ? L.T("Actualizar SMAPI") : L.T("Reinstalar");
        setupTab.Header = game && v != null ? L.T("SMAPI y Steam") : L.T("⚠ SMAPI y Steam");
        try
        {
            SteamConfig c = SteamConfig.Find(steamOver);
            string o = c == null ? null : c.Options;
            bool mine = o == lib.SteamParam;
            steamText.Text = o == null ? L.T("No se encontró la configuración de Steam. Usa \"Copiar parámetro\".")
                : mine ? L.T("Listo: al pulsar Jugar en Steam se abre este launcher.")
                : IsLauncher(o) ? L.T("Steam abre un launcher en otra ubicación. Vuelve a configurarlo para usar este.")
                : (o == "" ? L.T("Ahora Steam abre el juego original.") : L.T("Ahora Steam usa: ") + o) + L.T("\nAl configurarlo, Jugar en Steam abrirá este launcher. También puedes jugar siempre desde aquí.");
            steamOn.IsEnabled = o != null && !mine;
            steamOff.IsEnabled = o != null && (mine || IsLauncher(o));
        }
        catch (Exception ex) { steamText.Text = Fs.Short(ex.Message); steamOn.IsEnabled = steamOff.IsEnabled = false; }
    }

    static bool IsLauncher(string o) { return System.Text.RegularExpressions.Regex.IsMatch(o, "\\\\Launcher[^\\\\\"]*\\.exe\" %command%$", System.Text.RegularExpressions.RegexOptions.IgnoreCase); }

    async void PickStore()
    {
        string chosen;
        using (WF.FolderBrowserDialog d = new WF.FolderBrowserDialog { Description = L.T("Elige dónde guardar los mods y perfiles. Para volver a lo normal, elige la carpeta del launcher."), ShowNewFolderButton = true, SelectedPath = lib.Root })
        {
            if (d.ShowDialog() != WF.DialogResult.OK) return;
            chosen = d.SelectedPath;
        }
        string target = lib.StoreTarget(chosen);
        lib.CheckStore(target);
        if (browser != null && !browser.Closed) browser.Close();
        if (Library.HasStore(target))
        {
            if (!Ui.Ask(W, L.T("Esa carpeta ya tiene mods y perfiles del launcher:\n") + target + L.T("\n\n¿Usarlos? Los actuales se quedan donde están, sin borrar:\n") + lib.Root)) return;
            if (!await Work(L.T("Cambiando de carpeta..."), () => lib.UseStore(target))) return;
        }
        else
        {
            if (!Ui.Ask(W, L.T("Se moverán los mods y perfiles a:\n") + target + L.T("\n\nTus partidas no se mueven. ¿Continuar?"))) return;
            if (!await Work(L.T("Moviendo mods y perfiles..."), () => lib.MoveStore(target, x => W.Dispatcher.BeginInvoke(new Action(() => busyText.Text = L.T("Moviendo mods y perfiles...") + " " + x + " %"))))) { lib.Load(); Reload(); ShowSetup(); return; }
        }
        Reload();
        ShowSetup();
        status.Text = L.T("Ahora los mods y perfiles están en ") + lib.Root;
    }

    void PickGame()
    {
        using (WF.FolderBrowserDialog d = new WF.FolderBrowserDialog { Description = L.T("Elige la carpeta de Stardew Valley (la que contiene \"Stardew Valley.exe\")"), ShowNewFolderButton = false, SelectedPath = lib.Game ?? "" })
        {
            if (d.ShowDialog() != WF.DialogResult.OK) return;
            if (!SteamLocator.IsGameDir(d.SelectedPath)) throw new UserException(L.T("Esa carpeta no contiene Stardew Valley."));
            lib.Game = d.SelectedPath.TrimEnd('\\');
            lib.Setting("juego", lib.Game);
            ShowSetup();
        }
    }

    async void InstallSmapi()
    {
        if (await Work(L.T("Instalando SMAPI..."), () => new Smapi(lib.Game).InstallElevating())) status.Text = "SMAPI " + Smapi.Installed(lib.Game) + L.T(" instalado.");
        ShowSetup();
    }

    void CopyParam()
    {
        Clipboard.SetText(lib.SteamParam);
        status.Text = L.T("Copiado. Pégalo en Steam: Propiedades del juego > General > Parámetros de lanzamiento.");
    }

    async void ConfigureSteam(bool on)
    {
        SteamConfig c = SteamConfig.Find(steamOver);
        if (c == null) throw new UserException(L.T("No se encontró la configuración de Steam."));
        if (lib.Game != null && Library.IsRunning(lib.Game)) throw new UserException(L.T("Cierra Stardew Valley primero."));
        string cur = c.Options, neu = on ? lib.SteamParam : lib.Setting("steam_anterior");
        bool running = SteamConfig.Running && steamOver == null;
        string msg = (on ? L.T("Al pulsar Jugar en Steam se abrirá este launcher.") : L.T("Steam volverá a ") + (neu == "" ? L.T("abrir el juego original.") : L.T("usar:\n") + neu))
            + (on && cur != "" && !IsLauncher(cur) ? L.T("\n\nAhora Steam usa:\n") + cur + L.T("\nSe guardará para poder restaurarlo.") : "")
            + (running ? L.T("\n\nSteam se cerrará y se volverá a abrir. Termina antes las descargas y los juegos abiertos.") : "");
        if (!Ui.Ask(W, msg + L.T("\n\n¿Continuar?"))) return;
        bool ok = await Work(L.T("Configurando Steam..."), () =>
        {
            if (running) c.Shutdown();
            try
            {
                cur = c.Options; // Steam pudo reescribirlo al cerrarse
                if (on && !IsLauncher(cur)) lib.Setting("steam_anterior", cur);
                c.Write(neu);
            }
            finally { if (running) c.Start(); }
        });
        ShowSetup();
        if (ok) status.Text = on ? L.T("Steam configurado.") : L.T("Steam restaurado.");
    }

    Profile Cur { get { ListBoxItem i = profiles.SelectedItem as ListBoxItem; return i == null ? null : i.Tag as Profile; } }

    Button Btn(string name, Action a)
    {
        Button b = Ui.Find<Button>(W, name);
        b.Click += delegate { try { a(); } catch (Exception ex) { Ui.Error(W, ex); } };
        return b;
    }

    void Item(string name, Action a)
    {
        Ui.Find<MenuItem>(W, name).Click += delegate { try { a(); } catch (Exception ex) { Ui.Error(W, ex); } };
    }

    // ---- Nexus Mods ----

    // Página en el navegador integrado; si este Windows no tiene WebView2, en el navegador normal.
    void Browse(string url)
    {
        browserProfile = Cur;
        if (!BrowserWindow.Available())
        {
            Nexus.Open(url);
            return;
        }
        if (browser == null || browser.Closed)
            browser = new BrowserWindow(W, Path.Combine(lib.Root, "descargas"), fromSteam, (f, id) => W.Dispatcher.BeginInvoke(new Action(() => { arrived.Enqueue(new KeyValuePair<string, string>(f, id)); Arrived(); })), Saw);
        browser.Go(url);
    }

    // nombre y versión leídos de la página abierta
    void Saw(PageInfo i)
    {
        lib.SawPage(i);
        if (Cur == null || !pendingBox.IsVisible) return;
        ShowPending(Cur);
        Pending next = guided == Cur.Id ? lib.PendingOf(Cur).FirstOrDefault(x => !x.Newer && x.Item.NexusId != "") : null;
        if (next != null && next.Item.NexusId == i.Id) TellNext(next, lib.PendingOf(Cur).Count(x => !x.Newer && x.Item.NexusId != ""));
    }

    // Tras instalar: activa (o copia de otro perfil) lo que el mod necesite; lo demás, ofrece descargarlo.
    // Devuelve true si abrió otra página.
    async Task<bool> Needs(Profile p)
    {
        Dictionary<string, ModSource> miss = lib.Missing(p);
        List<ModSource> can = miss.Values.Where(m => m != null).GroupBy(m => m.Mod).Select(g => g.First()).ToList();
        List<string> cannot = miss.Where(x => x.Value == null).Select(x => x.Key).ToList();
        if (can.Count > 0)
        {
            await Work(L.T("Activando mods necesarios..."), () => { foreach (ModSource m in can) lib.Bring(p, m); });
            Reload();
            Tell(L.T("También se activó lo que necesita: ") + string.Join(", ", can.Select(m => m.Mod.Title)) + ".");
        }
        if (cannot.Count == 0) return false;
        List<Nexus.Update> info = new List<Nexus.Update>();
        if (!await Work(L.T("Buscando lo que necesita..."), () => info = lib.Lookup(cannot))) return false;
        Nexus.Update first = info.FirstOrDefault(x => !string.IsNullOrEmpty(x.NexusId));
        string names = string.Join(", ", cannot.Select(id => info.Where(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(x.Name)).Select(x => x.Name).FirstOrDefault() ?? id));
        if (first == null) { Tell(L.T("Para funcionar también necesita: ") + names + "."); return false; }
        if (!Ui.Ask(W, L.T("Para funcionar también necesita: ") + names + L.T(".\n\n¿Descargar ahora ") + (first.Name == "" ? first.Id : first.Name) + "?")) return false;
        Browse(Nexus.Page(first.NexusId));
        return true;
    }

    // mensaje en la ventana principal y en el navegador, si está abierto
    void Tell(string s)
    {
        status.Text = s;
        if (browser != null && !browser.Closed) browser.Say(s);
    }

    // mods que le faltan al perfil y se pueden bajar de Nexus
    int Downloadable(Profile p) { return p == null ? 0 : lib.PendingOf(p).Count(x => !x.Newer && x.Item.NexusId != ""); }

    // instala, una a una, las descargas del navegador integrado
    async void Arrived()
    {
        if (installing) return;
        installing = true;
        try
        {
            while (arrived.Count > 0)
            {
                while (working) await Task.Delay(200);
                KeyValuePair<string, string> item = arrived.Dequeue();
                string f = item.Key;
                Profile p = (browserProfile == null ? null : lib.Profiles.FirstOrDefault(x => x.Id == browserProfile.Id)) ?? Cur;
                int before = Downloadable(p);
                bool opened = false;
                List<string> added = await AddTo(p, new[] { f }, item.Value);
                if (added.Count > 0 && status.Text.StartsWith(L.T("Añadido"))) Tell(status.Text + L.T(" Puedes seguir buscando."));
                if (added.Count > 0 && p != null && guided == null) opened = await Needs(p);
                if (added.Count == 0) Tell(L.T("No se pudo instalar ") + Path.GetFileName(f) + L.T(": no parece un mod de SMAPI."));
                try { File.Delete(f); } catch { }
                // era el último que faltaba: ya no hace falta el navegador
                if (before > 0 && !opened && arrived.Count == 0 && Downloadable(p) == 0 && browser != null && !browser.Closed && !browser.Downloading)
                {
                    browser.Close();
                    W.Activate();
                    status.Text = L.T("Listo: ya tienes todos los mods del perfil.");
                }
            }
        }
        finally { installing = false; }
    }

    void BrowseNexus()
    {
        Browse(Nexus.Home);
        status.Text = L.T("En la página del mod elige Files > Manual download.");
    }

    void OpenPage()
    {
        ListBoxItem i = mods.SelectedItem as ListBoxItem;
        if (i == null) throw new UserException(L.T("Selecciona primero un mod de la lista."));
        string url = Nexus.PageOf((ModEntry)i.Tag);
        if (url == null) throw new UserException(L.T("Este mod no indica su página de Nexus. Puedes añadirla en Más > Indicar la página."));
        Browse(url);
    }

    void SetPage()
    {
        ListBoxItem i = mods.SelectedItem as ListBoxItem;
        if (i == null) throw new UserException(L.T("Selecciona primero un mod de la lista."));
        ModEntry m = (ModEntry)i.Tag;
        string s = Ui.Prompt(W, L.T("Página de Nexus"), L.T("Dirección de \"") + m.Title + L.T("\" en Nexus:"), Nexus.PageOf(m) ?? "", null) as string;
        if (s == null) return;
        lib.SetPage(m, s);
        status.Text = L.T("Página guardada. Se usará al compartir el código.");
    }

    async void CheckUpdates()
    {
        Profile p = Cur;
        Dictionary<string, Nexus.Update> u = null;
        if (!await Work(L.T("Buscando actualizaciones..."), () => u = lib.CheckUpdates(p))) return;
        updates = u;
        updatesFor = p.Id;
        if (Cur != p) return;
        ShowProfile();
        status.Text = u.Count == 0 ? L.T("Todos los mods están al día.") : L.T("Hay ") + u.Count + (u.Count == 1 ? L.T(" actualización") : L.T(" actualizaciones")) + L.T(". Pulsa el aviso del mod para abrir su página.");
    }

    // Si la descarga trae un mod que le falta a este perfil se añade sola; si no, se ofrece.
    async void Downloaded(string f)
    {
        Profile p = Cur;
        List<Pending> need = p == null ? new List<Pending>() : lib.PendingOf(p).Where(x => !x.Newer).ToList();
        if (need.Count > 0)
        {
            List<Manifest> inside = await Task.Run(() => Archive.Manifests(f));
            if (!working && Cur == p && Library.Covers(inside, Archive.NexusId(f), need)) { AddPaths(new[] { f }); return; }
        }
        if (!offers.Contains(f)) offers.Add(f);
        ShowOffer();
    }

    // ---- códigos ----

    async void ShareCode()
    {
        Profile p = Cur;
        string code = null;
        ShareNotes n = new ShareNotes();
        ShareDraft d = null;
        if (!await Work(L.T("Comprobando versiones..."), () => d = lib.Draft(p))) return;
        // las que smapi.io no conoce se miran en su página de Nexus
        if (d.Unknown.Count > 0 && BrowserWindow.Available())
        {
            working = true;
            busyText.Text = L.T("Comprobando versiones en Nexus...");
            busy.Visibility = Visibility.Visible;
            try { await BrowserWindow.Peek(d.Unknown.Take(8).ToList(), fromSteam, lib.SawPage); }
            finally { working = false; busy.Visibility = Visibility.Collapsed; }
        }
        if (!await Work(L.T("Creando código..."), () => code = lib.MakeCode(p, d, n))) return;
        Clipboard.SetText(code);
        MessageBox.Show(W, L.T("Código copiado:\n\n") + code + L.T("\n\nPégalo en el chat con tus amigos; en su launcher: \"Usar un código\".")
            + (d.Offline ? L.T("\n\nSin conexión: no se pudieron comprobar todas las versiones.") : "") + (n.Fixed.Count > 0 ? L.T("\n\nVan con versión concreta (el resto, la última):\n") + string.Join("\n", n.Fixed) : "")
            + (n.NoPage.Count > 0 ? L.T("\n\nNo se conoce la página de estos mods; indícala en Más > Indicar la página, o pásales el archivo:\n") + string.Join("\n", n.NoPage) : ""), W.Title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    async void UseCode()
    {
        string clip = "";
        try { clip = Clipboard.GetText(); } catch { }
        string s = Ui.Prompt(W, L.T("Usar un código"), L.T("Pega el código del perfil:"), ProfileCode.Looks(clip) ? clip.Trim() : "", null) as string;
        if (s == null) return;
        ProfileCode c = ProfileCode.Decode(s);
        if (!await Work(L.T("Leyendo código..."), () => lib.Describe(c))) return;
        Profile old = lib.Profiles.FirstOrDefault(x => Library.SameId(x.PackageId, c.Id));
        if (!Ui.Ask(W, (old == null ? L.T("Perfil \"") + c.Name + L.T("\" con ") + c.Items.Count + L.T(" mods:") : L.T("Se pondrá al día el perfil \"") + old.Name + L.T("\" con estos ") + c.Items.Count + L.T(" mods (los demás se desactivan; tus partidas no cambian):"))
            + "\n\n" + string.Join("\n", c.Items.Take(25).Select(i => "- " + i.Show + (i.Version != "" ? " " + i.Version : ""))) + (c.Items.Count > 25 ? L.T("\n... y ") + (c.Items.Count - 25) + L.T(" más") : "") + L.T("\n\n¿Continuar?"))) return;
        Profile p = null;
        if (!await Work(L.T("Preparando perfil..."), () => p = lib.ApplyCode(c))) return;
        ShowProfiles(p.Id);
        modsTab.IsSelected = true;
    }

    void ShowPending(Profile p)
    {
        List<Pending> all = lib.PendingOf(p), need = all.Where(x => !x.Newer).ToList();
        pendingBox.Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        pendingList.Children.Clear();
        if (need.Count == 0 && guided == p.Id) guided = null;
        bool can = need.Any(x => x.Item.NexusId != "");
        guide.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
        guide.Content = guided == p.Id ? L.T("Parar") : L.T("Descargar todos");
        pendingText.Text = need.Count > 0 ? (need.Count == 1 ? L.T("Falta 1 mod de este perfil") : L.T("Faltan ") + need.Count + L.T(" mods de este perfil")) : L.T("Tienes versiones más nuevas que las del código");
        foreach (Pending x in need.Concat(all.Where(y => y.Newer)))
        {
            string id = x.Item.NexusId;
            DockPanel row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            if (!x.Newer && id != "")
            {
                Button b = new Button { Content = x.Have == null ? L.T("Descargar") : L.T("Actualizar"), FontSize = 12.5, Padding = new Thickness(10, 3, 10, 3) };
                System.Windows.Automation.AutomationProperties.SetName(b, L.T("Descargar ") + x.Item.Show);
                b.Click += delegate { try { Browse(Nexus.Page(id)); } catch (Exception ex) { Ui.Error(W, ex); } };
                DockPanel.SetDock(b, Dock.Right);
                row.Children.Add(b);
            }
            string note = x.Newer ? L.T(" (tienes ") + x.Have + L.T("; el código pide ") + x.Item.Want + ")"
                : (x.Have != null ? L.T(" (tienes ") + x.Have + ")" : "") + (id == "" ? L.T(" — no está en Nexus: pide el archivo a quien te pasó el código") : "");
            TextBlock t = Ui.Text(x.Item.Show + (x.Newer ? "" : x.Item.Version != "" ? " " + x.Item.Version : x.Item.Latest != "" ? L.T(" (última: ") + x.Item.Latest + ")" : "") + note, 13, Color.FromRgb(0x2E, 0x2A, 0x22), false);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.ToolTip = t.Text;
            row.Children.Add(t);
            pendingList.Children.Add(row);
        }
    }

    void Guide()
    {
        Profile p = Cur;
        if (guided == p.Id) { guided = null; ShowPending(p); status.Text = ""; return; }
        guided = p.Id;
        ShowPending(p);
        OpenNext();
    }

    // abre la página del siguiente que falta; al llegar la descarga se añade y se pasa al próximo
    void OpenNext()
    {
        Profile p = Cur;
        if (p == null || guided != p.Id) return;
        List<Pending> need = lib.PendingOf(p).Where(x => !x.Newer && x.Item.NexusId != "").ToList();
        if (need.Count == 0) { guided = null; ShowPending(p); Tell(L.T("Ya tienes todos los mods del perfil que están en Nexus.")); return; }
        Browse(Nexus.Page(need[0].Item.NexusId));
        TellNext(need[0], need.Count);
    }

    void TellNext(Pending x, int left)
    {
        Tell(x.Item.Show + L.T(" (quedan ") + left + L.T("): pulsa Manual download en la versión ") + (x.Item.Version != "" ? x.Item.Version : L.T("más reciente")) + L.T(". Se instalará y pasará al siguiente."));
    }

    void Forget()
    {
        Profile p = Cur;
        if (!Ui.Ask(W, L.T("¿Dejar de avisar de los mods que faltan en este perfil?"))) return;
        lib.ForgetList(p);
        guided = null;
        ShowPending(p);
    }

    void ShowOffer()
    {
        offers.RemoveAll(f => !File.Exists(f));
        offer.Visibility = offers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (offers.Count > 0) offerText.Text = L.T("Descargado: ") + Archive.CleanName(Path.GetFileNameWithoutExtension(offers[0])) + (offers.Count > 1 ? L.T("  (y ") + (offers.Count - 1) + L.T(" más)") : "");
    }

    void AcceptOffer()
    {
        if (working || offers.Count == 0) return;
        string f = offers[0];
        offers.RemoveAt(0);
        ShowOffer();
        AddPaths(new[] { f });
    }

    static void Open(string dir) { Directory.CreateDirectory(dir); Process.Start("explorer.exe", "\"" + dir + "\""); }

    // Ejecuta un trabajo largo sin congelar la ventana.
    async Task<bool> Work(string text, Action a)
    {
        working = true;
        busyText.Text = text;
        busy.Visibility = Visibility.Visible;
        Exception error = null;
        try { await Task.Run(a); } catch (Exception ex) { error = ex; }
        working = false;
        busy.Visibility = Visibility.Collapsed;
        if (error != null) Ui.Error(W, error);
        return error == null;
    }

    void ShowProfiles(string select, bool keepRight = false)
    {
        loading = true;
        profiles.Items.Clear();
        Action<string, string, Profile> add = (name, info, p) =>
        {
            StackPanel s = new StackPanel();
            s.Children.Add(Ui.Text(name, 15, Colors.White, true));
            s.Children.Add(Ui.Text(info, 12, Color.FromRgb(0xD5, 0xE5, 0xDB), false));
            ListBoxItem i = new ListBoxItem { Content = s, Tag = p };
            profiles.Items.Add(i);
            if (p != null && p.Id == select) profiles.SelectedItem = i;
        };
        foreach (Profile p in lib.Profiles)
        {
            p.Rescan(); // por si se cambió algo en la carpeta
            int n = p.Active.Count, k = Profile.ListSaves(p.SavesDir).Count;
            add(p.Name, n + (n == 1 ? " mod" : " mods") + " · " + k + (k == 1 ? L.T(" partida") : L.T(" partidas")) + (p.IsActive ? " · ● " + L.T("en uso") : ""), p);
        }
        int v = Profile.ListSaves(Library.VanillaSaves).Count;
        add(L.T("Sin mods"), L.T("Juego original") + " · " + v + (v == 1 ? L.T(" partida") : L.T(" partidas")), null);
        if (profiles.SelectedItem == null) profiles.SelectedIndex = select == "vanilla" ? profiles.Items.Count - 1 : 0;
        loading = false;
        if (!keepRight) ShowProfile();
    }

    void Reload() { ShowProfiles(Cur == null ? "vanilla" : Cur.Id); }

    void ShowProfile()
    {
        Profile p = Cur;
        dup.IsEnabled = ren.IsEnabled = del.IsEnabled = share.IsEnabled = p != null;
        modsTab.Visibility = p != null ? Visibility.Visible : Visibility.Collapsed;
        backupsBtn.Visibility = p != null ? Visibility.Visible : Visibility.Collapsed;
        vanillaTab.Visibility = p == null ? Visibility.Visible : Visibility.Collapsed;
        TabItem sel = tabs.SelectedItem as TabItem;
        if (sel == null || sel.Visibility != Visibility.Visible) (p != null ? modsTab : vanillaTab).IsSelected = true;
        title.Text = p == null ? L.T("Sin mods") : p.Name;
        sub.Text = p == null ? L.T("Juego original") : L.T("Marca los mods que usará este perfil. También puedes arrastrar aquí archivos .zip, .7z o .rar.");
        status.Text = "";
        ShowSaves(p);
        if (p == null) return;

        ShowPending(p);
        // al rehacer la lista del mismo perfil se conservan la selección y el desplazamiento
        bool same = shown == p;
        shown = p;
        HashSet<string> keep = new HashSet<string>(same ? SelMods.Select(x => x.Folder) : new string[0]);
        ScrollViewer sv = Scroll(mods);
        double at = same && sv != null ? sv.VerticalOffset : 0;
        mods.Items.Clear();
        noMods.Visibility = p.Mods.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (ModEntry m in p.Mods)
        {
            ModEntry mod = m;
            DockPanel row = new DockPanel();
            CheckBox c = new CheckBox { IsChecked = p.IsOn(m.Folder), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            System.Windows.Automation.AutomationProperties.SetName(c, m.Title);
            // Checked/Unchecked y no Click: así también responde al teclado y a lectores de pantalla
            RoutedEventHandler toggle = async delegate
            {
                bool on = c.IsChecked == true;
                bool ok = await Work(on ? L.T("Activando ") + mod.Title + "..." : L.T("Desactivando ") + mod.Title + "...", () => p.Set(mod.Folder, on));
                ShowProfiles(p.Id, ok); // si fue bien, no se rehace la lista para conservar el desplazamiento
            };
            c.Checked += toggle;
            c.Unchecked += toggle;
            DockPanel.SetDock(c, Dock.Left);
            row.Children.Add(c);
            StackPanel s = new StackPanel();
            Nexus.Update up;
            if (updatesFor == p.Id && updates.TryGetValue(m.Folder, out up) && !m.IsVersion(up.Version))
            {
                string url = up.Url;
                Button b = new Button { Content = L.T("Actualizar a ") + up.Version, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4) };
                b.Click += delegate { try { Browse(url); } catch (Exception ex) { Ui.Error(W, ex); } };
                DockPanel.SetDock(b, Dock.Right);
                row.Children.Add(b);
            }
            s.Children.Add(Ui.Text(m.Title + "  " + m.ShownVersion, 14.5, Color.FromRgb(0x2E, 0x2A, 0x22), true));
            TextBlock d = Ui.Text((m.Author == "" ? "" : m.Author + " — ") + m.Description.Replace("\n", " "), 12.5, Color.FromRgb(0x6A, 0x62, 0x50), false);
            d.ToolTip = m.Description;
            s.Children.Add(d);
            row.Children.Add(s);
            mods.Items.Add(new ListBoxItem { Content = row, Tag = m, IsSelected = keep.Contains(m.Folder) });
        }
        if (sv != null) W.Dispatcher.BeginInvoke(new Action(() => sv.ScrollToVerticalOffset(at)), System.Windows.Threading.DispatcherPriority.Loaded);

    }

    // partidas del perfil, o las del juego sin mods
    void ShowSaves(Profile p)
    {
        saves.Items.Clear();
        foreach (SaveInfo s in Profile.ListSaves(Library.SavesOf(p)))
        {
            StackPanel sp = new StackPanel();
            sp.Children.Add(Ui.Text(s.Name, 14.5, Color.FromRgb(0x2E, 0x2A, 0x22), true));
            sp.Children.Add(Ui.Text(L.T("Guardada el ") + s.Date.ToString("g"), 12.5, Color.FromRgb(0x6A, 0x62, 0x50), false));
            saves.Items.Add(new ListBoxItem { Content = sp, Tag = s });
        }
        noSaves.Visibility = saves.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        noSaves.Text = p == null ? L.T("No hay partidas del juego sin mods.") : L.T("Este perfil aún no tiene partidas. Crea una al jugar o copia una existente.");
    }

    Profile shown;

    static ScrollViewer Scroll(DependencyObject o)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            DependencyObject c = VisualTreeHelper.GetChild(o, i);
            ScrollViewer s = c as ScrollViewer ?? Scroll(c);
            if (s != null) return s;
        }
        return null;
    }

    async void New()
    {
        string name = Ui.Prompt(W, L.T("Nuevo perfil"), L.T("Nombre del perfil:"), "", null) as string;
        if (name == null) return;
        Profile p = null;
        // empieza vacío: se eligen los mods en la lista
        if (await Work(L.T("Creando perfil..."), () => p = lib.Create(name))) ShowProfiles(p.Id);
    }

    async void Duplicate()
    {
        Profile src = Cur;
        string name = Ui.Prompt(W, L.T("Duplicar perfil"), L.T("Nombre del nuevo perfil:"), src.Name + L.T(" (copia)"), null) as string;
        if (name == null) return;
        bool withSaves = Profile.ListSaves(src.SavesDir).Count > 0 && Ui.Ask(W, L.T("¿Copiar también las partidas de \"") + src.Name + "\"?");
        Profile p = null;
        if (await Work(L.T("Duplicando perfil..."), () => p = lib.Duplicate(src, name, withSaves))) ShowProfiles(p.Id);
    }

    void Rename()
    {
        string name = Ui.Prompt(W, L.T("Renombrar perfil"), L.T("Nuevo nombre:"), Cur.Name, null) as string;
        if (name == null) return;
        lib.Rename(Cur, name);
        Reload();
    }

    async void Delete()
    {
        Profile p = Cur;
        int n = Profile.ListSaves(p.SavesDir).Count;
        if (!Ui.Ask(W, L.T("¿Eliminar el perfil \"") + p.Name + "\"?" + (n > 0 ? L.T("\n\nSus ") + n + L.T(" partida(s) no se borran: se apartan en\n") + Path.Combine(Library.SavesRoot, "_eliminados") : ""))) return;
        await Work(L.T("Eliminando perfil..."), () => lib.Delete(p));
        ShowProfiles(null);
    }

    void AddZip()
    {
        Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Filter = "Mods (*.zip, *.7z, *.rar)|*.zip;*.7z;*.rar", Multiselect = true, Title = L.T("Elige el mod") };
        if (d.ShowDialog(W) == true) AddPaths(d.FileNames);
    }

    void AddDir()
    {
        using (WF.FolderBrowserDialog d = new WF.FolderBrowserDialog { Description = L.T("Elige la carpeta del mod (o una carpeta Mods completa)"), ShowNewFolderButton = false })
            if (d.ShowDialog() == WF.DialogResult.OK) AddPaths(new[] { d.SelectedPath });
    }

    async void AddPaths(string[] paths) { await AddTo(Cur, paths); }

    // Instala archivos o carpetas en el perfil. Devuelve lo añadido.
    async Task<List<string>> AddTo(Profile p, string[] paths, string page = null)
    {
        List<string> added = new List<string>();
        // un perfil exportado crea (o actualiza) su propio perfil
        List<string> zips = new List<string>();
        if (!await Work(L.T("Leyendo archivo..."), () => zips = paths.Where(x => File.Exists(x) && Package.ReadFile(x) != null).ToList())) return added;
        foreach (string z in zips) await ImportZip(z);
        paths = paths.Except(zips).ToArray();
        if (paths.Length == 0) return added;
        await Work(L.T("Añadiendo mods..."), () =>
        {
            foreach (string path in paths)
            {
                if (p == null) throw new UserException(L.T("Elige primero el perfil donde instalar los mods."));
                List<string> now = lib.Add(p, path, delegate { });
                added.AddRange(now);
                string nx = page ?? (File.Exists(path) ? Archive.NexusId(path) : null);
                lib.LearnPage(p, now, nx, File.Exists(path) ? Archive.NexusDate(path) : 0, File.Exists(path) ? Archive.NexusVersion(path, nx) : null);
            }
        });
        bool wasGuided = p != null && guided == p.Id; // al quedar completo, Reload lo apaga
        Reload();
        if (added.Count > 0) status.Text = L.T("Añadido: ") + string.Join(", ", added) + L.T(". Activado en ") + p.Name + ".";
        if (added.Count > 0 && wasGuided)
        {
            List<Pending> left = lib.PendingOf(p).Where(x => !x.Newer && x.Item.NexusId != "").ToList();
            // si el mod recién añadido sigue pendiente (otra versión), no reabrir su página en bucle
            if (left.Count > 0 && left[0].Have != null && p.Mods.Any(m => added.Contains(m.Folder) && Nexus.IdOf(m) == left[0].Item.NexusId))
            {
                guided = null;
                ShowPending(p);
                Tell(left[0].Item.Show + L.T(": descargaste la ") + left[0].Have + L.T(" y el perfil pide la ") + left[0].Item.Want + L.T(". Elige esa versión en Files."));
            }
            else { guided = p.Id; OpenNext(); }
        }
        return added;
    }

    async void Export()
    {
        Profile p = Cur;
        Microsoft.Win32.SaveFileDialog d = new Microsoft.Win32.SaveFileDialog { Filter = "Zip (*.zip)|*.zip", FileName = Fs.SafeName(p.Name) + ".zip" };
        if (d.ShowDialog(W) != true) return;
        if (await Work(L.T("Exportando perfil..."), () => lib.Export(p, d.FileName))) status.Text = L.T("Perfil exportado. Tus amigos lo abren con \"Importar .zip\".");
    }

    async void PickProfileZip()
    {
        Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Filter = "Zip (*.zip)|*.zip", Title = L.T("Importar perfil desde un .zip") };
        if (d.ShowDialog(W) == true) await ImportZip(d.FileName);
    }

    async Task ImportZip(string file)
    {
        PackageInfo pi = null;
        if (!await Work(L.T("Leyendo archivo..."), () =>
        {
            pi = Package.ReadFile(file);
            if (pi == null) throw new UserException(L.T("Ese zip no es un perfil exportado. Si es un mod, usa \"Añadir archivo\"."));
        })) return;
        Profile old = lib.Profiles.FirstOrDefault(x => Library.SameId(x.PackageId, pi.Id)), p = null;
        if (!Ui.Ask(W, old == null
            ? L.T("Perfil \"") + pi.Name + L.T("\" con ") + pi.Mods + L.T(" mods.\n¿Importarlo?")
            : L.T("Se actualizará el perfil \"") + old.Name + L.T("\" con los ") + pi.Mods + L.T(" mods del zip (los demás se desactivan; tus partidas no cambian).\n\n¿Continuar?"))) return;
        if (!await Work(L.T("Instalando perfil..."), () => { using (Stream z = File.OpenRead(file)) p = lib.ImportProfile(z, Progress, delegate { }); })) { Reload(); return; }
        ShowProfiles(p.Id);
        modsTab.IsSelected = true;
        status.Text = L.T("Perfil importado: ") + p.Name + ".";
    }

    void Import()
    {
        Profile p = Cur;
        List<SaveItem> items = p == null ? new List<SaveItem>() : Profile.ListSaves(Library.VanillaSaves).Select(s => new SaveItem { Save = s, From = L.T("Sin mods") }).ToList();
        foreach (Profile o in lib.Profiles)
            if (o != p) items.AddRange(Profile.ListSaves(o.SavesDir).Select(s => new SaveItem { Save = s, From = o.Name, Owner = o }));
        if (items.Count == 0) throw new UserException(L.T("No hay partidas que copiar."));
        SaveItem it = Ui.Prompt(W, L.T("Copiar partida"), L.T("Se copia a \"") + (p == null ? L.T("Sin mods") : p.Name) + L.T("\"; la original no cambia."), null, items) as SaveItem;
        if (it == null) return;
        savesTab.IsSelected = true;
        SendSaves(new List<SaveInfo> { it.Save }, it.Owner, p, false);
    }

    class SaveItem
    {
        public SaveInfo Save; public string From; public Profile Owner;
        public override string ToString() { return Save.Name + "  (" + From + ", " + Save.Date.ToString("g") + ")"; }
    }

    async void Play()
    {
        Profile p = Cur;
        if (!SteamLocator.IsGameDir(lib.Game) || (p != null && Smapi.Installed(lib.Game) == null))
        {
            setupTab.IsSelected = true;
            ShowSetup();
            status.Text = SteamLocator.IsGameDir(lib.Game) ? L.T("Para jugar con mods, instala SMAPI primero.") : L.T("Indica dónde está Stardew Valley.");
            return;
        }
        if (p != null)
        {
            Dictionary<string, ModSource> miss = lib.Missing(p);
            List<ModSource> can = miss.Values.Where(m => m != null).GroupBy(m => m.Mod).Select(g => g.First()).ToList();
            List<string> cannot = miss.Where(x => x.Value == null).Select(x => x.Key).ToList();
            if (can.Count > 0 && Ui.Ask(W, L.T("Este perfil necesita además: ") + string.Join(", ", can.Select(m => m.Mod.Title)) + L.T(".\n¿Activarlos?")))
            {
                await Work(L.T("Activando mods necesarios..."), () => { foreach (ModSource m in can) lib.Bring(p, m); });
                Reload();
            }
            if (cannot.Count > 0)
            {
                MessageBoxResult r = MessageBox.Show(W, L.T("Este perfil necesita mods que no tienes:\n") + string.Join("\n", cannot)
                    + L.T("\n\nSí: abrir sus páginas en Nexus para descargarlos.\nNo: jugar sin ellos (los mods que los necesitan no cargarán)."), W.Title, MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
                if (r == MessageBoxResult.Cancel) return;
                if (r == MessageBoxResult.Yes)
                {
                    List<Nexus.Update> info = null;
                    if (!await Work(L.T("Buscando en Nexus..."), () => info = lib.Lookup(cannot))) return;
                    List<Nexus.Update> pages = info.Where(x => !string.IsNullOrEmpty(x.NexusId)).ToList();
                    if (pages.Count > 0) Browse(Nexus.Page(pages[0].NexusId));
                    Tell(pages.Count == 0 ? L.T("No se encontró la página de esos mods; búscalos en Nexus por su nombre.")
                        : L.T("Descarga ") + (pages[0].Name == "" ? pages[0].Id : pages[0].Name) + L.T(" con Manual download y vuelve a pulsar Jugar") + (pages.Count > 1 ? L.T(" para el siguiente.") : "."));
                    return;
                }
            }
        }
        Process game = null;
        if (!await Work(L.T("Abriendo el juego..."), () => game = lib.Play(p))) return;
        try { lib.Setting("perfil", p == null ? "vanilla" : p.Id); } catch { }
        if (browser != null && !browser.Closed) browser.Close();
        if (closeBox.IsChecked == true) { W.Close(); return; } // el juego sigue abierto por su cuenta
        // si no, se oculta o se minimiza mientras se juega, y vuelve al salir del juego
        bool hide = hideBox.IsChecked == true;
        WindowState before = W.WindowState;
        if (hide) W.Hide(); else W.WindowState = WindowState.Minimized;
        await Task.Run(() => game.WaitForExit());
        int code = 0;
        try { code = game.ExitCode; } catch { }
        Reload();
        if (hide) W.Show();
        W.WindowState = before == WindowState.Minimized ? WindowState.Normal : before;
        W.Activate();
        status.Text = code == 3 && p != null ? L.T("El juego se cerró porque no se pudieron separar las partidas del perfil.") : "";
    }
}

static class Program
{
    static string Arg(string[] a, string name)
    {
        foreach (string s in a)
            if (s.StartsWith("/" + name + ":", StringComparison.OrdinalIgnoreCase)) return s.Substring(name.Length + 2).Trim('"').TrimEnd('\\');
        return null;
    }

    [STAThread]
    static int Main(string[] args)
    {
        Embedded.Hook();
        return Start(args);
    }

    // aparte de Main: aquí ya se pueden cargar los componentes incrustados
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Start(string[] args)
    {
        string dir = Arg(args, "dir"), steam = Arg(args, "steam"), logFile = Arg(args, "log"), cmd = Arg(args, "cmd");
        if (Arg(args, "api") != null && Arg(args, "api").StartsWith("http://127.0.0.1:")) Updater.Api = Arg(args, "api");
        if (Arg(args, "web") != null) Nexus.Base = Arg(args, "web");
        string root = Arg(args, "data") ?? Path.Combine(Path.GetDirectoryName(Package.Self), "Launcher datos");
        // modo sin ventana: /cmd:smapi lo usa el propio launcher al pedir permisos; el resto son pruebas
        if (cmd != null)
        {
            Action<string> log = s => { if (logFile != null) File.AppendAllText(logFile, s + Environment.NewLine); };
            try { return Cli.Run(cmd, root, dir, steam, Arg(args, "a"), Arg(args, "b"), log); }
            catch (Exception ex) { log("ERROR " + (ex is UserException ? ex.Message : ex.ToString())); return 1; }
        }

        // Sin GPU: el overlay de Steam se engancha a cualquier ventana Direct3D, y en esta (que casi no redibuja)
        // Mayús+Tab la dejaba bloqueada. Así solo se engancha al juego.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        bool fromSteam = args.Any(a => a.EndsWith("Stardew Valley.exe", StringComparison.OrdinalIgnoreCase));
        Application app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (s, e) =>
        {
            MessageBox.Show(Fs.Short(e.Exception.Message), L.T("Launcher de mods"), MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        };
        bool first;
        using (Mutex m = new Mutex(true, Arg(args, "data") == null ? "LauncherModsStardew" : "LauncherModsStardewPrueba", out first))
        {
            // recién actualizado: esperar a que se cierre el anterior
            if (!first && args.Contains("/updated")) try { first = m.WaitOne(20000); } catch (AbandonedMutexException) { first = true; }
            if (!first) { MessageBox.Show(L.T("El launcher ya está abierto."), L.T("Launcher de mods")); return 0; }
            Updater.CleanUp();
            // abierto desde dentro de un zip: lo que se guarde ahí se perdería
            if (System.Text.RegularExpressions.Regex.IsMatch(Package.Self, @"\\(Temp\d+_[^\\]*|Rar\$[^\\]*|7zO[^\\]*)\\"))
            {
                MessageBox.Show(L.T("Saca primero el launcher del archivo comprimido y ábrelo desde una carpeta normal."), L.T("Launcher de mods"));
                return 1;
            }
            Library lib;
            try
            {
                Directory.CreateDirectory(root);
                lib = new Library(root, dir);
                L.Set(lib.Setting("idioma"));
                // la carpeta elegida no está (p. ej. un disco sin conectar): no empezar de cero sin avisar
                if (lib.CustomStore && !Directory.Exists(lib.Root))
                {
                    if (MessageBox.Show(L.T("No se encuentra la carpeta de mods y perfiles:\n") + lib.Root + L.T("\n\nSi está en un disco externo, conéctalo y vuelve a abrir el launcher.\n¿Usar mientras tanto la carpeta del launcher?"), L.T("Launcher de mods"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return 1;
                    lib.Root = lib.Base;
                }
                lib.Load();
            }
            catch (UnauthorizedAccessException)
            {
                MessageBox.Show(L.T("No se puede escribir en esta carpeta:\n") + Path.GetDirectoryName(Package.Self) + L.T("\n\nMueve el launcher a otra, por ejemplo Documentos."), L.T("Launcher de mods"));
                return 1;
            }
            return app.Run(new LauncherUi(lib, steam, fromSteam, args).W);
        }
    }
}

// Órdenes sin ventana, usadas por las pruebas.
static class Cli
{
    static async void CliPeek(ShareDraft d, Library lib, System.Windows.Threading.DispatcherFrame f)
    {
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        await Task.Yield();
        try { if (BrowserWindow.Available()) await BrowserWindow.Peek(d.Unknown, false, lib.SawPage); }
        finally { f.Continue = false; }
    }

    public static int Run(string cmd, string root, string dir, string steam, string a, string b, Action<string> log)
    {
        if (cmd == "smapi") { new Smapi(dir).Install(); log("SMAPI " + Smapi.Installed(dir)); return 0; }
        if (cmd == "update") { Release r = Updater.Check(); log(r == null ? "al día " + Updater.Current : "nueva " + r.Version + " " + r.Url); if (r != null && a == "install") { Updater.Install(r, delegate { }); log("instalada"); } return 0; }
        if (cmd == "steamget" || cmd == "steamset")
        {
            SteamConfig c = SteamConfig.Find(steam);
            if (cmd == "steamset") c.Write(a ?? "");
            log(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(c.File_))) + " -> " + c.Options);
            return 0;
        }
        Directory.CreateDirectory(root);
        Library lib = new Library(root, dir ?? (steam != null ? SteamLocator.Find(steam) : null));
        log(cmd + " | juego: " + (lib.Game ?? "(no encontrado)"));
        if (cmd == "detect") return lib.Game == null ? 2 : 0;
        lib.Load();
        Func<string, Profile> get = n => lib.Profiles.First(p => p.Name == n);
        switch (cmd)
        {
            case "list":
                foreach (Profile p in lib.Profiles) log("perfil " + p.Name + " | " + string.Join(",", p.Mods.Select(m => (p.IsOn(m.Folder) ? "" : "-") + m.Folder + " " + m.ShownVersion)) + " | partidas: " + string.Join(",", Profile.ListSaves(p.SavesDir).Select(s => s.Name)) + " | id " + p.Id);
                break;
            case "new": lib.Create(a); break;
            case "dup": lib.Duplicate(get(a), b, true); break;
            case "rename": lib.Rename(get(a), b); break;
            case "delete": lib.Delete(get(a)); break;
            case "on": get(a).Set(b, true); break;
            case "off": get(a).Set(b, false); break;
            case "add":
                {
                    List<string> now = lib.Add(get(a), b, log);
                    string nx = File.Exists(b) ? Archive.NexusId(b) : null;
                    lib.LearnPage(get(a), now, nx, File.Exists(b) ? Archive.NexusDate(b) : 0, File.Exists(b) ? Archive.NexusVersion(b, nx) : null);
                    foreach (string f in now) log("añadido " + f);
                    break;
                }
            case "removeall": lib.RemoveEverywhere(get(a).Mods.Where(m => b.Split(',').Contains(m.Folder)).ToList()); break;
            case "removemod": get(a).Remove(b); break;
            case "copymod": get(b.Split('>')[1]).CopyFrom(get(a), get(a).Mods.First(m => m.Folder == b.Split('>')[0]), b.Split('>').Length > 2); break;
            case "bring": foreach (ModSource ms in lib.Missing(get(a)).Values.Where(x => x != null).ToList()) lib.Bring(get(a), ms); break;
            case "gamemods": log("perfil " + lib.ImportGameMods(a, log).Name); break;
            case "code":
                ShareNotes sn = new ShareNotes();
                ShareDraft sd = lib.Draft(get(a));
                if (b != null) { System.Windows.Threading.DispatcherFrame fr = new System.Windows.Threading.DispatcherFrame(); CliPeek(sd, lib, fr); System.Windows.Threading.Dispatcher.PushFrame(fr); }
                log(lib.MakeCode(get(a), sd, sn));
                foreach (string n in sn.NoPage) log("sin Nexus: " + n);
                foreach (string n in sn.Fixed) log("fija: " + n);
                if (sd.Offline) log("sin conexión");
                break;
            case "usecode": ProfileCode pc = ProfileCode.Decode(File.ReadAllText(a)); lib.Describe(pc); log("perfil " + lib.ApplyCode(pc).Name); break;
            case "setpage": lib.SetPage(lib.AllMods.First(m => m.Folder == a), b); break;
            case "savecopy": lib.CopySave(Profile.ListSaves(get(a).SavesDir)[0], b == "vanilla" ? Path.Combine(lib.Root, "pruebavanilla") : get(b).SavesDir); break;
            case "transfer": // a: perfil de origen o "vanilla"; b: destino:modo[:mover] (modo 0 tal cual, 1 smart, 2 vanilla)
                {
                    string[] q = b.Split(':');
                    Profile fr = a == "vanilla" ? null : get(a), to = q[0] == "vanilla" ? null : get(q[0]);
                    SaveCleaner c = lib.TransferSave(Profile.ListSaves(Library.SavesOf(fr))[0], fr, to, q.Length > 2, int.Parse(q[1]));
                    log(c == null ? "pasada" : "quitado " + c.Removed + (c.FarmReset ? " granja normal" : ""));
                    break;
                }
            case "savemove": lib.MoveSave(Profile.ListSaves(get(a).SavesDir)[0], get(b).SavesDir); break;
            case "savedel": lib.DeleteSave(get(a), Profile.ListSaves(get(a).SavesDir)[0]); break;
            case "saveexport": lib.ExportSave(Profile.ListSaves(get(a).SavesDir)[0], b); break;
            case "saveimport": log(string.Join(",", lib.ImportSaveZip(get(a), b))); break;
            case "backup": get(a).BackupSaves(); break;
            case "restore": SaveInfo si = Profile.ListSaves(get(a).SavesDir)[0]; List<string> bk = lib.BackupsOf(get(a), si); log(bk.Count + " copias"); lib.RestoreSave(get(a), si, b ?? bk[bk.Count - 1]); break;
            case "resetconfig": get(a).ResetConfig(b); break;
            case "modconfigs": log(string.Join(",", get(a).Configs(b).Select(Path.GetFileName))); break;
            case "pending": foreach (Pending x in lib.PendingOf(get(a))) log("pendiente " + x.Item.Show + " | pide " + (x.Item.Version != "" ? x.Item.Version : "última " + x.Item.Latest) + " | tiene " + (x.Have ?? "-") + " | nexus " + x.Item.NexusId + (x.Newer ? " | más nueva" : "")); break;
            case "importzip": using (Stream z = File.OpenRead(a)) log("perfil " + lib.ImportProfile(z, delegate { }, log).Name); break;
            case "move": lib.MoveStore(lib.StoreTarget(a), delegate { }); log("en " + lib.Root); break;
            case "usestore": lib.UseStore(lib.StoreTarget(a)); log("en " + lib.Root); break;
            case "export": lib.Export(get(a), b); break;
            case "activate": lib.Activate(a == null ? null : get(a)); break;
            case "missing": foreach (KeyValuePair<string, ModSource> k in lib.Missing(get(a))) log("falta " + k.Key + " -> " + (k.Value == null ? "?" : k.Value.Mod.Folder + " de " + k.Value.From.Name)); break;
            case "import": lib.ImportSave(get(a), Profile.ListSaves(Library.VanillaSaves).First(s => s.Name == b)); break;
            case "updates": foreach (KeyValuePair<string, Nexus.Update> k in lib.CheckUpdates(get(a))) log("act " + k.Key + " -> " + k.Value.Version + " " + k.Value.Url); break;
            case "lookup": foreach (Nexus.Update u in lib.Lookup(a.Split(','))) log(u.Id + " -> nexus " + u.NexusId + " " + u.Name); break;
            case "play": log("pid " + lib.Play(a == "vanilla" ? null : get(a)).Id); break;
            default: log("orden desconocida"); return 3;
        }
        return 0;
    }
}
