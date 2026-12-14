using System;
using System.IO;
using System.Linq;
using System.Text;
using UOL.Core.Game;
using UOL.Core.Project;

namespace UOL.Core.Apply
{
    public sealed class ApplyReport
    {
        public string OutputPath { get; set; }
        public int Written { get; set; }
        public int SkippedUntranslated { get; set; }
        public int SkippedUnsafeKey { get; set; }
    }

    /// <summary>
    /// Genera el archivo de traducciones de XUnity.AutoTranslator (formato "original=traducción").
    /// Escapado idéntico a TextHelper.EscapeNewlines de XUnity: \ → \\, = → \=, salto → \n,
    /// retorno → \r, // → \/\/ (porque // inicia un comentario).
    /// </summary>
    public static class XUnityWriter
    {
        public const string FileName = "_Offline.txt";

        /// <summary>
        /// Carpeta Translation de XUnity: BepInEx/Translation si se usa BepInEx, o
        /// AutoTranslator/Translation si se usa ReiPatcher.
        /// </summary>
        public static string GetTranslationRoot(GameInfo game)
        {
            var bepinex = Path.Combine(game.RootDir, "BepInEx");
            if (Directory.Exists(Path.Combine(bepinex, "plugins")) &&
                Directory.GetFiles(Path.Combine(bepinex, "plugins"), "XUnity.AutoTranslator.Plugin.Core.dll", SearchOption.AllDirectories).Any())
                return Path.Combine(bepinex, "Translation");
            return Path.Combine(game.RootDir, "AutoTranslator", "Translation");
        }

        /// <param name="xunityLanguage">Valor de Language en la config de XUnity ("es").</param>
        public static ApplyReport Write(GameInfo game, UolProject project, string xunityLanguage = "es")
        {
            var dir = Path.Combine(GetTranslationRoot(game), xunityLanguage, "Text");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, FileName);
            var report = new ApplyReport { OutputPath = path };

            var sb = new StringBuilder();
            sb.Append("// Generado por Unity Offline Localization — ").Append(project.Game).Append('\n');
            sb.Append("// ").Append(project.SourceLang).Append(" -> ").Append(project.TargetLang)
              .Append(" · ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm")).Append('\n');
            sb.Append("// No editar a mano: se sobrescribe al aplicar. Edita uol-project.json o el CSV.\n");

            foreach (var entry in project.Entries)
            {
                bool usable = (entry.Status == EntryStatus.Machine || entry.Status == EntryStatus.Reviewed)
                              && !string.IsNullOrEmpty(entry.Translation);
                if (!usable)
                {
                    if (entry.Status != EntryStatus.Skip)
                        report.SkippedUntranslated++;
                    continue;
                }
                if (entry.Translation == entry.Source)
                    continue;
                var key = entry.Source.Trim();
                // XUnity interpreta "r:" y "sr:" como expresiones regulares
                if (key.StartsWith("r:", StringComparison.Ordinal) || key.StartsWith("sr:", StringComparison.Ordinal) || key.Length == 0)
                {
                    report.SkippedUnsafeKey++;
                    continue;
                }
                sb.Append(Encode(key)).Append('=').Append(Encode(entry.Translation.Trim())).Append('\n');
                report.Written++;
            }

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            return report;
        }

        /// <summary>Réplica de XUnity TextHelper.EscapeNewlines.</summary>
        public static string Encode(string text)
        {
            if (string.IsNullOrEmpty(text))
                return "";
            var sb = new StringBuilder(text.Length + 8);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                switch (c)
                {
                    case '/':
                        if (i + 1 < text.Length && text[i + 1] == '/')
                        {
                            sb.Append("\\/\\/");
                            i++;
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                    case '\\': sb.Append("\\\\"); break;
                    case '=': sb.Append("\\="); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
    }
}
