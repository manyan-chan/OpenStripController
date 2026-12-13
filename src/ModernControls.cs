using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OpenStripController
{
    public static class Theme
    {
        public static readonly Color WindowBg = Color.FromArgb(16, 18, 24);
        public static readonly Color SidebarBg = Color.FromArgb(20, 23, 31);
        public static readonly Color CardBg = Color.FromArgb(26, 30, 40);
        public static readonly Color CardBorder = Color.FromArgb(42, 48, 64);
        public static readonly Color SurfaceBg = Color.FromArgb(34, 39, 52);
        public static readonly Color SurfaceHover = Color.FromArgb(44, 51, 68);
        public static readonly Color TextPrimary = Color.FromArgb(238, 242, 250);
        public static readonly Color TextSecondary = Color.FromArgb(150, 160, 182);
        public static readonly Color TextDim = Color.FromArgb(105, 114, 134);

        public static readonly Color Accent = Color.FromArgb(72, 152, 255);
        public static readonly Color AccentSoft = Color.FromArgb(32, 72, 152, 255);
        public static readonly Color Green = Color.FromArgb(46, 204, 128);
        public static readonly Color Red = Color.FromArgb(232, 84, 96);
        public static readonly Color Amber = Color.FromArgb(245, 178, 72);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        public static float GetSystemDpiScale()
        {
            try
            {
                uint dpi = GetDpiForSystem();
                if (dpi >= 96 && dpi <= 480)
                {
                    return dpi / 96f;
                }
            }
            catch { }

            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    if (g.DpiX >= 96f) return g.DpiX / 96f;
                }
            }
            catch { }

            return 1f;
        }

        public static void EnableDarkTitleBar(IntPtr handle)
        {
            try
            {
                int useDark = 1;
                // Windows 10 20H1+ & Windows 11 (attribute 20), fallback to 19
                if (DwmSetWindowAttribute(handle, 20, ref useDark, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(handle, 19, ref useDark, sizeof(int));
                }
            }
            catch
            {
                // Non-critical on older Windows builds
            }
        }

        public static GraphicsPath CreateRoundedRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    /// <summary>
    /// Rounded dark card container with crisp border.
    /// </summary>
    public sealed class RoundedCard : Panel
    {
        public int CornerRadius { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }

        public RoundedCard()
        {
            DoubleBuffered = true;
            CornerRadius = 12;
            FillColor = Theme.CardBg;
            BorderColor = Theme.CardBorder;
            BackColor = Color.Transparent;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = Theme.CreateRoundedRect(rect, CornerRadius))
            using (SolidBrush fill = new SolidBrush(FillColor))
            using (Pen border = new Pen(BorderColor, 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
        }
    }

    /// <summary>
    /// Modern rounded flat button with hover and selected highlight.
    /// </summary>
    public sealed class PillButton : Control
    {
        private bool _hover;
        private bool _pressed;
        private bool _selected;

        public int CornerRadius { get; set; }
        public Color FillColor { get; set; }
        public Color HoverColor { get; set; }
        public Color SelectedFillColor { get; set; }
        public Color BorderColor { get; set; }
        public Color SelectedBorderColor { get; set; }
        public Color SelectedForeColor { get; set; }
        public ContentAlignment TextAlign { get; set; }
        public string Subtitle { get; set; }
        public Color SwatchDotColor { get; set; }
        public bool ShowSwatchDot { get; set; }

        public bool Selected
        {
            get { return _selected; }
            set
            {
                if (_selected != value)
                {
                    _selected = value;
                    Invalidate();
                }
            }
        }

        public PillButton()
        {
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            CornerRadius = 10;
            FillColor = Theme.SurfaceBg;
            HoverColor = Theme.SurfaceHover;
            SelectedFillColor = Color.FromArgb(36, 62, 108);
            BorderColor = Theme.CardBorder;
            SelectedBorderColor = Theme.Accent;
            ForeColor = Theme.TextPrimary;
            SelectedForeColor = Color.White;
            TextAlign = ContentAlignment.MiddleCenter;
            Subtitle = "";
            SwatchDotColor = Theme.Accent;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            _pressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _pressed = false;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color bg = _selected ? SelectedFillColor : (_hover ? HoverColor : FillColor);
            if (_pressed)
            {
                bg = ControlPaint.Dark(bg, 0.08f);
            }
            Color borderCol = _selected ? SelectedBorderColor : (_hover ? Color.FromArgb(72, 82, 108) : BorderColor);
            Color textCol = _selected ? SelectedForeColor : ForeColor;

            RectangleF r = new RectangleF(1f, 1f, Width - 2.5f, Height - 2.5f);
            using (GraphicsPath path = Theme.CreateRoundedRect(r, CornerRadius))
            using (SolidBrush fill = new SolidBrush(bg))
            using (Pen border = new Pen(borderCol, _selected ? 1.5f : 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }

            float s = Theme.GetSystemDpiScale();
            int leftPad = (int)(12 * s);
            if (ShowSwatchDot)
            {
                float dotSize = Math.Max(8f * s, Height * 0.24f);
                float dy = (Height - dotSize) * 0.5f;
                using (SolidBrush dotBrush = new SolidBrush(SwatchDotColor))
                {
                    g.FillEllipse(dotBrush, leftPad, dy, dotSize, dotSize);
                }
                leftPad += (int)(dotSize + 10 * s);
            }

            if (string.IsNullOrEmpty(Subtitle))
            {
                TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
                if (TextAlign == ContentAlignment.MiddleLeft)
                {
                    flags |= TextFormatFlags.Left;
                    Rectangle tr = new Rectangle(leftPad, 0, Width - leftPad - 10, Height);
                    TextRenderer.DrawText(g, Text, Font, tr, textCol, flags);
                }
                else
                {
                    flags |= TextFormatFlags.HorizontalCenter;
                    Rectangle tr = new Rectangle(8, 0, Width - 16, Height);
                    TextRenderer.DrawText(g, Text, Font, tr, textCol, flags);
                }
            }
            else
            {
                Rectangle titleRect = new Rectangle(leftPad, 6, Width - leftPad - 10, Height / 2);
                Rectangle subRect = new Rectangle(leftPad, Height / 2 + 1, Width - leftPad - 10, Height / 2 - 6);
                TextRenderer.DrawText(g, Text, Font, titleRect, textCol, TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                using (Font subFont = new Font(Font.FontFamily, Math.Max(7.5f, Font.Size - 1.5f), FontStyle.Regular))
                {
                    TextRenderer.DrawText(g, Subtitle, subFont, subRect, _selected ? Color.FromArgb(200, 222, 255) : Theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                }
            }
        }
    }

    /// <summary>
    /// Modern iOS/Win11-style pill toggle switch.
    /// </summary>
    public sealed class ToggleSwitch : Control
    {
        private bool _checked;
        private bool _hover;

        public event EventHandler CheckedChanged;

        public Color OnColor { get; set; }
        public Color OffColor { get; set; }

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked != value)
                {
                    _checked = value;
                    Invalidate();
                    if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
                }
            }
        }

        public ToggleSwitch()
        {
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            OnColor = Theme.Accent;
            OffColor = Color.FromArgb(56, 62, 80);
            Size = new Size(44, 24);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Checked = !Checked;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float h = Height - 2f;
            float w = Width - 2f;
            RectangleF track = new RectangleF(1f, 1f, w, h);
            Color bg = _checked ? OnColor : OffColor;
            if (_hover) bg = ControlPaint.Light(bg, 0.08f);

            using (GraphicsPath path = Theme.CreateRoundedRect(track, h * 0.5f))
            using (SolidBrush fill = new SolidBrush(bg))
            {
                g.FillPath(fill, path);
            }

            float pad = 3f;
            float knob = h - pad * 2f;
            float kx = _checked ? (track.Right - pad - knob) : (track.Left + pad);
            float ky = track.Top + pad;
            using (SolidBrush kb = new SolidBrush(Color.White))
            {
                g.FillEllipse(kb, kx, ky, knob, knob);
            }
        }
    }

    /// <summary>
    /// Smooth modern accent slider replacing the dated Win32 TrackBar.
    /// </summary>
    public sealed class ModernSlider : Control
    {
        private int _min;
        private int _max;
        private int _value;
        private bool _dragging;
        private bool _hover;

        public event EventHandler ValueChanged;

        public Color AccentColor { get; set; }
        public Color TrackColor { get; set; }

        public int Minimum
        {
            get { return _min; }
            set { _min = value; if (_value < _min) _value = _min; Invalidate(); }
        }

        public int Maximum
        {
            get { return _max; }
            set { _max = value; if (_value > _max) _value = _max; Invalidate(); }
        }

        public int Value
        {
            get { return _value; }
            set
            {
                int clamped = Math.Max(_min, Math.Min(_max, value));
                if (_value != clamped)
                {
                    _value = clamped;
                    Invalidate();
                    if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                }
            }
        }

        public ModernSlider()
        {
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            _min = 0;
            _max = 100;
            _value = 50;
            AccentColor = Theme.Accent;
            TrackColor = Color.FromArgb(48, 55, 72);
            Height = 26;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                UpdateValueFromX(e.X);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                UpdateValueFromX(e.X);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
            Invalidate();
        }

        private void UpdateValueFromX(int x)
        {
            float pad = 10f;
            float trackW = Math.Max(1f, Width - pad * 2f);
            float frac = (x - pad) / trackW;
            if (frac < 0f) frac = 0f;
            if (frac > 1f) frac = 1f;
            Value = _min + (int)Math.Round(frac * (_max - _min));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float s = Theme.GetSystemDpiScale();
            float pad = 10f * s;
            float trackH = 5f * s;
            float cy = Height * 0.5f;
            float trackW = Math.Max(4f, Width - pad * 2f);

            RectangleF bgRect = new RectangleF(pad, cy - trackH * 0.5f, trackW, trackH);
            using (GraphicsPath bgPath = Theme.CreateRoundedRect(bgRect, trackH * 0.5f))
            using (SolidBrush bgBrush = new SolidBrush(TrackColor))
            {
                g.FillPath(bgBrush, bgPath);
            }

            float frac = (_max > _min) ? (float)(_value - _min) / (_max - _min) : 0f;
            float fillW = Math.Max(trackH, trackW * frac);
            RectangleF fillRect = new RectangleF(pad, cy - trackH * 0.5f, fillW, trackH);
            using (GraphicsPath fillPath = Theme.CreateRoundedRect(fillRect, trackH * 0.5f))
            using (SolidBrush fillBrush = new SolidBrush(AccentColor))
            {
                g.FillPath(fillBrush, fillPath);
            }

            float thumbR = ((_hover || _dragging) ? 8f : 6.8f) * s;
            float tx = pad + trackW * frac;
            if (_hover || _dragging)
            {
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(60, AccentColor)))
                {
                    g.FillEllipse(halo, tx - thumbR - 3f * s, cy - thumbR - 3f * s, (thumbR + 3f * s) * 2f, (thumbR + 3f * s) * 2f);
                }
            }
            using (SolidBrush tb = new SolidBrush(Color.White))
            using (Pen tp = new Pen(AccentColor, 2f * s))
            {
                g.FillEllipse(tb, tx - thumbR, cy - thumbR, thumbR * 2f, thumbR * 2f);
                g.DrawEllipse(tp, tx - thumbR, cy - thumbR, thumbR * 2f, thumbR * 2f);
            }
        }
    }

    /// <summary>
    /// Clickable circular color swatch button.
    /// </summary>
    public sealed class ColorSwatchButton : Control
    {
        private bool _hover;
        private bool _selected;

        public Color SwatchColor { get; set; }
        public bool Selected
        {
            get { return _selected; }
            set { _selected = value; Invalidate(); }
        }

        public ColorSwatchButton(Color c)
        {
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            SwatchColor = c;
            Size = new Size(30, 30);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float inset = (_hover || _selected) ? 2.5f : 4f;
            RectangleF r = new RectangleF(inset, inset, Width - inset * 2f - 1f, Height - inset * 2f - 1f);
            using (SolidBrush b = new SolidBrush(SwatchColor))
            {
                g.FillEllipse(b, r);
            }
            Color ringColor = _selected ? Color.White : (_hover ? Color.FromArgb(180, 255, 255, 255) : Color.FromArgb(70, 255, 255, 255));
            using (Pen p = new Pen(ringColor, _selected ? 2f : 1f))
            {
                g.DrawEllipse(p, r);
            }
        }
    }
}
