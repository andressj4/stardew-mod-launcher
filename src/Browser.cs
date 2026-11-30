// Ventana de navegador (WebView2, el Chromium de Windows) para Nexus Mods: las descargas van directas al launcher.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

static class Embedded
{
    // los componentes de WebView2 viajan dentro del exe
    public static void Hook()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string n = new AssemblyName(e.Name).Name + ".dll";
            if (n != "Microsoft.Web.WebView2.Core.dll" && n != "Microsoft.Web.WebView2.Wpf.dll") return null;
            using (Stream r = Res.Open(n))
            using (MemoryStream m = new MemoryStream()) { r.CopyTo(m); return Assembly.Load(m.ToArray()); }
        };
    }

    // fuera de "Launcher datos": aquí queda la sesión de Nexus y no debe viajar si se copia esa carpeta
    public static string LocalDir
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LauncherModsStardew"); }
    }
}

class BrowserWindow
{
    static bool prepared;
    readonly Window w;
    readonly WebView2 web = new WebView2();
    readonly TextBlock address = new TextBlock(), msg = new TextBlock();
    readonly ProgressBar bar = new ProgressBar();
    readonly string downloads;
    readonly Action<string, string> done; // archivo e id de Nexus de la página
    readonly Action<PageInfo> seen;
    bool ready, closed;
    int active; // descargas en curso
    string pending;
    Task init;

    public bool Closed { get { return closed; } }
    public bool Downloading { get { return active > 0; } }

    // ¿tiene este Windows el motor WebView2?
    public static bool Available()
    {
        try
        {
            if (!prepared)
            {
                string bin = Path.Combine(Embedded.LocalDir, "bin");
                Directory.CreateDirectory(bin);
                string dll = Path.Combine(bin, "WebView2Loader.dll");
                using (Stream s = Res.Open("WebView2Loader.dll"))
                    if (!File.Exists(dll) || new FileInfo(dll).Length != s.Length) Res.Save("WebView2Loader.dll", dll);
                CoreWebView2Environment.SetLoaderDllFolderPath(bin);
                prepared = true;
            }
            return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString());
        }
        catch { return false; }
    }

    public BrowserWindow(Window owner, string downloads, bool noGpu, Action<string, string> done, Action<PageInfo> seen)
    {
        this.seen = seen;
        this.downloads = downloads;
        this.done = done;
        w = new Window
        {
            Title = "Nexus Mods", Width = 1180, Height = 800, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = owner,
            FontFamily = owner.FontFamily, FontSize = 14, Background = owner.Background, Icon = owner.Icon
        };
        DockPanel root = new DockPanel(), top = new DockPanel { Margin = new Thickness(8) };
        StackPanel nav = new StackPanel { Orientation = Orientation.Horizontal };
        nav.Children.Add(Btn("◀", L.T("Atrás"), () => { if (ready && web.CanGoBack) web.GoBack(); }));
        nav.Children.Add(Btn("▶", L.T("Adelante"), () => { if (ready && web.CanGoForward) web.GoForward(); }));
        nav.Children.Add(Btn("⟳", L.T("Recargar"), () => { if (ready) web.Reload(); }));
        nav.Children.Add(Btn(L.T("Inicio"), L.T("Mods de Stardew Valley"), () => Go(Nexus.Home)));
        DockPanel.SetDock(nav, Dock.Left);
        Button ext = Btn(L.T("Abrir en mi navegador"), L.T("Abrir esta página fuera del launcher"), () => { if (ready && web.Source != null) Nexus.Open(web.Source.AbsoluteUri); });
        DockPanel.SetDock(ext, Dock.Right);
        address.VerticalAlignment = VerticalAlignment.Center;
        address.TextTrimming = TextTrimming.CharacterEllipsis;
        address.Margin = new Thickness(10, 0, 10, 0);
        address.Foreground = new SolidColorBrush(Color.FromRgb(0x6A, 0x62, 0x50));
        top.Children.Add(nav); top.Children.Add(ext); top.Children.Add(address);
        DockPanel.SetDock(top, Dock.Top);

        StackPanel bottom = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(0xDD, 0xEB, 0xDF)) };
        msg.Margin = new Thickness(14, 8, 14, 8);
        msg.TextWrapping = TextWrapping.Wrap;
        System.Windows.Automation.AutomationProperties.SetAutomationId(msg, "BrowserMsg");
        bar.Height = 6; bar.Visibility = Visibility.Collapsed; bar.Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0x70, 0x1C));
        bottom.Children.Add(msg); bottom.Children.Add(bar);
        DockPanel.SetDock(bottom, Dock.Bottom);

        root.Children.Add(top); root.Children.Add(bottom); root.Children.Add(web);
        w.Content = root;
        w.Closed += delegate { closed = true; try { web.Dispose(); } catch { } };
        Say(L.T("Entra con tu cuenta, abre el mod y elige Files > Manual download. Se instalará solo."));
        init = Init(noGpu);
    }

    static Button Btn(string text, string tip, Action a)
    {
        Button b = new Button { Content = text, ToolTip = tip, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 4, 0) };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.Click += delegate { try { a(); } catch (Exception ex) { MessageBox.Show(ex.Message, "Nexus Mods"); } };
        return b;
    }

    public void Close() { w.Close(); }

    public void Say(string s) { msg.Text = s; }

    public void Go(string url)
    {
        pending = url;
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        if (ready) { web.CoreWebView2.Navigate(url); pending = null; }
    }

    static Task<CoreWebView2Environment> Env(bool noGpu)
    {
        CoreWebView2EnvironmentOptions o = new CoreWebView2EnvironmentOptions(noGpu ? "--disable-gpu" : "", null, null, false, null);
        return CoreWebView2Environment.CreateAsync(null, Path.Combine(Embedded.LocalDir, "navegador"), o);
    }

    // id del mod si la dirección es su página en Nexus
    static string PageId(string url)
    {
        Match m = Regex.Match(url ?? "", "^" + Regex.Escape(Nexus.Base) + @"/(?:games/)?stardewvalley/mods/(\d{1,9})(?:[/?#]|$)");
        return m.Success ? m.Groups[1].Value : null;
    }

    static async Task<PageInfo> ReadPage(CoreWebView2 c)
    {
        string id = PageId(c.Source);
        if (id == null) return null;
        return PageInfo.FromJson(id, await c.ExecuteScriptAsync(PageInfo.Script));
    }

    // Lee sin mostrarlas unas pocas páginas (al compartir, para saber si una versión es la última).
    public static async Task Peek(IEnumerable<string> ids, bool noGpu, Action<PageInfo> seen)
    {
        CoreWebView2Controller ctl = null;
        try
        {
            CoreWebView2Environment env = await Env(noGpu);
            ctl = await env.CreateCoreWebView2ControllerAsync(new IntPtr(-3)); // ventana solo de mensajes
            CoreWebView2 c = ctl.CoreWebView2;
            c.PermissionRequested += (s, e) => e.State = CoreWebView2PermissionState.Deny;
            c.NewWindowRequested += (s, e) => e.Handled = true;
            c.LaunchingExternalUriScheme += (s, e) => e.Cancel = true;
            c.DownloadStarting += (s, e) => e.Cancel = true;
            foreach (string id in ids)
            {
                TaskCompletionSource<bool> loaded = new TaskCompletionSource<bool>();
                EventHandler<CoreWebView2DOMContentLoadedEventArgs> h = (s, e) => loaded.TrySetResult(true);
                c.DOMContentLoaded += h;
                c.Navigate(Nexus.Page(id));
                await Task.WhenAny(loaded.Task, Task.Delay(12000));
                c.DOMContentLoaded -= h;
                if (!loaded.Task.IsCompleted) return; // sin conexión o página lenta: no insistir
                PageInfo i = await ReadPage(c);
                if (i != null) seen(i);
            }
        }
        catch { } // sin estos datos el código lleva la versión concreta
        finally { if (ctl != null) try { ctl.Close(); } catch { } }
    }

    async Task Init(bool noGpu)
    {
        try
        {
            await w.Dispatcher.InvokeAsync(() => { }); // deja que se muestre la ventana
            await web.EnsureCoreWebView2Async(await Env(noGpu));
        }
        catch (Exception ex)
        {
            if (!closed) Say(L.T("No se pudo abrir el navegador integrado: ") + ex.Message + L.T(" Se abre en tu navegador."));
            if (pending != null) try { Nexus.Open(pending); } catch { }
            return;
        }
        CoreWebView2 c = web.CoreWebView2;
        c.Settings.AreDevToolsEnabled = false;
        c.Settings.IsPasswordAutosaveEnabled = false;
        c.Settings.IsGeneralAutofillEnabled = false;
        c.PermissionRequested += (s, e) => e.State = e.PermissionKind == CoreWebView2PermissionKind.MultipleAutomaticDownloads ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
        c.SourceChanged += (s, e) => address.Text = c.Source;
        c.DOMContentLoaded += async (s, e) =>
        {
            try { PageInfo i = await ReadPage(c); if (i != null && !closed) seen(i); } catch { }
        };
        c.NavigationStarting += (s, e) => { if (!Allowed(e.Uri)) { e.Cancel = true; Blocked(e.Uri); } };
        c.LaunchingExternalUriScheme += (s, e) => { e.Cancel = true; Blocked(e.Uri); };
        c.NewWindowRequested += (s, e) =>
        {
            e.Handled = true;
            if (!e.IsUserInitiated || !Allowed(e.Uri)) { if (!Allowed(e.Uri)) Blocked(e.Uri); return; }
            // enlaces de Nexus en esta ventana; el resto, en el navegador normal
            string host = new Uri(e.Uri).Host;
            if (host == "nexusmods.com" || host.EndsWith(".nexusmods.com")) c.Navigate(e.Uri); else Nexus.Open(e.Uri);
        };
        c.DownloadStarting += Download;
        ready = true;
        if (pending != null) { c.Navigate(pending); pending = null; }
    }

    static bool Allowed(string uri)
    {
        Uri u;
        return Uri.TryCreate(uri, UriKind.Absolute, out u) && (u.Scheme == "https" || u.Scheme == "http" || u.Scheme == "about" || u.Scheme == "blob" || u.Scheme == "data");
    }

    void Blocked(string uri)
    {
        Say(uri.StartsWith("nxm:", StringComparison.OrdinalIgnoreCase)
            ? L.T("Ese botón es para Vortex. Usa Manual download (o Slow download) y se instalará aquí.")
            : L.T("Ese enlace abre otro programa y se ha bloqueado."));
    }

    void Download(object sender, CoreWebView2DownloadStartingEventArgs e)
    {
        e.Handled = true; // sin el panel de descargas del navegador
        string name = Fs.SafeName(Path.GetFileName(e.ResultFilePath));
        if (!Archive.Is(name))
        {
            e.Cancel = true;
            Say("\"" + name + L.T("\" no es un mod comprimido (.zip, .7z o .rar); no se descarga."));
            return;
        }
        Directory.CreateDirectory(downloads);
        string file = Path.Combine(downloads, name);
        for (int i = 2; File.Exists(file); i++) file = Path.Combine(downloads, Path.GetFileNameWithoutExtension(name) + " (" + i + ")" + Path.GetExtension(name));
        e.ResultFilePath = file;
        CoreWebView2DownloadOperation op = e.DownloadOperation;
        string nexus = PageId(web.CoreWebView2.Source) ?? Archive.NexusId(name);
        string title = Archive.CleanName(Path.GetFileNameWithoutExtension(name));
        bar.Visibility = Visibility.Visible;
        bar.IsIndeterminate = true;
        active++;
        Say(L.T("Descargando ") + title + "...");
        op.BytesReceivedChanged += (s, a) =>
        {
            ulong total = op.TotalBytesToReceive.HasValue ? op.TotalBytesToReceive.Value : 0;
            bar.IsIndeterminate = total == 0;
            if (total > 0) bar.Value = op.BytesReceived * 100.0 / total;
        };
        op.StateChanged += (s, a) =>
        {
            if (op.State == CoreWebView2DownloadState.InProgress) return;
            bar.Visibility = Visibility.Collapsed;
            active--;
            if (op.State == CoreWebView2DownloadState.Completed) { Say(L.T("Instalando ") + title + "..."); done(file, nexus); }
            else Say(L.T("La descarga de ") + title + L.T(" se interrumpió. Vuelve a intentarlo."));
        };
    }
}
