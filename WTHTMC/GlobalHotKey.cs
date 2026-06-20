using System.Runtime.InteropServices;

namespace WTHTMC;

internal static class GlobalHotKey
{
    public const int WmHotKey = 0x0312;
    public const int ToggleMonitoringId = 0x5101;
    public const int ToggleVisibilityId = 0x5102;
    public const string ToggleMonitoringText = "Ctrl+Alt+M";
    public const string ToggleVisibilityText = "Ctrl+Alt+H";

    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;

    public static bool Register(IntPtr handle, int id, Keys key, out int errorCode)
    {
        var ok = RegisterHotKey(handle, id, ModControl | ModAlt | ModNoRepeat, (uint)key);
        errorCode = ok ? 0 : Marshal.GetLastWin32Error();
        return ok;
    }

    public static void Unregister(IntPtr handle, int id)
    {
        UnregisterHotKey(handle, id);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
