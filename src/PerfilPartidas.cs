// Mod de SMAPI: hace que el juego lea y guarde las partidas en la carpeta del perfil elegido en el launcher.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using StardewModdingAPI;

namespace PerfilPartidas
{
    public class ModEntry : Mod
    {
        private static string Saves;
        private static bool En;

        public override void Entry(IModHelper helper)
        {
            En = Environment.GetEnvironmentVariable("SDV_PERFIL_LANG") == "en";
            Saves = Environment.GetEnvironmentVariable("SDV_PERFIL_SAVES");
            if (string.IsNullOrWhiteSpace(Saves))
            {
                // abierto sin el launcher: la ruta que el launcher dejó anotada junto al mod
                string file = Path.Combine(helper.DirectoryPath, "partidas.txt");
                if (File.Exists(file)) Saves = File.ReadAllText(file).Trim();
            }

            try
            {
                if (string.IsNullOrWhiteSpace(Saves)) throw new InvalidOperationException("no se indicó la carpeta de partidas");
                Directory.CreateDirectory(Saves);

                // por nombre: así se compila sin los archivos del juego
                MethodInfo getSaves = AccessTools.Method(AccessTools.TypeByName("StardewValley.Program"), "GetSavesFolder");
                if (getSaves == null) throw new InvalidOperationException("esta versión del juego no tiene GetSavesFolder");

                var harmony = new Harmony(this.ModManifest.UniqueID);
                var prefix = new HarmonyMethod(typeof(ModEntry), nameof(Redirect));
                harmony.Patch(getSaves, prefix);
                harmony.Patch(AccessTools.PropertyGetter(typeof(Constants), nameof(Constants.SavesPath)), prefix);
                // SMAPI puede tener ya compilado este método con la ruta original incrustada; re-parchearlo lo regenera
                harmony.Patch(AccessTools.Method(typeof(Constants), "GetSaveFolder"), postfix: new HarmonyMethod(typeof(ModEntry), nameof(Nothing)));

                string game = (string)getSaves.Invoke(null, null);
                string smapi = (string)AccessTools.PropertyGetter(typeof(Constants), nameof(Constants.SavesPath)).Invoke(null, null);
                if (game != Saves || smapi != Saves) throw new InvalidOperationException("el juego no aceptó la carpeta de partidas del perfil");
                this.Monitor.Log((En ? "Saves of this profile: " : "Partidas de este perfil: ") + Saves, LogLevel.Info);
            }
            catch (Exception ex)
            {
                // sin la redirección se mezclarían las partidas con las normales: es mejor no abrir el juego
                this.Monitor.Log((En ? "The saves of this profile could not be kept separate; the game will close so they don't mix with the normal ones.\n" : "No se pudieron separar las partidas de este perfil; el juego se cerrará para no mezclarlas con las normales.\n") + ex, LogLevel.Error);
                Environment.Exit(3);
            }
            try { WatchWindow(helper); } catch (Exception ex) { this.Monitor.Log("ventana: " + ex.Message, LogLevel.Trace); }
        }

        // ---- ventana maximizada: el juego no la recuerda, así que se anota aquí y se repite al abrirlo ----

        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f, IntPtr p);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        private delegate bool EnumProc(IntPtr h, IntPtr p);
        private IntPtr window;

        // la ventana principal del juego: visible, sin dueño y de este proceso (la consola de SMAPI es de otro)
        private IntPtr GameWindow()
        {
            if (window != IntPtr.Zero) return window;
            uint me = GetCurrentProcessId();
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, p) =>
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid == me && IsWindowVisible(h) && GetWindow(h, 4) == IntPtr.Zero) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return window = found;
        }

        private string windowFile;
        private bool? maximized;    // lo anotado
        private int settle = 180;   // ticks en que el juego aún coloca su ventana: se maximiza si toca y no se anota nada

        private void WatchWindow(IModHelper helper)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            windowFile = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(Saves).TrimEnd(Path.DirectorySeparatorChar))), "ventana.txt"); // en la carpeta Perfiles
            try { if (File.Exists(windowFile)) maximized = File.ReadAllText(windowFile).Trim() == "maximizada"; } catch { }
            helper.Events.GameLoop.UpdateTicked += (s, e) => Tick(e.Ticks);
            // al cargar una partida o volver al título el juego puede cambiar el tamaño de la ventana
            helper.Events.GameLoop.SaveLoaded += (s, e) => settle = 120;
            helper.Events.GameLoop.ReturnedToTitle += (s, e) => settle = 120;
        }

        private void Tick(uint ticks)
        {
            if (settle <= 0 && ticks % 30 != 0) return; // basta con mirar cada medio segundo
            IntPtr h = GameWindow();
            if (h == IntPtr.Zero) return;
            bool framed = (GetWindowLong(h, -16) & 0x00C00000) == 0x00C00000; // con barra de título: en ventana, no pantalla completa
            if (!framed) return;
            bool zoomed = IsZoomed(h);
            if (settle > 0)
            {
                settle--;
                if (maximized == true && !zoomed) ShowWindow(h, 3);
                return;
            }
            if (zoomed == maximized) return;
            maximized = zoomed;
            try { File.WriteAllText(windowFile, zoomed ? "maximizada" : "normal"); } catch { }
        }

        private static bool Redirect(ref string __result)
        {
            __result = Saves;
            return false;
        }

        private static void Nothing() { }
    }
}
