using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using AutoUpdaterDotNET;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.Installer.Forge;
using CmlLib.Core.Installer.Forge.Versions;
using CmlLib.Core.ModLoaders.FabricMC;
using CmlLib.Core.Installers;
using CmlLib.Core.ProcessBuilder;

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

        private const string GitHubUrl = "https://github.com/n1k399";
        private const string UpdatesUrl = "https://github.com/n1k399/V4IHub/releases/latest/download/updates.xml";

        private Button btnTabPlay;
        private Button btnTabInstalled;

        private Panel panelPlay;
        private Panel panelInstalled;

        private TextBox txtNick;
        private DarkCombo cmbVersion;
        private CheckBox chkShowSnapshots;
        private DarkCombo cmbLoader;
        private Label lblForge;
        private DarkCombo cmbForgeVersion;
        private Label lblRam;
        private NumericUpDown nudRam;
        private DarkCombo cmbRamPreset;
        private Button btnPlay;
        private Button btnOpenFolder;
        private NeonsProgress prbProgress;
        private Label lblStatus;

        private ListBox lstInstalled;
        private Button btnInstalledPlay;
        private Button btnInstalledDelete;
        private Button btnInstalledRefresh;

        private Button btnRefresh;
        private Button btnAbout;

        private CmlLib.Core.MinecraftLauncher launcher;
        private List<string> allVersions = new List<string>();

        private string SettingsPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");

        private string McDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");

        private string VersionsDir => Path.Combine(McDir, "versions");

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
            Load += Form1_Load;
            FormClosing += (s, e) => SaveSettings();

            // Автопроверка обновлений при запуске (раскомментируй, когда будет релиз)
            // AutoUpdater.Start(UpdatesUrl);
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
                           "Оффлайн-режим\n\n" +
                           "Разработчик: vulcher4\n\n" +
                           "© 2026 V4I Hub",
                    Location = new Point(20, 15),
                    Size = new Size(340, 170),
                    ForeColor = FgText,
                    BackColor = Color.Transparent
                };

                var linkGithub = new LinkLabel
                {
                    Text = "GitHub: " + GitHubUrl,
                    Location = new Point(20, 190),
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

        private void BuildPlayTab(Panel parent)
        {
            var lblNick = MakeLabel("Ник:", 20, 25);
            txtNick = new TextBox
            {
                Text = "Player",
                Location = new Point(180, 22),
                Width = 260,
                BackColor = BgInput,
                ForeColor = FgText,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9.5f)
            };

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
            chkShowSnapshots.CheckedChanged += (s, e) => FillVersionList();

            var lblLoader = MakeLabel("Загрузчик:", 20, 135);
            cmbLoader = MakeCombo(180, 132, 260);
            cmbLoader.Items.AddRange(new object[] { "Vanilla", "Forge", "Fabric" });
            cmbLoader.SelectedIndex = 0;
            cmbLoader.SelectedIndexChanged += async (s, e) => await OnLoaderChanged();

            lblForge = MakeLabel("Версия модлоадера:", 20, 205);
            cmbForgeVersion = MakeCombo(180, 202, 260);

            int optimal = GetOptimalRamMb();

            lblRam = MakeLabel("RAM (МБ):", 20, 245);
            nudRam = new NumericUpDown
            {
                Location = new Point(180, 242),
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

            cmbRamPreset = MakeCombo(310, 242, 130);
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

            btnPlay = new Button
            {
                Text = "Играть",
                Location = new Point(180, 285),
                Width = 260,
                Height = 42,
                Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
                BackColor = AccentGreen,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnPlay.FlatAppearance.BorderSize = 0;
            btnPlay.FlatAppearance.MouseOverBackColor = AccentGreenHover;
            btnPlay.Click += btnPlay_Click;

            btnOpenFolder = new Button
            {
                Text = "Открыть .minecraft",
                Location = new Point(180, 337),
                Width = 260,
                Height = 32,
                BackColor = AccentBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnOpenFolder.FlatAppearance.BorderSize = 0;
            btnOpenFolder.FlatAppearance.MouseOverBackColor = AccentBlueHover;
            btnOpenFolder.Click += btnOpenFolder_Click;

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
                Location = new Point(180, 410),
                AutoSize = true,
                ForeColor = FgMuted,
                BackColor = Color.Transparent
            };

            parent.Controls.AddRange(new Control[]
            {
                lblNick, txtNick,
                lblVer, cmbVersion,
                chkShowSnapshots,
                lblLoader, cmbLoader,
                lblForge, cmbForgeVersion,
                lblRam, nudRam, cmbRamPreset,
                btnPlay, btnOpenFolder,
                prbProgress, lblStatus
            });

            LayoutPlayTab(false);
        }

        private void LayoutPlayTab(bool modLoaderVisible)
        {
            int ramY = modLoaderVisible ? 220 : 180;
            int btnY = modLoaderVisible ? 260 : 220;
            int folderY = modLoaderVisible ? 312 : 272;
            int progressY = modLoaderVisible ? 360 : 320;
            int statusY = modLoaderVisible ? 385 : 345;

            lblForge.Visible = modLoaderVisible;
            cmbForgeVersion.Visible = modLoaderVisible;

            if (modLoaderVisible)
            {
                lblForge.Location = new Point(20, 175);
                cmbForgeVersion.Location = new Point(180, 172);
            }

            lblRam.Location = new Point(20, ramY);
            nudRam.Location = new Point(180, ramY - 3);
            cmbRamPreset.Location = new Point(310, ramY - 3);

            btnPlay.Location = new Point(180, btnY);
            btnOpenFolder.Location = new Point(180, folderY);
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

            btnInstalledPlay = new Button
            {
                Text = "Играть",
                Location = new Point(20, 465),
                Width = 135,
                Height = 36,
                BackColor = AccentGreen,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnInstalledPlay.FlatAppearance.BorderSize = 0;
            btnInstalledPlay.FlatAppearance.MouseOverBackColor = AccentGreenHover;
            btnInstalledPlay.Click += btnInstalledPlay_Click;

            btnInstalledDelete = new Button
            {
                Text = "Удалить",
                Location = new Point(165, 465),
                Width = 135,
                Height = 36,
                BackColor = Color.FromArgb(170, 60, 60),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnInstalledDelete.FlatAppearance.BorderSize = 0;
            btnInstalledDelete.FlatAppearance.MouseOverBackColor = Color.FromArgb(140, 50, 50);
            btnInstalledDelete.Click += btnInstalledDelete_Click;

            btnInstalledRefresh = new Button
            {
                Text = "Обновить",
                Location = new Point(310, 465),
                Width = 140,
                Height = 36,
                BackColor = AccentBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnInstalledRefresh.FlatAppearance.BorderSize = 0;
            btnInstalledRefresh.FlatAppearance.MouseOverBackColor = AccentBlueHover;
            btnInstalledRefresh.Click += (s, e) => RefreshInstalledList();

            parent.Controls.AddRange(new Control[]
            {
                lbl, lstInstalled,
                btnInstalledPlay, btnInstalledDelete, btnInstalledRefresh
            });
        }

        // ─── Логика ─────────────────────────────────────────────────────────────

        private async void Form1_Load(object sender, EventArgs e)
        {
            lblStatus.Text = "Загрузка списка версий...";
            btnPlay.Enabled = false;

            try
            {
                var versions = await launcher.GetAllVersionsAsync();
                allVersions = versions.Select(v => v.Name).ToList();
                FillVersionList();

                LoadSettings();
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
            }
        }

        private bool IsVersionInstalled(string versionName)
        {
            return Directory.Exists(Path.Combine(VersionsDir, versionName));
        }

        private void RefreshInstalledList()
        {
            lstInstalled.Items.Clear();
            if (!Directory.Exists(VersionsDir)) return;

            try
            {
                foreach (var dir in Directory.GetDirectories(VersionsDir))
                {
                    string name = Path.GetFileName(dir);
                    if (!string.IsNullOrWhiteSpace(name))
                        lstInstalled.Items.Add(name);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось прочитать список версий:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void FillVersionList()
        {
            if (cmbVersion == null || allVersions == null) return;

            string current = GetSelectedVersionName();
            cmbVersion.Items.Clear();

            foreach (var name in allVersions)
            {
                bool isRelease = Regex.IsMatch(name, @"^\d+\.\d+(\.\d+)?$");
                if (!chkShowSnapshots.Checked && !isRelease) continue;

                string display = IsVersionInstalled(name) ? name + "  ✓ установлена" : name;
                cmbVersion.Items.Add(display);
            }

            if (current != null)
            {
                for (int i = 0; i < cmbVersion.Items.Count; i++)
                {
                    if (cmbVersion.Items[i].ToString().StartsWith(current))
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
            return cmbVersion.SelectedItem.ToString().Replace("  ✓ установлена", "");
        }

        private async Task OnVersionChanged()
        {
            await OnLoaderChanged();
            UpdatePlayButton();
        }

        private async Task OnLoaderChanged()
        {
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

        private void UpdatePlayButton()
        {
            string version = GetSelectedVersionName();
            if (version == null) { btnPlay.Text = "Играть"; return; }

            string loader = cmbLoader.SelectedItem?.ToString() ?? "Vanilla";
            bool installed = IsVersionInstalled(version);

            if (loader == "Forge" && cmbForgeVersion.SelectedItem != null)
                installed = true;

            btnPlay.Text = installed ? "Играть" : "Установить";
        }

        private async Task LoadForgeVersions()
        {
            if (cmbLoader.SelectedItem?.ToString() != "Forge" || cmbVersion.SelectedItem == null)
            {
                cmbForgeVersion.Items.Clear();
                return;
            }

            string mcVersion = GetSelectedVersionName();
            lblStatus.Text = "Загрузка версий Forge...";

            try
            {
                using var client = new System.Net.Http.HttpClient();
                var loader = new ForgeVersionLoader(client);
                var versions = await loader.GetForgeVersions(mcVersion);

                cmbForgeVersion.Items.Clear();
                foreach (var v in versions)
                    cmbForgeVersion.Items.Add(v.ForgeVersionName);

                if (cmbForgeVersion.Items.Count > 0)
                {
                    cmbForgeVersion.SelectedIndex = 0;
                    cmbForgeVersion.Enabled = true;
                }
                else
                {
                    cmbForgeVersion.Enabled = false;
                    lblStatus.Text = "Для этой версии нет Forge";
                }
            }
            catch
            {
                cmbForgeVersion.Enabled = false;
                lblStatus.Text = "Не удалось загрузить версии Forge";
            }
        }

        private async Task LoadFabricVersions()
        {
            if (cmbLoader.SelectedItem?.ToString() != "Fabric" || cmbVersion.SelectedItem == null)
            {
                cmbForgeVersion.Items.Clear();
                return;
            }

            string mcVersion = GetSelectedVersionName();
            lblStatus.Text = "Загрузка версий Fabric...";

            try
            {
                var fabricInstaller = new FabricInstaller(new System.Net.Http.HttpClient());
                var loaders = await fabricInstaller.GetLoaders(mcVersion);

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
                    cmbForgeVersion.Enabled = false;
                    lblStatus.Text = "Для этой версии нет Fabric";
                }
            }
            catch (Exception ex)
            {
                cmbForgeVersion.Enabled = false;
                lblStatus.Text = "Ошибка Fabric: " + ex.Message;
            }
        }

        private void LoadSettings()
        {
            if (!File.Exists(SettingsPath)) return;

            try
            {
                string[] parts = File.ReadAllText(SettingsPath).Split('|');
                if (parts.Length >= 5)
                {
                    if (!string.IsNullOrWhiteSpace(parts[0]))
                        txtNick.Text = parts[0];

                    if (bool.TryParse(parts[4], out bool show))
                        chkShowSnapshots.Checked = show;

                    FillVersionList();

                    if (cmbLoader.Items.Contains(parts[2]))
                        cmbLoader.SelectedItem = parts[2];

                    if (int.TryParse(parts[3], out int ram))
                    {
                        ram = Math.Max((int)nudRam.Minimum, Math.Min((int)nudRam.Maximum, ram));
                        nudRam.Value = ram;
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
                File.WriteAllText(SettingsPath,
                    $"{txtNick.Text}|{version}|{loader}|{nudRam.Value}|{chkShowSnapshots.Checked}");
            }
            catch { }
        }

        private void btnOpenFolder_Click(object sender, EventArgs e)
        {
            try
            {
                if (Directory.Exists(McDir))
                {
                    Process.Start(new ProcessStartInfo { FileName = McDir, UseShellExecute = true });
                }
                else
                {
                    MessageBox.Show("Папка .minecraft ещё не создана.\nЗапустите игру хотя бы один раз.",
                        "Папка не найдена", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось открыть папку:\n" + ex.Message,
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

            for (int i = 0; i < cmbVersion.Items.Count; i++)
            {
                if (cmbVersion.Items[i].ToString().StartsWith(version))
                {
                    cmbVersion.SelectedIndex = i;
                    break;
                }
            }

            cmbLoader.SelectedItem = "Vanilla";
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
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось удалить версию:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async void btnPlay_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtNick.Text) || cmbVersion.SelectedItem == null)
            {
                MessageBox.Show("Введите ник и выберите версию.", "Внимание",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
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

                launcher.FileProgressChanged += (s, args) =>
                {
                    lblStatus.Text = "Скачивание: " + args.Name;
                };
                launcher.ByteProgressChanged += (s, args) =>
                {
                    prbProgress.Value = (int)(args.ToRatio() * 100);
                };

                string launchVersion = mcVersion;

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

                    string forgeVersion = cmbForgeVersion.SelectedItem.ToString();
                    lblStatus.Text = "Установка Forge " + forgeVersion + "...";

                    var forgeInstaller = new ForgeInstaller(launcher);
                    launchVersion = await forgeInstaller.Install(mcVersion, forgeVersion, new ForgeInstallOptions
                    {
                        FileProgress = new Progress<InstallerProgressChangedEventArgs>(e =>
                        {
                            lblStatus.Text = "Forge: " + e.Name;
                        }),
                        ByteProgress = new Progress<ByteProgress>(e =>
                        {
                            prbProgress.Value = (int)(e.ToRatio() * 100);
                        }),
                        InstallerOutput = new Progress<string>(e => { })
                    });

                    lblStatus.Text = "Загрузка библиотек Forge...";
                    await launcher.InstallAsync(launchVersion);
                }
                else if (loader == "Fabric")
                {
                    if (cmbForgeVersion.SelectedItem == null)
                    {
                        MessageBox.Show("Выберите версию Fabric.", "Внимание",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    string loaderVer = cmbForgeVersion.SelectedItem.ToString();
                    lblStatus.Text = "Установка Fabric " + loaderVer + "...";

                    var fabricInstaller = new FabricInstaller(new System.Net.Http.HttpClient());
                    var path = new MinecraftPath();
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
                lblStatus.Text = "Игра запущена";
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
                UpdatePlayButton();
            }
        }
    }

    // Кастомный тёмный ComboBox с рамкой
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

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(BorderColor, 1))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    // Прогресс-бар
    [System.ComponentModel.DesignerCategory("Code")]
    public class NeonsProgress : Control
    {
        private int _value;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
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