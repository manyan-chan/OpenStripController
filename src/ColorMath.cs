using System;

namespace OpenStripController
{
    public struct RgbColor
    {
        public byte R;
        public byte G;
        public byte B;

        public RgbColor(byte r, byte g, byte b)
        {
            R = r;
            G = g;
            B = b;
        }
    }

    public static class ColorMath
    {
        public static RgbColor Calibrate(byte rIn, byte gIn, byte bIn, AppConfig cfg, bool applyChannelOrder)
        {
            double r = rIn / 255.0;
            double g = gIn / 255.0;
            double b = bIn / 255.0;

            // 1. Vibrance / Saturation adjustment via HSL
            double vibrance = cfg.VibrancePercent / 100.0;
            if (Math.Abs(vibrance - 1.0) > 0.001)
            {
                double h, s, l;
                RgbToHsl(r, g, b, out h, out s, out l);
                s = Clamp01(s * vibrance);
                HslToRgb(h, s, l, out r, out g, out b);
            }

            // 2. Brightness
            double brightness = cfg.Brightness / 100.0;
            if (Math.Abs(brightness - 1.0) > 0.001)
            {
                r *= brightness;
                g *= brightness;
                b *= brightness;
            }

            // 3. Gamma curve: (c)^(1 / gamma) — matches Ansnake's AdjustLedColors formula
            double gamma = cfg.GammaPercent / 100.0;
            if (gamma > 0.05 && Math.Abs(gamma - 1.0) > 0.001)
            {
                double exp = 1.0 / gamma;
                r = Math.Pow(Clamp01(r), exp);
                g = Math.Pow(Clamp01(g), exp);
                b = Math.Pow(Clamp01(b), exp);
            }

            // 4. Per-channel RGB gains
            int ri = ClampByte((int)Math.Round(r * 255.0 * (cfg.RedGain / 100.0)));
            int gi = ClampByte((int)Math.Round(g * 255.0 * (cfg.GreenGain / 100.0)));
            int bi = ClampByte((int)Math.Round(b * 255.0 * (cfg.BlueGain / 100.0)));

            // 5. Dark cutoff / Minimum brightness floor (continuous to avoid color-to-gray flicker)
            int maxCh = Math.Max(ri, Math.Max(gi, bi));
            if (cfg.DarkCutoff > 0 && maxCh < cfg.DarkCutoff)
            {
                double scale = (double)maxCh / cfg.DarkCutoff;
                ri = ClampByte((int)Math.Round(ri * scale));
                gi = ClampByte((int)Math.Round(gi * scale));
                bi = ClampByte((int)Math.Round(bi * scale));
            }
            else if (cfg.MinBrightness > 0 && maxCh < cfg.MinBrightness)
            {
                int floor = cfg.MinBrightness;
                if (cfg.DarkCutoff > 0 && cfg.MinBrightness > cfg.DarkCutoff)
                {
                    double t = Clamp01((double)(maxCh - cfg.DarkCutoff) / (cfg.MinBrightness - cfg.DarkCutoff));
                    floor = (int)Math.Round(cfg.MinBrightness * t);
                }
                int lift = floor - maxCh;
                if (lift > 0)
                {
                    ri = ClampByte(ri + lift);
                    gi = ClampByte(gi + lift);
                    bi = ClampByte(bi + lift);
                }
            }

            byte br = (byte)ri;
            byte bg = (byte)gi;
            byte bb = (byte)bi;

            if (!applyChannelOrder)
            {
                return new RgbColor(br, bg, bb);
            }

            return ApplyOrder(br, bg, bb, cfg.ColorOrder);
        }

        public static RgbColor ApplyOrder(byte r, byte g, byte b, ColorChannelOrder order)
        {
            switch (order)
            {
                case ColorChannelOrder.GBR: return new RgbColor(g, b, r);
                case ColorChannelOrder.BRG: return new RgbColor(b, r, g);
                case ColorChannelOrder.RBG: return new RgbColor(r, b, g);
                case ColorChannelOrder.GRB: return new RgbColor(g, r, b);
                case ColorChannelOrder.BGR: return new RgbColor(b, g, r);
                default: return new RgbColor(r, g, b);
            }
        }

        private static void RgbToHsl(double r, double g, double b, out double h, out double s, out double l)
        {
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            l = (max + min) * 0.5;

            if (Math.Abs(max - min) < 1e-6)
            {
                h = 0.0;
                s = 0.0;
                return;
            }

            double d = max - min;
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (max == r)
            {
                h = (g - b) / d + (g < b ? 6.0 : 0.0);
            }
            else if (max == g)
            {
                h = (b - r) / d + 2.0;
            }
            else
            {
                h = (r - g) / d + 4.0;
            }
            h /= 6.0;
        }

        private static void HslToRgb(double h, double s, double l, out double r, out double g, out double b)
        {
            if (s <= 1e-6)
            {
                r = g = b = l;
                return;
            }
            double q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
            double p = 2.0 * l - q;
            r = HueToRgb(p, q, h + 1.0 / 3.0);
            g = HueToRgb(p, q, h);
            b = HueToRgb(p, q, h - 1.0 / 3.0);
        }

        private static double HueToRgb(double p, double q, double t)
        {
            if (t < 0.0) t += 1.0;
            if (t > 1.0) t -= 1.0;
            if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
            if (t < 1.0 / 2.0) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
            return p;
        }

        private static double Clamp01(double v)
        {
            if (v < 0.0) return 0.0;
            if (v > 1.0) return 1.0;
            return v;
        }

        private static int ClampByte(int v)
        {
            if (v < 0) return 0;
            if (v > 255) return 255;
            return v;
        }
    }
}
