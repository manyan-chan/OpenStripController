using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace OpenStripController
{
    internal enum DxgiCaptureStatus
    {
        FrameCaptured = 0,
        NoNewFrame = 1,
        Failed = 2
    }

    /// <summary>
    /// Zero-dependency DXGI Desktop Duplication capturer (d3d11.dll + dxgi.dll COM vtable interop).
    /// Captures DirectX / fullscreen / flip-model games reliably without GDI black-frame flicker.
    /// Falls back to GDI StretchBlt automatically if unavailable or unsupported (e.g. HDR/rotated output).
    /// </summary>
    internal sealed class DxgiScreenCapturer : IDisposable
    {
        #region Constants & GUIDs

        private const int S_OK = 0;
        private const int DXGI_ERROR_WAIT_TIMEOUT = unchecked((int)0x887A0027);
        private const int DXGI_ERROR_ACCESS_LOST = unchecked((int)0x887A0026);
        private const int DXGI_ERROR_NOT_FOUND = unchecked((int)0x887A0002);

        private const int D3D_DRIVER_TYPE_UNKNOWN = 0;
        private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
        private const uint D3D11_SDK_VERSION = 7;

        private const int D3D11_USAGE_STAGING = 3;
        private const uint D3D11_CPU_ACCESS_READ = 0x20000;
        private const int D3D11_MAP_READ = 1;

        private const int DXGI_FORMAT_R16G16B16A16_FLOAT = 10;
        private const int DXGI_FORMAT_R10G10B10A2_UNORM = 24;
        private const int DXGI_FORMAT_R8G8B8A8_UNORM = 28;
        private const int DXGI_FORMAT_R8G8B8A8_UNORM_SRGB = 29;
        private const int DXGI_FORMAT_B8G8R8A8_UNORM = 87;
        private const int DXGI_FORMAT_B8G8R8A8_UNORM_SRGB = 91;

        private const int DXGI_MODE_ROTATION_IDENTITY = 1;

        private static readonly Guid IID_IDXGIFactory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        private static readonly Guid IID_IDXGIOutput1 = new Guid("00cddea8-939b-4b83-a340-a685226666cc");
        private static readonly Guid IID_ID3D11Texture2D = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

        private static readonly int[] FeatureLevels = new int[]
        {
            0xb100, // D3D_FEATURE_LEVEL_11_1
            0xb000, // D3D_FEATURE_LEVEL_11_0
            0xa100, // D3D_FEATURE_LEVEL_10_1
            0xa000  // D3D_FEATURE_LEVEL_10_0
        };

        #endregion

        #region Structs & P/Invoke

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DXGI_OUTPUT_DESC
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            public RECT DesktopCoordinates;
            public int AttachedToDesktop;
            public int Rotation;
            public IntPtr Monitor;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DXGI_MODE_DESC
        {
            public uint Width;
            public uint Height;
            public uint RefreshRateNumerator;
            public uint RefreshRateDenominator;
            public int Format;
            public int ScanlineOrdering;
            public int Scaling;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DXGI_OUTDUPL_DESC
        {
            public DXGI_MODE_DESC ModeDesc;
            public int Rotation;
            public int DesktopImageInSystemMemory;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DXGI_OUTDUPL_POINTER_POSITION
        {
            public int X;
            public int Y;
            public int Visible;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DXGI_OUTDUPL_FRAME_INFO
        {
            public long LastPresentTime;
            public long LastMouseUpdateTime;
            public uint AccumulatedFrames;
            public int RectsCoalesced;
            public int ProtectedContentMaskedOut;
            public DXGI_OUTDUPL_POINTER_POSITION PointerPosition;
            public uint TotalMetadataBufferSize;
            public uint PointerShapeBufferSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3D11_TEXTURE2D_DESC
        {
            public uint Width;
            public uint Height;
            public uint MipLevels;
            public uint ArraySize;
            public int Format;
            public uint SampleCount;
            public uint SampleQuality;
            public int Usage;
            public uint BindFlags;
            public uint CPUAccessFlags;
            public uint MiscFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3D11_MAPPED_SUBRESOURCE
        {
            public IntPtr pData;
            public uint RowPitch;
            public uint DepthPitch;
        }

        [DllImport("dxgi.dll")]
        private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

        [DllImport("d3d11.dll")]
        private static extern int D3D11CreateDevice(
            IntPtr pAdapter,
            int driverType,
            IntPtr software,
            uint flags,
            int[] pFeatureLevels,
            int featureLevels,
            uint sdkVersion,
            out IntPtr ppDevice,
            out int pFeatureLevel,
            out IntPtr ppImmediateContext);

        #endregion

        #region COM Vtable Delegates

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int EnumAdapters1Delegate(IntPtr self, uint adapter, out IntPtr ppAdapter);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int EnumOutputsDelegate(IntPtr self, uint output, out IntPtr ppOutput);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int OutputGetDescDelegate(IntPtr self, out DXGI_OUTPUT_DESC pDesc);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int DuplicateOutputDelegate(IntPtr self, IntPtr pDevice, out IntPtr ppOutputDuplication);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int DuplGetDescDelegate(IntPtr self, out DXGI_OUTDUPL_DESC pDesc);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int AcquireNextFrameDelegate(
            IntPtr self,
            uint timeoutMs,
            out DXGI_OUTDUPL_FRAME_INFO pFrameInfo,
            out IntPtr ppDesktopResource);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int ReleaseFrameDelegate(IntPtr self);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateTexture2DDelegate(
            IntPtr self,
            ref D3D11_TEXTURE2D_DESC pDesc,
            IntPtr pInitialData,
            out IntPtr ppTexture2D);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void TexGetDescDelegate(IntPtr self, out D3D11_TEXTURE2D_DESC pDesc);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void CopyResourceDelegate(IntPtr self, IntPtr pDstResource, IntPtr pSrcResource);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MapDelegate(
            IntPtr self,
            IntPtr pResource,
            uint subresource,
            int mapType,
            uint mapFlags,
            out D3D11_MAPPED_SUBRESOURCE pMappedResource);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void UnmapDelegate(IntPtr self, IntPtr pResource, uint subresource);

        #endregion

        private IntPtr _device = IntPtr.Zero;
        private IntPtr _context = IntPtr.Zero;
        private IntPtr _duplication = IntPtr.Zero;
        private IntPtr _stagingTex = IntPtr.Zero;

        private AcquireNextFrameDelegate _acquireNextFrame;
        private ReleaseFrameDelegate _releaseFrame;
        private CreateTexture2DDelegate _createTexture2D;
        private CopyResourceDelegate _copyResource;
        private MapDelegate _map;
        private UnmapDelegate _unmap;

        private Rectangle _targetBounds;
        private int _srcWidth;
        private int _srcHeight;
        private int _srcFormat;
        private int _stagingWidth;
        private int _stagingHeight;
        private int _stagingFormat;
        private bool _hasCapturedOnce;
        private bool _initialized;
        private long _nextRetryTick;

        private byte[] _rowBuf0;
        private byte[] _rowBuf1;
        private int[] _tapX0;
        private int[] _tapX1;
        private int _tapSrcW;
        private int _tapDstW;
        private int _tapBytesPerPixel;
        private byte[] _halfToSrgbLut;
        private float _sdrWhiteScale = 1.0f;

        public string LastError { get; private set; }
        public bool IsActive { get { return _initialized; } }

        public DxgiScreenCapturer()
        {
            LastError = "";
        }

        public DxgiCaptureStatus Capture(Rectangle bounds, int targetW, int targetH, ref byte[] pixelBuf)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0 || targetW <= 0 || targetH <= 0)
            {
                return DxgiCaptureStatus.Failed;
            }

            if (!_initialized || _targetBounds != bounds)
            {
                long now = Environment.TickCount;
                if (_initialized && _targetBounds != bounds)
                {
                    ResetSession();
                }
                else if (unchecked((int)(now - _nextRetryTick)) < 0)
                {
                    return DxgiCaptureStatus.Failed;
                }

                if (!InitializeForBounds(bounds))
                {
                    ResetSession();
                    _nextRetryTick = Environment.TickCount + 1500;
                    return DxgiCaptureStatus.Failed;
                }
            }

            IntPtr desktopResource = IntPtr.Zero;
            IntPtr desktopTex = IntPtr.Zero;
            bool frameAcquired = false;
            bool mapped = false;

            try
            {
                DXGI_OUTDUPL_FRAME_INFO frameInfo;
                int hr = _acquireNextFrame(_duplication, 0, out frameInfo, out desktopResource);

                if (hr == DXGI_ERROR_WAIT_TIMEOUT)
                {
                    return _hasCapturedOnce ? DxgiCaptureStatus.NoNewFrame : DxgiCaptureStatus.Failed;
                }

                if (hr == DXGI_ERROR_ACCESS_LOST || hr < 0)
                {
                    LastError = string.Format("AcquireNextFrame failed: 0x{0:X8}", hr);
                    ResetSession();
                    _nextRetryTick = Environment.TickCount + 1000;
                    return DxgiCaptureStatus.Failed;
                }

                frameAcquired = true;

                if (frameInfo.LastPresentTime == 0 || desktopResource == IntPtr.Zero)
                {
                    return _hasCapturedOnce ? DxgiCaptureStatus.NoNewFrame : DxgiCaptureStatus.Failed;
                }

                Guid texIid = IID_ID3D11Texture2D;
                hr = Marshal.QueryInterface(desktopResource, ref texIid, out desktopTex);
                if (hr < 0 || desktopTex == IntPtr.Zero)
                {
                    LastError = string.Format("QueryInterface(ID3D11Texture2D) failed: 0x{0:X8}", hr);
                    return DxgiCaptureStatus.Failed;
                }

                // Match staging texture to the ACTUAL acquired texture format/size
                // (DuplicateOutput may deliver BGRA8 even when ModeDesc reports HDR FP16).
                TexGetDescDelegate texGetDesc = GetVtableDelegate<TexGetDescDelegate>(desktopTex, 10);
                D3D11_TEXTURE2D_DESC acquiredDesc;
                texGetDesc(desktopTex, out acquiredDesc);
                if (!EnsureStagingTexture((int)acquiredDesc.Width, (int)acquiredDesc.Height, acquiredDesc.Format, bounds))
                {
                    return DxgiCaptureStatus.Failed;
                }

                _copyResource(_context, _stagingTex, desktopTex);

                D3D11_MAPPED_SUBRESOURCE mappedSub;
                hr = _map(_context, _stagingTex, 0, D3D11_MAP_READ, 0, out mappedSub);
                if (hr < 0 || mappedSub.pData == IntPtr.Zero)
                {
                    LastError = string.Format("Map(staging) failed: 0x{0:X8}", hr);
                    return DxgiCaptureStatus.Failed;
                }
                mapped = true;

                int needed = targetW * targetH * 4;
                if (pixelBuf == null || pixelBuf.Length != needed)
                {
                    pixelBuf = new byte[needed];
                }

                DownsampleToBgra(mappedSub.pData, (int)mappedSub.RowPitch, _srcWidth, _srcHeight, _srcFormat, targetW, targetH, pixelBuf);
                _hasCapturedOnce = true;
                LastError = "";
                return DxgiCaptureStatus.FrameCaptured;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                ResetSession();
                _nextRetryTick = Environment.TickCount + 1500;
                return DxgiCaptureStatus.Failed;
            }
            finally
            {
                if (mapped && _context != IntPtr.Zero && _stagingTex != IntPtr.Zero)
                {
                    try { _unmap(_context, _stagingTex, 0); } catch { }
                }
                ReleaseCom(ref desktopTex);
                ReleaseCom(ref desktopResource);
                if (frameAcquired && _duplication != IntPtr.Zero)
                {
                    try { _releaseFrame(_duplication); } catch { }
                }
            }
        }

        private bool InitializeForBounds(Rectangle bounds)
        {
            IntPtr factory = IntPtr.Zero;
            IntPtr matchedAdapter = IntPtr.Zero;
            IntPtr matchedOutput = IntPtr.Zero;
            IntPtr output1 = IntPtr.Zero;

            try
            {
                Guid factoryIid = IID_IDXGIFactory1;
                int hr = CreateDXGIFactory1(ref factoryIid, out factory);
                if (hr < 0 || factory == IntPtr.Zero)
                {
                    LastError = string.Format("CreateDXGIFactory1 failed: 0x{0:X8}", hr);
                    return false;
                }

                EnumAdapters1Delegate enumAdapters1 = GetVtableDelegate<EnumAdapters1Delegate>(factory, 12);

                int bestScore = -1;
                for (uint ai = 0; ; ai++)
                {
                    IntPtr adapter = IntPtr.Zero;
                    hr = enumAdapters1(factory, ai, out adapter);
                    if (hr == DXGI_ERROR_NOT_FOUND || hr < 0 || adapter == IntPtr.Zero)
                    {
                        ReleaseCom(ref adapter);
                        break;
                    }

                    EnumOutputsDelegate enumOutputs = GetVtableDelegate<EnumOutputsDelegate>(adapter, 7);
                    bool keptAdapter = false;

                    for (uint oi = 0; ; oi++)
                    {
                        IntPtr output = IntPtr.Zero;
                        hr = enumOutputs(adapter, oi, out output);
                        if (hr == DXGI_ERROR_NOT_FOUND || hr < 0 || output == IntPtr.Zero)
                        {
                            ReleaseCom(ref output);
                            break;
                        }

                        OutputGetDescDelegate getDesc = GetVtableDelegate<OutputGetDescDelegate>(output, 7);
                        DXGI_OUTPUT_DESC desc;
                        hr = getDesc(output, out desc);
                        if (hr >= 0 && desc.AttachedToDesktop != 0)
                        {
                            Rectangle outRect = Rectangle.FromLTRB(
                                desc.DesktopCoordinates.Left,
                                desc.DesktopCoordinates.Top,
                                desc.DesktopCoordinates.Right,
                                desc.DesktopCoordinates.Bottom);

                            int score = 0;
                            if (outRect == bounds)
                            {
                                score = int.MaxValue;
                            }
                            else
                            {
                                Rectangle inter = Rectangle.Intersect(outRect, bounds);
                                score = inter.Width * inter.Height;
                            }

                            if (score > bestScore && score > 0)
                            {
                                ReleaseCom(ref matchedOutput);
                                if (matchedAdapter != adapter)
                                {
                                    ReleaseCom(ref matchedAdapter);
                                    matchedAdapter = adapter;
                                }
                                matchedOutput = output;
                                bestScore = score;
                                keptAdapter = true;
                                output = IntPtr.Zero;
                                if (score == int.MaxValue) break;
                            }
                        }

                        ReleaseCom(ref output);
                    }

                    if (!keptAdapter)
                    {
                        ReleaseCom(ref adapter);
                    }
                    if (bestScore == int.MaxValue) break;
                }

                if (matchedAdapter == IntPtr.Zero || matchedOutput == IntPtr.Zero)
                {
                    LastError = "No matching DXGI output found for target monitor.";
                    return false;
                }

                int featLevel;
                hr = D3D11CreateDevice(
                    matchedAdapter,
                    D3D_DRIVER_TYPE_UNKNOWN,
                    IntPtr.Zero,
                    D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                    FeatureLevels,
                    FeatureLevels.Length,
                    D3D11_SDK_VERSION,
                    out _device,
                    out featLevel,
                    out _context);

                if (hr < 0 || _device == IntPtr.Zero || _context == IntPtr.Zero)
                {
                    LastError = string.Format("D3D11CreateDevice failed: 0x{0:X8}", hr);
                    return false;
                }

                Guid out1Iid = IID_IDXGIOutput1;
                hr = Marshal.QueryInterface(matchedOutput, ref out1Iid, out output1);
                if (hr < 0 || output1 == IntPtr.Zero)
                {
                    LastError = string.Format("QueryInterface(IDXGIOutput1) failed: 0x{0:X8}", hr);
                    return false;
                }

                DuplicateOutputDelegate dupOut = GetVtableDelegate<DuplicateOutputDelegate>(output1, 22);
                hr = dupOut(output1, _device, out _duplication);
                if (hr < 0 || _duplication == IntPtr.Zero)
                {
                    LastError = string.Format("DuplicateOutput failed: 0x{0:X8}", hr);
                    return false;
                }

                DuplGetDescDelegate duplGetDesc = GetVtableDelegate<DuplGetDescDelegate>(_duplication, 7);
                DXGI_OUTDUPL_DESC duplDesc;
                hr = duplGetDesc(_duplication, out duplDesc);
                if (hr < 0)
                {
                    LastError = string.Format("IDXGIOutputDuplication.GetDesc failed: 0x{0:X8}", hr);
                    return false;
                }

                int fmt = duplDesc.ModeDesc.Format;
                if (fmt != DXGI_FORMAT_B8G8R8A8_UNORM &&
                    fmt != DXGI_FORMAT_B8G8R8A8_UNORM_SRGB &&
                    fmt != DXGI_FORMAT_R8G8B8A8_UNORM &&
                    fmt != DXGI_FORMAT_R8G8B8A8_UNORM_SRGB &&
                    fmt != DXGI_FORMAT_R16G16B16A16_FLOAT &&
                    fmt != DXGI_FORMAT_R10G10B10A2_UNORM)
                {
                    LastError = string.Format("Unsupported DXGI format {0}; falling back to GDI.", fmt);
                    return false;
                }

                if (fmt == DXGI_FORMAT_R16G16B16A16_FLOAT)
                {
                    EnsureHalfToSrgbLut(GetSdrWhiteScaleForMonitor(bounds));
                }

                if (duplDesc.Rotation != 0 && duplDesc.Rotation != DXGI_MODE_ROTATION_IDENTITY)
                {
                    LastError = string.Format("Rotated DXGI output ({0}); falling back to GDI.", duplDesc.Rotation);
                    return false;
                }

                _srcWidth = (int)duplDesc.ModeDesc.Width;
                _srcHeight = (int)duplDesc.ModeDesc.Height;
                _srcFormat = fmt;

                _createTexture2D = GetVtableDelegate<CreateTexture2DDelegate>(_device, 5);
                _acquireNextFrame = GetVtableDelegate<AcquireNextFrameDelegate>(_duplication, 8);
                _releaseFrame = GetVtableDelegate<ReleaseFrameDelegate>(_duplication, 14);
                _copyResource = GetVtableDelegate<CopyResourceDelegate>(_context, 47);
                _map = GetVtableDelegate<MapDelegate>(_context, 14);
                _unmap = GetVtableDelegate<UnmapDelegate>(_context, 15);

                _targetBounds = bounds;
                _hasCapturedOnce = false;
                _initialized = true;
                LastError = "";
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
            finally
            {
                ReleaseCom(ref output1);
                ReleaseCom(ref matchedOutput);
                ReleaseCom(ref matchedAdapter);
                ReleaseCom(ref factory);
            }
        }

        private bool EnsureStagingTexture(int width, int height, int format, Rectangle bounds)
        {
            if (width <= 0 || height <= 0)
            {
                LastError = "Invalid desktop texture dimensions.";
                return false;
            }

            if (format != DXGI_FORMAT_B8G8R8A8_UNORM &&
                format != DXGI_FORMAT_B8G8R8A8_UNORM_SRGB &&
                format != DXGI_FORMAT_R8G8B8A8_UNORM &&
                format != DXGI_FORMAT_R8G8B8A8_UNORM_SRGB &&
                format != DXGI_FORMAT_R16G16B16A16_FLOAT &&
                format != DXGI_FORMAT_R10G10B10A2_UNORM)
            {
                LastError = string.Format("Unsupported desktop texture format {0}; falling back to GDI.", format);
                return false;
            }

            if (_stagingTex != IntPtr.Zero && _stagingWidth == width && _stagingHeight == height && _stagingFormat == format)
            {
                return true;
            }

            ReleaseCom(ref _stagingTex);
            if (format == DXGI_FORMAT_R16G16B16A16_FLOAT)
            {
                EnsureHalfToSrgbLut(GetSdrWhiteScaleForMonitor(bounds));
            }

            D3D11_TEXTURE2D_DESC texDesc = new D3D11_TEXTURE2D_DESC();
            texDesc.Width = (uint)width;
            texDesc.Height = (uint)height;
            texDesc.MipLevels = 1;
            texDesc.ArraySize = 1;
            texDesc.Format = format;
            texDesc.SampleCount = 1;
            texDesc.SampleQuality = 0;
            texDesc.Usage = D3D11_USAGE_STAGING;
            texDesc.BindFlags = 0;
            texDesc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
            texDesc.MiscFlags = 0;

            int hr = _createTexture2D(_device, ref texDesc, IntPtr.Zero, out _stagingTex);
            if (hr < 0 || _stagingTex == IntPtr.Zero)
            {
                LastError = string.Format("CreateTexture2D(staging) failed: 0x{0:X8}", hr);
                _stagingWidth = 0;
                _stagingHeight = 0;
                _stagingFormat = 0;
                return false;
            }

            _stagingWidth = width;
            _stagingHeight = height;
            _stagingFormat = format;
            _srcWidth = width;
            _srcHeight = height;
            _srcFormat = format;
            return true;
        }

        private void EnsureHalfToSrgbLut(float sdrWhiteScale)
        {
            if (_halfToSrgbLut != null && Math.Abs(_sdrWhiteScale - sdrWhiteScale) < 0.005f)
            {
                return;
            }
            _sdrWhiteScale = sdrWhiteScale;
            if (_halfToSrgbLut == null)
            {
                _halfToSrgbLut = new byte[65536];
            }

            float invScale = (sdrWhiteScale > 0.01f) ? (1.0f / sdrWhiteScale) : 1.0f;
            for (int bits = 0; bits < 65536; bits++)
            {
                float lin = HalfBitsToFloat((ushort)bits) * invScale;
                if (float.IsNaN(lin) || lin <= 0.0f)
                {
                    _halfToSrgbLut[bits] = 0;
                    continue;
                }
                if (lin >= 1.0f)
                {
                    _halfToSrgbLut[bits] = 255;
                    continue;
                }
                double srgb = (lin <= 0.0031308)
                    ? (lin * 12.92)
                    : (1.055 * Math.Pow(lin, 1.0 / 2.4) - 0.055);
                int b = (int)Math.Round(srgb * 255.0);
                _halfToSrgbLut[bits] = (byte)(b < 0 ? 0 : (b > 255 ? 255 : b));
            }
        }

        private static float HalfBitsToFloat(ushort h)
        {
            int sign = (h >> 15) & 0x1;
            int exp = (h >> 10) & 0x1F;
            int mant = h & 0x3FF;

            float val;
            if (exp == 0)
            {
                if (mant == 0) return 0f;
                val = (float)(mant * (1.0 / (1 << 24)));
            }
            else if (exp == 31)
            {
                return mant == 0 ? (sign == 0 ? float.PositiveInfinity : float.NegativeInfinity) : float.NaN;
            }
            else
            {
                val = (float)((1.0 + mant / 1024.0) * Math.Pow(2.0, exp - 15));
            }
            return sign == 0 ? val : -val;
        }

        #region SDR White Level Query (for HDR scRGB normalization)

        private const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
        private const int DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL = 11;

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID { public uint LowPart; public int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_RATIONAL { public uint Numerator; public uint Denominator; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            public int targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_2DREGION { public uint cx; public uint cy; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_MODE_INFO_HDR
        {
            public uint infoType;
            public uint id;
            public LUID adapterId;
            // Union payload (48 bytes on x64 = max of source/target/desktopImage info)
            public long p0, p1, p2, p3, p4, p5;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
        {
            public int type;
            public uint size;
            public LUID adapterId;
            public uint id;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_SDR_WHITE_LEVEL
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint SDRWhiteLevel;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string viewGdiDeviceName;
        }

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(
            uint flags,
            ref uint numPathArrayElements,
            [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
            ref uint numModeInfoArrayElements,
            [Out] DISPLAYCONFIG_MODE_INFO_HDR[] modeInfoArray,
            IntPtr currentTopologyId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SDR_WHITE_LEVEL requestPacket);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

        private static float GetSdrWhiteScaleForMonitor(Rectangle bounds)
        {
            try
            {
                string targetGdiName = null;
                System.Windows.Forms.Screen[] screens = System.Windows.Forms.Screen.AllScreens;
                for (int i = 0; i < screens.Length; i++)
                {
                    if (screens[i].Bounds == bounds)
                    {
                        targetGdiName = screens[i].DeviceName;
                        break;
                    }
                }

                uint pathCount, modeCount;
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out pathCount, out modeCount) != 0 || pathCount == 0)
                    return 1.0f;

                DISPLAYCONFIG_PATH_INFO[] paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                DISPLAYCONFIG_MODE_INFO_HDR[] modes = new DISPLAYCONFIG_MODE_INFO_HDR[modeCount];
                if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
                    return 1.0f;

                for (int i = 0; i < pathCount; i++)
                {
                    if (!string.IsNullOrEmpty(targetGdiName))
                    {
                        DISPLAYCONFIG_SOURCE_DEVICE_NAME srcName = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                        srcName.header.type = 1; // DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME
                        srcName.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME));
                        srcName.header.adapterId = paths[i].sourceInfo.adapterId;
                        srcName.header.id = paths[i].sourceInfo.id;
                        if (DisplayConfigGetDeviceInfo(ref srcName) != 0) continue;
                        if (!string.Equals(srcName.viewGdiDeviceName, targetGdiName, StringComparison.OrdinalIgnoreCase)) continue;
                    }

                    DISPLAYCONFIG_SDR_WHITE_LEVEL wl = new DISPLAYCONFIG_SDR_WHITE_LEVEL();
                    wl.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL;
                    wl.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SDR_WHITE_LEVEL));
                    wl.header.adapterId = paths[i].targetInfo.adapterId;
                    wl.header.id = paths[i].targetInfo.id;
                    if (DisplayConfigGetDeviceInfo(ref wl) == 0 && wl.SDRWhiteLevel >= 1000)
                    {
                        // SDRWhiteLevel is in units of 1/1000 of 80 nits (1000 = 80 nits = 1.0x scRGB)
                        return wl.SDRWhiteLevel / 1000.0f;
                    }
                    break;
                }
            }
            catch { }
            return 1.0f;
        }

        #endregion

        private void DownsampleToBgra(IntPtr pData, int rowPitch, int srcW, int srcH, int fmt, int dstW, int dstH, byte[] dst)
        {
            bool isFp16 = (fmt == DXGI_FORMAT_R16G16B16A16_FLOAT);
            bool is10Bit = (fmt == DXGI_FORMAT_R10G10B10A2_UNORM);
            bool isRgba = (fmt == DXGI_FORMAT_R8G8B8A8_UNORM || fmt == DXGI_FORMAT_R8G8B8A8_UNORM_SRGB);
            int bpp = isFp16 ? 8 : 4;
            int rowBytes = srcW * bpp;

            if (_rowBuf0 == null || _rowBuf0.Length != rowBytes)
            {
                _rowBuf0 = new byte[rowBytes];
                _rowBuf1 = new byte[rowBytes];
            }

            if (_tapX0 == null || _tapDstW != dstW || _tapSrcW != srcW || _tapBytesPerPixel != bpp)
            {
                _tapX0 = new int[dstW];
                _tapX1 = new int[dstW];
                _tapSrcW = srcW;
                _tapDstW = dstW;
                _tapBytesPerPixel = bpp;
                for (int tx = 0; tx < dstW; tx++)
                {
                    int x0 = ((tx * 4 + 1) * srcW) / (dstW * 4);
                    int x1 = ((tx * 4 + 3) * srcW) / (dstW * 4);
                    if (x0 >= srcW) x0 = srcW - 1;
                    if (x1 >= srcW) x1 = srcW - 1;
                    _tapX0[tx] = x0 * bpp;
                    _tapX1[tx] = x1 * bpp;
                }
            }

            // 2x2 stratified box filter per output pixel: copies only 2*dstH rows from GPU staging memory
            int dstStride = dstW * 4;
            for (int ty = 0; ty < dstH; ty++)
            {
                int y0 = ((ty * 4 + 1) * srcH) / (dstH * 4);
                int y1 = ((ty * 4 + 3) * srcH) / (dstH * 4);
                if (y0 >= srcH) y0 = srcH - 1;
                if (y1 >= srcH) y1 = srcH - 1;

                Marshal.Copy(IntPtr.Add(pData, y0 * rowPitch), _rowBuf0, 0, rowBytes);
                if (y1 != y0)
                {
                    Marshal.Copy(IntPtr.Add(pData, y1 * rowPitch), _rowBuf1, 0, rowBytes);
                }

                byte[] r0 = _rowBuf0;
                byte[] r1 = (y1 != y0) ? _rowBuf1 : _rowBuf0;
                int dstRowOff = ty * dstStride;

                if (isFp16)
                {
                    byte[] lut = _halfToSrgbLut;
                    for (int tx = 0; tx < dstW; tx++)
                    {
                        int xo0 = _tapX0[tx];
                        int xo1 = _tapX1[tx];

                        int rSum =
                            lut[r0[xo0] | (r0[xo0 + 1] << 8)] +
                            lut[r0[xo1] | (r0[xo1 + 1] << 8)] +
                            lut[r1[xo0] | (r1[xo0 + 1] << 8)] +
                            lut[r1[xo1] | (r1[xo1 + 1] << 8)];
                        int gSum =
                            lut[r0[xo0 + 2] | (r0[xo0 + 3] << 8)] +
                            lut[r0[xo1 + 2] | (r0[xo1 + 3] << 8)] +
                            lut[r1[xo0 + 2] | (r1[xo0 + 3] << 8)] +
                            lut[r1[xo1 + 2] | (r1[xo1 + 3] << 8)];
                        int bSum =
                            lut[r0[xo0 + 4] | (r0[xo0 + 5] << 8)] +
                            lut[r0[xo1 + 4] | (r0[xo1 + 5] << 8)] +
                            lut[r1[xo0 + 4] | (r1[xo0 + 5] << 8)] +
                            lut[r1[xo1 + 4] | (r1[xo1 + 5] << 8)];

                        int dOff = dstRowOff + tx * 4;
                        dst[dOff] = (byte)((bSum + 2) >> 2);
                        dst[dOff + 1] = (byte)((gSum + 2) >> 2);
                        dst[dOff + 2] = (byte)((rSum + 2) >> 2);
                        dst[dOff + 3] = 255;
                    }
                }
                else if (is10Bit)
                {
                    for (int tx = 0; tx < dstW; tx++)
                    {
                        int xo0 = _tapX0[tx];
                        int xo1 = _tapX1[tx];

                        uint p00 = (uint)(r0[xo0] | (r0[xo0 + 1] << 8) | (r0[xo0 + 2] << 16) | (r0[xo0 + 3] << 24));
                        uint p01 = (uint)(r0[xo1] | (r0[xo1 + 1] << 8) | (r0[xo1 + 2] << 16) | (r0[xo1 + 3] << 24));
                        uint p10 = (uint)(r1[xo0] | (r1[xo0 + 1] << 8) | (r1[xo0 + 2] << 16) | (r1[xo0 + 3] << 24));
                        uint p11 = (uint)(r1[xo1] | (r1[xo1 + 1] << 8) | (r1[xo1 + 2] << 16) | (r1[xo1 + 3] << 24));

                        uint rSum = ((p00 & 0x3FF) + (p01 & 0x3FF) + (p10 & 0x3FF) + (p11 & 0x3FF)) >> 2;
                        uint gSum = (((p00 >> 10) & 0x3FF) + ((p01 >> 10) & 0x3FF) + ((p10 >> 10) & 0x3FF) + ((p11 >> 10) & 0x3FF)) >> 2;
                        uint bSum = (((p00 >> 20) & 0x3FF) + ((p01 >> 20) & 0x3FF) + ((p10 >> 20) & 0x3FF) + ((p11 >> 20) & 0x3FF)) >> 2;

                        int dOff = dstRowOff + tx * 4;
                        dst[dOff] = (byte)(bSum >> 2);
                        dst[dOff + 1] = (byte)(gSum >> 2);
                        dst[dOff + 2] = (byte)(rSum >> 2);
                        dst[dOff + 3] = 255;
                    }
                }
                else if (!isRgba)
                {
                    for (int tx = 0; tx < dstW; tx++)
                    {
                        int xo0 = _tapX0[tx];
                        int xo1 = _tapX1[tx];
                        int dOff = dstRowOff + tx * 4;
                        dst[dOff] = (byte)((r0[xo0] + r0[xo1] + r1[xo0] + r1[xo1] + 2) >> 2);
                        dst[dOff + 1] = (byte)((r0[xo0 + 1] + r0[xo1 + 1] + r1[xo0 + 1] + r1[xo1 + 1] + 2) >> 2);
                        dst[dOff + 2] = (byte)((r0[xo0 + 2] + r0[xo1 + 2] + r1[xo0 + 2] + r1[xo1 + 2] + 2) >> 2);
                        dst[dOff + 3] = 255;
                    }
                }
                else
                {
                    for (int tx = 0; tx < dstW; tx++)
                    {
                        int xo0 = _tapX0[tx];
                        int xo1 = _tapX1[tx];
                        int dOff = dstRowOff + tx * 4;
                        dst[dOff] = (byte)((r0[xo0 + 2] + r0[xo1 + 2] + r1[xo0 + 2] + r1[xo1 + 2] + 2) >> 2);
                        dst[dOff + 1] = (byte)((r0[xo0 + 1] + r0[xo1 + 1] + r1[xo0 + 1] + r1[xo1 + 1] + 2) >> 2);
                        dst[dOff + 2] = (byte)((r0[xo0] + r0[xo1] + r1[xo0] + r1[xo1] + 2) >> 2);
                        dst[dOff + 3] = 255;
                    }
                }
            }
        }

        private static T GetVtableDelegate<T>(IntPtr comPtr, int slot) where T : class
        {
            IntPtr vtable = Marshal.ReadIntPtr(comPtr);
            IntPtr fnPtr = Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(fnPtr, typeof(T));
        }

        private static void ReleaseCom(ref IntPtr ptr)
        {
            if (ptr != IntPtr.Zero)
            {
                try { Marshal.Release(ptr); } catch { }
                ptr = IntPtr.Zero;
            }
        }

        public void ResetSession()
        {
            _initialized = false;
            _hasCapturedOnce = false;
            _acquireNextFrame = null;
            _releaseFrame = null;
            _createTexture2D = null;
            _copyResource = null;
            _map = null;
            _unmap = null;
            ReleaseCom(ref _stagingTex);
            ReleaseCom(ref _duplication);
            ReleaseCom(ref _context);
            ReleaseCom(ref _device);
            _srcWidth = 0;
            _srcHeight = 0;
            _srcFormat = 0;
            _stagingWidth = 0;
            _stagingHeight = 0;
            _stagingFormat = 0;
            _tapSrcW = 0;
            _tapDstW = 0;
            _tapBytesPerPixel = 0;
            _targetBounds = Rectangle.Empty;
        }

        public void Dispose()
        {
            ResetSession();
        }
    }
}
