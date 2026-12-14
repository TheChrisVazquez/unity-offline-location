using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace UOL.Core.Extract
{
    /// <summary>
    /// Reglas para estimar si una cadena es texto que verá el jugador (0 = seguro que no, 1 = seguro que sí).
    /// </summary>
    public static class TextHeuristics
    {
        /// <summary>A partir de esta confianza la entrada se traduce; por debajo queda en Skip para revisión.</summary>
        public const double Threshold = 0.5;

        private static readonly Regex Identifier = new Regex(@"^[A-Za-z_][A-Za-z0-9_.\-]*$", RegexOptions.Compiled);
        private static readonly Regex InnerCaps = new Regex(@"[a-z][A-Z]|_|\d[A-Za-z]|[A-Za-z]\d", RegexOptions.Compiled);
        private static readonly Regex LogPrefix = new Regex(@"^[A-Z][A-Za-z0-9]+(\.[A-Za-z0-9]+)?: ", RegexOptions.Compiled);
        private static readonly Regex FileOrPath = new Regex(@"(^|[\\/])[\w\-]+\.(png|jpg|wav|ogg|mp3|prefab|asset|json|txt|csv|xml|dll|exe|unity|mat|fbx|shader|anim)\b|[\\/]\w", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex DimensionLike = new Regex(@"\d+(\.\d+)?x\d+(\.\d+)?", RegexOptions.Compiled);
        private static readonly Regex OnlyTags = new Regex(@"^(\s*<[^>]+>\s*)+$", RegexOptions.Compiled);

        /// <summary>Puntuación según la forma de la cadena, sin contexto.</summary>
        public static double ShapeScore(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
                return 0;
            var t = StripTags(s).Trim();
            if (t.Length == 0)
                return 0;
            if (!t.Any(char.IsLetter))
                return 0;
            if (OnlyTags.IsMatch(t))
                return 0;
            if (t.Length == 1)
                return 0.05;

            // Mensajes de log tipo "DialogueManager: no child named"
            if (LogPrefix.IsMatch(t))
                return 0.1;
            if (FileOrPath.IsMatch(t))
                return 0.05;
            if (DimensionLike.IsMatch(t))
                return 0.1;
            // Identificadores técnicos: "isOpen", "Player_Idle", "UnityEngine.UI"
            if (t.IndexOf(' ') < 0)
            {
                if (!Identifier.IsMatch(t))
                    return LooksLikeWordWithPunctuation(t) ? 0.6 : 0.2;
                if (InnerCaps.IsMatch(t) || t.Contains('.'))
                    return 0.08;
                if (char.IsLower(t[0]))
                    return 0.15;
                // Palabra suelta con mayúscula: "Back", "Confirm", "Grandma"
                return 0.55;
            }

            double score = 0.7;
            var last = t[t.Length - 1];
            if (".!?…\"'”)".IndexOf(last) >= 0)
                score += 0.2;
            if (char.IsUpper(t[0]) || t[0] == '¿' || t[0] == '¡' || t[0] == '"' || t[0] == '.')
                score += 0.05;
            // Mucho CamelCase dentro de una frase suele ser nombre de objeto/escena: "Elf Jumpscare Setup"
            var words = t.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var capitalized = words.Count(w => char.IsUpper(w[0]));
            if (words.Length >= 2 && capitalized == words.Length && ".!?".IndexOf(last) < 0)
                score -= 0.15;
            return Math.Max(0, Math.Min(1, score));
        }

        private static bool LooksLikeWordWithPunctuation(string t) =>
            char.IsLetter(t[0]) && ".!?…".IndexOf(t[t.Length - 1]) >= 0 && t.Count(char.IsLetter) >= t.Length - 2;

        private static readonly string[] TextFieldHints =
        {
            "text", "line", "dialog", "message", "msg", "title", "label", "prompt", "hint", "caption",
            "subtitle", "description", "desc", "tooltip", "objective", "task", "speaker", "displayname",
            "question", "answer", "option", "choice", "header", "body", "content", "note", "credit"
        };

        private static readonly string[] TechFieldHints =
        {
            "id", "key", "path", "tag", "anim", "trigger", "scene", "sound", "sfx", "clip", "layer",
            "shader", "prefab", "url", "file", "param", "guid", "bone", "state", "event", "method",
            "property", "axis", "input", "action", "button", "keyword", "resource", "folder", "ext"
        };

        /// <summary>Ajuste según el nombre del campo serializado (m_dialogueLines, sceneName…).</summary>
        public static double FieldNameFactor(string fieldName)
        {
            if (string.IsNullOrEmpty(fieldName))
                return 1;
            var n = fieldName.ToLowerInvariant();
            if (n.StartsWith("m_"))
                n = n.Substring(2);
            if (n == "name")
                return 0.6;
            // Se separa por palabras para no confundir "id" con "hidden" o "inside"
            var tokens = SplitWords(fieldName);
            // La última palabra manda: "creditsSceneName" es un nombre de escena, no un crédito
            var last = tokens.LastOrDefault(tok => tok != "name") ?? "";
            if (TechFieldHints.Contains(last))
                return 0.3;
            if (TextFieldHints.Any(n.Contains))
                return 1.25;
            if (tokens.Any(tok => TechFieldHints.Contains(tok)))
                return 0.3;
            return 1;
        }

        private static readonly string[] DisplayMethodHints =
        {
            "button", "objective", "show", "say", "speak", "dialog", "dialogue", "line", "message", "text",
            "label", "prompt", "hint", "title", "subtitle", "caption", "notify", "toast", "popup", "paper",
            "card", "note", "talk", "display", "write", "print", "tooltip", "menu", "option", "choice", "ask"
        };

        private static readonly string[] TechMethodHints =
        {
            "find", "child", "sprite", "load", "play", "sound", "audio", "anim", "tag", "layer", "shader",
            "material", "measure", "bone", "spawn", "instantiate", "prefab", "scene", "path", "key", "id",
            "texture", "mesh", "collider", "parse", "log", "hash", "trigger", "event", "invoke"
        };

        /// <summary>
        /// Ajuste según el método del juego que recibe la cadena: MakeButton / SetObjective sugieren texto
        /// visible; FindChild / Sprite sugieren un nombre interno. Devuelve 1 si no hay pistas.
        /// </summary>
        public static double MethodNameFactor(string methodName)
        {
            if (string.IsNullOrEmpty(methodName))
                return 1;
            var tokens = SplitWords(methodName);
            if (tokens.Any(t => TechMethodHints.Contains(t)))
                return 0.6;
            if (tokens.Any(t => DisplayMethodHints.Contains(t)))
                return 1.45;
            return 1;
        }

        private static List<string> SplitWords(string identifier) =>
            Regex.Split(identifier, @"(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])|_|\.|\d+")
                .Where(x => x.Length > 0)
                .Select(x => x.ToLowerInvariant())
                .ToList();

        private static readonly Regex RichTextTag = new Regex(@"</?[a-zA-Z][^<>]*>", RegexOptions.Compiled);

        /// <summary>Quita etiquetas de rich text (&lt;color&gt;, &lt;b&gt;…) para evaluar solo el texto.</summary>
        public static string StripTags(string s) => RichTextTag.Replace(s, " ");

        public static double Clamp(double v) => Math.Max(0, Math.Min(1, v));
    }
}
