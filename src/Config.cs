using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace OpenStripController
{
    public enum ControllerMode
    {
        ScreenTracking = 0,
        SolidColor = 1,
        McuEffect = 2
    }

    public enum LedSidesLayout
    {
        TwoSidesLeftRight = 0,
        ThreeSidesLeftTopRight = 1,
        FourSides = 2,
        BottomOnly = 3
    }

    public enum LedDirection
    {
        RightToLeftCCW = 0,
        LeftToRightCW = 1
    }

    public enum ColorChannelOrder
    {
        RGB = 0,
        GBR = 1,
        BRG = 2,
        RBG = 3,
        GRB = 4,
        BGR = 5
    }

    public sealed class AppConfig
    {
        public string ComPort { get; set; }
        public int BaudRate { get; set; }
        public bool AutoDetectPort { get; set; }

        public bool PowerOn { get; set; }
        public ControllerMode Mode { get; set; }
        public int McuEffectIndex { get; set; }
        public Color SolidColor { get; set; }

        // Screen Ambient Tracking
        public int MonitorIndex { get; set; }
        public LedSidesLayout Sides { get; set; }
        public LedDirection Direction { get; set; }
        public int LedCount { get; set; }
        public int LedRotation { get; set; }
        public int CaptureDepthPercent { get; set; }
        public int TargetFps { get; set; }
        public int TemporalSmoothing { get; set; }
        public bool AdjustBlackBars { get; set; }
        public int BlackBarThreshold { get; set; }

        // Color Calibration
        public int Brightness { get; set; }
        public int MinBrightness { get; set; }
        public int GammaPercent { get; set; }
        public int VibrancePercent { get; set; }
        public int DarkCutoff { get; set; }
        public int RedGain { get; set; }
        public int GreenGain { get; set; }
        public int BlueGain { get; set; }
        public ColorChannelOrder ColorOrder { get; set; }

        // System / Tray
        public AppLanguage Language { get; set; }
        public bool MinimizeToTray { get; set; }
        public bool StartMinimized { get; set; }
        public bool OffOnLockOrSleep { get; set; }
        public bool OffOnExit { get; set; }

        public AppConfig()
        {
            ComPort = "COM3";
            BaudRate = 115200;
            AutoDetectPort = true;

            PowerOn = true;
            Mode = ControllerMode.ScreenTracking;
            McuEffectIndex = 2; // Rainbow
            SolidColor = Color.FromArgb(252, 224, 142);

            // Defaults matched to user's active monitor strip setup
            MonitorIndex = -1; // -1 = auto-pick Primary monitor
            Sides = LedSidesLayout.FourSides;
            Direction = LedDirection.LeftToRightCW;
            LedCount = 60;
            LedRotation = 0;
            CaptureDepthPercent = 15;
            TargetFps = 30;
            TemporalSmoothing = 35;
            AdjustBlackBars = true;
            BlackBarThreshold = 14;

            Brightness = 100;
            MinBrightness = 0;
            GammaPercent = 65;
            VibrancePercent = 100;
            DarkCutoff = 0;
            RedGain = 100;
            GreenGain = 100;
            BlueGain = 100;
            ColorOrder = ColorChannelOrder.RGB;

            Language = AppLanguage.ZhTw;
            MinimizeToTray = true;
            StartMinimized = false;
            OffOnLockOrSleep = true;
            OffOnExit = true;
        }

        public AppConfig Clone()
        {
            return (AppConfig)MemberwiseClone();
        }

        public static string GetConfigPath()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string portablePath = Path.Combine(exeDir, "config.ini");
            try
            {
                // Prefer portable config beside the exe if writable
                string testPath = Path.Combine(exeDir, ".write_test");
                File.WriteAllText(testPath, "");
                File.Delete(testPath);
                return portablePath;
            }
            catch
            {
                string appDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "OpenStripController");
                if (!Directory.Exists(appDataDir))
                {
                    Directory.CreateDirectory(appDataDir);
                }
                return Path.Combine(appDataDir, "config.ini");
            }
        }

        public static AppConfig Load()
        {
            AppConfig cfg = new AppConfig();
            string path = GetConfigPath();
            if (!File.Exists(path))
            {
                return cfg;
            }

            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";") || line.StartsWith("["))
                    {
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    ApplySetting(cfg, key, val);
                }
            }
            catch
            {
                // Fall back to safe defaults if config is corrupt
            }
            return cfg;
        }

        public void Save()
        {
            string path = GetConfigPath();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# OpenStripController Configuration (100% offline)");
            sb.AppendLine("ComPort=" + ComPort);
            sb.AppendLine("BaudRate=" + BaudRate.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("AutoDetectPort=" + AutoDetectPort.ToString());
            sb.AppendLine("PowerOn=" + PowerOn.ToString());
            sb.AppendLine("Mode=" + ((int)Mode).ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("McuEffectIndex=" + McuEffectIndex.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("SolidColor=" + ColorTranslator.ToHtml(SolidColor));
            sb.AppendLine("MonitorIndex=" + MonitorIndex.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("Sides=" + ((int)Sides).ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("Direction=" + ((int)Direction).ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("LedCount=" + LedCount.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("LedRotation=" + LedRotation.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("CaptureDepthPercent=" + CaptureDepthPercent.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("TargetFps=" + TargetFps.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("TemporalSmoothing=" + TemporalSmoothing.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("AdjustBlackBars=" + AdjustBlackBars.ToString());
            sb.AppendLine("BlackBarThreshold=" + BlackBarThreshold.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("Brightness=" + Brightness.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("MinBrightness=" + MinBrightness.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("GammaPercent=" + GammaPercent.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("VibrancePercent=" + VibrancePercent.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("DarkCutoff=" + DarkCutoff.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("RedGain=" + RedGain.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("GreenGain=" + GreenGain.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("BlueGain=" + BlueGain.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("ColorOrder=" + ((int)ColorOrder).ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("Language=" + (Language == AppLanguage.En ? "en" : "zh-TW"));
            sb.AppendLine("MinimizeToTray=" + MinimizeToTray.ToString());
            sb.AppendLine("StartMinimized=" + StartMinimized.ToString());
            sb.AppendLine("OffOnLockOrSleep=" + OffOnLockOrSleep.ToString());
            sb.AppendLine("OffOnExit=" + OffOnExit.ToString());

            try
            {
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
                // Ignore save error if directory became read-only
            }
        }

        private static void ApplySetting(AppConfig cfg, string key, string val)
        {
            int iv;
            bool bv;
            switch (key)
            {
                case "ComPort":
                    if (!string.IsNullOrEmpty(val)) cfg.ComPort = val;
                    break;
                case "BaudRate":
                    if (int.TryParse(val, out iv) && iv > 0) cfg.BaudRate = iv;
                    break;
                case "AutoDetectPort":
                    if (bool.TryParse(val, out bv)) cfg.AutoDetectPort = bv;
                    break;
                case "PowerOn":
                    if (bool.TryParse(val, out bv)) cfg.PowerOn = bv;
                    break;
                case "Mode":
                    if (int.TryParse(val, out iv) && iv >= 0 && iv <= 2) cfg.Mode = (ControllerMode)iv;
                    break;
                case "McuEffectIndex":
                    if (int.TryParse(val, out iv) && iv >= 2 && iv <= 13) cfg.McuEffectIndex = iv;
                    break;
                case "SolidColor":
                    try { cfg.SolidColor = ColorTranslator.FromHtml(val); } catch { }
                    break;
                case "MonitorIndex":
                    if (int.TryParse(val, out iv)) cfg.MonitorIndex = iv;
                    break;
                case "Sides":
                    if (int.TryParse(val, out iv) && iv >= 0 && iv <= 3) cfg.Sides = (LedSidesLayout)iv;
                    break;
                case "Direction":
                    if (int.TryParse(val, out iv) && iv >= 0 && iv <= 1) cfg.Direction = (LedDirection)iv;
                    break;
                case "LedCount":
                    if (int.TryParse(val, out iv)) cfg.LedCount = Clamp(iv, 1, ControllerProtocol.MaxLedCount);
                    break;
                case "LedRotation":
                    if (int.TryParse(val, out iv)) cfg.LedRotation = Clamp(iv, -180, 180);
                    break;
                case "CaptureDepthPercent":
                    if (int.TryParse(val, out iv)) cfg.CaptureDepthPercent = Clamp(iv, 3, 45);
                    break;
                case "TargetFps":
                    if (int.TryParse(val, out iv)) cfg.TargetFps = Clamp(iv, 5, 60);
                    break;
                case "TemporalSmoothing":
                    if (int.TryParse(val, out iv)) cfg.TemporalSmoothing = Clamp(iv, 0, 90);
                    break;
                case "AdjustBlackBars":
                    if (bool.TryParse(val, out bv)) cfg.AdjustBlackBars = bv;
                    break;
                case "BlackBarThreshold":
                    if (int.TryParse(val, out iv)) cfg.BlackBarThreshold = Clamp(iv, 1, 60);
                    break;
                case "Brightness":
                    if (int.TryParse(val, out iv)) cfg.Brightness = Clamp(iv, 0, 100);
                    break;
                case "MinBrightness":
                    if (int.TryParse(val, out iv)) cfg.MinBrightness = Clamp(iv, 0, 100);
                    break;
                case "GammaPercent":
                    if (int.TryParse(val, out iv)) cfg.GammaPercent = Clamp(iv, 25, 250);
                    break;
                case "VibrancePercent":
                    if (int.TryParse(val, out iv)) cfg.VibrancePercent = Clamp(iv, 0, 200);
                    break;
                case "DarkCutoff":
                    if (int.TryParse(val, out iv)) cfg.DarkCutoff = Clamp(iv, 0, 80);
                    break;
                case "RedGain":
                    if (int.TryParse(val, out iv)) cfg.RedGain = Clamp(iv, 0, 100);
                    break;
                case "GreenGain":
                    if (int.TryParse(val, out iv)) cfg.GreenGain = Clamp(iv, 0, 100);
                    break;
                case "BlueGain":
                    if (int.TryParse(val, out iv)) cfg.BlueGain = Clamp(iv, 0, 100);
                    break;
                case "ColorOrder":
                    if (int.TryParse(val, out iv) && iv >= 0 && iv <= 5) cfg.ColorOrder = (ColorChannelOrder)iv;
                    break;
                case "Language":
                    if (string.Equals(val, "en", StringComparison.OrdinalIgnoreCase)) cfg.Language = AppLanguage.En;
                    else cfg.Language = AppLanguage.ZhTw;
                    break;
                case "MinimizeToTray":
                    if (bool.TryParse(val, out bv)) cfg.MinimizeToTray = bv;
                    break;
                case "StartMinimized":
                    if (bool.TryParse(val, out bv)) cfg.StartMinimized = bv;
                    break;
                case "OffOnLockOrSleep":
                    if (bool.TryParse(val, out bv)) cfg.OffOnLockOrSleep = bv;
                    break;
                case "OffOnExit":
                    if (bool.TryParse(val, out bv)) cfg.OffOnExit = bv;
                    break;
            }
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
