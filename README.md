# LyraSnap · 弦截屏

A standalone Windows tray screenshot utility by **Lyra Studio**. The Chinese product name is **弦截屏**; the English product name is **LyraSnap**.

天琴工作室（Lyra Studio）出品，海舟（Lyrazhou）制作。联系邮箱：fantasyland@163.com。

**Current version:** `V261229A` (2026-12-29)

**Assembly version:** `26.12.29.1`

**Target:** Windows 10/11, x64

**Implementation:** C# / .NET 10 / WinForms + UI Automation

## Features

- Runs quietly from the Windows notification area (system tray).
- Retains two editable global shortcuts: `Ctrl+F12` captures immediately; `Ctrl+Alt+F12` opens region selection.
- Direct capture supports a selected display, the working area (normally excluding the taskbar), all displays, or a preset rectangle.
- Region selection supports dragging a custom rectangle or clicking to select the smallest accessible window, dialog, or panel. A check button or `Enter` confirms; a cross button, `Esc`, or right-click cancels. Individual buttons and text fields are excluded from container targeting.
- Mutually exclusive screenshot output options: **Save to file** (default) or **Save to clipboard**.
- Configurable destination, filename template, PNG/JPG format, and JPEG quality for file output. Name collisions never overwrite existing files.
- Optional success beep and a non-activating success toast for either output mode.
- Settings are grouped in a single window and restored on restart. Optional per-user launch at Windows sign-in.

Windows reserves F12 for debuggers, so the two default F12 combinations are recognized with a dedicated low-level keyboard-hook thread. Other shortcuts use the Win32 `RegisterHotKey` API. If another hook or security product intercepts F12, choose a different shortcut.

## Screenshot output

Choose **保存到文件** (Save to file) or **保存到剪贴板** (Save to clipboard) in Settings. The same output mode applies to direct capture and confirmed region capture. In clipboard mode, a successful capture copies only the image: it does not write an image file or advance the file sequence counter. File-related controls remain visible but disabled; their saved values are retained and restored when switching back to file output.

The tray menu item **截图到剪贴板** reflects the saved output mode with its check mark. Clicking it only switches between clipboard and file output; it does not take a screenshot. A tray switch is persisted immediately. If saving the setting fails, the previous mode and check mark are restored and an error is shown.

After copying, press `Ctrl+V` in an application that accepts images. A new copy replaces the current clipboard contents. LyraSnap does not maintain a long-term clipboard history. If copying fails, it reports an error without falling back to an image file or advancing the file sequence counter.

The existing beep and notification switches apply to successful captures in both modes and remain independent. A file-output notification includes the saved path; a clipboard-output notification says **截图已复制到剪贴板**. A failed capture does not produce a success beep.

## Build

Install the .NET 10 SDK, then build from the repository root:

```powershell
dotnet build .\src\TrayCapture.csproj -c Release -r win-x64
```

Publish a self-contained single-file executable:

```powershell
dotnet publish .\src\TrayCapture.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -p:EnableCompressionInSingleFile=true -o .\artifacts\win-x64
```

The project supports cross-compilation on Linux with Windows targeting enabled. There is no commercial code-signing certificate in this repository.

## Logic tests and Windows validation

Run the dependency-free console test project without changing the user's application settings:

```powershell
dotnet run --project .\tests\CoreTests.csproj
```

It uses shared application logic, including the filename formatter, settings model, and F12 key matching. Linux cross-compilation and logic tests do not exercise native Windows desktop capture, GUI behavior, global hook installation, display affinity, real PNG/JPG encoding, or clipboard interoperability. Real Windows clipboard and GUI behavior have not been tested in the Linux build environment; use the Windows acceptance checklist in the Chinese guide. Final build and test results belong in the release validation record.

## Filename template tokens

The default template is `Screenshot_{yyyyMMdd}_{HHmmss}_{fff}`. Supported tokens include `{yyyyMMdd}`, `{HHmmss}`, `{fff}`, `{date}`, `{time}`, `{seq}`, and padded forms such as `{seq:0000}`. The selected image format determines the extension. Invalid Windows filename characters, path separators, reserved device names, and trailing dots/spaces are rejected. Clipboard captures do not consume a file sequence number.

## Configuration and privacy

Settings remain at `%LOCALAPPDATA%\LyraStudio\LyraSnap\settings.json`; logs are written to that directory. The output mode and file options, including destination, filename template, format, and JPEG quality, are saved locally and restored on restart. File settings are retained even while clipboard output is selected.

In file mode, screenshots are saved locally to the destination selected by the user. In clipboard mode, images are copied to the Windows clipboard without an image file. This application does not upload screenshots or maintain a long-term clipboard history.

## Upgrade

Exit the old program from its tray menu before replacing `LyraSnap.exe`, then start the new executable. Existing `V261225A` settings remain compatible at the same configuration path. Older settings without an output-mode field default to **File**, preserving the previous save-to-file behavior.

See [使用说明.md](使用说明.md) for the Chinese user guide and acceptance checklist, and [CHANGELOG.md](CHANGELOG.md) for release changes.

## Version format

Releases use `V` + two-digit year + month + day + a letter. `V261229A` is the first version released on 2026-12-29; the next version on the same date would use `B`.
