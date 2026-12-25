using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TrayCapture;

internal static class Platform
{
    public const int WmHotkey = 0x0312;
    public const int QuickId = 1101, RegionId = 1102;
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] internal static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Beep(uint frequency, uint duration);
    [DllImport("user32.dll")] private static extern bool MessageBeep(uint type);
    [DllImport("dwmapi.dll")] internal static extern int DwmFlush();

    internal static void ShortBeep()
    {
        try { if (!Beep(1400, 65)) MessageBeep(0xFFFFFFFF); } catch { }
    }
    internal static void SetStartup(bool enabled)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
        if (enabled)
        {
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("无法取得程序路径。");
            key.SetValue("LyraSnap", "\"" + exe + "\" --background");
        }
        else key.DeleteValue("LyraSnap", false);
    }
    internal static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.DirectoryPath);
            string path = Path.Combine(SettingsStore.DirectoryPath, "error.log");
            if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) File.Move(path, path + ".old", true);
            File.AppendAllText(path, DateTime.Now.ToString("O") + " " + ex + Environment.NewLine);
        }
        catch { }
    }
    internal static Bitmap Capture(Rectangle bounds)
    {
        if (bounds.Width < 1 || bounds.Height < 1) throw new InvalidOperationException("截图范围无效。");
        var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }
    internal static Rectangle QuickBounds(AppSettings settings)
    {
        if (settings.QuickMode == CaptureMode.FixedRectangle)
        {
            Rectangle rect = settings.FixedRectangle;
            if (rect.Width < 2 || rect.Height < 2 || !SystemInformation.VirtualScreen.Contains(rect))
                throw new InvalidOperationException("预设矩形不在当前桌面范围内，请在设置中重新框选。");
            if (!Array.Exists(Screen.AllScreens, s => s.Bounds.IntersectsWith(rect)))
                throw new InvalidOperationException("预设矩形没有覆盖任何显示器。");
            return rect;
        }
        if (settings.QuickMode == CaptureMode.FullScreen && settings.AllMonitors) return SystemInformation.VirtualScreen;
        Screen screen = Array.Find(Screen.AllScreens, s => s.DeviceName == settings.MonitorDeviceName) ?? Screen.PrimaryScreen ?? Screen.AllScreens[0];
        return settings.QuickMode == CaptureMode.WorkingArea ? screen.WorkingArea : screen.Bounds;
    }
}

internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    private F12HotkeyHook? _f12Hook;
    internal event Action<int>? HotkeyPressed;
    internal HotkeyWindow() { CreateHandle(new CreateParams { Caption = "LyraSnap.Hotkeys", Parent = new IntPtr(-3) }); }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Platform.WmHotkey) HotkeyPressed?.Invoke(m.WParam.ToInt32());
        base.WndProc(ref m);
    }
    internal bool Register(int id, HotkeySpec key)
    {
        // Microsoft reserves F12 for debuggers; do not rely on RegisterHotKey for this key.
        if (key.Key == Keys.F12)
        {
            _f12Hook ??= new F12HotkeyHook(Handle);
            return _f12Hook.Bind(id, key.Modifiers);
        }
        return Platform.RegisterHotKey(Handle, id, key.Modifiers | 0x4000u, (uint)key.Key);
    }
    internal void Unregister()
    {
        _f12Hook?.Clear();
        Platform.UnregisterHotKey(Handle, Platform.QuickId);
        Platform.UnregisterHotKey(Handle, Platform.RegionId);
    }
    public void Dispose() { Unregister(); _f12Hook?.Dispose(); DestroyHandle(); }
}
