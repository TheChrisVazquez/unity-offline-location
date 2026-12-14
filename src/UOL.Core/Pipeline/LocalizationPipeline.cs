using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UOL.Core.Apply;
using UOL.Core.Extract;
using UOL.Core.Game;
using UOL.Core.Project;
using UOL.Core.Translate;

namespace UOL.Core.Pipeline
{
    public enum PipelineStage
    {
        Extract,
        Translate,
        Apply
    }

    /// <summary>Qué le falta a un juego para poder traducirlo.</summary>
    public enum Readiness
    {
        Ready,
        Il2CppNotSupported,
        XUnityNotInstalled,
        XUnityNeedsFirstRun
    }

    public sealed class PipelineResult
    {
        public ExtractionReport Extraction { get; set; }
        public TranslationReport Translation { get; set; }
        public ApplyReport Apply { get; set; }
        public List<string> ConfigChanges { get; set; } = new List<string>();
    }

    public sealed class RestoreResult
    {
        public string DeletedFile { get; set; }
        public bool ConfigRestored { get; set; }
    }

    /// <summary>
    /// Flujo completo para un juego: extraer → traducir → aplicar, y restaurar.
    /// Lo usan tanto la consola (uol.exe) como la interfaz gráfica.
    /// </summary>
    public sealed class LocalizationPipeline
    {
        public GameInfo Game { get; }
        public string ProjectPath { get; }
        public string CachePath { get; }

        /// <summary>Mensajes para mostrar al usuario.</summary>
        public Action<string> Log { get; set; } = _ => { };

        /// <summary>Se llama al empezar cada etapa.</summary>
        public Action<PipelineStage> StageChanged { get; set; } = _ => { };

        public LocalizationPipeline(GameInfo game, string projectPath = null)
        {
            Game = game;
            ProjectPath = projectPath ?? Path.Combine(game.RootDir, UolProject.FileName);
            CachePath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(ProjectPath)), TranslationCache.FileName);
        }

        // -----------------------------------------------------------------------------------------
        // Estado del juego
        // -----------------------------------------------------------------------------------------

        public static Readiness CheckReadiness(GameInfo game)
        {
            if (game.Backend != ScriptingBackend.Mono)
                return Readiness.Il2CppNotSupported;
            switch (XUnityConfig.GetState(game))
            {
                case XUnityState.NotInstalled: return Readiness.XUnityNotInstalled;
                case XUnityState.InstalledNoConfig: return Readiness.XUnityNeedsFirstRun;
                default: return Readiness.Ready;
            }
        }

        public static string DescribeReadiness(Readiness r)
        {
            switch (r)
            {
                case Readiness.Ready:
                    return "XUnity está instalado y listo.";
                case Readiness.Il2CppNotSupported:
                    return "Este juego usa IL2CPP. Por ahora solo se admiten juegos Mono.";
                case Readiness.XUnityNotInstalled:
                    return "XUnity.AutoTranslator no está instalado en este juego. Instálalo primero (README, paso 1) y abre el juego una vez.";
                case Readiness.XUnityNeedsFirstRun:
                    return "XUnity está instalado pero falta su configuración. Abre el juego una vez, ciérralo y vuelve aquí.";
                default:
                    return r.ToString();
            }
        }

        /// <summary>Ruta del archivo de traducciones que lee XUnity.</summary>
        public string OutputFilePath =>
            Path.Combine(XUnityWriter.GetTranslationRoot(Game), "es", "Text", XUnityWriter.FileName);

        /// <summary>Número de traducciones del archivo ya aplicado, o -1 si no existe.</summary>
        public int CountAppliedTranslations()
        {
            if (!File.Exists(OutputFilePath))
                return -1;
            return File.ReadLines(OutputFilePath).Count(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal));
        }

        // -----------------------------------------------------------------------------------------
        // Etapas
        // -----------------------------------------------------------------------------------------

        public UolProject Extract(out ExtractionReport report, bool verbose = false)
        {
            StageChanged(PipelineStage.Extract);
            var project = File.Exists(ProjectPath) ? UolProject.Load(ProjectPath) : null;
            project = GameExtractor.Extract(Game, project, out report, verbose ? Log : null);
            project.Save(ProjectPath);
            Log($"Textos únicos: {project.Entries.Count} → a traducir: {report.ToTranslate}, descartados: {report.Skipped}");
            return project;
        }

        public async Task<TranslationReport> TranslateAsync(IProgress<TranslationProgress> progress, CancellationToken ct)
        {
            StageChanged(PipelineStage.Translate);
            var project = UolProject.Load(ProjectPath);
            var cache = TranslationCache.Open(CachePath);
            using (var google = new GoogleFreeTranslator { OnWait = m => Log(m) })
            {
                var service = new TranslationService(google, cache, project.SourceLang, "es");
                try
                {
                    var report = await service.TranslateAsync(project, progress, ct).ConfigureAwait(false);
                    Log($"Traducidas: {report.EntriesTranslated}, para revisar: {report.EntriesNeedReview} " +
                        $"({report.LinesRequested} líneas pedidas, {report.LinesFromCache} de caché, {report.Requests} peticiones)");
                    return report;
                }
                finally
                {
                    project.Save(ProjectPath);
                }
            }
        }

        public ApplyReport Apply(List<string> configChanges = null)
        {
            StageChanged(PipelineStage.Apply);
            var project = UolProject.Load(ProjectPath);

            if (XUnityConfig.GetState(Game) == XUnityState.Ready)
            {
                var changes = XUnityConfig.ConfigureOffline(Game);
                configChanges?.AddRange(changes);
                if (changes.Count > 0)
                {
                    Log("Configuración de XUnity ajustada a modo offline (copia en Config.ini" + XUnityConfig.BackupSuffix + "):");
                    foreach (var c in changes)
                        Log("  " + c);
                }
            }
            else
            {
                Log("Aviso: no se encontró la configuración de XUnity; abre el juego una vez y vuelve a aplicar.");
            }

            var report = XUnityWriter.Write(Game, project);
            if (report.SkippedUntranslated > 0)
                Log($"{report.SkippedUntranslated} entradas sin traducir (quedan en inglés)");
            if (report.SkippedUnsafeKey > 0)
                Log($"{report.SkippedUnsafeKey} omitidas por empezar con r: o sr:");
            return report;
        }

        /// <summary>Extraer → traducir → aplicar. Lanza OperationCanceledException si se cancela.</summary>
        public async Task<PipelineResult> RunAllAsync(IProgress<TranslationProgress> progress, CancellationToken ct)
        {
            var readiness = CheckReadiness(Game);
            if (readiness != Readiness.Ready)
                throw new InvalidOperationException(DescribeReadiness(readiness));

            var result = new PipelineResult();
            // La extracción es trabajo de CPU: fuera del hilo de la interfaz
            result.Extraction = await Task.Run(() =>
            {
                Extract(out var r);
                return r;
            }, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            result.Translation = await TranslateAsync(progress, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            result.Apply = Apply(result.ConfigChanges);
            return result;
        }

        /// <summary>Quita el archivo de traducciones y devuelve la configuración original de XUnity.</summary>
        public RestoreResult Restore()
        {
            var result = new RestoreResult();
            if (File.Exists(OutputFilePath))
            {
                File.Delete(OutputFilePath);
                result.DeletedFile = OutputFilePath;
            }
            result.ConfigRestored = XUnityConfig.RestoreOriginal(Game);
            return result;
        }
    }
}
