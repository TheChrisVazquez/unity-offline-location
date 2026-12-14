using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace UOL.Core.Translate
{
    /// <summary>
    /// Google Translate no distingue es-ES de es-419. Esta pasada cambia las palabras típicas de España
    /// por su equivalente latinoamericano neutro. Solo palabras completas; respeta mayúsculas.
    /// La lista es corta a propósito: solo reemplazos sin ambigüedad.
    /// </summary>
    public static class LatamPostProcessor
    {
        private static readonly (string from, string to)[] Words =
        {
            ("vosotros", "ustedes"), ("vosotras", "ustedes"),
            ("ordenador", "computadora"), ("ordenadores", "computadoras"),
            ("coche", "auto"), ("coches", "autos"),
            ("zumo", "jugo"), ("zumos", "jugos"),
            ("gafas", "lentes"),
            ("patata", "papa"), ("patatas", "papas"),
            ("melocotón", "durazno"), ("melocotones", "duraznos"),
            ("nevera", "refrigerador"),
            ("billete", "boleto"), ("billetes", "boletos"),
            ("móvil", "celular"), ("móviles", "celulares"),
            ("chaval", "chico"), ("chavales", "chicos"),
            ("vale", "de acuerdo"),
            // coger → tomar
            ("coger", "tomar"), ("coge", "toma"), ("coges", "tomas"), ("cogí", "tomé"),
            ("cogió", "tomó"), ("cogiste", "tomaste"), ("cogido", "tomado"), ("cogida", "tomada"),
            ("cogiendo", "tomando"), ("cógelo", "tómalo"), ("cógela", "tómala"), ("cógelos", "tómalos"),
            ("cogerlo", "tomarlo"), ("cogerla", "tomarla"),
            // conducir → manejar
            ("conducir", "manejar"), ("conduce", "maneja"), ("conduces", "manejas"), ("conduzco", "manejo"),
            ("conduciendo", "manejando"), ("condujo", "manejó"), ("conduje", "manejé"),
            // enfadar → enojar
            ("enfadado", "enojado"), ("enfadada", "enojada"), ("enfadados", "enojados"), ("enfadadas", "enojadas"),
            ("enfades", "enojes"), ("enfadarse", "enojarse"), ("enfadó", "enojó"),
            ("aparcar", "estacionar"), ("aparcado", "estacionado"),
            // pillar (atrapar / contagiarse) → agarrar
            ("pillar", "agarrar"), ("pilla", "agarra"), ("pillas", "agarras"), ("pillé", "agarré"),
            ("pilló", "agarró"), ("pillado", "agarrado"), ("pillada", "agarrada"),
            ("pillaras", "agarraras"), ("pillara", "agarrara"), ("pilles", "agarres"),
            // Ortografía RAE 2010: "solo" ya no lleva tilde
            ("sólo", "solo"),
        };

        /// <summary>Expresiones de varias palabras.</summary>
        private static readonly (string pattern, string to)[] Phrases =
        {
            (@"gastar(te|le|les|nos)? (una|alguna|bromas)", "hacer$1 $2"),
            (@"gastando(te|le|les|nos)? (una|alguna|bromas)", "haciendo$1 $2"),
        };

        /// <summary>
        /// Imperativos de "usted" que Google usa en instrucciones ("Haga clic", "Presione"). En juegos lo
        /// habitual en Latinoamérica es el tuteo. Solo al inicio de frase, para no tocar subjuntivos.
        /// </summary>
        private static readonly (string from, string to)[] Imperatives =
        {
            ("Haga clic", "Haz clic"), ("Presione", "Presiona"), ("Pulse", "Pulsa"), ("Asegúrese", "Asegúrate"),
            ("Mantenga", "Mantén"), ("Seleccione", "Selecciona"), ("Utilice", "Usa"), ("Espere", "Espera"),
            ("Intente", "Intenta"), ("Elija", "Elige"), ("Toque", "Toca"), ("Busque", "Busca"),
            ("Encuentre", "Encuentra"), ("Tenga cuidado", "Ten cuidado"), ("Escriba", "Escribe"),
            ("Introduzca", "Escribe"), ("Vaya", "Ve"), ("Abra", "Abre"), ("Cierre", "Cierra"),
            ("Guarde", "Guarda"), ("Lleve", "Lleva"), ("Traiga", "Trae"), ("Mire", "Mira"), ("Hable", "Habla"),
        };

        private static readonly List<(Regex regex, string to)> Rules = Build();

        private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant;

        private static List<(Regex, string)> Build()
        {
            var list = new List<(Regex, string)>();
            foreach (var (from, to) in Words)
            {
                // "vale" solo como interjección al inicio de frase ("Vale." / "Vale, vamos"), no "¿Cuánto vale?"
                var pattern = from == "vale"
                    ? @"(?<=(^|[.!?¡¿]\s*))vale(?=\s*[.,!])"
                    : @"(?<![\p{L}])" + Regex.Escape(from) + @"(?![\p{L}])";
                list.Add((new Regex(pattern, Opts), to));
            }
            foreach (var (pattern, to) in Phrases)
                list.Add((new Regex(@"(?<![\p{L}])" + pattern + @"(?![\p{L}])", Opts), to));
            foreach (var (from, to) in Imperatives)
            {
                // Al inicio de frase (tras . ! ? ¡ ¿) o tras "y" ("Y asegúrese de…"). En medio de una frase
                // no se toca, porque ahí suele ser subjuntivo ("para que espere").
                list.Add((new Regex(@"(?<=(^|[.!?¡¿]\s*|(^|[.!?¡¿,]\s*)[Yy]\s))" + Regex.Escape(from) + @"(?![\p{L}])",
                    Opts), to));
            }
            return list;
        }

        public static string Apply(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;
            foreach (var (regex, to) in Rules)
                text = regex.Replace(text, m => MatchCase(m.Value, m.Result(to)));
            return text;
        }

        private static string MatchCase(string original, string replacement)
        {
            if (original.ToUpper(CultureInfo.InvariantCulture) == original && original.ToLower(CultureInfo.InvariantCulture) != original)
                return replacement.ToUpper(CultureInfo.InvariantCulture);
            if (char.IsUpper(original[0]))
                return char.ToUpper(replacement[0], CultureInfo.InvariantCulture) + replacement.Substring(1);
            return char.ToLower(replacement[0], CultureInfo.InvariantCulture) + replacement.Substring(1);
        }
    }
}
