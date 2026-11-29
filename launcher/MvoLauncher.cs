using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("ATEM Multiview Overlay (MVO)")]
[assembly: AssemblyDescription("Portable Broadcast Overlay Server for Blackmagic ATEM Switchers")]
[assembly: AssemblyCompany("Ballas43")]
[assembly: AssemblyProduct("ATEM Multiview Overlay (MVO)")]
[assembly: AssemblyCopyright("Copyright © Ballas43")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace MvoLauncher
{
    internal sealed class ThemePalette
    {
        public bool IsDark;
        public Color Bg;
        public Color Surface;
        public Color SurfaceHover;
        public Color Border;
        public Color InputBg;
        public Color Text;
        public Color Muted;
        public Color Accent;
        public Color BadgeBg;
        public Color BadgeFg;
        public Color GreenFg;
        public Color GreenBg;
        public Color GreenBorder;
        public Color RedFg;
        public Color RedBg;
        public Color RedBorder;
        public Color AmberFg;
        public Color AmberBg;
        public Color LinkFg;

        public static readonly ThemePalette Dark = new ThemePalette
        {
            IsDark = true,
            Bg = Color.FromArgb(11, 14, 20),
            Surface = Color.FromArgb(19, 24, 34),
            SurfaceHover = Color.FromArgb(28, 36, 52),
            Border = Color.FromArgb(35, 44, 61),
            InputBg = Color.FromArgb(11, 14, 20),
            Text = Color.FromArgb(241, 245, 249),
            Muted = Color.FromArgb(139, 152, 177),
            Accent = Color.FromArgb(59, 130, 246),
            BadgeBg = Color.FromArgb(26, 48, 86),
            BadgeFg = Color.FromArgb(96, 165, 250),
            GreenFg = Color.FromArgb(34, 197, 94),
            GreenBg = Color.FromArgb(16, 46, 28),
            GreenBorder = Color.FromArgb(34, 110, 62),
            RedFg = Color.FromArgb(248, 113, 113),
            RedBg = Color.FromArgb(48, 20, 24),
            RedBorder = Color.FromArgb(120, 45, 45),
            AmberFg = Color.FromArgb(245, 158, 11),
            AmberBg = Color.FromArgb(40, 32, 16),
            LinkFg = Color.FromArgb(96, 165, 250)
        };

        public static readonly ThemePalette Light = new ThemePalette
        {
            IsDark = false,
            Bg = Color.FromArgb(243, 245, 249),
            Surface = Color.FromArgb(255, 255, 255),
            SurfaceHover = Color.FromArgb(236, 241, 248),
            Border = Color.FromArgb(208, 215, 226),
            InputBg = Color.FromArgb(248, 250, 252),
            Text = Color.FromArgb(15, 23, 42),
            Muted = Color.FromArgb(71, 85, 105),
            Accent = Color.FromArgb(37, 99, 235),
            BadgeBg = Color.FromArgb(219, 234, 254),
            BadgeFg = Color.FromArgb(29, 78, 216),
            GreenFg = Color.FromArgb(21, 128, 61),
            GreenBg = Color.FromArgb(220, 252, 231),
            GreenBorder = Color.FromArgb(134, 239, 172),
            RedFg = Color.FromArgb(185, 28, 28),
            RedBg = Color.FromArgb(254, 226, 226),
            RedBorder = Color.FromArgb(252, 165, 165),
            AmberFg = Color.FromArgb(180, 83, 9),
            AmberBg = Color.FromArgb(254, 243, 199),
            LinkFg = Color.FromArgb(37, 99, 235)
        };

        public static ThemePalette DetectWindowsTheme()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int)
                        {
                            return ((int)val) == 0 ? Dark : Light;
                        }
                    }
                }
            }
            catch { }
            return Dark;
        }
    }

    internal static class NativeMethods
    {
        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        // Windows Job Object so child mvo-server.exe is guaranteed to exit if GUI closes/crashes
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll")]
        public static extern bool SetInformationJobObject(IntPtr hJob, int infoType, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        public const int JobObjectExtendedLimitInformation = 9;
        public const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;

        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }
    }

    internal sealed class JobObjectTracker : IDisposable
    {
        private IntPtr _handle;

        public JobObjectTracker()
        {
            _handle = NativeMethods.CreateJobObject(IntPtr.Zero, null);
            if (_handle == IntPtr.Zero) return;

            var info = new NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = NativeMethods.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;

            int length = Marshal.SizeOf(typeof(NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
            IntPtr ptr = Marshal.AllocHGlobal(length);
            try
            {
                Marshal.StructureToPtr(info, ptr, false);
                NativeMethods.SetInformationJobObject(_handle, NativeMethods.JobObjectExtendedLimitInformation, ptr, (uint)length);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        public void AddProcess(Process process)
        {
            if (_handle != IntPtr.Zero && process != null && !process.HasExited)
            {
                NativeMethods.AssignProcessToJobObject(_handle, process.Handle);
            }
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(_handle);
                _handle = IntPtr.Zero;
            }
        }
    }

    internal static class Program
    {
        private static Mutex _singleInstanceMutex;

        [STAThread]
        private static void Main()
        {
            try { NativeMethods.SetProcessDPIAware(); } catch { }

            bool createdNew;
            _singleInstanceMutex = new Mutex(true, "Local\\ATEM_Multiview_Overlay_MVO_SingleInstance", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show(
                    "ATEM Multiview Overlay (MVO) is already running.\nCheck your Windows system tray (bottom-right) to open the launcher.",
                    "ATEM Multiview Overlay (MVO)",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information
                );
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new LauncherForm());

            GC.KeepAlive(_singleInstanceMutex);
        }
    }

    internal sealed class LauncherForm : Form
    {
        private enum AtemVisualState { Idle, Waiting, Connected, Mock }

        private ThemePalette _theme;
        private readonly JobObjectTracker _jobTracker = new JobObjectTracker();
        private readonly string _configDir;
        private readonly string _configPath;
        private string _serverExePath;
        private string _publicDirPath;

        private Process _serverProcess;
        private bool _isStarting = true;
        private bool _isRunning;
        private bool _isQuitting;
        private bool _hasShownTrayBalloon;
        private int _currentPort = 3000;
        private string _lanIp = "127.0.0.1";
        private string _lastError = "";
        private AtemVisualState _atemState = AtemVisualState.Idle;
        private string _atemStatusText = "ATEM: Idle";

        private Icon _appIcon;
        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _trayStatusItem;
        private ToolStripMenuItem _trayLaunchItem;
        private ToolStripMenuItem _trayOutItem;
        private ToolStripMenuItem _trayKeyItem;
        private ToolStripMenuItem _trayToggleServerItem;

        // UI Controls tracked for live theme sync
        private Panel _headerPanel;
        private readonly List<Panel> _cards = new List<Panel>();
        private readonly List<Panel> _dividers = new List<Panel>();
        private readonly List<Label> _primaryLabels = new List<Label>();
        private readonly List<Label> _mutedLabels = new List<Label>();
        private readonly List<Button> _smallButtons = new List<Button>();

        private Label _titleLbl;
        private Label _badgeLbl;
        private Label _statusPill;
        private Label _atemBadge;
        private TextBox _portInput;
        private Button _applyPortBtn;
        private Label _lanLabel;
        private Label _errorLabel;
        private Button _launchGuiBtn;
        private Label _outUrlLabel;
        private Button _copyOutBtn;
        private Button _openOutBtn;
        private Label _keyUrlLabel;
        private Button _copyKeyBtn;
        private Button _openKeyBtn;
        private Button _toggleServerBtn;
        private Button _hideTrayBtn;
        private Button _quitBtn;
        private LinkLabel _configLink;
        private System.Windows.Forms.Timer _pollTimer;

        public LauncherForm()
        {
            _theme = ThemePalette.DetectWindowsTheme();
            _configDir = ResolveConfigDir();
            _configPath = Path.Combine(_configDir, "config.json");
            _currentPort = ReadConfiguredPort();
            _lanIp = GetLanIp();
            _appIcon = LoadEmbeddedIcon();

            InitializeUi();
            InitializeTray();
            ApplyTheme();

            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            _pollTimer = new System.Windows.Forms.Timer();
            _pollTimer.Interval = 2000;
            _pollTimer.Tick += async (s, e) => await PollServerHealthAsync();

            Shown += async (s, e) =>
            {
                ApplyTitleBarTheme();
                AlignDynamicControls();
                await ExtractAndStartAsync();
            };
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color)
                return;

            var detected = ThemePalette.DetectWindowsTheme();
            if (detected.IsDark == _theme.IsDark) return;

            _theme = detected;
            if (!IsDisposed && IsHandleCreated)
            {
                BeginInvoke((Action)ApplyTheme);
            }
        }

        private void ApplyTitleBarTheme()
        {
            if (!IsHandleCreated) return;
            try
            {
                int dark = _theme.IsDark ? 1 : 0;
                if (NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)) != 0)
                {
                    NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref dark, sizeof(int));
                }
            }
            catch { }
        }

        private void ApplyTheme()
        {
            BackColor = _theme.Bg;
            ForeColor = _theme.Text;
            if (_headerPanel != null) _headerPanel.BackColor = _theme.Bg;

            foreach (var card in _cards)
            {
                card.BackColor = _theme.Surface;
                card.Invalidate();
            }
            foreach (var div in _dividers)
            {
                div.BackColor = _theme.Border;
            }
            foreach (var lbl in _primaryLabels)
            {
                lbl.ForeColor = _theme.Text;
            }
            foreach (var lbl in _mutedLabels)
            {
                lbl.ForeColor = _theme.Muted;
            }
            foreach (var btn in _smallButtons)
            {
                btn.BackColor = _theme.SurfaceHover;
                btn.ForeColor = _theme.Text;
                btn.FlatAppearance.BorderColor = _theme.Border;
            }

            if (_badgeLbl != null)
            {
                _badgeLbl.BackColor = _theme.BadgeBg;
                _badgeLbl.ForeColor = _theme.BadgeFg;
            }
            if (_portInput != null)
            {
                _portInput.BackColor = _theme.InputBg;
                _portInput.ForeColor = _theme.Text;
            }
            if (_launchGuiBtn != null)
            {
                _launchGuiBtn.BackColor = _theme.Accent;
                _launchGuiBtn.ForeColor = Color.White;
            }
            if (_hideTrayBtn != null)
            {
                _hideTrayBtn.BackColor = _theme.Surface;
                _hideTrayBtn.ForeColor = _theme.Text;
                _hideTrayBtn.FlatAppearance.BorderColor = _theme.Border;
            }
            if (_quitBtn != null)
            {
                _quitBtn.BackColor = _theme.Surface;
                _quitBtn.ForeColor = _theme.Muted;
                _quitBtn.FlatAppearance.BorderColor = _theme.Border;
            }
            if (_errorLabel != null)
            {
                _errorLabel.ForeColor = _theme.RedFg;
            }
            if (_configLink != null)
            {
                _configLink.LinkColor = _theme.LinkFg;
                _configLink.ActiveLinkColor = _theme.Text;
            }
            if (_trayMenu != null)
            {
                _trayMenu.BackColor = _theme.Surface;
                _trayMenu.ForeColor = _theme.Text;
            }

            ApplyTitleBarTheme();
            UpdateUiState();
            Invalidate(true);
        }

        private void AlignDynamicControls()
        {
            if (_titleLbl != null && _badgeLbl != null)
            {
                _badgeLbl.Left = _titleLbl.Right + 8;
                _badgeLbl.Top = _titleLbl.Top + Math.Max(0, (_titleLbl.Height - _badgeLbl.Height) / 2);
            }
            if (_configLink != null)
            {
                _configLink.Left = ClientSize.Width - 18 - _configLink.Width;
            }
        }

        private static Icon LoadEmbeddedIcon()
        {
            try
            {
                var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (icon != null) return icon;
            }
            catch { }
            return SystemIcons.Application;
        }

        private static Image LoadEmbeddedLogo(Icon fallbackIcon)
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var stream = asm.GetManifestResourceStream("AppLogo.png"))
                {
                    if (stream != null) return Image.FromStream(stream);
                }
            }
            catch { }
            return fallbackIcon.ToBitmap();
        }

        private static string ResolveConfigDir()
        {
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath) ?? Environment.CurrentDirectory;
            try
            {
                string testFile = Path.Combine(exeDir, ".mvo-write-test");
                File.WriteAllText(testFile, "ok");
                File.Delete(testFile);
                return exeDir;
            }
            catch
            {
                string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ATEM-MVO");
                Directory.CreateDirectory(appData);
                return appData;
            }
        }

        private int ReadConfiguredPort()
        {
            try
            {
                if (File.Exists(_configPath))
                {
                    string json = File.ReadAllText(_configPath, Encoding.UTF8);
                    var m = Regex.Match(json, "\"port\"\\s*:\\s*(\\d+)");
                    if (m.Success)
                    {
                        int p;
                        if (int.TryParse(m.Groups[1].Value, out p) && p >= 1024 && p <= 65535)
                            return p;
                    }
                }
            }
            catch { }
            return 3000;
        }

        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        private void WriteConfiguredPort(int port)
        {
            try
            {
                if (File.Exists(_configPath))
                {
                    string json = File.ReadAllText(_configPath, Utf8NoBom).TrimStart('\uFEFF');
                    if (Regex.IsMatch(json, "\"port\"\\s*:\\s*\\d+"))
                    {
                        json = Regex.Replace(json, "\"port\"\\s*:\\s*\\d+", "\"port\": " + port);
                        File.WriteAllText(_configPath, json, Utf8NoBom);
                        return;
                    }
                    int lastBrace = json.LastIndexOf('}');
                    if (lastBrace > 0)
                    {
                        string before = json.Substring(0, lastBrace).TrimEnd();
                        string comma = before.EndsWith("{") ? "" : ",";
                        string updated = before + comma + "\n  \"port\": " + port + "\n}\n";
                        File.WriteAllText(_configPath, updated, Utf8NoBom);
                        return;
                    }
                }
                File.WriteAllText(_configPath, "{\n  \"port\": " + port + "\n}\n", Utf8NoBom);
            }
            catch { }
        }

        private static string GetLanIp()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var addr in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(addr.Address))
                        {
                            return addr.Address.ToString();
                        }
                    }
                }
            }
            catch { }
            return "127.0.0.1";
        }

        private void InitializeUi()
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "ATEM Multiview Overlay (MVO)";
            Icon = _appIcon;
            ClientSize = new Size(430, 520);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

            // Header Panel
            _headerPanel = new Panel { Location = new Point(18, 16), Size = new Size(394, 52) };
            var logoBox = new PictureBox
            {
                Location = new Point(0, 4),
                Size = new Size(42, 42),
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = LoadEmbeddedLogo(_appIcon)
            };
            _titleLbl = new Label
            {
                Text = "ATEM Multiview Overlay",
                Location = new Point(52, 4),
                AutoSize = true,
                Font = new Font("Segoe UI", 12f, FontStyle.Bold)
            };
            _primaryLabels.Add(_titleLbl);

            _badgeLbl = new Label
            {
                Text = "MVO",
                Location = new Point(256, 7),
                Size = new Size(40, 19),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 7.5f, FontStyle.Bold)
            };
            var subLbl = new Label
            {
                Text = "Portable Broadcast Overlay Server",
                Location = new Point(53, 28),
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular)
            };
            _mutedLabels.Add(subLbl);

            _headerPanel.Controls.AddRange(new Control[] { logoBox, _titleLbl, _badgeLbl, subLbl });
            Controls.Add(_headerPanel);

            var divider1 = new Panel { Location = new Point(18, 74), Size = new Size(394, 1) };
            _dividers.Add(divider1);
            Controls.Add(divider1);

            // Status Card
            var statusCard = CreateCard(18, 88, 394, 108);
            _statusPill = new Label
            {
                Text = "●  Preparing runtime...",
                Location = new Point(12, 12),
                AutoSize = true,
                Padding = new Padding(8, 4, 10, 4),
                Font = new Font("Segoe UI", 9f, FontStyle.Bold)
            };
            _atemBadge = new Label
            {
                Text = "ATEM: Idle",
                Location = new Point(214, 13),
                Size = new Size(166, 24),
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
            };

            var portLbl = new Label
            {
                Text = "Port",
                Location = new Point(14, 54),
                AutoSize = true,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold)
            };
            _mutedLabels.Add(portLbl);

            _portInput = new TextBox
            {
                Text = _currentPort.ToString(),
                Location = new Point(54, 50),
                Size = new Size(68, 25),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 10f)
            };
            _applyPortBtn = CreateSmallButton("Apply", 130, 49, 60, 26);
            _applyPortBtn.Click += async (s, e) => await ApplyPortChangeAsync();

            _lanLabel = new Label
            {
                Text = "LAN: " + _lanIp,
                Location = new Point(196, 54),
                Size = new Size(184, 20),
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Consolas", 8.5f)
            };
            _mutedLabels.Add(_lanLabel);

            _errorLabel = new Label
            {
                Text = "",
                Location = new Point(12, 82),
                Size = new Size(370, 20),
                Font = new Font("Segoe UI", 8f),
                Visible = false
            };

            statusCard.Controls.AddRange(new Control[] { _statusPill, _atemBadge, portLbl, _portInput, _applyPortBtn, _lanLabel, _errorLabel });
            Controls.Add(statusCard);

            // Primary Launch GUI Button (Companion-style)
            _launchGuiBtn = new Button
            {
                Text = "Launch Control Panel",
                Location = new Point(18, 210),
                Size = new Size(394, 44),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false
            };
            _launchGuiBtn.FlatAppearance.BorderSize = 0;
            _launchGuiBtn.Click += (s, e) => OpenUrl(GetControlUrl());
            Controls.Add(_launchGuiBtn);

            // Output / Fill Endpoint Card
            var outCard = CreateCard(18, 268, 394, 58);
            var outTitle = new Label
            {
                Text = "OUTPUT / FILL (OBS / vMix)",
                Location = new Point(12, 9),
                AutoSize = true,
                Font = new Font("Segoe UI", 7.5f, FontStyle.Bold)
            };
            _mutedLabels.Add(outTitle);

            _outUrlLabel = new Label
            {
                Text = GetOutUrl(),
                Location = new Point(12, 28),
                Size = new Size(242, 20),
                Font = new Font("Consolas", 9f)
            };
            _primaryLabels.Add(_outUrlLabel);

            _copyOutBtn = CreateSmallButton("Copy", 264, 16, 56, 26);
            _copyOutBtn.Enabled = false;
            _copyOutBtn.Click += (s, e) => CopyWithFeedback(_copyOutBtn, GetOutUrl());
            _openOutBtn = CreateSmallButton("Open", 326, 16, 56, 26);
            _openOutBtn.Enabled = false;
            _openOutBtn.Click += (s, e) => OpenUrl(GetOutUrl());
            outCard.Controls.AddRange(new Control[] { outTitle, _outUrlLabel, _copyOutBtn, _openOutBtn });
            Controls.Add(outCard);

            // Key Output Endpoint Card
            var keyCard = CreateCard(18, 336, 394, 58);
            var keyTitle = new Label
            {
                Text = "KEY OUTPUT (LUMA MATTE)",
                Location = new Point(12, 9),
                AutoSize = true,
                Font = new Font("Segoe UI", 7.5f, FontStyle.Bold)
            };
            _mutedLabels.Add(keyTitle);

            _keyUrlLabel = new Label
            {
                Text = GetKeyUrl(),
                Location = new Point(12, 28),
                Size = new Size(242, 20),
                Font = new Font("Consolas", 9f)
            };
            _primaryLabels.Add(_keyUrlLabel);

            _copyKeyBtn = CreateSmallButton("Copy", 264, 16, 56, 26);
            _copyKeyBtn.Enabled = false;
            _copyKeyBtn.Click += (s, e) => CopyWithFeedback(_copyKeyBtn, GetKeyUrl());
            _openKeyBtn = CreateSmallButton("Open", 326, 16, 56, 26);
            _openKeyBtn.Enabled = false;
            _openKeyBtn.Click += (s, e) => OpenUrl(GetKeyUrl());
            keyCard.Controls.AddRange(new Control[] { keyTitle, _keyUrlLabel, _copyKeyBtn, _openKeyBtn });
            Controls.Add(keyCard);

            // Divider before footer actions
            var divider2 = new Panel { Location = new Point(18, 412), Size = new Size(394, 1) };
            _dividers.Add(divider2);
            Controls.Add(divider2);

            // Bottom Action Bar
            _toggleServerBtn = new Button
            {
                Text = "Stop Server",
                Location = new Point(18, 426),
                Size = new Size(146, 36),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false
            };
            _toggleServerBtn.Click += async (s, e) => await ToggleServerAsync();

            _hideTrayBtn = new Button
            {
                Text = "Hide to Tray",
                Location = new Point(172, 426),
                Size = new Size(146, 36),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _hideTrayBtn.Click += (s, e) => HideToTray();

            _quitBtn = new Button
            {
                Text = "Quit",
                Location = new Point(326, 426),
                Size = new Size(86, 36),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _quitBtn.Click += (s, e) => QuitApplication();

            Controls.AddRange(new Control[] { _toggleServerBtn, _hideTrayBtn, _quitBtn });

            // Meta Footer
            var metaLbl = new Label
            {
                Text = "v1.0.0 · Closing window hides to system tray",
                Location = new Point(18, 478),
                AutoSize = true,
                Font = new Font("Segoe UI", 8f)
            };
            _mutedLabels.Add(metaLbl);

            _configLink = new LinkLabel
            {
                Text = "Open config folder",
                Location = new Point(304, 478),
                AutoSize = true,
                Font = new Font("Segoe UI", 8f),
                LinkBehavior = LinkBehavior.HoverUnderline
            };
            _configLink.Click += (s, e) =>
            {
                try { Process.Start("explorer.exe", _configDir); } catch { }
            };
            Controls.AddRange(new Control[] { metaLbl, _configLink });

            FormClosing += (s, e) =>
            {
                if (!_isQuitting && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    HideToTray();
                }
            };
        }

        private Panel CreateCard(int x, int y, int w, int h)
        {
            var panel = new Panel
            {
                Location = new Point(x, y),
                Size = new Size(w, h)
            };
            panel.Paint += (s, e) =>
            {
                using (var pen = new Pen(_theme.Border, 1))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
                }
            };
            _cards.Add(panel);
            return panel;
        }

        private Button CreateSmallButton(string text, int x, int y, int w, int h)
        {
            var btn = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _smallButtons.Add(btn);
            return btn;
        }

        private void InitializeTray()
        {
            _trayMenu = new ContextMenuStrip();
            _trayStatusItem = new ToolStripMenuItem("○  Starting...") { Enabled = false };
            var showItem = new ToolStripMenuItem("Show Launcher Window", null, (s, e) => ShowFromTray());
            _trayLaunchItem = new ToolStripMenuItem("Launch Control Panel", null, (s, e) => OpenUrl(GetControlUrl())) { Enabled = false };
            _trayOutItem = new ToolStripMenuItem("Open Output / Fill (/out)", null, (s, e) => OpenUrl(GetOutUrl())) { Enabled = false };
            _trayKeyItem = new ToolStripMenuItem("Open Key Output (/key)", null, (s, e) => OpenUrl(GetKeyUrl())) { Enabled = false };
            _trayToggleServerItem = new ToolStripMenuItem("Stop Server", null, async (s, e) => await ToggleServerAsync());
            var quitItem = new ToolStripMenuItem("Quit MVO", null, (s, e) => QuitApplication());

            _trayMenu.Items.AddRange(new ToolStripItem[]
            {
                _trayStatusItem,
                new ToolStripSeparator(),
                showItem,
                new ToolStripSeparator(),
                _trayLaunchItem,
                _trayOutItem,
                _trayKeyItem,
                new ToolStripSeparator(),
                _trayToggleServerItem,
                new ToolStripSeparator(),
                quitItem
            });

            _trayIcon = new NotifyIcon
            {
                Icon = _appIcon,
                Text = "ATEM Multiview Overlay (MVO)",
                ContextMenuStrip = _trayMenu,
                Visible = true
            };
            _trayIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) ShowFromTray();
            };
            _trayIcon.DoubleClick += (s, e) => ShowFromTray();
        }

        private string GetControlUrl() { return "http://localhost:" + _currentPort + "/"; }
        private string GetOutUrl() { return "http://localhost:" + _currentPort + "/out"; }
        private string GetKeyUrl() { return "http://localhost:" + _currentPort + "/key"; }

        private void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
            catch { }
        }

        private void CopyWithFeedback(Button btn, string text)
        {
            try
            {
                Clipboard.SetText(text);
                string orig = btn.Text;
                btn.Text = "Copied";
                var t = new System.Windows.Forms.Timer { Interval = 1100 };
                t.Tick += (s, e) =>
                {
                    t.Stop();
                    t.Dispose();
                    if (!btn.IsDisposed) btn.Text = orig;
                };
                t.Start();
            }
            catch { }
        }

        private void HideToTray()
        {
            Hide();
            if (!_hasShownTrayBalloon && _trayIcon != null)
            {
                _hasShownTrayBalloon = true;
                _trayIcon.ShowBalloonTip(
                    2500,
                    "ATEM Multiview Overlay (MVO)",
                    "Still running in the system tray. Click the MVO icon to reopen or stop the server.",
                    ToolTipIcon.Info
                );
            }
        }

        private void ShowFromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            ApplyTitleBarTheme();
            Activate();
        }

        private async Task ExtractAndStartAsync()
        {
            try
            {
                await Task.Run(() => EnsureRuntimeExtracted());
                await StartServerAsync();
            }
            catch (Exception ex)
            {
                _isStarting = false;
                _lastError = "Startup error: " + ex.Message;
                UpdateUiState();
            }
        }

        private void EnsureRuntimeExtracted()
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var stream = asm.GetManifestResourceStream("MvoPayload.zip"))
            {
                if (stream == null)
                    throw new InvalidOperationException("Embedded server payload (MvoPayload.zip) is missing.");

                string hash;
                using (var sha = SHA256.Create())
                {
                    byte[] h = sha.ComputeHash(stream);
                    hash = BitConverter.ToString(h).Replace("-", "").Substring(0, 12).ToLowerInvariant();
                }

                string[] candidateRoots = new[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ATEM-MVO", "runtime", hash),
                    Path.Combine(Path.GetTempPath(), "ATEM-MVO", "runtime", hash)
                };

                Exception lastEx = null;
                foreach (string baseDir in candidateRoots)
                {
                    try
                    {
                        string exePath = Path.Combine(baseDir, "mvo-server.exe");
                        string marker = Path.Combine(baseDir, ".ready");

                        if (!File.Exists(marker) || !File.Exists(exePath))
                        {
                            if (Directory.Exists(baseDir))
                            {
                                try { Directory.Delete(baseDir, true); } catch { }
                            }
                            Directory.CreateDirectory(baseDir);

                            stream.Position = 0;
                            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
                            {
                                archive.ExtractToDirectory(baseDir);
                            }
                            File.WriteAllText(marker, "ok");
                        }

                        _serverExePath = exePath;
                        _publicDirPath = Path.Combine(baseDir, "public");
                        return;
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                    }
                }

                throw lastEx ?? new InvalidOperationException("Failed to extract runtime payload.");
            }
        }

        private async Task StartServerAsync()
        {
            if (_isRunning) return;
            _isStarting = true;
            _lastError = "";
            UpdateUiState();

            if (string.IsNullOrEmpty(_serverExePath) || !File.Exists(_serverExePath))
            {
                await Task.Run(() => EnsureRuntimeExtracted());
            }

            var psi = new ProcessStartInfo
            {
                FileName = _serverExePath,
                WorkingDirectory = _configDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.EnvironmentVariables["MVO_AUTOSTART"] = "1";
            psi.EnvironmentVariables["MVO_CONFIG_DIR"] = _configDir;
            psi.EnvironmentVariables["MVO_PUBLIC_DIR"] = _publicDirPath;
            psi.EnvironmentVariables["PORT"] = _currentPort.ToString();

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.OutputDataReceived += (s, e) => { };
            proc.ErrorDataReceived += (s, e) =>
            {
                if (string.IsNullOrEmpty(e.Data) || !_isStarting) return;
                if (e.Data.Contains("EADDRINUSE"))
                {
                    _lastError = "Port " + _currentPort + " is already in use.";
                }
                else if (string.IsNullOrEmpty(_lastError) && e.Data.Contains("Error"))
                {
                    _lastError = e.Data.Trim();
                }
            };
            proc.Exited += (s, e) =>
            {
                if (!IsDisposed && IsHandleCreated)
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (_serverProcess == proc)
                        {
                            _isStarting = false;
                            _isRunning = false;
                            _serverProcess = null;
                            _atemState = AtemVisualState.Idle;
                            _atemStatusText = "ATEM: Idle";
                            _pollTimer.Stop();
                            UpdateUiState();
                        }
                    }));
                }
            };

            proc.Start();
            _jobTracker.AddProcess(proc);
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            _serverProcess = proc;

            // Wait until HTTP server responds or process exits (up to 12s on first cold start)
            bool ready = false;
            for (int i = 0; i < 60; i++)
            {
                if (proc.HasExited) break;
                if (await CheckHealthOnceAsync())
                {
                    ready = true;
                    break;
                }
                await Task.Delay(200);
            }

            _isStarting = false;
            _isRunning = !proc.HasExited && ready;
            if (_isRunning)
            {
                _lastError = "";
            }
            else if (string.IsNullOrEmpty(_lastError))
            {
                _lastError = "Server failed to start on port " + _currentPort + ".";
            }

            UpdateUiState();
            if (_isRunning)
            {
                _pollTimer.Start();
                await PollServerHealthAsync();
            }
        }

        private void StopServerSync()
        {
            _pollTimer.Stop();
            var proc = _serverProcess;
            _serverProcess = null;
            _isStarting = false;
            _isRunning = false;
            _atemState = AtemVisualState.Idle;
            _atemStatusText = "ATEM: Idle";

            if (proc != null)
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill();
                        proc.WaitForExit(2000);
                    }
                }
                catch { }
                finally
                {
                    try { proc.Dispose(); } catch { }
                }
            }
            UpdateUiState();
        }

        private async Task ToggleServerAsync()
        {
            _toggleServerBtn.Enabled = false;
            if (_isRunning)
            {
                StopServerSync();
            }
            else
            {
                await StartServerAsync();
            }
            _toggleServerBtn.Enabled = true;
        }

        private async Task ApplyPortChangeAsync()
        {
            int newPort;
            if (!int.TryParse(_portInput.Text.Trim(), out newPort) || newPort < 1024 || newPort > 65535)
            {
                _lastError = "Port must be between 1024 and 65535.";
                UpdateUiState();
                return;
            }

            _applyPortBtn.Enabled = false;
            _currentPort = newPort;
            WriteConfiguredPort(newPort);
            StopServerSync();
            await StartServerAsync();
            _applyPortBtn.Enabled = true;
        }

        private async Task<bool> CheckHealthOnceAsync()
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + _currentPort + "/api/state");
                req.Timeout = 1000;
                using (var resp = (HttpWebResponse)await req.GetResponseAsync())
                {
                    return resp.StatusCode == HttpStatusCode.OK;
                }
            }
            catch
            {
                return false;
            }
        }

        private async Task PollServerHealthAsync()
        {
            if (!_isRunning) return;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + _currentPort + "/api/state");
                req.Timeout = 1200;
                using (var resp = (HttpWebResponse)await req.GetResponseAsync())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                {
                    string body = await reader.ReadToEndAsync();
                    bool mockMode = body.Contains("\"mockMode\":true");
                    bool connected = body.Contains("\"connected\":true");
                    var ipMatch = Regex.Match(body, "\"atemIp\":\"([^\"]*)\"");
                    string atemIp = ipMatch.Success ? ipMatch.Groups[1].Value : "";

                    if (mockMode)
                    {
                        _atemState = AtemVisualState.Mock;
                        _atemStatusText = "Mock Mode";
                    }
                    else if (connected)
                    {
                        _atemState = AtemVisualState.Connected;
                        _atemStatusText = "ATEM: " + atemIp;
                    }
                    else
                    {
                        _atemState = AtemVisualState.Waiting;
                        _atemStatusText = "ATEM: Waiting";
                    }
                    ApplyAtemBadgeStyle();
                }
            }
            catch { }
        }

        private void ApplyAtemBadgeStyle()
        {
            if (_atemBadge == null) return;
            _atemBadge.Text = _atemStatusText;
            switch (_atemState)
            {
                case AtemVisualState.Connected:
                    _atemBadge.ForeColor = _theme.GreenFg;
                    break;
                case AtemVisualState.Mock:
                    _atemBadge.ForeColor = _theme.AmberFg;
                    break;
                default:
                    _atemBadge.ForeColor = _theme.Muted;
                    break;
            }
        }

        private void UpdateUiState()
        {
            if (InvokeRequired)
            {
                BeginInvoke((Action)UpdateUiState);
                return;
            }

            _outUrlLabel.Text = GetOutUrl();
            _keyUrlLabel.Text = GetKeyUrl();

            if (_isStarting)
            {
                _statusPill.Text = "●  Starting server...";
                _statusPill.BackColor = _theme.AmberBg;
                _statusPill.ForeColor = _theme.AmberFg;

                _toggleServerBtn.BackColor = _theme.Surface;
                _toggleServerBtn.ForeColor = _theme.Muted;
                _toggleServerBtn.FlatAppearance.BorderColor = _theme.Border;
                _toggleServerBtn.Enabled = false;

                _trayStatusItem.Text = "●  Starting...";
                _trayIcon.Text = "ATEM Multiview Overlay (MVO) — Starting...";
            }
            else if (_isRunning)
            {
                _statusPill.Text = "●  Running · :" + _currentPort;
                _statusPill.BackColor = _theme.GreenBg;
                _statusPill.ForeColor = _theme.GreenFg;

                _toggleServerBtn.Text = "Stop Server";
                _toggleServerBtn.BackColor = _theme.Surface;
                _toggleServerBtn.ForeColor = _theme.RedFg;
                _toggleServerBtn.FlatAppearance.BorderColor = _theme.RedBorder;
                _toggleServerBtn.Enabled = true;

                _trayStatusItem.Text = "●  Running on port " + _currentPort;
                _trayToggleServerItem.Text = "Stop Server";
                _trayIcon.Text = "ATEM Multiview Overlay (MVO) — Port " + _currentPort;
            }
            else
            {
                _statusPill.Text = "○  Server Stopped";
                _statusPill.BackColor = _theme.RedBg;
                _statusPill.ForeColor = _theme.RedFg;

                _atemState = AtemVisualState.Idle;
                _atemStatusText = "ATEM: Idle";

                _toggleServerBtn.Text = "Start Server";
                _toggleServerBtn.BackColor = _theme.Surface;
                _toggleServerBtn.ForeColor = _theme.GreenFg;
                _toggleServerBtn.FlatAppearance.BorderColor = _theme.GreenBorder;
                _toggleServerBtn.Enabled = true;

                _trayStatusItem.Text = "○  Server Stopped";
                _trayToggleServerItem.Text = "Start Server";
                _trayIcon.Text = "ATEM Multiview Overlay (MVO) — Stopped";
            }

            ApplyAtemBadgeStyle();

            _launchGuiBtn.Enabled = _isRunning;
            _copyOutBtn.Enabled = _isRunning;
            _openOutBtn.Enabled = _isRunning;
            _copyKeyBtn.Enabled = _isRunning;
            _openKeyBtn.Enabled = _isRunning;

            _trayLaunchItem.Enabled = _isRunning;
            _trayOutItem.Enabled = _isRunning;
            _trayKeyItem.Enabled = _isRunning;

            _errorLabel.Text = _lastError;
            _errorLabel.Visible = !string.IsNullOrEmpty(_lastError);
        }

        private void QuitApplication()
        {
            _isQuitting = true;
            StopServerSync();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            _jobTracker.Dispose();
            Application.Exit();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                if (_pollTimer != null) _pollTimer.Dispose();
                if (_trayIcon != null) _trayIcon.Dispose();
                if (_jobTracker != null) _jobTracker.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
