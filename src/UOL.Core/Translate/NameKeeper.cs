using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace UOL.Core.Translate
{
    /// <summary>
    /// Google "españoliza" algunos nombres propios en inglés (Henry → Enrique, Elizabeth → Isabel),
    /// y además no lo hace de forma constante. En los juegos se mantiene el nombre original:
    /// si el texto original contiene el nombre y la traducción su versión en español, se restaura.
    /// </summary>
    public static class NameKeeper
    {
        private static readonly Dictionary<string, string[]> Names = new Dictionary<string, string[]>
        {
            ["Henry"] = new[] { "Enrique" }, ["John"] = new[] { "Juan" }, ["Peter"] = new[] { "Pedro" },
            ["Mary"] = new[] { "María" }, ["Joseph"] = new[] { "José" }, ["James"] = new[] { "Santiago", "Jaime" },
            ["Michael"] = new[] { "Miguel" }, ["William"] = new[] { "Guillermo" }, ["Charles"] = new[] { "Carlos" },
            ["George"] = new[] { "Jorge" }, ["Thomas"] = new[] { "Tomás" }, ["Paul"] = new[] { "Pablo" },
            ["Matthew"] = new[] { "Mateo" }, ["Elizabeth"] = new[] { "Isabel" }, ["Anne"] = new[] { "Ana" },
            ["Edward"] = new[] { "Eduardo" }, ["Richard"] = new[] { "Ricardo" }, ["Robert"] = new[] { "Roberto" },
            ["Stephen"] = new[] { "Esteban" }, ["Andrew"] = new[] { "Andrés" }, ["Mark"] = new[] { "Marcos" },
            ["Luke"] = new[] { "Lucas" }, ["Francis"] = new[] { "Francisco" }, ["Louis"] = new[] { "Luis" },
            ["Anthony"] = new[] { "Antonio" }, ["Arthur"] = new[] { "Arturo" }, ["Alice"] = new[] { "Alicia" },
            ["Helen"] = new[] { "Elena" }, ["Catherine"] = new[] { "Catalina" }, ["Margaret"] = new[] { "Margarita" },
            ["Joan"] = new[] { "Juana" }, ["Susan"] = new[] { "Susana" }, ["Lucy"] = new[] { "Lucía" },
            ["Philip"] = new[] { "Felipe" }, ["Jacob"] = new[] { "Jacobo" }, ["Joshua"] = new[] { "Josué" },
            ["Daniel"] = new[] { "Daniel" }, ["Nicholas"] = new[] { "Nicolás" }, ["Vincent"] = new[] { "Vicente" },
        };

        public static string Apply(string sourceLine, string translatedLine)
        {
            foreach (var pair in Names)
            {
                if (!Regex.IsMatch(sourceLine, @"(?<![\p{L}])" + pair.Key + @"(?![\p{L}])"))
                    continue;
                foreach (var spanish in pair.Value)
                {
                    if (spanish == pair.Key)
                        continue;
                    translatedLine = Regex.Replace(translatedLine, @"(?<![\p{L}])" + spanish + @"(?![\p{L}])", pair.Key);
                    var upper = spanish.ToUpperInvariant();
                    translatedLine = Regex.Replace(translatedLine, @"(?<![\p{L}])" + upper + @"(?![\p{L}])", pair.Key.ToUpperInvariant());
                }
            }
            return translatedLine;
        }
    }
}
