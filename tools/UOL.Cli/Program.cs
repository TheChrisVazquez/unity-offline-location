using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using AssetsTools.NET.Extra;
using UOL.Core.Extract;
using UOL.Core.Game;
using UOL.Core.Project;
using UOL.Core.Translate;
using UOL.Core.Apply;

namespace UOL.Cli
{
    /// <summary>Herramienta de consola para desarrollo y pruebas. El usuario final usa UOL.App.</summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            if (args.Length < 2)
            {
                Console.WriteLine("uol detect  <juego>");
                Console.WriteLine("uol probe   <juego>");
                Console.WriteLine("uol extract <juego> [proyecto.json]");
                Console.WriteLine("uol translate <juego> [proyecto.json]");
                Console.WriteLine("uol apply <juego> [proyecto.json]");
                return 1;
            }

            try
            {
                var game = GameDetector.Detect(args[1]);
                var projectPath = args.Length > 2 ? args[2] : Path.Combine(game.RootDir, UolProject.FileName);
                switch (args[0])
                {
                    case "detect":
                        Console.WriteLine(game);
                        return 0;
                    case "probe":
                        Probe(game);
                        return 0;
                    case "extract":
                        return ExtractCmd(game, projectPath);
                    case "translate":
                        return TranslateCmd(projectPath);
                    case "apply":
                        return ApplyCmd(game, projectPath);
                    default:
                        Console.Error.WriteLine($"Comando desconocido: {args[0]}");
                        return 1;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Error: " + ex);
                return 2;
            }
        }

        private static int TranslateCmd(string projectPath)
        {
            var project = UolProject.Load(projectPath);
            var cachePath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(projectPath)), TranslationCache.FileName);
            var cache = TranslationCache.Open(cachePath);

            using (var cts = new CancellationTokenSource())
            using (var google = new GoogleFreeTranslator { OnWait = Console.WriteLine })
            {
                Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); Console.WriteLine("Cancelando…"); };
                var service = new TranslationService(google, cache, project.SourceLang, "es");
                var progress = new Progress<TranslationProgress>(p => Console.WriteLine($"  {p.Message}"));
                var sw = Stopwatch.StartNew();
                TranslationReport report;
                try
                {
                    report = service.TranslateAsync(project, progress, cts.Token).GetAwaiter().GetResult();
                }
                finally
                {
                    project.Save(projectPath);
                }
                Console.WriteLine($"Entradas traducidas: {report.EntriesTranslated}  para revisar: {report.EntriesNeedReview}");
                Console.WriteLine($"Líneas: {report.LinesRequested} pedidas, {report.LinesFromCache} de caché · {report.Requests} peticiones · {sw.Elapsed.TotalSeconds:0} s");
            }
            return 0;
        }

        private static int ApplyCmd(GameInfo game, string projectPath)
        {
            var project = UolProject.Load(projectPath);
            var report = XUnityWriter.Write(game, project);
            Console.WriteLine($"Escritas {report.Written} traducciones en {report.OutputPath}");
            if (report.SkippedUntranslated > 0)
                Console.WriteLine($"  {report.SkippedUntranslated} entradas sin traducir (quedan en inglés)");
            if (report.SkippedUnsafeKey > 0)
                Console.WriteLine($"  {report.SkippedUnsafeKey} omitidas por empezar con r: o sr:");
            return 0;
        }

        private static int ExtractCmd(GameInfo game, string output)
        {
            Console.WriteLine(game);
            var project = File.Exists(output) ? UolProject.Load(output) : null;

            var sw = Stopwatch.StartNew();
            project = GameExtractor.Extract(game, project, out var report, Console.WriteLine);
            project.Save(output);
            sw.Stop();

            Console.WriteLine();
            Console.WriteLine($"Componentes leídos: {report.ComponentsRead}  errores de lectura: {report.ReadErrors}");
            Console.WriteLine($"TextAssets: {report.TextAssets.Count}");
            foreach (var t in report.TextAssets.Take(20))
                Console.WriteLine("  " + t);
            Console.WriteLine($"Textos únicos: {project.Entries.Count}  → a traducir: {report.ToTranslate}  descartados: {report.Skipped}");
            Console.WriteLine($"Guardado en {output} ({sw.Elapsed.TotalSeconds:0.0} s)");
            return 0;
        }

        private static void Probe(GameInfo game)
        {
            Console.WriteLine(game);
            var am = new AssetsManager();
            foreach (var path in UOL.Core.Extract.UnityAssets.AssetsTextExtractor.FindSerializedFiles(game.DataDir))
            {
                var inst = am.LoadAssetsFile(path, false);
                var meta = inst.file.Metadata;
                var mbs = inst.file.GetAssetsOfType(AssetClassID.MonoBehaviour);
                Console.WriteLine($"{Path.GetFileName(path),-28} v{inst.file.Header.Version} typetree={meta.TypeTreeEnabled} unity={meta.UnityVersion} assets={meta.AssetInfos.Count} monobehaviours={mbs.Count}");
            }
        }
    }
}
