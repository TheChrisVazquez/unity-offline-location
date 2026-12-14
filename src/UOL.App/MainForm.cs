using System.Drawing;
using System.Windows.Forms;

namespace UOL.App
{
    /// <summary>
    /// Ventana principal. De momento es un esqueleto: la interfaz (Juego → Instalar → Extraer →
    /// Traducir → Aplicar → Restaurar) se construye cuando el núcleo esté listo.
    /// </summary>
    internal sealed class MainForm : Form
    {
        public MainForm()
        {
            Text = "Unity Offline Localization";
            ClientSize = new Size(640, 400);
            StartPosition = FormStartPosition.CenterScreen;
            Controls.Add(new Label
            {
                Text = "En construcción.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter
            });
        }
    }
}
