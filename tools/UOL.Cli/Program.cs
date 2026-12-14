using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using AssetsTools.NET.Extra;
using UOL.Core.Apply;
using UOL.Core.Extract;
using UOL.Core.Game;
using UOL.Core.Pipeline;
using UOL.Core.Project;
using UOL.Core.Translate;

namespace UOL.Cli
{
    /// <summary>
    /// Herramienta de consola. Uso sencillo: arrastrar la carpeta del juego sobre uol.exe
    /// (o abrirlo y arrastrar la carpeta a la ventana). Hace extraer → traducir → aplicar.
    /// </summary>
    internal static class Program
    {
        private static bool _interactive;

        private static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.InputEncoding = System.Text.Encoding.UTF8;
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            Console.WriteLine($"Unity Offline Localization v{version.Major}.{version.Minor}.{version.Build} — inglés → español latino");
            Console.WriteLine();

            try
            {
                // Doble clic: si uol.exe está dentro de la carpeta de un juego, lo propone; si no, pide la carpeta.
                // Arrastrar la carpeta sobre el exe: llega como único argumento.
                if (args.Length == 0)
                {
                    _interactive = true;
                    var nearby = FindGameNearby();
                    if (nearby != null)
                    {
                        Console.WriteLine("Juego encontrado en esta carpeta:");
                        Console.WriteLine("  " + nearby);
                        WritePath("  ", nearby.ExePath);
                        Console.WriteLine();
                        if (AskYesNo("¿Es este el juego que quieres traducir? (s/n): "))
                            return Finish(RunAll(nearby, null));
                        Console.WriteLine();
                    }
                    Console.WriteLine("Arrastra aquí la carpeta del juego (o su .exe) y pulsa Enter:");
                    Console.Write("> ");
                    var path = Console.ReadLine();
                    if (string.IsNullOrWhiteSpace(path))
                        return Finish(1);
                    return Finish(RunAll(GameDetector.Detect(path), null));
                }
                if (args.Length == 1 && (Directory.Exists(args[0]) || File.Exists(args[0])))
                {
                    _interactive = true;
                    return Finish(RunAll(GameDetector.Detect(args[0]), null));
                }
                if (args.Length < 2)
                {
                    PrintUsage();
                    return 1;
                }

                var game = GameDetector.Detect(args[1]);
                var projectPath = args.Length > 2 ? args[2] : null;
                switch (args[0])
                {
                    case "all": return RunAll(game, projectPath);
                    case "detect": Console.WriteLine(game); return 0;
                    case "probe": Probe(game); return 0;
                    case "extract": return ExtractCmd(game, projectPath);
                    case "translate": return TranslateCmd(game, projectPath);
                    case "apply": return ApplyCmd(game, projectPath);
                    case "restore": return RestoreCmd(game);
                    default:
                        Console.Error.WriteLine($"Comando desconocido: {args[0]}");
                        PrintUsage();
                        return 1;
                }
            }
            catch (GameDetectionException ex)
            {
                Console.Error.WriteLine("No parece un juego de Unity: " + ex.Message);
                return Finish(2);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Error: " + ex.Message);
                Console.Error.WriteLine(ex);
                return Finish(2);
            }
        }

        private static void PrintUsage()
        {
            Console.WriteLine("Uso sencillo: arrastra la carpeta del juego sobre uol.exe.");
            Console.WriteLine();
            Console.WriteLine("Comandos:");
            Console.WriteLine("  uol all       <juego> [proyecto.json]   extraer + traducir + aplicar");
            Console.WriteLine("  uol extract   <juego> [proyecto.json]");
            Console.WriteLine("  uol translate <juego> [proyecto.json]");
            Console.WriteLine("  uol apply     <juego> [proyecto.json]");
            Console.WriteLine("  uol restore   <juego>                   deja la configuración de XUnity como estaba");
            Console.WriteLine("  uol detect    <juego>");
        }

        private static int Finish(int code)
        {
            if (_interactive)
            {
                Console.WriteLine();
                Console.WriteLine("Pulsa Enter para cerrar.");
                Console.ReadLine();
            }
            return code;
        }

        /// <summary>
        /// Busca un juego Unity en la carpeta de uol.exe y en la carpeta actual
        /// (un .exe con su carpeta &lt;nombre&gt;_Data al lado).
        /// </summary>
        private static GameInfo FindGameNearby()
        {
            var dirs = new[] { AppDomain.CurrentDomain.BaseDirectory, Environment.CurrentDirectory }
                .Select(d => Path.GetFullPath(d).TrimEnd('\\', '/'))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in dirs)
            {
                try
                {
                    return GameDetector.Detect(dir);
                }
                catch (GameDetectionException)
                {
                    // no hay juego aquí
                }
            }
            return null;
        }

        /// <summary>Pregunta s/n. Enter vacío cuenta como sí; si se cierra la entrada, no.</summary>
        private static bool AskYesNo(string question)
        {
            while (true)
            {
                Console.Write(question);
                var answer = Console.ReadLine();
                if (answer == null)
                    return false;
                answer = answer.Trim().ToLowerInvariant();
                if (answer == "" || answer == "s" || answer == "si" || answer == "sí" || answer == "y" || answer == "yes")
                    return true;
                if (answer == "n" || answer == "no")
                    return false;
                Console.WriteLine("  Responde s o n.");
            }
        }

        /// <summary>Escribe un texto seguido de una ruta en color, para que se distinga.</summary>
        private static void WritePath(string prefix, string path)
        {
            Console.Write(prefix);
            var previous = Console.ForegroundColor;
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.Write(path);
            Console.ForegroundColor = previous;
            Console.WriteLine();
        }

        private static string DefaultProjectPath(GameInfo game, string projectPath) =>
            projectPath ?? Path.Combine(game.RootDir, UolProject.FileName);

        private static LocalizationPipeline MakePipeline(GameInfo game, string projectPath, bool indent = true) =>
            new LocalizationPipeline(game, projectPath)
            {
                Log = m => Console.WriteLine((indent ? "  " : "") + m)
            };

        private static int RunAll(GameInfo game, string projectPath)
        {
            Console.WriteLine("Juego: " + game);
            var readiness = LocalizationPipeline.CheckReadiness(game);
            if (readiness != Readiness.Ready)
            {
                Console.WriteLine();
                Console.WriteLine(LocalizationPipeline.DescribeReadiness(readiness));
                return readiness == Readiness.Il2CppNotSupported ? 3 : 4;
            }

            Console.WriteLine();
            Console.WriteLine("[1/3] Extrayendo textos…");
            int code = ExtractCmd(game, projectPath, quiet: true);
            if (code != 0) return code;
            Console.WriteLine();
            Console.WriteLine("[2/3] Traduciendo con Google Translate (gratis)…");
            code = TranslateCmd(game, projectPath);
            if (code != 0) return code;
            Console.WriteLine();
            Console.WriteLine("[3/3] Aplicando en XUnity…");
            code = ApplyCmd(game, projectPath);
            if (code != 0) return code;
            Console.WriteLine();
            Console.WriteLine("Listo. Abre el juego normalmente: los textos saldrán en español, sin internet ni demoras.");
            return 0;
        }

        private static int ExtractCmd(GameInfo game, string projectPath, bool quiet = false)
        {
            if (!quiet)
                Console.WriteLine(game);
            var pipeline = MakePipeline(game, projectPath, indent: quiet);
            var sw = Stopwatch.StartNew();
            pipeline.Extract(out var report, verbose: !quiet);
            Console.WriteLine($"  ({sw.Elapsed.TotalSeconds:0.0} s)");
            if (!quiet)
            {
                Console.WriteLine($"Componentes leídos: {report.ComponentsRead}  errores de lectura: {report.ReadErrors}");
                Console.WriteLine($"TextAssets: {report.TextAssets.Count}");
                foreach (var t in report.TextAssets.Take(20))
                    Console.WriteLine("  " + t);
                WritePath("Guardado en ", pipeline.ProjectPath);
            }
            return 0;
        }

        private static int TranslateCmd(GameInfo game, string projectPath)
        {
            var pipeline = MakePipeline(game, projectPath);
            using (var cts = new CancellationTokenSource())
            {
                Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); Console.WriteLine("  Cancelando… (lo traducido queda guardado)"); };
                var progress = new Progress<TranslationProgress>(p => Console.WriteLine($"  {p.Message}"));
                var sw = Stopwatch.StartNew();
                try
                {
                    pipeline.TranslateAsync(progress, cts.Token).GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    Console.WriteLine("  Cancelado. Vuelve a ejecutarlo para continuar donde quedó.");
                    return 5;
                }
                Console.WriteLine($"  ({sw.Elapsed.TotalSeconds:0} s)");
            }
            return 0;
        }

        private static int ApplyCmd(GameInfo game, string projectPath)
        {
            var report = MakePipeline(game, projectPath).Apply();
            WritePath($"  Escritas {report.Written} traducciones en ", report.OutputPath);
            return 0;
        }

        private static int RestoreCmd(GameInfo game)
        {
            var result = MakePipeline(game, null).Restore();
            if (result.DeletedFile != null)
                WritePath("Eliminado ", result.DeletedFile);
            Console.WriteLine(result.ConfigRestored
                ? "Configuración original de XUnity restaurada."
                : "No había copia de la configuración original.");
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
