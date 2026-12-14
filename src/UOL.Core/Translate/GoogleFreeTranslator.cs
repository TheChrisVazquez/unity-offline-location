using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace UOL.Core.Translate
{
    /// <summary>
    /// Endpoint gratuito y no oficial de Google Translate (client=gtx). Sin clave.
    /// Puede cambiar o limitar peticiones sin aviso: por eso hay pausas, reintentos y caché.
    /// Las líneas se envían juntas separadas por "\n"; Google conserva una línea por línea.
    /// </summary>
    public sealed class GoogleFreeTranslator : ITranslator
    {
        private const string Endpoint = "https://translate.googleapis.com/translate_a/single";

        private readonly HttpClient _http;
        private readonly Random _random = new Random();
        private DateTime _lastRequest = DateTime.MinValue;

        /// <summary>Pausa mínima entre peticiones.</summary>
        public TimeSpan MinDelay { get; set; } = TimeSpan.FromSeconds(1.2);

        public int MaxRetries { get; set; } = 6;

        public string Name => "Google Translate (gratis)";

        public int MaxCharsPerRequest => 4000;

        /// <summary>Se llama cuando hay que esperar por límite de peticiones (segundos de espera).</summary>
        public Action<string> OnWait { get; set; }

        public GoogleFreeTranslator()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        }

        public async Task<IList<string>> TranslateLinesAsync(IList<string> lines, string from, string to, CancellationToken ct)
        {
            if (lines.Count == 0)
                return new List<string>();
            if (lines.Any(l => l.IndexOf('\n') >= 0 || l.IndexOf('\r') >= 0))
                throw new ArgumentException("Las líneas no pueden contener saltos de línea.");

            var query = string.Join("\n", lines);
            var url = $"{Endpoint}?client=gtx&sl={Uri.EscapeDataString(from)}&tl={Uri.EscapeDataString(to)}&dt=t";
            var json = await PostWithRetriesAsync(url, query, ct).ConfigureAwait(false);

            // Respuesta: [[["traducción","original",...], ...], ...]. Se concatenan los segmentos.
            var root = JArray.Parse(json);
            var sb = new StringBuilder();
            if (root.Count > 0 && root[0] is JArray segments)
            {
                foreach (var seg in segments)
                {
                    if (seg is JArray s && s.Count > 0 && s[0].Type == JTokenType.String)
                        sb.Append((string)s[0]);
                }
            }

            var result = sb.ToString().Replace("\r\n", "\n").Split('\n');
            // Google a veces añade un salto final; se ignora si sobra exactamente uno vacío
            if (result.Length == lines.Count + 1 && result[result.Length - 1].Length == 0)
                result = result.Take(lines.Count).ToArray();
            if (result.Length != lines.Count)
                throw new LineCountMismatchException(lines.Count, result.Length);
            return result;
        }

        private async Task<string> PostWithRetriesAsync(string url, string query, CancellationToken ct)
        {
            for (int attempt = 0; ; attempt++)
            {
                await ThrottleAsync(ct).ConfigureAwait(false);
                try
                {
                    using (var content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("q", query) }))
                    using (var response = await _http.PostAsync(url, content, ct).ConfigureAwait(false))
                    {
                        _lastRequest = DateTime.UtcNow;
                        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if (response.IsSuccessStatusCode && body.StartsWith("[", StringComparison.Ordinal))
                            return body;

                        var code = (int)response.StatusCode;
                        bool retryable = code == 429 || code >= 500 || !body.StartsWith("[", StringComparison.Ordinal);
                        if (!retryable || attempt >= MaxRetries)
                            throw new HttpRequestException($"Google respondió {code}: {Truncate(body, 200)}");
                    }
                }
                catch (TaskCanceledException) when (!ct.IsCancellationRequested && attempt < MaxRetries)
                {
                    // timeout: se reintenta
                }
                catch (HttpRequestException) when (attempt < MaxRetries && !ct.IsCancellationRequested)
                {
                    // error de red: se reintenta
                }

                var wait = TimeSpan.FromSeconds(Math.Min(120, 3 * Math.Pow(2, attempt)) + _random.NextDouble() * 2);
                OnWait?.Invoke($"Google pidió esperar; reintento {attempt + 1}/{MaxRetries} en {wait.TotalSeconds:0} s");
                await Task.Delay(wait, ct).ConfigureAwait(false);
            }
        }

        private async Task ThrottleAsync(CancellationToken ct)
        {
            var jitter = TimeSpan.FromMilliseconds(_random.Next(0, 600));
            var elapsed = DateTime.UtcNow - _lastRequest;
            var wait = MinDelay + jitter - elapsed;
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, ct).ConfigureAwait(false);
        }

        private static string Truncate(string s, int max) => s == null || s.Length <= max ? s : s.Substring(0, max) + "…";

        public void Dispose() => _http.Dispose();
    }
}
