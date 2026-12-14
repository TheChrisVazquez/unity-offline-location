using System;
using System.Collections.Generic;
using System.Linq;
using UOL.Core.Extract.Il;
using UOL.Core.Extract.UnityAssets;
using UOL.Core.Game;
using UOL.Core.Project;

namespace UOL.Core.Extract
{
    public sealed class ExtractionReport
    {
        public int SceneTexts { get; set; }
        public int CodeStrings { get; set; }
        public int ComponentsRead { get; set; }
        public int ReadErrors { get; set; }
        public List<string> TextAssets { get; set; } = new List<string>();
        public int ToTranslate { get; set; }
        public int Skipped { get; set; }
    }

    /// <summary>Orquesta la extracción completa de un juego Mono.</summary>
    public static class GameExtractor
    {
        public static UolProject Extract(GameInfo game, UolProject project, out ExtractionReport report, Action<string> log = null)
        {
            log = log ?? (_ => { });
            if (game.Backend != ScriptingBackend.Mono)
                throw new NotSupportedException("Por ahora solo se admiten juegos Mono (IL2CPP llegará más adelante).");

            project = project ?? new UolProject();
            project.Game = game.Product ?? game.Name;
            project.UnityVersion = game.UnityVersion;
            report = new ExtractionReport();

            log("Escenas y assets:");
            using (var assets = new AssetsTextExtractor(game.DataDir, game.ManagedDir, game.UnityVersion ?? "2019.4.0f1", log))
            {
                report.SceneTexts = assets.Extract(project);
                report.ComponentsRead = assets.ComponentsRead;
                report.ReadErrors = assets.ReadErrors;
                report.TextAssets.AddRange(assets.TextAssetsFound);
            }

            log("Código:");
            report.CodeStrings = new CodeStringExtractor(log).Extract(game.ManagedDir, project);

            // Orden estable: primero lo que se traduce, luego por texto
            project.Entries = project.Entries
                .OrderBy(e => e.Status == EntryStatus.Skip ? 1 : 0)
                .ThenBy(e => e.Origin)
                .ThenBy(e => e.Source, StringComparer.Ordinal)
                .ToList();

            report.ToTranslate = project.Entries.Count(e => e.Status != EntryStatus.Skip);
            report.Skipped = project.Entries.Count(e => e.Status == EntryStatus.Skip);
            return project;
        }
    }
}
