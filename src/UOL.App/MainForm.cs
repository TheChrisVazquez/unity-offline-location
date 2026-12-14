using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using UOL.Core.Apply;
using UOL.Core.Game;
using UOL.Core.Pipeline;
using UOL.Core.Translate;

namespace UOL.App
{
    /// <summary>
    /// Ventana principal: elegir juego → Traducir (extraer + traducir + aplicar) → Jugar / Restaurar.
    /// Toda la lógica está en UOL.Core (LocalizationPipeline); aquí solo hay interfaz.
    /// </summary>
    internal sealed class MainForm : Form
    {
        private const string InstallHelpUrl =
            "https://github.com/TheChrisVazquez/unity-offline-location#1-instalar-xunityautotranslator-en-el-juego-solo-la-primera-vez";

        private static readonly Color Ok = Color.FromArgb(0x1E, 0x7B, 0x34);
        private static readonly Color Warn = Color.FromArgb(0xB2, 0x6A, 0x00);
        private static readonly Color Bad = Color.FromArgb(0xC6, 0x28, 0x28);
        private static readonly Color PathColor = Color.FromArgb(0x00, 0x78, 0xA8);

        private readonly TextBox _txtPath;
        private readonly Button _btnBrowse;
        private readonly Label _lblGame;
        private readonly Label _lblXUnity;
        private readonly LinkLabel _lnkInstall;
        private readonly Label _lblApplied;
        private readonly Button _btnTranslate;
        private readonly Button _btnCancel;
        private readonly Button _btnPlay;
        private readonly Button _btnRestore;
        private readonly Button _btnFolder;
        private readonly Label _lblStage;
        private readonly ProgressBar _progress;
        private readonly RichTextBox _log;

        private GameInfo _game;
        private LocalizationPipeline _pipeline;
        private CancellationTokenSource _cts;
        private bool _running;

        public MainForm(string initialPath)
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            Text = $"Unity Offline Localization v{version.Major}.{version.Minor}.{version.Build}";
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(820, 620);
            MinimumSize = new Size(640, 520);
            StartPosition = FormStartPosition.CenterScreen;
            AllowDrop = true;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            // ---------- Cabecera ----------
            var title = new Label
            {
                Text = "Unity Offline Localization",
                Font = new Font(Font.FontFamily, Font.Size * 1.6f, FontStyle.Bold),
                AutoSize = true,
                Margin = new Padding(0)
            };
            var subtitle = new Label
            {
                Text = "Traduce juegos de Unity del inglés al español latino antes de jugar · solo Windows · juegos Mono",
                ForeColor = SystemColors.GrayText,
                AutoSize = true,
                Margin = new Padding(0, 2, 0, 8)
            };

            // ---------- Juego ----------
            _txtPath = new TextBox { ReadOnly = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 6, 0) };
            _btnBrowse = new Button { Text = "Elegir juego…", AutoSize = true, Margin = new Padding(0) };
            _btnBrowse.Click += (s, e) => BrowseGame();

            var pathRow = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0) };
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pathRow.Controls.Add(_txtPath, 0, 0);
            pathRow.Controls.Add(_btnBrowse, 1, 0);

            _lblGame = new Label { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
            _lblXUnity = new Label { AutoSize = true, Margin = new Padding(0, 4, 0, 0), MaximumSize = new Size(760, 0) };
            _lnkInstall = new LinkLabel { Text = "¿Cómo instalar XUnity?", AutoSize = true, Visible = false, Margin = new Padding(0, 2, 0, 0) };
            _lnkInstall.LinkClicked += (s, e) => OpenUrl(InstallHelpUrl);
            _lblApplied = new Label { AutoSize = true, Margin = new Padding(0, 4, 0, 0), ForeColor = SystemColors.GrayText };

            var gameStack = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Dock = DockStyle.Fill,
                AutoSize = true,
                Margin = new Padding(0)
            };
            gameStack.Controls.AddRange(new Control[] { pathRow, _lblGame, _lblXUnity, _lnkInstall, _lblApplied });
            gameStack.SizeChanged += (s, e) => pathRow.Width = gameStack.ClientSize.Width;

            var gameBox = new GroupBox
            {
                Text = "Juego",
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 10),
                Margin = new Padding(0, 0, 0, 8)
            };
            gameBox.Controls.Add(gameStack);

            // ---------- Botones ----------
            _btnTranslate = new Button
            {
                Text = "Traducir",
                AutoSize = true,
                Padding = new Padding(14, 4, 14, 4),
                Font = new Font(Font, FontStyle.Bold),
                Margin = new Padding(0, 0, 6, 0)
            };
            _btnTranslate.Click += async (s, e) => await TranslateAsync();
            _btnCancel = new Button { Text = "Cancelar", AutoSize = true, Padding = new Padding(8, 4, 8, 4), Enabled = false, Margin = new Padding(0, 0, 18, 0) };
            _btnCancel.Click += (s, e) => CancelRun();
            _btnPlay = new Button { Text = "Jugar", AutoSize = true, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(0, 0, 6, 0) };
            _btnPlay.Click += (s, e) => LaunchGame();
            _btnRestore = new Button { Text = "Restaurar", AutoSize = true, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(0, 0, 6, 0) };
            _btnRestore.Click += (s, e) => Restore();
            _btnFolder = new Button { Text = "Abrir carpeta", AutoSize = true, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(0) };
            _btnFolder.Click += (s, e) => { if (_game != null) Process.Start("explorer.exe", "\"" + _game.RootDir + "\""); };

            var tip = new ToolTip();
            tip.SetToolTip(_btnTranslate, "Extrae los textos del juego, los traduce con Google Translate y los aplica en XUnity.");
            tip.SetToolTip(_btnPlay, "Abre el juego.");
            tip.SetToolTip(_btnRestore, "Quita las traducciones y devuelve la configuración original de XUnity.");

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 8) };
            buttons.Controls.AddRange(new Control[] { _btnTranslate, _btnCancel, _btnPlay, _btnRestore, _btnFolder });

            // ---------- Progreso ----------
            _lblStage = new Label { AutoSize = true, Text = "", Margin = new Padding(0, 0, 0, 4) };
            _progress = new ProgressBar { Dock = DockStyle.Top, Height = 18, Margin = new Padding(0, 0, 0, 8) };

            // ---------- Registro ----------
            _log = new RichTextBox
            {
                ReadOnly = true,
                Dock = DockStyle.Fill,
                BackColor = SystemColors.Window,
                Font = new Font("Consolas", Font.Size),
                DetectUrls = false,
                HideSelection = false,
                Margin = new Padding(0)
            };

            // ---------- Composición ----------
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 7,
                Padding = new Padding(14, 12, 14, 14)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 6; i++)
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(title, 0, 0);
            root.Controls.Add(subtitle, 0, 1);
            root.Controls.Add(gameBox, 0, 2);
            root.Controls.Add(buttons, 0, 3);
            root.Controls.Add(_lblStage, 0, 4);
            root.Controls.Add(_progress, 0, 5);
            root.Controls.Add(_log, 0, 6);
            gameBox.Dock = DockStyle.Fill;
            _progress.Dock = DockStyle.Fill;
            Controls.Add(root);

            DragEnter += OnDragEnter;
            DragDrop += OnDragDrop;
            Activated += (s, e) => { if (!_running) RefreshState(); };
            FormClosing += OnFormClosing;

            Shown += (s, e) => LoadInitialGame(initialPath);
        }

        // ---------------------------------------------------------------------------------------------
        // Juego
        // ---------------------------------------------------------------------------------------------

        private void LoadInitialGame(string initialPath)
        {
            Log("Arrastra la carpeta del juego a esta ventana o pulsa \"Elegir juego…\".", SystemColors.GrayText);
            if (!string.IsNullOrEmpty(initialPath))
            {
                LoadGame(initialPath, showErrors: true);
                return;
            }
            // Si el .exe está dentro de la carpeta de un juego, se usa ese juego
            foreach (var dir in new[] { AppDomain.CurrentDomain.BaseDirectory, Environment.CurrentDirectory }
                         .Select(d => Path.GetFullPath(d).TrimEnd('\\', '/'))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (LoadGame(dir, showErrors: false))
                    return;
            }
            RefreshState();
        }

        private bool LoadGame(string path, bool showErrors)
        {
            try
            {
                var game = GameDetector.Detect(path);
                _game = game;
                _pipeline = new LocalizationPipeline(game)
                {
                    Log = m => Log(m),
                    StageChanged = OnStageChanged
                };
                _txtPath.Text = game.ExePath;
                Log("");
                Log("Juego: " + game);
                LogPath("  ", game.RootDir);
                RefreshState();
                return true;
            }
            catch (GameDetectionException ex)
            {
                if (showErrors)
                {
                    Log("No parece un juego de Unity: " + ex.Message, Bad);
                    MessageBox.Show(this, "No parece un juego de Unity:\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return false;
            }
        }

        private void BrowseGame()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "Elige el .exe del juego",
                Filter = "Juego (*.exe)|*.exe",
                CheckFileExists = true,
                InitialDirectory = _game?.RootDir ?? ""
            })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    LoadGame(dlg.FileName, showErrors: true);
            }
        }

        private void OnDragEnter(object sender, DragEventArgs e)
        {
            e.Effect = !_running && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            if (_running || !(e.Data.GetData(DataFormats.FileDrop) is string[] files) || files.Length == 0)
                return;
            LoadGame(files[0], showErrors: true);
        }

        /// <summary>Actualiza etiquetas y botones según el juego y el estado de XUnity.</summary>
        private void RefreshState()
        {
            if (_game == null)
            {
                _txtPath.Text = "";
                _lblGame.Text = "Ningún juego seleccionado.";
                _lblXUnity.Text = "";
                _lnkInstall.Visible = false;
                _lblApplied.Text = "";
                SetButtons(ready: false, hasGame: false, canRestore: false);
                return;
            }

            _lblGame.Text = $"{_game.Product ?? _game.Name}   ·   Unity {_game.UnityVersion ?? "?"}   ·   {_game.Backend}   ·   {(_game.Is64Bit ? "64 bits" : "32 bits")}";

            var readiness = LocalizationPipeline.CheckReadiness(_game);
            _lblXUnity.Text = (readiness == Readiness.Ready ? "✔ " : "✖ ") + LocalizationPipeline.DescribeReadiness(readiness);
            _lblXUnity.ForeColor = readiness == Readiness.Ready ? Ok : readiness == Readiness.XUnityNeedsFirstRun ? Warn : Bad;

            // Versión de XUnity: avisar si no es la probada (no bloquea)
            var tested = XUnityConfig.TestedVersion;
            var installed = XUnityConfig.GetInstalledVersion(_game);
            if (installed != null && readiness != Readiness.XUnityNotInstalled)
            {
                bool same = installed.Major == tested.Major && installed.Minor == tested.Minor;
                _lblXUnity.Text += same
                    ? $"  (XUnity {installed})"
                    : $"\n⚠ XUnity {installed} instalado; esta herramienta se probó con la {tested}. Debería funcionar, " +
                      $"pero si los textos no salen traducidos, instala la {tested}.";
                if (!same && readiness == Readiness.Ready)
                    _lblXUnity.ForeColor = Warn;
            }
            _lnkInstall.Visible = readiness == Readiness.XUnityNotInstalled;

            int applied = _pipeline.CountAppliedTranslations();
            _lblApplied.Text = applied >= 0
                ? $"Traducción aplicada: {applied} textos ({File.GetLastWriteTime(_pipeline.OutputFilePath):dd/MM/yyyy HH:mm})"
                : "Todavía no se ha aplicado ninguna traducción.";
            _lblApplied.ForeColor = applied >= 0 ? Ok : SystemColors.GrayText;

            bool canRestore = applied >= 0 || File.Exists(XUnityConfig.FindConfigPath(_game) + XUnityConfig.BackupSuffix);
            SetButtons(readiness == Readiness.Ready, hasGame: true, canRestore: canRestore);
        }

        private void SetButtons(bool ready, bool hasGame, bool canRestore)
        {
            _btnTranslate.Enabled = ready && !_running;
            _btnCancel.Enabled = _running;
            _btnBrowse.Enabled = !_running;
            _btnPlay.Enabled = hasGame && !_running;
            _btnRestore.Enabled = hasGame && canRestore && !_running;
            _btnFolder.Enabled = hasGame;
        }

        // ---------------------------------------------------------------------------------------------
        // Traducir
        // ---------------------------------------------------------------------------------------------

        private async Task TranslateAsync()
        {
            if (_game == null || _running)
                return;

            _running = true;
            _cts = new CancellationTokenSource();
            RefreshState();
            Log("");
            Log("— Traducir —", SystemColors.GrayText);
            var sw = Stopwatch.StartNew();

            var progress = new Progress<TranslationProgress>(p =>
            {
                if (p.LinesTotal > 0)
                {
                    _progress.Style = ProgressBarStyle.Continuous;
                    _progress.Maximum = p.LinesTotal;
                    _progress.Value = Math.Min(p.LinesDone, p.LinesTotal);
                    _lblStage.Text = $"Paso 2 de 3 · Traduciendo con Google Translate… {p.LinesDone}/{p.LinesTotal} líneas";
                }
                Log(p.Message);
            });

            try
            {
                var result = await _pipeline.RunAllAsync(progress, _cts.Token);
                sw.Stop();
                _progress.Style = ProgressBarStyle.Continuous;
                _progress.Maximum = 1;
                _progress.Value = 1;
                _lblStage.Text = $"Listo en {sw.Elapsed.TotalSeconds:0} s · {result.Apply.Written} textos traducidos";
                LogPath($"Escritas {result.Apply.Written} traducciones en ", result.Apply.OutputPath);
                Log("Listo. Pulsa \"Jugar\" o abre el juego normalmente: los textos saldrán en español.", Ok);
            }
            catch (OperationCanceledException)
            {
                ResetProgress("Cancelado. Lo ya traducido queda guardado; pulsa Traducir para continuar.");
                Log("Cancelado. Lo ya traducido queda guardado.", Warn);
            }
            catch (Exception ex)
            {
                ResetProgress("Error: " + ex.Message);
                Log("Error: " + ex.Message, Bad);
                Debug.WriteLine(ex);
                MessageBox.Show(this, ex.Message, "Error al traducir", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _running = false;
                _cts.Dispose();
                _cts = null;
                RefreshState();
            }
        }

        private void OnStageChanged(PipelineStage stage)
        {
            RunOnUi(() =>
            {
                switch (stage)
                {
                    case PipelineStage.Extract:
                        _progress.Style = ProgressBarStyle.Marquee;
                        _lblStage.Text = "Paso 1 de 3 · Extrayendo textos del juego…";
                        Log("Extrayendo textos…");
                        break;
                    case PipelineStage.Translate:
                        _progress.Style = ProgressBarStyle.Marquee;
                        _lblStage.Text = "Paso 2 de 3 · Traduciendo con Google Translate…";
                        Log("Traduciendo con Google Translate (gratis)…");
                        break;
                    case PipelineStage.Apply:
                        _progress.Style = ProgressBarStyle.Marquee;
                        _lblStage.Text = "Paso 3 de 3 · Aplicando en XUnity…";
                        Log("Aplicando en XUnity…");
                        break;
                }
            });
        }

        private void CancelRun()
        {
            if (_cts == null)
                return;
            _btnCancel.Enabled = false;
            _lblStage.Text = "Cancelando…";
            _cts.Cancel();
        }

        private void ResetProgress(string message)
        {
            _progress.Style = ProgressBarStyle.Continuous;
            _progress.Value = 0;
            _lblStage.Text = message;
        }

        // ---------------------------------------------------------------------------------------------
        // Jugar / Restaurar
        // ---------------------------------------------------------------------------------------------

        private void LaunchGame()
        {
            if (_game == null)
                return;
            try
            {
                // Sin pasar por el shell de Windows: así no aparece el aviso de "archivo descargado de internet"
                Process.Start(new ProcessStartInfo
                {
                    FileName = _game.ExePath,
                    WorkingDirectory = _game.RootDir,
                    UseShellExecute = false
                });
                Log("Juego abierto.");
            }
            catch (Exception ex)
            {
                Log("No se pudo abrir el juego: " + ex.Message, Bad);
            }
        }

        private void Restore()
        {
            if (_game == null)
                return;
            var answer = MessageBox.Show(this,
                "Se quitarán las traducciones y la configuración de XUnity volverá a como estaba.\n\n" +
                "XUnity seguirá instalado. Lo ya traducido queda en la caché, así que volver a traducir será rápido.\n\n¿Continuar?",
                "Restaurar", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes)
                return;

            var result = _pipeline.Restore();
            Log("");
            Log("— Restaurar —", SystemColors.GrayText);
            if (result.DeletedFile != null)
                LogPath("Eliminado ", result.DeletedFile);
            Log(result.ConfigRestored ? "Configuración original de XUnity restaurada." : "No había copia de la configuración original.");
            _lblStage.Text = "Restaurado.";
            RefreshState();
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_running)
                return;
            var answer = MessageBox.Show(this, "La traducción está en curso. ¿Cancelarla y salir?\nLo ya traducido queda guardado.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer == DialogResult.Yes)
                _cts?.Cancel();
            else
                e.Cancel = true;
        }

        // ---------------------------------------------------------------------------------------------
        // Registro
        // ---------------------------------------------------------------------------------------------

        private void Log(string message, Color? color = null)
        {
            RunOnUi(() =>
            {
                _log.SelectionStart = _log.TextLength;
                _log.SelectionLength = 0;
                _log.SelectionColor = color ?? SystemColors.WindowText;
                _log.AppendText(message + Environment.NewLine);
                _log.ScrollToCaret();
            });
        }

        /// <summary>Texto seguido de una ruta en color.</summary>
        private void LogPath(string prefix, string path)
        {
            RunOnUi(() =>
            {
                _log.SelectionStart = _log.TextLength;
                _log.SelectionColor = SystemColors.WindowText;
                _log.AppendText(prefix);
                _log.SelectionColor = PathColor;
                _log.AppendText(path + Environment.NewLine);
                _log.ScrollToCaret();
            });
        }

        private void RunOnUi(Action action)
        {
            if (IsDisposed)
                return;
            if (InvokeRequired)
                BeginInvoke(action);
            else
                action();
        }

        private static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // sin navegador predeterminado: no hay nada más que hacer
            }
        }
    }
}
