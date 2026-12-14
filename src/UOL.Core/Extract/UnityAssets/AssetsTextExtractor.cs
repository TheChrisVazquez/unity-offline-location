using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using UOL.Core.Project;

namespace UOL.Core.Extract.UnityAssets
{
    /// <summary>
    /// Extrae los textos de los componentes de UI (TextMeshPro, UI.Text) y los campos de texto de los
    /// scripts del juego que están serializados en escenas (level*) y assets (*.assets).
    ///
    /// Los juegos publicados no traen typetree, así que:
    ///  - la cabecera de MonoBehaviour y el MonoScript se leen a mano (formato estable desde Unity 5);
    ///  - los campos de cada script se deducen de las DLL de Managed/ con MonoCecilTempGenerator.
    /// No necesita classdata.tpk. Solo lectura.
    /// </summary>
    public sealed class AssetsTextExtractor : IDisposable
    {
        private const int ClassGameObject = 1;
        private const int ClassMonoBehaviour = 114;
        private const int ClassMonoScript = 115;
        private const int ClassTextAsset = 49;

        /// <summary>Componentes de texto conocidos → campo que contiene el texto visible.</summary>
        private static readonly Dictionary<string, string> TextComponents = new Dictionary<string, string>
        {
            ["TMPro.TextMeshProUGUI"] = "m_text",
            ["TMPro.TextMeshPro"] = "m_text",
            ["UnityEngine.UI.Text"] = "m_Text",
            ["UnityEngine.TextMesh"] = "m_Text",
        };

        /// <summary>Textos por defecto de Unity que nunca llegan a verse.</summary>
        private static readonly HashSet<string> DefaultPlaceholders = new HashSet<string>(StringComparer.Ordinal)
        {
            "New Text", "Text", "Sample text", "Text (TMP)", "Button", "Placeholder", "Enter text..."
        };

        private readonly string _dataDir;
        private readonly string _managedDir;
        private readonly UnityVersion _unityVersion;
        private readonly Action<string> _log;
        private readonly AssetsManager _am = new AssetsManager();
        private readonly MonoCecilTempGenerator _generator;
        private readonly Dictionary<string, ScriptRef> _scriptCache = new Dictionary<string, ScriptRef>();
        private readonly Dictionary<string, AssetTypeTemplateField> _templateCache = new Dictionary<string, AssetTypeTemplateField>();
        private readonly HashSet<string> _failedTemplates = new HashSet<string>();

        public List<string> TextAssetsFound { get; } = new List<string>();
        public int ComponentsRead { get; private set; }
        public int ReadErrors { get; private set; }

        public AssetsTextExtractor(string dataDir, string managedDir, string unityVersion, Action<string> log = null)
        {
            _dataDir = dataDir;
            _managedDir = managedDir;
            _unityVersion = new UnityVersion(unityVersion);
            _log = log ?? (_ => { });
            _generator = new MonoCecilTempGenerator(managedDir);
        }

        public static IEnumerable<string> FindSerializedFiles(string dataDir)
        {
            return Directory.GetFiles(dataDir)
                .Where(f =>
                {
                    var name = Path.GetFileName(f);
                    var ext = Path.GetExtension(f);
                    return ext == ".assets" ||
                           (ext == "" && name.StartsWith("level", StringComparison.Ordinal));
                })
                .OrderBy(f => f, StringComparer.Ordinal);
        }

        public int Extract(UolProject project)
        {
            int found = 0;
            foreach (var path in FindSerializedFiles(_dataDir))
            {
                var inst = _am.LoadAssetsFile(path, false);
                int before = found;
                found += ExtractFile(inst, project);
                _log($"  {inst.name}: {found - before} textos");
            }
            return found;
        }

        private int ExtractFile(AssetsFileInstance inst, UolProject project)
        {
            var file = inst.file;
            var reader = file.Reader;
            int found = 0;

            foreach (var info in file.Metadata.AssetInfos)
            {
                int typeId = info.GetTypeId(file);
                if (typeId == ClassTextAsset)
                {
                    RecordTextAsset(inst, info);
                    continue;
                }
                if (typeId != ClassMonoBehaviour)
                    continue;

                ScriptRef script;
                try
                {
                    script = ResolveScript(inst, info);
                }
                catch (Exception)
                {
                    ReadErrors++;
                    continue;
                }
                if (script == null)
                    continue;

                TextComponents.TryGetValue(script.FullName, out var textField);
                bool isGameScript = script.Assembly.StartsWith("Assembly-CSharp", StringComparison.OrdinalIgnoreCase);
                if (textField == null && !isGameScript)
                    continue;

                AssetTypeValueField fields;
                string goName;
                try
                {
                    fields = ReadScriptFields(inst, info, script, out goName);
                }
                catch (Exception)
                {
                    ReadErrors++;
                    continue;
                }
                if (fields == null)
                    continue;
                ComponentsRead++;

                var location = $"{inst.name}:{goName ?? "?"}/{script.ClassName}";
                if (textField != null)
                {
                    var value = fields[textField];
                    if (value.IsDummy)
                        continue;
                    var text = value.AsString;
                    if (string.IsNullOrWhiteSpace(text))
                        continue;
                    var shape = TextHeuristics.ShapeScore(text);
                    double confidence = shape >= 0.15 ? TextHeuristics.Clamp(shape + 0.4) : shape;
                    string note = null;
                    if (DefaultPlaceholders.Contains(text.Trim()))
                    {
                        confidence = 0.2;
                        note = "texto por defecto de Unity (probablemente se reemplaza en ejecución)";
                    }
                    var entry = project.Add(text, EntryOrigin.SceneText, location, confidence, note);
                    Il.CodeStringExtractor.ApplyStatus(entry);
                    found++;
                }
                else
                {
                    foreach (var (fieldPath, text) in EnumerateStrings(fields, ""))
                    {
                        if (string.IsNullOrWhiteSpace(text))
                            continue;
                        var lastField = fieldPath.Split('.', '[').Last(p => p.Length > 0 && !char.IsDigit(p[0]));
                        var confidence = TextHeuristics.Clamp(
                            TextHeuristics.ShapeScore(text) * TextHeuristics.FieldNameFactor(lastField) * 0.9);
                        var entry = project.Add(text, EntryOrigin.SceneText, location + "." + fieldPath, confidence,
                            "campo serializado " + fieldPath);
                        Il.CodeStringExtractor.ApplyStatus(entry);
                        found++;
                    }
                }
            }
            return found;
        }

        private void RecordTextAsset(AssetsFileInstance inst, AssetFileInfo info)
        {
            try
            {
                var r = inst.file.Reader;
                r.Position = info.GetAbsoluteByteOffset(inst.file);
                var name = ReadAlignedString(r);
                var length = r.ReadInt32();
                TextAssetsFound.Add($"{inst.name}: {name} ({length} bytes)");
            }
            catch (Exception)
            {
                ReadErrors++;
            }
        }

        private static IEnumerable<(string path, string value)> EnumerateStrings(AssetTypeValueField field, string prefix)
        {
            if (field.Children == null)
                yield break;
            for (int i = 0; i < field.Children.Count; i++)
            {
                var child = field.Children[i];
                var tf = child.TemplateField;
                string path;
                if (tf.IsArray)
                {
                    // Los elementos del array cuelgan del propio nodo Array
                    foreach (var r in EnumerateArray(child, prefix))
                        yield return r;
                    continue;
                }
                path = prefix.Length == 0 ? tf.Name : prefix + "." + tf.Name;
                if (tf.ValueType == AssetValueType.String)
                {
                    string s = null;
                    try { s = child.AsString; } catch { }
                    if (s != null)
                        yield return (path, s);
                }
                else if (child.Children != null && child.Children.Count > 0)
                {
                    foreach (var r in EnumerateStrings(child, path))
                        yield return r;
                }
            }
        }

        private static IEnumerable<(string path, string value)> EnumerateArray(AssetTypeValueField array, string prefix)
        {
            if (array.Children == null)
                yield break;
            for (int i = 0; i < array.Children.Count; i++)
            {
                var item = array.Children[i];
                var path = $"{prefix}[{i}]";
                if (item.TemplateField.ValueType == AssetValueType.String)
                {
                    string s = null;
                    try { s = item.AsString; } catch { }
                    if (s != null)
                        yield return (path, s);
                }
                else
                {
                    foreach (var r in EnumerateStrings(item, path))
                        yield return r;
                }
            }
        }

        // ---------------------------------------------------------------------------------------------
        // Lectura sin typetree
        // ---------------------------------------------------------------------------------------------

        private sealed class ScriptRef
        {
            public string ClassName;
            public string Namespace;
            public string Assembly;
            public string FullName => string.IsNullOrEmpty(Namespace) ? ClassName : Namespace + "." + ClassName;
        }

        private ScriptRef ResolveScript(AssetsFileInstance inst, AssetFileInfo info)
        {
            var file = inst.file;
            var index = info.GetScriptIndex(file);
            if (index == 0xFFFF || index >= file.Metadata.ScriptTypes.Count)
                return null;
            var pptr = file.Metadata.ScriptTypes[index];

            AssetsFileInstance target;
            if (pptr.FileId == 0)
            {
                target = inst;
            }
            else
            {
                var ext = file.Metadata.Externals[pptr.FileId - 1];
                var extName = Path.GetFileName(ext.PathName);
                var extPath = Path.Combine(_dataDir, extName);
                if (!File.Exists(extPath))
                    return null;
                target = _am.LoadAssetsFile(extPath, false);
            }

            var key = target.name + "#" + pptr.PathId;
            if (_scriptCache.TryGetValue(key, out var cached))
                return cached;

            var scriptInfo = target.file.Metadata.GetAssetInfo(pptr.PathId);
            ScriptRef result = null;
            if (scriptInfo != null && scriptInfo.GetTypeId(target.file) == ClassMonoScript)
            {
                var r = target.file.Reader;
                r.Position = scriptInfo.GetAbsoluteByteOffset(target.file);
                ReadAlignedString(r);          // m_Name
                r.ReadInt32();                 // m_ExecutionOrder
                r.Position += 16;              // m_PropertiesHash (Hash128)
                result = new ScriptRef
                {
                    ClassName = ReadAlignedString(r),
                    Namespace = ReadAlignedString(r),
                    Assembly = StripDll(ReadAlignedString(r))
                };
            }
            _scriptCache[key] = result;
            return result;
        }

        /// <summary>
        /// Lee la cabecera de MonoBehaviour a mano y luego los campos del script con la plantilla generada.
        /// Cabecera: m_GameObject (PPtr) · m_Enabled (u8, alineado) · m_Script (PPtr) · m_Name (string).
        /// </summary>
        private AssetTypeValueField ReadScriptFields(AssetsFileInstance inst, AssetFileInfo info, ScriptRef script, out string gameObjectName)
        {
            gameObjectName = null;
            var template = GetTemplate(script);
            if (template == null)
                return null;

            var r = inst.file.Reader;
            var start = info.GetAbsoluteByteOffset(inst.file);
            r.Position = start;
            var goFileId = r.ReadInt32();
            var goPathId = r.ReadInt64();
            r.ReadByte();
            r.Align();
            r.ReadInt32();
            r.ReadInt64();
            ReadAlignedString(r);
            var fieldsStart = r.Position;

            gameObjectName = goFileId == 0 ? ReadGameObjectName(inst, goPathId) : null;

            var value = template.MakeValue(r, fieldsStart, null);
            if (r.Position > start + info.ByteSize)
                throw new InvalidDataException("La plantilla leyó más allá del final del asset.");
            return value;
        }

        private AssetTypeTemplateField GetTemplate(ScriptRef script)
        {
            var key = script.Assembly + "|" + script.FullName;
            if (_templateCache.TryGetValue(key, out var cached))
                return cached;
            if (_failedTemplates.Contains(key))
                return null;
            try
            {
                var asmPath = Path.Combine(_managedDir, script.Assembly + ".dll");
                if (!File.Exists(asmPath))
                    throw new FileNotFoundException("No está en Managed/", asmPath);
                var children = _generator.Read(asmPath, script.Namespace ?? "", script.ClassName, _unityVersion);
                var root = new AssetTypeTemplateField
                {
                    Name = "Base",
                    Type = script.ClassName,
                    ValueType = AssetValueType.None,
                    Children = children ?? new List<AssetTypeTemplateField>()
                };
                _templateCache[key] = root;
                return root;
            }
            catch (Exception ex)
            {
                _failedTemplates.Add(key);
                _log($"  ! sin plantilla para {key}: {ex.Message}");
                return null;
            }
        }

        private string ReadGameObjectName(AssetsFileInstance inst, long pathId)
        {
            try
            {
                var goInfo = inst.file.Metadata.GetAssetInfo(pathId);
                if (goInfo == null || goInfo.GetTypeId(inst.file) != ClassGameObject)
                    return null;
                var r = inst.file.Reader;
                r.Position = goInfo.GetAbsoluteByteOffset(inst.file);
                var count = r.ReadInt32();          // m_Component
                r.Position += count * 12L;          // PPtr<Component> = int32 + int64
                r.ReadUInt32();                     // m_Layer
                return ReadAlignedString(r);        // m_Name
            }
            catch
            {
                return null;
            }
        }

        /// <summary>m_AssemblyName puede venir como "Unity.TextMeshPro" o "Assembly-CSharp.dll".</summary>
        private static string StripDll(string name) =>
            name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;

        private static string ReadAlignedString(AssetsFileReader r)
        {
            var s = r.ReadCountStringInt32();
            r.Align();
            return s;
        }

        public void Dispose()
        {
            try { _generator.Dispose(); } catch (NullReferenceException) { /* bug del generador si no cargó nada */ }
            _am.UnloadAll(true);
        }
    }
}
