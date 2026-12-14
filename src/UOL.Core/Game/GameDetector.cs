using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UOL.Core.Game
{
    /// <summary>Localiza un juego Unity a partir de su carpeta o de su .exe.</summary>
    public static class GameDetector
    {
        /// <summary>
        /// Acepta la carpeta del juego, el .exe del juego o la carpeta &lt;Juego&gt;_Data.
        /// Lanza <see cref="GameDetectionException"/> si no parece un juego Unity.
        /// </summary>
        public static GameInfo Detect(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new GameDetectionException("No se indicó ninguna ruta.");

            path = Path.GetFullPath(path.Trim().Trim('"'));

            string exePath;
            if (File.Exists(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                exePath = path;
            }
            else if (Directory.Exists(path) && path.EndsWith("_Data", StringComparison.OrdinalIgnoreCase))
            {
                var root = Path.GetDirectoryName(path);
                var name = Path.GetFileName(path);
                exePath = Path.Combine(root, name.Substring(0, name.Length - "_Data".Length) + ".exe");
            }
            else if (Directory.Exists(path))
            {
                exePath = FindGameExe(path);
            }
            else
            {
                throw new GameDetectionException($"No existe la ruta: {path}");
            }

            if (exePath == null || !File.Exists(exePath))
                throw new GameDetectionException("No se encontró el .exe de un juego Unity en esa carpeta.");

            var rootDir = Path.GetDirectoryName(exePath);
            var dataDir = Path.Combine(rootDir, Path.GetFileNameWithoutExtension(exePath) + "_Data");
            if (!Directory.Exists(dataDir))
                throw new GameDetectionException($"No se encontró la carpeta de datos: {Path.GetFileName(dataDir)}");

            var info = new GameInfo
            {
                RootDir = rootDir,
                ExePath = exePath,
                DataDir = dataDir,
                Is64Bit = IsPe64Bit(exePath)
            };

            var managed = Path.Combine(dataDir, "Managed");
            if (File.Exists(Path.Combine(managed, "Assembly-CSharp.dll")))
            {
                info.Backend = ScriptingBackend.Mono;
                info.ManagedDir = managed;
            }
            else if (File.Exists(Path.Combine(rootDir, "GameAssembly.dll")))
            {
                info.Backend = ScriptingBackend.Il2Cpp;
            }

            ReadAppInfo(dataDir, info);
            info.UnityVersion = ReadUnityVersion(dataDir);
            return info;
        }

        /// <summary>Busca el .exe que tenga al lado su carpeta &lt;nombre&gt;_Data.</summary>
        private static string FindGameExe(string dir)
        {
            return Directory.GetFiles(dir, "*.exe")
                .Where(exe => !Path.GetFileName(exe).StartsWith("UnityCrashHandler", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault(exe => Directory.Exists(
                    Path.Combine(dir, Path.GetFileNameWithoutExtension(exe) + "_Data")));
        }

        /// <summary>Lee la cabecera PE para saber si el ejecutable es x64.</summary>
        public static bool IsPe64Bit(string exePath)
        {
            using (var fs = File.OpenRead(exePath))
            using (var br = new BinaryReader(fs))
            {
                if (br.ReadUInt16() != 0x5A4D) // "MZ"
                    throw new GameDetectionException("El archivo no es un ejecutable de Windows válido.");
                fs.Position = 0x3C;
                var peOffset = br.ReadInt32();
                fs.Position = peOffset;
                if (br.ReadUInt32() != 0x00004550) // "PE\0\0"
                    throw new GameDetectionException("El archivo no es un ejecutable de Windows válido.");
                var machine = br.ReadUInt16();
                return machine == 0x8664 || machine == 0xAA64; // AMD64 / ARM64
            }
        }

        private static void ReadAppInfo(string dataDir, GameInfo info)
        {
            var appInfo = Path.Combine(dataDir, "app.info");
            if (!File.Exists(appInfo))
                return;
            var lines = File.ReadAllLines(appInfo);
            if (lines.Length > 0) info.Company = lines[0].Trim();
            if (lines.Length > 1) info.Product = lines[1].Trim();
        }

        private static readonly Regex VersionRegex =
            new Regex(@"\b(\d{1,4}\.\d{1,2}\.\d{1,3}[abfpx]\d{1,3})\b", RegexOptions.Compiled);

        /// <summary>
        /// La versión de Unity está en texto plano en la cabecera de globalgamemanagers
        /// (o de data.unity3d si el juego está empaquetado).
        /// </summary>
        public static string ReadUnityVersion(string dataDir)
        {
            foreach (var candidate in new[] { "globalgamemanagers", "mainData", "data.unity3d" })
            {
                var file = Path.Combine(dataDir, candidate);
                if (!File.Exists(file))
                    continue;
                var buffer = new byte[256];
                int read;
                using (var fs = File.OpenRead(file))
                    read = fs.Read(buffer, 0, buffer.Length);
                var header = Encoding.ASCII.GetString(buffer, 0, read);
                var match = VersionRegex.Match(header);
                if (match.Success)
                    return match.Groups[1].Value;
            }
            return null;
        }
    }

    public sealed class GameDetectionException : Exception
    {
        public GameDetectionException(string message) : base(message) { }
    }
}
