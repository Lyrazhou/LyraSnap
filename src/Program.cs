using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TrayCapture;

internal static class ProductInfo
{
    internal const string Name = "弦截屏 LyraSnap";
    internal const string EnglishName = "LyraSnap";
    internal const string Version = "V261229A";
    internal const string ReleaseDate = "2026-12-29";
    internal const string Studio = "天琴工作室（Lyra Studio）出品";
    internal const string Creator = "海舟（Lyrazhou）制作";
    internal const string Email = "fantasyland@163.com";
}

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetDefaultFont(new Font("Microsoft YaHei UI", 9f));
        string sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        using var mutex = new Mutex(true, "Local\\LyraStudio.LyraSnap." + sid, out bool first);
        if (!first)
        {
            MessageBox.Show("弦截屏已在系统托盘运行。\n请双击托盘图标打开设置。", ProductInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Platform.Log(e.Exception);
            MessageBox.Show("操作未完成：" + e.Exception.Message, ProductInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) Platform.Log(ex); };
        try { using var context = new CaptureContext(args); Application.Run(context); }
        catch (Exception ex) { Platform.Log(ex); MessageBox.Show("弦截屏无法启动：" + ex.Message, ProductInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally { mutex.ReleaseMutex(); }
    }
}

internal sealed class CaptureContext : ApplicationContext
{
    private AppSettings _settings;
    private readonly Control _dispatcher = new();
    private readonly HotkeyWindow _hotkeys = new();
    private readonly NotifyIcon _tray;
    private readonly Icon _icon;
    private readonly ContextMenuStrip _menu = new();
    private readonly ToolStripMenuItem _quickItem, _regionItem, _settingsItem, _exitItem;
    private readonly ToolStripMenuItem _clipboardItem;
    private SaveToast? _toast;
    private SettingsForm? _settingsForm;
    private bool _busy, _settingsOpen, _disposed;
    private string? _startupHotkeyError;

    internal CaptureContext(string[] args)
    {
        bool fresh = !File.Exists(SettingsStore.FilePath);
        _settings = SettingsStore.Load();
        _ = _dispatcher.Handle;
        _icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? (Icon)SystemIcons.Application.Clone();
        var name = new ToolStripMenuItem(ProductInfo.Name + "  " + ProductInfo.Version) { Enabled = false };
        _quickItem = new ToolStripMenuItem("直接截图", null, (_, _) => CaptureNow(false));
        _regionItem = new ToolStripMenuItem("选择区域截图", null, (_, _) => CaptureNow(true));
        _clipboardItem = new ToolStripMenuItem("截图到剪贴板", null, (_, _) => ToggleClipboardOutput()) { CheckOnClick = false };
        _settingsItem = new ToolStripMenuItem("设置…", null, (_, _) => OpenSettings());
        var about = new ToolStripMenuItem("关于弦截屏 / LyraSnap…", null, (_, _) => ShowAbout());
        _exitItem = new ToolStripMenuItem("退出", null, (_, _) => ExitThread());
        _menu.Items.AddRange(new ToolStripItem[] { name, new ToolStripSeparator(), _quickItem, _regionItem, new ToolStripSeparator(), _clipboardItem, _settingsItem, about, new ToolStripSeparator(), _exitItem });
        _tray = new NotifyIcon { Icon = _icon, Text = ProductInfo.Name + " " + ProductInfo.Version, ContextMenuStrip = _menu, Visible = true };
        _tray.MouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenSettings(); };
        _hotkeys.HotkeyPressed += id => { if (id == Platform.QuickId) CaptureNow(false); else if (id == Platform.RegionId) CaptureNow(true); };
        _startupHotkeyError = RegisterPair(_settings);
        RefreshMenu();
        _dispatcher.BeginInvoke(new Action(() =>
        {
            if (SettingsStore.LoadWarning != null) MessageBox.Show(SettingsStore.LoadWarning, ProductInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            if (_startupHotkeyError != null)
            {
                MessageBox.Show(_startupHotkeyError + "\n请修改快捷键；仍可通过托盘菜单截图。", ProductInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                OpenSettings();
            }
            else if (fresh && !Array.Exists(args, a => a == "--background")) OpenSettings();
        }));
    }
    private string? RegisterPair(AppSettings settings)
    {
        _hotkeys.Unregister();
        if (!_hotkeys.Register(Platform.QuickId, settings.QuickHotkey))
            return "无法启用直接截图快捷键 " + settings.QuickHotkey.Display + "，可能被其他程序占用或受系统安全策略限制。";
        if (!_hotkeys.Register(Platform.RegionId, settings.RegionHotkey))
        {
            _hotkeys.Unregister();
            return "无法启用区域截图快捷键 " + settings.RegionHotkey.Display + "，可能被其他程序占用或受系统安全策略限制。";
        }
        return null;
    }
    private void RefreshMenu()
    {
        _quickItem.Text = "直接截图    " + _settings.QuickHotkey.Display;
        _regionItem.Text = "选择区域截图    " + _settings.RegionHotkey.Display;
        _quickItem.Enabled = _regionItem.Enabled = !_busy && !_settingsOpen;
        _clipboardItem.Checked = _settings.OutputDestination == ScreenshotDestination.Clipboard;
        _clipboardItem.Enabled = !_busy && !_settingsOpen;
        _tray.Text = ProductInfo.Name + " " + ProductInfo.Version + (_clipboardItem.Checked ? " · 剪贴板" : " · 文件");
        _settingsItem.Enabled = !_busy;
        _exitItem.Enabled = !_busy;
    }
    private void ToggleClipboardOutput()
    {
        if (_busy || _settingsOpen || _disposed) return;
        try
        {
            // Save first: if disk persistence fails, both the active mode and checkmark stay unchanged.
            _settings = OutputModeSettings.Toggle(_settings, SettingsStore.Save);
        }
        catch (Exception ex)
        {
            Platform.Log(ex);
            ShowToast("输出方式未切换", "本地设置保存失败，仍使用原输出方式。\r\n" + ex.Message, true, 8);
        }
        RefreshMenu();
    }
    private async void CaptureNow(bool region)
    {
        if (_busy || _settingsOpen || _disposed) return;
        _busy = true;
        RefreshMenu();
        _toast?.Close();
        _toast = null;
        // Context menus and our previous toast must disappear before freezing the desktop.
        _menu.Close();
        try
        {
            // Yield one message-loop turn and wait for desktop composition, never ask for input.
            await Task.Delay(80);
            Platform.DwmFlush();
            using Bitmap? screenshot = region ? CaptureSelected() : Platform.Capture(Platform.QuickBounds(_settings));
            if (screenshot == null) return;
            AppSettings saveSettings = _settings;
            CaptureOutputResult output = await CaptureOutput.WriteAsync(screenshot, saveSettings,
                (image, settings) => Task.Run(() => CaptureWriter.Save(image, settings)), ClipboardWriter.CopyAsync);
            string? persistenceWarning = null;
            if (output.Destination == ScreenshotDestination.File)
            {
                try { SettingsStore.Save(saveSettings); }
                catch (Exception ex) { Platform.Log(ex); persistenceWarning = "截图已保存，但序号设置未能写入。"; }
            }
            if (saveSettings.BeepEnabled) _ = Task.Run(Platform.ShortBeep);
            if (saveSettings.NotificationEnabled)
            {
                if (output.Destination == ScreenshotDestination.Clipboard)
                    ShowToast("截图已复制到剪贴板", "可按 Ctrl+V 粘贴到支持图片的应用。本次未保存图片文件。", false, saveSettings.NotificationSeconds);
                else ShowToast("截图已保存至", output.SavedPath!, false, saveSettings.NotificationSeconds);
            }
            if (persistenceWarning != null) ShowToast(persistenceWarning, output.SavedPath!, true, 8);
        }
        catch (Exception ex)
        {
            Platform.Log(ex);
            bool clipboard = _settings.OutputDestination == ScreenshotDestination.Clipboard;
            ShowToast(clipboard ? "截图复制失败" : "截图保存失败",
                ex.Message + (clipboard ? "\r\n本次未保存图片文件。" : "\r\n目标目录：" + _settings.SaveDirectory), true, 8);
        }
        finally { _busy = false; if (!_disposed) RefreshMenu(); }
    }
    private Bitmap? CaptureSelected()
    {
        Rectangle desktop = SystemInformation.VirtualScreen;
        using Bitmap frozen = Platform.Capture(desktop);
        using var overlay = new SelectionOverlay(frozen, desktop);
        if (overlay.ShowDialog() != DialogResult.OK || !overlay.SelectedRegion.HasValue) return null;
        Rectangle selection = Rectangle.Intersect(desktop, overlay.SelectedRegion.Value);
        if (selection.Width < 2 || selection.Height < 2) return null;
        Rectangle source = new(selection.X - desktop.X, selection.Y - desktop.Y, selection.Width, selection.Height);
        return frozen.Clone(source, PixelFormat.Format32bppArgb);
    }
    private Rectangle? PickFixedRectangle()
    {
        if (_disposed) return null;
        _toast?.Close(); _toast = null;
        _menu.Close();
        Platform.DwmFlush();
        Rectangle desktop = SystemInformation.VirtualScreen;
        using Bitmap frozen = Platform.Capture(desktop);
        using var overlay = new SelectionOverlay(frozen, desktop, rectangleOnly: true);
        return overlay.ShowDialog() == DialogResult.OK ? overlay.SelectedRegion : null;
    }
    private void OpenSettings()
    {
        if (_busy || _disposed) return;
        if (_settingsOpen) { _settingsForm?.Activate(); return; }
        _settingsOpen = true;
        RefreshMenu();
        try
        {
            using var form = new SettingsForm(_settings, PickFixedRectangle, ValidateAndApply);
            _settingsForm = form;
            form.Icon = _icon;
            form.ShowDialog();
        }
        catch (Exception ex) { Platform.Log(ex); MessageBox.Show(ex.Message, "设置未完成", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally { _settingsForm = null; _settingsOpen = false; RefreshMenu(); }
    }
    private string? ValidateAndApply(AppSettings draft)
    {
        if (draft.QuickHotkey.Key == Keys.None || draft.RegionHotkey.Key == Keys.None) return "请选择两个快捷键。";
        if (draft.QuickHotkey.SameAs(draft.RegionHotkey)) return "两个截图快捷键不能相同。";
        if (!Enum.IsDefined(draft.OutputDestination)) return "请选择截图输出方式。";
        if (draft.OutputDestination == ScreenshotDestination.File)
        {
            string? validation = CaptureWriter.Validate(draft);
            if (validation != null) return validation;
        }
        try { _ = Platform.QuickBounds(draft); }
        catch (Exception ex) { return ex.Message; }
        // Do not accidentally reuse the stale sequence number from a settings draft.
        draft.NextSequence = _settings.NextSequence;
        AppSettings old = _settings;
        string? registrationError = RegisterPair(draft);
        if (registrationError != null)
        {
            string? restoreError = RegisterPair(old);
            return registrationError + (restoreError != null ? "\n原快捷键恢复失败，请重新保存设置。" : "\n原设置保持不变。");
        }
        try
        {
            // Clipboard mode never probes or creates the screenshot directory.
            if (draft.OutputDestination == ScreenshotDestination.File)
            {
                Directory.CreateDirectory(draft.SaveDirectory);
                string probe = Path.Combine(draft.SaveDirectory, ".lyrasnap-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            }
            Platform.SetStartup(draft.StartWithWindows);
            SettingsStore.Save(draft);
            _settings = draft;
            _startupHotkeyError = null;
            RefreshMenu();
            return null;
        }
        catch (Exception ex)
        {
            Platform.Log(ex);
            string? restoreError = RegisterPair(old);
            try { Platform.SetStartup(old.StartWithWindows); } catch (Exception rollback) { Platform.Log(rollback); }
            return "设置未保存：" + ex.Message + (restoreError != null ? "\n原快捷键恢复失败，请重新保存设置。" : "");
        }
    }
    private void ShowToast(string title, string text, bool error, int seconds)
    {
        if (_disposed) return;
        _toast?.Close();
        _toast = new SaveToast(title, text, error, seconds, Screen.PrimaryScreen ?? Screen.AllScreens[0]);
        _toast.Show();
    }
    private void ShowAbout()
    {
        MessageBox.Show(ProductInfo.Name + "  " + ProductInfo.Version + "\n发布日期：" + ProductInfo.ReleaseDate + "\n\n" + ProductInfo.Studio + "\n" + ProductInfo.Creator + "\n" + ProductInfo.Email + "\n\nCtrl + F12：直接截图（默认）\nCtrl + Alt + F12：区域截图（默认）\n单击框选窗体/对话框/面板，拖拽选择矩形。\n选择后点击打勾或 Enter 输出；打叉、Esc 或右键取消。\n\n设置或托盘菜单可选择输出到文件或剪贴板。\n关闭设置窗口后仍在托盘运行。通过“退出”结束程序。", "关于弦截屏 / LyraSnap", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
    protected override void ExitThreadCore()
    {
        _tray.Visible = false;
        base.ExitThreadCore();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _toast?.Close();
            _hotkeys.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            _menu.Dispose();
            _icon.Dispose();
            _dispatcher.Dispose();
        }
        base.Dispose(disposing);
    }
}
