using AutoUpdaterDotNET;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.Installer.Forge;
using CmlLib.Core.Installer.Forge.Versions;
using CmlLib.Core.Installers;
using CmlLib.Core.ModLoaders.FabricMC;
using CmlLib.Core.ProcessBuilder;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System;
using System.IO;
using System.Net;

namespace MinecraftLauncherApp
{
    public partial class Form1 : Form
    {
        // Палитра
        private static readonly Color BgDark = Color.FromArgb(24, 26, 36);
        private static readonly Color BgPanel = Color.FromArgb(34, 38, 52);
        private static readonly Color BgInput = Color.FromArgb(46, 51, 68);
        private static readonly Color BorderCol = Color.FromArgb(70, 80, 110);
        private static readonly Color FgText = Color.FromArgb(230, 232, 240);
        private static readonly Color FgMuted = Color.FromArgb(140, 146, 165);
        private static readonly Color AccentGreen = Color.FromArgb(76, 175, 80);
        private static readonly Color AccentGreenHover = Color.FromArgb(56, 142, 60);
        private static readonly Color AccentBlue = Color.FromArgb(64, 110, 170);
        private static readonly Color AccentBlueHover = Color.FromArgb(52, 92, 145);
        private static readonly Color AccentRed = Color.FromArgb(170, 60, 60);
        private static readonly Color AccentRedHover = Color.FromArgb(140, 50, 50);
        private static readonly Color FgError = Color.FromArgb(235, 110, 110);

        private const string GitHubUrl = "https://github.com/n1k399";
        private const string UpdatesUrl = "https://github.com/n1k399/V4IHub/releases/latest/download/updates.xml";

        private Button btnTabPlay;
        private Button btnTabInstalled;

        private Panel panelPlay;
        private Panel panelInstalled;

        private TextBox txtNick;
        private PictureBox picSkin;
        private DarkCombo cmbVersion;
        private CheckBox chkShowSnapshots;
        private DarkCombo cmbLoader;
        private Label lblForge;
        private DarkCombo cmbForgeVersion;
        private Label lblGamePath;
        private TextBox txtGamePath;
        private Button btnBrowsePath;
        private Label lblRam;
        private NumericUpDown nudRam;
        private DarkCombo cmbRamPreset;
        private Button btnPlay;
        private Button btnOpenFolder;
        private Button btnLogs;
        private Button btnMods;
        private NeonsProgress prbProgress;
        private Label lblStatus;

        private ListBox lstInstalled;
        private Button btnInstalledPlay;
        private Button btnInstalledDelete;
        private Button btnInstalledRepair;
        private Button btnInstalledRefresh;

        private Button btnRefresh;
        private Button btnAbout;

        private CmlLib.Core.MinecraftLauncher launcher;
        private List<string> allVersions = new List<string>();

        // Запущенный процесс игры (для блокировки повторного запуска и статуса выхода)
        private System.Diagnostics.Process _currentProcess;

        // Путь к папке игры (пусто = %APPDATA%\.minecraft)
        private string _gamePath = "";
        private string _savedVersion = "";

        private static readonly HttpClient Http = new HttpClient();

        // Защита от гонок при быстрой смене версии/загрузчика
        private int _loaderQueryId;
        private bool _suppressEvents;

        private Button btnScreens;
        private Label lblInstalledStats;

        private NotifyIcon trayIcon;
        private ContextMenuStrip trayMenu;
        private bool _exitFromMenu;

        private string StatsPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "stats.txt");

        private string _sessionVersion;
        private DateTime _sessionStart;

        private static readonly Regex NickRegex = new Regex(@"^[A-Za-z0-9_]{3,16}$");
        private static readonly Regex ReleaseRegex = new Regex(@"^\d+\.\d+(\.\d+)?$");

        private string SettingsPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");

        private string GameDir =>
            string.IsNullOrWhiteSpace(_gamePath)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft")
                : _gamePath;

        private string VersionsDir => Path.Combine(GameDir, "versions");
        private string ModsDir => Path.Combine(GameDir, "mods");
        private string LogsDir => Path.Combine(GameDir, "logs");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        private int GetTotalRamMb()
        {
            var mem = new MEMORYSTATUSEX();
            mem.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (GlobalMemoryStatusEx(mem))
                return (int)(mem.ullTotalPhys / (1024 * 1024));
            return 4096;
        }

        private int GetOptimalRamMb()
        {
            int total = GetTotalRamMb();
            int optimal = (int)(total * 0.5);
            optimal = Math.Max(1024, Math.Min(8192, optimal));
            optimal = (optimal / 512) * 512;
            return optimal;
        }

        public Form1()
        {
            InitializeComponent();

            try
            {
                string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icon.ico");
                if (File.Exists(iconPath))
                    Icon = new Icon(iconPath);
            }
            catch { }

            BuildUI();

            launcher = new CmlLib.Core.MinecraftLauncher();

            // Обработчики прогресса вешаем один раз, а не на каждый запуск
            launcher.FileProgressChanged += Launcher_FileProgressChanged;
            launcher.ByteProgressChanged += Launcher_ByteProgressChanged;

            Load += Form1_Load;

            InitTray();

            FormClosing += (s, e) =>
            {
                SaveSettings();
                if (!_exitFromMenu && e.CloseReason == CloseReason.UserClosing)
                {
                    // Крест сворачивает лаунчер в трей, а не закрывает
                    e.Cancel = true;
                    Hide();
                    return;
                }
                if (trayIcon != null) trayIcon.Visible = false;
            };

            // Автопроверка обновлений при запуске (раскомментируй, когда будет релиз)
            // AutoUpdater.Start(UpdatesUrl);
        }

        // Безопасное обновление UI из любого потока
        private void SafeUI(Action action)
        {
            if (IsDisposed || Disposing) return;
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }

        // ─── Трей ──────────────────────────────────────────────────────────────

        private void InitTray()
        {
            trayMenu = new ContextMenuStrip();

            var miPlay = new ToolStripMenuItem("Запустить игру");
            miPlay.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            miPlay.Click += (s, e) => { ShowFromTray(); btnPlay.PerformClick(); };

            var miOpen = new ToolStripMenuItem("Открыть V4I Hub");
            miOpen.Click += (s, e) => ShowFromTray();

            var miExit = new ToolStripMenuItem("Выход");
            miExit.Click += (s, e) => { _exitFromMenu = true; Close(); };

            trayMenu.Items.AddRange(new ToolStripItem[]
            {
                miPlay, miOpen, new ToolStripSeparator(), miExit
            });

            trayIcon = new NotifyIcon
            {
                Icon = Icon ?? SystemIcons.Application,
                Text = "V4I Hub — Minecraft Launcher",
                ContextMenuStrip = trayMenu,
                Visible = true
            };
            trayIcon.DoubleClick += (s, e) => ShowFromTray();
        }

        private void ShowFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void Launcher_FileProgressChanged(object sender, InstallerProgressChangedEventArgs e) =>
            SafeUI(() => lblStatus.Text = "Скачивание: " + e.Name);

        private void Launcher_ByteProgressChanged(object sender, ByteProgress e) =>
            SafeUI(() => prbProgress.Value = (int)(e.ToRatio() * 100));

        // Пересоздание лаунчера с актуальной папкой игры
        private void RecreateLauncher()
        {
            if (launcher != null)
            {
                launcher.FileProgressChanged -= Launcher_FileProgressChanged;
                launcher.ByteProgressChanged -= Launcher_ByteProgressChanged;
            }
            launcher = new CmlLib.Core.MinecraftLauncher(new MinecraftPath(GameDir));
            launcher.FileProgressChanged += Launcher_FileProgressChanged;
            launcher.ByteProgressChanged += Launcher_ByteProgressChanged;
        }

        private void BuildUI()
        {
            Text = "V4I Hub — Minecraft Launcher v" + Application.ProductVersion;
            ClientSize = new Size(500, 660);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = BgDark;
            ForeColor = FgText;
            Font = new Font("Segoe UI", 9.5f);

            var lblTitle = new Label
            {
                Text = "V4I Hub",
                Location = new Point(18, 12),
                AutoSize = true,
                Font = new Font("Segoe UI", 18f, FontStyle.Bold),
                ForeColor = FgText,
                BackColor = Color.Transparent
            };

            // Кнопки-вкладки
            btnTabPlay = new Button
            {
                Text = "Запуск",
                Location = new Point(10, 70),
                Size = new Size(130, 30),
                BackColor = AccentBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                TabStop = false,
                Cursor = Cursors.Hand
            };
            btnTabPlay.FlatAppearance.BorderSize = 0;
            btnTabPlay.Click += (s, e) => SwitchTab(0);

            btnTabInstalled = new Button
            {
                Text = "Установленные",
                Location = new Point(144, 70),
                Size = new Size(130, 30),
                BackColor = BgDark,
                ForeColor = FgMuted,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                TabStop = false,
                Cursor = Cursors.Hand
            };
            btnTabInstalled.FlatAppearance.BorderSize = 0;
            btnTabInstalled.Click += (s, e) => SwitchTab(1);

            // Кнопки справа
            btnRefresh = new Button
            {
                Text = "↻ Обновить",
                Location = new Point(280, 70),
                Size = new Size(102, 30),
                BackColor = BgDark,
                ForeColor = FgText,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                TabStop = false,
                Cursor = Cursors.Hand
            };
            btnRefresh.FlatAppearance.BorderSize = 1;
            btnRefresh.FlatAppearance.BorderColor = BorderCol;
            btnRefresh.FlatAppearance.MouseOverBackColor = BgInput;
            btnRefresh.Click += (s, e) =>
            {
                try
                {
                    lblStatus.Text = "Проверка обновлений...";
                    AutoUpdater.Start(UpdatesUrl);
                    lblStatus.Text = "Готов";
                }
                catch (Exception ex)
                {
                    lblStatus.Text = "Ошибка проверки обновлений: " + ex.Message;
                }
            };

            btnAbout = new Button
            {
                Text = "? О программе",
                Location = new Point(386, 70),
                Size = new Size(102, 30),
                BackColor = BgDark,
                ForeColor = FgText,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                TabStop = false,
                Cursor = Cursors.Hand
            };
            btnAbout.FlatAppearance.BorderSize = 1;
            btnAbout.FlatAppearance.BorderColor = BorderCol;
            btnAbout.FlatAppearance.MouseOverBackColor = BgInput;
            btnAbout.Click += (s, e) =>
            {
                var form = new Form
                {
                    Text = "О программе",
                    ClientSize = new Size(380, 260),
                    StartPosition = FormStartPosition.CenterParent,
                    FormBorderStyle = FormBorderStyle.FixedDialog,
                    MaximizeBox = false,
                    MinimizeBox = false,
                    BackColor = BgDark,
                    ForeColor = FgText,
                    Font = new Font("Segoe UI", 10f)
                };

                string ver = Application.ProductVersion;

                var lbl = new Label
                {
                    Text = "V4I Hub — Minecraft Launcher\n" +
                           "Версия: " + ver + "\n\n" +
                           "Vanilla / Forge / Fabric\n" +
                           "Моды через Modrinth\n" +
                           "Оффлайн-режим\n\n" +
                           "Разработчик: vulcher4\n\n" +
                           "© 2026 V4I Hub",
                    Location = new Point(20, 15),
                    Size = new Size(340, 180),
                    ForeColor = FgText,
                    BackColor = Color.Transparent
                };

                var linkGithub = new LinkLabel
                {
                    Text = "GitHub: " + GitHubUrl,
                    Location = new Point(20, 200),
                    AutoSize = true,
                    LinkColor = AccentBlue,
                    ActiveLinkColor = AccentBlueHover,
                    VisitedLinkColor = AccentBlue,
                    BackColor = Color.Transparent
                };
                linkGithub.LinkClicked += (ss, ee) =>
                {
                    try { Process.Start(new ProcessStartInfo { FileName = GitHubUrl, UseShellExecute = true }); } catch { }
                };

                var btnOk = new Button
                {
                    Text = "ОК",
                    Location = new Point(140, 225),
                    Size = new Size(100, 30),
                    BackColor = AccentBlue,
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat
                };
                btnOk.FlatAppearance.BorderSize = 0;
                btnOk.FlatAppearance.MouseOverBackColor = AccentBlueHover;
                btnOk.Click += (ss, ee) => form.Close();

                form.Controls.AddRange(new Control[] { lbl, linkGithub, btnOk });
                form.ShowDialog(this);
            };

            // Панели-страницы
            panelPlay = new Panel
            {
                Location = new Point(10, 110),
                Size = new Size(480, 535),
                BackColor = BgPanel
            };

            panelInstalled = new Panel
            {
                Location = new Point(10, 110),
                Size = new Size(480, 535),
                BackColor = BgPanel,
                Visible = false
            };

            BuildPlayTab(panelPlay);
            BuildInstalledTab(panelInstalled);

            UpdateLoaderUi();          //

            Controls.AddRange(new Control[]
            {
                lblTitle,
                btnTabPlay, btnTabInstalled, btnRefresh, btnAbout,
                panelPlay, panelInstalled
            });
        }

        private void SwitchTab(int index)
        {
            if (index == 0)
            {
                panelPlay.Visible = true;
                panelInstalled.Visible = false;
                btnTabPlay.BackColor = AccentBlue;
                btnTabPlay.ForeColor = Color.White;
                btnTabInstalled.BackColor = BgDark;
                btnTabInstalled.ForeColor = FgMuted;
            }
            else
            {
                panelPlay.Visible = false;
                panelInstalled.Visible = true;
                btnTabPlay.BackColor = BgDark;
                btnTabPlay.ForeColor = FgMuted;
                btnTabInstalled.BackColor = AccentBlue;
                btnTabInstalled.ForeColor = Color.White;
                RefreshInstalledList();
            }
        }

        private Label MakeLabel(string text, int x, int y)
        {
            return new Label
            {
                Text = text,
                Location = new Point(x, y),
                AutoSize = true,
                ForeColor = FgText,
                BackColor = Color.Transparent
            };
        }

        private DarkCombo MakeCombo(int x, int y, int width)
        {
            return new DarkCombo
            {
                Location = new Point(x, y),
                Width = width,
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = BgInput,
                ForeColor = FgText,
                Font = new Font("Segoe UI", 9.5f)
            };
        }

        private Button MakeFlatButton(string text, int x, int y, int w, int h, Color back, Color hover)
        {
            var b = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, h),
                BackColor = back,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = hover;
            return b;
        }

        private void BuildPlayTab(Panel parent)
        {
            var lblNick = MakeLabel("Ник:", 20, 25);
            txtNick = new TextBox
            {
                Text = "Player",
                Location = new Point(180, 22),
                Width = 195,
                BackColor = BgInput,
                ForeColor = FgText,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9.5f)
            };
            txtNick.TextChanged += (s, e) => ValidateNick();
            txtNick.Leave += (s, e) => _ = LoadSkinAsync();

            picSkin = new PictureBox
            {
                Location = new Point(390, 10),
                Size = new Size(46, 46),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = BgPanel
            };
            picSkin.Image = MakeSteveHead();
            picSkin.Click += (s, e) => ChangeSkin();
            picSkin.Cursor = Cursors.Hand;

            var lblVer = MakeLabel("Версия MC:", 20, 65);
            cmbVersion = MakeCombo(180, 62, 260);
            cmbVersion.SelectedIndexChanged += async (s, e) => await OnVersionChanged();

            chkShowSnapshots = new CheckBox
            {
                Text = "Показывать снапшоты и бета-версии",
                Location = new Point(180, 95),
                AutoSize = true,
                ForeColor = FgText,
                BackColor = Color.Transparent
            };
            chkShowSnapshots.CheckedChanged += (s, e) =>
            {
                if (_suppressEvents) return;
                FillVersionList();
            };

            var lblLoader = MakeLabel("Загрузчик:", 20, 135);
            cmbLoader = MakeCombo(180, 132, 260);
            cmbLoader.Items.AddRange(new object[] { "Vanilla", "Forge", "Fabric" });
            cmbLoader.SelectedIndex = 0;
            cmbLoader.SelectedIndexChanged += async (s, e) => await OnLoaderChanged();

            lblGamePath = MakeLabel("Папка игры:", 20, 175);
            txtGamePath = new TextBox
            {
                Location = new Point(180, 172),
                Width = 195,
                BackColor = BgInput,
                ForeColor = FgText,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 8.5f)
            };
            txtGamePath.Leave += (s, e) => ApplyGamePathFromBox();
            btnBrowsePath = new Button
            {
                Text = "Обзор",
                Location = new Point(380, 171),
                Size = new Size(60, 23),
                BackColor = AccentBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8f)
            };
            btnBrowsePath.FlatAppearance.BorderSize = 0;
            btnBrowsePath.FlatAppearance.MouseOverBackColor = AccentBlueHover;
            btnBrowsePath.Click += (s, e) => BrowseGamePath();

            lblForge = MakeLabel("", 20, 215);

            cmbForgeVersion = MakeCombo(180, 212, 260);

            int optimal = GetOptimalRamMb();

            lblRam = MakeLabel("RAM (МБ):", 20, 255);
            nudRam = new NumericUpDown
            {
                Location = new Point(180, 252),
                Width = 120,
                Minimum = 512,
                Maximum = 16384,
                Increment = 512,
                Value = optimal,
                BackColor = BgInput,
                ForeColor = FgText,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9.5f)
            };

            cmbRamPreset = MakeCombo(310, 252, 130);
            cmbRamPreset.Items.AddRange(new object[]
            {
                $"Оптимально ({optimal} МБ)",
                "Мало (1024 МБ)",
                "Средне (2048 МБ)",
                "Много (4096 МБ)",
                "Максимум (8192 МБ)",
                "Вручную"
            });
            cmbRamPreset.SelectedIndex = 0;

            cmbRamPreset.SelectedIndexChanged += (s, e) =>
            {
                switch (cmbRamPreset.SelectedIndex)
                {
                    case 0: nudRam.Value = optimal; break;
                    case 1: nudRam.Value = 1024; break;
                    case 2: nudRam.Value = 2048; break;
                    case 3: nudRam.Value = 4096; break;
                    case 4: nudRam.Value = 8192; break;
                }
            };

            nudRam.ValueChanged += (s, e) =>
            {
                if (cmbRamPreset == null || cmbRamPreset.Items.Count == 0) return;

                int val = (int)nudRam.Value;
                bool matched = false;

                for (int i = 1; i < cmbRamPreset.Items.Count - 1; i++)
                {
                    if (cmbRamPreset.Items[i].ToString().Contains(val.ToString()))
                    {
                        if (cmbRamPreset.SelectedIndex != i)
                            cmbRamPreset.SelectedIndex = i;
                        matched = true;
                        break;
                    }
                }

                if (!matched && val == optimal)
                {
                    if (cmbRamPreset.SelectedIndex != 0)
                        cmbRamPreset.SelectedIndex = 0;
                }
                else if (!matched)
                {
                    if (cmbRamPreset.SelectedIndex != cmbRamPreset.Items.Count - 1)
                        cmbRamPreset.SelectedIndex = cmbRamPreset.Items.Count - 1;
                }
            };

            btnPlay = MakeFlatButton("Играть", 180, 295, 260, 42, AccentGreen, AccentGreenHover);
            btnPlay.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            btnPlay.Click += btnPlay_Click;

            btnOpenFolder = MakeFlatButton("Папка", 180, 347, 62, 28, AccentBlue, AccentBlueHover);
            btnOpenFolder.Click += btnOpenFolder_Click;

            btnLogs = MakeFlatButton("Логи", 246, 347, 62, 28, AccentBlue, AccentBlueHover);
            btnLogs.Click += btnLogs_Click;

            btnMods = MakeFlatButton("Моды", 312, 347, 62, 28, AccentBlue, AccentBlueHover);
            btnMods.Click += btnMods_Click;

            btnScreens = MakeFlatButton("Скрины", 378, 347, 62, 28, AccentBlue, AccentBlueHover);
            btnScreens.Click += btnScreens_Click;

            prbProgress = new NeonsProgress
            {
                Location = new Point(180, 385),
                Size = new Size(260, 18),
                Value = 0,
                BarColor = AccentBlue
            };

            lblStatus = new Label
            {
                Text = "Готов",
                Location = new Point(180, 408),
                AutoSize = true,
                ForeColor = FgMuted,
                BackColor = Color.Transparent
            };

            parent.Controls.AddRange(new Control[]
            {
                lblNick, txtNick, picSkin,
                lblVer, cmbVersion,
                chkShowSnapshots,
                lblLoader, cmbLoader,
                lblGamePath, txtGamePath, btnBrowsePath,
                lblForge, cmbForgeVersion,
                lblRam, nudRam, cmbRamPreset,
                btnPlay, btnOpenFolder, btnLogs, btnMods, btnScreens,
                prbProgress, lblStatus
            });

            LayoutPlayTab(false);
        }

        private void LayoutPlayTab(bool modLoaderVisible)
        {
            int ramY = modLoaderVisible ? 255 : 215;
            int btnY = modLoaderVisible ? 295 : 255;
            int rowY = modLoaderVisible ? 347 : 307;
            int progressY = modLoaderVisible ? 385 : 345;
            int statusY = modLoaderVisible ? 408 : 368;

            lblForge.Visible = modLoaderVisible;
            cmbForgeVersion.Visible = modLoaderVisible;

            if (modLoaderVisible)
            {
                lblForge.Location = new Point(20, 215);
                cmbForgeVersion.Location = new Point(180, 212);
            }

            lblRam.Location = new Point(20, ramY);
            nudRam.Location = new Point(180, ramY - 3);
            cmbRamPreset.Location = new Point(310, ramY - 3);

            btnPlay.Location = new Point(180, btnY);
            btnOpenFolder.Location = new Point(180, rowY);
            btnLogs.Location = new Point(246, rowY);
            btnMods.Location = new Point(312, rowY);
            btnScreens.Location = new Point(378, rowY);
            prbProgress.Location = new Point(180, progressY);
            lblStatus.Location = new Point(180, statusY);
        }

        private void BuildInstalledTab(Panel parent)
        {
            var lbl = MakeLabel("Установленные версии:", 20, 20);

            lstInstalled = new ListBox
            {
                Location = new Point(20, 50),
                Size = new Size(430, 400),
                BackColor = BgInput,
                ForeColor = FgText,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9.5f)
            };

            btnInstalledPlay = MakeFlatButton("Играть", 20, 465, 100, 36, AccentGreen, AccentGreenHover);
            btnInstalledPlay.Click += btnInstalledPlay_Click;

            btnInstalledDelete = MakeFlatButton("Удалить", 126, 465, 100, 36, AccentRed, AccentRedHover);
            btnInstalledDelete.Click += btnInstalledDelete_Click;

            btnInstalledRepair = MakeFlatButton("Починить", 232, 465, 100, 36, AccentBlue, AccentBlueHover);
            btnInstalledRepair.Click += btnInstalledRepair_Click;

            btnInstalledRefresh = MakeFlatButton("Обновить", 338, 465, 112, 36, AccentBlue, AccentBlueHover);
            btnInstalledRefresh.Click += (s, e) => RefreshInstalledList();

            lblInstalledStats = new Label
            {
                Text = "",
                Location = new Point(20, 512),
                AutoSize = true,
                ForeColor = FgMuted,
                BackColor = Color.Transparent
            };

            lstInstalled.SelectedIndexChanged += (s, e) => ShowSelectedStats();

            parent.Controls.AddRange(new Control[]
            {
                lbl, lstInstalled,
                btnInstalledPlay, btnInstalledDelete, btnInstalledRepair, btnInstalledRefresh, lblInstalledStats
            });
        }

        // ─── Логика ─────────────────────────────────────────────────────────────

        private async void Form1_Load(object sender, EventArgs e)
        {
            lblStatus.Text = "Загрузка списка версий...";
            btnPlay.Enabled = false;

            try
            {
                // Сначала настройки: от них зависит путь игры и лаунчер
                LoadSettings();
                RecreateLauncher();

                var versions = await launcher.GetAllVersionsAsync();
                allVersions = versions.Select(v => v.Name).ToList();

                _suppressEvents = true;
                try
                {
                    FillVersionList();
                    ApplySavedVersion();
                }
                finally
                {
                    _suppressEvents = false;
                }

                if (cmbLoader.SelectedItem?.ToString() != "Vanilla")
                    await OnLoaderChanged();
                else
                    UpdatePlayButton();

                ValidateNick();
                lblStatus.Text = "Готов";
            }
            catch (Exception ex)
            {
                lblStatus.Text = "Ошибка загрузки версий";
                MessageBox.Show("Не удалось получить список версий:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnPlay.Enabled = true;
                await LoadSkinAsync();
            }
        }

        private void ApplySavedVersion()
        {
            if (string.IsNullOrWhiteSpace(_savedVersion)) return;

            for (int i = 0; i < cmbVersion.Items.Count; i++)
            {
                if (GetBaseName(cmbVersion.Items[i].ToString()) == _savedVersion)
                {
                    cmbVersion.SelectedIndex = i;
                    return;
                }
            }
        }

        private bool IsVersionInstalled(string versionName)
        {
            return Directory.Exists(Path.Combine(VersionsDir, versionName));
        }

        private void RefreshInstalledList()
        {
            lstInstalled.Items.Clear();
            if (!Directory.Exists(VersionsDir)) { ShowSelectedStats(); return; }

            try
            {
                foreach (var dir in Directory.GetDirectories(VersionsDir))
                {
                    string name = Path.GetFileName(dir);
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    // Показываем только версии с валидным json внутри (без битого мусора)
                    bool valid = false;
                    try
                    {
                        valid = Directory.EnumerateFiles(dir, "*.json").Any();
                    }
                    catch { }

                    if (valid)
                        lstInstalled.Items.Add(name);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось прочитать список версий:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            ShowSelectedStats();
        }

        // Отделяет имя версии от пометки "✓ установлена"
        private static string GetBaseName(string display) =>
            display.Replace("  ✓ установлена", "");

        private void FillVersionList()
        {
            if (cmbVersion == null || allVersions == null) return;

            string current = GetSelectedVersionName();
            cmbVersion.Items.Clear();

            foreach (var name in allVersions)
            {
                bool isRelease = ReleaseRegex.IsMatch(name);
                if (!chkShowSnapshots.Checked && !isRelease) continue;

                string display = IsVersionInstalled(name) ? name + "  ✓ установлена" : name;
                cmbVersion.Items.Add(display);
            }

            if (current != null)
            {
                // Точное сравнение: "1.2" больше не совпадает с "1.20"
                for (int i = 0; i < cmbVersion.Items.Count; i++)
                {
                    if (GetBaseName(cmbVersion.Items[i].ToString()) == current)
                    {
                        cmbVersion.SelectedIndex = i;
                        break;
                    }
                }
            }
            else if (cmbVersion.Items.Count > 0)
            {
                cmbVersion.SelectedIndex = 0;
            }
        }

        private string GetSelectedVersionName()
        {
            if (cmbVersion.SelectedItem == null) return null;
            return GetBaseName(cmbVersion.SelectedItem.ToString());
        }

        private string GetSelectedLoaderVersion()
        {
            if (cmbForgeVersion.SelectedItem == null) return null;
            return GetBaseName(cmbForgeVersion.SelectedItem.ToString());
        }

        // Проверка ника: 3-16 символов, латиница/цифры/подчёркивание
        private void ValidateNick()
        {
            bool ok = NickRegex.IsMatch(txtNick.Text.Trim());
            txtNick.ForeColor = ok ? FgText : FgError;
        }

        private static readonly string[] SkinMirrors =
        {
            "https://mc-heads.net/avatar/{0}/64",
            "https://minotar.net/helm/{0}/64.png",
            "https://cravatar.eu/helmavatar/{0}/64.png"
        };

        private Bitmap MakeSteveHead()
        {
            // Схематичное лицо Стива: сетка 8×8, каждый пиксель растягивается до 8×8
            Color skin = Color.FromArgb(199, 138, 96);
            Color hair = Color.FromArgb(62, 44, 27);
            Color eyeW = Color.FromArgb(235, 235, 235);
            Color eyeB = Color.FromArgb(70, 110, 190);
            Color nose = Color.FromArgb(160, 105, 70);

            var face = new Color[8, 8]
            {
                { hair, hair, hair, hair, hair, hair, hair, hair },
                { hair, hair, hair, hair, hair, hair, hair, hair },
                { skin, hair, skin, skin, skin, skin, hair, skin },
                { skin, hair, skin, skin, skin, skin, hair, skin },
                { skin, skin, eyeW, eyeB, eyeW, eyeB, skin, skin },
                { skin, skin, skin, nose, nose, skin, skin, skin },
                { skin, skin, hair, hair, hair, hair, skin, skin },
                { skin, skin, hair, hair, hair, hair, skin, skin },
            };

            var bmp = new Bitmap(64, 64);
            using var g = Graphics.FromImage(bmp);
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                    using (var b = new SolidBrush(face[y, x]))
                        g.FillRectangle(b, x * 8, y * 8, 8, 8);
            return bmp;
        }

        private async Task LoadSkinAsync()
        {
            string nick = txtNick.Text.Trim();
            if (string.IsNullOrEmpty(nick)) return;
            if (!NickRegex.IsMatch(nick)) return;

            // Локальный скин (сменённый в лаунчере) важнее сетевого
            string localSkin = Path.Combine(GameDir, "skins", nick + ".png");
            if (File.Exists(localSkin))
            {
                try
                {
                    var img = new Bitmap(localSkin);
                    SafeUI(() =>
                    {
                        var old = picSkin.Image;
                        picSkin.Image = img;
                        if (old != null) old.Dispose();
                    });
                    return;
                }
                catch { }
            }

            foreach (var mirror in SkinMirrors)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    string url = string.Format(mirror, Uri.EscapeDataString(nick));
                    using var resp = await Http.GetAsync(url, cts.Token);
                    resp.EnsureSuccessStatusCode();
                    using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
                    var img = new Bitmap(stream);

                    SafeUI(() =>
                    {
                        var old = picSkin.Image;
                        picSkin.Image = img;
                        if (old != null) old.Dispose();
                    });
                    return;
                }
                catch { }
            }

            // Ни одно зеркало не ответило — оставляем дефолтного Стива
            SafeUI(() =>
            {
                if (picSkin.Image == null) picSkin.Image = MakeSteveHead();
            });
        }

        private void ChangeSkin()
        {
            string nick = txtNick.Text.Trim();
            if (string.IsNullOrWhiteSpace(nick))
            {
                MessageBox.Show("Сначала введи ник.", "Скин",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new OpenFileDialog { Filter = "PNG изображения|*.png" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    using var img = Image.FromFile(dlg.FileName);
                    if (img.Width != img.Height || img.Width % 64 != 0)
                    {
                        MessageBox.Show("Скин должен быть квадратным: 64×64, 128×128 или 256×256.",
                            "Неверный скин", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    string skinsDir = Path.Combine(GameDir, "skins");
                    Directory.CreateDirectory(skinsDir);
                    File.Copy(dlg.FileName, Path.Combine(skinsDir, nick + ".png"), true);

                    var bmp = new Bitmap(img);
                    SafeUI(() =>
                    {
                        var old = picSkin.Image;
                        picSkin.Image = bmp;
                        if (old != null) old.Dispose();
                    });
                    lblStatus.Text = "Скин сохранён";
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Не удалось применить скин:\n" + ex.Message, "Ошибка",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        // ─── Статистика запусков ───────────────────────────────────────────────

        private Dictionary<string, (int Launches, long Seconds)> LoadStats()
        {
            var dict = new Dictionary<string, (int, long)>();
            try
            {
                if (File.Exists(StatsPath))
                    foreach (var line in File.ReadAllLines(StatsPath))
                    {
                        var p = line.Split('|');
                        if (p.Length == 3 && int.TryParse(p[1], out int l) &&
                            long.TryParse(p[2], out long s) && p[0].Length > 0)
                            dict[p[0]] = (l, s);
                    }
            }
            catch { }
            return dict;
        }

        private void SaveStats(Dictionary<string, (int, long)> dict)
        {
            try
            {
                File.WriteAllLines(StatsPath,
                    dict.Select(kv => kv.Key + "|" + kv.Value.Item1 + "|" + kv.Value.Item2));
            }
            catch { }
        }

        private void AddSessionToStats(string version, long seconds)
        {
            var stats = LoadStats();
            var cur = stats.TryGetValue(version, out var v) ? v : (0, 0L);
            stats[version] = (cur.Item1 + 1, cur.Item2 + seconds);
            SaveStats(stats);
        }

        private (bool Ok, string Problem) CheckVersionIntegrity(string versionId)
        {
            if (string.IsNullOrEmpty(versionId)) return (false, "версия не выбрана");

            string verDir = Path.Combine(VersionsDir, versionId);
            string json = Path.Combine(verDir, versionId + ".json");
            string jar = Path.Combine(verDir, versionId + ".jar");

            if (!Directory.Exists(verDir)) return (false, "папка версии отсутствует");
            if (!File.Exists(json)) return (false, "нет файла описания (.json)");
            if (!File.Exists(jar)) return (false, "нет исполняемого файла (.jar)");
            if (new FileInfo(jar).Length < 1024) return (false, "jar-файл повреждён (слишком мал)");

            return (true, "");
        }

        private async Task ReinstallVersionAsync(string versionId)
        {
            await launcher.InstallAsync(versionId);
        }



        private string FormatDuration(long seconds)
        {
            if (seconds < 60) return seconds + " сек";
            if (seconds < 3600) return (seconds / 60) + " мин";
            return (seconds / 3600) + " ч " + ((seconds % 3600) / 60) + " мин";
        }

        private string GetStatsText(string version)
        {
            var stats = LoadStats();
            if (!stats.TryGetValue(version, out var v) || v.Launches == 0)
                return "Эта версия ещё не запускалась";
            return "Запусков: " + v.Launches + " · В игре: " + FormatDuration(v.Seconds);
        }

        private void ShowSelectedStats()
        {
            if (lstInstalled == null || lstInstalled.SelectedItem == null)
            {
                if (lblInstalledStats != null) lblInstalledStats.Text = "";
                return;
            }
            lblInstalledStats.Text = GetStatsText(lstInstalled.SelectedItem.ToString());
        }

        // ─── Папка игры ────────────────────────────────────────────────────────

        private void BrowseGamePath()
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "Выберите папку для файлов игры",
                UseDescriptionForTitle = true
            };
            if (Directory.Exists(GameDir))
                dlg.SelectedPath = GameDir;

            if (dlg.ShowDialog(this) == DialogResult.OK)
                SetGamePath(dlg.SelectedPath);
        }

        private void ApplyGamePathFromBox()
        {
            string path = txtGamePath.Text.Trim();
            if (path == _gamePath) return;
            SetGamePath(path);
        }

        private void SetGamePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                path = "";

            if (path == _gamePath) return;
            _gamePath = path;
            txtGamePath.Text = path;

            try
            {
                RecreateLauncher();
                RefreshInstalledList();
                FillVersionList();
                UpdatePlayButton();
                lblStatus.Text = "Папка игры: " + GameDir;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось сменить папку игры:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task OnVersionChanged()
        {
            if (_suppressEvents) return;
            await OnLoaderChanged();
            UpdatePlayButton();
        }

        private async Task OnLoaderChanged()
        {
            UpdateLoaderUi();          // ← добавить
            if (_suppressEvents) return;

            string loader = cmbLoader.SelectedItem?.ToString();
            if (loader == "Forge")
            {
                LayoutPlayTab(true);
                await LoadForgeVersions();
            }
            else if (loader == "Fabric")
            {
                LayoutPlayTab(true);
                await LoadFabricVersions();
            }
            else
            {
                LayoutPlayTab(false);
                cmbForgeVersion.Items.Clear();
            }
            UpdatePlayButton();
        }
        private void UpdateLoaderUi()
        {
            if (lblForge == null || cmbForgeVersion == null || cmbLoader == null) return;

            bool isVanilla = (cmbLoader.SelectedItem?.ToString() ?? "") == "Vanilla";

            lblForge.Visible = !isVanilla;
            cmbForgeVersion.Visible = !isVanilla;

            if (!isVanilla)
                lblForge.Text = "Версия " + cmbLoader.SelectedItem + ":";
        }


        private void UpdatePlayButton()
        {
            if (btnPlay == null) return;

            string version = GetSelectedVersionName();
            if (version == null) { btnPlay.Text = "Играть"; return; }

            string loader = cmbLoader.SelectedItem?.ToString() ?? "Vanilla";
            bool installed = IsVersionInstalled(version);

            if (loader == "Forge" && cmbForgeVersion.SelectedItem != null)
            {
                string forgeId = mcForgeId(version, GetSelectedLoaderVersion());
                installed = IsVersionInstalled(forgeId);
            }
            else if (loader == "Fabric" && cmbForgeVersion.SelectedItem != null)
            {
                installed = true;
            }

            btnPlay.Text = installed ? "Играть" : "Установить";
        }

        private static string mcForgeId(string mcVersion, string forgeVersion)
        {
            if (string.IsNullOrEmpty(forgeVersion)) return mcVersion;
            return mcVersion + "-forge-" + forgeVersion;
        }

        private async Task LoadForgeVersions()
        {
            if (cmbLoader.SelectedItem?.ToString() != "Forge" || cmbVersion.SelectedItem == null)
            {
                cmbForgeVersion.Items.Clear();
                return;
            }

            string mcVersion = GetSelectedVersionName();
            int id = ++_loaderQueryId; // токен актуальности запроса
            lblStatus.Text = "Загрузка версий Forge...";

            try
            {
                var loader = new ForgeVersionLoader(Http);
                var versions = await loader.GetForgeVersions(mcVersion);

                if (id != _loaderQueryId) return; // ответ устарел — игнорируем

                cmbForgeVersion.Items.Clear();
                foreach (var v in versions)
                {
                    string forgeId = mcForgeId(mcVersion, v.ForgeVersionName);
                    string mark = IsVersionInstalled(forgeId) ? "  ✓ установлена" : "";
                    cmbForgeVersion.Items.Add(v.ForgeVersionName + mark);
                }

                if (cmbForgeVersion.Items.Count > 0)
                {
                    cmbForgeVersion.SelectedIndex = 0;
                    cmbForgeVersion.Enabled = true;
                    lblStatus.Text = "Готов";
                }
                else
                {
                    cmbForgeVersion.SelectedIndex = -1;
                    cmbForgeVersion.Enabled = false;
                    lblStatus.Text = "Для этой версии нет Forge";
                }
            }
            catch (Exception ex)
            {
                if (id != _loaderQueryId) return;
                cmbForgeVersion.SelectedIndex = -1;
                cmbForgeVersion.Enabled = false;
                lblStatus.Text = "Не удалось загрузить версии Forge: " + ex.Message;
            }

            UpdatePlayButton();
        }

        private async Task LoadFabricVersions()
        {
            if (cmbLoader.SelectedItem?.ToString() != "Fabric" || cmbVersion.SelectedItem == null)
            {
                cmbForgeVersion.Items.Clear();
                return;
            }

            string mcVersion = GetSelectedVersionName();
            int id = ++_loaderQueryId; // токен актуальности запроса
            lblStatus.Text = "Загрузка версий Fabric...";

            try
            {
                var fabricInstaller = new FabricInstaller(Http);
                var loaders = await fabricInstaller.GetLoaders(mcVersion);

                if (id != _loaderQueryId) return; // ответ устарел — игнорируем

                cmbForgeVersion.Items.Clear();
                foreach (var loader in loaders)
                    cmbForgeVersion.Items.Add(loader.Version);

                if (cmbForgeVersion.Items.Count > 0)
                {
                    cmbForgeVersion.SelectedIndex = 0;
                    cmbForgeVersion.Enabled = true;
                    lblStatus.Text = "Готов";
                }
                else
                {
                    cmbForgeVersion.SelectedIndex = -1;
                    cmbForgeVersion.Enabled = false;
                    lblStatus.Text = "Для этой версии нет Fabric";
                }
            }
            catch (Exception ex)
            {
                if (id != _loaderQueryId) return;
                cmbForgeVersion.SelectedIndex = -1;
                cmbForgeVersion.Enabled = false;
                lblStatus.Text = "Ошибка Fabric: " + ex.Message;
            }

            UpdatePlayButton();
        }

        private void LoadSettings()
        {
            if (!File.Exists(SettingsPath)) return;

            try
            {
                string[] parts = File.ReadAllText(SettingsPath).Split('|');
                if (parts.Length >= 5)
                {
                    _savedVersion = parts[1] ?? "";

                    _suppressEvents = true;
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(parts[0]))
                            txtNick.Text = parts[0];

                        if (bool.TryParse(parts[4], out bool show))
                            chkShowSnapshots.Checked = show;

                        if (cmbLoader.Items.Contains(parts[2]))
                            cmbLoader.SelectedItem = parts[2];

                        if (int.TryParse(parts[3], out int ram))
                        {
                            ram = Math.Max((int)nudRam.Minimum, Math.Min((int)nudRam.Maximum, ram));
                            nudRam.Value = ram;
                        }

                        if (parts.Length >= 6)
                        {
                            _gamePath = parts[5] ?? "";
                            txtGamePath.Text = _gamePath;
                        }
                    }
                    finally
                    {
                        _suppressEvents = false;
                    }
                }
            }
            catch { }
        }

        private void SaveSettings()
        {
            try
            {
                string version = GetSelectedVersionName() ?? "";
                string loader = cmbLoader.SelectedItem?.ToString() ?? "Vanilla";
                string nick = txtNick.Text.Replace("|", "");
                string path = string.IsNullOrWhiteSpace(_gamePath) ? "" : _gamePath;
                File.WriteAllText(SettingsPath,
                    $"{nick}|{version}|{loader}|{nudRam.Value}|{chkShowSnapshots.Checked}|{path}");
            }
            catch { }
        }

        private void btnOpenFolder_Click(object sender, EventArgs e)
        {
            try
            {
                if (Directory.Exists(GameDir))
                {
                    Process.Start(new ProcessStartInfo { FileName = GameDir, UseShellExecute = true });
                }
                else
                {
                    MessageBox.Show("Папка игры ещё не создана.\nЗапустите игру хотя бы один раз.",
                        "Папка не найдена", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось открыть папку:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnLogs_Click(object sender, EventArgs e)
        {
            var menu = new ContextMenuStrip();

            menu.Items.Add("Открыть папку логов", null, (s2, e2) =>
            {
                try
                {
                    if (Directory.Exists(LogsDir))
                        Process.Start(new ProcessStartInfo { FileName = LogsDir, UseShellExecute = true });
                    else
                        MessageBox.Show("Папка логов ещё не создана.\nЗапустите игру хотя бы один раз.",
                            "Логи", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Не удалось открыть логи:\n" + ex.Message,
                        "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            });

            menu.Items.Add("Копировать latest.log", null, (s2, e2) =>
            {
                try
                {
                    string log = Path.Combine(LogsDir, "latest.log");
                    if (!File.Exists(log))
                    {
                        MessageBox.Show("Файл latest.log не найден.", "Логи",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    Clipboard.SetText(File.ReadAllText(log));
                    lblStatus.Text = "Лог скопирован в буфер обмена";
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Не удалось скопировать:\n" + ex.Message,
                        "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            });

            menu.Items.Add("Открыть latest.log в блокноте", null, (s2, e2) =>
            {
                string log = Path.Combine(LogsDir, "latest.log");
                if (File.Exists(log))
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "notepad.exe",
                        Arguments = '"' + log + '"',
                        UseShellExecute = true
                    });
                else
                    MessageBox.Show("Файл latest.log не найден.", "Логи",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
            });

            menu.Show(btnLogs, new Point(0, btnLogs.Height));
        }

        private void btnScreens_Click(object sender, EventArgs e)
        {
            try
            {
                string dir = Path.Combine(GameDir, "screenshots");
                if (Directory.Exists(dir))
                    Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
                else
                    MessageBox.Show("Скриншотов ещё нет.\nВ игре нажми F2, чтобы сделать снимок.",
                        "Скриншоты", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось открыть папку скриншотов:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenLatestLog()
        {
            try
            {
                string log = Path.Combine(LogsDir, "latest.log");
                if (File.Exists(log))
                {
                    Process.Start(new ProcessStartInfo { FileName = log, UseShellExecute = true });
                }
                else if (Directory.Exists(LogsDir))
                {
                    Process.Start(new ProcessStartInfo { FileName = LogsDir, UseShellExecute = true });
                }
            }
            catch { }
        }

        private void btnMods_Click(object sender, EventArgs e)
        {
            string mcVersion = GetSelectedVersionName();
            if (mcVersion == null)
            {
                MessageBox.Show("Сначала выберите версию игры.", "Внимание",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string loader = cmbLoader.SelectedItem?.ToString() ?? "Vanilla";

            if (loader == "Vanilla")
            {
                var r = MessageBox.Show(
                    "Моды требуют Forge или Fabric.\nОткрыть каталог всё равно?",
                    "Моды", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (r != DialogResult.Yes) return;
            }

            string loaderLower = loader == "Vanilla" ? null : loader.ToLowerInvariant();

            try
            {
                using var browser = new ModrinthBrowser(mcVersion, loaderLower, ModsDir);
                browser.ShowDialog(this);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось открыть каталог модов:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnInstalledPlay_Click(object sender, EventArgs e)
        {
            if (lstInstalled.SelectedItem == null)
            {
                MessageBox.Show("Выберите версию из списка.", "Внимание",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string version = lstInstalled.SelectedItem.ToString();
            SwitchTab(0);

            _suppressEvents = true;
            try
            {
                bool found = false;
                for (int i = 0; i < cmbVersion.Items.Count; i++)
                {
                    if (GetBaseName(cmbVersion.Items[i].ToString()) == version)
                    {
                        cmbVersion.SelectedIndex = i;
                        found = true;
                        break;
                    }
                }

                cmbLoader.SelectedItem = "Vanilla";
                if (found)
                    FillVersionList();
            }
            finally
            {
                _suppressEvents = false;
            }

            btnPlay.PerformClick();
        }

        private void btnInstalledDelete_Click(object sender, EventArgs e)
        {
            if (lstInstalled.SelectedItem == null) return;

            string version = lstInstalled.SelectedItem.ToString();
            var result = MessageBox.Show(
                $"Удалить версию {version}?\nПапка будет удалена полностью.",
                "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

            if (result != DialogResult.Yes) return;

            try
            {
                string path = Path.Combine(VersionsDir, version);
                if (Directory.Exists(path))
                    Directory.Delete(path, true);

                RefreshInstalledList();
                FillVersionList();
                UpdatePlayButton();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось удалить версию:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // Принудительная переустановка выбранной версии (докачивает недостающие файлы)
        private async void btnInstalledRepair_Click(object sender, EventArgs e)
        {
            if (lstInstalled.SelectedItem == null)
            {
                MessageBox.Show("Выберите версию из списка.", "Внимание",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string version = lstInstalled.SelectedItem.ToString();

            btnInstalledRepair.Enabled = false;
            prbProgress.Value = 0;
            lblStatus.Text = "Проверка файлов " + version + "...";

            try
            {
                await launcher.InstallAsync(version);
                lblStatus.Text = "Файлы восстановлены";
            }
            catch (Exception ex)
            {
                lblStatus.Text = "Ошибка восстановления";
                MessageBox.Show("Не удалось восстановить файлы:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnInstalledRepair.Enabled = true;
                _suppressEvents = true;
                try { FillVersionList(); } finally { _suppressEvents = false; }
                UpdatePlayButton();
            }
        }

        // Выход игры: статус + диагностика по коду выхода
        private void OnGameExited(object sender, EventArgs e)
        {
            // Фиксируем сессию: запуски и время в игре
            if (_sessionVersion != null)
            {
                long secs = (long)(DateTime.Now - _sessionStart).TotalSeconds;
                AddSessionToStats(_sessionVersion, secs);
                _sessionVersion = null;
            }

            int code = -1;
            try
            {
                if (_currentProcess != null) code = _currentProcess.ExitCode;
            }
            catch { }

            SafeUI(() =>
            {
                if (code == 0)
                {
                    lblStatus.Text = "Игра закрыта";
                }
                else
                {
                    lblStatus.Text = "Игра закрылась с ошибкой (код " + code + ")";
                    var r = MessageBox.Show(
                        "Похоже, игра завершилась с ошибкой (код " + code + ").\nОткрыть последний лог?",
                        "Ошибка игры", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (r == DialogResult.Yes)
                        OpenLatestLog();
                }

                _currentProcess = null;
                ShowSelectedStats();
                UpdatePlayButton();
            });
        }

        private async void btnPlay_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtNick.Text) || cmbVersion.SelectedItem == null)
            {
                MessageBox.Show("Введите ник и выберите версию.", "Внимание",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!NickRegex.IsMatch(txtNick.Text.Trim()))
            {
                var r = MessageBox.Show(
                    "Ник выглядит некорректно: 3-16 символов, латинские буквы, цифры и _.\nЗапустить всё равно?",
                    "Проверка ника", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }

            // Блокировка повторного запуска, если игра ещё работает
            if (_currentProcess != null && !_currentProcess.HasExited)
            {
                var r = MessageBox.Show(
                    "Игра уже запущена.\nЗапустить ещё одну копию?",
                    "Уже запущено", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }

            string nick = txtNick.Text.Trim();
            string mcVersion = GetSelectedVersionName();
            string loader = cmbLoader.SelectedItem?.ToString() ?? "Vanilla";

            SaveSettings();

            btnPlay.Enabled = false;
            prbProgress.Value = 0;
            lblStatus.Text = "Подготовка...";

            try
            {
                var session = MSession.GetOfflineSession(nick);
                string launchVersion = mcVersion;

                // Проверка целостности версии перед запуском
                var (intOk, intProblem) = CheckVersionIntegrity(launchVersion);
                if (!intOk)
                {
                    var ans = MessageBox.Show(
                        "Версия " + launchVersion + " установлена не полностью: " + intProblem + ".\n\nПереустановить?",
                        "Проверка файлов", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (ans != DialogResult.Yes)
                    {
                        lblStatus.Text = "Запуск отменён";
                        return;
                    }

                    btnPlay.Enabled = false;
                    lblStatus.Text = "Переустановка " + launchVersion + "...";
                    try
                    {
                        await ReinstallVersionAsync(launchVersion);
                        lblStatus.Text = "Переустановлено";
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Не удалось переустановить:\n" + ex.Message, "Ошибка",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    finally
                    {
                        btnPlay.Enabled = true;
                    }
                }

                if (loader == "Vanilla")
                {
                    if (!IsVersionInstalled(mcVersion))
                    {
                        lblStatus.Text = "Установка " + mcVersion + "...";
                        await launcher.InstallAsync(mcVersion);
                    }
                }
                else if (loader == "Forge")
                {
                    if (cmbForgeVersion.SelectedItem == null)
                    {
                        MessageBox.Show("Выберите версию Forge.", "Внимание",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    // Сначала ставим ванилу, если её нет — Forge строит поверх неё
                    if (!IsVersionInstalled(mcVersion))
                    {
                        lblStatus.Text = "Установка " + mcVersion + "...";
                        await launcher.InstallAsync(mcVersion);
                    }

                    string forgeVersion = GetSelectedLoaderVersion();
                    lblStatus.Text = "Установка Forge " + forgeVersion + "...";

                    var forgeInstaller = new ForgeInstaller(launcher);
                    launchVersion = await forgeInstaller.Install(mcVersion, forgeVersion, new ForgeInstallOptions());
                }
                else if (loader == "Fabric")
                {
                    // Предустановка ванилы для Fabric
                    if (!IsVersionInstalled(mcVersion))
                    {
                        lblStatus.Text = "Установка " + mcVersion + "...";
                        await launcher.InstallAsync(mcVersion);
                    }

                    string loaderVer = GetSelectedLoaderVersion();
                    lblStatus.Text = "Установка Fabric " + loaderVer + "...";

                    var fabricInstaller = new FabricInstaller(Http);
                    var path = new MinecraftPath(GameDir);
                    launchVersion = await fabricInstaller.Install(mcVersion, loaderVer, path);

                    lblStatus.Text = "Загрузка библиотек Fabric...";
                    await launcher.InstallAsync(launchVersion);
                }

                var option = new MLaunchOption
                {
                    MaximumRamMb = (int)nudRam.Value,
                    Session = session
                };

                lblStatus.Text = "Запуск Minecraft...";
                var process = await launcher.InstallAndBuildProcessAsync(launchVersion, option);
                process.Start();

                // Отслеживание выхода игры
                var proc = process as System.Diagnostics.Process;
                if (proc != null)
                {
                    _currentProcess = proc;
                    proc.Exited -= OnGameExited;
                    proc.Exited += OnGameExited;
                    try { proc.EnableRaisingEvents = true; } catch { }
                }

                _sessionVersion = launchVersion;
                _sessionStart = DateTime.Now;

                lblStatus.Text = "Игра запущена";

                // Обновляем отметки установленных версий после установки
                _suppressEvents = true;
                try { FillVersionList(); } finally { _suppressEvents = false; }
                UpdatePlayButton();
            }
            catch (Exception ex)
            {
                lblStatus.Text = "Ошибка запуска";
                MessageBox.Show("Ошибка при запуске:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnPlay.Enabled = true;
            }

        }



    }

    // ─── Каталог модов Modrinth ─────────────────────────────────────────────────

    [System.ComponentModel.DesignerCategory("Code")]
    public class ModrinthBrowser : Form
    {
        private static readonly Color BgDark = Color.FromArgb(24, 26, 36);
        private static readonly Color BgPanel = Color.FromArgb(34, 38, 52);
        private static readonly Color BgInput = Color.FromArgb(46, 51, 68);
        private static readonly Color BorderCol = Color.FromArgb(70, 80, 110);
        private static readonly Color AccentBlue = Color.FromArgb(64, 110, 170);
        private static readonly Color AccentBlueHover = Color.FromArgb(52, 92, 145);
        private static readonly Color AccentGreen = Color.FromArgb(76, 175, 80);
        private static readonly Color AccentGreenHover = Color.FromArgb(56, 142, 60);
        private static readonly Color AccentRed = Color.FromArgb(170, 60, 60);
        private static readonly Color AccentRedHover = Color.FromArgb(140, 50, 50);
        private static readonly Color FgText = Color.FromArgb(230, 232, 240);
        private static readonly Color FgMuted = Color.FromArgb(140, 146, 165);

        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var c = new HttpClient();
            c.DefaultRequestHeaders.UserAgent.ParseAdd("V4IHub/1.0 (Minecraft launcher)");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            return c;
        }

        private class ModHit
        {
            public string Title;
            public string Slug;
            public string ProjectId;
            public string Desc;
            public long Downloads;
        }

        private readonly string _mcVersion;
        private readonly string _loader; // null для Vanilla
        private readonly string _modsDir;

        private Button btnTabSearch;
        private Button btnTabInstalled;
        private Panel panelSearch;
        private Panel panelInstalled;

        private TextBox txtSearch;
        private Button btnSearch;
        private ListBox lstResults;
        private Label lblDesc;
        private NeonsProgress prb;
        private Label lblStatus;
        private Button btnDownload;

        private ListBox lstInstalled;
        private Label lblInstStatus;
        private Button btnToggle;
        private Button btnDelete;
        private Button btnOpenFolder;

        private List<ModHit> _hits = new List<ModHit>();
        private List<string> _installedFiles = new List<string>();
        private bool _busy;

        public ModrinthBrowser(string mcVersion, string loader, string modsDir)
        {
            _mcVersion = mcVersion;
            _loader = loader;
            _modsDir = modsDir;

            Text = "Моды (Modrinth) — " + mcVersion + (loader != null ? " / " + loader : " / без загрузчика");
            ClientSize = new Size(560, 570);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = BgDark;
            ForeColor = FgText;
            Font = new Font("Segoe UI", 9.5f);

            btnTabSearch = new Button
            {
                Text = "Поиск",
                Location = new Point(15, 10),
                Size = new Size(130, 28),
                BackColor = AccentBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                TabStop = false,
                Cursor = Cursors.Hand
            };
            btnTabSearch.FlatAppearance.BorderSize = 0;
            btnTabSearch.Click += (s, e) => SwitchTab(0);

            btnTabInstalled = new Button
            {
                Text = "Установленные",
                Location = new Point(149, 10),
                Size = new Size(140, 28),
                BackColor = BgDark,
                ForeColor = FgMuted,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                TabStop = false,
                Cursor = Cursors.Hand
            };
            btnTabInstalled.FlatAppearance.BorderSize = 1;
            btnTabInstalled.FlatAppearance.BorderColor = BorderCol;
            btnTabInstalled.FlatAppearance.MouseOverBackColor = BgInput;
            btnTabInstalled.Click += (s, e) => SwitchTab(1);

            panelSearch = new Panel
            {
                Location = new Point(15, 48),
                Size = new Size(530, 505),
                BackColor = BgDark
            };

            panelInstalled = new Panel
            {
                Location = new Point(15, 48),
                Size = new Size(530, 505),
                BackColor = BgDark,
                Visible = false
            };

            BuildSearchPanel();
            BuildInstalledPanel();

            Controls.AddRange(new Control[] { btnTabSearch, btnTabInstalled, panelSearch, panelInstalled });

            SwitchTab(0);
            RefreshInstalled();

            Shown += async (s, e) => await SearchAsync();
        }

        private void SwitchTab(int index)
        {
            if (index == 0)
            {
                panelSearch.Visible = true;
                panelInstalled.Visible = false;
                btnTabSearch.BackColor = AccentBlue;
                btnTabSearch.ForeColor = Color.White;
                btnTabInstalled.BackColor = BgDark;
                btnTabInstalled.ForeColor = FgMuted;
            }
            else
            {
                panelSearch.Visible = false;
                panelInstalled.Visible = true;
                btnTabSearch.BackColor = BgDark;
                btnTabSearch.ForeColor = FgMuted;
                btnTabInstalled.BackColor = AccentBlue;
                btnTabInstalled.ForeColor = Color.White;
                RefreshInstalled();
            }
        }

        private Button MakeFlatButton(string text, int x, int y, int w, int h, Color back, Color hover)
        {
            var b = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, h),
                BackColor = back,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = hover;
            return b;
        }

        private void BuildSearchPanel()
        {
            txtSearch = new TextBox
            {
                Location = new Point(0, 5),
                Width = 435,
                BackColor = BgInput,
                ForeColor = FgText,
                BorderStyle = BorderStyle.FixedSingle
            };
            txtSearch.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    var _ = SearchAsync();
                }
            };

            btnSearch = new Button
            {
                Text = "Поиск",
                Location = new Point(445, 4),
                Size = new Size(85, 26),
                BackColor = AccentBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnSearch.FlatAppearance.BorderSize = 0;
            btnSearch.FlatAppearance.MouseOverBackColor = AccentBlueHover;
            btnSearch.Click += async (s, e) => await SearchAsync();

            lstResults = new ListBox
            {
                Location = new Point(0, 42),
                Size = new Size(530, 235),
                BackColor = BgInput,
                ForeColor = FgText,
                BorderStyle = BorderStyle.FixedSingle,
                HorizontalScrollbar = true,
                ItemHeight = 18
            };
            lstResults.SelectedIndexChanged += (s, e) =>
            {
                int idx = lstResults.SelectedIndex;
                if (idx >= 0 && idx < _hits.Count)
                {
                    var h = _hits[idx];
                    lblDesc.Text = h.Desc;
                    btnDownload.Enabled = !_busy;
                }
                else
                {
                    lblDesc.Text = "";
                    btnDownload.Enabled = false;
                }
            };

            lblDesc = new Label
            {
                Location = new Point(0, 287),
                Size = new Size(530, 40),
                AutoSize = false,
                ForeColor = FgMuted
            };

            prb = new NeonsProgress
            {
                Location = new Point(0, 335),
                Size = new Size(530, 18),
                Value = 0,
                BarColor = AccentBlue
            };

            lblStatus = new Label
            {
                Location = new Point(0, 359),
                AutoSize = true,
                ForeColor = FgMuted,
                Text = "Поиск популярных модов..."
            };

            btnDownload = new Button
            {
                Text = "Скачать выбранный мод",
                Location = new Point(0, 385),
                Size = new Size(530, 38),
                BackColor = AccentGreen,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Enabled = false
            };
            btnDownload.FlatAppearance.BorderSize = 0;
            btnDownload.FlatAppearance.MouseOverBackColor = AccentGreenHover;
            btnDownload.Click += async (s, e) => await DownloadAsync();

            panelSearch.Controls.AddRange(new Control[]
            {
            txtSearch, btnSearch, lstResults, lblDesc, prb, lblStatus, btnDownload
            });
        }

        private void BuildInstalledPanel()
        {
            lblInstStatus = new Label
            {
                Location = new Point(0, 8),
                AutoSize = true,
                ForeColor = FgText,
                Text = "Установлено модов: 0"
            };

            lstInstalled = new ListBox
            {
                Location = new Point(0, 34),
                Size = new Size(530, 330),
                BackColor = BgInput,
                ForeColor = FgText,
                BorderStyle = BorderStyle.FixedSingle,
                ItemHeight = 18
            };
            lstInstalled.SelectedIndexChanged += (s, e) =>
            {
                bool sel = lstInstalled.SelectedIndex >= 0;
                btnToggle.Enabled = sel;
                btnDelete.Enabled = sel;
            };

            btnToggle = MakeFlatButton("Включить / Выключить", 0, 380, 260, 38, AccentBlue, AccentBlueHover);
            btnToggle.Enabled = false;
            btnToggle.Click += (s, e) => ToggleSelected();

            btnDelete = MakeFlatButton("Удалить", 270, 380, 260, 38, AccentRed, AccentRedHover);
            btnDelete.Enabled = false;
            btnDelete.Click += (s, e) => DeleteSelected();

            btnOpenFolder = MakeFlatButton("Открыть папку mods", 0, 428, 530, 34, BgInput, BgPanel);
            btnOpenFolder.Click += (s, e) =>
            {
                try
                {
                    Directory.CreateDirectory(_modsDir);
                    Process.Start(new ProcessStartInfo { FileName = _modsDir, UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Не удалось открыть папку:\n" + ex.Message, "Ошибка",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };

            panelInstalled.Controls.AddRange(new Control[]
            {
            lblInstStatus, lstInstalled, btnToggle, btnDelete, btnOpenFolder
            });
        }

        private void RefreshInstalled()
        {
            _installedFiles.Clear();
            lstInstalled.Items.Clear();

            if (Directory.Exists(_modsDir))
            {
                var files = Directory.GetFiles(_modsDir)
                    .Where(f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                    .ToList();

                foreach (var f in files)
                {
                    string name = Path.GetFileName(f);
                    long size = new FileInfo(f).Length;
                    _installedFiles.Add(f);

                    string disp;
                    if (name.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
                        disp = name.Substring(0, name.Length - ".disabled".Length) + "  [ВЫКЛ]";
                    else
                        disp = name;

                    lstInstalled.Items.Add(disp + "   (" + (size / 1024) + " КБ)");
                }
            }

            lblInstStatus.Text = "Установлено модов: " + _installedFiles.Count;
            btnToggle.Enabled = false;
            btnDelete.Enabled = false;
        }

        private void ToggleSelected()
        {
            int idx = lstInstalled.SelectedIndex;
            if (idx < 0 || idx >= _installedFiles.Count) return;

            string path = _installedFiles[idx];
            try
            {
                if (path.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
                {
                    string newPath = path.Substring(0, path.Length - ".disabled".Length);
                    if (File.Exists(newPath)) File.Delete(newPath);
                    File.Move(path, newPath);
                }
                else
                {
                    string newPath = path + ".disabled";
                    if (File.Exists(newPath)) File.Delete(newPath);
                    File.Move(path, newPath);
                }
                RefreshInstalled();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось переключить мод:\n" + ex.Message, "Ошибка",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DeleteSelected()
        {
            int idx = lstInstalled.SelectedIndex;
            if (idx < 0 || idx >= _installedFiles.Count) return;

            string name = Path.GetFileName(_installedFiles[idx]);
            var r = MessageBox.Show("Удалить мод " + name + "?", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r != DialogResult.Yes) return;

            try
            {
                File.Delete(_installedFiles[idx]);
                RefreshInstalled();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось удалить мод:\n" + ex.Message, "Ошибка",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task SearchAsync()
        {
            if (_busy) return;
            _busy = true;
            btnSearch.Enabled = false;
            btnDownload.Enabled = false;
            lblStatus.Text = "Поиск...";

            try
            {
                string query = txtSearch.Text.Trim();

                // facets: ограничиваем версию игры и загрузчик
                var facets = new List<string[]>();
                facets.Add(new[] { "versions:" + _mcVersion });
                if (_loader != null)
                    facets.Add(new[] { "categories:" + _loader });

                string facetsJson = JsonSerializer.Serialize(facets);
                string url = "https://api.modrinth.com/v2/search?limit=40&index=downloads" +
                             "&query=" + Uri.EscapeDataString(query) +
                             "&facets=" + Uri.EscapeDataString(facetsJson);

                string json = await Http.GetStringAsync(url);
                ParseSearch(json);

                lstResults.Items.Clear();
                foreach (var h in _hits)
                    lstResults.Items.Add(h.Title + "   ↓ " + h.Downloads.ToString("N0"));

                lblStatus.Text = _hits.Count == 0 ? "Ничего не найдено" : "Найдено: " + _hits.Count;
            }
            catch (Exception ex)
            {
                lblStatus.Text = "Ошибка поиска: " + ex.Message;
            }
            finally
            {
                _busy = false;
                btnSearch.Enabled = true;
            }
        }

        private void ParseSearch(string json)
        {
            _hits.Clear();
            using var doc = JsonDocument.Parse(json);

            if (!doc.RootElement.TryGetProperty("hits", out var hits)) return;

            foreach (var hit in hits.EnumerateArray())
            {
                string title = hit.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                string slug = hit.TryGetProperty("slug", out var sl) && sl.ValueKind == JsonValueKind.String ? sl.GetString() : null;
                string id = hit.TryGetProperty("project_id", out var pid) && pid.ValueKind == JsonValueKind.String ? pid.GetString() : null;
                string desc = hit.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : "";
                long dl = hit.TryGetProperty("downloads", out var dn) && dn.ValueKind == JsonValueKind.Number ? dn.GetInt64() : 0;

                if (string.IsNullOrEmpty(id)) continue;

                _hits.Add(new ModHit
                {
                    Title = title ?? slug ?? id,
                    Slug = slug ?? "",
                    ProjectId = id,
                    Desc = desc ?? "",
                    Downloads = dl
                });
            }
        }

        private async Task DownloadAsync()
        {
            int idx = lstResults.SelectedIndex;
            if (idx < 0 || idx >= _hits.Count || _busy) return;

            _busy = true;
            btnDownload.Enabled = false;
            var hit = _hits[idx];
            prb.Value = 0;
            lblStatus.Text = "Получаем версии мода...";

            try
            {
                Directory.CreateDirectory(_modsDir);

                string gv = JsonSerializer.Serialize(new[] { _mcVersion });
                string url = "https://api.modrinth.com/v2/project/" +
                             Uri.EscapeDataString(hit.ProjectId) +
                             "/version?game_versions=" + Uri.EscapeDataString(gv);
                if (_loader != null)
                {
                    string ld = JsonSerializer.Serialize(new[] { _loader });
                    url += "&loaders=" + Uri.EscapeDataString(ld);
                }

                string json = await Http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
                {
                    lblStatus.Text = "Нет сборок мода для этой версии и загрузчика";
                    return;
                }

                var first = root[0];
                string fileName = null;
                string fileUrl = null;
                long fileSize = 0;

                foreach (var f in first.GetProperty("files").EnumerateArray())
                {
                    bool primary = f.TryGetProperty("primary", out var p) && p.ValueKind == JsonValueKind.True;
                    if (primary || fileName == null)
                    {
                        fileName = f.GetProperty("filename").GetString();
                        fileUrl = f.GetProperty("url").GetString();
                        fileSize = f.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number ? sz.GetInt64() : 0;
                        if (primary) break;
                    }
                }

                if (string.IsNullOrEmpty(fileUrl))
                {
                    lblStatus.Text = "Файл не найден";
                    return;
                }

                lblStatus.Text = "Скачивание: " + fileName;
                using var resp = await Http.GetAsync(fileUrl);
                resp.EnsureSuccessStatusCode();

                long total = resp.Content.Headers.ContentLength ?? fileSize;

                using (var httpStream = await resp.Content.ReadAsStreamAsync())
                using (var fs = new FileStream(Path.Combine(_modsDir, fileName), FileMode.Create, FileAccess.Write))
                {
                    var buffer = new byte[81920];
                    long read = 0;
                    int n;
                    while ((n = await httpStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                    {
                        await fs.WriteAsync(buffer, 0, n);
                        read += n;
                        if (total > 0)
                            prb.Value = (int)(read * 100 / total);
                    }
                }

                prb.Value = 100;
                lblStatus.Text = "Готово: " + fileName + " сохранён в mods";
                RefreshInstalled();
            }
            catch (Exception ex)
            {
                lblStatus.Text = "Ошибка: " + ex.Message;
            }
            finally
            {
                _busy = false;
                btnDownload.Enabled = lstResults.SelectedIndex >= 0;
            }
        }
    }

    // Кастомный тёмный ComboBox
    [System.ComponentModel.DesignerCategory("Code")]
    public class DarkCombo : ComboBox
    {
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Color BorderColor { get; set; } = Color.FromArgb(70, 80, 110);

        public DarkCombo()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
            BackColor = Color.FromArgb(46, 51, 68);
            ForeColor = Color.FromArgb(230, 232, 240);
            ItemHeight = 20;
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;

            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color bg = selected ? Color.FromArgb(64, 110, 170) : Color.FromArgb(46, 51, 68);
            Color fg = selected ? Color.White : Color.FromArgb(230, 232, 240);

            using (var b = new SolidBrush(bg))
                e.Graphics.FillRectangle(b, e.Bounds);

            TextRenderer.DrawText(
                e.Graphics,
                Items[e.Index].ToString(),
                Font,
                e.Bounds,
                fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }
    }

    // Прогресс-бар
    [System.ComponentModel.DesignerCategory("Code")]
    public class NeonsProgress : Control
    {
        private int _value;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        [System.ComponentModel.DefaultValue(0)]
        public int Value
        {
            get => _value;
            set { _value = Math.Max(0, Math.Min(100, value)); Invalidate(); }
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Color BarColor { get; set; } = Color.FromArgb(64, 110, 170);

        public NeonsProgress()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.DoubleBuffer, true);
            Height = 18;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (var bg = new SolidBrush(Color.FromArgb(46, 51, 68)))
                g.FillRectangle(bg, 0, 0, Width, Height);

            using (var pen = new Pen(Color.FromArgb(70, 80, 110)))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

            int fill = (int)((Width - 4) * (_value / 100.0));
            if (fill > 0)
            {
                using (var brush = new LinearGradientBrush(
                    new Rectangle(2, 2, fill, Height - 4),
                    Color.FromArgb(40, 80, 130),
                    BarColor,
                    LinearGradientMode.Horizontal))
                {
                    g.FillRectangle(brush, 2, 2, fill, Height - 4);
                }
            }
        }
    }
}
