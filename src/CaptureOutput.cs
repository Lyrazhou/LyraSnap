using System;
using System.Threading.Tasks;

namespace TrayCapture;

internal sealed record CaptureOutputResult(ScreenshotDestination Destination, string? SavedPath);

internal static class CaptureOutput
{
    // The application supplies native Windows/file adapters. Tests use delegates without a desktop.
    internal static async Task<CaptureOutputResult> WriteAsync<TImage>(TImage image, AppSettings settings,
        Func<TImage, AppSettings, Task<string>> saveFile, Func<TImage, Task> copyImage)
    {
        switch (settings.OutputDestination)
        {
            case ScreenshotDestination.Clipboard:
                await copyImage(image);
                return new(ScreenshotDestination.Clipboard, null);
            case ScreenshotDestination.File:
                string path = await saveFile(image, settings);
                return new(ScreenshotDestination.File, path);
            default:
                throw new InvalidOperationException("截图输出方式无效，请在设置中重新选择。");
        }
    }
}
