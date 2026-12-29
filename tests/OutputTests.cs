using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using TrayCapture;

internal static class OutputTests
{
    internal static void Run(Action<string, Action> check)
    {
        void Equal<T>(T expected, T actual) { if (!Equals(expected, actual)) throw new Exception($"expected [{expected}], actual [{actual}]"); }
        void True(bool value) { if (!value) throw new Exception("condition false"); }
        check("output defaults to file", () => Equal(ScreenshotDestination.File, new AppSettings().OutputDestination));
        check("clipboard output does not call file adapter or advance sequence", () =>
        {
            var settings = new AppSettings { OutputDestination = ScreenshotDestination.Clipboard, NextSequence = 17, SaveDirectory = "invalid", FilenameTemplate = "{invalid}" };
            int copies = 0;
            var result = CaptureOutput.WriteAsync("pixels", settings,
                (_, _) => throw new Exception("file adapter must not run"),
                image => { Equal("pixels", image); copies++; return Task.CompletedTask; }).GetAwaiter().GetResult();
            Equal(1, copies); Equal(17, settings.NextSequence); Equal<string?>(null, result.SavedPath);
            Equal(ScreenshotDestination.Clipboard, result.Destination);
        });
        check("file output does not touch clipboard", () =>
        {
            var settings = new AppSettings(); int saves = 0;
            var result = CaptureOutput.WriteAsync("pixels", settings,
                (image, s) => { Equal("pixels", image); True(ReferenceEquals(settings, s)); saves++; s.NextSequence++; return Task.FromResult("shot.png"); },
                _ => throw new Exception("clipboard adapter must not run")).GetAwaiter().GetResult();
            Equal(1, saves); Equal(2, settings.NextSequence); Equal("shot.png", result.SavedPath);
            Equal(ScreenshotDestination.File, result.Destination);
        });
        check("clipboard failure never falls back to file", () =>
        {
            int files = 0; var failure = new IOException("clipboard busy");
            var settings = new AppSettings { OutputDestination = ScreenshotDestination.Clipboard, NextSequence = 22 };
            try
            {
                CaptureOutput.WriteAsync("pixels", settings, (_, _) => { files++; return Task.FromResult("unexpected"); },
                    _ => Task.FromException(failure)).GetAwaiter().GetResult();
                throw new Exception("failure not propagated");
            }
            catch (IOException ex) { True(ReferenceEquals(failure, ex)); }
            Equal(0, files); Equal(22, settings.NextSequence);
        });
        check("file failure never falls back to clipboard", () =>
        {
            int copies = 0;
            try
            {
                CaptureOutput.WriteAsync("pixels", new AppSettings(), (_, _) => Task.FromException<string>(new IOException("disk full")),
                    _ => { copies++; return Task.CompletedTask; }).GetAwaiter().GetResult();
                throw new Exception("failure not propagated");
            }
            catch (IOException) { }
            Equal(0, copies);
        });
        check("invalid output writes neither destination", () =>
        {
            int files = 0, copies = 0;
            try
            {
                CaptureOutput.WriteAsync("pixels", new AppSettings { OutputDestination = (ScreenshotDestination)99 },
                    (_, _) => { files++; return Task.FromResult("unexpected"); }, _ => { copies++; return Task.CompletedTask; }).GetAwaiter().GetResult();
                throw new Exception("invalid destination allowed");
            }
            catch (InvalidOperationException) { }
            Equal(0, files); Equal(0, copies);
        });
        check("output routing waits for async clipboard completion", () =>
        {
            var completion = new TaskCompletionSource();
            var output = CaptureOutput.WriteAsync("pixels", new AppSettings { OutputDestination = ScreenshotDestination.Clipboard },
                (_, _) => throw new Exception("unexpected file save"), _ => completion.Task);
            True(!output.IsCompleted); completion.SetResult();
            Equal(ScreenshotDestination.Clipboard, output.GetAwaiter().GetResult().Destination);
        });
        check("clipboard selection survives model clone", () =>
        {
            var s = new AppSettings { OutputDestination = ScreenshotDestination.Clipboard };
            var clone = s.Clone(); Equal(s.OutputDestination, clone.OutputDestination);
            clone.OutputDestination = ScreenshotDestination.File; Equal(ScreenshotDestination.Clipboard, s.OutputDestination);
        });
        check("tray toggle saves before returning without changing original", () =>
        {
            var current = new AppSettings { SaveDirectory = "C:\\Screenshots", FilenameTemplate = "图_{seq}", NextSequence = 42 };
            int writes = 0;
            var updated = OutputModeSettings.Toggle(current, draft => { writes++; Equal(ScreenshotDestination.Clipboard, draft.OutputDestination); Equal(ScreenshotDestination.File, current.OutputDestination); });
            Equal(1, writes); Equal(ScreenshotDestination.File, current.OutputDestination); Equal(ScreenshotDestination.Clipboard, updated.OutputDestination);
            Equal(current.SaveDirectory, updated.SaveDirectory); Equal(current.FilenameTemplate, updated.FilenameTemplate); Equal(42, updated.NextSequence);
            Equal(ScreenshotDestination.File, OutputModeSettings.Toggle(updated, _ => { }).OutputDestination);
        });
        check("tray toggle persistence failure keeps original mode", () =>
        {
            var current = new AppSettings();
            try { OutputModeSettings.Toggle(current, _ => throw new IOException("read-only")); throw new Exception("failure hidden"); }
            catch (IOException) { }
            Equal(ScreenshotDestination.File, current.OutputDestination);
        });

        // Use a private temp directory, never %LOCALAPPDATA% application settings.
        string root = Path.Combine(Path.GetTempPath(), "LyraSnap-core-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(root, "settings.json");
        try
        {
            check("missing config defaults to file without writing", () => { Equal(ScreenshotDestination.File, SettingsStore.LoadFrom(path).OutputDestination); True(!Directory.Exists(root)); });
            check("persist clipboard output and all file preferences", () =>
            {
                var s = new AppSettings { OutputDestination = ScreenshotDestination.Clipboard, SaveDirectory = "D:\\中文截图", FilenameTemplate = "会议_{date}_{seq:0000}", ImageFormat = ImageFormatKind.Jpg, JpegQuality = 83, BeepEnabled = false, NotificationEnabled = false, NextSequence = 27 };
                s.SetFixedRectangle(new System.Drawing.Rectangle(-1200, 20, 900, 600));
                SettingsStore.SaveTo(s, path); var loaded = SettingsStore.LoadFrom(path);
                Equal(s.OutputDestination, loaded.OutputDestination); Equal(s.SaveDirectory, loaded.SaveDirectory); Equal(s.FilenameTemplate, loaded.FilenameTemplate);
                Equal(s.ImageFormat, loaded.ImageFormat); Equal(83, loaded.JpegQuality); Equal(false, loaded.BeepEnabled); Equal(false, loaded.NotificationEnabled);
                Equal(s.FixedRectangle, loaded.FixedRectangle); Equal(27, loaded.NextSequence); Equal("Ctrl + F12", loaded.QuickHotkey.Display); Equal("Ctrl + Alt + F12", loaded.RegionHotkey.Display);
                True(!Directory.EnumerateFiles(root, "*.tmp").Any());
            });
            check("legacy config missing output defaults file and preserves settings", () =>
            {
                File.WriteAllText(path, "{\"SaveDirectory\":\"C:\\\\Legacy\",\"FilenameTemplate\":\"old_{seq}\",\"NextSequence\":34}");
                var s = SettingsStore.LoadFrom(path); Equal(ScreenshotDestination.File, s.OutputDestination); Equal("C:\\Legacy", s.SaveDirectory); Equal(34, s.NextSequence); Equal("old_{seq}", s.FilenameTemplate);
            });
            check("invalid new mode falls back without resetting old preferences", () =>
            {
                File.WriteAllText(path, "{\"OutputDestination\":999,\"SaveDirectory\":\"C:\\\\Retained\",\"NextSequence\":7}");
                var s = SettingsStore.LoadFrom(path); Equal(ScreenshotDestination.File, s.OutputDestination); Equal("C:\\Retained", s.SaveDirectory); Equal(7, s.NextSequence);
            });
            check("clipboard config accepts inactive empty file directory", () =>
            {
                SettingsStore.SaveTo(new AppSettings { OutputDestination = ScreenshotDestination.Clipboard, SaveDirectory = "" }, path);
                Equal(ScreenshotDestination.Clipboard, SettingsStore.LoadFrom(path).OutputDestination); Equal<string?>(null, SettingsStore.LoadWarning);
            });
            check("file output switch persists for next start", () =>
            {
                SettingsStore.SaveTo(new AppSettings { OutputDestination = ScreenshotDestination.File }, path);
                Equal(ScreenshotDestination.File, SettingsStore.LoadFrom(path).OutputDestination);
            });
            check("bounded settings values normalized", () =>
            {
                SettingsStore.SaveTo(new AppSettings { JpegQuality = 700, NotificationSeconds = -5, NextSequence = 0 }, path);
                var s = SettingsStore.LoadFrom(path); Equal(100, s.JpegQuality); Equal(2, s.NotificationSeconds); Equal(1, s.NextSequence);
            });
            check("corrupt settings recover and preserve original", () =>
            {
                File.WriteAllText(path, "{broken"); Equal(ScreenshotDestination.File, SettingsStore.LoadFrom(path).OutputDestination);
                Equal("{broken", File.ReadAllText(path)); True(SettingsStore.LoadWarning != null);
            });
            check("successful reload clears stale warning", () =>
            {
                SettingsStore.SaveTo(new AppSettings(), path); SettingsStore.LoadFrom(path); Equal<string?>(null, SettingsStore.LoadWarning);
            });
            check("failed persistence leaves old settings unchanged and cleans temp", () =>
            {
                // A directory at destination is a deterministic write failure on Linux and Windows.
                string directoryTarget = Path.Combine(root, "blocked"); Directory.CreateDirectory(directoryTarget);
                try { SettingsStore.SaveTo(new AppSettings(), directoryTarget); throw new Exception("failure hidden"); }
                catch (IOException) { }
                True(Directory.Exists(directoryTarget)); True(!Directory.EnumerateFiles(root, "*.tmp").Any());
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
