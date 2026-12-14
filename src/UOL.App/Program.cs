using System;
using System.Windows.Forms;

namespace UOL.App
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // Si se arrastra la carpeta del juego sobre el .exe llega como primer argumento
            Application.Run(new MainForm(args.Length > 0 ? args[0] : null));
        }
    }
}
