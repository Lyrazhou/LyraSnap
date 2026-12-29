# Changelog

## V261229A — 2026-12-29

Assembly version: `26.12.29.1`.

- Added mutually exclusive **Save to file** (default) and **Save to clipboard** output modes for direct and confirmed region capture. Clipboard captures copy only the image, write no image file, and do not advance the file sequence counter.
- Added the checked tray item **截图到剪贴板**, synchronized with Settings. Clicking it only switches output mode and persists the change immediately; a save failure restores the previous mode and check mark.
- Retained file options as disabled controls in clipboard mode, with their values restored when returning to file output. Output mode and file settings persist locally across restarts.
- Reused the existing success beep and notification switches. File notifications show the saved path; clipboard notifications show **截图已复制到剪贴板**. Paste with `Ctrl+V` in an image-compatible application; each copy replaces the current clipboard contents. Copy failures report an error without falling back to a file. No long-term clipboard history is maintained.
- Kept the two existing editable screenshot shortcuts and the configuration path `%LOCALAPPDATA%\LyraStudio\LyraSnap\settings.json`. V261225A settings remain compatible; a missing output-mode field defaults to **File**. Exit the old program before replacing the executable.
- Validation scope: Linux cross-compilation and logic tests do not verify real Windows clipboard or GUI behavior. Those remain untested in the Linux environment; final build and test results are recorded separately for the release.

## V261225A — 2026-12-25

- Initial standalone Windows 10/11 x64 tray release by Lyra Studio.
- Added editable direct-capture and region-capture shortcuts, display/working-area/preset-rectangle capture, and region selection with container targeting and confirmation controls.
- Added local PNG/JPG output, filename templates and sequence tokens, collision-safe filenames, optional success beep and path notifications, persistent settings, and per-user launch at Windows sign-in.
- Built with C# / .NET 10 / WinForms + UI Automation, with a self-contained single-file publishing workflow and a dependency-free logic test project.
