using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UOL.Core.Game;

namespace UOL.Core.Apply
{
    public enum XUnityState
    {
        /// <summary>No hay rastro de XUnity en el juego.</summary>
        NotInstalled,
        /// <summary>XUnity está instalado pero aún no se abrió el juego (no existe Config.ini).</summary>
        InstalledNoConfig,
        /// <summary>Config.ini existe.</summary>
        Ready
    }

    /// <summary>
    /// Lee y ajusta la configuración de XUnity.AutoTranslator para el modo offline:
    /// [Service] Endpoint= (vacío), [General] Language=es, FromLanguage=en.
    /// Guarda una copia del Config.ini original la primera vez.
    /// </summary>
    public static class XUnityConfig
    {
        public const string BackupSuffix = ".uol-backup";

        /// <summary>Ruta de Config.ini (ReiPatcher) o de AutoTranslatorConfig.ini (BepInEx).</summary>
        public static string FindConfigPath(GameInfo game)
        {
            var bepinex = Path.Combine(game.RootDir, "BepInEx", "config", "AutoTranslatorConfig.ini");
            if (File.Exists(bepinex))
                return bepinex;
            return Path.Combine(game.RootDir, "AutoTranslator", "Config.ini");
        }

        public static XUnityState GetState(GameInfo game)
        {
            if (File.Exists(FindConfigPath(game)))
                return XUnityState.Ready;
            bool reiPatcher = game.ManagedDir != null &&
                              File.Exists(Path.Combine(game.ManagedDir, "XUnity.AutoTranslator.Plugin.Core.dll"));
            bool bepinex = Directory.Exists(Path.Combine(game.RootDir, "BepInEx", "plugins")) &&
                           Directory.GetFiles(Path.Combine(game.RootDir, "BepInEx", "plugins"),
                               "XUnity.AutoTranslator.Plugin.Core.dll", SearchOption.AllDirectories).Any();
            return reiPatcher || bepinex ? XUnityState.InstalledNoConfig : XUnityState.NotInstalled;
        }

        /// <summary>
        /// Deja XUnity en modo offline. Devuelve la lista de cambios hechos (vacía si ya estaba bien).
        /// </summary>
        public static List<string> ConfigureOffline(GameInfo game, string fromLanguage = "en", string toLanguage = "es")
        {
            var path = FindConfigPath(game);
            if (!File.Exists(path))
                throw new FileNotFoundException("No existe la configuración de XUnity. Abre el juego una vez para que se cree.", path);

            var backup = path + BackupSuffix;
            if (!File.Exists(backup))
                File.Copy(path, backup);

            var lines = File.ReadAllLines(path, Encoding.UTF8).ToList();
            var changes = new List<string>();
            SetValue(lines, "Service", "Endpoint", "", changes);
            SetValue(lines, "Service", "FallbackEndpoint", "", changes);
            SetValue(lines, "General", "Language", toLanguage, changes);
            SetValue(lines, "General", "FromLanguage", fromLanguage, changes);
            if (changes.Count > 0)
                File.WriteAllLines(path, lines, new UTF8Encoding(true));
            return changes;
        }

        /// <summary>Restaura el Config.ini original guardado por <see cref="ConfigureOffline"/>.</summary>
        public static bool RestoreOriginal(GameInfo game)
        {
            var path = FindConfigPath(game);
            var backup = path + BackupSuffix;
            if (!File.Exists(backup))
                return false;
            File.Copy(backup, path, true);
            File.Delete(backup);
            return true;
        }

        private static void SetValue(List<string> lines, string section, string key, string value, List<string> changes)
        {
            int sectionStart = lines.FindIndex(l => l.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
            if (sectionStart < 0)
            {
                lines.Add("");
                lines.Add("[" + section + "]");
                lines.Add(key + "=" + value);
                changes.Add($"[{section}] {key}={value}");
                return;
            }
            int sectionEnd = lines.FindIndex(sectionStart + 1, l => l.TrimStart().StartsWith("[", StringComparison.Ordinal));
            if (sectionEnd < 0)
                sectionEnd = lines.Count;
            for (int i = sectionStart + 1; i < sectionEnd; i++)
            {
                var eq = lines[i].IndexOf('=');
                if (eq <= 0 || !lines[i].Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                    continue;
                var current = lines[i].Substring(eq + 1).Trim();
                if (current != value)
                {
                    lines[i] = key + "=" + value;
                    changes.Add($"[{section}] {key}: \"{current}\" → \"{value}\"");
                }
                return;
            }
            lines.Insert(sectionEnd, key + "=" + value);
            changes.Add($"[{section}] {key}={value}");
        }
    }
}
