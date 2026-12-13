using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Management;
using System.Threading;

namespace OpenStripController
{
    public enum ControllerDeviceKind
    {
        Unknown = 0,
        ScreenChaseLight = 1,
        ArgbFan = 2,
        DeskAmbientLight = 3,
        PillarAmbientLight = 4
    }

    public sealed class McuEffectInfo
    {
        public int ModeIndex { get; private set; }
        public string Name { get; private set; }

        public McuEffectInfo(int modeIndex, string name)
        {
            ModeIndex = modeIndex;
            Name = name;
        }

        public override string ToString()
        {
            return Name;
        }
    }

    /// <summary>
    /// Offline serial driver for Artery AT32F4xx (VID_2E3C&amp;PID_5740) Adalight-compatible LED controllers.
    /// Zero network code.
    /// </summary>
    public sealed class ControllerProtocol : IDisposable
    {
        public const int MaxLedCount = 180;
        public const int FrameSize = 3 + MaxLedCount * 3; // 543 bytes
        public const string TargetUsbVidPid = "VID_2E3C&PID_5740";

        public static readonly McuEffectInfo[] BuiltInEffects = new McuEffectInfo[]
        {
            new McuEffectInfo(2,  "Rainbow"),
            new McuEffectInfo(3,  "Ocean"),
            new McuEffectInfo(4,  "Lightning"),
            new McuEffectInfo(5,  "Breathing"),
            new McuEffectInfo(6,  "Flame"),
            new McuEffectInfo(7,  "Aurora"),
            new McuEffectInfo(8,  "Particle"),
            new McuEffectInfo(9,  "Christmas"),
            new McuEffectInfo(10, "Vagaries"),
            new McuEffectInfo(12, "Summer"),
            new McuEffectInfo(13, "Arctic")
        };

        private static readonly byte[] HandshakeCmd = new byte[] { (byte)'A', (byte)'d', (byte)'0' };

        private readonly object _ioLock = new object();
        private SerialPort _port;
        private readonly byte[] _frameBuf = new byte[FrameSize];
        private readonly byte[] _mcuCmdBuf = new byte[3];

        public bool IsConnected { get; private set; }
        public string ConnectedPort { get; private set; }
        public ControllerDeviceKind DeviceKind { get; private set; }
        public int DeviceId { get; private set; }
        public byte LastStatusByte { get; private set; }
        public string LastError { get; private set; }

        public ControllerProtocol()
        {
            ConnectedPort = "";
            LastError = "";
        }

        public static List<string> FindMatchingComPorts()
        {
            List<string> results = new List<string>();
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT DeviceID, PNPDeviceID, Description FROM Win32_SerialPort WHERE PNPDeviceID LIKE '%" + TargetUsbVidPid + "%'"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        object devId = obj["DeviceID"];
                        if (devId != null)
                        {
                            string portName = devId.ToString();
                            if (!string.IsNullOrEmpty(portName) && !results.Contains(portName))
                            {
                                results.Add(portName);
                            }
                        }
                    }
                }
            }
            catch
            {
                // WMI unavailable; caller can still use GetAllComPorts()
            }
            return results;
        }

        public static string[] GetAllComPorts()
        {
            try
            {
                string[] ports = SerialPort.GetPortNames();
                Array.Sort(ports, StringComparer.OrdinalIgnoreCase);
                return ports;
            }
            catch
            {
                return new string[0];
            }
        }

        public static string DescribeDeviceKind(ControllerDeviceKind kind)
        {
            return Strings.GetDeviceKindName(kind);
        }

        public bool Connect(string preferredPort, int baudRate, bool autoDetect)
        {
            lock (_ioLock)
            {
                DisconnectInternal(false);

                List<string> candidates = new List<string>();
                if (autoDetect)
                {
                    List<string> matched = FindMatchingComPorts();
                    for (int i = 0; i < matched.Count; i++)
                    {
                        if (!candidates.Contains(matched[i])) candidates.Add(matched[i]);
                    }
                }
                if (!string.IsNullOrEmpty(preferredPort) && !candidates.Contains(preferredPort))
                {
                    candidates.Add(preferredPort);
                }

                if (candidates.Count == 0)
                {
                    LastError = Strings.T("找不到 USB 燈條控制器 (" + TargetUsbVidPid + ")", "No matching USB LED controller (" + TargetUsbVidPid + ") found.");
                    return false;
                }

                string lastErr = "";
                for (int i = 0; i < candidates.Count; i++)
                {
                    string portName = candidates[i];
                    if (TryOpenAndHandshake(portName, baudRate, out lastErr))
                    {
                        LastError = "";
                        return true;
                    }
                }

                LastError = string.IsNullOrEmpty(lastErr) ? "Failed to connect to controller." : lastErr;
                return false;
            }
        }

        private bool TryOpenAndHandshake(string portName, int baudRate, out string error)
        {
            error = "";
            SerialPort sp = null;
            try
            {
                sp = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One);
                sp.ReadTimeout = 500;
                sp.WriteTimeout = 500;
                sp.DtrEnable = true;
                sp.Open();
                sp.DiscardInBuffer();
                sp.DiscardOutBuffer();

                sp.Write(HandshakeCmd, 0, HandshakeCmd.Length);
                Thread.Sleep(25);

                int resp = sp.ReadByte();
                if ((resp & 0x80) != 0x80)
                {
                    // Retry once in case controller had stale bytes buffered
                    sp.DiscardInBuffer();
                    sp.Write(HandshakeCmd, 0, HandshakeCmd.Length);
                    Thread.Sleep(25);
                    resp = sp.ReadByte();
                }

                if ((resp & 0x80) == 0x80)
                {
                    LastStatusByte = (byte)resp;
                    DecodeDeviceResponse(resp);
                    _port = sp;
                    ConnectedPort = portName;
                    IsConnected = true;
                    return true;
                }

                error = string.Format("{0}: unexpected handshake byte 0x{1:X2}", portName, resp);
                sp.Close();
                sp.Dispose();
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                error = Strings.T(
                    portName + " 正被其他程式佔用（請先關閉 Ansnake 等程式）",
                    portName + " is in use by another app (close Ansnake.exe first).");
            }
            catch (Exception ex)
            {
                error = portName + ": " + ex.Message;
            }

            if (sp != null)
            {
                try { if (sp.IsOpen) sp.Close(); } catch { }
                try { sp.Dispose(); } catch { }
            }
            return false;
        }

        private void DecodeDeviceResponse(int rawByte)
        {
            int val = rawByte & 0xFE;
            if (val >= 0x8C && val < 0x90)
            {
                DeviceKind = ControllerDeviceKind.PillarAmbientLight;
                DeviceId = val - 0x8C;
            }
            else if (val >= 0x88 && val < 0x8C)
            {
                DeviceKind = ControllerDeviceKind.DeskAmbientLight;
                DeviceId = val - 0x88;
            }
            else if (val >= 0x84 && val < 0x88)
            {
                DeviceKind = ControllerDeviceKind.ArgbFan;
                DeviceId = val - 0x84;
            }
            else if (val >= 0x80 && val < 0x84)
            {
                DeviceKind = ControllerDeviceKind.ScreenChaseLight;
                DeviceId = val - 0x80;
            }
            else
            {
                DeviceKind = ControllerDeviceKind.Unknown;
                DeviceId = 0;
            }
        }

        public bool SendRgbFrame(RgbColor[] leds, int count, byte modeChar)
        {
            lock (_ioLock)
            {
                if (!IsConnected || _port == null || !_port.IsOpen)
                {
                    return false;
                }

                try
                {
                    _frameBuf[0] = (byte)'A';
                    _frameBuf[1] = (byte)'d';
                    _frameBuf[2] = modeChar;

                    int n = Math.Min(count, MaxLedCount);
                    int offset = 3;
                    for (int i = 0; i < n; i++)
                    {
                        _frameBuf[offset++] = leds[i].R;
                        _frameBuf[offset++] = leds[i].G;
                        _frameBuf[offset++] = leds[i].B;
                    }
                    if (offset < FrameSize)
                    {
                        Array.Clear(_frameBuf, offset, FrameSize - offset);
                    }

                    _port.Write(_frameBuf, 0, FrameSize);
                    DrainStatusByte();
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    DisconnectInternal(false);
                    return false;
                }
            }
        }

        public bool SendSolidColor(RgbColor color, int ledCount)
        {
            lock (_ioLock)
            {
                if (!IsConnected || _port == null || !_port.IsOpen)
                {
                    return false;
                }

                try
                {
                    // 'a' + 11 = 'l' (0x6C): Ansnake solid-color frame header
                    _frameBuf[0] = (byte)'A';
                    _frameBuf[1] = (byte)'d';
                    _frameBuf[2] = (byte)('a' + 11);

                    int n = Math.Min(ledCount, MaxLedCount);
                    int offset = 3;
                    for (int i = 0; i < n; i++)
                    {
                        _frameBuf[offset++] = color.R;
                        _frameBuf[offset++] = color.G;
                        _frameBuf[offset++] = color.B;
                    }
                    if (offset < FrameSize)
                    {
                        Array.Clear(_frameBuf, offset, FrameSize - offset);
                    }

                    _port.DiscardInBuffer();
                    _port.Write(_frameBuf, 0, FrameSize);
                    _port.BaseStream.Flush();
                    DrainStatusByte();
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    DisconnectInternal(false);
                    return false;
                }
            }
        }

        public bool SendMcuEffect(int modeIndex)
        {
            lock (_ioLock)
            {
                if (!IsConnected || _port == null || !_port.IsOpen)
                {
                    return false;
                }

                try
                {
                    _mcuCmdBuf[0] = (byte)'A';
                    _mcuCmdBuf[1] = (byte)'d';
                    _mcuCmdBuf[2] = (byte)('a' + modeIndex);

                    _port.DiscardInBuffer();
                    _port.Write(_mcuCmdBuf, 0, 3);
                    DrainStatusByte();
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    DisconnectInternal(false);
                    return false;
                }
            }
        }

        public bool TurnOffLeds()
        {
            lock (_ioLock)
            {
                if (!IsConnected || _port == null || !_port.IsOpen)
                {
                    return false;
                }

                try
                {
                    Array.Clear(_frameBuf, 0, FrameSize);
                    _frameBuf[0] = (byte)'A';
                    _frameBuf[1] = (byte)'d';
                    _frameBuf[2] = (byte)'a';
                    _port.Write(_frameBuf, 0, FrameSize);
                    _port.BaseStream.Flush();
                    DrainStatusByte();
                    return true;
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    DisconnectInternal(false);
                    return false;
                }
            }
        }

        private void DrainStatusByte()
        {
            try
            {
                if (_port != null && _port.IsOpen && _port.BytesToRead > 0)
                {
                    int b = _port.ReadByte();
                    if (b >= 0) LastStatusByte = (byte)b;
                    if (_port.BytesToRead > 0) _port.DiscardInBuffer();
                }
            }
            catch
            {
                // Non-fatal
            }
        }

        public void Disconnect(bool turnOffFirst)
        {
            lock (_ioLock)
            {
                DisconnectInternal(turnOffFirst);
            }
        }

        private void DisconnectInternal(bool turnOffFirst)
        {
            if (_port != null)
            {
                if (turnOffFirst && _port.IsOpen)
                {
                    try
                    {
                        Array.Clear(_frameBuf, 0, FrameSize);
                        _frameBuf[0] = (byte)'A';
                        _frameBuf[1] = (byte)'d';
                        _frameBuf[2] = (byte)'a';
                        _port.Write(_frameBuf, 0, FrameSize);
                        _port.BaseStream.Flush();
                        Thread.Sleep(15);
                    }
                    catch { }
                }
                try { if (_port.IsOpen) _port.Close(); } catch { }
                try { _port.Dispose(); } catch { }
                _port = null;
            }
            IsConnected = false;
            ConnectedPort = "";
        }

        public void Dispose()
        {
            Disconnect(false);
        }
    }
}
