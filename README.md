# LyraSnap · 弦截屏

A standalone Windows tray screenshot utility by **Lyra Studio**. The Chinese product name is **弦截屏**; the English product name is **LyraSnap**.

天琴工作室（Lyra Studio）出品，海舟（Lyrazhou）制作。联系邮箱：fantasyland@163.com。

**Current version:** `V261225A` (2026-12-25)  
**Target:** Windows 10/11, x64  
**Implementation:** C# / .NET 10 / WinForms + UI Automation

## Features

- Runs quietly from the Windows notification area (system tray).
- Two editable global shortcuts. Defaults: `Ctrl+F12` saves immediately; `Ctrl+Alt+F12` opens region selection.
- Direct capture can save a selected display, the working area (normally excluding the taskbar), all displays, or a preset rectangle.
- Region selection supports dragging a custom rectangle or clicking to select the smallest accessible window, dialog, or panel. A check button confirms; a cross button, `Esc`, or right-click cancels. Individual buttons and text fields are excluded from container targeting.
- Configurable destination, filename template, PNG/JPG format, and JPEG quality. Name collisions never overwrite existing files.
- Optional success beep and a non-activating toast with the full saved path.
- Settings are grouped in a single window. Optional per-user launch at Windows sign-in.

Windows reserves F12 for debuggers, so the two default F12 combinations are recognized with a dedicated low-level keyboard-hook thread. Other shortcuts use the Win32 `RegisterHotKey` API. If another hook or security product intercepts F12, choose a different shortcut.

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

The project compiles on Linux with Windows targeting enabled, but native Windows behavior must be verified on Windows. There is no commercial code-signing certificate in this repository.

## Logic tests

A dependency-free console test project exercises filename formatting and F12 shortcut matching without changing the user's application settings:

```powershell
dotnet run --project .\tests\CoreTests.csproj
```

It uses the same filename formatter, settings model, and F12 key-matching code as the application. It does not simulate desktop capture or verify native Windows UI, global hook installation, display affinity, or real PNG/JPG encoding.

## Filename template tokens

The default template is `Screenshot_{yyyyMMdd}_{HHmmss}_{fff}`. Supported tokens include `{yyyyMMdd}`, `{HHmmss}`, `{fff}`, `{date}`, `{time}`, `{seq}`, and padded forms such as `{seq:0000}`. The selected image format determines the extension. Invalid Windows filename characters, path separators, reserved device names, and trailing dots/spaces are rejected.

## Configuration and privacy

Settings are stored under `%LOCALAPPDATA%\LyraStudio\LyraSnap\settings.json`; logs are written to that directory. Screenshots are saved locally to the destination selected by the user. This application does not upload screenshots.

See [使用说明.md](使用说明.md) for the Chinese user guide and acceptance checklist.

## Version format

Releases use `V` + two-digit year + month + day + a letter. `V261225A` is the first version released on 2026-12-25; the next version on the same date would use `B`.
