using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace UOL.Core.Project
{
    public enum EntryStatus
    {
        /// <summary>Extraído, sin traducir.</summary>
        Pending,
        /// <summary>Traducido automáticamente.</summary>
        Machine,
        /// <summary>Revisado a mano.</summary>
        Reviewed,
        /// <summary>No se traduce (logs, nombres internos, etc.).</summary>
        Skip
    }

    public enum EntryOrigin
    {
        /// <summary>Campo de texto de un componente de UI en una escena o asset (TMP, UI.Text…).</summary>
        SceneText,
        /// <summary>Cadena literal del código (ldstr en Assembly-CSharp).</summary>
        CodeString,
        /// <summary>TextAsset (json, csv, txt…).</summary>
        TextAsset,
        /// <summary>Capturado en ejecución por XUnity.</summary>
        Captured
    }

    /// <summary>Un texto único del juego. La clave es el texto original.</summary>
    public sealed class TextEntry
    {
        public string Source { get; set; }
        public string Translation { get; set; } = "";

        [JsonConverter(typeof(StringEnumConverter), true)]
        public EntryStatus Status { get; set; } = EntryStatus.Pending;

        [JsonConverter(typeof(StringEnumConverter), true)]
        public EntryOrigin Origin { get; set; }

        /// <summary>Probabilidad (0–1) de que el texto se muestre al jugador.</summary>
        public double Confidence { get; set; } = 1.0;

        /// <summary>Dónde se encontró: asset/objeto, o Tipo.Método para el código. Puede haber varios.</summary>
        public List<string> Locations { get; set; } = new List<string>();

        /// <summary>Notas para el revisor (por qué se descartó, etc.).</summary>
        public string Note { get; set; }
    }

    /// <summary>Archivo de proyecto uol-project.json.</summary>
    public sealed class UolProject
    {
        public const string FileName = "uol-project.json";

        public int FormatVersion { get; set; } = 1;
        public string Game { get; set; }
        public string UnityVersion { get; set; }
        public string SourceLang { get; set; } = "en";
        public string TargetLang { get; set; } = "es-419";
        public DateTime UpdatedUtc { get; set; }
        public List<TextEntry> Entries { get; set; } = new List<TextEntry>();

        [JsonIgnore]
        private Dictionary<string, TextEntry> _index;

        private Dictionary<string, TextEntry> Index =>
            _index ?? (_index = Entries.GroupBy(e => e.Source).ToDictionary(g => g.Key, g => g.First()));

        /// <summary>
        /// Añade un texto o, si ya existe, fusiona su ubicación y se queda con la mayor confianza.
        /// No toca traducciones existentes.
        /// </summary>
        public TextEntry Add(string source, EntryOrigin origin, string location, double confidence, string note = null)
        {
            if (Index.TryGetValue(source, out var existing))
            {
                if (location != null && !existing.Locations.Contains(location))
                    existing.Locations.Add(location);
                if (confidence > existing.Confidence)
                {
                    existing.Confidence = confidence;
                    existing.Origin = origin;
                    existing.Note = note;
                }
                return existing;
            }

            var entry = new TextEntry
            {
                Source = source,
                Origin = origin,
                Confidence = confidence,
                Note = note
            };
            if (location != null)
                entry.Locations.Add(location);
            Entries.Add(entry);
            Index[source] = entry;
            return entry;
        }

        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            ContractResolver = new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore
        };

        public void Save(string path)
        {
            UpdatedUtc = DateTime.UtcNow;
            var json = JsonConvert.SerializeObject(this, Settings);
            File.WriteAllText(path, json, new UTF8Encoding(false));
        }

        public static UolProject Load(string path)
        {
            var project = JsonConvert.DeserializeObject<UolProject>(File.ReadAllText(path, Encoding.UTF8), Settings);
            project._index = null;
            return project;
        }
    }
}
