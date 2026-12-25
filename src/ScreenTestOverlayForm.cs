using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace OpenStripController
{
    /// <summary>
    /// Borderless fullscreen 4-edge color calibration overlay rendered on the target monitor
    /// so real GDI screen capture can be verified end-to-end against physical LED strip edges.
    /// </summary>
    public sealed class ScreenTestOverlayForm : Form
    {
        private Rectangle _targetBounds;
        private float _dpiScale;
        private AppConfig _config;

        private readonly Action<LedDirection> _onDirectionChanged;
        private readonly Action<int> _onRotationDelta;
        private readonly Action _onRotationReset;
        private readonly Action<LedSidesLayout> _onSidesChanged;

        private RoundedCard _hudCard;
        private Label _lblStatus;
        private Label _lblShiftValue;
        private PillButton _btnCw;
        private PillButton _btnCcw;
        private PillButton[] _sideButtons;

        public ScreenTestOverlayForm(
            Rectangle targetBounds,
            AppConfig currentConfig,
            Action<LedDirection> onDirectionChanged,
            Action<int> onRotationDelta,
            Action onRotationReset,
            Action<LedSidesLayout> onSidesChanged)
        {
            _targetBounds = targetBounds;
            _config = currentConfig.Clone();
            _onDirectionChanged = onDirectionChanged;
            _onRotationDelta = onRotationDelta;
            _onRotationReset = onRotationReset;
            _onSidesChanged = onSidesChanged;
            _dpiScale = Theme.GetSystemDpiScale();

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Black;
            Text = Strings.T("螢幕追光全螢幕測試", "Follow Screen Fullscreen Test");

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            BuildHud();
            Bounds = _targetBounds;
            CenterHud();
            SyncHudState();
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        private Font UiFont(float sizePt, FontStyle style)
        {
            return new Font(Strings.UiFontFamily, sizePt, style);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            SetBounds(_targetBounds.X, _targetBounds.Y, _targetBounds.Width, _targetBounds.Height);
            CenterHud();
            Activate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            CenterHud();
            Invalidate();
        }

        public void SyncConfig(AppConfig cfg, Rectangle monitorBounds)
        {
            _config = cfg.Clone();
            if (_targetBounds != monitorBounds && monitorBounds.Width > 0 && monitorBounds.Height > 0)
            {
                _targetBounds = monitorBounds;
                SetBounds(_targetBounds.X, _targetBounds.Y, _targetBounds.Width, _targetBounds.Height);
                CenterHud();
            }
            SyncHudState();
        }

        private void BuildHud()
        {
            _hudCard = new RoundedCard();
            _hudCard.CornerRadius = S(14);
            _hudCard.FillColor = Color.FromArgb(242, 18, 21, 29);
            _hudCard.BorderColor = Color.FromArgb(88, 102, 134);
            _hudCard.Padding = new Padding(S(20), S(16), S(20), S(16));
            _hudCard.Size = new Size(S(500), S(320));

            // Header title + Exit button
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = S(34);
            header.BackColor = Color.Transparent;

            Label lblTitle = new Label();
            lblTitle.Text = Strings.T("螢幕追光測試 — 四邊色塊校準", "Follow Screen Test — 4-Edge Calibration");
            lblTitle.Font = UiFont(11f, FontStyle.Bold);
            lblTitle.ForeColor = Theme.TextPrimary;
            lblTitle.Dock = DockStyle.Fill;
            lblTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblTitle.UseMnemonic = false;

            PillButton btnExit = new PillButton();
            btnExit.Text = Strings.T("結束測試 (ESC)", "Exit (ESC)");
            btnExit.Font = UiFont(8.5f, FontStyle.Bold);
            btnExit.CornerRadius = S(8);
            btnExit.FillColor = Color.FromArgb(170, 48, 58);
            btnExit.HoverColor = Color.FromArgb(204, 62, 74);
            btnExit.BorderColor = Color.FromArgb(232, 84, 96);
            btnExit.ForeColor = Color.White;
            btnExit.Dock = DockStyle.Right;
            btnExit.Width = S(118);
            btnExit.Click += delegate { Close(); };

            header.Controls.Add(lblTitle);
            header.Controls.Add(btnExit);

            // Live status summary
            _lblStatus = new Label();
            _lblStatus.Font = UiFont(8.5f, FontStyle.Regular);
            _lblStatus.ForeColor = Theme.TextSecondary;
            _lblStatus.Dock = DockStyle.Top;
            _lblStatus.Height = S(22);
            _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            _lblStatus.UseMnemonic = false;

            // 4-edge color legend strip
            TableLayoutPanel legend = new TableLayoutPanel();
            legend.Dock = DockStyle.Top;
            legend.Height = S(36);
            legend.ColumnCount = 4;
            legend.RowCount = 1;
            legend.BackColor = Color.Transparent;
            legend.Margin = new Padding(0, S(4), 0, S(4));
            for (int i = 0; i < 4; i++) legend.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            legend.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            legend.Controls.Add(MakeLegendChip(Strings.T("左：紅", "Left: Red"), Color.FromArgb(255, 48, 48)), 0, 0);
            legend.Controls.Add(MakeLegendChip(Strings.T("上：綠", "Top: Green"), Color.FromArgb(32, 230, 80)), 1, 0);
            legend.Controls.Add(MakeLegendChip(Strings.T("右：藍", "Right: Blue"), Color.FromArgb(64, 136, 255)), 2, 0);
            legend.Controls.Add(MakeLegendChip(Strings.T("下：黃", "Bottom: Yellow"), Color.FromArgb(255, 224, 32)), 3, 0);

            // Calibration quick controls
            TableLayoutPanel ctrlGrid = new TableLayoutPanel();
            ctrlGrid.Dock = DockStyle.Fill;
            ctrlGrid.ColumnCount = 2;
            ctrlGrid.RowCount = 3;
            ctrlGrid.BackColor = Color.Transparent;
            ctrlGrid.Padding = new Padding(0, S(8), 0, S(4));
            ctrlGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(94)));
            ctrlGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            for (int r = 0; r < 3; r++) ctrlGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33f));

            // Row 0: Direction
            ctrlGrid.Controls.Add(MakeHudLabel(Strings.T("燈條方向", "Direction")), 0, 0);
            TableLayoutPanel dirRow = new TableLayoutPanel();
            dirRow.Dock = DockStyle.Fill;
            dirRow.ColumnCount = 2;
            dirRow.RowCount = 1;
            dirRow.Margin = new Padding(0, S(3), 0, S(3));
            dirRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            dirRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            _btnCw = MakeHudButton(Strings.T("順時針 (左 → 右)", "CW (L → R)"));
            _btnCw.Margin = new Padding(0, 0, S(4), 0);
            _btnCw.Click += delegate
            {
                if (_onDirectionChanged != null) _onDirectionChanged(LedDirection.LeftToRightCW);
            };
            _btnCcw = MakeHudButton(Strings.T("逆時針 (右 → 左)", "CCW (R → L)"));
            _btnCcw.Margin = new Padding(S(4), 0, 0, 0);
            _btnCcw.Click += delegate
            {
                if (_onDirectionChanged != null) _onDirectionChanged(LedDirection.RightToLeftCCW);
            };
            dirRow.Controls.Add(_btnCw, 0, 0);
            dirRow.Controls.Add(_btnCcw, 1, 0);
            ctrlGrid.Controls.Add(dirRow, 1, 0);

            // Row 1: Start Shift
            ctrlGrid.Controls.Add(MakeHudLabel(Strings.T("起始偏移", "Start Shift")), 0, 1);
            TableLayoutPanel shiftRow = new TableLayoutPanel();
            shiftRow.Dock = DockStyle.Fill;
            shiftRow.ColumnCount = 6;
            shiftRow.RowCount = 1;
            shiftRow.Margin = new Padding(0, S(3), 0, S(3));
            shiftRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15f));
            shiftRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15f));
            shiftRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            shiftRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15f));
            shiftRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15f));
            shiftRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15f));

            PillButton bM5 = MakeHudButton("-5");
            bM5.Margin = new Padding(0, 0, S(3), 0);
            bM5.Click += delegate { if (_onRotationDelta != null) _onRotationDelta(-5); };

            PillButton bM1 = MakeHudButton("-1");
            bM1.Margin = new Padding(S(2), 0, S(3), 0);
            bM1.Click += delegate { if (_onRotationDelta != null) _onRotationDelta(-1); };

            _lblShiftValue = new Label();
            _lblShiftValue.Font = UiFont(9.5f, FontStyle.Bold);
            _lblShiftValue.ForeColor = Theme.TextPrimary;
            _lblShiftValue.Dock = DockStyle.Fill;
            _lblShiftValue.TextAlign = ContentAlignment.MiddleCenter;
            _lblShiftValue.UseMnemonic = false;

            PillButton bP1 = MakeHudButton("+1");
            bP1.Margin = new Padding(S(3), 0, S(2), 0);
            bP1.Click += delegate { if (_onRotationDelta != null) _onRotationDelta(1); };

            PillButton bP5 = MakeHudButton("+5");
            bP5.Margin = new Padding(S(3), 0, S(2), 0);
            bP5.Click += delegate { if (_onRotationDelta != null) _onRotationDelta(5); };

            PillButton bZero = MakeHudButton("0");
            bZero.Margin = new Padding(S(4), 0, 0, 0);
            bZero.Click += delegate { if (_onRotationReset != null) _onRotationReset(); };

            shiftRow.Controls.Add(bM5, 0, 0);
            shiftRow.Controls.Add(bM1, 1, 0);
            shiftRow.Controls.Add(_lblShiftValue, 2, 0);
            shiftRow.Controls.Add(bP1, 3, 0);
            shiftRow.Controls.Add(bP5, 4, 0);
            shiftRow.Controls.Add(bZero, 5, 0);
            ctrlGrid.Controls.Add(shiftRow, 1, 1);

            // Row 2: Strip Sides
            ctrlGrid.Controls.Add(MakeHudLabel(Strings.T("圍繞邊", "Strip Sides")), 0, 2);
            TableLayoutPanel sidesRow = new TableLayoutPanel();
            sidesRow.Dock = DockStyle.Fill;
            sidesRow.ColumnCount = 4;
            sidesRow.RowCount = 1;
            sidesRow.Margin = new Padding(0, S(3), 0, S(3));
            for (int c = 0; c < 4; c++) sidesRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));

            string[] sideNames = new string[]
            {
                Strings.T("兩邊", "2 Sides"),
                Strings.T("三邊", "3 Sides"),
                Strings.T("四邊", "4 Sides"),
                Strings.T("底部", "Bottom")
            };
            _sideButtons = new PillButton[4];
            for (int i = 0; i < 4; i++)
            {
                int sideIdx = i;
                PillButton sb = MakeHudButton(sideNames[i]);
                sb.Margin = new Padding(i == 0 ? 0 : S(3), 0, i == 3 ? 0 : S(3), 0);
                sb.Click += delegate { if (_onSidesChanged != null) _onSidesChanged((LedSidesLayout)sideIdx); };
                _sideButtons[i] = sb;
                sidesRow.Controls.Add(sb, i, 0);
            }
            ctrlGrid.Controls.Add(sidesRow, 1, 2);

            // Footer shortcut hint
            Label lblHint = new Label();
            lblHint.Text = Strings.T(
                "快捷鍵：ESC 離開  •  ← / → 調整偏移（含 Shift ±5）  •  D 切換方向  •  雙擊背景離開",
                "Shortcuts: ESC Exit  •  ← / → Shift (hold Shift for ±5)  •  D Flip Direction  •  Double-click edge to exit");
            lblHint.Font = UiFont(8f, FontStyle.Regular);
            lblHint.ForeColor = Theme.TextDim;
            lblHint.Dock = DockStyle.Bottom;
            lblHint.Height = S(24);
            lblHint.TextAlign = ContentAlignment.BottomCenter;
            lblHint.UseMnemonic = false;

            _hudCard.Controls.Add(ctrlGrid);
            _hudCard.Controls.Add(lblHint);
            _hudCard.Controls.Add(legend);
            _hudCard.Controls.Add(_lblStatus);
            _hudCard.Controls.Add(header);

            Controls.Add(_hudCard);
        }

        private Control MakeLegendChip(string text, Color dotColor)
        {
            RoundedCard chip = new RoundedCard();
            chip.CornerRadius = S(7);
            chip.FillColor = Theme.SurfaceBg;
            chip.BorderColor = Theme.CardBorder;
            chip.Dock = DockStyle.Fill;
            chip.Margin = new Padding(S(3), S(4), S(3), S(4));

            Panel dot = new Panel();
            dot.Width = S(10);
            dot.Height = S(10);
            dot.BackColor = Color.Transparent;
            dot.Paint += delegate(object s, PaintEventArgs pe)
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush b = new SolidBrush(dotColor))
                {
                    pe.Graphics.FillEllipse(b, 0.5f, 0.5f, dot.Width - 1.5f, dot.Height - 1.5f);
                }
            };

            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = UiFont(8.5f, FontStyle.Bold);
            lbl.ForeColor = Theme.TextPrimary;
            lbl.Dock = DockStyle.Fill;
            lbl.TextAlign = ContentAlignment.MiddleCenter;
            lbl.Padding = new Padding(S(14), 0, 0, 0);
            lbl.UseMnemonic = false;
            lbl.BackColor = Color.Transparent;

            chip.Controls.Add(lbl);
            chip.Controls.Add(dot);
            dot.BringToFront();
            chip.Resize += delegate
            {
                dot.Location = new Point(S(10), Math.Max(0, (chip.Height - dot.Height) / 2));
            };
            return chip;
        }

        private Label MakeHudLabel(string text)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = UiFont(8.8f, FontStyle.Regular);
            lbl.ForeColor = Theme.TextSecondary;
            lbl.Dock = DockStyle.Fill;
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            lbl.UseMnemonic = false;
            return lbl;
        }

        private PillButton MakeHudButton(string text)
        {
            PillButton btn = new PillButton();
            btn.Text = text;
            btn.Font = UiFont(8.5f, FontStyle.Bold);
            btn.CornerRadius = S(7);
            btn.Dock = DockStyle.Fill;
            return btn;
        }

        private void CenterHud()
        {
            if (_hudCard == null) return;
            int maxW = Math.Max(S(360), (int)(ClientSize.Width * 0.56));
            int maxH = Math.Max(S(260), (int)(ClientSize.Height * 0.52));
            int w = Math.Min(S(510), maxW);
            int h = Math.Min(S(318), maxH);
            _hudCard.Size = new Size(w, h);
            _hudCard.Location = new Point(
                Math.Max(0, (ClientSize.Width - w) / 2),
                Math.Max(0, (ClientSize.Height - h) / 2));
        }

        private void SyncHudState()
        {
            if (_config == null) return;

            _btnCw.Selected = (_config.Direction == LedDirection.LeftToRightCW);
            _btnCcw.Selected = (_config.Direction == LedDirection.RightToLeftCCW);
            for (int i = 0; i < _sideButtons.Length; i++)
            {
                _sideButtons[i].Selected = ((int)_config.Sides == i);
            }

            _lblShiftValue.Text = (_config.LedRotation > 0 ? "+" : "") + _config.LedRotation.ToString();

            string sideDesc;
            switch (_config.Sides)
            {
                case LedSidesLayout.TwoSidesLeftRight: sideDesc = Strings.T("兩邊", "2 Sides"); break;
                case LedSidesLayout.ThreeSidesLeftTopRight: sideDesc = Strings.T("三邊", "3 Sides"); break;
                case LedSidesLayout.FourSides: sideDesc = Strings.T("四邊", "4 Sides"); break;
                default: sideDesc = Strings.T("僅底部", "Bottom"); break;
            }
            string dirDesc = _config.Direction == LedDirection.LeftToRightCW
                ? Strings.T("順時針", "CW")
                : Strings.T("逆時針", "CCW");

            _lblStatus.Text = string.Format(
                Strings.T("螢幕 {0} ({1}×{2})  •  {3} LED  •  {4}  •  {5}  •  深度 {6}%",
                          "Display {0} ({1}×{2})  •  {3} LEDs  •  {4}  •  {5}  •  Depth {6}%"),
                _config.MonitorIndex + 1,
                _targetBounds.Width,
                _targetBounds.Height,
                _config.LedCount,
                sideDesc,
                dirDesc,
                _config.CaptureDepthPercent);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.None;

            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w <= 0 || h <= 0) return;

            PointF center = new PointF(w * 0.5f, h * 0.5f);
            PointF tl = new PointF(0, 0);
            PointF tr = new PointF(w, 0);
            PointF br = new PointF(w, h);
            PointF bl = new PointF(0, h);

            // 4 normalized-diagonal edge zones matching FillFourEdgeTestPatternBgra:
            // Left = Red, Top = Green, Right = Blue, Bottom = Yellow
            using (SolidBrush bLeft = new SolidBrush(Color.FromArgb(255, 0, 0)))
            using (SolidBrush bTop = new SolidBrush(Color.FromArgb(0, 255, 0)))
            using (SolidBrush bRight = new SolidBrush(Color.FromArgb(0, 0, 255)))
            using (SolidBrush bBottom = new SolidBrush(Color.FromArgb(255, 255, 0)))
            {
                g.FillPolygon(bLeft, new PointF[] { tl, center, bl });
                g.FillPolygon(bTop, new PointF[] { tl, tr, center });
                g.FillPolygon(bRight, new PointF[] { tr, br, center });
                g.FillPolygon(bBottom, new PointF[] { bl, center, br });
            }

            // Crisp corner diagonal dividers
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen diagPen = new Pen(Color.FromArgb(140, 16, 18, 24), 2f))
            {
                g.DrawLine(diagPen, tl, br);
                g.DrawLine(diagPen, tr, bl);
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys keyCode = keyData & Keys.KeyCode;
            bool shiftHeld = (keyData & Keys.Shift) == Keys.Shift;

            if (keyCode == Keys.Escape)
            {
                Close();
                return true;
            }
            if (keyCode == Keys.Left)
            {
                if (_onRotationDelta != null) _onRotationDelta(shiftHeld ? -5 : -1);
                return true;
            }
            if (keyCode == Keys.Right)
            {
                if (_onRotationDelta != null) _onRotationDelta(shiftHeld ? 5 : 1);
                return true;
            }
            if (keyCode == Keys.D)
            {
                LedDirection next = (_config.Direction == LedDirection.LeftToRightCW)
                    ? LedDirection.RightToLeftCCW
                    : LedDirection.LeftToRightCW;
                if (_onDirectionChanged != null) _onDirectionChanged(next);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
