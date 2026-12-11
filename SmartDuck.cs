using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace SmartDuck
{
    public class DuckConfig
    {
        public string[] TargetProcesses { get; set; }
        public string[] TriggerProcesses { get; set; }
        public string[] IgnoredProcesses { get; set; }
        public double DuckVolume { get; set; }
        public double PeakThreshold { get; set; }
        public double CooldownSeconds { get; set; }
        public int FadeDownMs { get; set; }
        public int FadeUpMs { get; set; }
        public int PollIntervalMs { get; set; }

        public static DuckConfig Default()
        {
            return new DuckConfig
            {
                TargetProcesses = new[] { "Spotify" },
                TriggerProcesses = new string[0],
                IgnoredProcesses = new[] { "Idle", "SmartDuck", "AudioGoose" },
                DuckVolume = 0.30,
                PeakThreshold = 0.08,
                CooldownSeconds = 1.5,
                FadeDownMs = 350,
                FadeUpMs = 1500,
                PollIntervalMs = 25
            };
        }
    }

    internal sealed class TargetPreset
    {
        public string Label { get; set; }
        public string[] Processes { get; set; }
        public override string ToString() { return Label; }
    }

    internal sealed class SoundPreset
    {
        public string Label { get; set; }
        public double DuckVolume { get; set; }
        public double PeakThreshold { get; set; }
        public double CooldownSeconds { get; set; }
        public bool IsCustom { get; set; }
        public override string ToString() { return Label; }
    }

    internal static class Wasapi
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        internal class MMDeviceEnumerator { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr AudioSessionGuid, int StreamFlags, out IntPtr SessionControl);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr AudioSessionGuid, int StreamFlags, out IntPtr AudioVolume);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
        }

        [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int SessionCount);
            [PreserveSig] int GetSession(int SessionCount, [MarshalAs(UnmanagedType.IUnknown)] out object Session);
        }

        [Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int pRetVal);
            [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
            [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, ref Guid EventContext);
            [PreserveSig] int GetGroupingParam(out Guid pRetVal);
            [PreserveSig] int SetGroupingParam(ref Guid Override, ref Guid EventContext);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr NewNotifications);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr NewNotifications);
            [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int GetProcessId(out int pRetVal);
            [PreserveSig] int IsSystemSoundsSession();
        }

        [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface ISimpleAudioVolume
        {
            [PreserveSig] int SetMasterVolume(float fLevel, ref Guid EventContext);
            [PreserveSig] int GetMasterVolume(out float pfLevel);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid EventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float pfPeak);
        }

        internal static void SafeRelease(object comObj)
        {
            if (comObj != null && Marshal.IsComObject(comObj))
            {
                try { Marshal.FinalReleaseComObject(comObj); } catch { }
            }
        }
    }

    internal sealed class LiveMeterBar : Control
    {
        private float _peak;
        private float _threshold = 0.08f;

        public LiveMeterBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        public void UpdateValues(float peak, float threshold)
        {
            if (Math.Abs(peak - _peak) > 0.004f || Math.Abs(threshold - _threshold) > 0.002f)
            {
                _peak = Math.Max(0f, Math.Min(1f, peak));
                _threshold = Math.Max(0.005f, Math.Min(1f, threshold));
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.Clear(Color.FromArgb(24, 27, 32));

            // Scale up 0..0.50 across the bar so normal speech (5%..40%) is clearly visible
            float maxScale = 0.50f;
            float normPeak = Math.Min(1f, _peak / maxScale);
            float normThresh = Math.Min(1f, _threshold / maxScale);

            int fillW = (int)(Width * normPeak);
            if (fillW > 0)
            {
                Color barColor = _peak >= _threshold
                    ? Color.FromArgb(241, 196, 15)
                    : Color.FromArgb(46, 204, 113);
                using (var b = new SolidBrush(barColor))
                    g.FillRectangle(b, 0, 0, fillW, Height);
            }

            int tx = Math.Max(1, Math.Min(Width - 2, (int)(Width * normThresh)));
            using (var pen = new Pen(Color.White, 2f))
                g.DrawLine(pen, tx, 0, tx, Height);
        }
    }

    internal sealed class MainForm : Form
    {
        private static readonly SoundPreset[] SoundPresets =
        {
            new SoundPreset { Label = "Balanced - Recommended", DuckVolume = 0.30, PeakThreshold = 0.08, CooldownSeconds = 1.5 },
            new SoundPreset { Label = "Subtle Dip - Gentle music drop", DuckVolume = 0.50, PeakThreshold = 0.08, CooldownSeconds = 1.5 },
            new SoundPreset { Label = "Focus on Voice - Very quiet music", DuckVolume = 0.15, PeakThreshold = 0.08, CooldownSeconds = 2.0 },
            new SoundPreset { Label = "Noisy Call - Ignores loud mic noise", DuckVolume = 0.30, PeakThreshold = 0.14, CooldownSeconds = 1.5 },
            new SoundPreset { Label = "Custom", IsCustom = true }
        };

        private static readonly TargetPreset[] Presets =
        {
            new TargetPreset { Label = "Spotify", Processes = new[] { "Spotify" } },
            new TargetPreset { Label = "Apple Music", Processes = new[] { "AppleMusic" } },
            new TargetPreset { Label = "YouTube Music", Processes = new[] { "YouTube Music", "ytmdesktop" } },
            new TargetPreset { Label = "TIDAL", Processes = new[] { "TIDAL" } },
            new TargetPreset { Label = "Amazon Music", Processes = new[] { "Amazon Music" } },
            new TargetPreset { Label = "Deezer", Processes = new[] { "Deezer" } },
            new TargetPreset { Label = "VLC media player", Processes = new[] { "vlc" } },
            new TargetPreset { Label = "MusicBee", Processes = new[] { "MusicBee" } },
            new TargetPreset { Label = "foobar2000", Processes = new[] { "foobar2000" } },
            new TargetPreset { Label = "AIMP", Processes = new[] { "AIMP" } },
            new TargetPreset { Label = "Windows Media Player", Processes = new[] { "Microsoft.Media.Player", "wmplayer" } },
            new TargetPreset { Label = "Google Chrome", Processes = new[] { "chrome" } },
            new TargetPreset { Label = "Microsoft Edge", Processes = new[] { "msedge" } },
            new TargetPreset { Label = "Brave", Processes = new[] { "brave" } },
            new TargetPreset { Label = "Firefox", Processes = new[] { "firefox" } },
            new TargetPreset { Label = "Opera", Processes = new[] { "opera" } }
        };

        private readonly string _configPath;
        private readonly EventWaitHandle _showSignal;
        private readonly NotifyIcon _tray;
        private readonly Dictionary<Color, Icon> _trayIcons = new Dictionary<Color, Icon>();
        private readonly System.Windows.Forms.Timer _timer;
        private readonly Dictionary<int, string> _pidNames = new Dictionary<int, string>();
        private readonly Dictionary<string, float> _baselines = new Dictionary<string, float>();
        private readonly Guid _eventContext = new Guid("A7C4F9A1-1122-4B3C-9D4E-556677889900");

        private DuckConfig _cfg;
        private bool _paused;
        private bool _isDucking;
        private float _fadeT = 0.0f; // 0.0 = full volume, 1.0 = fully ducked
        private float _fadeFactor = 1.0f;
        private bool _needsRestore;
        private int _attackCount;
        private DateTime _lastTriggerUtc = DateTime.MinValue;
        private DateTime _lastTickUtc = DateTime.UtcNow;
        private DateTime _lastPidCleanupUtc = DateTime.UtcNow;
        private string _lastTriggerDesc = "None";
        private bool _syncingUi;
        private bool _cleanedUp;

        // UI controls
        private Label _statusDot;
        private Label _statusLabel;
        private Label _meterLabel;
        private LiveMeterBar _meterBar;
        private ComboBox _presetCombo;
        private ComboBox _targetCombo;
        private TrackBar _duckVolSlider;
        private Label _duckVolValue;
        private TrackBar _thresholdSlider;
        private Label _thresholdValue;
        private TrackBar _cooldownSlider;
        private Label _cooldownValue;
        private Button _pauseBtn;
        private ToolTip _helpTip;

        // Tray menu items
        private MenuItem _trayStatusItem;
        private MenuItem _trayPauseItem;

        public MainForm(string configPath, EventWaitHandle showSignal)
        {
            _configPath = configPath;
            _showSignal = showSignal;
            LoadConfig();

            InitWindowUi();

            _tray = new NotifyIcon
            {
                Icon = GetTrayIcon(Color.FromArgb(46, 204, 113)),
                Text = "SmartDuck: Active",
                Visible = true,
                ContextMenu = BuildTrayMenu()
            };
            _tray.DoubleClick += (s, e) => ShowAndActivate();

            _timer = new System.Windows.Forms.Timer
            {
                Interval = Math.Max(25, _cfg.PollIntervalMs)
            };
            _timer.Tick += OnTick;
            _timer.Start();

            SyncUiFromConfig();
            UpdateStatus("Active - Normal", Color.FromArgb(46, 204, 113));
        }

        private void InitWindowUi()
        {
            Text = "SmartDuck";
            ClientSize = new Size(390, 505);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(30, 33, 38);
            ForeColor = Color.FromArgb(242, 244, 248);
            Font = new Font("Segoe UI", 9.5f);

            Icon = Icon.ExtractAssociatedIcon(typeof(MainForm).Assembly.Location);

            _helpTip = new ToolTip
            {
                InitialDelay = 150,
                ReshowDelay = 100,
                AutoPopDelay = 15000,
                ShowAlways = true
            };

            // Status card
            var statusCard = new Panel
            {
                Location = new Point(16, 14),
                Size = new Size(358, 76),
                BackColor = Color.FromArgb(39, 43, 51)
            };
            _statusDot = new Label
            {
                Text = "\u25CF",
                Location = new Point(12, 10),
                Size = new Size(20, 22),
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                ForeColor = Color.FromArgb(46, 204, 113)
            };
            _statusLabel = new Label
            {
                Text = "Active - Normal",
                Location = new Point(34, 12),
                Size = new Size(284, 20),
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                ForeColor = Color.FromArgb(242, 244, 248)
            };
            var statusHelp = MakeHelpBadge(
                new Point(326, 10),
                "Live Audio Meter",
                "Green = Quiet (normal music volume).\nYellow = Someone is talking (music lowered).\n\nThe white vertical line is your Noise Threshold: keep it just to the right of the green bar when nobody is talking.");
            _meterLabel = new Label
            {
                Text = "Live Audio: Quiet (0%)",
                Location = new Point(14, 36),
                Size = new Size(330, 16),
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = Color.FromArgb(155, 163, 176)
            };
            _meterBar = new LiveMeterBar
            {
                Location = new Point(14, 55),
                Size = new Size(330, 10)
            };
            statusCard.Controls.AddRange(new Control[] { _statusDot, _statusLabel, statusHelp, _meterLabel, _meterBar });

            // Settings card
            var settingsCard = new Panel
            {
                Location = new Point(16, 102),
                Size = new Size(358, 338),
                BackColor = Color.FromArgb(39, 43, 51)
            };

            var presetLbl = new Label
            {
                Text = "Preset",
                Location = new Point(14, 12),
                Font = Font,
                AutoSize = true,
                ForeColor = Color.FromArgb(200, 206, 216)
            };
            var presetHelp = MakeHelpBadge(
                new Point(14 + presetLbl.PreferredWidth + 6, 11),
                "Preset",
                "Ready-made profiles so you don't have to tune sliders:\n\n- Balanced: Best everyday mix (30% music).\n- Subtle Dip: Keeps music fairly loud (50%).\n- Focus on Voice: Drops music very quiet (15%).\n- Noisy Call: Ignores loud mic fans/static (14% threshold).");
            _presetCombo = new ComboBox
            {
                Location = new Point(14, 34),
                Size = new Size(330, 26),
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(50, 55, 65),
                ForeColor = Color.FromArgb(242, 244, 248),
                FlatStyle = FlatStyle.Flat
            };
            foreach (var sp in SoundPresets) _presetCombo.Items.Add(sp);
            _presetCombo.SelectedIndexChanged += (s, e) =>
            {
                if (_syncingUi) return;
                var sp = _presetCombo.SelectedItem as SoundPreset;
                if (sp != null && !sp.IsCustom)
                {
                    _cfg.DuckVolume = sp.DuckVolume;
                    _cfg.PeakThreshold = sp.PeakThreshold;
                    _cfg.CooldownSeconds = sp.CooldownSeconds;
                    SyncUiFromConfig();
                    SaveConfig();
                }
            };

            var targetLbl = new Label
            {
                Text = "Target App",
                Location = new Point(14, 72),
                Font = Font,
                AutoSize = true,
                ForeColor = Color.FromArgb(200, 206, 216)
            };
            var targetHelp = MakeHelpBadge(
                new Point(14 + targetLbl.PreferredWidth + 6, 71),
                "Target App",
                "The music app whose volume gets lowered when someone talks.\n\nIf you use YouTube in a browser (Edge, Chrome, Brave, etc.), keep your voice call (like Google Meet) in a different browser so the call doesn't lower itself.");
            _targetCombo = new ComboBox
            {
                Location = new Point(14, 94),
                Size = new Size(330, 26),
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Color.FromArgb(50, 55, 65),
                ForeColor = Color.FromArgb(242, 244, 248),
                FlatStyle = FlatStyle.Flat
            };
            foreach (var p in Presets) _targetCombo.Items.Add(p);
            _targetCombo.SelectedIndexChanged += (s, e) =>
            {
                if (_syncingUi) return;
                var preset = _targetCombo.SelectedItem as TargetPreset;
                if (preset != null)
                {
                    RestoreAllTargets();
                    _cfg.TargetProcesses = preset.Processes;
                    SaveConfig();
                }
            };

            // Duck Volume
            var duckLbl = new Label
            {
                Text = "Ducked Music Volume",
                Location = new Point(14, 132),
                Font = Font,
                AutoSize = true,
                ForeColor = Color.FromArgb(200, 206, 216)
            };
            var duckHelp = MakeHelpBadge(
                new Point(14 + duckLbl.PreferredWidth + 6, 131),
                "Ducked Music Volume",
                "How quiet your music gets when someone is talking.\n\n30% = soft background music.\n0% = completely muted while talking.\n100% = no reduction.");
            _duckVolValue = new Label
            {
                Text = "30%",
                Location = new Point(254, 132),
                Size = new Size(90, 18),
                TextAlign = ContentAlignment.TopRight,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(46, 204, 113)
            };
            _duckVolSlider = new TrackBar
            {
                Location = new Point(10, 152),
                Size = new Size(338, 36),
                Minimum = 0,
                Maximum = 100,
                TickFrequency = 10,
                SmallChange = 5,
                LargeChange = 10,
                BackColor = Color.FromArgb(39, 43, 51)
            };
            _duckVolSlider.Scroll += (s, e) =>
            {
                _cfg.DuckVolume = _duckVolSlider.Value / 100.0;
                _duckVolValue.Text = _duckVolSlider.Value + "%";
                UpdatePresetSelectionFromConfig();
            };
            _duckVolSlider.MouseUp += (s, e) => SaveConfig();
            _duckVolSlider.KeyUp += (s, e) => SaveConfig();

            // Noise Threshold
            var threshLbl = new Label
            {
                Text = "Noise Threshold",
                Location = new Point(14, 198),
                Font = Font,
                AutoSize = true,
                ForeColor = Color.FromArgb(200, 206, 216)
            };
            var threshHelp = MakeHelpBadge(
                new Point(14 + threshLbl.PreferredWidth + 6, 197),
                "Noise Threshold",
                "How loud another app (like Discord or Google Meet) must be before SmartDuck lowers your music.\n\nHigher % ignores quiet mic static, fans, and breathing.\nLower % catches softer voices.");
            _thresholdValue = new Label
            {
                Text = "8%",
                Location = new Point(274, 198),
                Size = new Size(70, 18),
                TextAlign = ContentAlignment.TopRight,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(46, 204, 113)
            };
            _thresholdSlider = new TrackBar
            {
                Location = new Point(10, 218),
                Size = new Size(338, 36),
                Minimum = 1,
                Maximum = 30,
                TickFrequency = 5,
                SmallChange = 1,
                LargeChange = 2,
                BackColor = Color.FromArgb(39, 43, 51)
            };
            _thresholdSlider.Scroll += (s, e) =>
            {
                _cfg.PeakThreshold = _thresholdSlider.Value / 100.0;
                _thresholdValue.Text = _thresholdSlider.Value + "%";
                UpdatePresetSelectionFromConfig();
            };
            _thresholdSlider.MouseUp += (s, e) => SaveConfig();
            _thresholdSlider.KeyUp += (s, e) => SaveConfig();

            // Cooldown
            var coolLbl = new Label
            {
                Text = "Return Delay",
                Location = new Point(14, 264),
                Font = Font,
                AutoSize = true,
                ForeColor = Color.FromArgb(200, 206, 216)
            };
            var coolHelp = MakeHelpBadge(
                new Point(14 + coolLbl.PreferredWidth + 6, 263),
                "Return Delay",
                "How long SmartDuck waits after people stop talking before raising your music back to normal.\n\n1.5s to 2.0s keeps music steady during short pauses between sentences.");
            _cooldownValue = new Label
            {
                Text = "1.5s",
                Location = new Point(254, 264),
                Size = new Size(90, 18),
                TextAlign = ContentAlignment.TopRight,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(46, 204, 113)
            };
            _cooldownSlider = new TrackBar
            {
                Location = new Point(10, 284),
                Size = new Size(338, 36),
                Minimum = 0,
                Maximum = 50,
                TickFrequency = 5,
                SmallChange = 2,
                LargeChange = 5,
                BackColor = Color.FromArgb(39, 43, 51)
            };
            _cooldownSlider.Scroll += (s, e) =>
            {
                _cfg.CooldownSeconds = _cooldownSlider.Value / 10.0;
                _cooldownValue.Text = string.Format("{0:0.0}s", _cfg.CooldownSeconds);
                UpdatePresetSelectionFromConfig();
            };
            _cooldownSlider.MouseUp += (s, e) => SaveConfig();
            _cooldownSlider.KeyUp += (s, e) => SaveConfig();

            settingsCard.Controls.AddRange(new Control[]
            {
                presetLbl, presetHelp, _presetCombo,
                targetLbl, targetHelp, _targetCombo,
                duckLbl, duckHelp, _duckVolValue, _duckVolSlider,
                threshLbl, threshHelp, _thresholdValue, _thresholdSlider,
                coolLbl, coolHelp, _cooldownValue, _cooldownSlider
            });

            // Bottom buttons
            _pauseBtn = MakeButton("Pause", new Point(16, 454), 108, Color.FromArgb(55, 62, 74));
            _pauseBtn.Click += (s, e) => TogglePause();

            var trayBtn = MakeButton("Hide to Tray", new Point(132, 454), 124, Color.FromArgb(55, 62, 74));
            trayBtn.Click += (s, e) => Hide();

            var exitBtn = MakeButton("Exit", new Point(264, 454), 110, Color.FromArgb(180, 58, 58));
            exitBtn.Click += (s, e) => Close();

            Controls.AddRange(new Control[] { statusCard, settingsCard, _pauseBtn, trayBtn, exitBtn });

            Resize += (s, e) =>
            {
                if (WindowState == FormWindowState.Minimized)
                {
                    Hide();
                }
            };
            FormClosing += (s, e) => CleanupAndRestore();
        }

        private Button MakeHelpBadge(Point loc, string title, string helpText)
        {
            var btn = new Button
            {
                Text = "?",
                Location = loc,
                Size = new Size(18, 18),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(55, 62, 74),
                ForeColor = Color.FromArgb(200, 206, 216),
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Padding = new Padding(0),
                Cursor = Cursors.Hand,
                TabStop = false
            };
            btn.FlatAppearance.BorderSize = 0;
            _helpTip.SetToolTip(btn, helpText);
            btn.Click += (s, e) => MessageBox.Show(this, helpText, "SmartDuck - " + title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return btn;
        }

        private static Button MakeButton(string text, Point loc, int width, Color backColor)
        {
            var btn = new Button
            {
                Text = text,
                Location = loc,
                Size = new Size(width, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = backColor,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            return btn;
        }

        private ContextMenu BuildTrayMenu()
        {
            var menu = new ContextMenu();
            _trayStatusItem = new MenuItem("Status: Active - Normal") { Enabled = false };
            var showItem = new MenuItem("Open SmartDuck", (s, e) => ShowAndActivate());
            _trayPauseItem = new MenuItem("Pause", (s, e) => TogglePause());
            var exitItem = new MenuItem("Exit", (s, e) => Close());

            menu.MenuItems.Add(_trayStatusItem);
            menu.MenuItems.Add("-");
            menu.MenuItems.Add(showItem);
            menu.MenuItems.Add(BuildTraySelectionMenu("Preset", _presetCombo));
            menu.MenuItems.Add(BuildTraySelectionMenu("Target App", _targetCombo));
            menu.MenuItems.Add(_trayPauseItem);
            menu.MenuItems.Add("-");
            menu.MenuItems.Add(exitItem);
            return menu;
        }

        private static MenuItem BuildTraySelectionMenu(string title, ComboBox selector)
        {
            var menu = new MenuItem(title);
            foreach (object option in selector.Items)
            {
                var preset = option as SoundPreset;
                var item = new MenuItem(option.ToString())
                {
                    RadioCheck = true,
                    // Custom reflects the slider values and has no stored settings to apply.
                    Enabled = preset == null || !preset.IsCustom
                };
                item.Click += (s, e) => selector.SelectedItem = option;
                menu.MenuItems.Add(item);
            }

            menu.Popup += (s, e) =>
            {
                foreach (MenuItem item in menu.MenuItems)
                    item.Checked = item.Index == selector.SelectedIndex;
            };
            return menu;
        }

        private void ShowAndActivate()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        private void SyncUiFromConfig()
        {
            _syncingUi = true;
            try
            {
                string cur = string.Join(",", _cfg.TargetProcesses ?? new string[0]).ToLowerInvariant();
                int found = -1;
                for (int i = 0; i < Presets.Length; i++)
                {
                    if (string.Equals(string.Join(",", Presets[i].Processes).ToLowerInvariant(), cur, StringComparison.OrdinalIgnoreCase))
                    {
                        found = i;
                        break;
                    }
                }
                if (found < 0)
                {
                    found = 0;
                    _cfg.TargetProcesses = Presets[0].Processes;
                    SaveConfig();
                }
                _targetCombo.SelectedIndex = found;

                int duckPct = (int)Math.Round(Clamp(_cfg.DuckVolume * 100.0, 0.0, 100.0));
                _duckVolSlider.Value = duckPct;
                _duckVolValue.Text = duckPct + "%";

                int threshPct = (int)Math.Round(Clamp(_cfg.PeakThreshold * 100.0, 1.0, 30.0));
                _thresholdSlider.Value = threshPct;
                _thresholdValue.Text = threshPct + "%";

                int coolTenths = (int)Math.Round(Clamp(_cfg.CooldownSeconds * 10.0, 0.0, 50.0));
                _cooldownSlider.Value = coolTenths;
                _cooldownValue.Text = string.Format("{0:0.0}s", coolTenths / 10.0);

                UpdatePresetSelectionFromConfig();
            }
            finally
            {
                _syncingUi = false;
            }
        }

        private void UpdatePresetSelectionFromConfig()
        {
            bool prevSync = _syncingUi;
            _syncingUi = true;
            try
            {
                int matchIdx = SoundPresets.Length - 1; // Custom
                for (int i = 0; i < SoundPresets.Length; i++)
                {
                    var sp = SoundPresets[i];
                    if (sp.IsCustom) continue;
                    if (Math.Abs(sp.DuckVolume - _cfg.DuckVolume) < 0.005 &&
                        Math.Abs(sp.PeakThreshold - _cfg.PeakThreshold) < 0.005 &&
                        Math.Abs(sp.CooldownSeconds - _cfg.CooldownSeconds) < 0.05)
                    {
                        matchIdx = i;
                        break;
                    }
                }
                _presetCombo.SelectedIndex = matchIdx;
            }
            finally
            {
                _syncingUi = prevSync;
            }
        }

        private void TogglePause()
        {
            _paused = !_paused;
            _trayPauseItem.Text = _paused ? "Resume" : "Pause";
            _pauseBtn.Text = _paused ? "Resume" : "Pause";
            if (_paused)
            {
                RestoreAllTargets();
                _isDucking = false;
                _fadeT = 0.0f;
                _fadeFactor = 1.0f;
                UpdateStatus("Paused", Color.Gray);
                _meterLabel.Text = "Live Audio: Paused";
                _meterBar.UpdateValues(0f, (float)_cfg.PeakThreshold);
            }
            else
            {
                UpdateStatus("Active - Normal", Color.FromArgb(46, 204, 113));
            }
        }

        private void LoadConfig()
        {
            try
            {
                if (File.Exists(_configPath))
                {
                    var js = new JavaScriptSerializer();
                    var loaded = js.Deserialize<DuckConfig>(File.ReadAllText(_configPath));
                    if (loaded != null)
                    {
                        if (loaded.TargetProcesses == null || loaded.TargetProcesses.Length == 0)
                            loaded.TargetProcesses = new[] { "Spotify" };
                        if (loaded.TriggerProcesses == null)
                            loaded.TriggerProcesses = new string[0];
                        if (loaded.IgnoredProcesses == null)
                            loaded.IgnoredProcesses = new[] { "Idle", "SmartDuck", "AudioGoose" };
                        loaded.DuckVolume = Clamp(loaded.DuckVolume, 0.0, 1.0);
                        loaded.PeakThreshold = Clamp(loaded.PeakThreshold, 0.005, 0.95);
                        loaded.CooldownSeconds = Clamp(loaded.CooldownSeconds, 0.0, 10.0);
                        if (loaded.FadeDownMs <= 0) loaded.FadeDownMs = 260;
                        if (loaded.FadeUpMs <= 0) loaded.FadeUpMs = 1200;
                        if (loaded.PollIntervalMs < 20) loaded.PollIntervalMs = 30;
                        _cfg = loaded;
                        return;
                    }
                }
            }
            catch { }
            _cfg = DuckConfig.Default();
        }

        private void SaveConfig()
        {
            try
            {
                string dir = Path.GetDirectoryName(_configPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                var js = new JavaScriptSerializer();
                string raw = js.Serialize(_cfg)
                    .Replace("{", "{\r\n  ")
                    .Replace("}", "\r\n}")
                    .Replace(",\"", ",\r\n  \"");
                File.WriteAllText(_configPath, raw);
            }
            catch { }
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (_showSignal != null && _showSignal.WaitOne(0))
            {
                ShowAndActivate();
            }

            DateTime now = DateTime.UtcNow;
            double dtMs = (now - _lastTickUtc).TotalMilliseconds;
            _lastTickUtc = now;
            if (dtMs <= 0 || dtMs > 1000) dtMs = _cfg.PollIntervalMs;

            if ((now - _lastPidCleanupUtc).TotalSeconds > 30)
            {
                _pidNames.Clear();
                _lastPidCleanupUtc = now;
            }

            if (_paused) return;

            Wasapi.IMMDeviceEnumerator enumerator = null;
            Wasapi.IMMDevice device = null;
            Wasapi.IAudioSessionManager2 mgr = null;
            Wasapi.IAudioSessionEnumerator sessionEnum = null;

            try
            {
                enumerator = (Wasapi.IMMDeviceEnumerator)new Wasapi.MMDeviceEnumerator();
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null)
                    return;

                var iid = typeof(Wasapi.IAudioSessionManager2).GUID;
                object mgrObj;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out mgrObj) != 0 || mgrObj == null)
                    return;
                mgr = (Wasapi.IAudioSessionManager2)mgrObj;

                if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum == null)
                    return;

                int count;
                sessionEnum.GetCount(out count);

                bool triggeredNow = false;
                float maxAnyPeak = 0f;
                string maxAnyApp = null;
                var targetSessions = new List<KeyValuePair<string, Wasapi.ISimpleAudioVolume>>();

                for (int i = 0; i < count; i++)
                {
                    object ctrl = null;
                    try
                    {
                        if (sessionEnum.GetSession(i, out ctrl) != 0 || ctrl == null)
                            continue;

                        var c2 = (Wasapi.IAudioSessionControl2)ctrl;
                        int state;
                        c2.GetState(out state);
                        int pid;
                        c2.GetProcessId(out pid);
                        int isSys = c2.IsSystemSoundsSession();
                        string procName = GetProcessName(pid);

                        if (IsInList(procName, _cfg.TargetProcesses))
                        {
                            string sessionId = null;
                            try { c2.GetSessionInstanceIdentifier(out sessionId); } catch { }
                            if (string.IsNullOrEmpty(sessionId))
                                sessionId = procName + ":" + pid;

                            targetSessions.Add(new KeyValuePair<string, Wasapi.ISimpleAudioVolume>(sessionId, (Wasapi.ISimpleAudioVolume)ctrl));
                            ctrl = null;
                            continue;
                        }

                        if (state != 1 || isSys == 0)
                            continue;

                        if (IsInList(procName, _cfg.IgnoredProcesses))
                            continue;

                        if (_cfg.TriggerProcesses != null && _cfg.TriggerProcesses.Length > 0 && !IsInList(procName, _cfg.TriggerProcesses))
                            continue;

                        float peak = 0f;
                        try
                        {
                            bool muted;
                            var volume = (Wasapi.ISimpleAudioVolume)ctrl;
                            if (volume.GetMute(out muted) != 0 || muted)
                                continue;
                            var meter = (Wasapi.IAudioMeterInformation)ctrl;
                            meter.GetPeakValue(out peak);
                        }
                        catch { }

                        if (peak > maxAnyPeak)
                        {
                            maxAnyPeak = peak;
                            maxAnyApp = procName;
                        }
                        if (peak >= _cfg.PeakThreshold)
                        {
                            triggeredNow = true;
                        }
                    }
                    finally
                    {
                        Wasapi.SafeRelease(ctrl);
                    }
                }

                try
                {
                    if (Visible)
                    {
                        _meterBar.UpdateValues(maxAnyPeak, (float)_cfg.PeakThreshold);
                        _meterLabel.Text = maxAnyPeak >= 0.005f && maxAnyApp != null
                            ? string.Format("Live Audio: {0} ({1:P0})", maxAnyApp, maxAnyPeak)
                            : "Live Audio: Quiet (0%)";
                    }

                    bool confirmedTrigger = false;
                    if (triggeredNow)
                    {
                        _attackCount++;
                        // Require 2 consecutive ticks (~50ms) to start ducking (ignores single-frame mic clicks),
                        // or extend immediately if already ducking.
                        if (_isDucking || _attackCount >= 2)
                        {
                            confirmedTrigger = true;
                            _lastTriggerUtc = now;
                            _lastTriggerDesc = string.Format("{0} ({1:P0})", maxAnyApp, maxAnyPeak);
                        }
                    }
                    else
                    {
                        _attackCount = 0;
                    }

                    bool shouldDuck = confirmedTrigger || (now - _lastTriggerUtc).TotalSeconds < _cfg.CooldownSeconds;

                    if (shouldDuck)
                    {
                        _fadeT = Math.Min(1.0f, _fadeT + (float)(dtMs / Math.Max(80, _cfg.FadeDownMs)));
                        _needsRestore = true;
                    }
                    else if (_fadeT > 0.0f)
                    {
                        _fadeT = Math.Max(0.0f, _fadeT - (float)(dtMs / Math.Max(150, _cfg.FadeUpMs)));
                    }

                    // SmoothStep + dB-perceptual curve so volume glides without sudden jumps
                    float smoothT = _fadeT * _fadeT * (3.0f - 2.0f * _fadeT);
                    double duckFloor = Math.Max(0.01, _cfg.DuckVolume);
                    _fadeFactor = _cfg.DuckVolume <= 0.005
                        ? (1.0f - smoothT)
                        : (float)Math.Pow(duckFloor, smoothT);

                    bool atFullVolume = _fadeT <= 0.001f;

                    foreach (var kv in targetSessions)
                    {
                        float curVol;
                        if (kv.Value.GetMasterVolume(out curVol) != 0)
                            continue;

                        if (!_baselines.ContainsKey(kv.Key))
                        {
                            _baselines[kv.Key] = curVol;
                        }
                        else if (atFullVolume && !_needsRestore)
                        {
                            _baselines[kv.Key] = curVol;
                        }

                        if (!atFullVolume || _needsRestore)
                        {
                            float desired = Clamp(_baselines[kv.Key] * _fadeFactor, 0.0f, 1.0f);
                            if (Math.Abs(desired - curVol) > 0.0015f)
                            {
                                Guid ctx = _eventContext;
                                kv.Value.SetMasterVolume(desired, ref ctx);
                            }
                        }
                    }

                    if (atFullVolume && _needsRestore)
                    {
                        _needsRestore = false;
                    }

                    if (shouldDuck != _isDucking || (shouldDuck && triggeredNow))
                    {
                        _isDucking = shouldDuck;
                        if (shouldDuck)
                            UpdateStatus("Ducking: " + _lastTriggerDesc, Color.FromArgb(241, 196, 15));
                        else
                            UpdateStatus("Active - Normal", Color.FromArgb(46, 204, 113));
                    }
                }
                finally
                {
                    foreach (var kv in targetSessions)
                        Wasapi.SafeRelease(kv.Value);
                }
            }
            catch { }
            finally
            {
                Wasapi.SafeRelease(sessionEnum);
                Wasapi.SafeRelease(mgr);
                Wasapi.SafeRelease(device);
                Wasapi.SafeRelease(enumerator);
            }
        }

        private void RestoreAllTargets()
        {
            if (_baselines.Count == 0) return;

            Wasapi.IMMDeviceEnumerator enumerator = null;
            Wasapi.IMMDevice device = null;
            Wasapi.IAudioSessionManager2 mgr = null;
            Wasapi.IAudioSessionEnumerator sessionEnum = null;

            try
            {
                enumerator = (Wasapi.IMMDeviceEnumerator)new Wasapi.MMDeviceEnumerator();
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null) return;
                var iid = typeof(Wasapi.IAudioSessionManager2).GUID;
                object mgrObj;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out mgrObj) != 0 || mgrObj == null) return;
                mgr = (Wasapi.IAudioSessionManager2)mgrObj;
                if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum == null) return;

                int count;
                sessionEnum.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    object ctrl = null;
                    try
                    {
                        if (sessionEnum.GetSession(i, out ctrl) != 0 || ctrl == null) continue;
                        var c2 = (Wasapi.IAudioSessionControl2)ctrl;
                        int pid;
                        c2.GetProcessId(out pid);
                        string procName = GetProcessName(pid);
                        if (!IsInList(procName, _cfg.TargetProcesses)) continue;

                        string sessionId = null;
                        try { c2.GetSessionInstanceIdentifier(out sessionId); } catch { }
                        if (string.IsNullOrEmpty(sessionId))
                            sessionId = procName + ":" + pid;

                        float baseline;
                        if (_baselines.TryGetValue(sessionId, out baseline))
                        {
                            var sav = (Wasapi.ISimpleAudioVolume)ctrl;
                            Guid ctx = _eventContext;
                            sav.SetMasterVolume(Clamp(baseline, 0f, 1f), ref ctx);
                        }
                    }
                    finally
                    {
                        Wasapi.SafeRelease(ctrl);
                    }
                }
            }
            catch { }
            finally
            {
                Wasapi.SafeRelease(sessionEnum);
                Wasapi.SafeRelease(mgr);
                Wasapi.SafeRelease(device);
                Wasapi.SafeRelease(enumerator);
            }
            _needsRestore = false;
            _fadeT = 0.0f;
            _fadeFactor = 1.0f;
            _isDucking = false;
        }

        private void CleanupAndRestore()
        {
            if (_cleanedUp) return;
            _cleanedUp = true;
            _timer.Stop();
            RestoreAllTargets();
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
            }
            foreach (Icon icon in _trayIcons.Values) icon.Dispose();
            _trayIcons.Clear();
        }

        private string GetProcessName(int pid)
        {
            if (pid == 0) return "Idle";
            string name;
            if (_pidNames.TryGetValue(pid, out name)) return name;
            try
            {
                using (var p = Process.GetProcessById(pid))
                    name = p.ProcessName;
            }
            catch
            {
                name = "pid_" + pid;
            }
            _pidNames[pid] = name;
            return name;
        }

        private static bool IsInList(string name, string[] list)
        {
            if (string.IsNullOrEmpty(name) || list == null) return false;
            for (int i = 0; i < list.Length; i++)
            {
                if (string.Equals(name, list[i], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private void UpdateStatus(string text, Color dotColor)
        {
            string tip = "SmartDuck: " + text;
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            _tray.Text = tip;
            if (_trayStatusItem != null) _trayStatusItem.Text = "Status: " + text;
            if (_statusLabel != null) _statusLabel.Text = text;
            if (_statusDot != null) _statusDot.ForeColor = dotColor;

            Icon icon = GetTrayIcon(dotColor);
            if (_tray.Icon != icon) _tray.Icon = icon;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private Icon GetTrayIcon(Color color)
        {
            Icon icon;
            if (_trayIcons.TryGetValue(color, out icon)) return icon;

            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            using (var brush = new SolidBrush(color))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                g.DrawIcon(Icon, new Rectangle(0, 0, 32, 32));
                g.FillEllipse(Brushes.Black, 19, 19, 13, 13);
                g.FillEllipse(brush, 21, 21, 9, 9);
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (var tmp = Icon.FromHandle(hIcon))
                    {
                        icon = (Icon)tmp.Clone();
                        _trayIcons.Add(color, icon);
                        return icon;
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private static float Clamp(float v, float min, float max)
        {
            return v < min ? min : (v > max ? max : v);
        }

        private static double Clamp(double v, double min, double max)
        {
            return v < min ? min : (v > max ? max : v);
        }
    }

    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, IntPtr packageFullName);

        private static bool IsPackagedApp()
        {
            try
            {
                int len = 0;
                int rc = GetCurrentPackageFullName(ref len, IntPtr.Zero);
                return rc == 0 || rc == 122;
            }
            catch
            {
                return false;
            }
        }

        private static string GetConfigPath()
        {
            if (IsPackagedApp())
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SmartDuck",
                    "config.json");
            }
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
        }

        [STAThread]
        private static void Main()
        {
            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\SmartDuck_SingleInstance_Mutex", out createdNew))
            using (var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\SmartDuck_ShowWindow_Event"))
            {
                if (!createdNew)
                {
                    showEvent.Set();
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm(GetConfigPath(), showEvent));
            }
        }
    }
}
