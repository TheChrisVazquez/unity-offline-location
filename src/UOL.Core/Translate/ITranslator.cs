using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UOL.Core.Translate
{
    /// <summary>
    /// Motor de traducción. Recibe líneas sueltas (sin saltos de línea dentro) y devuelve
    /// exactamente una traducción por línea, en el mismo orden.
    /// En la v1 solo existe <see cref="GoogleFreeTranslator"/>; más adelante: motores con token
    /// (DeepL, Google Cloud, OpenAI/Claude) y servidores locales (LibreTranslate, Ollama…).
    /// </summary>
    public interface ITranslator : IDisposable
    {
        string Name { get; }

        /// <summary>Máximo de caracteres a enviar en una petición.</summary>
        int MaxCharsPerRequest { get; }

        Task<IList<string>> TranslateLinesAsync(IList<string> lines, string from, string to, CancellationToken ct);
    }

    /// <summary>El motor devolvió un número de líneas distinto al enviado: hay que partir el lote.</summary>
    public sealed class LineCountMismatchException : Exception
    {
        public LineCountMismatchException(int expected, int actual)
            : base($"Se enviaron {expected} líneas y volvieron {actual}.") { }
    }
}
