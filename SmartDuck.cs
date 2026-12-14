using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: AssemblyInformationalVersion("1.1.0")]

namespace SmartDuck
{
    public class DuckConfig
    {
        internal const int DefaultFadeDownMs = 200;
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
                FadeDownMs = DefaultFadeDownMs,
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
            [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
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

    // One sample of the default playback endpoint. A session can outlive a device switch.
    internal sealed class AudioFrame
    {
        public readonly string Device;
        public readonly Dictionary<string, Wasapi.ISimpleAudioVolume> Targets =
            new Dictionary<string, Wasapi.ISimpleAudioVolume>();
        public struct Signal
        {
            public string Session;
            public string App;
            public float Peak;
        }
        public readonly List<Signal> Peaks = new List<Signal>();
        public float MaxPeak;
        public string LoudestApp;

        public AudioFrame(string device) { Device = device; }

        public void AddPeak(string id, string app, float peak)
        {
            Peaks.Add(new Signal { Session = id, App = app, Peak = peak });
            if (peak > MaxPeak)
            {
                MaxPeak = peak;
                LoudestApp = app;
            }
        }
    }

    internal sealed class DuckingEngine
    {
        private const int SamplesToTrigger = 3;
        private const float MixerTolerance = 0.0001f;
        private readonly DuckConfig _settings;
        private Guid _context = new Guid("A7C4F9A1-1122-4B3C-9D4E-556677889900");
        private readonly Dictionary<string, Level> _controlled = new Dictionary<string, Level>();
        private readonly HashSet<string> _manual = new HashSet<string>();
        private Dictionary<string, int> _hits = new Dictionary<string, int>();
        private string _device;
        private long _lastSample = -1;
        private long _lastTrigger = -1;
        private double _fade;

        public bool Ducking { get; private set; }
        public bool Triggered { get { return TriggerApp != null; } }
        public string TriggerApp { get; private set; }
        public float TriggerPeak { get; private set; }

        private sealed class Level
        {
            public Wasapi.ISimpleAudioVolume Mixer;
            public float Original;
            public float LastWritten;
        }

        public DuckingEngine(DuckConfig settings) { _settings = settings; }

        // A failed restore keeps only the two scalar levels for a later reconnect.
        // Never restore over a mixer change made by another application or the user.
        private void Restore(string key, Level level)
        {
            if (level.Mixer == null) return;
            try
            {
                float current;
                if (level.Mixer.GetMasterVolume(out current) != 0) return;
                if (Math.Abs(current - level.LastWritten) <= MixerTolerance &&
                    level.Mixer.SetMasterVolume(level.Original, ref _context) != 0) return;
                _controlled.Remove(key);
            }
            catch (COMException) { }
            finally { level.Mixer = null; }
        }

        private void ReleaseCycle()
        {
            if (_controlled.Count != 0)
            {
                foreach (var entry in new List<KeyValuePair<string, Level>>(_controlled))
                    Restore(entry.Key, entry.Value);
            }
            _manual.Clear();
        }

        public void Reset()
        {
            ReleaseCycle();
            _device = null;
            _hits.Clear();
            _lastTrigger = _lastSample = -1;
            _fade = 0;
            Ducking = false;
            TriggerApp = null;
            TriggerPeak = 0;
        }

        private void Detect(AudioFrame frame, long now)
        {
            // Separate counters keep overlapping clicks from different apps from adding up.
            var hits = new Dictionary<string, int>();
            TriggerApp = null;
            TriggerPeak = 0;
            foreach (var source in frame.Peaks)
            {
                if (source.Peak < (float)_settings.PeakThreshold) continue;
                int previous;
                _hits.TryGetValue(source.Session, out previous);
                int count = Math.Min(SamplesToTrigger, previous + 1);
                hits[source.Session] = count;
                if (count == SamplesToTrigger && source.Peak > TriggerPeak)
                {
                    TriggerApp = source.App;
                    TriggerPeak = source.Peak;
                }
            }
            _hits = hits;
            if (Triggered) _lastTrigger = now;
            Ducking = Triggered || (_lastTrigger >= 0 && now - _lastTrigger < _settings.CooldownSeconds * 1000);
        }

        private void Apply(string key, Wasapi.ISimpleAudioVolume mixer, float factor)
        {
            if (_manual.Contains(key)) return;
            Level level;
            if (_controlled.TryGetValue(key, out level))
            {
                if (level.Mixer == null)
                {
                    level.Mixer = mixer;
                    Restore(key, level);
                    return;
                }
                level.Mixer = mixer;
            }
            if (factor >= 1 && level == null) return;
            float current;
            if (mixer.GetMasterVolume(out current) != 0) return;
            if (level != null && Math.Abs(current - level.LastWritten) > MixerTolerance)
            {
                _controlled.Remove(key);
                _manual.Add(key);
                return;
            }

            float original = level == null ? current : level.Original;
            float desired = original * factor;
            if (current == desired || mixer.SetMasterVolume(desired, ref _context) != 0) return;
            if (level == null)
            {
                level = new Level { Original = original, Mixer = mixer };
                _controlled.Add(key, level);
            }
            level.LastWritten = desired;
        }

        public void Update(AudioFrame frame, long now)
        {
            if (frame.Device != _device)
            {
                Reset();
                _device = frame.Device;
            }

            long elapsed = _lastSample < 0 ? _settings.PollIntervalMs : now - _lastSample;
            _lastSample = now;
            if (elapsed > Math.Max(150L, 3L * _settings.PollIntervalMs))
            {
                _hits.Clear();
                elapsed = _settings.PollIntervalMs;
            }
            Detect(frame, now);
            double previous = _fade;
            if (Ducking)
                _fade = Math.Min(1, _fade + (double)elapsed / Math.Max(80, _settings.FadeDownMs));
            else
                _fade = Math.Max(0, _fade - (double)elapsed / Math.Max(150, _settings.FadeUpMs));

            if (_fade < 0.000001)
            {
                _fade = 0;
                if (previous > 0) ReleaseCycle();
                if (_controlled.Count == 0) return;
            }

            // A steeper early drop leaves room for speech. Both ends have zero slope,
            // and reversing along this same curve avoids a jump when speech resumes.
            double smooth = _fade * _fade * (6 - 8 * _fade + 3 * _fade * _fade);
            float factor = (float)(_settings.DuckVolume <= .005 ? 1 - smooth :
                Math.Pow(Math.Max(.01, _settings.DuckVolume), smooth));
            foreach (var target in frame.Targets)
            {
                try { Apply(frame.Device + "\0" + target.Key, target.Value, factor); }
                catch (COMException) { } // One disappearing session must not block other targets.
            }
        }
    }

    internal static class UiTheme
    {
        private static bool _initialized;

        public static bool IsDark { get; private set; }

        public static Color WindowBg { get; private set; }
        public static Color WindowBorder { get; private set; }
        public static Color CardBg { get; private set; }
        public static Color CardBorder { get; private set; }
        public static Color InputBg { get; private set; }
        public static Color InputHoverBg { get; private set; }
        public static Color InputBorder { get; private set; }
        public static Color InputFocusBorder { get; private set; }
        public static Color PopupBg { get; private set; }
        public static Color PopupHover { get; private set; }
        public static Color PopupSelectedBg { get; private set; }
        public static Color PopupSelectedText { get; private set; }
        public static Color PopupBorder { get; private set; }
        public static Color ScrollbarTrack { get; private set; }
        public static Color ScrollbarThumb { get; private set; }
        public static Color TextPrimary { get; private set; }
        public static Color TextSecondary { get; private set; }
        public static Color TextMuted { get; private set; }
        public static Color AccentGreen { get; private set; }
        public static Color AccentAmber { get; private set; }
        public static Color AccentBlue { get; private set; }
        public static Color TrackInactive { get; private set; }
        public static Color SliderThumb { get; private set; }
        public static Color SliderThumbRim { get; private set; }
        public static Color BtnNeutral { get; private set; }
        public static Color BtnNeutralHover { get; private set; }
        public static Color BtnNeutralPress { get; private set; }
        public static Color BtnNeutralBorder { get; private set; }
        public static Color BtnDanger { get; private set; }
        public static Color BtnDangerHover { get; private set; }
        public static Color BtnDangerPress { get; private set; }
        public static Color BtnDangerBorder { get; private set; }
        public static Color HoverOverlay { get; private set; }
        public static Color TitleBarHover { get; private set; }
        public static Color TitleBarPress { get; private set; }
        public static Color TitleBarDisabled { get; private set; }
        public static Color MeterWellBg { get; private set; }
        public static Color MeterWellBorder { get; private set; }
        public static Color MeterSlotBg { get; private set; }
        public static Color MeterRestingBar { get; private set; }
        public static Color MeterThresholdGlow { get; private set; }
        public static Color MeterThresholdLine { get; private set; }

        static UiTheme()
        {
            SetDarkMode(DetectWindowsDarkMode());
        }

        public static bool DetectWindowsDarkMode()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int)
                            return ((int)val) == 0;
                        if (val != null)
                        {
                            int parsed;
                            if (int.TryParse(val.ToString(), out parsed))
                                return parsed == 0;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool RefreshFromWindows()
        {
            bool targetDark = DetectWindowsDarkMode();
            if (!_initialized || targetDark != IsDark)
            {
                SetDarkMode(targetDark);
                return true;
            }
            return false;
        }

        public static void SetDarkMode(bool isDark)
        {
            _initialized = true;
            IsDark = isDark;

            if (isDark)
            {
                WindowBg = Color.FromArgb(20, 24, 32);
                WindowBorder = Color.FromArgb(42, 50, 64);
                CardBg = Color.FromArgb(28, 34, 45);
                CardBorder = Color.FromArgb(43, 52, 67);
                InputBg = Color.FromArgb(35, 42, 55);
                InputHoverBg = Color.FromArgb(42, 50, 65);
                InputBorder = Color.FromArgb(52, 62, 80);
                InputFocusBorder = Color.FromArgb(80, 128, 210);
                PopupBg = Color.FromArgb(28, 34, 46);
                PopupHover = Color.FromArgb(43, 53, 70);
                PopupSelectedBg = Color.FromArgb(35, 44, 59);
                PopupSelectedText = Color.White;
                PopupBorder = Color.FromArgb(54, 65, 84);
                ScrollbarTrack = Color.FromArgb(35, 42, 56);
                ScrollbarThumb = Color.FromArgb(95, 107, 128);
                TextPrimary = Color.FromArgb(241, 245, 249);
                TextSecondary = Color.FromArgb(203, 213, 225);
                TextMuted = Color.FromArgb(148, 163, 184);
                AccentGreen = Color.FromArgb(46, 204, 113);
                AccentAmber = Color.FromArgb(241, 196, 15);
                AccentBlue = Color.FromArgb(56, 152, 255);
                TrackInactive = Color.FromArgb(50, 59, 75);
                SliderThumb = Color.FromArgb(66, 168, 255);
                SliderThumbRim = Color.FromArgb(145, 224, 245, 255);
                BtnNeutral = Color.FromArgb(43, 51, 64);
                BtnNeutralHover = Color.FromArgb(55, 65, 81);
                BtnNeutralPress = Color.FromArgb(34, 41, 52);
                BtnNeutralBorder = Color.FromArgb(62, 73, 91);
                BtnDanger = Color.FromArgb(182, 48, 48);
                BtnDangerHover = Color.FromArgb(204, 58, 58);
                BtnDangerPress = Color.FromArgb(152, 38, 38);
                BtnDangerBorder = Color.FromArgb(212, 74, 74);
                HoverOverlay = Color.FromArgb(34, 255, 255, 255);
                TitleBarHover = Color.FromArgb(35, 42, 54);
                TitleBarPress = Color.FromArgb(46, 54, 68);
                TitleBarDisabled = Color.FromArgb(95, 108, 128);
                MeterWellBg = Color.FromArgb(19, 23, 32);
                MeterWellBorder = Color.FromArgb(37, 45, 60);
                MeterSlotBg = Color.FromArgb(28, 35, 48);
                MeterRestingBar = Color.FromArgb(52, 64, 84);
                MeterThresholdGlow = Color.FromArgb(55, 255, 255, 255);
                MeterThresholdLine = Color.FromArgb(225, 241, 245, 249);
            }
            else
            {
                WindowBg = Color.FromArgb(243, 246, 250);
                WindowBorder = Color.FromArgb(203, 213, 225);
                CardBg = Color.FromArgb(255, 255, 255);
                CardBorder = Color.FromArgb(218, 225, 236);
                InputBg = Color.FromArgb(248, 250, 252);
                InputHoverBg = Color.FromArgb(238, 244, 251);
                InputBorder = Color.FromArgb(203, 213, 225);
                InputFocusBorder = Color.FromArgb(59, 130, 246);
                PopupBg = Color.FromArgb(255, 255, 255);
                PopupHover = Color.FromArgb(236, 243, 252);
                PopupSelectedBg = Color.FromArgb(224, 237, 255);
                PopupSelectedText = Color.FromArgb(15, 23, 42);
                PopupBorder = Color.FromArgb(203, 213, 225);
                ScrollbarTrack = Color.FromArgb(232, 238, 246);
                ScrollbarThumb = Color.FromArgb(166, 179, 198);
                TextPrimary = Color.FromArgb(15, 23, 42);
                TextSecondary = Color.FromArgb(51, 65, 85);
                TextMuted = Color.FromArgb(100, 116, 139);
                AccentGreen = Color.FromArgb(21, 128, 61);
                AccentAmber = Color.FromArgb(217, 119, 6);
                AccentBlue = Color.FromArgb(37, 128, 245);
                TrackInactive = Color.FromArgb(214, 222, 234);
                SliderThumb = Color.FromArgb(37, 128, 245);
                SliderThumbRim = Color.FromArgb(235, 255, 255, 255);
                BtnNeutral = Color.FromArgb(248, 250, 252);
                BtnNeutralHover = Color.FromArgb(235, 241, 248);
                BtnNeutralPress = Color.FromArgb(222, 230, 240);
                BtnNeutralBorder = Color.FromArgb(203, 213, 225);
                BtnDanger = Color.FromArgb(212, 46, 46);
                BtnDangerHover = Color.FromArgb(228, 58, 58);
                BtnDangerPress = Color.FromArgb(184, 34, 34);
                BtnDangerBorder = Color.FromArgb(196, 38, 38);
                HoverOverlay = Color.FromArgb(22, 15, 23, 42);
                TitleBarHover = Color.FromArgb(226, 232, 240);
                TitleBarPress = Color.FromArgb(208, 217, 229);
                TitleBarDisabled = Color.FromArgb(160, 174, 192);
                MeterWellBg = Color.FromArgb(239, 243, 249);
                MeterWellBorder = Color.FromArgb(212, 220, 232);
                MeterSlotBg = Color.FromArgb(224, 231, 242);
                MeterRestingBar = Color.FromArgb(184, 197, 216);
                MeterThresholdGlow = Color.FromArgb(70, 255, 255, 255);
                MeterThresholdLine = Color.FromArgb(215, 30, 41, 59);
            }
        }

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void ApplyDwmWindowStyle(IntPtr handle, Color borderColor, bool isDark)
        {
            try
            {
                int dark = isDark ? 1 : 0;
                DwmSetWindowAttribute(handle, 20, ref dark, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE
                int corner = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(handle, 33, ref corner, 4); // DWMWA_WINDOW_CORNER_PREFERENCE
                int bgr = borderColor.R | (borderColor.G << 8) | (borderColor.B << 16);
                DwmSetWindowAttribute(handle, 34, ref bgr, 4); // DWMWA_BORDER_COLOR
            }
            catch { }
        }

        public static void DragWindow(IntPtr handle)
        {
            ReleaseCapture();
            SendMessage(handle, 0xA1, 0x2, 0); // WM_NCLBUTTONDOWN, HTCAPTION
        }

        public static GraphicsPath RoundRect(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            float r = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2f);
            if (r <= 0.5f)
            {
                path.AddRectangle(bounds);
                return path;
            }
            float d = r * 2f;
            path.AddArc(bounds.X, bounds.Y, d, d, 180f, 90f);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270f, 90f);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0f, 90f);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }
    }

    internal static class AppIconRenderer
    {
        public static void DrawIcon(Graphics g, RectangleF rect, string label)
        {
            GraphicsState savedState = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                string key = (label ?? string.Empty).ToLowerInvariant();
                float s = Math.Min(rect.Width, rect.Height);
                var sq = new RectangleF(rect.X + (rect.Width - s) / 2f, rect.Y + (rect.Height - s) / 2f, s, s);
                float cx = sq.X + s / 2f;
                float cy = sq.Y + s / 2f;
                float r = s * 0.24f;

                if (key.Contains("spotify"))
                {
                    using (var b = new SolidBrush(Color.FromArgb(30, 215, 96)))
                        g.FillEllipse(b, sq);
                    g.TranslateTransform(cx, cy);
                    g.RotateTransform(9f);
                    g.TranslateTransform(-cx, -cy);
                    using (var p = new Pen(Color.FromArgb(14, 24, 18), Math.Max(1.3f, s * 0.092f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawArc(p, sq.X + s * 0.19f, sq.Y + s * 0.27f, s * 0.62f, s * 0.34f, 210f, 120f);
                        g.DrawArc(p, sq.X + s * 0.24f, sq.Y + s * 0.43f, s * 0.52f, s * 0.28f, 210f, 120f);
                        g.DrawArc(p, sq.X + s * 0.29f, sq.Y + s * 0.58f, s * 0.42f, s * 0.22f, 210f, 120f);
                    }
                    return;
                }

                if (key.Contains("apple music"))
                {
                    using (var path = UiTheme.RoundRect(sq, r))
                    using (var b = new LinearGradientBrush(sq, Color.FromArgb(252, 86, 108), Color.FromArgb(230, 28, 58), 90f))
                        g.FillPath(b, path);
                    var beam = new[]
                    {
                        new PointF(sq.X + s * 0.37f, sq.Y + s * 0.27f),
                        new PointF(sq.X + s * 0.72f, sq.Y + s * 0.20f),
                        new PointF(sq.X + s * 0.72f, sq.Y + s * 0.30f),
                        new PointF(sq.X + s * 0.37f, sq.Y + s * 0.37f)
                    };
                    using (var b = new SolidBrush(Color.White))
                    using (var p = new Pen(Color.White, Math.Max(1.2f, s * 0.082f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.FillPolygon(b, beam);
                        g.DrawLine(p, sq.X + s * 0.405f, sq.Y + s * 0.31f, sq.X + s * 0.405f, sq.Y + s * 0.67f);
                        g.DrawLine(p, sq.X + s * 0.685f, sq.Y + s * 0.24f, sq.X + s * 0.685f, sq.Y + s * 0.60f);
                        g.FillEllipse(b, sq.X + s * 0.23f, sq.Y + s * 0.59f, s * 0.20f, s * 0.145f);
                        g.FillEllipse(b, sq.X + s * 0.51f, sq.Y + s * 0.52f, s * 0.20f, s * 0.145f);
                    }
                    return;
                }

                if (key.Contains("youtube"))
                {
                    using (var b = new LinearGradientBrush(sq, Color.FromArgb(255, 16, 30), Color.FromArgb(212, 8, 20), 135f))
                        g.FillEllipse(b, sq);
                    using (var p = new Pen(Color.White, Math.Max(1.1f, s * 0.068f)))
                        g.DrawEllipse(p, sq.X + s * 0.20f, sq.Y + s * 0.20f, s * 0.60f, s * 0.60f);
                    var tri = new[]
                    {
                        new PointF(sq.X + s * 0.42f, sq.Y + s * 0.35f),
                        new PointF(sq.X + s * 0.42f, sq.Y + s * 0.65f),
                        new PointF(sq.X + s * 0.67f, cy)
                    };
                    using (var b = new SolidBrush(Color.White))
                        g.FillPolygon(b, tri);
                    return;
                }

                if (key.Contains("tidal"))
                {
                    using (var path = UiTheme.RoundRect(sq, r))
                    using (var b = new SolidBrush(Color.FromArgb(16, 18, 24)))
                        g.FillPath(b, path);
                    using (var path = UiTheme.RoundRect(sq, r))
                    using (var p = new Pen(UiTheme.IsDark ? Color.FromArgb(62, 72, 92) : Color.FromArgb(48, 56, 70), 1f))
                        g.DrawPath(p, path);
                    float d = s * 0.105f;
                    DrawDiamond(g, cx - d * 2.15f, cy - d * 0.75f, d, Color.White);
                    DrawDiamond(g, cx, cy - d * 0.75f, d, Color.White);
                    DrawDiamond(g, cx + d * 2.15f, cy - d * 0.75f, d, Color.White);
                    DrawDiamond(g, cx, cy + d * 1.4f, d, Color.White);
                    return;
                }

                if (key.Contains("amazon"))
                {
                    using (var path = UiTheme.RoundRect(sq, r))
                    using (var b = new LinearGradientBrush(sq, Color.FromArgb(0, 168, 225), Color.FromArgb(0, 102, 204), 90f))
                        g.FillPath(b, path);
                    using (var b = new SolidBrush(Color.FromArgb(225, 245, 255)))
                    {
                        float barW = Math.Max(1.3f, s * 0.085f);
                        float bot = sq.Y + s * 0.45f;
                        g.FillRectangle(b, sq.X + s * 0.33f, bot - s * 0.14f, barW, s * 0.14f);
                        g.FillRectangle(b, sq.X + s * 0.46f, bot - s * 0.22f, barW, s * 0.22f);
                        g.FillRectangle(b, sq.X + s * 0.59f, bot - s * 0.17f, barW, s * 0.17f);
                    }
                    using (var p = new Pen(Color.White, Math.Max(1.3f, s * 0.09f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawArc(p, sq.X + s * 0.20f, sq.Y + s * 0.38f, s * 0.58f, s * 0.32f, 22f, 136f);
                        g.DrawLine(p, sq.X + s * 0.65f, sq.Y + s * 0.56f, sq.X + s * 0.77f, sq.Y + s * 0.57f);
                        g.DrawLine(p, sq.X + s * 0.77f, sq.Y + s * 0.57f, sq.X + s * 0.74f, sq.Y + s * 0.70f);
                    }
                    return;
                }

                if (key.Contains("deezer"))
                {
                    using (var path = UiTheme.RoundRect(sq, r))
                    using (var b = new SolidBrush(Color.FromArgb(22, 22, 32)))
                        g.FillPath(b, path);
                    if (!UiTheme.IsDark)
                    {
                        using (var path = UiTheme.RoundRect(sq, r))
                        using (var p = new Pen(Color.FromArgb(54, 54, 72), 0.9f))
                            g.DrawPath(p, path);
                    }
                    Color[] cols =
                    {
                        Color.FromArgb(255, 115, 0),
                        Color.FromArgb(255, 0, 128),
                        Color.FromArgb(162, 56, 255),
                        Color.FromArgb(0, 199, 242)
                    };
                    int[] counts = { 2, 4, 3, 2 };
                    float bw = s * 0.145f;
                    float gap = s * 0.045f;
                    float totalW = bw * 4f + gap * 3f;
                    float startX = sq.X + (s - totalW) / 2f;
                    float baseY = sq.Y + s * 0.83f;
                    float step = s * 0.16f;
                    float bh = s * 0.10f;
                    for (int i = 0; i < 4; i++)
                    {
                        using (var b = new SolidBrush(cols[i]))
                        {
                            for (int j = 0; j < counts[i]; j++)
                            {
                                g.FillRectangle(b, startX + i * (bw + gap), baseY - (j + 1) * step, bw, bh);
                            }
                        }
                    }
                    return;
                }

                if (key.Contains("vlc"))
                {
                    var coneBase = new[]
                    {
                        new PointF(sq.X + s * 0.23f, sq.Y + s * 0.69f),
                        new PointF(sq.X + s * 0.77f, sq.Y + s * 0.69f),
                        new PointF(sq.X + s * 0.88f, sq.Y + s * 0.87f),
                        new PointF(sq.X + s * 0.12f, sq.Y + s * 0.87f)
                    };
                    using (var b = new LinearGradientBrush(new RectangleF(sq.X, sq.Y + s * 0.68f, s, s * 0.22f),
                        Color.FromArgb(255, 128, 0), Color.FromArgb(224, 88, 0), 90f))
                        g.FillPolygon(b, coneBase);

                    using (var conePath = new GraphicsPath())
                    {
                        conePath.AddArc(cx - s * 0.085f, sq.Y + s * 0.10f, s * 0.17f, s * 0.10f, 180f, 180f);
                        conePath.AddLine(cx + s * 0.085f, sq.Y + s * 0.15f, sq.X + s * 0.75f, sq.Y + s * 0.76f);
                        conePath.AddLine(sq.X + s * 0.75f, sq.Y + s * 0.76f, sq.X + s * 0.25f, sq.Y + s * 0.76f);
                        conePath.CloseFigure();

                        using (var b = new LinearGradientBrush(sq, Color.FromArgb(255, 144, 16), Color.FromArgb(238, 96, 0), 0f))
                            g.FillPath(b, conePath);

                        g.SetClip(conePath);
                        using (var wb = new SolidBrush(Color.White))
                        {
                            g.FillRectangle(wb, sq.X, sq.Y + s * 0.29f, s, s * 0.115f);
                            g.FillRectangle(wb, sq.X, sq.Y + s * 0.50f, s, s * 0.12f);
                        }
                        g.ResetClip();
                    }
                    return;
                }

                if (key.Contains("musicbee"))
                {
                    using (var b = new LinearGradientBrush(sq, Color.FromArgb(250, 198, 36), Color.FromArgb(224, 145, 8), 135f))
                        g.FillEllipse(b, sq);

                    using (var wingBrush = new SolidBrush(Color.FromArgb(245, 255, 250, 230)))
                    {
                        var lw = new GraphicsPath();
                        lw.AddEllipse(sq.X + s * 0.14f, sq.Y + s * 0.28f, s * 0.28f, s * 0.20f);
                        var rw = new GraphicsPath();
                        rw.AddEllipse(sq.X + s * 0.58f, sq.Y + s * 0.28f, s * 0.28f, s * 0.20f);
                        g.FillPath(wingBrush, lw);
                        g.FillPath(wingBrush, rw);
                        lw.Dispose();
                        rw.Dispose();
                    }

                    using (var bodyBrush = new SolidBrush(Color.FromArgb(35, 26, 8)))
                    {
                        g.FillEllipse(bodyBrush, sq.X + s * 0.40f, sq.Y + s * 0.20f, s * 0.20f, s * 0.17f);
                        g.FillEllipse(bodyBrush, sq.X + s * 0.32f, sq.Y + s * 0.31f, s * 0.36f, s * 0.49f);
                    }
                    using (var stripe = new SolidBrush(Color.FromArgb(245, 184, 24)))
                    {
                        g.FillRectangle(stripe, sq.X + s * 0.355f, sq.Y + s * 0.46f, s * 0.29f, s * 0.08f);
                        g.FillRectangle(stripe, sq.X + s * 0.365f, sq.Y + s * 0.60f, s * 0.27f, s * 0.075f);
                    }
                    return;
                }

                if (key.Contains("foobar"))
                {
                    using (var path = UiTheme.RoundRect(sq, r))
                    using (var b = new LinearGradientBrush(sq, Color.FromArgb(78, 88, 108), Color.FromArgb(50, 58, 72), 135f))
                        g.FillPath(b, path);
                    var head = new[]
                    {
                        new PointF(sq.X + s * 0.24f, sq.Y + s * 0.20f),
                        new PointF(sq.X + s * 0.39f, sq.Y + s * 0.30f),
                        new PointF(sq.X + s * 0.61f, sq.Y + s * 0.30f),
                        new PointF(sq.X + s * 0.76f, sq.Y + s * 0.20f),
                        new PointF(sq.X + s * 0.80f, sq.Y + s * 0.50f),
                        new PointF(cx, sq.Y + s * 0.82f),
                        new PointF(sq.X + s * 0.20f, sq.Y + s * 0.50f)
                    };
                    using (var b = new SolidBrush(Color.White))
                        g.FillPolygon(b, head);
                    using (var b = new SolidBrush(Color.FromArgb(30, 34, 44)))
                    {
                        g.FillEllipse(b, sq.X + s * 0.31f, sq.Y + s * 0.42f, s * 0.13f, s * 0.11f);
                        g.FillEllipse(b, sq.X + s * 0.56f, sq.Y + s * 0.42f, s * 0.13f, s * 0.11f);
                        var nose = new[]
                        {
                            new PointF(cx - s * 0.055f, sq.Y + s * 0.59f),
                            new PointF(cx + s * 0.055f, sq.Y + s * 0.59f),
                            new PointF(cx, sq.Y + s * 0.66f)
                        };
                        g.FillPolygon(b, nose);
                    }
                    return;
                }

                if (key.Contains("aimp"))
                {
                    using (var b = new LinearGradientBrush(sq, Color.FromArgb(255, 162, 26), Color.FromArgb(235, 122, 8), 135f))
                        g.FillEllipse(b, sq);
                    using (var inner = new SolidBrush(Color.FromArgb(34, 38, 46)))
                        g.FillEllipse(inner, sq.X + s * 0.16f, sq.Y + s * 0.16f, s * 0.68f, s * 0.68f);
                    var tri = new[]
                    {
                        new PointF(sq.X + s * 0.40f, sq.Y + s * 0.33f),
                        new PointF(sq.X + s * 0.40f, sq.Y + s * 0.67f),
                        new PointF(sq.X + s * 0.69f, cy)
                    };
                    using (var b = new SolidBrush(Color.FromArgb(255, 166, 38)))
                        g.FillPolygon(b, tri);
                    return;
                }

                if (key.Contains("windows media"))
                {
                    using (var ring = new LinearGradientBrush(sq, Color.FromArgb(0, 198, 255), Color.FromArgb(255, 102, 68), 45f))
                        g.FillEllipse(ring, sq);
                    using (var core = new SolidBrush(Color.FromArgb(22, 32, 52)))
                        g.FillEllipse(core, sq.X + s * 0.17f, sq.Y + s * 0.17f, s * 0.66f, s * 0.66f);
                    var tri = new[]
                    {
                        new PointF(sq.X + s * 0.41f, sq.Y + s * 0.33f),
                        new PointF(sq.X + s * 0.41f, sq.Y + s * 0.67f),
                        new PointF(sq.X + s * 0.68f, cy)
                    };
                    using (var b = new SolidBrush(Color.White))
                        g.FillPolygon(b, tri);
                    return;
                }

                if (key.Contains("chrome"))
                {
                    using (var outerClip = new GraphicsPath())
                    {
                        outerClip.AddEllipse(sq);
                        g.SetClip(outerClip);

                        RectangleF pieRect = sq;
                        pieRect.Inflate(s * 0.14f, s * 0.14f);
                        using (var bRed = new SolidBrush(Color.FromArgb(234, 67, 53)))
                            g.FillPie(bRed, pieRect.X, pieRect.Y, pieRect.Width, pieRect.Height, 205f, 130f);
                        using (var bYel = new SolidBrush(Color.FromArgb(251, 188, 5)))
                            g.FillPie(bYel, pieRect.X, pieRect.Y, pieRect.Width, pieRect.Height, 330f, 125f);
                        using (var bGrn = new SolidBrush(Color.FromArgb(52, 168, 83)))
                            g.FillPie(bGrn, pieRect.X, pieRect.Y, pieRect.Width, pieRect.Height, 90f, 120f);
                        g.ResetClip();
                    }
                    using (var b = new SolidBrush(Color.White))
                        g.FillEllipse(b, sq.X + s * 0.25f, sq.Y + s * 0.25f, s * 0.50f, s * 0.50f);
                    using (var b = new SolidBrush(Color.FromArgb(26, 115, 232)))
                        g.FillEllipse(b, sq.X + s * 0.31f, sq.Y + s * 0.31f, s * 0.38f, s * 0.38f);
                    return;
                }

                if (key.Contains("edge"))
                {
                    using (var outer = new GraphicsPath())
                    using (var hole = new GraphicsPath())
                    {
                        outer.AddEllipse(sq);
                        hole.AddEllipse(sq.X + s * 0.36f, sq.Y + s * 0.38f, s * 0.28f, s * 0.28f);
                        using (var ringReg = new Region(outer))
                        {
                            ringReg.Exclude(hole);
                            g.SetClip(ringReg, CombineMode.Replace);
                            using (var ocean = new LinearGradientBrush(sq, Color.FromArgb(14, 114, 208), Color.FromArgb(10, 74, 156), 90f))
                                g.FillEllipse(ocean, sq);
                            using (var wave = new LinearGradientBrush(
                                new RectangleF(sq.X, sq.Y, s, s * 0.72f),
                                Color.FromArgb(62, 232, 178),
                                Color.FromArgb(0, 164, 239),
                                0f))
                            {
                                g.FillEllipse(wave, sq.X - s * 0.05f, sq.Y - s * 0.04f, s * 1.10f, s * 0.64f);
                            }
                            g.ResetClip();
                        }
                    }
                    return;
                }

                if (key.Contains("brave"))
                {
                    using (var path = UiTheme.RoundRect(sq, r))
                    using (var b = new LinearGradientBrush(sq, Color.FromArgb(255, 118, 30), Color.FromArgb(224, 42, 30), 90f))
                        g.FillPath(b, path);
                    var lion = new[]
                    {
                        new PointF(sq.X + s * 0.25f, sq.Y + s * 0.24f),
                        new PointF(sq.X + s * 0.38f, sq.Y + s * 0.30f),
                        new PointF(sq.X + s * 0.62f, sq.Y + s * 0.30f),
                        new PointF(sq.X + s * 0.75f, sq.Y + s * 0.24f),
                        new PointF(sq.X + s * 0.79f, sq.Y + s * 0.44f),
                        new PointF(sq.X + s * 0.71f, sq.Y + s * 0.67f),
                        new PointF(cx, sq.Y + s * 0.82f),
                        new PointF(sq.X + s * 0.29f, sq.Y + s * 0.67f),
                        new PointF(sq.X + s * 0.21f, sq.Y + s * 0.44f)
                    };
                    using (var b = new SolidBrush(Color.White))
                        g.FillPolygon(b, lion);
                    using (var p = new Pen(Color.FromArgb(232, 62, 34), Math.Max(1.0f, s * 0.065f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawLine(p, sq.X + s * 0.36f, sq.Y + s * 0.45f, sq.X + s * 0.44f, sq.Y + s * 0.47f);
                        g.DrawLine(p, sq.X + s * 0.64f, sq.Y + s * 0.45f, sq.X + s * 0.56f, sq.Y + s * 0.47f);
                    }
                    var nose = new[]
                    {
                        new PointF(cx - s * 0.08f, sq.Y + s * 0.56f),
                        new PointF(cx + s * 0.08f, sq.Y + s * 0.56f),
                        new PointF(cx, sq.Y + s * 0.66f)
                    };
                    using (var b = new SolidBrush(Color.FromArgb(232, 62, 34)))
                        g.FillPolygon(b, nose);
                    return;
                }

                if (key.Contains("firefox"))
                {
                    var globe = new RectangleF(sq.X + s * 0.24f, sq.Y + s * 0.24f, s * 0.60f, s * 0.60f);
                    using (var b = new LinearGradientBrush(globe, Color.FromArgb(84, 160, 255), Color.FromArgb(40, 68, 184), 135f))
                        g.FillEllipse(b, globe);

                    using (var tail = new GraphicsPath())
                    {
                        tail.AddBezier(
                            sq.X + s * 0.27f, sq.Y + s * 0.14f,
                            sq.X + s * 0.01f, sq.Y + s * 0.36f,
                            sq.X + s * 0.02f, sq.Y + s * 0.86f,
                            sq.X + s * 0.52f, sq.Y + s * 0.94f);
                        tail.AddBezier(
                            sq.X + s * 0.52f, sq.Y + s * 0.94f,
                            sq.X + s * 0.78f, sq.Y + s * 0.95f,
                            sq.X + s * 0.94f, sq.Y + s * 0.76f,
                            sq.X + s * 0.90f, sq.Y + s * 0.58f);
                        tail.AddBezier(
                            sq.X + s * 0.90f, sq.Y + s * 0.58f,
                            sq.X + s * 0.76f, sq.Y + s * 0.78f,
                            sq.X + s * 0.42f, sq.Y + s * 0.78f,
                            sq.X + s * 0.32f, sq.Y + s * 0.54f);
                        tail.AddBezier(
                            sq.X + s * 0.32f, sq.Y + s * 0.54f,
                            sq.X + s * 0.26f, sq.Y + s * 0.38f,
                            sq.X + s * 0.34f, sq.Y + s * 0.26f,
                            sq.X + s * 0.27f, sq.Y + s * 0.14f);
                        tail.CloseFigure();

                        using (var b = new LinearGradientBrush(sq, Color.FromArgb(255, 192, 42), Color.FromArgb(240, 56, 72), 125f))
                            g.FillPath(b, tail);
                    }
                    return;
                }

                if (key.Contains("opera"))
                {
                    using (var path = new GraphicsPath(FillMode.Alternate))
                    {
                        path.AddEllipse(sq);
                        path.AddEllipse(sq.X + s * 0.31f, sq.Y + s * 0.21f, s * 0.38f, s * 0.58f);
                        using (var b = new LinearGradientBrush(sq, Color.FromArgb(255, 36, 56), Color.FromArgb(196, 8, 28), 90f))
                            g.FillPath(b, path);
                    }
                    return;
                }

                using (var b = new SolidBrush(UiTheme.AccentBlue))
                    g.FillEllipse(b, sq);
            }
            finally
            {
                g.Restore(savedState);
            }
        }

        private static void DrawDiamond(Graphics g, float cx, float cy, float r, Color c)
        {
            var pts = new[]
            {
                new PointF(cx, cy - r),
                new PointF(cx + r, cy),
                new PointF(cx, cy + r),
                new PointF(cx - r, cy)
            };
            using (var b = new SolidBrush(c))
                g.FillPolygon(b, pts);
        }
    }

    internal sealed class RoundedCardPanel : Panel
    {
        public float CornerRadius { get; set; }
        public Color CardBackColor { get; set; }
        public Color CardBorderColor { get; set; }
        public bool UseThemeColors { get; set; }

        public RoundedCardPanel()
        {
            CornerRadius = 11f;
            UseThemeColors = true;
            CardBackColor = UiTheme.CardBg;
            CardBorderColor = UiTheme.CardBorder;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (var bg = new SolidBrush(Parent != null ? Parent.BackColor : UiTheme.WindowBg))
                e.Graphics.FillRectangle(bg, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color back = UseThemeColors ? UiTheme.CardBg : CardBackColor;
            Color borderCol = UseThemeColors ? UiTheme.CardBorder : CardBorderColor;
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = UiTheme.RoundRect(rect, CornerRadius))
            using (var fill = new SolidBrush(back))
            using (var border = new Pen(borderCol, 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
        }
    }

    internal sealed class StatusDotControl : Control
    {
        private Color _dotColor = UiTheme.AccentGreen;

        public StatusDotControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public Color DotColor
        {
            get { return _dotColor; }
            set
            {
                if (_dotColor != value)
                {
                    _dotColor = value;
                    Invalidate();
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Math.Min(Width, Height);
            float haloInset = s * 0.12f;
            float dotInset = s * 0.27f;

            using (var halo = new SolidBrush(Color.FromArgb(65, _dotColor)))
                g.FillEllipse(halo, haloInset, haloInset, s - haloInset * 2f, s - haloInset * 2f);
            using (var dot = new SolidBrush(_dotColor))
                g.FillEllipse(dot, dotInset, dotInset, s - dotInset * 2f, s - dotInset * 2f);
        }
    }

    internal sealed class InfoBadge : Control
    {
        private bool _hover;

        public InfoBadge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            Color c = _hover ? UiTheme.TextPrimary : UiTheme.TextMuted;
            float pad = 1.5f;
            var rect = new RectangleF(pad, pad, Width - pad * 2f - 0.5f, Height - pad * 2f - 0.5f);
            if (_hover)
            {
                using (var bg = new SolidBrush(UiTheme.HoverOverlay))
                    g.FillEllipse(bg, rect);
            }
            using (var pen = new Pen(c, 1.25f))
                g.DrawEllipse(pen, rect);
            using (var f = new Font("Segoe UI", Math.Max(7.5f, Height * 0.44f), FontStyle.Bold))
            using (var b = new SolidBrush(c))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("i", f, b, new RectangleF(0f, 0.5f, Width, Height), sf);
        }
    }

    internal sealed class ChevronButton : Control
    {
        private bool _hover;
        private bool _expanded = true;

        public ChevronButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        public bool Expanded
        {
            get { return _expanded; }
            set
            {
                if (_expanded != value)
                {
                    _expanded = value;
                    Invalidate();
                }
            }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (_hover)
            {
                using (var path = UiTheme.RoundRect(new RectangleF(1f, 1f, Width - 2f, Height - 2f), 6f))
                using (var bg = new SolidBrush(UiTheme.HoverOverlay))
                    g.FillPath(bg, path);
            }

            float cx = Width / 2f;
            float cy = Height / 2f;
            float dx = Width * 0.18f;
            float dy = Height * 0.11f;
            PointF[] pts = _expanded
                ? new[] { new PointF(cx - dx, cy + dy), new PointF(cx, cy - dy), new PointF(cx + dx, cy + dy) }
                : new[] { new PointF(cx - dx, cy - dy), new PointF(cx, cy + dy), new PointF(cx + dx, cy - dy) };
            using (var p = new Pen(_hover ? UiTheme.TextPrimary : UiTheme.TextSecondary, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, pts);
        }
    }

    internal sealed class TitleBarButton : Control
    {
        public enum Kind { Minimize, MaximizeDisabled, Close }

        private readonly Kind _kind;
        private bool _hover;
        private bool _pressed;

        public TitleBarButton(Kind kind)
        {
            _kind = kind;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = UiTheme.WindowBg;
            Cursor = kind == Kind.MaximizeDisabled ? Cursors.Default : Cursors.Hand;
            TabStop = false;
        }

        protected override void OnMouseEnter(EventArgs e) { if (_kind != Kind.MaximizeDisabled) { _hover = true; Invalidate(); } base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (_kind != Kind.MaximizeDisabled && e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color bg = UiTheme.WindowBg;
            if (_kind == Kind.Close)
            {
                if (_pressed) bg = Color.FromArgb(165, 42, 42);
                else if (_hover) bg = Color.FromArgb(196, 43, 43);
            }
            else if (_kind == Kind.Minimize)
            {
                if (_pressed) bg = UiTheme.TitleBarPress;
                else if (_hover) bg = UiTheme.TitleBarHover;
            }
            using (var b = new SolidBrush(bg))
                g.FillRectangle(b, ClientRectangle);

            Color fg;
            if (_kind == Kind.MaximizeDisabled)
                fg = UiTheme.TitleBarDisabled;
            else if (_kind == Kind.Close && (_hover || _pressed))
                fg = Color.White;
            else
                fg = _hover ? UiTheme.TextPrimary : UiTheme.TextSecondary;

            float cx = Width / 2f;
            float cy = Height / 2f;
            float r = Math.Min(Width, Height) * 0.16f;
            using (var pen = new Pen(fg, 1.35f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (_kind == Kind.Minimize)
                {
                    g.DrawLine(pen, cx - r, cy, cx + r, cy);
                }
                else if (_kind == Kind.MaximizeDisabled)
                {
                    g.SmoothingMode = SmoothingMode.None;
                    g.DrawRectangle(pen, cx - r, cy - r, r * 2f, r * 2f);
                }
                else
                {
                    g.DrawLine(pen, cx - r, cy - r, cx + r, cy + r);
                    g.DrawLine(pen, cx + r, cy - r, cx - r, cy + r);
                }
            }
        }
    }

    internal sealed class LiveMeterBar : Control
    {
        private static readonly float[] BarShape = { 1.00f, 0.94f, 0.88f, 0.82f, 0.76f, 0.70f, 0.63f, 0.56f, 0.49f, 0.42f, 0.35f, 0.28f };
        private float _peak;
        private float _displayPeak;
        private float _threshold = 0.08f;

        public LiveMeterBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public void UpdateValues(float peak, float threshold)
        {
            float clampedPeak = Math.Max(0f, Math.Min(1f, peak));
            float clampedThresh = Math.Max(0.005f, Math.Min(1f, threshold));
            float nextDisplay = clampedPeak >= _displayPeak
                ? _displayPeak + (clampedPeak - _displayPeak) * 0.68f
                : Math.Max(clampedPeak, _displayPeak * 0.84f);
            if (nextDisplay < 0.002f) nextDisplay = 0f;

            bool changed = Math.Abs(clampedPeak - _peak) > 0.002f ||
                           Math.Abs(nextDisplay - _displayPeak) > 0.002f ||
                           Math.Abs(clampedThresh - _threshold) > 0.002f;
            _peak = clampedPeak;
            _displayPeak = nextDisplay;
            _threshold = clampedThresh;
            if (changed) Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var wellRect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var wellPath = UiTheme.RoundRect(wellRect, 7f))
            using (var wellFill = new SolidBrush(UiTheme.MeterWellBg))
            using (var wellBorder = new Pen(UiTheme.MeterWellBorder, 1f))
            {
                g.FillPath(wellFill, wellPath);
                g.DrawPath(wellBorder, wellPath);
            }

            float padX = 10f;
            float padY = 8f;
            float innerW = Math.Max(20f, Width - padX * 2f);
            float innerH = Math.Max(12f, Height - padY * 2f);
            int count = BarShape.Length;
            float gap = Math.Max(4f, innerW * 0.018f);
            float barW = (innerW - gap * (count - 1)) / count;

            // Scale 0..0.50 across the meter height so normal speech (5%..40%) fills clearly
            float maxScale = 0.50f;
            float normPeak = Math.Min(1f, _displayPeak / maxScale);
            float normThresh = Math.Min(1f, _threshold / maxScale);
            bool triggered = _peak >= _threshold;

            Color cLeft = UiTheme.IsDark
                ? (triggered ? Color.FromArgb(245, 190, 40) : Color.FromArgb(34, 211, 102))
                : (triggered ? Color.FromArgb(228, 158, 18) : Color.FromArgb(22, 178, 86));
            Color cMid = UiTheme.IsDark
                ? (triggered ? Color.FromArgb(255, 154, 46) : Color.FromArgb(20, 198, 178))
                : (triggered ? Color.FromArgb(238, 124, 24) : Color.FromArgb(14, 166, 152));
            Color cRight = UiTheme.IsDark
                ? (triggered ? Color.FromArgb(255, 112, 67) : Color.FromArgb(38, 152, 255))
                : (triggered ? Color.FromArgb(228, 82, 46) : Color.FromArgb(30, 126, 232));

            for (int i = 0; i < count; i++)
            {
                float bx = padX + i * (barW + gap);
                float t = count > 1 ? (float)i / (count - 1) : 0f;
                Color barColor = t < 0.5f
                    ? LerpColor(cLeft, cMid, t * 2f)
                    : LerpColor(cMid, cRight, (t - 0.5f) * 2f);

                // Subtle resting slot behind each bar
                using (var slotPath = UiTheme.RoundRect(new RectangleF(bx, padY, barW, innerH), Math.Min(3.5f, barW * 0.35f)))
                using (var slotBrush = new SolidBrush(UiTheme.MeterSlotBg))
                    g.FillPath(slotBrush, slotPath);

                float barNorm = normPeak * BarShape[i];
                float minResting = 2.5f;
                float bh = Math.Max(minResting, innerH * barNorm);
                float by = padY + innerH - bh;
                Color activeColor = normPeak < 0.008f ? UiTheme.MeterRestingBar : barColor;
                using (var barPath = UiTheme.RoundRect(new RectangleF(bx, by, barW, bh), Math.Min(3.5f, barW * 0.35f)))
                using (var barBrush = new SolidBrush(activeColor))
                    g.FillPath(barBrush, barPath);
            }

            // Horizontal Noise Threshold line across the bars
            float ty = padY + innerH * (1f - normThresh);
            ty = Math.Max(padY + 1f, Math.Min(padY + innerH - 1f, ty));
            using (var threshGlow = new Pen(UiTheme.MeterThresholdGlow, 3f))
                g.DrawLine(threshGlow, padX - 2f, ty, Width - padX + 2f, ty);
            using (var threshPen = new Pen(UiTheme.MeterThresholdLine, 1.4f))
                g.DrawLine(threshPen, padX - 2f, ty, Width - padX + 2f, ty);
        }

        private static Color LerpColor(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }
    }

    internal sealed class ModernSlider : Control
    {
        private int _minimum;
        private int _maximum = 100;
        private int _value;
        private bool _hover;
        private bool _dragging;

        public event EventHandler Scroll;
        public event EventHandler ValueCommitted;

        public float DpiScale { get; set; }
        public int SmallChange { get; set; }

        public int Minimum
        {
            get { return _minimum; }
            set { _minimum = value; if (_value < _minimum) _value = _minimum; Invalidate(); }
        }

        public int Maximum
        {
            get { return _maximum; }
            set { _maximum = Math.Max(_minimum + 1, value); if (_value > _maximum) _value = _maximum; Invalidate(); }
        }

        public int Value
        {
            get { return _value; }
            set
            {
                int clamped = Math.Max(_minimum, Math.Min(_maximum, value));
                if (_value != clamped)
                {
                    _value = clamped;
                    Invalidate();
                }
            }
        }

        public ModernSlider()
        {
            DpiScale = 1f;
            SmallChange = 1;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                Focus();
                _dragging = true;
                Capture = true;
                SetFromMouseX(e.X);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging) SetFromMouseX(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                Invalidate();
                if (ValueCommitted != null) ValueCommitted(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int delta = e.Delta > 0 ? SmallChange : -SmallChange;
            int next = Math.Max(_minimum, Math.Min(_maximum, _value + delta));
            if (next != _value)
            {
                _value = next;
                Invalidate();
                if (Scroll != null) Scroll(this, EventArgs.Empty);
                if (ValueCommitted != null) ValueCommitted(this, EventArgs.Empty);
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Up || keyData == Keys.Down)
                return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int step = e.Shift ? SmallChange * 5 : SmallChange;
            int next = _value;
            if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) next += step;
            else if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) next -= step;
            else return;

            next = Math.Max(_minimum, Math.Min(_maximum, next));
            if (next != _value)
            {
                _value = next;
                Invalidate();
                if (Scroll != null) Scroll(this, EventArgs.Empty);
            }
            e.Handled = true;
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right || e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                if (ValueCommitted != null) ValueCommitted(this, EventArgs.Empty);
            }
        }

        private void SetFromMouseX(int x)
        {
            float thumbR = 7f * DpiScale;
            float left = thumbR + 3f * DpiScale;
            float right = Width - left;
            float span = Math.Max(1f, right - left);
            float t = (x - left) / span;
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            int next = _minimum + (int)Math.Round(t * (_maximum - _minimum));
            if (next != _value)
            {
                _value = next;
                Invalidate();
                if (Scroll != null) Scroll(this, EventArgs.Empty);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float thumbR = 7f * DpiScale;
            float padX = thumbR + 3f * DpiScale;
            float trackW = Math.Max(10f, Width - padX * 2f);
            float trackH = Math.Max(3.5f, 4.2f * DpiScale);
            float cy = Height / 2f;
            float ty = cy - trackH / 2f;

            float t = _maximum > _minimum ? (float)(_value - _minimum) / (_maximum - _minimum) : 0f;
            float fillW = trackW * t;
            float thumbX = padX + fillW;

            using (var trackPath = UiTheme.RoundRect(new RectangleF(padX, ty, trackW, trackH), trackH / 2f))
            using (var trackBrush = new SolidBrush(UiTheme.TrackInactive))
                g.FillPath(trackBrush, trackPath);

            if (fillW > 1f)
            {
                using (var fillPath = UiTheme.RoundRect(new RectangleF(padX, ty, fillW, trackH), trackH / 2f))
                using (var fillBrush = new SolidBrush(UiTheme.AccentBlue))
                    g.FillPath(fillBrush, fillPath);
            }

            if (_hover || _dragging || Focused)
            {
                float haloR = thumbR + 4.5f * DpiScale;
                using (var halo = new SolidBrush(Color.FromArgb(_dragging ? 75 : 48, UiTheme.AccentBlue)))
                    g.FillEllipse(halo, thumbX - haloR, cy - haloR, haloR * 2f, haloR * 2f);
            }

            using (var thumbBrush = new SolidBrush(UiTheme.SliderThumb))
                g.FillEllipse(thumbBrush, thumbX - thumbR, cy - thumbR, thumbR * 2f, thumbR * 2f);
            using (var rim = new Pen(UiTheme.SliderThumbRim, 1.1f))
                g.DrawEllipse(rim, thumbX - thumbR, cy - thumbR, thumbR * 2f, thumbR * 2f);
        }
    }

    internal sealed class ModernButton : Control
    {
        private bool _hover;
        private bool _pressed;

        public Color FillColor { get; set; }
        public Color HoverColor { get; set; }
        public Color PressedColor { get; set; }
        public Color BorderColor { get; set; }
        public float CornerRadius { get; set; }
        public bool IsDanger { get; set; }
        public bool UseThemeColors { get; set; }

        public ModernButton()
        {
            UseThemeColors = true;
            FillColor = UiTheme.BtnNeutral;
            HoverColor = UiTheme.BtnNeutralHover;
            PressedColor = UiTheme.BtnNeutralPress;
            BorderColor = UiTheme.BtnNeutralBorder;
            CornerRadius = 8f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            ForeColor = UiTheme.TextPrimary;
            Cursor = Cursors.Hand;
        }

        public override string Text
        {
            get { return base.Text; }
            set { base.Text = value; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color fillCol = UseThemeColors ? (IsDanger ? UiTheme.BtnDanger : UiTheme.BtnNeutral) : FillColor;
            Color hoverCol = UseThemeColors ? (IsDanger ? UiTheme.BtnDangerHover : UiTheme.BtnNeutralHover) : HoverColor;
            Color pressCol = UseThemeColors ? (IsDanger ? UiTheme.BtnDangerPress : UiTheme.BtnNeutralPress) : PressedColor;
            Color borderCol = UseThemeColors ? (IsDanger ? UiTheme.BtnDangerBorder : UiTheme.BtnNeutralBorder) : BorderColor;
            Color textCol = UseThemeColors ? (IsDanger ? Color.White : UiTheme.TextPrimary) : ForeColor;

            Color bg = _pressed ? pressCol : (_hover ? hoverCol : fillCol);
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = UiTheme.RoundRect(rect, CornerRadius))
            using (var fill = new SolidBrush(bg))
            using (var border = new Pen(Focused ? UiTheme.AccentBlue : borderCol, 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }

            using (var b = new SolidBrush(textCol))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(Text, Font, b, new RectangleF(0f, 0f, Width, Height), sf);
        }
    }

    internal sealed class ModernDropdown : Control
    {
        private readonly List<object> _items = new List<object>();
        private int _selectedIndex = -1;
        private bool _hover;
        private bool _isOpen;
        private DateTime _lastClosedUtc = DateTime.MinValue;
        private ModernDropdownPopup _popup;

        public event EventHandler SelectedIndexChanged;

        public List<object> Items { get { return _items; } }
        public bool ShowIcons { get; set; }
        public float DpiScale { get; set; }

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set
            {
                int next = value;
                if (next < -1 || next >= _items.Count) next = -1;
                if (_selectedIndex != next)
                {
                    _selectedIndex = next;
                    Invalidate();
                    if (SelectedIndexChanged != null)
                        SelectedIndexChanged(this, EventArgs.Empty);
                }
            }
        }

        public object SelectedItem
        {
            get { return _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null; }
            set
            {
                int idx = value != null ? _items.IndexOf(value) : -1;
                SelectedIndex = idx;
            }
        }

        public ModernDropdown()
        {
            DpiScale = 1f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            ForeColor = UiTheme.TextPrimary;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            if (_isOpen)
            {
                ClosePopup();
                return;
            }
            if ((DateTime.UtcNow - _lastClosedUtc).TotalMilliseconds < 180)
                return;
            OpenPopup();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.Up || key == Keys.Down || key == Keys.Space || key == Keys.Enter)
                return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
            {
                if (!_isOpen) OpenPopup();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private void OpenPopup()
        {
            if (_items.Count == 0) return;
            _isOpen = true;
            Invalidate();

            _popup = new ModernDropdownPopup(this, _items, _selectedIndex, ShowIcons, DpiScale, Font);
            _popup.ItemSelected += (s, idx) =>
            {
                SelectedIndex = idx;
                if (CanFocus) Focus();
            };
            _popup.FormClosed += (s, e) =>
            {
                _isOpen = false;
                _lastClosedUtc = DateTime.UtcNow;
                _popup = null;
                Invalidate();
            };

            Point screenPos = PointToScreen(new Point(0, Height + (int)Math.Round(4 * DpiScale)));
            Screen scr = Screen.FromControl(this);
            if (screenPos.Y + _popup.Height > scr.WorkingArea.Bottom)
            {
                screenPos.Y = PointToScreen(new Point(0, 0)).Y - _popup.Height - (int)Math.Round(4 * DpiScale);
            }
            _popup.Location = screenPos;
            _popup.Show(FindForm());
        }

        private void ClosePopup()
        {
            if (_popup != null && !_popup.IsDisposed)
                _popup.Close();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            float radius = 8f * DpiScale;
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color bg = _isOpen || _hover ? UiTheme.InputHoverBg : UiTheme.InputBg;
            Color border = _isOpen ? UiTheme.AccentBlue : (Focused ? UiTheme.InputFocusBorder : UiTheme.InputBorder);

            using (var path = UiTheme.RoundRect(rect, radius))
            using (var fill = new SolidBrush(bg))
            using (var pen = new Pen(border, 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }

            float padL = 12f * DpiScale;
            float padR = 28f * DpiScale;
            object sel = SelectedItem;
            string label = sel != null ? sel.ToString() : string.Empty;

            if (ShowIcons && sel != null)
            {
                float iconSize = 18f * DpiScale;
                var iconRect = new RectangleF(padL, (Height - iconSize) / 2f, iconSize, iconSize);
                AppIconRenderer.DrawIcon(g, iconRect, label);
                padL += iconSize + 9f * DpiScale;
            }

            var textRect = new RectangleF(padL, 0f, Math.Max(10f, Width - padL - padR), Height);
            using (var b = new SolidBrush(UiTheme.TextPrimary))
            using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(label, Font, b, textRect, sf);

            // Chevron arrow
            float cx = Width - 16f * DpiScale;
            float cy = Height / 2f;
            float dx = 4.2f * DpiScale;
            float dy = 2.4f * DpiScale;
            PointF[] pts = _isOpen
                ? new[] { new PointF(cx - dx, cy + dy), new PointF(cx, cy - dy), new PointF(cx + dx, cy + dy) }
                : new[] { new PointF(cx - dx, cy - dy), new PointF(cx, cy + dy), new PointF(cx + dx, cy - dy) };
            using (var p = new Pen(UiTheme.TextSecondary, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, pts);
        }
    }

    internal sealed class ModernDropdownPopup : Form
    {
        private readonly List<object> _items;
        private readonly int _selectedIndex;
        private readonly bool _showIcons;
        private readonly float _dpiScale;
        private readonly Font _font;
        private readonly int _itemHeight;
        private readonly int _padY;
        private readonly int _maxVisible = 6;
        private int _scrollOffset;
        private int _hoverIndex = -1;
        private bool _draggingThumb;
        private int _dragStartY;
        private int _dragStartOffset;

        public event EventHandler<int> ItemSelected;

        public ModernDropdownPopup(Control anchor, List<object> items, int selectedIndex, bool showIcons, float dpiScale, Font font)
        {
            _items = items;
            _selectedIndex = selectedIndex;
            _showIcons = showIcons;
            _dpiScale = dpiScale;
            _font = font;
            _itemHeight = (int)Math.Round(34 * dpiScale);
            _padY = (int)Math.Round(6 * dpiScale);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = UiTheme.PopupBg;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

            int visibleCount = Math.Min(_maxVisible, Math.Max(1, _items.Count));
            int w = anchor.Width;
            int h = visibleCount * _itemHeight + _padY * 2;
            Size = new Size(w, h);

            if (_selectedIndex >= 0 && _selectedIndex < _items.Count && !IsItemDisabled(_selectedIndex))
                _hoverIndex = _selectedIndex;
            else
                _hoverIndex = FindSelectableIndex(0, 1);

            if (_hoverIndex >= 0)
                EnsureVisible(_hoverIndex);

            Deactivate += (s, e) => Close();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiTheme.ApplyDwmWindowStyle(Handle, UiTheme.PopupBorder, UiTheme.IsDark);
        }

        private bool NeedsScrollbar()
        {
            return _items.Count > _maxVisible;
        }

        private int MaxScrollOffset()
        {
            return Math.Max(0, _items.Count * _itemHeight - (_maxVisible * _itemHeight));
        }

        private RectangleF GetScrollbarTrackRect()
        {
            float sw = 6f * _dpiScale;
            float margin = 6f * _dpiScale;
            return new RectangleF(Width - sw - margin, _padY + 2f, sw, Height - (_padY + 2f) * 2f);
        }

        private RectangleF GetScrollbarThumbRect()
        {
            RectangleF track = GetScrollbarTrackRect();
            float totalH = _items.Count * _itemHeight;
            float viewH = _maxVisible * _itemHeight;
            float thumbH = Math.Max(22f * _dpiScale, track.Height * (viewH / totalH));
            float maxOff = Math.Max(1f, MaxScrollOffset());
            float thumbY = track.Y + (track.Height - thumbH) * (_scrollOffset / maxOff);
            return new RectangleF(track.X, thumbY, track.Width, thumbH);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!NeedsScrollbar()) return;
            int step = _itemHeight;
            _scrollOffset = Math.Max(0, Math.Min(MaxScrollOffset(), _scrollOffset - Math.Sign(e.Delta) * step));
            UpdateHoverFromPoint(PointToClient(Cursor.Position));
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_draggingThumb && NeedsScrollbar())
            {
                RectangleF track = GetScrollbarTrackRect();
                RectangleF thumb = GetScrollbarThumbRect();
                float avail = Math.Max(1f, track.Height - thumb.Height);
                int dy = e.Y - _dragStartY;
                _scrollOffset = Math.Max(0, Math.Min(MaxScrollOffset(), _dragStartOffset + (int)Math.Round(dy * (MaxScrollOffset() / avail))));
                Invalidate();
                return;
            }
            UpdateHoverFromPoint(e.Location);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIndex != -1)
            {
                _hoverIndex = -1;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            if (NeedsScrollbar())
            {
                RectangleF track = GetScrollbarTrackRect();
                if (e.X >= track.X - 6f * _dpiScale)
                {
                    RectangleF thumb = GetScrollbarThumbRect();
                    if (thumb.Contains(e.Location))
                    {
                        _draggingThumb = true;
                        _dragStartY = e.Y;
                        _dragStartOffset = _scrollOffset;
                        Capture = true;
                    }
                    else
                    {
                        float t = (e.Y - track.Y) / Math.Max(1f, track.Height);
                        _scrollOffset = Math.Max(0, Math.Min(MaxScrollOffset(), (int)Math.Round(t * MaxScrollOffset())));
                        Invalidate();
                    }
                    return;
                }
            }

            int idx = HitTestItem(e.Location);
            if (idx >= 0 && idx < _items.Count)
            {
                var sp = _items[idx] as SoundPreset;
                if (sp != null && sp.IsCustom) return;
                if (ItemSelected != null) ItemSelected(this, idx);
                Close();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_draggingThumb)
            {
                _draggingThumb = false;
                Capture = false;
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.Up || key == Keys.Down || key == Keys.PageUp || key == Keys.PageDown ||
                key == Keys.Home || key == Keys.End || key == Keys.Enter || key == Keys.Space || key == Keys.Escape)
                return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape || (e.Alt && e.KeyCode == Keys.Up))
            {
                Close();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Down)
            {
                MoveHighlight(1);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Up)
            {
                MoveHighlight(-1);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.PageDown)
            {
                MoveHighlight(_maxVisible);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.PageUp)
            {
                MoveHighlight(-_maxVisible);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Home)
            {
                SetHighlight(FindSelectableIndex(0, 1));
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.End)
            {
                SetHighlight(FindSelectableIndex(_items.Count - 1, -1));
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                int idx = (_hoverIndex >= 0 && _hoverIndex < _items.Count && !IsItemDisabled(_hoverIndex))
                    ? _hoverIndex
                    : _selectedIndex;
                if (idx >= 0 && idx < _items.Count && !IsItemDisabled(idx))
                {
                    if (ItemSelected != null) ItemSelected(this, idx);
                    Close();
                }
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private bool IsItemDisabled(int index)
        {
            if (index < 0 || index >= _items.Count) return true;
            var sp = _items[index] as SoundPreset;
            return sp != null && sp.IsCustom;
        }

        private int FindSelectableIndex(int start, int step)
        {
            if (_items.Count == 0 || step == 0) return -1;
            int dir = step > 0 ? 1 : -1;
            for (int i = start; i >= 0 && i < _items.Count; i += dir)
            {
                if (!IsItemDisabled(i)) return i;
            }
            return -1;
        }

        private void MoveHighlight(int delta)
        {
            if (_items.Count == 0 || delta == 0) return;
            int step = delta > 0 ? 1 : -1;
            int steps = Math.Abs(delta);
            int cur = _hoverIndex;
            if (cur < 0 || cur >= _items.Count)
            {
                cur = step > 0 ? FindSelectableIndex(0, 1) : FindSelectableIndex(_items.Count - 1, -1);
                if (cur >= 0) SetHighlight(cur);
                return;
            }
            for (int s = 0; s < steps; s++)
            {
                int next = FindSelectableIndex(cur + step, step);
                if (next < 0) break;
                cur = next;
            }
            SetHighlight(cur);
        }

        private void SetHighlight(int index)
        {
            if (index < 0 || index >= _items.Count || IsItemDisabled(index)) return;
            if (_hoverIndex != index)
            {
                _hoverIndex = index;
                Invalidate();
            }
            EnsureVisible(index);
        }

        private void EnsureVisible(int index)
        {
            if (index < 0 || index >= _items.Count) return;
            int top = index * _itemHeight;
            int viewHeight = Math.Min(_maxVisible, _items.Count) * _itemHeight;
            int nextScroll = _scrollOffset;
            if (top < nextScroll)
                nextScroll = top;
            else if (top + _itemHeight > nextScroll + viewHeight)
                nextScroll = top + _itemHeight - viewHeight;
            nextScroll = Math.Max(0, Math.Min(MaxScrollOffset(), nextScroll));
            if (nextScroll != _scrollOffset)
            {
                _scrollOffset = nextScroll;
                Invalidate();
            }
        }

        private int HitTestItem(Point pt)
        {
            if (pt.Y < _padY || pt.Y >= Height - _padY) return -1;
            int idx = (pt.Y - _padY + _scrollOffset) / _itemHeight;
            return idx >= 0 && idx < _items.Count ? idx : -1;
        }

        private void UpdateHoverFromPoint(Point pt)
        {
            int next = (NeedsScrollbar() && pt.X >= GetScrollbarTrackRect().X - 6f * _dpiScale) ? -1 : HitTestItem(pt);
            if (next != _hoverIndex)
            {
                _hoverIndex = next;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            g.Clear(UiTheme.PopupBg);

            float rightMargin = NeedsScrollbar() ? 18f * _dpiScale : 6f * _dpiScale;
            float leftMargin = 6f * _dpiScale;

            g.SetClip(new Rectangle(0, _padY, Width, Height - _padY * 2));
            for (int i = 0; i < _items.Count; i++)
            {
                float y = _padY + i * _itemHeight - _scrollOffset;
                if (y + _itemHeight < _padY || y > Height - _padY) continue;

                var sp = _items[i] as SoundPreset;
                bool isDisabled = sp != null && sp.IsCustom;
                bool isSelected = i == _selectedIndex;
                bool isHover = i == _hoverIndex && !isDisabled;

                var rowRect = new RectangleF(leftMargin, y + 1f, Width - leftMargin - rightMargin, _itemHeight - 2f);
                if (isHover || isSelected)
                {
                    Color rowBg = isHover ? UiTheme.PopupHover : UiTheme.PopupSelectedBg;
                    using (var path = UiTheme.RoundRect(rowRect, 6f * _dpiScale))
                    using (var b = new SolidBrush(rowBg))
                        g.FillPath(b, path);
                }

                string text = _items[i].ToString();
                float textX = rowRect.X + 8f * _dpiScale;
                if (_showIcons)
                {
                    float iconSize = 18f * _dpiScale;
                    var iconRect = new RectangleF(textX, y + (_itemHeight - iconSize) / 2f, iconSize, iconSize);
                    AppIconRenderer.DrawIcon(g, iconRect, text);
                    textX += iconSize + 10f * _dpiScale;
                }

                Color fg = isDisabled ? UiTheme.TextMuted : (isSelected ? UiTheme.PopupSelectedText : UiTheme.TextPrimary);
                var textRect = new RectangleF(textX, y, rowRect.Right - textX - 20f * _dpiScale, _itemHeight);
                using (var b = new SolidBrush(fg))
                using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    g.DrawString(text, _font, b, textRect, sf);

                if (isSelected)
                {
                    float cx = rowRect.Right - 13f * _dpiScale;
                    float cy = y + _itemHeight / 2f;
                    using (var p = new Pen(UiTheme.AccentBlue, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    {
                        g.DrawLines(p, new[]
                        {
                            new PointF(cx - 4f * _dpiScale, cy),
                            new PointF(cx - 1f * _dpiScale, cy + 3f * _dpiScale),
                            new PointF(cx + 4.5f * _dpiScale, cy - 3f * _dpiScale)
                        });
                    }
                }
            }
            g.ResetClip();

            if (NeedsScrollbar())
            {
                RectangleF track = GetScrollbarTrackRect();
                RectangleF thumb = GetScrollbarThumbRect();
                using (var tPath = UiTheme.RoundRect(track, track.Width / 2f))
                using (var tb = new SolidBrush(UiTheme.ScrollbarTrack))
                    g.FillPath(tb, tPath);
                using (var thPath = UiTheme.RoundRect(thumb, thumb.Width / 2f))
                using (var thb = new SolidBrush(UiTheme.ScrollbarThumb))
                    g.FillPath(thb, thPath);
            }

            using (var borderPath = UiTheme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 8f * _dpiScale))
            using (var pen = new Pen(UiTheme.PopupBorder, 1f))
                g.DrawPath(pen, borderPath);
        }
    }

    internal sealed class DarkInfoDialog : Form
    {
        public DarkInfoDialog(string title, string message, Icon appIcon, float dpiScale)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            BackColor = UiTheme.WindowBg;
            ForeColor = UiTheme.TextPrimary;
            Font = new Font("Segoe UI", 9.25f);
            Icon = appIcon;

            int pad = (int)Math.Round(18 * dpiScale);
            int w = (int)Math.Round(340 * dpiScale);
            int headerH = (int)Math.Round(36 * dpiScale);

            var titleLbl = new Label
            {
                Text = "SmartDuck - " + title,
                Location = new Point(pad, (int)Math.Round(10 * dpiScale)),
                Size = new Size(w - pad * 2, (int)Math.Round(22 * dpiScale)),
                Font = new Font("Segoe UI", 9.75f, FontStyle.Bold),
                ForeColor = UiTheme.TextPrimary,
                BackColor = UiTheme.WindowBg
            };
            titleLbl.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) UiTheme.DragWindow(Handle); };

            Size measured = TextRenderer.MeasureText(message, Font, new Size(w - pad * 2, 1000), TextFormatFlags.WordBreak);
            int msgH = Math.Max((int)Math.Round(40 * dpiScale), measured.Height + (int)Math.Round(8 * dpiScale));

            var bodyLbl = new Label
            {
                Text = message,
                Location = new Point(pad, headerH + (int)Math.Round(6 * dpiScale)),
                Size = new Size(w - pad * 2, msgH),
                ForeColor = UiTheme.TextSecondary,
                BackColor = UiTheme.WindowBg
            };

            int btnW = (int)Math.Round(86 * dpiScale);
            int btnH = (int)Math.Round(32 * dpiScale);
            int btnY = bodyLbl.Bottom + (int)Math.Round(14 * dpiScale);

            var okBtn = new ModernButton
            {
                Text = "OK",
                Location = new Point(w - pad - btnW, btnY),
                Size = new Size(btnW, btnH),
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                UseThemeColors = false,
                ForeColor = Color.White,
                FillColor = UiTheme.AccentBlue,
                HoverColor = Color.FromArgb(74, 166, 255),
                PressedColor = Color.FromArgb(42, 132, 224),
                BorderColor = Color.FromArgb(90, 178, 255),
                CornerRadius = 7f * dpiScale
            };
            okBtn.Click += (s, e) => Close();

            ClientSize = new Size(w, btnY + btnH + pad);
            Controls.AddRange(new Control[] { titleLbl, bodyLbl, okBtn });
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Enter) Close(); };

            Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.WindowBorder, 1f))
                    e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiTheme.ApplyDwmWindowStyle(Handle, UiTheme.WindowBorder, UiTheme.IsDark);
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
        private readonly DuckingEngine _engine;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _lastPidCleanup;
        private float _dpiScale = 1f;
        private DuckConfig _cfg;
        private bool _paused;
        private bool _statusExpanded = true;
        private bool _syncingUi;
        private bool _cleanedUp;

        private enum StatusKind { Normal, Ducking, Paused }

        private StatusKind _statusKind = StatusKind.Normal;

        // UI controls
        private Panel _titleBar;
        private PictureBox _titleIcon;
        private Label _titleLabel;
        private TitleBarButton _minBtn;
        private TitleBarButton _maxBtn;
        private TitleBarButton _closeBtn;
        private RoundedCardPanel _statusCard;
        private RoundedCardPanel _settingsCard;
        private StatusDotControl _statusDot;
        private Label _statusLabel;
        private Label _meterLabel;
        private LiveMeterBar _meterBar;
        private ChevronButton _statusChevron;
        private Label _presetLbl;
        private Label _targetLbl;
        private Label _duckLbl;
        private Label _threshLbl;
        private Label _coolLbl;
        private ModernDropdown _presetCombo;
        private ModernDropdown _targetCombo;
        private ModernSlider _duckVolSlider;
        private Label _duckVolValue;
        private ModernSlider _thresholdSlider;
        private Label _thresholdValue;
        private ModernSlider _cooldownSlider;
        private Label _cooldownValue;
        private ModernButton _pauseBtn;
        private ModernButton _trayBtn;
        private ModernButton _exitBtn;
        private ToolTip _helpTip;

        // Tray menu items
        private MenuItem _trayStatusItem;
        private MenuItem _trayPauseItem;

        public MainForm(string configPath, EventWaitHandle showSignal)
        {
            _configPath = configPath;
            _showSignal = showSignal;
            LoadConfig();
            _engine = new DuckingEngine(_cfg);
            UiTheme.RefreshFromWindows();

            using (var g = CreateGraphics())
                _dpiScale = Math.Max(1f, g.DpiX / 96f);

            InitWindowUi();
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            _tray = new NotifyIcon
            {
                Icon = GetTrayIcon(UiTheme.AccentGreen),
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
            _statusKind = StatusKind.Normal;
            UpdateStatus("Active · Normal", UiTheme.AccentGreen);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= 0x20000; // WS_MINIMIZEBOX for taskbar minimize/restore
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW fallback on Win10
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiTheme.ApplyDwmWindowStyle(Handle, UiTheme.WindowBorder, UiTheme.IsDark);
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_SETTINGCHANGE = 0x001A;
            const int WM_THEMECHANGED = 0x031A;
            const int WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;
            base.WndProc(ref m);
            if (m.Msg == WM_SETTINGCHANGE || m.Msg == WM_THEMECHANGED || m.Msg == WM_DWMCOLORIZATIONCOLORCHANGED)
            {
                RefreshThemeFromWindows();
            }
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_cleanedUp || IsDisposed) return;
            try
            {
                if (IsHandleCreated && InvokeRequired)
                    BeginInvoke(new Action(RefreshThemeFromWindows));
                else
                    RefreshThemeFromWindows();
            }
            catch { }
        }

        private void RefreshThemeFromWindows()
        {
            if (_cleanedUp || IsDisposed) return;
            if (UiTheme.RefreshFromWindows())
                ApplyTheme();
        }

        private Color GetStatusColor()
        {
            if (_statusKind == StatusKind.Ducking) return UiTheme.AccentAmber;
            if (_statusKind == StatusKind.Paused) return UiTheme.TextMuted;
            return UiTheme.AccentGreen;
        }

        public void ApplyTheme()
        {
            SuspendLayout();
            try
            {
                BackColor = UiTheme.WindowBg;
                ForeColor = UiTheme.TextPrimary;

                if (_titleBar != null) _titleBar.BackColor = UiTheme.WindowBg;
                if (_titleIcon != null) _titleIcon.BackColor = UiTheme.WindowBg;
                if (_titleLabel != null)
                {
                    _titleLabel.BackColor = UiTheme.WindowBg;
                    _titleLabel.ForeColor = UiTheme.TextPrimary;
                }
                if (_minBtn != null) _minBtn.BackColor = UiTheme.WindowBg;
                if (_maxBtn != null) _maxBtn.BackColor = UiTheme.WindowBg;
                if (_closeBtn != null) _closeBtn.BackColor = UiTheme.WindowBg;

                if (_statusLabel != null)
                {
                    _statusLabel.BackColor = UiTheme.CardBg;
                    _statusLabel.ForeColor = UiTheme.TextPrimary;
                }
                if (_meterLabel != null)
                {
                    _meterLabel.BackColor = UiTheme.CardBg;
                    _meterLabel.ForeColor = UiTheme.TextMuted;
                }
                if (_presetLbl != null) { _presetLbl.BackColor = UiTheme.CardBg; _presetLbl.ForeColor = UiTheme.TextSecondary; }
                if (_targetLbl != null) { _targetLbl.BackColor = UiTheme.CardBg; _targetLbl.ForeColor = UiTheme.TextSecondary; }
                if (_duckLbl != null) { _duckLbl.BackColor = UiTheme.CardBg; _duckLbl.ForeColor = UiTheme.TextSecondary; }
                if (_threshLbl != null) { _threshLbl.BackColor = UiTheme.CardBg; _threshLbl.ForeColor = UiTheme.TextSecondary; }
                if (_coolLbl != null) { _coolLbl.BackColor = UiTheme.CardBg; _coolLbl.ForeColor = UiTheme.TextSecondary; }

                if (_duckVolValue != null) { _duckVolValue.BackColor = UiTheme.CardBg; _duckVolValue.ForeColor = UiTheme.AccentGreen; }
                if (_thresholdValue != null) { _thresholdValue.BackColor = UiTheme.CardBg; _thresholdValue.ForeColor = UiTheme.AccentGreen; }
                if (_cooldownValue != null) { _cooldownValue.BackColor = UiTheme.CardBg; _cooldownValue.ForeColor = UiTheme.AccentGreen; }

                if (_pauseBtn != null) _pauseBtn.ForeColor = UiTheme.TextPrimary;
                if (_trayBtn != null) _trayBtn.ForeColor = UiTheme.TextPrimary;
                if (_exitBtn != null) _exitBtn.ForeColor = Color.White;

                Color statusColor = GetStatusColor();
                if (_statusDot != null) _statusDot.DotColor = statusColor;
                if (_tray != null)
                {
                    Icon icon = GetTrayIcon(statusColor);
                    if (_tray.Icon != icon) _tray.Icon = icon;
                }

                if (IsHandleCreated)
                    UiTheme.ApplyDwmWindowStyle(Handle, UiTheme.WindowBorder, UiTheme.IsDark);
            }
            finally
            {
                ResumeLayout(false);
                Invalidate(true);
            }
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        private void InitWindowUi()
        {
            Text = "SmartDuck";
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = UiTheme.WindowBg;
            ForeColor = UiTheme.TextPrimary;
            Font = new Font("Segoe UI", 9.5f);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

            Icon = Icon.ExtractAssociatedIcon(typeof(MainForm).Assembly.Location);

            _helpTip = new ToolTip
            {
                InitialDelay = 150,
                ReshowDelay = 100,
                AutoPopDelay = 15000,
                ShowAlways = true
            };

            // Custom Title Bar
            int titleH = S(38);
            _titleBar = new Panel
            {
                Location = new Point(1, 1),
                Size = new Size(S(400) - 2, titleH),
                BackColor = UiTheme.WindowBg
            };
            _titleBar.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) UiTheme.DragWindow(Handle); };

            Bitmap appIconBmp = null;
            try { appIconBmp = Icon != null ? Icon.ToBitmap() : null; } catch { }

            _titleIcon = new PictureBox
            {
                Image = appIconBmp,
                SizeMode = PictureBoxSizeMode.Zoom,
                Location = new Point(S(14), S(10)),
                Size = new Size(S(18), S(18)),
                BackColor = UiTheme.WindowBg
            };
            _titleIcon.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) UiTheme.DragWindow(Handle); };

            _titleLabel = new Label
            {
                Text = "SmartDuck",
                Location = new Point(S(38), S(9)),
                AutoSize = true,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = UiTheme.TextPrimary,
                BackColor = UiTheme.WindowBg
            };
            _titleLabel.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) UiTheme.DragWindow(Handle); };

            int winBtnW = S(36);
            int winBtnH = S(30);
            _closeBtn = new TitleBarButton(TitleBarButton.Kind.Close)
            {
                Location = new Point(_titleBar.Width - winBtnW - S(4), S(4)),
                Size = new Size(winBtnW, winBtnH)
            };
            _closeBtn.Click += (s, e) => Close();

            _maxBtn = new TitleBarButton(TitleBarButton.Kind.MaximizeDisabled)
            {
                Location = new Point(_closeBtn.Left - winBtnW, S(4)),
                Size = new Size(winBtnW, winBtnH)
            };

            _minBtn = new TitleBarButton(TitleBarButton.Kind.Minimize)
            {
                Location = new Point(_maxBtn.Left - winBtnW, S(4)),
                Size = new Size(winBtnW, winBtnH)
            };
            _minBtn.Click += (s, e) => { WindowState = FormWindowState.Minimized; };

            _titleBar.Controls.AddRange(new Control[] { _titleIcon, _titleLabel, _minBtn, _maxBtn, _closeBtn });

            // Status Card (expandable)
            int cardX = S(16);
            int cardW = S(368);
            _statusCard = new RoundedCardPanel
            {
                Location = new Point(cardX, S(44)),
                Size = new Size(cardW, S(124)),
                CornerRadius = 11f * _dpiScale
            };

            _statusDot = new StatusDotControl
            {
                Location = new Point(S(12), S(10)),
                Size = new Size(S(20), S(20)),
                DotColor = UiTheme.AccentGreen
            };

            _statusLabel = new Label
            {
                Text = "Active · Normal",
                Location = new Point(S(36), S(10)),
                Size = new Size(S(246), S(20)),
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                ForeColor = UiTheme.TextPrimary,
                BackColor = UiTheme.CardBg,
                AutoEllipsis = true
            };

            var statusHelp = MakeHelpBadge(
                new Point(cardW - S(62), S(11)),
                "Live Audio Meter",
                "Green/Blue bars = Live audio level from other apps.\nWhen bars cross the horizontal Noise Threshold line, SmartDuck lowers your music.\n\nKeep the threshold line just above the quiet background bars when nobody is talking.");

            _statusChevron = new ChevronButton
            {
                Location = new Point(cardW - S(36), S(8)),
                Size = new Size(S(24), S(24)),
                Expanded = true
            };
            _statusChevron.Click += (s, e) => ToggleStatusExpanded();

            _meterLabel = new Label
            {
                Text = "Live Audio: Quiet (0%)",
                Location = new Point(S(14), S(34)),
                Size = new Size(cardW - S(28), S(16)),
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = UiTheme.TextMuted,
                BackColor = UiTheme.CardBg
            };

            _meterBar = new LiveMeterBar
            {
                Location = new Point(S(14), S(54)),
                Size = new Size(cardW - S(28), S(58))
            };

            _statusCard.Controls.AddRange(new Control[] { _statusDot, _statusLabel, statusHelp, _statusChevron, _meterLabel, _meterBar });

            // Settings Card
            _settingsCard = new RoundedCardPanel
            {
                Location = new Point(cardX, _statusCard.Bottom + S(12)),
                Size = new Size(cardW, S(344)),
                CornerRadius = 11f * _dpiScale
            };

            int innerX = S(14);
            int innerW = cardW - S(28);

            _presetLbl = new Label
            {
                Text = "Preset",
                Location = new Point(innerX, S(14)),
                Font = Font,
                AutoSize = true,
                ForeColor = UiTheme.TextSecondary,
                BackColor = UiTheme.CardBg
            };
            var presetHelp = MakeHelpBadge(
                new Point(innerX + _presetLbl.PreferredWidth + S(6), S(14)),
                "Preset",
                "Ready-made profiles so you don't have to tune sliders:\n\n- Balanced: Best everyday mix (30% music).\n- Subtle Dip: Keeps music fairly loud (50%).\n- Focus on Voice: Drops music very quiet (15%).\n- Noisy Call: Ignores loud mic fans/static (14% threshold).");

            _presetCombo = new ModernDropdown
            {
                Location = new Point(innerX, S(36)),
                Size = new Size(innerW, S(36)),
                Font = Font,
                ShowIcons = false,
                DpiScale = _dpiScale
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

            _targetLbl = new Label
            {
                Text = "Target App",
                Location = new Point(innerX, S(84)),
                Font = Font,
                AutoSize = true,
                ForeColor = UiTheme.TextSecondary,
                BackColor = UiTheme.CardBg
            };
            var targetHelp = MakeHelpBadge(
                new Point(innerX + _targetLbl.PreferredWidth + S(6), S(84)),
                "Target App",
                "The music app whose volume gets lowered when someone talks.\n\nIf you use YouTube in a browser (Edge, Chrome, Brave, etc.), keep your voice call (like Google Meet) in a different browser so the call doesn't lower itself.");

            _targetCombo = new ModernDropdown
            {
                Location = new Point(innerX, S(106)),
                Size = new Size(innerW, S(36)),
                Font = Font,
                ShowIcons = true,
                DpiScale = _dpiScale
            };
            foreach (var p in Presets) _targetCombo.Items.Add(p);
            _targetCombo.SelectedIndexChanged += (s, e) =>
            {
                if (_syncingUi) return;
                var preset = _targetCombo.SelectedItem as TargetPreset;
                if (preset != null)
                {
                    _engine.Reset();
                    _cfg.TargetProcesses = preset.Processes;
                    SaveConfig();
                }
            };

            // Duck Volume
            _duckLbl = new Label
            {
                Text = "Ducked Music Volume",
                Location = new Point(innerX, S(156)),
                Font = Font,
                AutoSize = true,
                ForeColor = UiTheme.TextSecondary,
                BackColor = UiTheme.CardBg
            };
            var duckHelp = MakeHelpBadge(
                new Point(innerX + _duckLbl.PreferredWidth + S(6), S(156)),
                "Ducked Music Volume",
                "How quiet your music gets when someone is talking.\n\n30% = soft background music.\n0% = completely muted while talking.\n100% = no reduction.");
            _duckVolValue = new Label
            {
                Text = "30%",
                Location = new Point(cardW - S(104), S(156)),
                Size = new Size(S(90), S(18)),
                TextAlign = ContentAlignment.TopRight,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = UiTheme.AccentGreen,
                BackColor = UiTheme.CardBg
            };
            _duckVolSlider = new ModernSlider
            {
                Location = new Point(innerX - S(4), S(178)),
                Size = new Size(innerW + S(8), S(28)),
                Minimum = 0,
                Maximum = 100,
                SmallChange = 5,
                DpiScale = _dpiScale
            };
            _duckVolSlider.Scroll += (s, e) =>
            {
                _cfg.DuckVolume = _duckVolSlider.Value / 100.0;
                _duckVolValue.Text = _duckVolSlider.Value + "%";
                UpdatePresetSelectionFromConfig();
            };
            _duckVolSlider.ValueCommitted += (s, e) => SaveConfig();

            // Noise Threshold
            _threshLbl = new Label
            {
                Text = "Noise Threshold",
                Location = new Point(innerX, S(218)),
                Font = Font,
                AutoSize = true,
                ForeColor = UiTheme.TextSecondary,
                BackColor = UiTheme.CardBg
            };
            var threshHelp = MakeHelpBadge(
                new Point(innerX + _threshLbl.PreferredWidth + S(6), S(218)),
                "Noise Threshold",
                "How loud another app (like Discord or Google Meet) must be before SmartDuck lowers your music.\n\nHigher % ignores quiet mic static, fans, and breathing.\nLower % catches softer voices.");
            _thresholdValue = new Label
            {
                Text = "8%",
                Location = new Point(cardW - S(84), S(218)),
                Size = new Size(S(70), S(18)),
                TextAlign = ContentAlignment.TopRight,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = UiTheme.AccentGreen,
                BackColor = UiTheme.CardBg
            };
            _thresholdSlider = new ModernSlider
            {
                Location = new Point(innerX - S(4), S(240)),
                Size = new Size(innerW + S(8), S(28)),
                Minimum = 1,
                Maximum = 30,
                SmallChange = 1,
                DpiScale = _dpiScale
            };
            _thresholdSlider.Scroll += (s, e) =>
            {
                _cfg.PeakThreshold = _thresholdSlider.Value / 100.0;
                _thresholdValue.Text = _thresholdSlider.Value + "%";
                UpdatePresetSelectionFromConfig();
            };
            _thresholdSlider.ValueCommitted += (s, e) => SaveConfig();

            // Cooldown
            _coolLbl = new Label
            {
                Text = "Return Delay",
                Location = new Point(innerX, S(280)),
                Font = Font,
                AutoSize = true,
                ForeColor = UiTheme.TextSecondary,
                BackColor = UiTheme.CardBg
            };
            var coolHelp = MakeHelpBadge(
                new Point(innerX + _coolLbl.PreferredWidth + S(6), S(280)),
                "Return Delay",
                "How long SmartDuck waits after people stop talking before raising your music back to normal.\n\n1.5s to 2.0s keeps music steady during short pauses between sentences.");
            _cooldownValue = new Label
            {
                Text = "1.5s",
                Location = new Point(cardW - S(104), S(280)),
                Size = new Size(S(90), S(18)),
                TextAlign = ContentAlignment.TopRight,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = UiTheme.AccentGreen,
                BackColor = UiTheme.CardBg
            };
            _cooldownSlider = new ModernSlider
            {
                Location = new Point(innerX - S(4), S(302)),
                Size = new Size(innerW + S(8), S(28)),
                Minimum = 0,
                Maximum = 50,
                SmallChange = 2,
                DpiScale = _dpiScale
            };
            _cooldownSlider.Scroll += (s, e) =>
            {
                _cfg.CooldownSeconds = _cooldownSlider.Value / 10.0;
                _cooldownValue.Text = string.Format("{0:0.0}s", _cfg.CooldownSeconds);
                UpdatePresetSelectionFromConfig();
            };
            _cooldownSlider.ValueCommitted += (s, e) => SaveConfig();

            _settingsCard.Controls.AddRange(new Control[]
            {
                _presetLbl, presetHelp, _presetCombo,
                _targetLbl, targetHelp, _targetCombo,
                _duckLbl, duckHelp, _duckVolValue, _duckVolSlider,
                _threshLbl, threshHelp, _thresholdValue, _thresholdSlider,
                _coolLbl, coolHelp, _cooldownValue, _cooldownSlider
            });

            // Bottom buttons
            int btnY = _settingsCard.Bottom + S(14);
            int btnH = S(36);
            _pauseBtn = MakeButton("Pause", new Point(S(16), btnY), S(112), btnH, false);
            _pauseBtn.Click += (s, e) => TogglePause();

            _trayBtn = MakeButton("Hide to Tray", new Point(S(138), btnY), S(124), btnH, false);
            _trayBtn.Click += (s, e) => Hide();

            _exitBtn = MakeButton("Exit", new Point(S(272), btnY), S(112), btnH, true);
            _exitBtn.Click += (s, e) => Close();

            ClientSize = new Size(S(400), btnY + btnH + S(16));
            Controls.AddRange(new Control[] { _titleBar, _statusCard, _settingsCard, _pauseBtn, _trayBtn, _exitBtn });

            Paint += (s, e) =>
            {
                using (var pen = new Pen(UiTheme.WindowBorder, 1f))
                    e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            };

            Resize += (s, e) =>
            {
                if (WindowState == FormWindowState.Minimized)
                {
                    Hide();
                }
            };
            FormClosing += (s, e) => CleanupAndRestore();
        }

        private void ToggleStatusExpanded()
        {
            _statusExpanded = !_statusExpanded;
            _statusChevron.Expanded = _statusExpanded;
            _meterBar.Visible = _statusExpanded;
            _statusCard.Height = _statusExpanded ? S(124) : S(58);
            _settingsCard.Top = _statusCard.Bottom + S(12);
            int btnY = _settingsCard.Bottom + S(14);
            _pauseBtn.Top = btnY;
            _trayBtn.Top = btnY;
            _exitBtn.Top = btnY;
            ClientSize = new Size(S(400), btnY + _pauseBtn.Height + S(16));
            Invalidate();
        }

        private InfoBadge MakeHelpBadge(Point loc, string title, string helpText)
        {
            var badge = new InfoBadge
            {
                Location = loc,
                Size = new Size(S(18), S(18))
            };
            _helpTip.SetToolTip(badge, helpText);
            badge.Click += (s, e) =>
            {
                using (var dlg = new DarkInfoDialog(title, helpText, Icon, _dpiScale))
                    dlg.ShowDialog(this);
            };
            return badge;
        }

        private ModernButton MakeButton(string text, Point loc, int width, int height, bool isDanger)
        {
            return new ModernButton
            {
                Text = text,
                Location = loc,
                Size = new Size(width, height),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                IsDanger = isDanger,
                UseThemeColors = true,
                ForeColor = isDanger ? Color.White : UiTheme.TextPrimary,
                CornerRadius = 8f * _dpiScale
            };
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

        private static MenuItem BuildTraySelectionMenu(string title, ModernDropdown selector)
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
                _engine.Reset();
                _statusKind = StatusKind.Paused;
                UpdateStatus("Paused", UiTheme.TextMuted);
                _meterLabel.Text = "Live Audio: Paused";
                _meterBar.UpdateValues(0f, (float)_cfg.PeakThreshold);
            }
            else
            {
                _statusKind = StatusKind.Normal;
                UpdateStatus("Active · Normal", UiTheme.AccentGreen);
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
                        if (loaded.FadeDownMs <= 0) loaded.FadeDownMs = DuckConfig.DefaultFadeDownMs;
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

        private AudioFrame ReadAudio()
        {
            Wasapi.IMMDeviceEnumerator enumerator = null;
            Wasapi.IMMDevice device = null;
            Wasapi.IAudioSessionManager2 mgr = null;
            Wasapi.IAudioSessionEnumerator sessions = null;
            try
            {
                enumerator = (Wasapi.IMMDeviceEnumerator)new Wasapi.MMDeviceEnumerator();
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null) return null;
                string id;
                if (device.GetId(out id) != 0 || string.IsNullOrEmpty(id)) return null;
                var iid = typeof(Wasapi.IAudioSessionManager2).GUID;
                object manager;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out manager) != 0 || manager == null) return null;
                mgr = (Wasapi.IAudioSessionManager2)manager;
                if (mgr.GetSessionEnumerator(out sessions) != 0 || sessions == null) return null;
                int count;
                if (sessions.GetCount(out count) != 0) return null;

                var frame = new AudioFrame(id);
                for (int i = 0; i < count; i++)
                {
                    object ctrl = null;
                    try
                    {
                        if (sessions.GetSession(i, out ctrl) != 0 || ctrl == null) continue;
                        var session = (Wasapi.IAudioSessionControl2)ctrl;
                        int pid;
                        if (session.GetProcessId(out pid) < 0) continue;
                        string name = GetProcessName(pid);
                        bool target = IsInList(name, _cfg.TargetProcesses);
                        float peak = 0;
                        if (!target)
                        {
                            int state;
                            if (session.GetState(out state) != 0 || state != 1 || session.IsSystemSoundsSession() == 0)
                                continue;
                            if (IsInList(name, _cfg.IgnoredProcesses) ||
                                (_cfg.TriggerProcesses.Length > 0 && !IsInList(name, _cfg.TriggerProcesses)))
                                continue;
                            bool muted;
                            if (((Wasapi.ISimpleAudioVolume)ctrl).GetMute(out muted) != 0 || muted) continue;
                            if (((Wasapi.IAudioMeterInformation)ctrl).GetPeakValue(out peak) != 0 || peak <= 0)
                                continue;
                        }

                        string sessionId;
                        if (session.GetSessionInstanceIdentifier(out sessionId) != 0 || string.IsNullOrEmpty(sessionId))
                            continue;
                        if (target)
                        {
                            // The engine can still need this mixer after the default endpoint changes.
                            // Leave lifetime of shared target RCWs to the CLR, never final-release them here.
                            frame.Targets[sessionId] = (Wasapi.ISimpleAudioVolume)ctrl;
                            ctrl = null;
                        }
                        else frame.AddPeak(sessionId, name, peak);
                    }
                    catch (COMException) { }
                    catch (InvalidCastException) { }
                    finally { Wasapi.SafeRelease(ctrl); }
                }
                return frame;
            }
            catch (COMException) { return null; }
            catch (InvalidCastException) { return null; }
            finally
            {
                Wasapi.SafeRelease(sessions);
                Wasapi.SafeRelease(mgr);
                Wasapi.SafeRelease(device);
                Wasapi.SafeRelease(enumerator);
            }
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (_showSignal != null && _showSignal.WaitOne(0)) ShowAndActivate();
            if (_paused) return;

            long now = _clock.ElapsedMilliseconds;
            if (now - _lastPidCleanup > 30000)
            {
                _pidNames.Clear();
                _lastPidCleanup = now;
            }

            var frame = ReadAudio();
            if (frame == null) _engine.Reset();
            else _engine.Update(frame, now);

            float peak = frame == null ? 0 : frame.MaxPeak;
            if (Visible)
            {
                if (_statusExpanded) _meterBar.UpdateValues(peak, (float)_cfg.PeakThreshold);
                _meterLabel.Text = peak >= .005f
                    ? string.Format("Live Audio: {0} ({1:P0})", frame.LoudestApp, peak)
                    : "Live Audio: Quiet (0%)";
            }
            if (_engine.Triggered)
            {
                _statusKind = StatusKind.Ducking;
                UpdateStatus(string.Format("Ducking · {0} ({1:P0})", _engine.TriggerApp, _engine.TriggerPeak), UiTheme.AccentAmber);
            }
            else if (!_engine.Ducking && _statusKind == StatusKind.Ducking)
            {
                _statusKind = StatusKind.Normal;
                UpdateStatus("Active · Normal", UiTheme.AccentGreen);
            }
        }

        private void CleanupAndRestore()
        {
            if (_cleanedUp) return;
            _cleanedUp = true;
            try { SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged; } catch { }
            _timer.Stop();
            _engine.Reset();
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
            if (_statusDot != null) _statusDot.DotColor = dotColor;

            Icon icon = GetTrayIcon(dotColor);
            if (_tray.Icon != icon) _tray.Icon = icon;
        }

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
                    UiTheme.DestroyIcon(hIcon);
                }
            }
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
            try { UiTheme.SetProcessDPIAware(); } catch { }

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
