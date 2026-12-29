using System;

namespace TrayCapture;

internal static class OutputModeSettings
{
    internal static AppSettings Toggle(AppSettings current, Action<AppSettings> persist)
    {
        var draft = current.Clone();
        draft.OutputDestination = current.OutputDestination == ScreenshotDestination.Clipboard
            ? ScreenshotDestination.File : ScreenshotDestination.Clipboard;
        persist(draft);
        return draft;
    }
}
