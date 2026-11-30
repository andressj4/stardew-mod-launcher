// Mod de SMAPI: hace que el juego lea y guarde las partidas en la carpeta del perfil elegido en el launcher.
using System;
using System.IO;
using System.Reflection;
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
        }

        private static bool Redirect(ref string __result)
        {
            __result = Saves;
            return false;
        }

        private static void Nothing() { }
    }
}
