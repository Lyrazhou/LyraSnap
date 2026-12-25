using System;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;

namespace TrayCapture;

public enum CaptureMode { FullScreen, WorkingArea, FixedRectangle }
public enum ImageFormatKind { Png, Jpg }

public sealed class HotkeySpec
{
    public bool Ctrl { get; set; } = true;
    public bool Alt { get; set; }
    public bool Shift { get; set; }
    public bool Win { get; set; }
    public Keys Key { get; set; } = Keys.F12;
    public uint Modifiers => (Alt ? 1u : 0) | (Ctrl ? 2u : 0) | (Shift ? 4u : 0) | (Win ? 8u : 0);
    public string Display => (Ctrl ? "Ctrl + " : "") + (Alt ? "Alt + " : "") + (Shift ? "Shift + " : "") + (Win ? "Win + " : "") + Key;
    public HotkeySpec Clone() => (HotkeySpec)MemberwiseClone();
    public bool SameAs(HotkeySpec other) => Modifiers == other.Modifiers && Key == other.Key;
}

public sealed class AppSettings
{
    public HotkeySpec QuickHotkey { get; set; } = new();
    public HotkeySpec RegionHotkey { get; set; } = new() { Alt = true };
    public CaptureMode QuickMode { get; set; } = CaptureMode.FullScreen;
    public string MonitorDeviceName { get; set; } = "";
    public bool AllMonitors { get; set; }
    public int FixedX { get; set; }
    public int FixedY { get; set; }
    public int FixedWidth { get; set; }
    public int FixedHeight { get; set; }
    public Rectangle FixedRectangle => new(FixedX, FixedY, FixedWidth, FixedHeight);
    public string SaveDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "截图");
    public string FilenameTemplate { get; set; } = "Screenshot_{yyyyMMdd}_{HHmmss}_{fff}";
    public ImageFormatKind ImageFormat { get; set; } = ImageFormatKind.Png;
    public int JpegQuality { get; set; } = 92;
    public bool BeepEnabled { get; set; } = true;
    public bool NotificationEnabled { get; set; } = true;
    public int NotificationSeconds { get; set; } = 5;
    public bool StartWithWindows { get; set; }
    public int NextSequence { get; set; } = 1;
    public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this))!;
    public void SetFixedRectangle(Rectangle value) { FixedX = value.X; FixedY = value.Y; FixedWidth = value.Width; FixedHeight = value.Height; }
}

public static class SettingsStore
{
    public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LyraStudio", "LyraSnap");
    public static string FilePath => Path.Combine(DirectoryPath, "settings.json");
    public static string? LoadWarning { get; private set; }
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            var value = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
            value.QuickHotkey ??= new();
            value.RegionHotkey ??= new() { Alt = true };
            if (value.QuickHotkey.Key == Keys.None || value.RegionHotkey.Key == Keys.None || value.QuickHotkey.SameAs(value.RegionHotkey)) throw new InvalidDataException("快捷键配置无效");
            if (!Enum.IsDefined(value.QuickMode) || !Enum.IsDefined(value.ImageFormat)) throw new InvalidDataException("截图模式或图片格式无效");
            if (string.IsNullOrWhiteSpace(value.SaveDirectory)) throw new InvalidDataException("保存目录为空");
            value.JpegQuality = Math.Clamp(value.JpegQuality, 1, 100);
            value.NotificationSeconds = Math.Clamp(value.NotificationSeconds, 2, 20);
            value.NextSequence = Math.Max(1, value.NextSequence);
            return value;
        }
        catch (Exception ex)
        {
            LoadWarning = "设置文件无法读取，已使用默认设置。原文件保留。\n" + ex.Message;
            return new();
        }
    }
    public static void Save(AppSettings value)
    {
        Directory.CreateDirectory(DirectoryPath);
        string temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(value, JsonOptions)); File.Move(temp, FilePath, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
