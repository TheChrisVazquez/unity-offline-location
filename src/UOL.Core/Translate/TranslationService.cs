using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UOL.Core.Project;

namespace UOL.Core.Translate
{
    public sealed class TranslationProgress
    {
        public int LinesDone { get; set; }
        public int LinesTotal { get; set; }
        public string Message { get; set; }
    }

    public sealed class TranslationReport
    {
        public int EntriesTranslated { get; set; }
        public int EntriesNeedReview { get; set; }
        public int LinesFromCache { get; set; }
        public int LinesRequested { get; set; }
        public int Requests { get; set; }
    }

    /// <summary>
    /// Traduce las entradas pendientes de un proyecto:
    /// 1. parte cada texto en líneas (Google conserva una línea por línea, así se pueden mandar lotes);
    /// 2. quita duplicados y lo que ya está en caché;
    /// 3. envía lotes; si un lote devuelve otro número de líneas, lo parte a la mitad;
    /// 4. valida marcadores; si se pierde alguno, reintenta esa línea enmascarada;
    /// 5. aplica la corrección a español latino y rellena la entrada.
    /// Se puede cancelar en cualquier momento: la caché se guarda tras cada lote.
    /// </summary>
    public sealed class TranslationService
    {
        private readonly ITranslator _translator;
        private readonly TranslationCache _cache;
        private readonly string _from;
        private readonly string _to;
        private TranslationReport _report;

        /// <param name="from">Código de origen para el motor ("en").</param>
        /// <param name="to">Código de destino para el motor ("es"; Google no tiene "es-419").</param>
        public TranslationService(ITranslator translator, TranslationCache cache, string from, string to)
        {
            _translator = translator;
            _cache = cache;
            _from = from;
            _to = to;
        }

        public async Task<TranslationReport> TranslateAsync(UolProject project, IProgress<TranslationProgress> progress, CancellationToken ct)
        {
            _report = new TranslationReport();
            var entries = project.Entries
                // Las traducciones automáticas se recalculan siempre desde la caché (sin peticiones nuevas),
                // así los cambios en el post-procesado se aplican. Las revisadas a mano no se tocan.
                .Where(e => e.Status == EntryStatus.Pending || e.Status == EntryStatus.Machine)
                .ToList();

            var needed = entries
                .SelectMany(e => SplitLines(e.Source))
                .Select(l => l.Trim())
                .Where(NeedsTranslation)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var missing = needed.Where(l => !_cache.TryGet(_from, _to, l, out _)).ToList();
            _report.LinesFromCache = needed.Count - missing.Count;
            int done = _report.LinesFromCache;
            progress?.Report(new TranslationProgress { LinesDone = done, LinesTotal = needed.Count, Message = $"{missing.Count} líneas por traducir ({_report.LinesFromCache} en caché)" });

            try
            {
                foreach (var batch in MakeBatches(missing, _translator.MaxCharsPerRequest))
                {
                    ct.ThrowIfCancellationRequested();
                    await TranslateBatchAsync(batch, ct).ConfigureAwait(false);
                    _cache.Save();
                    done += batch.Count;
                    progress?.Report(new TranslationProgress { LinesDone = done, LinesTotal = needed.Count, Message = $"{done}/{needed.Count} líneas" });
                }
            }
            finally
            {
                _cache.Save();
                FillEntries(entries);
            }
            return _report;
        }

        private async Task TranslateBatchAsync(List<string> batch, CancellationToken ct)
        {
            IList<string> result;
            try
            {
                _report.Requests++;
                _report.LinesRequested += batch.Count;
                result = await _translator.TranslateLinesAsync(batch, _from, _to, ct).ConfigureAwait(false);
            }
            catch (LineCountMismatchException) when (batch.Count > 1)
            {
                // El motor juntó o partió líneas: se prueba con mitades
                int half = batch.Count / 2;
                await TranslateBatchAsync(batch.GetRange(0, half), ct).ConfigureAwait(false);
                await TranslateBatchAsync(batch.GetRange(half, batch.Count - half), ct).ConfigureAwait(false);
                return;
            }

            for (int i = 0; i < batch.Count; i++)
            {
                var source = batch[i];
                var translated = result[i].Trim();
                if (Placeholders.SameMarkers(source, translated))
                {
                    _cache.Set(_from, _to, source, translated);
                    continue;
                }
                // Se perdió o cambió algún marcador: reintento con tokens ZMxZ
                var retry = await TranslateMaskedAsync(source, ct).ConfigureAwait(false);
                if (retry != null)
                    _cache.Set(_from, _to, source, retry);
                // si también falla, no se guarda: la entrada quedará para revisión
            }
        }

        private async Task<string> TranslateMaskedAsync(string source, CancellationToken ct)
        {
            var masked = Placeholders.Mask(source);
            _report.Requests++;
            IList<string> result;
            try
            {
                result = await _translator.TranslateLinesAsync(new[] { masked.Text }, _from, _to, ct).ConfigureAwait(false);
            }
            catch (LineCountMismatchException)
            {
                return null;
            }
            var restored = Placeholders.Unmask(result[0].Trim(), masked);
            return restored != null && Placeholders.SameMarkers(source, restored) ? restored : null;
        }

        private void FillEntries(List<TextEntry> entries)
        {
            foreach (var entry in entries)
            {
                var lines = SplitLines(entry.Source);
                var output = new List<string>(lines.Count);
                bool complete = true;
                foreach (var line in lines)
                {
                    var core = line.Trim();
                    if (!NeedsTranslation(core))
                    {
                        output.Add(line);
                        continue;
                    }
                    if (!_cache.TryGet(_from, _to, core, out var raw))
                    {
                        complete = false;
                        break;
                    }
                    // Conserva los espacios de los extremos de la línea original
                    int lead = line.Length - line.TrimStart().Length;
                    int trail = line.Length - line.TrimEnd().Length;
                    var fixedLine = LatamPostProcessor.Apply(NameKeeper.Apply(core, raw));
                    fixedLine = MatchInitialCase(core, fixedLine);
                    // Google añade a veces un punto final que el original no tenía
                    if (fixedLine.EndsWith(".", StringComparison.Ordinal) && !fixedLine.EndsWith("..", StringComparison.Ordinal) &&
                        !core.EndsWith(".", StringComparison.Ordinal))
                        fixedLine = fixedLine.Substring(0, fixedLine.Length - 1);
                    output.Add(line.Substring(0, lead) + fixedLine + line.Substring(line.Length - trail));
                }

                if (complete)
                {
                    entry.Translation = string.Join("\n", output);
                    entry.Status = EntryStatus.Machine;
                    _report.EntriesTranslated++;
                }
                else if (_cache != null)
                {
                    entry.Note = AppendNote(entry.Note, "revisar: no se pudo traducir conservando los marcadores");
                    _report.EntriesNeedReview++;
                }
            }
        }

        /// <summary>
        /// Google pone en minúscula líneas sueltas como "Love," → "amor,". Si la línea original empieza
        /// con mayúscula, la traducción también (saltando ¿ ¡ " y etiquetas).
        /// </summary>
        internal static string MatchInitialCase(string source, string translated)
        {
            var src = Extract.TextHeuristics.StripTags(source).TrimStart();
            if (src.Length == 0 || !char.IsUpper(src[0]))
                return translated;
            int i = 0;
            while (i < translated.Length)
            {
                char c = translated[i];
                if (c == '<')
                {
                    int close = translated.IndexOf('>', i);
                    if (close < 0) break;
                    i = close + 1;
                    continue;
                }
                if (char.IsLetter(c))
                {
                    if (char.IsLower(c))
                        return translated.Substring(0, i) + char.ToUpperInvariant(c) + translated.Substring(i + 1);
                    return translated;
                }
                if (char.IsDigit(c))
                    return translated;
                i++;
            }
            return translated;
        }

        private static string AppendNote(string note, string add) =>
            string.IsNullOrEmpty(note) ? add : note.Contains(add) ? note : note + " | " + add;

        /// <summary>
        /// Una línea necesita traducción si tiene alguna letra fuera de las etiquetas y no es un
        /// nombre de usuario (una sola palabra en minúsculas, como "smilingflame" o "big_ounce" en créditos).
        /// </summary>
        internal static bool NeedsTranslation(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return false;
            var stripped = Extract.TextHeuristics.StripTags(line).Trim();
            if (!stripped.Any(char.IsLetter))
                return false;
            if (UsernameLike.IsMatch(stripped))
                return false;
            return true;
        }

        private static readonly System.Text.RegularExpressions.Regex UsernameLike =
            new System.Text.RegularExpressions.Regex(@"^[a-z0-9_.\-]{3,}$");

        internal static List<string> SplitLines(string text) =>
            text.Replace("\r\n", "\n").Split('\n').ToList();

        private static IEnumerable<List<string>> MakeBatches(List<string> lines, int maxChars)
        {
            var batch = new List<string>();
            int size = 0;
            foreach (var line in lines)
            {
                if (batch.Count > 0 && size + line.Length + 1 > maxChars)
                {
                    yield return batch;
                    batch = new List<string>();
                    size = 0;
                }
                batch.Add(line);
                size += line.Length + 1;
            }
            if (batch.Count > 0)
                yield return batch;
        }
    }
}
