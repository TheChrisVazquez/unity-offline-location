using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UOL.Core.Translate
{
    /// <summary>
    /// Marcadores que no deben traducirse ni perderse: etiquetas de rich text, placeholders de formato
    /// y tabuladores. Permite validarlos y, si hace falta, enmascararlos con tokens "ZMAZ", "ZMBZ"…
    /// que Google deja intactos.
    /// </summary>
    public static class Placeholders
    {
        private static readonly Regex MarkerRegex = new Regex(
            @"</?[a-zA-Z][^<>]*>" +                         // <color=#fff>, </b>, <sprite=1>
            @"|\{[^{}\s]{0,30}\}" +                         // {0}, {name}, {1:0.00}
            @"|%(?:\d+\$)?[-+ #0]*\d*(?:\.\d+)?[sdfiuxXc@]" + // %s, %d, %1$s, %.2f
            @"|\t",
            RegexOptions.Compiled);

        private static readonly Regex TokenRegex = new Regex(@"ZM([A-Z]+)Z", RegexOptions.Compiled);

        /// <summary>Lista ordenada de los marcadores de una línea.</summary>
        public static List<string> Find(string line) =>
            MarkerRegex.Matches(line).Cast<Match>().Select(m => m.Value).ToList();

        public static bool HasMarkers(string line) => MarkerRegex.IsMatch(line);

        /// <summary>true si la traducción contiene exactamente los mismos marcadores (en cualquier orden).</summary>
        public static bool SameMarkers(string source, string translation)
        {
            var a = Find(source);
            var b = Find(translation);
            if (a.Count != b.Count)
                return false;
            a.Sort(System.StringComparer.Ordinal);
            b.Sort(System.StringComparer.Ordinal);
            return a.SequenceEqual(b);
        }

        public sealed class Masked
        {
            public string Text;
            public List<Token> Tokens = new List<Token>();
        }

        public sealed class Token
        {
            public string Name;
            public string Value;
            public bool SpaceBefore;
            public bool SpaceAfter;
        }

        /// <summary>
        /// Sustituye cada marcador por " ZMxZ " (con espacios, para que la palabra vecina se traduzca)
        /// y recuerda si el original tenía espacio a cada lado.
        /// </summary>
        public static Masked Mask(string line)
        {
            var masked = new Masked();
            var sb = new StringBuilder();
            int last = 0;
            foreach (Match m in MarkerRegex.Matches(line))
            {
                sb.Append(line, last, m.Index - last);
                var token = new Token
                {
                    Name = "ZM" + Letters(masked.Tokens.Count) + "Z",
                    Value = m.Value,
                    SpaceBefore = m.Index > 0 && char.IsWhiteSpace(line[m.Index - 1]),
                    SpaceAfter = m.Index + m.Length < line.Length && char.IsWhiteSpace(line[m.Index + m.Length])
                };
                masked.Tokens.Add(token);
                sb.Append(token.SpaceBefore ? "" : " ").Append(token.Name).Append(token.SpaceAfter ? "" : " ");
                last = m.Index + m.Length;
            }
            sb.Append(line, last, line.Length - last);
            masked.Text = sb.ToString().Trim();
            return masked;
        }

        /// <summary>Restaura los marcadores. Devuelve null si falta o sobra algún token.</summary>
        public static string Unmask(string translated, Masked masked)
        {
            var found = TokenRegex.Matches(translated).Cast<Match>().Select(m => m.Value).ToList();
            if (found.Count != masked.Tokens.Count || found.Distinct().Count() != found.Count)
                return null;
            var result = translated;
            foreach (var token in masked.Tokens)
            {
                if (!found.Contains(token.Name))
                    return null;
                // Quita los espacios que añadimos alrededor del token, si el original no los tenía
                var pattern = (token.SpaceBefore ? "" : @"\s?") + Regex.Escape(token.Name) + (token.SpaceAfter ? "" : @"\s?");
                result = new Regex(pattern).Replace(result, token.Value.Replace("$", "$$"), 1);
            }
            return result;
        }

        /// <summary>0 → A, 25 → Z, 26 → BA…</summary>
        private static string Letters(int index)
        {
            var s = "";
            do
            {
                s = (char)('A' + index % 26) + s;
                index /= 26;
            } while (index > 0);
            return s;
        }
    }
}
