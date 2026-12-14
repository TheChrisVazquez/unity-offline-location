namespace UOL.Core.Game
{
    public enum ScriptingBackend
    {
        Unknown,
        Mono,
        Il2Cpp
    }

    /// <summary>Datos de un juego Unity detectado en disco.</summary>
    public sealed class GameInfo
    {
        /// <summary>Carpeta raíz del juego (donde está el .exe).</summary>
        public string RootDir { get; set; }

        /// <summary>Ruta completa al .exe del juego.</summary>
        public string ExePath { get; set; }

        /// <summary>Carpeta &lt;Juego&gt;_Data.</summary>
        public string DataDir { get; set; }

        /// <summary>Carpeta &lt;Juego&gt;_Data/Managed (solo Mono).</summary>
        public string ManagedDir { get; set; }

        public ScriptingBackend Backend { get; set; }

        /// <summary>true si el .exe del juego es de 64 bits.</summary>
        public bool Is64Bit { get; set; }

        /// <summary>Versión de Unity, por ejemplo "6000.3.29f1".</summary>
        public string UnityVersion { get; set; }

        /// <summary>Empresa según app.info (sirve para ubicar Player.log).</summary>
        public string Company { get; set; }

        /// <summary>Nombre del producto según app.info.</summary>
        public string Product { get; set; }

        public string Name => System.IO.Path.GetFileNameWithoutExtension(ExePath);

        public override string ToString() =>
            $"{Product ?? Name} | Unity {UnityVersion ?? "?"} | {Backend} | {(Is64Bit ? "x64" : "x86")}";
    }
}
