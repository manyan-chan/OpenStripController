using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace OpenStripController
{
    public sealed class MainForm : Form
    {
        private readonly AppConfig _config;
        private readonly ControllerProtocol _protocol;
        private readonly ScreenAmbientEngine _engine;
        private readonly bool _launchMinimized;

        private float _dpiScale = 1f;
        private bool _loadingUi;
        private bool _allowExit;
        private bool _configDirty;
        private int _activePage;

        private readonly Timer _uiTimer;
        private readonly Timer _saveTimer;
        private NotifyIcon _trayIcon;
        private ToolStripMenuItem _trayPowerItem;
        private Icon _appIcon;

        // Sidebar controls
        private Label _lblConnDot;
        private Label _lblConnTitle;
        private Label _lblConnSub;
        private PillButton _btnReconnect;
        private ToggleSwitch _swPower;
        private Label _lblPowerState;
        private PillButton[] _navButtons;

        // Main right area
        private LedPreviewPanel _previewPanel;
        private Panel _previewContainer;
        private Panel[] _pages;

        // Page 0: Dashboard
        private PillButton _btnDashTestAmbient;
        private PillButton _btnModeAmbient;
        private PillButton _btnModeSolid;
        private PillButton _btnModeEffect;
        private ModernSlider _slQuickBrightness;
        private Label _lblQuickBrightVal;
        private RoundedCard _cardSolidPanel;
        private PillButton _btnPickColor;
        private List<ColorSwatchButton> _swatches = new List<ColorSwatchButton>();
        private RoundedCard _cardEffectsPanel;
        private List<PillButton> _effectButtons = new List<PillButton>();

        // Page 1: Ambient Setup
        private ComboBox _cbMonitor;
        private PillButton[] _sideButtons;
        private PillButton _btnDirCw;
        private PillButton _btnDirCcw;
        private NumericUpDown _numLedCount;
        private NumericUpDown _numRotation;
        private ModernSlider _slDepth;
        private Label _lblDepthVal;
        private ModernSlider _slFps;
        private Label _lblFpsVal;
        private ModernSlider _slSmooth;
        private Label _lblSmoothVal;
        private ToggleSwitch _swBlackBars;
        private ModernSlider _slBlackThresh;
        private Label _lblBlackThreshVal;
        private PillButton _btnTestSynthetic;
        private PillButton _btnTestFullscreen;
        private ScreenTestOverlayForm _testOverlay;

        // Page 2: Color & Tuning
        private ModernSlider _slBrightness;
        private Label _lblBrightVal;
        private ModernSlider _slGamma;
        private Label _lblGammaVal;
        private ModernSlider _slVibrance;
        private Label _lblVibranceVal;
        private ModernSlider _slMinBright;
        private Label _lblMinBrightVal;
        private ModernSlider _slDarkCut;
        private Label _lblDarkCutVal;
        private ModernSlider _slRed;
        private Label _lblRedVal;
        private ModernSlider _slGreen;
        private Label _lblGreenVal;
        private ModernSlider _slBlue;
        private Label _lblBlueVal;
        private PillButton[] _colorOrderButtons;

        // Page 3: Device & System
        private PillButton _btnLangZhTw;
        private PillButton _btnLangEn;
        private ToggleSwitch _swAutoDetect;
        private ComboBox _cbComPort;
        private ToggleSwitch _swStartWithWin;
        private ToggleSwitch _swStartMin;
        private ToggleSwitch _swMinToTray;
        private ToggleSwitch _swOffOnLock;
        private ToggleSwitch _swOffOnExit;

        private static readonly Color[] SolidPresets = new Color[]
        {
            Color.FromArgb(255, 214, 130), // Warm Amber
            Color.FromArgb(255, 244, 224), // Soft White
            Color.FromArgb(255, 255, 255), // Daylight
            Color.FromArgb(255, 76, 56),   // Coral Red
            Color.FromArgb(255, 138, 42),  // Sunset
            Color.FromArgb(46, 212, 136),  // Emerald
            Color.FromArgb(32, 200, 236),  // Cyan
            Color.FromArgb(68, 132, 255),  // Electric Blue
            Color.FromArgb(164, 86, 255),  // Violet
            Color.FromArgb(245, 72, 168)   // Magenta
        };

        private static readonly Color[] EffectAccents = new Color[]
        {
            Color.FromArgb(255, 110, 180), // Rainbow
            Color.FromArgb(40, 175, 255),  // Ocean
            Color.FromArgb(180, 210, 255), // Lightning
            Color.FromArgb(100, 220, 180), // Breathing
            Color.FromArgb(255, 115, 45),  // Flame
            Color.FromArgb(65, 235, 160),  // Aurora
            Color.FromArgb(255, 205, 85),  // Particle
            Color.FromArgb(235, 75, 85),   // Christmas
            Color.FromArgb(175, 105, 255), // Vagaries
            Color.FromArgb(255, 175, 55),  // Summer
            Color.FromArgb(115, 225, 255)  // Arctic
        };

        public MainForm(bool launchMinimized)
        {
            _launchMinimized = launchMinimized;
            _config = AppConfig.Load();
            Strings.Current = _config.Language;
            if (_config.MonitorIndex < 0)
            {
                _config.MonitorIndex = ScreenAmbientEngine.GetPrimaryMonitorIndex();
            }

            _protocol = new ControllerProtocol();
            _engine = new ScreenAmbientEngine(_protocol, _config);

            _dpiScale = Theme.GetSystemDpiScale();
            _appIcon = CreateAppIcon();
            Icon = _appIcon;

            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(S(960), S(700));
            MinimumSize = new Size(S(920), S(700));
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.WindowBg;
            ForeColor = Theme.TextPrimary;

            BuildUi();
            BuildTrayIcon();
            LoadConfigToUi();
            SelectPage(0);

            _uiTimer = new Timer();
            _uiTimer.Interval = 50;
            _uiTimer.Tick += OnUiTimerTick;
            _uiTimer.Start();

            _saveTimer = new Timer();
            _saveTimer.Interval = 450;
            _saveTimer.Tick += OnSaveTimerTick;
            _saveTimer.Start();

            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            _engine.Start();
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        private Font UiFont(float sizePt, FontStyle style)
        {
            return new Font(Strings.UiFontFamily, sizePt, style);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.EnableDarkTitleBar(Handle);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_launchMinimized || _config.StartMinimized)
            {
                Hide();
                ShowInTaskbar = false;
            }
        }

        private void SwitchLanguage(AppLanguage lang)
        {
            if (_config.Language == lang && Strings.Current == lang) return;
            _config.Language = lang;
            Strings.Current = lang;
            _config.Save();

            int keepPage = _activePage;
            CloseTestOverlay();
            SuspendLayout();
            Controls.Clear();
            _swatches.Clear();
            _effectButtons.Clear();
            BuildUi();
            RebuildTrayMenu();
            LoadConfigToUi();
            SelectPage(keepPage);
            ResumeLayout(true);
            PerformLayout();
        }

        private void BuildUi()
        {
            Text = Strings.T("OpenStrip 燈條控制器", "OpenStrip Controller");
            Font = UiFont(9.5f, FontStyle.Regular);

            Panel sidebar = new Panel();
            sidebar.Dock = DockStyle.Left;
            sidebar.Width = S(228);
            sidebar.BackColor = Theme.SidebarBg;
            sidebar.Padding = new Padding(S(14));

            Panel divider = new Panel();
            divider.Dock = DockStyle.Left;
            divider.Width = 1;
            divider.BackColor = Theme.CardBorder;

            Panel mainHost = new Panel();
            mainHost.Dock = DockStyle.Fill;
            mainHost.BackColor = Theme.WindowBg;
            mainHost.Padding = new Padding(S(18), S(16), S(18), S(16));

            BuildSidebar(sidebar);
            BuildMainHost(mainHost);

            Controls.Add(mainHost);
            Controls.Add(divider);
            Controls.Add(sidebar);
        }

        private void BuildSidebar(Panel sidebar)
        {
            Panel brand = new Panel();
            brand.Dock = DockStyle.Top;
            brand.Height = S(58);
            brand.BackColor = Color.Transparent;

            Label lblTitle = new Label();
            lblTitle.Text = "OpenStrip";
            lblTitle.Font = UiFont(14.5f, FontStyle.Bold);
            lblTitle.ForeColor = Theme.TextPrimary;
            lblTitle.AutoSize = true;
            lblTitle.UseMnemonic = false;
            lblTitle.Location = new Point(S(2), S(2));
            brand.Controls.Add(lblTitle);

            Label lblOffline = new Label();
            lblOffline.Text = Strings.T("● 100% 本機離線  •  零網路連線", "● 100% Offline  •  Zero Network");
            lblOffline.Font = UiFont(8f, FontStyle.Regular);
            lblOffline.ForeColor = Theme.Green;
            lblOffline.AutoSize = true;
            lblOffline.UseMnemonic = false;
            lblOffline.Location = new Point(S(3), S(32));
            brand.Controls.Add(lblOffline);

            // Power card
            RoundedCard powerCard = new RoundedCard();
            powerCard.Dock = DockStyle.Top;
            powerCard.Height = S(54);
            powerCard.Padding = new Padding(S(14), S(10), S(12), S(10));

            TableLayoutPanel powerRow = new TableLayoutPanel();
            powerRow.Dock = DockStyle.Fill;
            powerRow.ColumnCount = 2;
            powerRow.RowCount = 1;
            powerRow.BackColor = Color.Transparent;
            powerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            powerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(50)));
            powerRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _lblPowerState = new Label();
            _lblPowerState.Text = Strings.T("燈光開啟", "Lights On");
            _lblPowerState.Font = UiFont(10f, FontStyle.Bold);
            _lblPowerState.ForeColor = Theme.TextPrimary;
            _lblPowerState.Dock = DockStyle.Fill;
            _lblPowerState.TextAlign = ContentAlignment.MiddleLeft;
            powerRow.Controls.Add(_lblPowerState, 0, 0);

            Panel pSwHost = new Panel();
            pSwHost.Dock = DockStyle.Fill;
            pSwHost.BackColor = Color.Transparent;

            _swPower = new ToggleSwitch();
            _swPower.OnColor = Theme.Green;
            _swPower.Size = new Size(S(46), S(24));
            _swPower.CheckedChanged += delegate
            {
                if (_loadingUi) return;
                _config.PowerOn = _swPower.Checked;
                if (!_config.PowerOn)
                {
                    StopAllTestModes();
                }
                UpdatePowerUi();
                PushConfig();
            };
            pSwHost.Controls.Add(_swPower);
            pSwHost.Resize += delegate
            {
                _swPower.Location = new Point(
                    Math.Max(0, pSwHost.Width - _swPower.Width),
                    Math.Max(0, (pSwHost.Height - _swPower.Height) / 2));
            };
            powerRow.Controls.Add(pSwHost, 1, 0);
            powerCard.Controls.Add(powerRow);

            Panel sp1 = MakeSpacer(S(14));

            // Navigation section
            Panel navHost = new Panel();
            navHost.Dock = DockStyle.Top;
            navHost.Height = S(214);
            navHost.BackColor = Color.Transparent;

            string[] navTitles = new string[]
            {
                Strings.T("主控台", "Dashboard"),
                Strings.T("環境光設定", "Ambient Setup"),
                Strings.T("色彩校正", "Color & Tuning"),
                Strings.T("裝置與系統", "Device & System")
            };
            string[] navSubs = new string[]
            {
                Strings.T("模式切換與快速控制", "Mode & quick control"),
                Strings.T("螢幕、燈條方向與黑邊", "Monitor, sides & black bars"),
                Strings.T("亮度、Gamma 與白平衡", "Gamma, vibrance & RGB"),
                Strings.T("連接埠、語言與開機啟動", "COM port, language & boot")
            };
            _navButtons = new PillButton[navTitles.Length];

            for (int i = 0; i < navTitles.Length; i++)
            {
                int pageIdx = i;
                PillButton btn = new PillButton();
                btn.Text = navTitles[i];
                btn.Subtitle = navSubs[i];
                btn.TextAlign = ContentAlignment.MiddleLeft;
                btn.Font = UiFont(9.5f, FontStyle.Bold);
                btn.FillColor = Color.Transparent;
                btn.BorderColor = Color.Transparent;
                btn.HoverColor = Theme.SurfaceBg;
                btn.SelectedFillColor = Color.FromArgb(30, 50, 86);
                btn.SelectedBorderColor = Theme.Accent;
                btn.CornerRadius = S(10);
                btn.Dock = DockStyle.Top;
                btn.Height = S(49);
                btn.Click += delegate { SelectPage(pageIdx); };
                _navButtons[i] = btn;
            }
            for (int i = navTitles.Length - 1; i >= 0; i--)
            {
                navHost.Controls.Add(_navButtons[i]);
                if (i > 0) navHost.Controls.Add(MakeSpacer(S(4)));
            }

            // Bottom connection status card
            RoundedCard connCard = new RoundedCard();
            connCard.Dock = DockStyle.Bottom;
            connCard.Height = S(118);
            connCard.Padding = new Padding(S(12), S(10), S(12), S(12));

            _lblConnDot = new Label();
            _lblConnDot.Text = "●";
            _lblConnDot.Font = UiFont(11f, FontStyle.Bold);
            _lblConnDot.ForeColor = Theme.Amber;
            _lblConnDot.AutoSize = true;
            _lblConnDot.Location = new Point(S(10), S(10));
            connCard.Controls.Add(_lblConnDot);

            _lblConnTitle = new Label();
            _lblConnTitle.Text = Strings.T("連線中...", "Connecting...");
            _lblConnTitle.Font = UiFont(9.5f, FontStyle.Bold);
            _lblConnTitle.ForeColor = Theme.TextPrimary;
            _lblConnTitle.UseMnemonic = false;
            _lblConnTitle.Location = new Point(S(28), S(11));
            _lblConnTitle.Size = new Size(S(160), S(22));
            connCard.Controls.Add(_lblConnTitle);

            _lblConnSub = new Label();
            _lblConnSub.Text = Strings.T("正在搜尋 VID_2E3C...", "Searching VID_2E3C...");
            _lblConnSub.Font = UiFont(8f, FontStyle.Regular);
            _lblConnSub.ForeColor = Theme.TextSecondary;
            _lblConnSub.UseMnemonic = false;
            _lblConnSub.Location = new Point(S(12), S(35));
            _lblConnSub.Size = new Size(S(176), S(34));
            connCard.Controls.Add(_lblConnSub);

            _btnReconnect = new PillButton();
            _btnReconnect.Text = Strings.T("重新連線", "Reconnect");
            _btnReconnect.Font = UiFont(8.5f, FontStyle.Bold);
            _btnReconnect.CornerRadius = S(8);
            _btnReconnect.Height = S(28);
            _btnReconnect.Dock = DockStyle.Bottom;
            _btnReconnect.Click += delegate { _engine.RequestReconnect(); };
            connCard.Controls.Add(_btnReconnect);

            sidebar.Controls.Add(connCard);
            sidebar.Controls.Add(navHost);
            sidebar.Controls.Add(sp1);
            sidebar.Controls.Add(powerCard);
            sidebar.Controls.Add(MakeSpacer(S(8)));
            sidebar.Controls.Add(brand);
        }

        private void BuildMainHost(Panel mainHost)
        {
            _previewContainer = new Panel();
            _previewContainer.Dock = DockStyle.Top;
            _previewContainer.Height = S(172);
            _previewContainer.Padding = new Padding(0, 0, 0, S(12));
            _previewContainer.BackColor = Color.Transparent;

            _previewPanel = new LedPreviewPanel();
            _previewPanel.Dock = DockStyle.Fill;
            _previewContainer.Controls.Add(_previewPanel);

            Panel pageArea = new Panel();
            pageArea.Dock = DockStyle.Fill;
            pageArea.BackColor = Color.Transparent;

            _pages = new Panel[4];
            for (int i = 0; i < 4; i++)
            {
                Panel p = new Panel();
                p.Dock = DockStyle.Fill;
                p.AutoScroll = false;
                p.BackColor = Color.Transparent;
                p.Visible = false;
                _pages[i] = p;
                pageArea.Controls.Add(p);
            }

            BuildDashboardPage(_pages[0]);
            BuildAmbientPage(_pages[1]);
            BuildColorPage(_pages[2]);
            BuildSystemPage(_pages[3]);

            mainHost.Controls.Add(pageArea);
            mainHost.Controls.Add(_previewContainer);
        }

        private void BuildDashboardPage(Panel page)
        {
            RoundedCard modeCard = new RoundedCard();
            modeCard.Dock = DockStyle.Top;
            modeCard.Height = S(104);
            modeCard.Padding = new Padding(S(14), S(10), S(14), S(12));

            Panel modeHeader = new Panel();
            modeHeader.Dock = DockStyle.Top;
            modeHeader.Height = S(26);
            modeHeader.BackColor = Color.Transparent;

            Label lblMode = MakeSectionTitle(Strings.T("運作模式", "Operating Mode"));
            lblMode.Dock = DockStyle.Left;
            lblMode.AutoSize = true;
            modeHeader.Controls.Add(lblMode);

            _btnDashTestAmbient = new PillButton();
            _btnDashTestAmbient.Text = Strings.T("追光測試模式", "Test Screen Sync");
            _btnDashTestAmbient.Font = UiFont(8.2f, FontStyle.Bold);
            _btnDashTestAmbient.CornerRadius = S(7);
            _btnDashTestAmbient.ShowSwatchDot = true;
            _btnDashTestAmbient.SwatchDotColor = Theme.Amber;
            _btnDashTestAmbient.SelectedFillColor = Color.FromArgb(62, 46, 20);
            _btnDashTestAmbient.SelectedBorderColor = Theme.Amber;
            _btnDashTestAmbient.Dock = DockStyle.Right;
            _btnDashTestAmbient.Width = S(138);
            _btnDashTestAmbient.Click += delegate
            {
                if (_engine.IsSyntheticTestActive || (_testOverlay != null && !_testOverlay.IsDisposed))
                {
                    StopAllTestModes();
                }
                else
                {
                    SelectPage(1);
                    SetSyntheticTestMode(true);
                }
            };
            modeHeader.Controls.Add(_btnDashTestAmbient);

            TableLayoutPanel modeGrid = new TableLayoutPanel();
            modeGrid.Dock = DockStyle.Fill;
            modeGrid.ColumnCount = 3;
            modeGrid.RowCount = 1;
            modeGrid.BackColor = Color.Transparent;
            modeGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            modeGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            modeGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
            modeGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _btnModeAmbient = MakeModeTile(
                Strings.T("螢幕追光", "Screen Ambient"),
                Strings.T("即時同步螢幕邊緣色彩", "Live monitor edge sync"),
                Theme.Accent);
            _btnModeAmbient.Margin = new Padding(0, S(4), S(8), 0);
            _btnModeAmbient.Click += delegate { SetMode(ControllerMode.ScreenTracking); };

            _btnModeSolid = MakeModeTile(
                Strings.T("純色背光", "Solid Color"),
                Strings.T("靜態自訂背光色彩", "Static custom backlight"),
                Theme.Amber);
            _btnModeSolid.Margin = new Padding(S(4), S(4), S(4), 0);
            _btnModeSolid.Click += delegate { SetMode(ControllerMode.SolidColor); };

            _btnModeEffect = MakeModeTile(
                Strings.T("內建燈效", "Strip Effects"),
                Strings.T("11 種控制器內建動畫", "11 built-in animations"),
                Theme.Green);
            _btnModeEffect.Margin = new Padding(S(8), S(4), 0, 0);
            _btnModeEffect.Click += delegate { SetMode(ControllerMode.McuEffect); };

            modeGrid.Controls.Add(_btnModeAmbient, 0, 0);
            modeGrid.Controls.Add(_btnModeSolid, 1, 0);
            modeGrid.Controls.Add(_btnModeEffect, 2, 0);

            modeCard.Controls.Add(modeGrid);
            modeCard.Controls.Add(modeHeader);

            RoundedCard brightCard = new RoundedCard();
            brightCard.Dock = DockStyle.Top;
            brightCard.Height = S(62);
            brightCard.Padding = new Padding(S(16), S(14), S(16), S(12));

            TableLayoutPanel brightRow = CreateSliderRow(Strings.T("主亮度", "Master Brightness"), 0, 100, Theme.Accent, out _slQuickBrightness, out _lblQuickBrightVal);
            brightRow.Dock = DockStyle.Fill;
            _slQuickBrightness.ValueChanged += delegate
            {
                if (_loadingUi) return;
                _config.Brightness = _slQuickBrightness.Value;
                _loadingUi = true;
                _slBrightness.Value = _config.Brightness;
                _loadingUi = false;
                UpdateAllValueLabels();
                PushConfig();
            };
            brightCard.Controls.Add(brightRow);

            _cardSolidPanel = new RoundedCard();
            _cardSolidPanel.Dock = DockStyle.Top;
            _cardSolidPanel.Height = S(96);
            _cardSolidPanel.Padding = new Padding(S(16), S(10), S(16), S(10));

            Label lblSolid = MakeSectionTitle(Strings.T("純色與預設色盤", "Solid Color & Presets"));
            lblSolid.Dock = DockStyle.Top;
            lblSolid.Height = S(24);

            FlowLayoutPanel swatchFlow = new FlowLayoutPanel();
            swatchFlow.Dock = DockStyle.Fill;
            swatchFlow.BackColor = Color.Transparent;
            swatchFlow.Padding = new Padding(0, S(8), 0, 0);
            swatchFlow.WrapContents = true;

            _btnPickColor = new PillButton();
            _btnPickColor.Size = new Size(S(112), S(34));
            _btnPickColor.CornerRadius = S(9);
            _btnPickColor.Font = UiFont(9f, FontStyle.Bold);
            _btnPickColor.Margin = new Padding(0, S(2), S(12), S(4));
            _btnPickColor.Click += OnPickSolidColorClick;
            swatchFlow.Controls.Add(_btnPickColor);

            for (int i = 0; i < SolidPresets.Length; i++)
            {
                Color c = SolidPresets[i];
                ColorSwatchButton sw = new ColorSwatchButton(c);
                sw.Size = new Size(S(34), S(34));
                sw.Margin = new Padding(0, S(2), S(6), S(4));
                sw.Click += delegate
                {
                    _config.SolidColor = c;
                    SetMode(ControllerMode.SolidColor);
                    UpdateSolidColorUi();
                };
                _swatches.Add(sw);
                swatchFlow.Controls.Add(sw);
            }

            _cardSolidPanel.Controls.Add(swatchFlow);
            _cardSolidPanel.Controls.Add(lblSolid);

            _cardEffectsPanel = new RoundedCard();
            _cardEffectsPanel.Dock = DockStyle.Top;
            _cardEffectsPanel.Height = S(172);
            _cardEffectsPanel.Padding = new Padding(S(16), S(10), S(16), S(10));

            Label lblEff = MakeSectionTitle(Strings.T("控制器內建燈效", "Built-in Controller Effects"));
            lblEff.Dock = DockStyle.Top;
            lblEff.Height = S(24);

            TableLayoutPanel effGrid = new TableLayoutPanel();
            effGrid.Dock = DockStyle.Fill;
            effGrid.ColumnCount = 4;
            effGrid.RowCount = 3;
            effGrid.BackColor = Color.Transparent;
            effGrid.Padding = new Padding(0, S(6), 0, 0);
            for (int c = 0; c < 4; c++) effGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            for (int r = 0; r < 3; r++) effGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33f));

            for (int i = 0; i < ControllerProtocol.BuiltInEffects.Length; i++)
            {
                McuEffectInfo info = ControllerProtocol.BuiltInEffects[i];
                PillButton eb = new PillButton();
                eb.Text = Strings.GetEffectName(info.ModeIndex);
                eb.Font = UiFont(9f, FontStyle.Bold);
                eb.TextAlign = ContentAlignment.MiddleLeft;
                eb.ShowSwatchDot = true;
                eb.SwatchDotColor = EffectAccents[i % EffectAccents.Length];
                eb.CornerRadius = S(8);
                eb.Dock = DockStyle.Fill;
                eb.Margin = new Padding(S(3));
                eb.Tag = info.ModeIndex;
                eb.Click += delegate
                {
                    _config.McuEffectIndex = info.ModeIndex;
                    SetMode(ControllerMode.McuEffect);
                    UpdateEffectButtonsUi();
                };
                _effectButtons.Add(eb);
                effGrid.Controls.Add(eb, i % 4, i / 4);
            }

            _cardEffectsPanel.Controls.Add(effGrid);
            _cardEffectsPanel.Controls.Add(lblEff);

            page.Controls.Add(_cardEffectsPanel);
            page.Controls.Add(MakeSpacer(S(12)));
            page.Controls.Add(_cardSolidPanel);
            page.Controls.Add(MakeSpacer(S(12)));
            page.Controls.Add(brightCard);
            page.Controls.Add(MakeSpacer(S(12)));
            page.Controls.Add(modeCard);
        }

        private void BuildAmbientPage(Panel page)
        {
            RoundedCard layoutCard = new RoundedCard();
            layoutCard.Dock = DockStyle.Top;
            layoutCard.Height = S(196);
            layoutCard.Padding = new Padding(S(16), S(10), S(16), S(10));

            Label lblLayout = MakeSectionTitle(Strings.T("螢幕與燈條配置", "Monitor & Strip Geometry"));
            lblLayout.Dock = DockStyle.Top;
            lblLayout.Height = S(26);

            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Fill;
            grid.ColumnCount = 4;
            grid.RowCount = 4;
            grid.BackColor = Color.Transparent;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(115)));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(105)));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45f));
            for (int r = 0; r < 4; r++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 25f));

            grid.Controls.Add(MakeRowLabel(Strings.T("擷取螢幕", "Monitor")), 0, 0);
            _cbMonitor = MakeDarkComboBox();
            PopulateMonitors();
            _cbMonitor.SelectedIndexChanged += OnAmbientChanged;
            grid.Controls.Add(_cbMonitor, 1, 0);

            grid.Controls.Add(MakeRowLabel(Strings.T("LED 顆數", "LED Count")), 2, 0);
            _numLedCount = MakeDarkNumeric(1, ControllerProtocol.MaxLedCount);
            _numLedCount.ValueChanged += OnAmbientChanged;
            grid.Controls.Add(_numLedCount, 3, 0);

            grid.Controls.Add(MakeRowLabel(Strings.T("燈條方向", "Direction")), 0, 1);
            TableLayoutPanel dirPanel = new TableLayoutPanel();
            dirPanel.Dock = DockStyle.Fill;
            dirPanel.ColumnCount = 2;
            dirPanel.RowCount = 1;
            dirPanel.Margin = new Padding(0, S(3), S(12), S(3));
            dirPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            dirPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            _btnDirCw = new PillButton();
            _btnDirCw.Text = Strings.T("順時針 (左 → 右)", "CW (L → R)");
            _btnDirCw.Font = UiFont(8.5f, FontStyle.Bold);
            _btnDirCw.CornerRadius = S(7);
            _btnDirCw.Dock = DockStyle.Fill;
            _btnDirCw.Margin = new Padding(0, 0, S(4), 0);
            _btnDirCw.Click += delegate { _config.Direction = LedDirection.LeftToRightCW; UpdateLayoutButtonsUi(); PushConfig(); };

            _btnDirCcw = new PillButton();
            _btnDirCcw.Text = Strings.T("逆時針 (右 → 左)", "CCW (R → L)");
            _btnDirCcw.Font = UiFont(8.5f, FontStyle.Bold);
            _btnDirCcw.CornerRadius = S(7);
            _btnDirCcw.Dock = DockStyle.Fill;
            _btnDirCcw.Margin = new Padding(S(4), 0, 0, 0);
            _btnDirCcw.Click += delegate { _config.Direction = LedDirection.RightToLeftCCW; UpdateLayoutButtonsUi(); PushConfig(); };

            dirPanel.Controls.Add(_btnDirCw, 0, 0);
            dirPanel.Controls.Add(_btnDirCcw, 1, 0);
            grid.Controls.Add(dirPanel, 1, 1);

            grid.Controls.Add(MakeRowLabel(Strings.T("起始偏移", "Start Shift")), 2, 1);
            _numRotation = MakeDarkNumeric(-180, 180);
            _numRotation.ValueChanged += OnAmbientChanged;
            grid.Controls.Add(_numRotation, 3, 1);

            grid.Controls.Add(MakeRowLabel(Strings.T("燈條圍繞邊", "Strip Sides")), 0, 2);
            TableLayoutPanel sidesRow = new TableLayoutPanel();
            sidesRow.Dock = DockStyle.Fill;
            sidesRow.ColumnCount = 4;
            sidesRow.RowCount = 1;
            sidesRow.Margin = new Padding(0, S(4), 0, S(2));
            for (int c = 0; c < 4; c++) sidesRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));

            string[] sideLabels = new string[]
            {
                Strings.T("兩邊 (左右)", "2 Sides (L/R)"),
                Strings.T("三邊 (左上右)", "3 Sides (L/T/R)"),
                Strings.T("四邊 (全圍繞)", "4 Sides (All)"),
                Strings.T("僅底部", "Bottom Only")
            };
            _sideButtons = new PillButton[4];
            for (int i = 0; i < 4; i++)
            {
                int sideIdx = i;
                PillButton sb = new PillButton();
                sb.Text = sideLabels[i];
                sb.Font = UiFont(8.5f, FontStyle.Bold);
                sb.CornerRadius = S(8);
                sb.Dock = DockStyle.Fill;
                sb.Margin = new Padding(i == 0 ? 0 : S(4), 0, i == 3 ? 0 : S(4), 0);
                sb.Click += delegate { _config.Sides = (LedSidesLayout)sideIdx; UpdateLayoutButtonsUi(); PushConfig(); };
                _sideButtons[i] = sb;
                sidesRow.Controls.Add(sb, i, 0);
            }
            grid.Controls.Add(sidesRow, 1, 2);
            grid.SetColumnSpan(sidesRow, 3);

            Label lblHint = new Label();
            lblHint.Text = Strings.T(
                "提示：預覽畫面中的白色圓圈代表第 1 顆 LED。若左右顏色相反或位置偏移，可調整方向或起始偏移。",
                "Tip: The white ring on the live preview marks LED #1. Use Direction or Start Shift if colors are mirrored or offset.");
            lblHint.Font = UiFont(8f, FontStyle.Regular);
            lblHint.ForeColor = Theme.TextSecondary;
            lblHint.Dock = DockStyle.Fill;
            lblHint.TextAlign = ContentAlignment.MiddleLeft;
            lblHint.UseMnemonic = false;
            grid.Controls.Add(lblHint, 0, 3);
            grid.SetColumnSpan(lblHint, 4);

            layoutCard.Controls.Add(grid);
            layoutCard.Controls.Add(lblLayout);

            RoundedCard capCard = new RoundedCard();
            capCard.Dock = DockStyle.Top;
            capCard.Height = S(196);
            capCard.Padding = new Padding(S(16), S(10), S(16), S(10));

            Label lblCap = MakeSectionTitle(Strings.T("擷取平滑度與黑邊偵測", "Capture Smoothness & Black-Bar Detection"));
            lblCap.Dock = DockStyle.Top;
            lblCap.Height = S(26);

            TableLayoutPanel capGrid = new TableLayoutPanel();
            capGrid.Dock = DockStyle.Fill;
            capGrid.ColumnCount = 1;
            capGrid.RowCount = 5;
            capGrid.BackColor = Color.Transparent;
            for (int r = 0; r < 5; r++) capGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 20f));

            TableLayoutPanel rDepth = CreateSliderRow(Strings.T("擷取深度", "Capture Depth"), 3, 45, Theme.Accent, out _slDepth, out _lblDepthVal);
            _slDepth.ValueChanged += OnAmbientChanged;
            TableLayoutPanel rFps = CreateSliderRow(Strings.T("目標更新率", "Target Frame Rate"), 5, 60, Theme.Accent, out _slFps, out _lblFpsVal);
            _slFps.ValueChanged += OnAmbientChanged;
            TableLayoutPanel rSmooth = CreateSliderRow(Strings.T("過渡平滑度", "Temporal Smoothing"), 0, 90, Theme.Accent, out _slSmooth, out _lblSmoothVal);
            _slSmooth.ValueChanged += OnAmbientChanged;
            TableLayoutPanel rBbToggle = CreateToggleRow(Strings.T("自動略過黑邊（電影上下／左右黑邊）", "Auto-Skip Black Bars (Letterbox / Pillarbox)"), out _swBlackBars);
            _swBlackBars.CheckedChanged += OnAmbientChanged;
            TableLayoutPanel rBbSens = CreateSliderRow(Strings.T("黑邊偵測靈敏度", "Black-Bar Sensitivity"), 1, 60, Theme.Accent, out _slBlackThresh, out _lblBlackThreshVal);
            _slBlackThresh.ValueChanged += OnAmbientChanged;

            capGrid.Controls.Add(rDepth, 0, 0);
            capGrid.Controls.Add(rFps, 0, 1);
            capGrid.Controls.Add(rSmooth, 0, 2);
            capGrid.Controls.Add(rBbToggle, 0, 3);
            capGrid.Controls.Add(rBbSens, 0, 4);

            capCard.Controls.Add(capGrid);
            capCard.Controls.Add(lblCap);

            // Follow Screen Test Mode card (4-Edge Color Calibration)
            RoundedCard testCard = new RoundedCard();
            testCard.Dock = DockStyle.Top;
            testCard.Height = S(80);
            testCard.Padding = new Padding(S(16), S(10), S(16), S(10));

            Panel testHeader = new Panel();
            testHeader.Dock = DockStyle.Top;
            testHeader.Height = S(22);
            testHeader.BackColor = Color.Transparent;

            Label lblTest = MakeSectionTitle(Strings.T("螢幕追光測試模式（四邊色塊校準）", "Follow Screen Test Mode (4-Edge Calibration)"));
            lblTest.Dock = DockStyle.Left;
            lblTest.AutoSize = true;
            testHeader.Controls.Add(lblTest);

            Label lblLegend = new Label();
            lblLegend.Text = Strings.T("左 紅  •  上 綠  •  右 藍  •  下 黃", "L Red  •  T Green  •  R Blue  •  B Yellow");
            lblLegend.Font = UiFont(8f, FontStyle.Bold);
            lblLegend.ForeColor = Theme.TextSecondary;
            lblLegend.Dock = DockStyle.Right;
            lblLegend.AutoSize = true;
            lblLegend.TextAlign = ContentAlignment.MiddleRight;
            lblLegend.UseMnemonic = false;
            testHeader.Controls.Add(lblLegend);

            TableLayoutPanel testBtnRow = new TableLayoutPanel();
            testBtnRow.Dock = DockStyle.Fill;
            testBtnRow.ColumnCount = 2;
            testBtnRow.RowCount = 1;
            testBtnRow.BackColor = Color.Transparent;
            testBtnRow.Padding = new Padding(0, S(6), 0, 0);
            testBtnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            testBtnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            testBtnRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _btnTestSynthetic = new PillButton();
            _btnTestSynthetic.Font = UiFont(8.8f, FontStyle.Bold);
            _btnTestSynthetic.CornerRadius = S(8);
            _btnTestSynthetic.ShowSwatchDot = true;
            _btnTestSynthetic.SwatchDotColor = Theme.Amber;
            _btnTestSynthetic.SelectedFillColor = Color.FromArgb(62, 46, 20);
            _btnTestSynthetic.SelectedBorderColor = Theme.Amber;
            _btnTestSynthetic.Dock = DockStyle.Fill;
            _btnTestSynthetic.Margin = new Padding(0, 0, S(6), 0);
            _btnTestSynthetic.Click += delegate { SetSyntheticTestMode(!_engine.IsSyntheticTestActive); };

            _btnTestFullscreen = new PillButton();
            _btnTestFullscreen.Font = UiFont(8.8f, FontStyle.Bold);
            _btnTestFullscreen.CornerRadius = S(8);
            _btnTestFullscreen.ShowSwatchDot = true;
            _btnTestFullscreen.SwatchDotColor = Theme.Accent;
            _btnTestFullscreen.Dock = DockStyle.Fill;
            _btnTestFullscreen.Margin = new Padding(S(6), 0, 0, 0);
            _btnTestFullscreen.Click += delegate { ToggleFullscreenTestOverlay(); };

            testBtnRow.Controls.Add(_btnTestSynthetic, 0, 0);
            testBtnRow.Controls.Add(_btnTestFullscreen, 1, 0);

            testCard.Controls.Add(testBtnRow);
            testCard.Controls.Add(testHeader);

            page.Controls.Add(testCard);
            page.Controls.Add(MakeSpacer(S(10)));
            page.Controls.Add(capCard);
            page.Controls.Add(MakeSpacer(S(10)));
            page.Controls.Add(layoutCard);
        }

        private void BuildColorPage(Panel page)
        {
            RoundedCard toneCard = new RoundedCard();
            toneCard.Dock = DockStyle.Top;
            toneCard.Height = S(214);
            toneCard.Padding = new Padding(S(16), S(12), S(16), S(12));

            Label lblTone = MakeSectionTitle(Strings.T("亮度、對比與飽和度", "Brightness, Contrast & Saturation"));
            lblTone.Dock = DockStyle.Top;
            lblTone.Height = S(26);

            TableLayoutPanel toneGrid = new TableLayoutPanel();
            toneGrid.Dock = DockStyle.Fill;
            toneGrid.ColumnCount = 1;
            toneGrid.RowCount = 5;
            toneGrid.BackColor = Color.Transparent;
            for (int r = 0; r < 5; r++) toneGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 20f));

            TableLayoutPanel rBright = CreateSliderRow(Strings.T("整體亮度", "Brightness"), 0, 100, Theme.Accent, out _slBrightness, out _lblBrightVal);
            _slBrightness.ValueChanged += OnColorChanged;
            TableLayoutPanel rGamma = CreateSliderRow(Strings.T("Gamma 曲線", "Gamma Curve"), 25, 250, Theme.Accent, out _slGamma, out _lblGammaVal);
            _slGamma.ValueChanged += OnColorChanged;
            TableLayoutPanel rVib = CreateSliderRow(Strings.T("色彩鮮豔度", "Color Vibrance"), 0, 200, Theme.Accent, out _slVibrance, out _lblVibranceVal);
            _slVibrance.ValueChanged += OnColorChanged;
            TableLayoutPanel rMin = CreateSliderRow(Strings.T("最低亮度下限", "Min Brightness Floor"), 0, 100, Theme.Accent, out _slMinBright, out _lblMinBrightVal);
            _slMinBright.ValueChanged += OnColorChanged;
            TableLayoutPanel rCut = CreateSliderRow(Strings.T("暗部雜訊裁切", "Dark Noise Cutoff"), 0, 80, Theme.Accent, out _slDarkCut, out _lblDarkCutVal);
            _slDarkCut.ValueChanged += OnColorChanged;

            toneGrid.Controls.Add(rBright, 0, 0);
            toneGrid.Controls.Add(rGamma, 0, 1);
            toneGrid.Controls.Add(rVib, 0, 2);
            toneGrid.Controls.Add(rMin, 0, 3);
            toneGrid.Controls.Add(rCut, 0, 4);

            toneCard.Controls.Add(toneGrid);
            toneCard.Controls.Add(lblTone);

            RoundedCard rgbCard = new RoundedCard();
            rgbCard.Dock = DockStyle.Top;
            rgbCard.Height = S(204);
            rgbCard.Padding = new Padding(S(16), S(12), S(16), S(12));

            Panel rgbHeader = new Panel();
            rgbHeader.Dock = DockStyle.Top;
            rgbHeader.Height = S(28);
            rgbHeader.BackColor = Color.Transparent;

            Label lblRgb = MakeSectionTitle(Strings.T("白平衡與燈條線序", "White Balance & Strip Color Order"));
            lblRgb.Dock = DockStyle.Left;
            lblRgb.AutoSize = true;
            rgbHeader.Controls.Add(lblRgb);

            PillButton btnReset = new PillButton();
            btnReset.Text = Strings.T("重設預設值", "Reset Defaults");
            btnReset.Font = UiFont(8.5f, FontStyle.Bold);
            btnReset.CornerRadius = S(7);
            btnReset.Dock = DockStyle.Right;
            btnReset.Width = S(116);
            btnReset.Click += delegate
            {
                _loadingUi = true;
                _slBrightness.Value = 100;
                _slQuickBrightness.Value = 100;
                _slGamma.Value = 65;
                _slVibrance.Value = 100;
                _slMinBright.Value = 0;
                _slDarkCut.Value = 0;
                _slRed.Value = 100;
                _slGreen.Value = 100;
                _slBlue.Value = 100;
                _config.ColorOrder = ColorChannelOrder.RGB;
                _loadingUi = false;
                UpdateColorOrderButtonsUi();
                OnColorChanged(this, EventArgs.Empty);
            };
            rgbHeader.Controls.Add(btnReset);

            TableLayoutPanel rgbGrid = new TableLayoutPanel();
            rgbGrid.Dock = DockStyle.Fill;
            rgbGrid.ColumnCount = 1;
            rgbGrid.RowCount = 4;
            rgbGrid.BackColor = Color.Transparent;
            for (int r = 0; r < 4; r++) rgbGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25f));

            TableLayoutPanel rRed = CreateSliderRow(Strings.T("紅色增益", "Red Channel"), 0, 100, Color.FromArgb(238, 82, 83), out _slRed, out _lblRedVal);
            _slRed.ValueChanged += OnColorChanged;
            TableLayoutPanel rGreen = CreateSliderRow(Strings.T("綠色增益", "Green Channel"), 0, 100, Color.FromArgb(46, 204, 113), out _slGreen, out _lblGreenVal);
            _slGreen.ValueChanged += OnColorChanged;
            TableLayoutPanel rBlue = CreateSliderRow(Strings.T("藍色增益", "Blue Channel"), 0, 100, Color.FromArgb(68, 148, 255), out _slBlue, out _lblBlueVal);
            _slBlue.ValueChanged += OnColorChanged;

            TableLayoutPanel orderRow = new TableLayoutPanel();
            orderRow.Dock = DockStyle.Fill;
            orderRow.ColumnCount = 7;
            orderRow.RowCount = 1;
            orderRow.BackColor = Color.Transparent;
            orderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(156)));
            for (int c = 0; c < 6; c++) orderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16.66f));

            orderRow.Controls.Add(MakeRowLabel(Strings.T("色彩線序", "Wire Order")), 0, 0);
            string[] orders = new string[] { "RGB", "GBR", "BRG", "RBG", "GRB", "BGR" };
            _colorOrderButtons = new PillButton[6];
            for (int i = 0; i < 6; i++)
            {
                int ordIdx = i;
                PillButton ob = new PillButton();
                ob.Text = orders[i];
                ob.Font = UiFont(8.5f, FontStyle.Bold);
                ob.CornerRadius = S(7);
                ob.Dock = DockStyle.Fill;
                ob.Margin = new Padding(S(3), S(4), S(3), S(4));
                ob.Click += delegate { _config.ColorOrder = (ColorChannelOrder)ordIdx; UpdateColorOrderButtonsUi(); PushConfig(); };
                _colorOrderButtons[i] = ob;
                orderRow.Controls.Add(ob, i + 1, 0);
            }

            rgbGrid.Controls.Add(rRed, 0, 0);
            rgbGrid.Controls.Add(rGreen, 0, 1);
            rgbGrid.Controls.Add(rBlue, 0, 2);
            rgbGrid.Controls.Add(orderRow, 0, 3);

            rgbCard.Controls.Add(rgbGrid);
            rgbCard.Controls.Add(rgbHeader);

            page.Controls.Add(rgbCard);
            page.Controls.Add(MakeSpacer(S(12)));
            page.Controls.Add(toneCard);
        }

        private void BuildSystemPage(Panel page)
        {
            // Card 1: USB Serial Hardware
            RoundedCard usbCard = new RoundedCard();
            usbCard.Dock = DockStyle.Top;
            usbCard.Height = S(142);
            usbCard.Padding = new Padding(S(16), S(12), S(16), S(12));

            Label lblUsb = MakeSectionTitle(Strings.T(
                "USB 序列控制器 (Artery AT32F4xx • VID_2E3C & PID_5740)",
                "USB Serial Controller (Artery AT32F4xx • VID_2E3C & PID_5740)"));
            lblUsb.Dock = DockStyle.Top;
            lblUsb.Height = S(26);

            TableLayoutPanel usbGrid = new TableLayoutPanel();
            usbGrid.Dock = DockStyle.Fill;
            usbGrid.ColumnCount = 1;
            usbGrid.RowCount = 2;
            usbGrid.BackColor = Color.Transparent;
            usbGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 46f));
            usbGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 54f));

            TableLayoutPanel autoRow = CreateToggleRow(
                Strings.T("自動偵測 USB 燈條控制器（建議開啟）", "Auto-detect matching USB controller (recommended)"),
                out _swAutoDetect);
            _swAutoDetect.CheckedChanged += delegate
            {
                if (_loadingUi) return;
                _config.AutoDetectPort = _swAutoDetect.Checked;
                PushConfig();
                _engine.RequestReconnect();
            };

            TableLayoutPanel portRow = new TableLayoutPanel();
            portRow.Dock = DockStyle.Fill;
            portRow.ColumnCount = 3;
            portRow.RowCount = 1;
            portRow.BackColor = Color.Transparent;
            portRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(156)));
            portRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(140)));
            portRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            portRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label lblPort = MakeRowLabel(Strings.T("指定 COM 連接埠", "Preferred COM Port"));
            lblPort.ForeColor = Theme.TextPrimary;
            portRow.Controls.Add(lblPort, 0, 0);

            _cbComPort = MakeDarkComboBox();
            _cbComPort.Margin = new Padding(0, S(10), S(12), S(6));
            RefreshComPorts();
            _cbComPort.SelectedIndexChanged += delegate
            {
                if (_loadingUi || _cbComPort.SelectedItem == null) return;
                _config.ComPort = _cbComPort.SelectedItem.ToString();
                PushConfig();
                _engine.RequestReconnect();
            };
            portRow.Controls.Add(_cbComPort, 1, 0);

            Panel portBtnHost = new Panel();
            portBtnHost.Dock = DockStyle.Fill;
            portBtnHost.BackColor = Color.Transparent;

            PillButton btnRef = new PillButton();
            btnRef.Text = Strings.T("重新整理", "Refresh Ports");
            btnRef.Font = UiFont(8.5f, FontStyle.Bold);
            btnRef.Size = new Size(S(116), S(30));
            btnRef.CornerRadius = S(8);
            btnRef.Click += delegate { RefreshComPorts(); };
            portBtnHost.Controls.Add(btnRef);
            portBtnHost.Resize += delegate
            {
                btnRef.Location = new Point(S(4), Math.Max(0, (portBtnHost.Height - btnRef.Height) / 2));
            };
            portRow.Controls.Add(portBtnHost, 2, 0);

            usbGrid.Controls.Add(autoRow, 0, 0);
            usbGrid.Controls.Add(portRow, 0, 1);

            usbCard.Controls.Add(usbGrid);
            usbCard.Controls.Add(lblUsb);

            // Card 2: Language, Windows Integration & Power Management
            RoundedCard winCard = new RoundedCard();
            winCard.Dock = DockStyle.Top;
            winCard.Height = S(284);
            winCard.Padding = new Padding(S(16), S(12), S(16), S(12));

            Label lblWin = MakeSectionTitle(Strings.T("語言、開機啟動與電源管理", "Language, Windows & Power Management"));
            lblWin.Dock = DockStyle.Top;
            lblWin.Height = S(26);

            TableLayoutPanel winGrid = new TableLayoutPanel();
            winGrid.Dock = DockStyle.Fill;
            winGrid.ColumnCount = 1;
            winGrid.RowCount = 6;
            winGrid.BackColor = Color.Transparent;
            for (int r = 0; r < 6; r++) winGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 16.66f));

            // Row 0: Language switcher
            TableLayoutPanel langRow = new TableLayoutPanel();
            langRow.Dock = DockStyle.Fill;
            langRow.ColumnCount = 3;
            langRow.RowCount = 1;
            langRow.BackColor = Color.Transparent;
            langRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            langRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(104)));
            langRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(104)));
            langRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label lblLang = MakeRowLabel(Strings.T("介面語言", "Interface Language"));
            lblLang.ForeColor = Theme.TextPrimary;
            langRow.Controls.Add(lblLang, 0, 0);

            _btnLangZhTw = new PillButton();
            _btnLangZhTw.Text = "繁體中文";
            _btnLangZhTw.Font = new Font("Microsoft JhengHei UI", 8.5f, FontStyle.Bold);
            _btnLangZhTw.CornerRadius = S(7);
            _btnLangZhTw.Dock = DockStyle.Fill;
            _btnLangZhTw.Margin = new Padding(S(4), S(4), S(4), S(4));
            _btnLangZhTw.Click += delegate { SwitchLanguage(AppLanguage.ZhTw); };
            langRow.Controls.Add(_btnLangZhTw, 1, 0);

            _btnLangEn = new PillButton();
            _btnLangEn.Text = "English";
            _btnLangEn.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            _btnLangEn.CornerRadius = S(7);
            _btnLangEn.Dock = DockStyle.Fill;
            _btnLangEn.Margin = new Padding(S(4), S(4), 0, S(4));
            _btnLangEn.Click += delegate { SwitchLanguage(AppLanguage.En); };
            langRow.Controls.Add(_btnLangEn, 2, 0);

            TableLayoutPanel rWinStart = CreateToggleRow(Strings.T("開機自動啟動（最小化至系統匣）", "Start automatically with Windows (minimized to tray)"), out _swStartWithWin);
            _swStartWithWin.CheckedChanged += delegate
            {
                if (_loadingUi) return;
                StartupHelper.SetStartWithWindows(_swStartWithWin.Checked);
            };
            TableLayoutPanel rStartMin = CreateToggleRow(Strings.T("啟動時最小化至系統匣", "Launch minimized to system tray"), out _swStartMin);
            _swStartMin.CheckedChanged += OnSystemChanged;
            TableLayoutPanel rMinTray = CreateToggleRow(Strings.T("點擊關閉按鈕 (X) 時縮到系統匣而非結束", "Close button (X) minimizes to tray instead of quitting"), out _swMinToTray);
            _swMinToTray.CheckedChanged += OnSystemChanged;
            TableLayoutPanel rOffLock = CreateToggleRow(Strings.T("Windows 鎖定或睡眠時自動關閉燈光", "Turn LEDs off automatically on Windows Lock or Sleep"), out _swOffOnLock);
            _swOffOnLock.CheckedChanged += OnSystemChanged;
            TableLayoutPanel rOffExit = CreateToggleRow(Strings.T("結束程式時自動關閉燈光", "Turn LEDs off cleanly when exiting the app"), out _swOffOnExit);
            _swOffOnExit.CheckedChanged += OnSystemChanged;

            winGrid.Controls.Add(langRow, 0, 0);
            winGrid.Controls.Add(rWinStart, 0, 1);
            winGrid.Controls.Add(rStartMin, 0, 2);
            winGrid.Controls.Add(rMinTray, 0, 3);
            winGrid.Controls.Add(rOffLock, 0, 4);
            winGrid.Controls.Add(rOffExit, 0, 5);

            winCard.Controls.Add(winGrid);
            winCard.Controls.Add(lblWin);

            // Card 3: Security & Offline Guarantee
            RoundedCard secCard = new RoundedCard();
            secCard.Dock = DockStyle.Top;
            secCard.Height = S(98);
            secCard.Padding = new Padding(S(16), S(12), S(16), S(12));
            secCard.FillColor = Color.FromArgb(20, 34, 30);
            secCard.BorderColor = Color.FromArgb(44, 110, 82);

            Label lblSecTitle = new Label();
            lblSecTitle.Text = Strings.T("✓  已驗證 100% 本機離線與開源", "✓  Verified 100% Offline & Open Source");
            lblSecTitle.Font = UiFont(9.5f, FontStyle.Bold);
            lblSecTitle.ForeColor = Theme.Green;
            lblSecTitle.Dock = DockStyle.Top;
            lblSecTitle.Height = S(22);
            lblSecTitle.UseMnemonic = false;

            Label lblSecBody = new Label();
            lblSecBody.Text = Strings.T(
                "零網路函式庫、零遙測追蹤、零廣告、零自動更新。所有設定皆儲存在本機：\r\n" + AppConfig.GetConfigPath(),
                "Zero network libraries, zero telemetry, zero ads, and zero auto-updaters. All settings are stored locally at:\r\n" + AppConfig.GetConfigPath());
            lblSecBody.Font = UiFont(8.5f, FontStyle.Regular);
            lblSecBody.ForeColor = Theme.TextSecondary;
            lblSecBody.Dock = DockStyle.Fill;
            lblSecBody.UseMnemonic = false;

            secCard.Controls.Add(lblSecBody);
            secCard.Controls.Add(lblSecTitle);

            page.Controls.Add(secCard);
            page.Controls.Add(MakeSpacer(S(12)));
            page.Controls.Add(winCard);
            page.Controls.Add(MakeSpacer(S(12)));
            page.Controls.Add(usbCard);
        }

        private void SelectPage(int idx)
        {
            _activePage = idx;
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Visible = (i == idx);
                _navButtons[i].Selected = (i == idx);
            }
            _previewContainer.Visible = (idx != 3);
            _previewPanel.ShowStartMarker = (idx == 1);
        }

        private void SetMode(ControllerMode mode)
        {
            _config.Mode = mode;
            if (mode != ControllerMode.ScreenTracking)
            {
                StopAllTestModes();
            }
            UpdateModeUi();
            PushConfig();
        }

        private void SetSyntheticTestMode(bool active)
        {
            if (active)
            {
                CloseTestOverlay();
                EnsureAmbientTrackingReady();
                _engine.SetSyntheticTestMode(true);
            }
            else
            {
                _engine.SetSyntheticTestMode(false);
            }
            UpdateTestModeUi();
        }

        private void ToggleFullscreenTestOverlay()
        {
            if (_testOverlay != null && !_testOverlay.IsDisposed)
            {
                CloseTestOverlay();
                return;
            }

            _engine.SetSyntheticTestMode(false);
            EnsureAmbientTrackingReady();

            Rectangle bounds = ScreenAmbientEngine.GetMonitorBounds(_config.MonitorIndex);
            _testOverlay = new ScreenTestOverlayForm(
                bounds,
                _config,
                OnOverlayDirectionChanged,
                OnOverlayRotationDelta,
                OnOverlayRotationReset,
                OnOverlaySidesChanged);
            _testOverlay.FormClosed += delegate
            {
                _testOverlay = null;
                UpdateTestModeUi();
            };
            _testOverlay.Show(this);
            UpdateTestModeUi();
        }

        private void EnsureAmbientTrackingReady()
        {
            bool changed = false;
            if (!_config.PowerOn)
            {
                _config.PowerOn = true;
                _loadingUi = true;
                _swPower.Checked = true;
                _loadingUi = false;
                UpdatePowerUi();
                changed = true;
            }
            if (_config.Mode != ControllerMode.ScreenTracking)
            {
                _config.Mode = ControllerMode.ScreenTracking;
                UpdateModeUi();
                changed = true;
            }
            if (changed)
            {
                PushConfig();
            }
        }

        private void CloseTestOverlay()
        {
            if (_testOverlay != null)
            {
                ScreenTestOverlayForm form = _testOverlay;
                _testOverlay = null;
                if (!form.IsDisposed)
                {
                    form.Close();
                }
            }
            UpdateTestModeUi();
        }

        private void StopAllTestModes()
        {
            _engine.SetSyntheticTestMode(false);
            CloseTestOverlay();
            UpdateTestModeUi();
        }

        private void OnOverlayDirectionChanged(LedDirection dir)
        {
            _config.Direction = dir;
            UpdateLayoutButtonsUi();
            PushConfig();
        }

        private void OnOverlayRotationDelta(int delta)
        {
            int next = Math.Max(-180, Math.Min(180, _config.LedRotation + delta));
            _config.LedRotation = next;
            _loadingUi = true;
            _numRotation.Value = next;
            _loadingUi = false;
            PushConfig();
        }

        private void OnOverlayRotationReset()
        {
            _config.LedRotation = 0;
            _loadingUi = true;
            _numRotation.Value = 0;
            _loadingUi = false;
            PushConfig();
        }

        private void OnOverlaySidesChanged(LedSidesLayout sides)
        {
            _config.Sides = sides;
            UpdateLayoutButtonsUi();
            PushConfig();
        }

        private void UpdateTestModeUi()
        {
            bool synthActive = _engine.IsSyntheticTestActive;
            bool overlayActive = (_testOverlay != null && !_testOverlay.IsDisposed);
            bool anyActive = synthActive || overlayActive;

            if (_btnTestSynthetic != null)
            {
                _btnTestSynthetic.Selected = synthActive;
                _btnTestSynthetic.Text = synthActive
                    ? Strings.T("模擬測試進行中（點擊停止）", "Synthetic Test Active (Stop)")
                    : Strings.T("模擬測試（四邊色塊）", "Synthetic Test (4-Edge)");
            }
            if (_btnTestFullscreen != null)
            {
                _btnTestFullscreen.Selected = overlayActive;
                _btnTestFullscreen.Text = overlayActive
                    ? Strings.T("關閉全螢幕測試", "Close Fullscreen Overlay")
                    : Strings.T("全螢幕畫面測試（實際擷取）", "Fullscreen Overlay (Live Capture)");
            }
            if (_btnDashTestAmbient != null)
            {
                _btnDashTestAmbient.Selected = anyActive;
                _btnDashTestAmbient.Text = anyActive
                    ? Strings.T("結束追光測試", "Stop Screen Test")
                    : Strings.T("追光測試模式", "Test Screen Sync");
            }
        }

        private void LoadConfigToUi()
        {
            _loadingUi = true;

            _swPower.Checked = _config.PowerOn;
            UpdatePowerUi();
            UpdateModeUi();
            UpdateSolidColorUi();
            UpdateEffectButtonsUi();

            int monIdx = _config.MonitorIndex;
            if (monIdx < 0 || monIdx >= _cbMonitor.Items.Count) monIdx = 0;
            _cbMonitor.SelectedIndex = monIdx;

            _numLedCount.Value = Math.Max(1, Math.Min(ControllerProtocol.MaxLedCount, _config.LedCount));
            _numRotation.Value = Math.Max(-180, Math.Min(180, _config.LedRotation));
            UpdateLayoutButtonsUi();

            _slDepth.Value = _config.CaptureDepthPercent;
            _slFps.Value = _config.TargetFps;
            _slSmooth.Value = _config.TemporalSmoothing;
            _swBlackBars.Checked = _config.AdjustBlackBars;
            _slBlackThresh.Value = _config.BlackBarThreshold;

            _slQuickBrightness.Value = _config.Brightness;
            _slBrightness.Value = _config.Brightness;
            _slGamma.Value = _config.GammaPercent;
            _slVibrance.Value = _config.VibrancePercent;
            _slMinBright.Value = _config.MinBrightness;
            _slDarkCut.Value = _config.DarkCutoff;
            _slRed.Value = _config.RedGain;
            _slGreen.Value = _config.GreenGain;
            _slBlue.Value = _config.BlueGain;
            UpdateColorOrderButtonsUi();

            _btnLangZhTw.Selected = (_config.Language == AppLanguage.ZhTw);
            _btnLangEn.Selected = (_config.Language == AppLanguage.En);

            _swAutoDetect.Checked = _config.AutoDetectPort;
            int portIdx = _cbComPort.Items.IndexOf(_config.ComPort);
            if (portIdx >= 0) _cbComPort.SelectedIndex = portIdx;

            _swStartWithWin.Checked = StartupHelper.IsStartWithWindowsEnabled();
            _swStartMin.Checked = _config.StartMinimized;
            _swMinToTray.Checked = _config.MinimizeToTray;
            _swOffOnLock.Checked = _config.OffOnLockOrSleep;
            _swOffOnExit.Checked = _config.OffOnExit;

            UpdateAllValueLabels();
            UpdateTestModeUi();
            _loadingUi = false;
        }

        private void OnAmbientChanged(object sender, EventArgs e)
        {
            if (_loadingUi) return;
            _config.MonitorIndex = Math.Max(0, _cbMonitor.SelectedIndex);
            _config.LedCount = (int)_numLedCount.Value;
            _config.LedRotation = (int)_numRotation.Value;
            _config.CaptureDepthPercent = _slDepth.Value;
            _config.TargetFps = _slFps.Value;
            _config.TemporalSmoothing = _slSmooth.Value;
            _config.AdjustBlackBars = _swBlackBars.Checked;
            _config.BlackBarThreshold = _slBlackThresh.Value;
            UpdateAllValueLabels();
            PushConfig();
        }

        private void OnColorChanged(object sender, EventArgs e)
        {
            if (_loadingUi) return;
            _config.Brightness = _slBrightness.Value;
            _loadingUi = true;
            _slQuickBrightness.Value = _config.Brightness;
            _loadingUi = false;

            _config.GammaPercent = _slGamma.Value;
            _config.VibrancePercent = _slVibrance.Value;
            _config.MinBrightness = _slMinBright.Value;
            _config.DarkCutoff = _slDarkCut.Value;
            _config.RedGain = _slRed.Value;
            _config.GreenGain = _slGreen.Value;
            _config.BlueGain = _slBlue.Value;
            UpdateAllValueLabels();
            PushConfig();
        }

        private void OnSystemChanged(object sender, EventArgs e)
        {
            if (_loadingUi) return;
            _config.StartMinimized = _swStartMin.Checked;
            _config.MinimizeToTray = _swMinToTray.Checked;
            _config.OffOnLockOrSleep = _swOffOnLock.Checked;
            _config.OffOnExit = _swOffOnExit.Checked;
            PushConfig();
        }

        private void PushConfig()
        {
            _engine.UpdateConfig(_config);
            _configDirty = true;
            if (_testOverlay != null && !_testOverlay.IsDisposed)
            {
                _testOverlay.SyncConfig(_config, ScreenAmbientEngine.GetMonitorBounds(_config.MonitorIndex));
            }
        }

        private void UpdatePowerUi()
        {
            _lblPowerState.Text = _config.PowerOn ? Strings.T("燈光開啟", "Lights On") : Strings.T("燈光關閉", "Lights Off");
            _lblPowerState.ForeColor = _config.PowerOn ? Theme.TextPrimary : Theme.TextSecondary;
            if (_trayPowerItem != null)
            {
                _trayPowerItem.Text = _config.PowerOn ? Strings.T("關閉燈光", "Turn Lights Off") : Strings.T("開啟燈光", "Turn Lights On");
            }
        }

        private void UpdateModeUi()
        {
            _btnModeAmbient.Selected = (_config.Mode == ControllerMode.ScreenTracking);
            _btnModeSolid.Selected = (_config.Mode == ControllerMode.SolidColor);
            _btnModeEffect.Selected = (_config.Mode == ControllerMode.McuEffect);
            UpdateEffectButtonsUi();
        }

        private void UpdateSolidColorUi()
        {
            _btnPickColor.FillColor = _config.SolidColor;
            _btnPickColor.HoverColor = ControlPaint.Light(_config.SolidColor, 0.1f);
            int luma = (_config.SolidColor.R * 299 + _config.SolidColor.G * 587 + _config.SolidColor.B * 114) / 1000;
            _btnPickColor.ForeColor = luma > 140 ? Color.FromArgb(18, 20, 26) : Color.White;
            _btnPickColor.Text = ColorTranslator.ToHtml(_config.SolidColor);
            _btnPickColor.Invalidate();

            for (int i = 0; i < _swatches.Count; i++)
            {
                _swatches[i].Selected = (_swatches[i].SwatchColor.ToArgb() == _config.SolidColor.ToArgb());
            }
        }

        private void UpdateEffectButtonsUi()
        {
            bool inEffectMode = (_config.Mode == ControllerMode.McuEffect);
            for (int i = 0; i < _effectButtons.Count; i++)
            {
                int m = (int)_effectButtons[i].Tag;
                _effectButtons[i].Selected = (inEffectMode && m == _config.McuEffectIndex);
            }
        }

        private void UpdateLayoutButtonsUi()
        {
            _btnDirCw.Selected = (_config.Direction == LedDirection.LeftToRightCW);
            _btnDirCcw.Selected = (_config.Direction == LedDirection.RightToLeftCCW);
            for (int i = 0; i < _sideButtons.Length; i++)
            {
                _sideButtons[i].Selected = ((int)_config.Sides == i);
            }
        }

        private void UpdateColorOrderButtonsUi()
        {
            for (int i = 0; i < _colorOrderButtons.Length; i++)
            {
                _colorOrderButtons[i].Selected = ((int)_config.ColorOrder == i);
            }
        }

        private void UpdateAllValueLabels()
        {
            _lblQuickBrightVal.Text = _config.Brightness + "%";
            _lblDepthVal.Text = _config.CaptureDepthPercent + "%";
            _lblFpsVal.Text = _config.TargetFps + " FPS";
            _lblSmoothVal.Text = _config.TemporalSmoothing + "%";
            _lblBlackThreshVal.Text = _config.BlackBarThreshold.ToString();

            _lblBrightVal.Text = _config.Brightness + "%";
            _lblGammaVal.Text = string.Format("{0:F2}", _config.GammaPercent / 100.0);
            _lblVibranceVal.Text = _config.VibrancePercent + "%";
            _lblMinBrightVal.Text = _config.MinBrightness.ToString();
            _lblDarkCutVal.Text = _config.DarkCutoff.ToString();
            _lblRedVal.Text = _config.RedGain + "%";
            _lblGreenVal.Text = _config.GreenGain + "%";
            _lblBlueVal.Text = _config.BlueGain + "%";
        }

        private void OnPickSolidColorClick(object sender, EventArgs e)
        {
            using (ColorDialog dlg = new ColorDialog())
            {
                dlg.FullOpen = true;
                dlg.Color = _config.SolidColor;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _config.SolidColor = dlg.Color;
                    SetMode(ControllerMode.SolidColor);
                    UpdateSolidColorUi();
                }
            }
        }

        private void PopulateMonitors()
        {
            _cbMonitor.Items.Clear();
            Screen[] screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                Screen sc = screens[i];
                string tag = sc.Primary ? Strings.T(" (主螢幕)", " (Primary)") : "";
                _cbMonitor.Items.Add(string.Format(
                    Strings.T("螢幕 {0} • {1}×{2}{3}", "Display {0} • {1}×{2}{3}"),
                    i + 1, sc.Bounds.Width, sc.Bounds.Height, tag));
            }
            if (_cbMonitor.Items.Count == 0)
            {
                _cbMonitor.Items.Add(Strings.T("螢幕 1", "Display 1"));
            }
        }

        private void RefreshComPorts()
        {
            bool prev = _loadingUi;
            _loadingUi = true;
            string current = _cbComPort.SelectedItem != null ? _cbComPort.SelectedItem.ToString() : _config.ComPort;
            _cbComPort.Items.Clear();

            List<string> matched = ControllerProtocol.FindMatchingComPorts();
            for (int i = 0; i < matched.Count; i++)
            {
                if (!_cbComPort.Items.Contains(matched[i])) _cbComPort.Items.Add(matched[i]);
            }
            string[] all = ControllerProtocol.GetAllComPorts();
            for (int i = 0; i < all.Length; i++)
            {
                if (!_cbComPort.Items.Contains(all[i])) _cbComPort.Items.Add(all[i]);
            }
            if (!string.IsNullOrEmpty(current) && !_cbComPort.Items.Contains(current))
            {
                _cbComPort.Items.Add(current);
            }
            int idx = _cbComPort.Items.IndexOf(current);
            if (idx >= 0) _cbComPort.SelectedIndex = idx;
            else if (_cbComPort.Items.Count > 0) _cbComPort.SelectedIndex = 0;

            _loadingUi = prev;
        }

        private void BuildTrayIcon()
        {
            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _appIcon;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { RestoreFromTray(); };
            RebuildTrayMenu();
        }

        private void RebuildTrayMenu()
        {
            if (_trayIcon == null) return;
            _trayIcon.Text = Strings.T("OpenStrip 燈條控制器（離線版）", "OpenStrip Controller (Offline)");

            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem openItem = new ToolStripMenuItem(Strings.T("開啟主視窗", "Open OpenStrip"));
            openItem.Click += delegate { RestoreFromTray(); };
            menu.Items.Add(openItem);

            _trayPowerItem = new ToolStripMenuItem(_config.PowerOn ? Strings.T("關閉燈光", "Turn Lights Off") : Strings.T("開啟燈光", "Turn Lights On"));
            _trayPowerItem.Click += delegate { _swPower.Checked = !_swPower.Checked; };
            menu.Items.Add(_trayPowerItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem mAmb = new ToolStripMenuItem(Strings.T("模式：螢幕追光", "Mode: Screen Ambient"));
            mAmb.Click += delegate { SetMode(ControllerMode.ScreenTracking); };
            menu.Items.Add(mAmb);

            ToolStripMenuItem mSol = new ToolStripMenuItem(Strings.T("模式：純色背光", "Mode: Solid Color"));
            mSol.Click += delegate { SetMode(ControllerMode.SolidColor); };
            menu.Items.Add(mSol);

            ToolStripMenuItem mEff = new ToolStripMenuItem(Strings.T("模式：內建燈效", "Mode: Built-in Effect"));
            mEff.Click += delegate { SetMode(ControllerMode.McuEffect); };
            menu.Items.Add(mEff);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem(Strings.T("結束程式", "Exit"));
            exitItem.Click += delegate
            {
                _allowExit = true;
                Close();
            };
            menu.Items.Add(exitItem);

            ContextMenuStrip oldMenu = _trayIcon.ContextMenuStrip;
            _trayIcon.ContextMenuStrip = menu;
            if (oldMenu != null) oldMenu.Dispose();
        }

        private void OnUiTimerTick(object sender, EventArgs e)
        {
            PreviewSnapshot snap = _engine.GetPreviewSnapshot();
            if (Visible && _previewContainer.Visible)
            {
                _previewPanel.SetSnapshot(snap);
            }

            if (snap.IsConnected)
            {
                _lblConnDot.ForeColor = Theme.Green;
                _lblConnTitle.Text = Strings.T("已連線 • ", "Connected • ") + snap.ConnectedPort;
                _lblConnSub.Text = snap.DeviceLabel;
                _lblConnSub.ForeColor = Theme.TextSecondary;
            }
            else
            {
                _lblConnDot.ForeColor = Theme.Red;
                _lblConnTitle.Text = Strings.T("未連線", "Disconnected");
                _lblConnSub.Text = string.IsNullOrEmpty(snap.LastError)
                    ? Strings.T("尋找 USB 燈條控制器中...", "Looking for USB strip...")
                    : snap.LastError;
                _lblConnSub.ForeColor = Theme.Amber;
            }
        }

        private void OnSaveTimerTick(object sender, EventArgs e)
        {
            if (_configDirty)
            {
                _configDirty = false;
                _config.Save();
            }
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock) _engine.SetSessionPaused(true);
            else if (e.Reason == SessionSwitchReason.SessionUnlock) _engine.SetSessionPaused(false);
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend) _engine.SetSessionPaused(true);
            else if (e.Mode == PowerModes.Resume)
            {
                _engine.SetSessionPaused(false);
                _engine.RequestReconnect();
            }
        }

        private void RestoreFromTray()
        {
            Show();
            ShowInTaskbar = true;
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowExit && e.CloseReason == CloseReason.UserClosing && _config.MinimizeToTray)
            {
                e.Cancel = true;
                StopAllTestModes();
                Hide();
                ShowInTaskbar = false;
                return;
            }

            StopAllTestModes();
            _uiTimer.Stop();
            _saveTimer.Stop();
            _config.Save();

            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;

            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }

            _engine.Stop(_config.OffOnExit);
            _protocol.Dispose();

            base.OnFormClosing(e);
        }

        #region Control Factory Helpers

        private Panel MakeSpacer(int height)
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Top;
            p.Height = height;
            p.BackColor = Color.Transparent;
            return p;
        }

        private Label MakeSectionTitle(string text)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = UiFont(9.5f, FontStyle.Bold);
            lbl.ForeColor = Theme.TextPrimary;
            lbl.UseMnemonic = false;
            return lbl;
        }

        private Label MakeRowLabel(string text)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = UiFont(9f, FontStyle.Regular);
            lbl.ForeColor = Theme.TextSecondary;
            lbl.Dock = DockStyle.Fill;
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            lbl.UseMnemonic = false;
            return lbl;
        }

        private PillButton MakeModeTile(string title, string subtitle, Color dotColor)
        {
            PillButton btn = new PillButton();
            btn.Text = title;
            btn.Subtitle = subtitle;
            btn.TextAlign = ContentAlignment.MiddleLeft;
            btn.Font = UiFont(9.5f, FontStyle.Bold);
            btn.ShowSwatchDot = true;
            btn.SwatchDotColor = dotColor;
            btn.CornerRadius = S(10);
            btn.Dock = DockStyle.Fill;
            return btn;
        }

        private ComboBox MakeDarkComboBox()
        {
            ComboBox cb = new ComboBox();
            cb.DropDownStyle = ComboBoxStyle.DropDownList;
            cb.Dock = DockStyle.Fill;
            cb.Margin = new Padding(0, S(5), S(12), S(5));
            cb.BackColor = Theme.SurfaceBg;
            cb.ForeColor = Theme.TextPrimary;
            cb.FlatStyle = FlatStyle.Flat;
            return cb;
        }

        private NumericUpDown MakeDarkNumeric(int min, int max)
        {
            NumericUpDown nud = new NumericUpDown();
            nud.Minimum = min;
            nud.Maximum = max;
            nud.Dock = DockStyle.Fill;
            nud.Margin = new Padding(0, S(5), 0, S(5));
            nud.BackColor = Theme.SurfaceBg;
            nud.ForeColor = Theme.TextPrimary;
            nud.BorderStyle = BorderStyle.FixedSingle;
            return nud;
        }

        private TableLayoutPanel CreateSliderRow(string labelText, int min, int max, Color accent, out ModernSlider slider, out Label valLbl)
        {
            TableLayoutPanel row = new TableLayoutPanel();
            row.Dock = DockStyle.Fill;
            row.ColumnCount = 3;
            row.RowCount = 1;
            row.BackColor = Color.Transparent;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(156)));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(64)));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            row.Controls.Add(MakeRowLabel(labelText), 0, 0);

            slider = new ModernSlider();
            slider.Minimum = min;
            slider.Maximum = max;
            slider.AccentColor = accent;
            slider.Dock = DockStyle.Fill;
            row.Controls.Add(slider, 1, 0);

            valLbl = new Label();
            valLbl.Font = UiFont(9f, FontStyle.Bold);
            valLbl.ForeColor = Theme.TextPrimary;
            valLbl.Dock = DockStyle.Fill;
            valLbl.TextAlign = ContentAlignment.MiddleRight;
            valLbl.UseMnemonic = false;
            row.Controls.Add(valLbl, 2, 0);

            return row;
        }

        private TableLayoutPanel CreateToggleRow(string labelText, out ToggleSwitch toggle)
        {
            TableLayoutPanel row = new TableLayoutPanel();
            row.Dock = DockStyle.Fill;
            row.ColumnCount = 2;
            row.RowCount = 1;
            row.BackColor = Color.Transparent;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(52)));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            Label lbl = MakeRowLabel(labelText);
            lbl.ForeColor = Theme.TextPrimary;
            row.Controls.Add(lbl, 0, 0);

            Panel swHost = new Panel();
            swHost.Dock = DockStyle.Fill;
            swHost.BackColor = Color.Transparent;

            toggle = new ToggleSwitch();
            toggle.Size = new Size(S(44), S(24));
            toggle.Anchor = AnchorStyles.Right;
            toggle.Location = new Point(S(6), S(4));
            swHost.Controls.Add(toggle);

            ToggleSwitch capturedToggle = toggle;
            swHost.Resize += delegate
            {
                capturedToggle.Location = new Point(
                    Math.Max(0, swHost.Width - capturedToggle.Width),
                    Math.Max(0, (swHost.Height - capturedToggle.Height) / 2));
            };

            row.Controls.Add(swHost, 1, 0);
            return row;
        }

        private static Icon CreateAppIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (LinearGradientBrush br = new LinearGradientBrush(
                    new Rectangle(2, 2, 28, 28),
                    Theme.Accent,
                    Theme.Green,
                    45f))
                {
                    g.FillEllipse(br, 2, 2, 28, 28);
                }
                using (SolidBrush inner = new SolidBrush(Theme.WindowBg))
                {
                    g.FillRectangle(inner, 8, 10, 16, 12);
                }
                using (Pen p = new Pen(Color.White, 1.5f))
                {
                    g.DrawRectangle(p, 8, 10, 16, 12);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        #endregion
    }
}
