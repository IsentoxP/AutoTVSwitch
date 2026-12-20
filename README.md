# AutoTVSwitch

A lightweight Windows system-tray app that seamlessly switches between your **desktop monitors** and a **connected TV** — preserving your exact multi-monitor layout and optionally reacting automatically when you select the PC's HDMI input on an **Android TV / Fire OS** television.

![AutoTVSwitch Overview](docs/overview.png)

## Why AutoTVSwitch?

Using a TV alongside a multi-monitor Windows PC is usually awkward:

- Many modern Smart TVs keep HDMI hotplug alive and respond to ping even in standby, so simple Windows or network-ping triggers fail.
- Existing TV companion apps focus on LG webOS and do not support Android TV / Fire OS.
- Switching displays manually breaks monitor positions, primary display selection, or high refresh rates.

**AutoTVSwitch** solves this cleanly in a single standalone Windows app (~50 MB RAM in the tray, zero external smart-home server required).

## Features

- **Exact multi-monitor desktop restoration** via the Windows CCD API (`QueryDisplayConfig` / `SetDisplayConfig`): resolution, refresh rate, monitor coordinates, and primary display are restored in a single display transition.
- **Custom TV mode presets** with per-mode resolution, refresh rate, icon, and global hotkeys:

  | Preset | Resolution | Refresh Rate | Default Hotkey |
  |---|---|---|---|
  | Standard | 3840 × 2160 | 60 Hz | `Ctrl+Alt+1` |
  | Movies | 3840 × 2160 | 24 Hz | `Ctrl+Alt+2` |
  | Sports / TV | 3840 × 2160 | 50 Hz | `Ctrl+Alt+3` |
  | 120 Hz Gaming | 1920 × 1080 | 120 Hz | `Ctrl+Alt+4` |
  | Desktop | Saved layout | Saved rates | `Ctrl+Alt+0` |

  *(48 Hz presets automatically fall back to 24 Hz if a TV does not advertise 48 Hz.)*
- **Optional Android TV / Fire OS auto-switching via ADB:**
  - Select your PC's HDMI input with the TV remote → Windows switches to your default TV mode in under a second.
  - Press Home, switch to another input, or put the TV in standby → your desktop monitors come right back.
  - Runs over a single persistent, event-driven ADB shell (`logcat` + low-frequency `dumpsys` heartbeat) using **~0.04% TV CPU and 0 wakelocks**, protected by standard ADB RSA authorization.
  - **On-demand ADB mode** if you prefer manual switching from the PC while still waking the TV and selecting HDMI automatically.
- **Optional DLG (Dual Line Gate) automation** *(experimental, Fire OS / MediaTek TVs)*: toggles DLG on 60 Hz panels that support 1080p @ 120 Hz via DLG using a virtual USB HID keyboard (`hid`) and live logcat verification.
- **Clean lifecycle:** closing the window frees WPF UI memory completely while staying in the tray. Exiting stops all ADB sessions and the local ADB server; Windows Job Objects guarantee no orphaned `adb.exe` processes survive even a forced termination. Use `AutoTVSwitch.exe --exit` to exit a running instance cleanly.

| TV Modes | Settings |
|---|---|
| ![TV Modes](docs/modes.png) | ![Settings](docs/settings.png) |

## Quick Start

1. Download `AutoTVSwitch.exe` from [Releases](../../releases) (or [build from source](#build-from-source)) and place it in a permanent folder such as `C:\Program Files\AutoTVSwitch`.
2. Launch `AutoTVSwitch.exe`.
3. Open **Settings**:
   - Select your TV under **TV Display**.
   - Make sure your desktop monitors are arranged the way you want in Windows, then click **Capture Current Layout**.
4. Switch anytime via **Quick Switch** tiles, the **system tray menu**, or **global hotkeys** (`Ctrl+Alt+0` is a handy failsafe to get back to your desktop monitors).

Settings and logs are stored in `%APPDATA%\AutoTVSwitch`.

## Optional: Android TV / Fire OS Setup (ADB)

ADB is **disabled by default** — AutoTVSwitch works completely offline for manual switching with any TV brand.

If your TV runs **Android TV**, **Google TV**, or **Fire OS**, you can enable automatic HDMI detection and remote wake-up:

| Setting | Behavior |
|---|---|
| **Connect to TV via ADB: Off** *(default)* | No network connection, `adb.exe` is never started. Switch from the PC via tiles, tray menu, or hotkeys. |
| **ADB On + Auto-Switch On** | Persistent event-driven ADB monitor. Selecting PC HDMI on the TV switches Windows automatically; pressing Home, changing inputs, or entering standby restores your monitors. |
| **ADB On + Auto-Switch Off** | No background monitor. Connects via ADB briefly only during manual PC switches (to wake the TV, select HDMI, or toggle DLG), then disconnects and stops `adb`. |

### Setup Steps

1. Install [Android Platform-Tools](https://developer.android.com/tools/releases/platform-tools) (e.g. `winget install Google.PlatformTools` or extract to `C:\platform-tools`). AutoTVSwitch finds `adb.exe` automatically via `C:\platform-tools`, Android SDK, `PATH`, or WinGet (or set `AdbPath` in `settings.json`).
2. On your TV, enable **Developer Options → ADB Debugging** (network/wireless debugging).
3. In AutoTVSwitch under **Settings → TV Control (ADB)**, enable **Connect to TV via ADB**, enter your TV's static LAN IP address, and click **Test Connection**. Accept the RSA authorization prompt on your TV screen on first connect.
4. Set your **HDMI Port** (`1`–`4`) and **Input ID** suffix (e.g. `HW2` for HDMI 1). To find your TV's exact Input ID, switch your TV to the PC HDMI input and run:
   ```powershell
   adb shell dumpsys tv_input | Select-String "inputId:"
   ```
   Look for the active HDMI session (for example `.../HW2` or `.../HW5`) and enter the suffix after the last `/`.

### Experimental: DLG (1080p @ 120 Hz) Automation

Some 4K 60 Hz MediaTek / Fire OS TVs support 1080p @ 120 Hz only when **DLG (Dual Line Gate)** is enabled in the TV's picture menu.

- By default, all TV modes leave DLG set to **Unchanged**.
- To enable automatic DLG switching for a preset, set its dropdown on the **TV Modes** page to `DLG: On` (and `DLG: Off` on 4K modes that require DLG off).
- Menu positions vary by TV model and firmware. You can adjust `TvMenuPictureIndex` (0-based index of *Picture* in quick settings) and `TvMenuDlgIndex` (0-based index of *DLG* in the picture menu) in `%APPDATA%\AutoTVSwitch\settings.json`.

## Build from Source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows.

```powershell
# Build & run unit tests
dotnet build AutoTVSwitch.slnx -c Release
dotnet run --project tests/AutoTVSwitch.Tests/AutoTVSwitch.Tests.csproj -c Release --no-build

# Publish standalone single-file executable
dotnet publish src\AutoTVSwitch\AutoTVSwitch.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist
```

Output: `dist\AutoTVSwitch.exe` (self-contained, no .NET runtime installation required).

> `EnableCompressionInSingleFile` is intentionally omitted: the binary is larger on disk, but uses ~75 MB less RAM at runtime.

## Project Structure

```text
├── src/AutoTVSwitch
│   ├── Assets/           App icon and on-TV ADB shell scripts (tv_poll.sh, tv_watch.sh, tv_dlg.sh)
│   ├── Core/             Settings, switch controller, ADB remote, TV state watcher, hotkeys, logger
│   ├── Display/          Windows CCD API (QueryDisplayConfig / SetDisplayConfig) and GDI mode helper
│   ├── Native/           Win32 P/Invoke structs & Job Object definitions
│   ├── Themes/           Dark Fluent-inspired WPF theme
│   └── UI/               Main window, view model, and dark system-tray icon
├── tests/AutoTVSwitch.Tests
│                         Unit tests for settings, ADB parsing, mode selection, and hotkeys
├── tools/make-icon.ps1   Script used to generate Assets/app.ico
└── docs/                 Screenshots for documentation
```

## Related

Using a Fire TV? Check out **[clearTV](https://github.com/IsentoxP/clearTV)** — a calm, ad-free Liquid Glass Fire TV home screen with reversible system debloat and on-device DNS filtering (no root required).

## License

[GNU General Public License v3.0](LICENSE)
