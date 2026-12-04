<img src="assets/icon.svg" width="64" height="64" alt="">

# WPM Tracker

A native Windows desktop app (.NET 9 / WPF) that quietly measures your typing speed (WPM) across any application while filtering out short typing snippets and mouse clicks, archiving every valid burst, and graphing your speed over time.

## Features

- **Privacy-First Global Tracking:** Uses low-level Windows keyboard and mouse hooks (`WH_KEYBOARD_LL` / `WH_MOUSE_LL`) to measure timing and word boundaries only—it never logs or stores what you type.
- **Smart Short-Burst & Click Filtering:**
  - **Minimum 3-word filter (configurable):** Typing fewer than 3 continuous words at a time is automatically filtered out.
  - **Mouse-click filtering (configurable):** Any mouse click immediately ends the current burst so click delays are never measured and short snippets separated by clicks are dropped. An optional strict mode also discards 3+ word bursts if they end with a click instead of a natural pause.
  - **Shortcut & noise protection:** Ignores held-key auto-repeats, synthetic/injected macros, Ctrl/Alt/Win shortcuts, and idle pause time.
- **Persistent Archive:** Every valid burst is immediately appended to a crash-safe JSONL archive at `%LOCALAPPDATA%\WpmTracker\typing_archive.jsonl`, viewable inside the app with one-click **CSV export**, folder shortcut, and item deletion.
- **Interactive Speed Chart:** Graphs your WPM across **Today**, **7D**, **30D**, and **All Time**, with **Bursts** and **Daily Avg** (with min–max range bands) views, moving-average trend line, and hover tooltips.
- **Background System Tray Mode:** Minimizes to the Windows system tray when closed so tracking continues quietly in the background.

## Requirements

- **OS:** Windows 10 or Windows 11
- **SDK:** [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) (`winget install Microsoft.DotNet.SDK.9`)

## Quick Install & Run (Windows)

```powershell
git clone https://github.com/ZackHanson/wpm-tracker.git
cd wpm-tracker
dotnet build WpmTracker.sln -c Release
.\launch.bat
```

Or run directly with the .NET CLI:

```powershell
dotnet run --project src/WpmTracker.App/WpmTracker.App.csproj -c Release
```

### Build a Standalone `.exe` (Optional)

To compile a single self-contained executable (no .NET runtime needed after building) that you can pin or copy anywhere (including `shell:startup` to launch at login):

```powershell
dotnet publish src/WpmTracker.App/WpmTracker.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o publish
```

The standalone binary will be created at `publish\WpmTracker.exe`.

## Running Tests

```powershell
dotnet run --project tests/WpmTracker.Core.Tests/WpmTracker.Core.Tests.csproj
```

## Platform Notes (Linux / Omarchy / macOS)

- `src/WpmTracker.App/` is **Windows-only** (`net9.0-windows`, WPF/WinForms + Win32 `WH_KEYBOARD_LL` / `WH_MOUSE_LL` hooks).
- `src/WpmTracker.Core/` is **cross-platform (`net9.0`)** with zero Windows dependencies. If you or your AI assistant want to port this to Linux/Wayland (such as Omarchy / Arch + Hyprland), `WpmTracker.Core` can be reused directly alongside a Linux `evdev` (`/dev/input/event*`) input listener and UI (e.g., Avalonia, web dashboard, or TUI).

## Project Structure

- `src/WpmTracker.Core/` — Typing burst engine, filtering rules, JSONL/CSV archive store, and analytics.
- `src/WpmTracker.App/` — Native WPF dashboard, interactive WPM chart control, Win32 global input hooks, and system tray integration.
- `tests/WpmTracker.Core.Tests/` — Automated tests for word filtering, mouse-click filtering, backspaces, archive persistence, and chart analytics.
