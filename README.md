# WindowSwitcher

A lightweight Windows background tray utility for switching between windows and launching applications using Visual Studio-style two-step key chords (e.g., `Ctrl+A, S`), configured via a Lua script.

## Features

* **Two-Step Key Chords:** Bind any `Modifier + Key, SecondKey` sequence (e.g., `Ctrl+A, S` to focus Sublime Text) without losing standard single shortcuts.
* **Non-Blocking Fallback:** Releasing the modifier key (or pressing the prefix key twice, like `Ctrl+A, A`) immediately passes the original shortcut (`Ctrl+A`) to the active window.
* **Layout-Independent:** Uses low-level virtual key codes (`WH_KEYBOARD_LL`), so hotkeys work identically across English, Russian, and other keyboard layouts.
* **Auto-Launch & Elevation:** Automatically launches the target application if it is not running yet, with optional administrator privileges (`admin = true`).
* **Window Cycling:** Repeatedly triggering a chord cycles through all open windows of the same process.
* **Lua Configuration with Hot-Reload:** Powered by [MoonSharp](https://moonsharp.org). Changes to `config.lua` are detected and applied automatically on save.
* **Windows Autostart:** Toggle startup with Windows either from `config.lua` or directly via the system tray menu.

## Configuration (`config.lua`)

Place `config.lua` in the same directory as `WindowSwitcher.exe` (a default template is created automatically on first run):

```lua
-- Start automatically with Windows (true / false)
autostart = false

-- Timeout in milliseconds to wait for the second key
chord_timeout_ms = 500

-- Format: ["Modifier+FirstKey, SecondKey"] = { process, title, path, admin }
-- Supported modifiers: Ctrl, Alt, Shift
bindings = {
    ["Ctrl+A, S"] = {
        process = "sublime_text",
        title = "",
        path = [[C:\Program Files\Sublime Text\sublime_text.exe]],
        admin = false
    },
    ["Ctrl+A, T"] = {
        process = "WindowsTerminal",
        title = "",
        path = "wt.exe",
        admin = true
    },
    ["Ctrl+D, C"] = {
        process = "chrome",
        title = ""
    }
}
```

### Configuration Fields

| Field | Description |
| :--- | :--- |
| `process` | Process name without `.exe` (e.g., `"sublime_text"`, `"chrome"`). Leave empty `""` to match by title only. |
| `title` | Substring of the window title (case-insensitive). Optional. |
| `path` | Full path or executable name to launch if no matching window is found. Optional. |
| `admin` | Set to `true` to launch the application with administrator rights (UAC). Optional. |

## Build & Publish

### Requirements
* [.NET 8 SDK](https://microsoft.com) (or newer) for Windows

### Run from CLI
```bash
dotnet run --project WindowSwitcher/WindowSwitcher.csproj
```

### Build Single `.exe`
Framework-dependent (~1–2 MB, requires .NET Desktop Runtime installed):
```bash
dotnet publish WindowSwitcher/WindowSwitcher.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true
```

Self-contained (~65 MB, runs on any Windows x64 machine without .NET installed):
```bash
dotnet publish WindowSwitcher/WindowSwitcher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

## Customization

* **Tray Icon:** Place a custom `app.ico` next to `WindowSwitcher.exe` to replace the default tray icon.
* **Tray Menu:** Right-click the tray icon to open `config.lua`, force-reload settings, toggle Windows autostart, or exit.
