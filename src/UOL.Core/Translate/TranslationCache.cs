using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace UOL.Core.Translate
{
    /// <summary>
    /// Caché persistente de traducciones por línea (uol-cache.json). Guarda la salida "cruda" del motor,
    /// antes del post-procesado a español latino, para poder cambiar el post-procesado sin volver a
    /// pedir nada a Google.
    /// </summary>
    public sealed class TranslationCache
    {
        public const string FileName = "uol-cache.json";

        private readonly string _path;
        private readonly Dictionary<string, Dictionary<string, string>> _byPair;

        private TranslationCache(string path, Dictionary<string, Dictionary<string, string>> data)
        {
            _path = path;
            _byPair = data;
        }

        public static TranslationCache Open(string path)
        {
            Dictionary<string, Dictionary<string, string>> data = null;
            if (File.Exists(path))
            {
                data = JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, string>>>(
                    File.ReadAllText(path, Encoding.UTF8));
            }
            return new TranslationCache(path, data ?? new Dictionary<string, Dictionary<string, string>>());
        }

        private Dictionary<string, string> Pair(string from, string to)
        {
            var key = from + ">" + to;
            if (!_byPair.TryGetValue(key, out var dict))
                _byPair[key] = dict = new Dictionary<string, string>(StringComparer.Ordinal);
            return dict;
        }

        public bool TryGet(string from, string to, string line, out string translation) =>
            Pair(from, to).TryGetValue(line, out translation);

        public void Set(string from, string to, string line, string translation) =>
            Pair(from, to)[line] = translation;

        public int Count(string from, string to) => Pair(from, to).Count;

        /// <summary>Guarda de forma atómica (archivo temporal + reemplazo) para no corromperla si se corta.</summary>
        public void Save()
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(_byPair, Formatting.Indented), new UTF8Encoding(false));
            if (File.Exists(_path))
                File.Replace(tmp, _path, null);
            else
                File.Move(tmp, _path);
        }
    }
}
