using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace WTHTMC;

internal sealed class RawInputMonitor : NativeWindow, IDisposable
{
    public const string UnknownDeviceName = "(unknown raw input device)";

    private const int WM_INPUT = 0x00FF;
    private const int RIDEV_INPUTSINK = 0x00000100;
    private const int RID_INPUT = 0x10000003;
    private const int RIDI_DEVICENAME = 0x20000007;
    private const int RIM_TYPEMOUSE = 0;
    private const int RIM_TYPEKEYBOARD = 1;

    private static readonly string[] KnownUuRemoteNameHints =
    {
        "GVINPUT", "GAMEVIEWER", "NETEASE", "网易", "UUINPUT", "UUREMOTE"
    };

    private static readonly string[] RemoteNameHints =
    {
        "RDP", "ROOT#RDP", "TERMSRV", "REMOTE", "VIRTUAL", "VMWARE", "VBOX",
        "ANYDESK", "TODESK", "SUNSHINE", "MOONLIGHT", "PARSEC", "SPLASHTOP",
        "VNC", "UU", "NETEASE", "GVINPUT", "GAMEVIEWER"
    };

    private readonly ConcurrentDictionary<IntPtr, string> _deviceNames = new();
    private bool _disposed;

    public event EventHandler<RawInputDeviceEventArgs>? InputReceived;

    public RawInputMonitor()
    {
        CreateHandle(new CreateParams
        {
            Caption = $"{AppIdentity.Name}RawInputSink"
        });

        RegisterDevices();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_INPUT)
        {
            var input = TryReadRawInput(m.LParam);
            if (input is not null)
            {
                InputReceived?.Invoke(this, input);
            }
        }

        base.WndProc(ref m);
    }

    public static bool LooksLikeRemoteDevice(string? deviceName)
    {
        if (IsKnownUuRemoteDevice(deviceName))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return true;
        }

        return RemoteNameHints.Any(hint =>
            deviceName.Contains(hint, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsKnownUuRemoteDevice(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return false;
        }

        return KnownUuRemoteNameHints.Any(hint =>
            deviceName.Contains(hint, StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DestroyHandle();
        GC.SuppressFinalize(this);
    }

    private void RegisterDevices()
    {
        var devices = new[]
        {
            new RAWINPUTDEVICE
            {
                usUsagePage = 0x01,
                usUsage = 0x02,
                dwFlags = RIDEV_INPUTSINK,
                hwndTarget = Handle
            },
            new RAWINPUTDEVICE
            {
                usUsagePage = 0x01,
                usUsage = 0x06,
                dwFlags = RIDEV_INPUTSINK,
                hwndTarget = Handle
            }
        };

        if (!RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
        {
            throw new InvalidOperationException("无法注册 Windows Raw Input 键鼠监听。");
        }
    }

    private RawInputDeviceEventArgs? TryReadRawInput(IntPtr rawInputHandle)
    {
        uint size = 0;
        var headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        var result = GetRawInputData(rawInputHandle, RID_INPUT, IntPtr.Zero, ref size, headerSize);
        if (result == uint.MaxValue || size == 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            result = GetRawInputData(rawInputHandle, RID_INPUT, buffer, ref size, headerSize);
            if (result == uint.MaxValue || result != size)
            {
                return null;
            }

            var header = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
            var kind = header.dwType switch
            {
                RIM_TYPEMOUSE => DeviceInputKind.Mouse,
                RIM_TYPEKEYBOARD => DeviceInputKind.Keyboard,
                _ => DeviceInputKind.Other
            };

            var deviceName = GetDeviceName(header.hDevice);
            return new RawInputDeviceEventArgs(kind, deviceName, LooksLikeRemoteDevice(deviceName));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private string GetDeviceName(IntPtr deviceHandle)
    {
        if (deviceHandle == IntPtr.Zero)
        {
            return UnknownDeviceName;
        }

        return _deviceNames.GetOrAdd(deviceHandle, handle =>
        {
            uint charCount = 0;
            var result = GetRawInputDeviceInfo(handle, RIDI_DEVICENAME, IntPtr.Zero, ref charCount);
            if (result == uint.MaxValue || charCount == 0)
            {
                return UnknownDeviceName;
            }

            var buffer = Marshal.AllocHGlobal((int)charCount * 2);
            try
            {
                result = GetRawInputDeviceInfo(handle, RIDI_DEVICENAME, buffer, ref charCount);
                if (result == uint.MaxValue)
                {
                    return UnknownDeviceName;
                }

                return Marshal.PtrToStringUni(buffer) ?? UnknownDeviceName;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        });
    }

    [DllImport("User32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(
        [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] RAWINPUTDEVICE[] pRawInputDevices,
        uint uiNumDevices,
        uint cbSize);

    [DllImport("User32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(
        IntPtr hRawInput,
        uint uiCommand,
        IntPtr pData,
        ref uint pcbSize,
        uint cbSizeHeader);

    [DllImport("User32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetRawInputDeviceInfo(
        IntPtr hDevice,
        uint uiCommand,
        IntPtr pData,
        ref uint pcbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public int dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public int dwType;
        public int dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }
}

internal sealed class RawInputDeviceEventArgs : EventArgs
{
    public RawInputDeviceEventArgs(DeviceInputKind kind, string deviceName, bool looksRemote)
    {
        Kind = kind;
        DeviceName = deviceName;
        LooksRemote = looksRemote;
    }

    public DeviceInputKind Kind { get; }
    public string DeviceName { get; }
    public bool LooksRemote { get; }
}
