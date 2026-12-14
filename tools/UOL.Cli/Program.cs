using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AssetsTools.NET.Extra;
using UOL.Core.Extract;
using UOL.Core.Game;
using UOL.Core.Project;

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
                Console.WriteLine("uol extract <juego> [salida.json]");
                return 1;
            }

            try
            {
                var game = GameDetector.Detect(args[1]);
                switch (args[0])
                {
                    case "detect":
                        Console.WriteLine(game);
                        return 0;
                    case "probe":
                        Probe(game);
                        return 0;
                    case "extract":
                        return ExtractCmd(game, args.Length > 2 ? args[2] : null);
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

        private static int ExtractCmd(GameInfo game, string output)
        {
            Console.WriteLine(game);
            output = output ?? Path.Combine(game.RootDir, UolProject.FileName);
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
