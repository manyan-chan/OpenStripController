using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OpenStripController
{
    public sealed class LedPreviewPanel : Panel
    {
        private PreviewSnapshot _snapshot;
        private Bitmap _thumbBmp;
        private int _thumbW;
        private int _thumbH;

        public bool ShowStartMarker { get; set; }

        public LedPreviewPanel()
        {
            DoubleBuffered = true;
            ShowStartMarker = true;
            BackColor = Color.Transparent;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public void SetSnapshot(PreviewSnapshot snap)
        {
            _snapshot = snap;
            UpdateThumbnailBitmap(snap);
            Invalidate();
        }

        private void UpdateThumbnailBitmap(PreviewSnapshot snap)
        {
            if (snap == null || snap.ThumbBgra == null || snap.ThumbWidth <= 0 || snap.ThumbHeight <= 0)
            {
                return;
            }
            if (_thumbBmp == null || _thumbW != snap.ThumbWidth || _thumbH != snap.ThumbHeight)
            {
                if (_thumbBmp != null) _thumbBmp.Dispose();
                _thumbBmp = new Bitmap(snap.ThumbWidth, snap.ThumbHeight, PixelFormat.Format32bppArgb);
                _thumbW = snap.ThumbWidth;
                _thumbH = snap.ThumbHeight;
            }
            BitmapData data = _thumbBmp.LockBits(
                new Rectangle(0, 0, _thumbW, _thumbH),
                ImageLockMode.WriteOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                Marshal.Copy(snap.ThumbBgra, 0, data.Scan0, snap.ThumbBgra.Length);
            }
            finally
            {
                _thumbBmp.UnlockBits(data);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _thumbBmp != null)
            {
                _thumbBmp.Dispose();
                _thumbBmp = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            float scale = Theme.GetSystemDpiScale();

            // Outer rounded card
            RectangleF cardRect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath cardPath = Theme.CreateRoundedRect(cardRect, 12f * scale))
            using (SolidBrush cardFill = new SolidBrush(Color.FromArgb(13, 15, 21)))
            using (Pen cardBorder = new Pen(Theme.CardBorder, 1f))
            {
                g.FillPath(cardFill, cardPath);
                g.DrawPath(cardBorder, cardPath);
            }

            int padX = (int)(38 * scale);
            int padY = (int)(26 * scale);
            int availW = Math.Max(80, Width - padX * 2);
            int availH = Math.Max(48, Height - padY * 2);

            int monW = availW;
            int monH = (int)(monW * 9.0 / 16.0);
            if (monH > availH)
            {
                monH = availH;
                monW = (int)(monH * 16.0 / 9.0);
            }

            int mx = (Width - monW) / 2;
            int my = (Height - monH) / 2;
            Rectangle monRect = new Rectangle(mx, my, monW, monH);

            PreviewSnapshot snap = _snapshot;

            // Compute LED dot coordinates first so we can render ambient backlight glow behind the monitor
            PointF[] ledPts = null;
            int ledCount = 0;
            if (snap != null && snap.DisplayColors != null && snap.LedCount > 0)
            {
                ledCount = Math.Min(snap.LedCount, ControllerProtocol.MaxLedCount);
                ledPts = ComputeLedPositions(monRect, snap.Sides, snap.Direction, ledCount, 12f * scale);

                // Pass 1: Soft ambient backlight glow radiating behind monitor
                for (int i = 0; i < ledCount; i++)
                {
                    RgbColor c = snap.DisplayColors[i];
                    if (c.R < 5 && c.G < 5 && c.B < 5) continue;
                    float glowR = 20f * scale;
                    using (GraphicsPath gp = new GraphicsPath())
                    {
                        gp.AddEllipse(ledPts[i].X - glowR, ledPts[i].Y - glowR, glowR * 2f, glowR * 2f);
                        using (PathGradientBrush pgb = new PathGradientBrush(gp))
                        {
                            pgb.CenterColor = Color.FromArgb(115, c.R, c.G, c.B);
                            pgb.SurroundColors = new Color[] { Color.FromArgb(0, c.R, c.G, c.B) };
                            g.FillPath(pgb, gp);
                        }
                    }
                }
            }

            // Draw monitor bezel + captured thumbnail
            using (GraphicsPath monPath = Theme.CreateRoundedRect(monRect, 6f * scale))
            {
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(22, 26, 35)))
                {
                    g.FillPath(bg, monPath);
                }

                if (snap != null && snap.ThumbBgra != null && _thumbBmp != null)
                {
                    Region oldClip = g.Clip;
                    g.SetClip(monPath, CombineMode.Intersect);
                    g.DrawImage(_thumbBmp, monRect);
                    // Subtle dark scrim so overlay badge remains readable
                    using (SolidBrush scrim = new SolidBrush(Color.FromArgb(65, 10, 12, 18)))
                    {
                        g.FillRectangle(scrim, monRect);
                    }
                    g.Clip = oldClip;
                }

                // Draw detected black-bar active crop area
                if (snap != null)
                {
                    int bLeft = (int)(monW * snap.BlackBarLeftFrac);
                    int bRight = (int)(monW * snap.BlackBarRightFrac);
                    int bTop = (int)(monH * snap.BlackBarTopFrac);
                    int bBottom = (int)(monH * snap.BlackBarBottomFrac);
                    if (bLeft > 2 || bRight > 2 || bTop > 2 || bBottom > 2)
                    {
                        Rectangle activeRect = new Rectangle(
                            mx + bLeft,
                            my + bTop,
                            Math.Max(10, monW - bLeft - bRight),
                            Math.Max(10, monH - bTop - bBottom));
                        using (Pen dash = new Pen(Color.FromArgb(150, 110, 180, 255), 1.2f))
                        {
                            dash.DashStyle = DashStyle.Dash;
                            g.DrawRectangle(dash, activeRect);
                        }
                    }
                }

                using (Pen bezel = new Pen(Color.FromArgb(72, 82, 104), 1.5f))
                {
                    g.DrawPath(bezel, monPath);
                }
            }

            // Pass 2: Crisp LED beads around the monitor
            if (ledPts != null && snap != null)
            {
                float dotR = Math.Max(2.5f, Math.Min(4.2f, (monW / Math.Max(12f, ledCount * 0.45f)))) * scale;
                if (dotR > 4.2f * scale) dotR = 4.2f * scale;
                if (dotR < 2.2f * scale) dotR = 2.2f * scale;

                for (int i = 0; i < ledCount; i++)
                {
                    RgbColor c = snap.DisplayColors[i];
                    Color beadColor = (c.R < 8 && c.G < 8 && c.B < 8)
                        ? Color.FromArgb(38, 44, 58)
                        : Color.FromArgb(255, c.R, c.G, c.B);

                    using (SolidBrush b = new SolidBrush(beadColor))
                    {
                        g.FillEllipse(b, ledPts[i].X - dotR, ledPts[i].Y - dotR, dotR * 2f, dotR * 2f);
                    }

                    if (i == 0 && (ShowStartMarker || snap.IsTestMode))
                    {
                        using (Pen p = new Pen(Color.White, 1.5f))
                        {
                            g.DrawEllipse(p, ledPts[i].X - dotR - 2f, ledPts[i].Y - dotR - 2f, (dotR + 2f) * 2f, (dotR + 2f) * 2f);
                        }
                    }
                }
            }

            // Subtle telemetry pill inside monitor
            string statusLine;
            bool isTestPill = (snap != null && snap.IsTestMode);
            if (snap == null)
            {
                statusLine = Strings.T("正在初始化預覽...", "Initializing preview...");
            }
            else if (snap.IsPausedBySession)
            {
                statusLine = Strings.T("已暫停（螢幕鎖定）", "Paused (Screen Locked)");
            }
            else if (snap.IsTestMode)
            {
                statusLine = snap.ActualFps > 0.1
                    ? string.Format(Strings.T("● 測試模式（四邊校準）  •  {0:F0} FPS", "● TEST MODE (4-Edge)  •  {0:F0} FPS"), snap.ActualFps)
                    : Strings.T("● 測試模式（四邊校準）", "● TEST MODE (4-Edge)");
            }
            else if (snap.ActualFps > 0.1)
            {
                statusLine = string.Format(
                    Strings.T("即時  •  {0:F0} FPS  •  {1:F1} ms", "LIVE  •  {0:F0} FPS  •  {1:F1} ms"),
                    snap.ActualFps, snap.CaptureMs);
            }
            else if (snap.IsConnected)
            {
                statusLine = Strings.T("已連線  •  就緒", "Connected  •  Ready");
            }
            else
            {
                statusLine = Strings.T("未連線  •  僅預覽", "Disconnected  •  Preview Only");
            }

            using (Font f = new Font(Strings.UiFontFamily, 8.5f, FontStyle.Bold))
            {
                Size textSz = TextRenderer.MeasureText(statusLine, f);
                int pillW = Math.Min(monW - 12, textSz.Width + (int)(16 * scale));
                int pillH = textSz.Height + (int)(6 * scale);
                Rectangle pillRect = new Rectangle(
                    mx + (monW - pillW) / 2,
                    my + monH - pillH - (int)(8 * scale),
                    pillW,
                    pillH);
                Color pillBorderColor = isTestPill ? Color.FromArgb(220, 245, 178, 72) : Color.FromArgb(80, 120, 140, 180);
                Color pillTextColor = isTestPill ? Theme.Amber : Theme.TextPrimary;
                using (GraphicsPath pp = Theme.CreateRoundedRect(pillRect, pillH * 0.5f))
                using (SolidBrush pb = new SolidBrush(Color.FromArgb(205, 16, 19, 27)))
                using (Pen ppen = new Pen(pillBorderColor, isTestPill ? 1.4f : 1f))
                {
                    g.FillPath(pb, pp);
                    g.DrawPath(ppen, pp);
                }
                TextRenderer.DrawText(g, statusLine, f, pillRect, pillTextColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }

        private static PointF[] ComputeLedPositions(Rectangle mon, LedSidesLayout sides, LedDirection direction, int ledCount, float outOff)
        {
            PointF[] pts = new PointF[ledCount];
            double hPct = (double)mon.Width / (mon.Width + mon.Height);
            double vPct = 1.0 - hPct;
            int horizLeds = 0;
            int vertLeds = 0;

            if (sides == LedSidesLayout.TwoSidesLeftRight)
            {
                vertLeds = ledCount / 2;
            }
            else if (sides == LedSidesLayout.ThreeSidesLeftTopRight)
            {
                int extra = (int)Math.Round(hPct * ledCount / 2.0) - 1;
                double denom = 2.0 * vPct + hPct;
                horizLeds = (int)Math.Round((hPct * ledCount / 2.0) + extra * hPct / denom);
                vertLeds = (int)Math.Round((vPct * ledCount / 2.0) + extra * vPct / denom);
            }
            else if (sides == LedSidesLayout.FourSides)
            {
                horizLeds = (int)Math.Round(hPct * ledCount / 2.0);
                vertLeds = (int)Math.Round(vPct * ledCount / 2.0);
            }
            else
            {
                horizLeds = ledCount;
            }

            bool cw = (direction == LedDirection.LeftToRightCW);
            int idx = 0;

            if (sides == LedSidesLayout.TwoSidesLeftRight)
            {
                int n1 = ledCount / 2;
                int n3 = ledCount - n1;
                FillVertical(pts, cw ? (mon.Left - outOff) : (mon.Right + outOff), mon.Top, mon.Height, n1, true, ref idx, ledCount);
                FillVertical(pts, cw ? (mon.Right + outOff) : (mon.Left - outOff), mon.Top, mon.Height, n3, false, ref idx, ledCount);
            }
            else if (sides == LedSidesLayout.ThreeSidesLeftTopRight)
            {
                int n1 = Math.Max(1, vertLeds);
                int nTop = Math.Max(1, horizLeds);
                int n3 = Math.Max(0, ledCount - n1 - nTop);
                FillVertical(pts, cw ? (mon.Left - outOff) : (mon.Right + outOff), mon.Top, mon.Height, n1, true, ref idx, ledCount);
                FillHorizontal(pts, mon.Top - outOff, mon.Left, mon.Width, nTop, cw, ref idx, ledCount);
                FillVertical(pts, cw ? (mon.Right + outOff) : (mon.Left - outOff), mon.Top, mon.Height, n3, false, ref idx, ledCount);
            }
            else if (sides == LedSidesLayout.FourSides)
            {
                int n1 = Math.Max(1, vertLeds);
                int nTop = Math.Max(1, horizLeds);
                int n3 = Math.Max(1, vertLeds);
                int nBot = Math.Max(0, ledCount - n1 - nTop - n3);
                FillVertical(pts, cw ? (mon.Left - outOff) : (mon.Right + outOff), mon.Top, mon.Height, n1, true, ref idx, ledCount);
                FillHorizontal(pts, mon.Top - outOff, mon.Left, mon.Width, nTop, cw, ref idx, ledCount);
                FillVertical(pts, cw ? (mon.Right + outOff) : (mon.Left - outOff), mon.Top, mon.Height, n3, false, ref idx, ledCount);
                FillHorizontal(pts, mon.Bottom + outOff, mon.Left, mon.Width, nBot, !cw, ref idx, ledCount);
            }
            else
            {
                FillHorizontal(pts, mon.Bottom + outOff, mon.Left, mon.Width, ledCount, !cw, ref idx, ledCount);
            }

            return pts;
        }

        private static void FillHorizontal(PointF[] pts, float y, int mx, int monW, int count, bool leftToRight, ref int idx, int maxLeds)
        {
            for (int i = 0; i < count && idx < maxLeds; i++)
            {
                float t = (i + 0.5f) / count;
                float x = leftToRight ? (mx + t * monW) : (mx + (1f - t) * monW);
                pts[idx++] = new PointF(x, y);
            }
        }

        private static void FillVertical(PointF[] pts, float x, int my, int monH, int count, bool bottomToTop, ref int idx, int maxLeds)
        {
            for (int i = 0; i < count && idx < maxLeds; i++)
            {
                float t = (i + 0.5f) / count;
                float y = bottomToTop ? (my + (1f - t) * monH) : (my + t * monH);
                pts[idx++] = new PointF(x, y);
            }
        }
    }
}
