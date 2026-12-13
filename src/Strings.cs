using System;

namespace OpenStripController
{
    public enum AppLanguage
    {
        ZhTw = 0,
        En = 1
    }

    public static class Strings
    {
        public static AppLanguage Current = AppLanguage.ZhTw;

        public static string UiFontFamily
        {
            get { return Current == AppLanguage.ZhTw ? "Microsoft JhengHei UI" : "Segoe UI"; }
        }

        public static string T(string zhTw, string en)
        {
            return Current == AppLanguage.ZhTw ? zhTw : en;
        }

        public static string GetEffectName(int modeIndex)
        {
            switch (modeIndex)
            {
                case 2:  return T("彩虹", "Rainbow");
                case 3:  return T("海洋", "Ocean");
                case 4:  return T("閃電", "Lightning");
                case 5:  return T("呼吸", "Breathing");
                case 6:  return T("火焰", "Flame");
                case 7:  return T("極光", "Aurora");
                case 8:  return T("粒子", "Particle");
                case 9:  return T("聖誕", "Christmas");
                case 10: return T("幻彩", "Vagaries");
                case 12: return T("盛夏", "Summer");
                case 13: return T("極地", "Arctic");
                default: return T("燈效", "Effect");
            }
        }

        public static string GetDeviceKindName(ControllerDeviceKind kind)
        {
            switch (kind)
            {
                case ControllerDeviceKind.ScreenChaseLight: return T("螢幕追光燈", "Screen Chase Light");
                case ControllerDeviceKind.ArgbFan: return T("ARGB 風扇", "ARGB Fan");
                case ControllerDeviceKind.DeskAmbientLight: return T("桌面環境燈", "Desk Ambient Light");
                case ControllerDeviceKind.PillarAmbientLight: return T("拾音環境燈", "Pillar Ambient Light");
                default: return T("LED 控制器", "LED Controller");
            }
        }
    }
}
