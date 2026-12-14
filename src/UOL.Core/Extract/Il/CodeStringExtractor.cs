using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using UOL.Core.Project;

namespace UOL.Core.Extract.Il
{
    /// <summary>
    /// Extrae las cadenas literales (instrucción ldstr) de los ensamblados del juego (Assembly-CSharp*.dll)
    /// y estima, según a qué método se pasan, si se muestran en pantalla.
    /// Solo lectura: no modifica las DLL.
    /// </summary>
    public sealed class CodeStringExtractor
    {
        private readonly Action<string> _log;

        public CodeStringExtractor(Action<string> log = null)
        {
            _log = log ?? (_ => { });
        }

        /// <summary>Métodos que muestran texto en pantalla.</summary>
        private static readonly string[] DisplaySinks =
        {
            "::set_text", "::SetText", "::set_Text", "::SetCharArray", "::set_label", "::set_tooltip"
        };

        /// <summary>Destinos que indican que la cadena es un log o un error.</summary>
        private static readonly string[] LogSinks =
        {
            "UnityEngine.Debug::", "UnityEngine.ILogger::", "UnityEngine.Logger::", "System.Console::",
            "System.Diagnostics.Debug::", "Exception::.ctor", "UnityEngine.Assertions.Assert::"
        };

        /// <summary>APIs que reciben nombres técnicos, no texto visible.</summary>
        private static readonly string[] TechnicalSinks =
        {
            "UnityEngine.GameObject::Find", "UnityEngine.Transform::Find", "UnityEngine.Component::CompareTag",
            "UnityEngine.GameObject::CompareTag", "UnityEngine.Animator::", "UnityEngine.Shader::",
            "UnityEngine.Material::", "UnityEngine.PlayerPrefs::", "UnityEngine.Resources::",
            "UnityEngine.SceneManagement.SceneManager::", "UnityEngine.Input::", "UnityEngine.LayerMask::",
            "UnityEngine.GameObject::.ctor", "UnityEngine.Object::set_name", "UnityEngine.AudioSource::",
            "UnityEngine.MaterialPropertyBlock::", "UnityEngine.Application::", "UnityEngine.InputSystem.",
            "System.String::op_Equality", "System.String::op_Inequality", "System.String::Equals",
            "System.String::StartsWith", "System.String::EndsWith", "System.String::Contains",
            "System.String::Replace", "System.String::Split", "System.String::IndexOf",
            "System.IO.", "System.Reflection.", "System.Type::", "UnityEngine.Component::GetComponent",
            "UnityEngine.GameObject::AddComponent", "UnityEngine.Rendering.", "UnityEngine.Mesh::"
        };

        /// <summary>Llamadas intermedias que transforman la cadena: hay que seguir buscando el destino final.</summary>
        private static readonly string[] PassThrough =
        {
            "System.String::Concat", "System.String::Format", "System.String::Join", "System.String::Trim",
            "System.String::ToUpper", "System.String::ToLower", "System.Text.StringBuilder::"
        };

        public int Extract(string managedDir, UolProject project)
        {
            var assemblies = Directory.GetFiles(managedDir, "Assembly-CSharp*.dll")
                .Where(f => !f.EndsWith("-Editor.dll", StringComparison.OrdinalIgnoreCase))
                .ToList();
            int count = 0;
            foreach (var asmPath in assemblies)
            {
                using (var module = ModuleDefMD.Load(asmPath))
                {
                    foreach (var type in module.GetTypes())
                    foreach (var method in type.Methods)
                    {
                        if (!method.HasBody)
                            continue;
                        count += ScanMethod(type, method, project);
                    }
                }
                _log($"  {Path.GetFileName(asmPath)}: {count} cadenas");
            }
            return count;
        }

        private int ScanMethod(TypeDef type, MethodDef method, UolProject project)
        {
            var body = method.Body.Instructions;
            int found = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].OpCode.Code != Code.Ldstr)
                    continue;
                var value = body[i].Operand as string;
                if (string.IsNullOrWhiteSpace(value))
                    continue;

                var sink = FindSink(body, i);
                var shape = TextHeuristics.ShapeScore(value);
                double confidence;
                string note = null;

                if (sink.Kind == SinkKind.Log)
                {
                    confidence = Math.Min(shape, 0.05);
                    note = "log/excepción: " + sink.Name;
                }
                else if (sink.Kind == SinkKind.Technical)
                {
                    confidence = shape * 0.2;
                    note = "uso técnico: " + sink.Name;
                }
                else if (sink.Kind == SinkKind.Display)
                {
                    // Va directo a un texto en pantalla: sube la confianza salvo que sea basura evidente
                    confidence = shape >= 0.15 ? TextHeuristics.Clamp(shape + 0.35) : shape;
                    note = "se muestra con " + sink.Name;
                }
                else
                {
                    // Solo cuentan como pista los métodos del propio juego (los de System/Unity
                    // suelen ser llamadas que no consumen la cadena, como Vector3..ctor).
                    double factor = 1;
                    if (sink.Name != null && sink.Name.StartsWith("field:", StringComparison.Ordinal))
                        factor = TextHeuristics.FieldNameFactor(sink.Name.Substring(6));
                    else if (sink.Name != null && !IsFrameworkMethod(sink.Name))
                        factor = TextHeuristics.MethodNameFactor(sink.Name.Substring(sink.Name.IndexOf("::", StringComparison.Ordinal) + 2));
                    confidence = TextHeuristics.Clamp(shape * 0.95 * factor);
                    if (sink.Name != null)
                        note = "se pasa a " + sink.Name;
                }

                var location = $"code:{ShortTypeName(type)}.{method.Name}";
                var entry = project.Add(value, EntryOrigin.CodeString, location, confidence, note);
                ApplyStatus(entry);
                found++;
            }
            return found;
        }

        internal static void ApplyStatus(TextEntry entry)
        {
            if (entry.Status == EntryStatus.Machine || entry.Status == EntryStatus.Reviewed)
                return;
            entry.Status = entry.Confidence >= TextHeuristics.Threshold ? EntryStatus.Pending : EntryStatus.Skip;
        }

        private enum SinkKind { Unknown, Display, Log, Technical }

        private struct Sink
        {
            public SinkKind Kind;
            public string Name;
        }

        /// <summary>Busca hacia delante la primera llamada / asignación que consume la cadena.</summary>
        private static Sink FindSink(IList<Instruction> body, int start)
        {
            for (int j = start + 1; j < body.Count && j <= start + 25; j++)
            {
                var ins = body[j];
                var code = ins.OpCode.Code;
                if (code == Code.Call || code == Code.Callvirt || code == Code.Newobj)
                {
                    var name = MethodKey(ins.Operand as IMethod);
                    if (name == null)
                        continue;
                    if (PassThrough.Any(p => name.StartsWith(p, StringComparison.Ordinal)))
                        continue;
                    if (LogSinks.Any(p => name.Contains(p)))
                        return new Sink { Kind = SinkKind.Log, Name = name };
                    if (DisplaySinks.Any(p => name.Contains(p)))
                        return new Sink { Kind = SinkKind.Display, Name = name };
                    if (TechnicalSinks.Any(p => name.StartsWith(p, StringComparison.Ordinal)))
                        return new Sink { Kind = SinkKind.Technical, Name = name };
                    return new Sink { Kind = SinkKind.Unknown, Name = name };
                }
                if (code == Code.Stfld || code == Code.Stsfld)
                {
                    var field = ins.Operand as IField;
                    return new Sink { Kind = SinkKind.Unknown, Name = field == null ? null : "field:" + field.Name };
                }
                if (code == Code.Ret || code == Code.Throw)
                    return new Sink { Kind = code == Code.Throw ? SinkKind.Log : SinkKind.Unknown, Name = code.ToString() };
            }
            return new Sink { Kind = SinkKind.Unknown };
        }

        private static bool IsFrameworkMethod(string key) =>
            key.StartsWith("System.", StringComparison.Ordinal) ||
            key.StartsWith("UnityEngine.", StringComparison.Ordinal) ||
            key.StartsWith("Unity.", StringComparison.Ordinal) ||
            key.StartsWith("TMPro.", StringComparison.Ordinal) ||
            !key.Contains("::");

        private static string MethodKey(IMethod m)
        {
            if (m == null)
                return null;
            var declaring = m.DeclaringType?.FullName ?? "";
            return declaring + "::" + m.Name;
        }

        private static string ShortTypeName(TypeDef t)
        {
            // Las corrutinas son tipos anidados "<Act3>d__12": mostramos el tipo contenedor
            var name = t.Name.String;
            var outer = t.DeclaringType;
            while (outer != null)
            {
                name = outer.Name + "/" + name;
                outer = outer.DeclaringType;
            }
            return string.IsNullOrEmpty(t.Namespace) || t.DeclaringType != null ? name : t.Namespace + "." + name;
        }
    }
}
