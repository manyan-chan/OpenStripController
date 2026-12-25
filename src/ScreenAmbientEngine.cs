using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace OpenStripController
{
    public sealed class PreviewSnapshot
    {
        public RgbColor[] DisplayColors;
        public int LedCount;
        public LedSidesLayout Sides;
        public LedDirection Direction;
        public int Rotation;
        public float BlackBarTopFrac;
        public float BlackBarBottomFrac;
        public float BlackBarLeftFrac;
        public float BlackBarRightFrac;
        public double ActualFps;
        public double CaptureMs;
        public bool IsConnected;
        public string ConnectedPort;
        public string DeviceLabel;
        public string LastError;
        public bool IsPausedBySession;
        public bool IsTestMode;
        public byte[] ThumbBgra;
        public int ThumbWidth;
        public int ThumbHeight;
    }

    /// <summary>
    /// High-performance, zero-allocation screen ambient sampling and controller driver loop.
    /// </summary>
    public sealed class ScreenAmbientEngine : IDisposable
    {
        #region Win32 GDI Interop

        private const int SRCCOPY = 0x00CC0020;
        private const int CAPTUREBLT = 0x40000000;
        private const int HALFTONE = 4;
        private const int COLORONCOLOR = 3;
        private const uint DIB_RGB_COLORS = 0;

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(
            IntPtr hdc,
            ref BITMAPINFO pbmi,
            uint iUsage,
            out IntPtr ppvBits,
            IntPtr hSection,
            uint dwOffset);

        [DllImport("gdi32.dll")]
        private static extern int SetStretchBltMode(IntPtr hdc, int iStretchMode);

        [DllImport("gdi32.dll")]
        private static extern bool SetBrushOrgEx(IntPtr hdc, int x, int y, IntPtr lppt);

        [DllImport("gdi32.dll")]
        private static extern bool StretchBlt(
            IntPtr hdcDest, int nXOriginDest, int nYOriginDest, int nWidthDest, int nHeightDest,
            IntPtr hdcSrc, int nXOriginSrc, int nYOriginSrc, int nWidthSrc, int nHeightSrc,
            int dwRop);

        #endregion

        private readonly ControllerProtocol _protocol;
        private readonly object _cfgLock = new object();
        private readonly object _previewLock = new object();

        private AppConfig _config;
        private volatile bool _running;
        private volatile bool _pausedBySession;
        private volatile bool _forceReconnect;
        private volatile bool _stateDirty;
        private volatile bool _syntheticTestActive;
        private Thread _workerThread;

        // Reusable DXGI Desktop Duplication + GDI fallback capture resources
        private readonly DxgiScreenCapturer _dxgi = new DxgiScreenCapturer();
        private IntPtr _memDc = IntPtr.Zero;
        private IntPtr _dibBitmap = IntPtr.Zero;
        private IntPtr _oldBitmap = IntPtr.Zero;
        private IntPtr _dibBits = IntPtr.Zero;
        private int _dibWidth;
        private int _dibHeight;
        private int _capWidth;
        private int _capHeight;
        private byte[] _pixelBuf;

        // Smoothing & output buffers
        private readonly double[] _smoothR = new double[ControllerProtocol.MaxLedCount];
        private readonly double[] _smoothG = new double[ControllerProtocol.MaxLedCount];
        private readonly double[] _smoothB = new double[ControllerProtocol.MaxLedCount];
        private bool _hasPrevSmooth;

        private readonly RgbColor[] _rawLeds = new RgbColor[ControllerProtocol.MaxLedCount];
        private readonly RgbColor[] _rotatedLeds = new RgbColor[ControllerProtocol.MaxLedCount];
        private readonly RgbColor[] _displayLeds = new RgbColor[ControllerProtocol.MaxLedCount];
        private readonly RgbColor[] _wireLeds = new RgbColor[ControllerProtocol.MaxLedCount];

        // Smoothed black bar fractions
        private float _bbTop;
        private float _bbBottom;
        private float _bbLeft;
        private float _bbRight;

        private PreviewSnapshot _latestPreview;

        public ScreenAmbientEngine(ControllerProtocol protocol, AppConfig initialConfig)
        {
            _protocol = protocol;
            _config = initialConfig.Clone();
            _latestPreview = new PreviewSnapshot();
            _latestPreview.DisplayColors = new RgbColor[ControllerProtocol.MaxLedCount];
            _latestPreview.LedCount = _config.LedCount;
            _latestPreview.Sides = _config.Sides;
            _latestPreview.Direction = _config.Direction;
            _latestPreview.ConnectedPort = "";
            _latestPreview.DeviceLabel = "Disconnected";
            _latestPreview.LastError = "";
        }

        public void UpdateConfig(AppConfig newConfig)
        {
            lock (_cfgLock)
            {
                _config = newConfig.Clone();
                _stateDirty = true;
            }
        }

        public void RequestReconnect()
        {
            _forceReconnect = true;
            _stateDirty = true;
        }

        public void SetSessionPaused(bool paused)
        {
            _pausedBySession = paused;
            _stateDirty = true;
        }

        public bool IsSyntheticTestActive
        {
            get { return _syntheticTestActive; }
        }

        public void SetSyntheticTestMode(bool active)
        {
            if (_syntheticTestActive != active)
            {
                _syntheticTestActive = active;
                _stateDirty = true;
            }
        }

        public PreviewSnapshot GetPreviewSnapshot()
        {
            lock (_previewLock)
            {
                PreviewSnapshot copy = new PreviewSnapshot();
                copy.LedCount = _latestPreview.LedCount;
                copy.Sides = _latestPreview.Sides;
                copy.Direction = _latestPreview.Direction;
                copy.Rotation = _latestPreview.Rotation;
                copy.BlackBarTopFrac = _latestPreview.BlackBarTopFrac;
                copy.BlackBarBottomFrac = _latestPreview.BlackBarBottomFrac;
                copy.BlackBarLeftFrac = _latestPreview.BlackBarLeftFrac;
                copy.BlackBarRightFrac = _latestPreview.BlackBarRightFrac;
                copy.ActualFps = _latestPreview.ActualFps;
                copy.CaptureMs = _latestPreview.CaptureMs;
                copy.IsConnected = _latestPreview.IsConnected;
                copy.ConnectedPort = _latestPreview.ConnectedPort;
                copy.DeviceLabel = _latestPreview.DeviceLabel;
                copy.LastError = _latestPreview.LastError;
                copy.IsPausedBySession = _latestPreview.IsPausedBySession;
                copy.IsTestMode = _latestPreview.IsTestMode;
                copy.ThumbWidth = _latestPreview.ThumbWidth;
                copy.ThumbHeight = _latestPreview.ThumbHeight;
                if (_latestPreview.ThumbBgra != null)
                {
                    copy.ThumbBgra = new byte[_latestPreview.ThumbBgra.Length];
                    Array.Copy(_latestPreview.ThumbBgra, copy.ThumbBgra, _latestPreview.ThumbBgra.Length);
                }
                copy.DisplayColors = new RgbColor[ControllerProtocol.MaxLedCount];
                Array.Copy(_latestPreview.DisplayColors, copy.DisplayColors, ControllerProtocol.MaxLedCount);
                return copy;
            }
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _forceReconnect = true;
            _stateDirty = true;
            _workerThread = new Thread(WorkerLoop);
            _workerThread.IsBackground = true;
            _workerThread.Name = "OpenStripAmbientWorker";
            _workerThread.Start();
        }

        public void Stop(bool turnOffLeds)
        {
            _running = false;
            if (_workerThread != null && _workerThread.IsAlive)
            {
                _workerThread.Join(1500);
            }
            _protocol.Disconnect(turnOffLeds);
            _dxgi.Dispose();
            ReleaseGdiResources();
        }

        private void WorkerLoop()
        {
            Stopwatch fpsWatch = Stopwatch.StartNew();
            Stopwatch frameWatch = new Stopwatch();
            int framesInWindow = 0;
            double measuredFps = 0.0;
            long lastReconnectTick = 0;
            long lastKeepAliveTick = 0;
            bool ledsCurrentlyOff = false;

            while (_running)
            {
                AppConfig cfg;
                lock (_cfgLock)
                {
                    cfg = _config.Clone();
                }

                long nowTick = Environment.TickCount;

                // Handle connection / auto-reconnect
                if (_forceReconnect || !_protocol.IsConnected)
                {
                    if (_forceReconnect || (nowTick - lastReconnectTick) >= 2000)
                    {
                        _forceReconnect = false;
                        lastReconnectTick = nowTick;
                        bool ok = _protocol.Connect(cfg.ComPort, cfg.BaudRate, cfg.AutoDetectPort);
                        if (ok)
                        {
                            _stateDirty = true;
                            ledsCurrentlyOff = false;
                            lastKeepAliveTick = 0;
                        }
                        PublishPreview(cfg, 0.0, 0.0);
                    }
                }

                bool shouldBeOff = !cfg.PowerOn || (_pausedBySession && cfg.OffOnLockOrSleep);

                if (shouldBeOff)
                {
                    if (!ledsCurrentlyOff || _stateDirty)
                    {
                        _stateDirty = false;
                        if (_protocol.IsConnected)
                        {
                            _protocol.TurnOffLeds();
                        }
                        Array.Clear(_displayLeds, 0, _displayLeds.Length);
                        _hasPrevSmooth = false;
                        ledsCurrentlyOff = true;
                    }
                    PublishPreview(cfg, 0.0, 0.0);
                    Thread.Sleep(100);
                    continue;
                }

                ledsCurrentlyOff = false;

                if (cfg.Mode == ControllerMode.ScreenTracking)
                {
                    frameWatch.Restart();

                    Rectangle bounds = GetMonitorBounds(cfg.MonitorIndex);
                    bool testMode = _syntheticTestActive;
                    bool captured = testMode
                        ? GenerateFourEdgeTestFrame(bounds)
                        : CaptureMonitor(bounds);
                    double capMs = frameWatch.Elapsed.TotalMilliseconds;

                    if (captured)
                    {
                        SampleScreenToLeds(cfg, bounds.Width, bounds.Height);
                        if (_protocol.IsConnected)
                        {
                            _protocol.SendRgbFrame(_wireLeds, cfg.LedCount, (byte)'a');
                        }
                    }

                    framesInWindow++;
                    if (fpsWatch.ElapsedMilliseconds >= 500)
                    {
                        measuredFps = framesInWindow * 1000.0 / fpsWatch.ElapsedMilliseconds;
                        framesInWindow = 0;
                        fpsWatch.Restart();
                    }

                    PublishPreview(cfg, measuredFps, capMs);

                    int targetFrameMs = Math.Max(10, 1000 / Math.Max(5, cfg.TargetFps));
                    int elapsedMs = (int)frameWatch.ElapsedMilliseconds;
                    int sleepMs = targetFrameMs - elapsedMs;
                    if (sleepMs > 0)
                    {
                        Thread.Sleep(sleepMs);
                    }
                }
                else if (cfg.Mode == ControllerMode.SolidColor)
                {
                    _hasPrevSmooth = false;
                    if (_stateDirty || (nowTick - lastKeepAliveTick) >= 1000)
                    {
                        _stateDirty = false;
                        lastKeepAliveTick = nowTick;

                        RgbColor disp = ColorMath.Calibrate(cfg.SolidColor.R, cfg.SolidColor.G, cfg.SolidColor.B, cfg, false);
                        RgbColor wire = ColorMath.Calibrate(cfg.SolidColor.R, cfg.SolidColor.G, cfg.SolidColor.B, cfg, true);

                        for (int i = 0; i < cfg.LedCount; i++)
                        {
                            _displayLeds[i] = disp;
                        }
                        if (_protocol.IsConnected)
                        {
                            _protocol.SendSolidColor(wire, cfg.LedCount);
                        }
                    }
                    PublishPreview(cfg, 0.0, 0.0);
                    Thread.Sleep(50);
                }
                else // ControllerMode.McuEffect
                {
                    _hasPrevSmooth = false;
                    if (_stateDirty || (nowTick - lastKeepAliveTick) >= 1000)
                    {
                        _stateDirty = false;
                        lastKeepAliveTick = nowTick;

                        if (_protocol.IsConnected)
                        {
                            _protocol.SendMcuEffect(cfg.McuEffectIndex);
                        }
                    }
                    UpdateEffectPreviewAnimation(cfg, nowTick);
                    PublishPreview(cfg, 0.0, 0.0);
                    Thread.Sleep(60);
                }
            }
        }

        private void UpdateEffectPreviewAnimation(AppConfig cfg, long tickMs)
        {
            double phase = (tickMs % 4000) / 4000.0;
            int n = Math.Max(1, cfg.LedCount);
            for (int i = 0; i < n; i++)
            {
                double h = (phase + (double)i / n) % 1.0;
                byte r, g, b;
                HuePreviewColor(h, cfg.McuEffectIndex, out r, out g, out b);
                _displayLeds[i] = new RgbColor(r, g, b);
            }
        }

        private static void HuePreviewColor(double t, int effectIndex, out byte r, out byte g, out byte b)
        {
            // Approximate palette tint for preview while hardware MCU runs the effect
            double hue = t;
            if (effectIndex == 3 || effectIndex == 13) hue = 0.50 + 0.14 * Math.Sin(t * Math.PI * 2.0); // Ocean/Arctic
            else if (effectIndex == 6 || effectIndex == 12) hue = 0.02 + 0.09 * (0.5 + 0.5 * Math.Sin(t * Math.PI * 2.0)); // Flame/Summer
            else if (effectIndex == 7) hue = 0.35 + 0.25 * Math.Sin(t * Math.PI * 2.0); // Aurora

            double h6 = (hue - Math.Floor(hue)) * 6.0;
            int sector = (int)Math.Floor(h6);
            double f = h6 - sector;
            double rr = 0, gg = 0, bb = 0;
            switch (sector % 6)
            {
                case 0: rr = 1; gg = f; bb = 0; break;
                case 1: rr = 1 - f; gg = 1; bb = 0; break;
                case 2: rr = 0; gg = 1; bb = f; break;
                case 3: rr = 0; gg = 1 - f; bb = 1; break;
                case 4: rr = f; gg = 0; bb = 1; break;
                default: rr = 1; gg = 0; bb = 1 - f; break;
            }
            r = (byte)(rr * 220);
            g = (byte)(gg * 220);
            b = (byte)(bb * 220);
        }

        public static Rectangle GetMonitorBounds(int monitorIndex)
        {
            Screen[] screens = Screen.AllScreens;
            if (screens == null || screens.Length == 0)
            {
                return new Rectangle(0, 0, 1920, 1080);
            }
            if (monitorIndex >= 0 && monitorIndex < screens.Length)
            {
                return screens[monitorIndex].Bounds;
            }
            return Screen.PrimaryScreen.Bounds;
        }

        public static int GetPrimaryMonitorIndex()
        {
            Screen[] screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                if (screens[i].Primary) return i;
            }
            return 0;
        }

        private bool GenerateFourEdgeTestFrame(Rectangle bounds)
        {
            int bw = bounds.Width > 0 ? bounds.Width : 1920;
            int bh = bounds.Height > 0 ? bounds.Height : 1080;

            int targetW, targetH;
            if (bw >= bh)
            {
                targetW = 240;
                targetH = Math.Max(60, (int)Math.Round(240.0 * bh / bw));
            }
            else
            {
                targetH = 240;
                targetW = Math.Max(60, (int)Math.Round(240.0 * bw / bh));
            }

            int byteLen = targetW * targetH * 4;
            if (_pixelBuf == null || _pixelBuf.Length != byteLen)
            {
                _pixelBuf = new byte[byteLen];
            }
            _capWidth = targetW;
            _capHeight = targetH;

            FillFourEdgeTestPatternBgra(_pixelBuf, targetW, targetH);
            return true;
        }

        /// <summary>
        /// Fills a 32-bit BGRA buffer with the 4-Edge Color Zones test pattern:
        /// Left = Red, Top = Green, Right = Blue, Bottom = Yellow, with a dark framed center card.
        /// </summary>
        public static void FillFourEdgeTestPatternBgra(byte[] bgra, int width, int height)
        {
            int stride = width * 4;
            for (int y = 0; y < height; y++)
            {
                double ny = (y + 0.5) / height;
                double dTop = ny;
                double dBottom = 1.0 - ny;
                int rowOff = y * stride;

                for (int x = 0; x < width; x++)
                {
                    double nx = (x + 0.5) / width;
                    double dLeft = nx;
                    double dRight = 1.0 - nx;

                    byte r, g, b;

                    // Dark framed center area so edge zones are visually unmistakable in preview
                    // while staying well inside typical capture depths.
                    bool inCenter = (nx >= 0.34 && nx <= 0.66 && ny >= 0.34 && ny <= 0.66);
                    if (inCenter)
                    {
                        bool onCenterBorder = (nx < 0.355 || nx > 0.645 || ny < 0.36 || ny > 0.64);
                        if (onCenterBorder)
                        {
                            r = 180; g = 192; b = 214;
                        }
                        else
                        {
                            r = 24; g = 28; b = 38;
                        }
                    }
                    else
                    {
                        double minD = Math.Min(Math.Min(dLeft, dRight), Math.Min(dTop, dBottom));
                        if (minD == dLeft)
                        {
                            // Left = Red
                            r = 255; g = 0; b = 0;
                        }
                        else if (minD == dTop)
                        {
                            // Top = Green
                            r = 0; g = 255; b = 0;
                        }
                        else if (minD == dRight)
                        {
                            // Right = Blue
                            r = 0; g = 0; b = 255;
                        }
                        else
                        {
                            // Bottom = Yellow
                            r = 255; g = 255; b = 0;
                        }
                    }

                    int off = rowOff + x * 4;
                    bgra[off] = b;
                    bgra[off + 1] = g;
                    bgra[off + 2] = r;
                    bgra[off + 3] = 255;
                }
            }
        }

        private bool CaptureMonitor(Rectangle bounds)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return false;

            // Compute compact downsampled size preserving monitor aspect ratio
            int targetW, targetH;
            if (bounds.Width >= bounds.Height)
            {
                targetW = 240;
                targetH = Math.Max(60, (int)Math.Round(240.0 * bounds.Height / bounds.Width));
            }
            else
            {
                targetH = 240;
                targetW = Math.Max(60, (int)Math.Round(240.0 * bounds.Width / bounds.Height));
            }

            // Primary: DXGI Desktop Duplication (captures DirectX / fullscreen / flip-model games cleanly)
            DxgiCaptureStatus dxgiStatus = _dxgi.Capture(bounds, targetW, targetH, ref _pixelBuf);
            if (dxgiStatus == DxgiCaptureStatus.FrameCaptured || dxgiStatus == DxgiCaptureStatus.NoNewFrame)
            {
                int expectedBytes = targetW * targetH * 4;
                if (_pixelBuf != null && _pixelBuf.Length == expectedBytes)
                {
                    _capWidth = targetW;
                    _capHeight = targetH;
                    return true;
                }
            }

            // Fallback: GDI StretchBlt (used if DXGI is unavailable, HDR, rotated, or temporarily lost access)
            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return false;

            try
            {
                EnsureCaptureSurface(screenDc, targetW, targetH);
                if (_memDc == IntPtr.Zero || _dibBits == IntPtr.Zero) return false;

                SetStretchBltMode(_memDc, HALFTONE);
                SetBrushOrgEx(_memDc, 0, 0, IntPtr.Zero);
                bool ok = StretchBlt(
                    _memDc, 0, 0, _capWidth, _capHeight,
                    screenDc, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                    SRCCOPY);

                if (!ok) return false;

                int byteLen = _capWidth * _capHeight * 4;
                if (_pixelBuf == null || _pixelBuf.Length != byteLen)
                {
                    _pixelBuf = new byte[byteLen];
                }
                Marshal.Copy(_dibBits, _pixelBuf, 0, byteLen);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private void EnsureCaptureSurface(IntPtr screenDc, int w, int h)
        {
            if (_memDc != IntPtr.Zero && _dibBitmap != IntPtr.Zero && _dibWidth == w && _dibHeight == h)
            {
                _capWidth = w;
                _capHeight = h;
                return;
            }

            ReleaseGdiResources();

            _memDc = CreateCompatibleDC(screenDc);
            if (_memDc == IntPtr.Zero) return;

            BITMAPINFO bmi = new BITMAPINFO();
            bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.bmiHeader.biWidth = w;
            bmi.bmiHeader.biHeight = -h; // Top-down DIB
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = 0; // BI_RGB

            IntPtr bits;
            _dibBitmap = CreateDIBSection(_memDc, ref bmi, DIB_RGB_COLORS, out bits, IntPtr.Zero, 0);
            if (_dibBitmap == IntPtr.Zero || bits == IntPtr.Zero)
            {
                ReleaseGdiResources();
                return;
            }

            _oldBitmap = SelectObject(_memDc, _dibBitmap);
            _dibBits = bits;
            _dibWidth = w;
            _dibHeight = h;
            _capWidth = w;
            _capHeight = h;
        }

        private void ReleaseGdiResources()
        {
            if (_memDc != IntPtr.Zero && _oldBitmap != IntPtr.Zero)
            {
                SelectObject(_memDc, _oldBitmap);
                _oldBitmap = IntPtr.Zero;
            }
            if (_dibBitmap != IntPtr.Zero)
            {
                DeleteObject(_dibBitmap);
                _dibBitmap = IntPtr.Zero;
            }
            if (_memDc != IntPtr.Zero)
            {
                DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
            }
            _dibBits = IntPtr.Zero;
            _dibWidth = 0;
            _dibHeight = 0;
            _capWidth = 0;
            _capHeight = 0;
        }

        public RgbColor[] SampleTestBuffer(byte[] bgra, int width, int height, AppConfig cfg)
        {
            _capWidth = width;
            _capHeight = height;
            _pixelBuf = bgra;
            _hasPrevSmooth = false;
            _bbTop = 0f;
            _bbBottom = 0f;
            _bbLeft = 0f;
            _bbRight = 0f;
            // Run multiple passes when black bars enabled so EMA converges for deterministic testing
            int passes = cfg.AdjustBlackBars ? 12 : 1;
            for (int p = 0; p < passes; p++)
            {
                SampleScreenToLeds(cfg, width, height);
            }
            RgbColor[] result = new RgbColor[cfg.LedCount];
            Array.Copy(_wireLeds, result, cfg.LedCount);
            return result;
        }

        private void SampleScreenToLeds(AppConfig cfg, int physW, int physH)
        {
            int w = _capWidth;
            int h = _capHeight;
            int ledCount = Math.Max(1, Math.Min(cfg.LedCount, ControllerProtocol.MaxLedCount));

            // 1. Detect black bars (top/bottom letterbox, left/right pillarbox)
            int mTop = 0, mBottom = 0, mLeft = 0, mRight = 0;
            if (cfg.AdjustBlackBars)
            {
                DetectBlackBars(w, h, cfg.BlackBarThreshold, out mTop, out mBottom, out mLeft, out mRight);
            }
            else
            {
                _bbTop = 0f;
                _bbBottom = 0f;
                _bbLeft = 0f;
                _bbRight = 0f;
            }

            // 2. Compute per-side LED counts matching Ansnake's exact algorithm
            double hPct = (double)physW / (physW + physH);
            double vPct = 1.0 - hPct;
            int horizLeds = 0;
            int vertLeds = 0;

            if (cfg.Sides == LedSidesLayout.TwoSidesLeftRight)
            {
                vertLeds = ledCount / 2;
            }
            else if (cfg.Sides == LedSidesLayout.ThreeSidesLeftTopRight)
            {
                int extra = (int)Math.Round(hPct * ledCount / 2.0) - 1;
                double denom = 2.0 * vPct + hPct;
                horizLeds = (int)Math.Round((hPct * ledCount / 2.0) + extra * hPct / denom);
                vertLeds = (int)Math.Round((vPct * ledCount / 2.0) + extra * vPct / denom);
            }
            else if (cfg.Sides == LedSidesLayout.FourSides)
            {
                horizLeds = (int)Math.Round(hPct * ledCount / 2.0);
                vertLeds = (int)Math.Round(vPct * ledCount / 2.0);
            }
            else // BottomOnly
            {
                horizLeds = ledCount;
            }

            // Capture band depth (percentage of min screen dimension)
            int depthX = Math.Max(3, (int)Math.Round(w * (cfg.CaptureDepthPercent / 100.0)));
            int depthY = Math.Max(3, (int)Math.Round(h * (cfg.CaptureDepthPercent / 100.0)));

            bool cw = (cfg.Direction == LedDirection.LeftToRightCW);
            int idx = 0;

            if (cfg.Sides == LedSidesLayout.TwoSidesLeftRight)
            {
                int n1 = ledCount / 2;
                int n3 = ledCount - n1;
                // Side 1: Left (if CW) or Right (if CCW), bottom -> top
                SampleVerticalSide(cw ? mLeft : (w - mRight - depthX), depthX, mTop, h - mBottom, n1, true, ref idx, ledCount);
                // Side 3: Right (if CW) or Left (if CCW), top -> bottom
                SampleVerticalSide(cw ? (w - mRight - depthX) : mLeft, depthX, mTop, h - mBottom, n3, false, ref idx, ledCount);
            }
            else if (cfg.Sides == LedSidesLayout.ThreeSidesLeftTopRight)
            {
                int nSide1 = Math.Max(1, vertLeds);
                int nTop = Math.Max(1, horizLeds);
                int nSide3 = Math.Max(0, ledCount - nSide1 - nTop);

                SampleVerticalSide(cw ? mLeft : (w - mRight - depthX), depthX, mTop, h - mBottom, nSide1, true, ref idx, ledCount);
                SampleHorizontalSide(mTop, depthY, mLeft, w - mRight, nTop, cw, ref idx, ledCount);
                SampleVerticalSide(cw ? (w - mRight - depthX) : mLeft, depthX, mTop, h - mBottom, nSide3, false, ref idx, ledCount);
            }
            else if (cfg.Sides == LedSidesLayout.FourSides)
            {
                int nSide1 = Math.Max(1, vertLeds);
                int nTop = Math.Max(1, horizLeds);
                int nSide3 = Math.Max(1, vertLeds);
                int nBottom = Math.Max(0, ledCount - nSide1 - nTop - nSide3);

                // Side 1: bottom -> top (Left if CW, Right if CCW)
                SampleVerticalSide(cw ? mLeft : (w - mRight - depthX), depthX, mTop, h - mBottom, nSide1, true, ref idx, ledCount);
                // Side 2: Top (Left->Right if CW, Right->Left if CCW)
                SampleHorizontalSide(mTop, depthY, mLeft, w - mRight, nTop, cw, ref idx, ledCount);
                // Side 3: top -> bottom (Right if CW, Left if CCW)
                SampleVerticalSide(cw ? (w - mRight - depthX) : mLeft, depthX, mTop, h - mBottom, nSide3, false, ref idx, ledCount);
                // Side 0: Bottom (Right->Left if CW, Left->Right if CCW)
                SampleHorizontalSide(h - mBottom - depthY, depthY, mLeft, w - mRight, nBottom, !cw, ref idx, ledCount);
            }
            else // BottomOnly
            {
                SampleHorizontalSide(h - mBottom - depthY, depthY, mLeft, w - mRight, ledCount, !cw, ref idx, ledCount);
            }

            // Fill any remainder safely
            while (idx < ledCount)
            {
                _rawLeds[idx++] = new RgbColor(0, 0, 0);
            }

            // 3. Apply optional LED rotation offset
            int rot = cfg.LedRotation % ledCount;
            if (rot < 0) rot += ledCount;
            for (int i = 0; i < ledCount; i++)
            {
                _rotatedLeds[i] = _rawLeds[(i + rot) % ledCount];
            }

            // 4. Apply temporal smoothing (exponential moving average)
            double smoothAlpha = cfg.TemporalSmoothing / 100.0;
            if (!_hasPrevSmooth || smoothAlpha <= 0.001)
            {
                for (int i = 0; i < ledCount; i++)
                {
                    _smoothR[i] = _rotatedLeds[i].R;
                    _smoothG[i] = _rotatedLeds[i].G;
                    _smoothB[i] = _rotatedLeds[i].B;
                }
                _hasPrevSmooth = true;
            }
            else
            {
                double keep = smoothAlpha;
                double take = 1.0 - smoothAlpha;
                for (int i = 0; i < ledCount; i++)
                {
                    _smoothR[i] = _smoothR[i] * keep + _rotatedLeds[i].R * take;
                    _smoothG[i] = _smoothG[i] * keep + _rotatedLeds[i].G * take;
                    _smoothB[i] = _smoothB[i] * keep + _rotatedLeds[i].B * take;
                }
            }

            // 5. Color calibration -> display preview & wire channel order
            for (int i = 0; i < ledCount; i++)
            {
                byte r = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(_smoothR[i])));
                byte g = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(_smoothG[i])));
                byte b = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(_smoothB[i])));

                RgbColor calibrated = ColorMath.Calibrate(r, g, b, cfg, false);
                _displayLeds[i] = calibrated;
                _wireLeds[i] = ColorMath.ApplyOrder(calibrated.R, calibrated.G, calibrated.B, cfg.ColorOrder);
            }
        }

        private void SampleHorizontalSide(int yStart, int depthY, int xMin, int xMax, int count, bool leftToRight, ref int ledIdx, int maxLeds)
        {
            if (count <= 0) return;
            int y0 = Clamp(yStart, 0, _capHeight - 1);
            int y1 = Clamp(yStart + depthY, y0 + 1, _capHeight);
            int span = Math.Max(1, xMax - xMin);

            for (int i = 0; i < count && ledIdx < maxLeds; i++)
            {
                double t0 = (double)i / count;
                double t1 = (double)(i + 1) / count;
                int x0, x1;
                if (leftToRight)
                {
                    x0 = xMin + (int)Math.Floor(t0 * span);
                    x1 = xMin + (int)Math.Ceiling(t1 * span);
                }
                else
                {
                    x1 = xMax - (int)Math.Floor(t0 * span);
                    x0 = xMax - (int)Math.Ceiling(t1 * span);
                }
                _rawLeds[ledIdx++] = AverageRegion(x0, y0, x1, y1);
            }
        }

        private void SampleVerticalSide(int xStart, int depthX, int yMin, int yMax, int count, bool bottomToTop, ref int ledIdx, int maxLeds)
        {
            if (count <= 0) return;
            int x0 = Clamp(xStart, 0, _capWidth - 1);
            int x1 = Clamp(xStart + depthX, x0 + 1, _capWidth);
            int span = Math.Max(1, yMax - yMin);

            for (int i = 0; i < count && ledIdx < maxLeds; i++)
            {
                double t0 = (double)i / count;
                double t1 = (double)(i + 1) / count;
                int y0, y1;
                if (bottomToTop)
                {
                    y1 = yMax - (int)Math.Floor(t0 * span);
                    y0 = yMax - (int)Math.Ceiling(t1 * span);
                }
                else
                {
                    y0 = yMin + (int)Math.Floor(t0 * span);
                    y1 = yMin + (int)Math.Ceiling(t1 * span);
                }
                _rawLeds[ledIdx++] = AverageRegion(x0, y0, x1, y1);
            }
        }

        private RgbColor AverageRegion(int x0, int y0, int x1, int y1)
        {
            x0 = Clamp(x0, 0, _capWidth - 1);
            x1 = Clamp(x1, x0 + 1, _capWidth);
            y0 = Clamp(y0, 0, _capHeight - 1);
            y1 = Clamp(y1, y0 + 1, _capHeight);

            long sumR = 0, sumG = 0, sumB = 0;
            int count = 0;
            int stride = _capWidth * 4;

            for (int y = y0; y < y1; y++)
            {
                int rowOffset = y * stride;
                for (int x = x0; x < x1; x++)
                {
                    int off = rowOffset + x * 4;
                    sumB += _pixelBuf[off];
                    sumG += _pixelBuf[off + 1];
                    sumR += _pixelBuf[off + 2];
                    count++;
                }
            }

            if (count == 0) return new RgbColor(0, 0, 0);
            return new RgbColor((byte)(sumR / count), (byte)(sumG / count), (byte)(sumB / count));
        }

        private void DetectBlackBars(int w, int h, int threshold, out int mTop, out int mBottom, out int mLeft, out int mRight)
        {
            int maxV = (int)(h * 0.34);
            int maxH = (int)(w * 0.34);

            // Check if the center of the screen has visible content (avoid shifting margins on solid-black fadeouts)
            if (!HasCenterContent(w, h, threshold))
            {
                mTop = (int)Math.Round(_bbTop * h);
                mBottom = (int)Math.Round(_bbBottom * h);
                mLeft = (int)Math.Round(_bbLeft * w);
                mRight = (int)Math.Round(_bbRight * w);
                return;
            }

            int prevTop = (int)Math.Round(_bbTop * h);
            int prevBottom = (int)Math.Round(_bbBottom * h);
            int prevLeft = (int)Math.Round(_bbLeft * w);
            int prevRight = (int)Math.Round(_bbRight * w);

            int rawTop = 0;
            for (int y = 0; y < maxV; y++)
            {
                bool insideExisting = y < prevTop;
                if (IsRowBlack(y, w, insideExisting ? (threshold + 4) : threshold, insideExisting ? 7 : 4)) rawTop = y + 1;
                else break;
            }

            int rawBottom = 0;
            for (int y = h - 1; y >= h - maxV; y--)
            {
                bool insideExisting = (h - y) <= prevBottom;
                if (IsRowBlack(y, w, insideExisting ? (threshold + 4) : threshold, insideExisting ? 7 : 4)) rawBottom = h - y;
                else break;
            }

            int rawLeft = 0;
            for (int x = 0; x < maxH; x++)
            {
                bool insideExisting = x < prevLeft;
                if (IsColBlack(x, w, h, insideExisting ? (threshold + 4) : threshold, insideExisting ? 7 : 4)) rawLeft = x + 1;
                else break;
            }

            int rawRight = 0;
            for (int x = w - 1; x >= w - maxH; x--)
            {
                bool insideExisting = (w - x) <= prevRight;
                if (IsColBlack(x, w, h, insideExisting ? (threshold + 4) : threshold, insideExisting ? 7 : 4)) rawRight = w - x;
                else break;
            }

            // Smooth margin adjustments with a 1px deadzone so noise near the threshold doesn't oscillate
            float alpha = 0.18f;
            if (rawTop == 0 || Math.Abs(rawTop - prevTop) > 1)
                _bbTop = _bbTop + ((float)rawTop / h - _bbTop) * alpha;
            if (rawBottom == 0 || Math.Abs(rawBottom - prevBottom) > 1)
                _bbBottom = _bbBottom + ((float)rawBottom / h - _bbBottom) * alpha;
            if (rawLeft == 0 || Math.Abs(rawLeft - prevLeft) > 1)
                _bbLeft = _bbLeft + ((float)rawLeft / w - _bbLeft) * alpha;
            if (rawRight == 0 || Math.Abs(rawRight - prevRight) > 1)
                _bbRight = _bbRight + ((float)rawRight / w - _bbRight) * alpha;

            mTop = Clamp((int)Math.Round(_bbTop * h), 0, maxV);
            mBottom = Clamp((int)Math.Round(_bbBottom * h), 0, maxV);
            mLeft = Clamp((int)Math.Round(_bbLeft * w), 0, maxH);
            mRight = Clamp((int)Math.Round(_bbRight * w), 0, maxH);
        }

        private bool HasCenterContent(int w, int h, int threshold)
        {
            int stride = w * 4;
            int xStart = w / 4;
            int xEnd = (w * 3) / 4;
            int yStart = h / 4;
            int yEnd = (h * 3) / 4;
            int lit = 0;
            for (int y = yStart; y < yEnd; y += 6)
            {
                int rowOff = y * stride;
                for (int x = xStart; x < xEnd; x += 6)
                {
                    int off = rowOff + x * 4;
                    int maxCh = Math.Max(_pixelBuf[off], Math.Max(_pixelBuf[off + 1], _pixelBuf[off + 2]));
                    if (maxCh > threshold)
                    {
                        lit++;
                        if (lit >= 6) return true;
                    }
                }
            }
            return false;
        }

        private bool IsRowBlack(int y, int w, int threshold, int maxNonBlackPct)
        {
            int stride = w * 4;
            int rowOff = y * stride;
            int x0 = w / 10;
            int x1 = w - x0;
            int nonBlack = 0;
            int total = 0;
            for (int x = x0; x < x1; x += 2)
            {
                int off = rowOff + x * 4;
                int maxCh = Math.Max(_pixelBuf[off], Math.Max(_pixelBuf[off + 1], _pixelBuf[off + 2]));
                if (maxCh > threshold) nonBlack++;
                total++;
            }
            return total > 0 && (nonBlack * 100 / total) <= maxNonBlackPct;
        }

        private bool IsColBlack(int x, int w, int h, int threshold, int maxNonBlackPct)
        {
            int stride = w * 4;
            int y0 = h / 10;
            int y1 = h - y0;
            int nonBlack = 0;
            int total = 0;
            for (int y = y0; y < y1; y += 2)
            {
                int off = y * stride + x * 4;
                int maxCh = Math.Max(_pixelBuf[off], Math.Max(_pixelBuf[off + 1], _pixelBuf[off + 2]));
                if (maxCh > threshold) nonBlack++;
                total++;
            }
            return total > 0 && (nonBlack * 100 / total) <= maxNonBlackPct;
        }

        private void PublishPreview(AppConfig cfg, double fps, double capMs)
        {
            lock (_previewLock)
            {
                _latestPreview.LedCount = cfg.LedCount;
                _latestPreview.Sides = cfg.Sides;
                _latestPreview.Direction = cfg.Direction;
                _latestPreview.Rotation = cfg.LedRotation;
                _latestPreview.BlackBarTopFrac = _bbTop;
                _latestPreview.BlackBarBottomFrac = _bbBottom;
                _latestPreview.BlackBarLeftFrac = _bbLeft;
                _latestPreview.BlackBarRightFrac = _bbRight;
                _latestPreview.ActualFps = fps;
                _latestPreview.CaptureMs = capMs;
                _latestPreview.IsConnected = _protocol.IsConnected;
                _latestPreview.ConnectedPort = _protocol.ConnectedPort;
                _latestPreview.DeviceLabel = _protocol.IsConnected
                    ? string.Format("{0} ({1})", ControllerProtocol.DescribeDeviceKind(_protocol.DeviceKind), _protocol.ConnectedPort)
                    : "Disconnected";
                _latestPreview.LastError = _protocol.LastError;
                _latestPreview.IsPausedBySession = _pausedBySession && cfg.OffOnLockOrSleep;
                _latestPreview.IsTestMode = (cfg.Mode == ControllerMode.ScreenTracking && _syntheticTestActive && cfg.PowerOn && !(_pausedBySession && cfg.OffOnLockOrSleep));
                Array.Copy(_displayLeds, _latestPreview.DisplayColors, ControllerProtocol.MaxLedCount);

                if (cfg.Mode == ControllerMode.ScreenTracking && _pixelBuf != null && _capWidth > 0 && _capHeight > 0 && !_pausedBySession && cfg.PowerOn)
                {
                    int tw = 80;
                    int th = Math.Max(24, (int)Math.Round(80.0 * _capHeight / _capWidth));
                    int needed = tw * th * 4;
                    if (_latestPreview.ThumbBgra == null || _latestPreview.ThumbBgra.Length != needed)
                    {
                        _latestPreview.ThumbBgra = new byte[needed];
                    }
                    _latestPreview.ThumbWidth = tw;
                    _latestPreview.ThumbHeight = th;
                    int srcStride = _capWidth * 4;
                    int dstStride = tw * 4;
                    for (int ty = 0; ty < th; ty++)
                    {
                        int sy = (ty * _capHeight) / th;
                        int srcRow = sy * srcStride;
                        int dstRow = ty * dstStride;
                        for (int tx = 0; tx < tw; tx++)
                        {
                            int sx = (tx * _capWidth) / tw;
                            int sOff = srcRow + sx * 4;
                            int dOff = dstRow + tx * 4;
                            _latestPreview.ThumbBgra[dOff] = _pixelBuf[sOff];
                            _latestPreview.ThumbBgra[dOff + 1] = _pixelBuf[sOff + 1];
                            _latestPreview.ThumbBgra[dOff + 2] = _pixelBuf[sOff + 2];
                            _latestPreview.ThumbBgra[dOff + 3] = 255;
                        }
                    }
                }
                else
                {
                    _latestPreview.ThumbBgra = null;
                    _latestPreview.ThumbWidth = 0;
                    _latestPreview.ThumbHeight = 0;
                }
            }
        }

        private static int Clamp(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        public void Dispose()
        {
            Stop(false);
        }
    }
}
