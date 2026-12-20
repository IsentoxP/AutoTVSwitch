# AutoTVSwitch

A lightweight, calm **Liquid Glass** Windows system-tray app that seamlessly switches between your **desktop monitors** and a **connected TV** — preserving your exact multi-monitor layout, switching audio outputs & Windows HDR automatically, and optionally reacting when you select your PC's HDMI input on an **Android TV / Fire OS** television.

![AutoTVSwitch Overview](docs/overview.png)

## Why AutoTVSwitch?

Using a TV alongside a multi-monitor Windows PC is usually awkward:

- Many modern Smart TVs keep HDMI hotplug alive and respond to ping even in standby, so simple Windows or network-ping triggers fail.
- Existing TV companion apps focus on LG webOS and do not support Android TV / Fire OS.
- Switching displays manually breaks monitor positions, primary display selection, identical dual-monitor setups, high refresh rates, HDR, or leaves audio stuck on your desk headset.

**AutoTVSwitch** solves this cleanly in a single standalone, zero-dependency Windows app (~50 MB RAM in the tray, zero external smart-home server required, works with **any TV brand** manually and adds automatic HDMI switching for Android TV / Fire OS).

| Capability | AutoTVSwitch | Monitor Profile Switcher | DisplayFusion | LGTV Companion |
|---|---|---|---|---|
| Exact multi-monitor CCD restore (incl. identical models) | Yes (1-step) | Yes | Yes (Paid) | Partial |
| Per-mode resolution, refresh rate & Windows HDR | Yes | Profiles | Yes (Paid) | No |
| Automatic audio output switching (Desk ⇄ TV/AVR) | Yes | No | Yes (Paid) | No |
| Launch app on switch (Steam Big Picture / Playnite) | Yes | No | Yes (Paid) | No |
| Auto-switch on TV HDMI input (Android TV / Fire OS) | Yes (ADB) | No | No | LG webOS only |
| Free & Open Source (GPL-3.0, zero telemetry) | Yes | Yes | Proprietary | Yes |

## Features

- **Exact multi-monitor desktop restoration** via the Windows CCD API (`QueryDisplayConfig` / `SetDisplayConfig`): resolution, refresh rate, monitor coordinates, primary display, and identical dual-monitor models are restored cleanly in a single display transition.
- **Custom TV mode presets** with per-mode resolution, refresh rate, **Windows HDR (`On` / `Off` / `Unchanged`)**, **optional launch app** (e.g. `steam://open/bigpicture` or `Playnite.FullscreenApp.exe`), icon, and global hotkeys:

  | Preset | Resolution | Refresh Rate | Default Hotkey |
  |---|---|---|---|
  | Standard | 3840 × 2160 | 60 Hz | `Ctrl+Alt+1` |
  | Movies | 3840 × 2160 | 24 Hz | `Ctrl+Alt+2` |
  | Sports / TV | 3840 × 2160 | 50 Hz | `Ctrl+Alt+3` |
  | 120 Hz Gaming | 1920 × 1080 | 120 Hz | `Ctrl+Alt+4` |
  | Desktop | Saved layout | Saved rates | `Ctrl+Alt+0` |

  *(48 Hz presets automatically fall back to 24 Hz if a TV does not advertise 48 Hz. Click any detected resolution chip under **Supported TV Display Modes** to add a preset in one click.)*
- **Automatic Audio Output Switching:** optionally switch your default Windows playback device alongside your display (e.g. USB DAC / desk headphones on Desktop, HDMI TV or AVR on TV), with automatic retry while HDMI audio wakes up.
- **Optional Android TV / Fire OS auto-switching via ADB:**
  - Select your PC's HDMI input with the TV remote → Windows switches to your default TV mode in under a second.
  - Press Home, switch to another input, or put the TV in standby → your desktop monitors and desktop audio come right back.
  - Runs over a single persistent, event-driven ADB shell (`logcat` + low-frequency `dumpsys` heartbeat) using **~0.04% TV CPU and 0 wakelocks**, protected by standard ADB RSA authorization.
  - **One-click Detect Input ID** in Settings — no manual CLI commands required.
  - **On-demand ADB mode** if you prefer manual switching from the PC while still waking the TV and selecting HDMI automatically.
- **Optional DLG (Dual Line Gate) automation** *(experimental, Fire OS / MediaTek TVs)*: toggles DLG on 60 Hz panels that support 1080p @ 120 Hz via DLG using a virtual USB HID keyboard (`hid`) and live logcat verification.
- **Clean lifecycle:** closing the window frees WPF UI memory completely while staying in the tray. Exiting stops all ADB sessions and the local ADB server; Windows Job Objects guarantee no orphaned `adb.exe` processes survive even a forced termination. Use `AutoTVSwitch.exe --exit` to exit a running instance cleanly.

| TV Modes | Settings |
|---|---|
| ![TV Modes](docs/modes.png) | ![Settings](docs/settings.png) |

## Quick Start

1. Download `AutoTVSwitch.exe` from [Releases](../../releases) (or [build from source](#build-from-source)) and place it in a permanent folder such as `C:\Program Files\AutoTVSwitch`.
   - *Note on Windows SmartScreen:* Because this is an independent open-source project without a paid code-signing certificate, Windows SmartScreen may show a warning on first run. Click **More info → Run anyway**, verify the SHA-256 checksum published on the Release page, or build directly from source below.
2. Launch `AutoTVSwitch.exe`.
3. Open **Settings**:
   - Select your TV under **TV Display**.
   - Make sure your desktop monitors are arranged the way you want in Windows, then click **Capture Current Layout**.
   - *(Optional)* Select your **Desktop Audio Output** and **TV Audio Output** under **Audio Output Switching**.
4. Switch anytime via **Quick Switch** tiles, the **system tray menu**, or **global hotkeys** (`Ctrl+Alt+0` is a handy failsafe to get back to your desktop monitors).

Settings and logs are stored in `%APPDATA%\AutoTVSwitch`.

## Optional: Android TV / Fire OS Setup (ADB)

ADB is **disabled by default** — AutoTVSwitch works completely offline for manual switching with any TV brand (LG, Samsung, Sony, Hisense, TCL, etc.).

If your TV runs **Android TV**, **Google TV**, or **Fire OS**, you can enable automatic HDMI detection and remote wake-up:

| Setting | Behavior |
|---|---|
| **Connect to TV via ADB: Off** *(default)* | No network connection, `adb.exe` is never started. Switch from the PC via tiles, tray menu, or hotkeys. |
| **ADB On + Auto-Switch On** | Persistent event-driven ADB monitor. Selecting PC HDMI on the TV switches Windows automatically; pressing Home, changing inputs, or entering standby restores your monitors. |
| **ADB On + Auto-Switch Off** | No background monitor. Connects via ADB briefly only during manual PC switches (to wake the TV, select HDMI, or toggle DLG), then disconnects and stops `adb`. |

### Setup Steps

1. Install [Android Platform-Tools](https://developer.android.com/tools/releases/platform-tools) (e.g. `winget install Google.PlatformTools` or extract to `C:\platform-tools`). AutoTVSwitch finds `adb.exe` automatically via the app folder, `C:\platform-tools`, Android SDK, `PATH`, or WinGet — or browse to it directly in **Settings → TV Control (ADB)**.
2. On your TV, enable **Developer Options → ADB Debugging** (network/wireless debugging).
3. In AutoTVSwitch under **Settings → TV Control (ADB)**, enable **Connect to TV via ADB**, enter your TV's static LAN IP address, and click **Test Connection**. Accept the RSA authorization prompt on your TV screen on first connect.
4. Set your **HDMI Port** (`1`–`4`), switch your TV to the PC HDMI input, and click **Detect Input ID** to auto-fill the **Input ID** suffix (e.g. `HW2` or `HW5`). Alternatively, you can check it manually via:
   ```powershell
   adb shell dumpsys tv_input | Select-String "inputId:"
   ```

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
│   ├── Assets/           Calm Liquid Glass icon and on-TV ADB shell scripts (tv_poll.sh, tv_watch.sh, tv_dlg.sh)
│   ├── Core/             Settings, switch controller, audio switcher, ADB remote, TV watcher, hotkeys, logger
│   ├── Display/          Windows CCD API (QueryDisplayConfig / SetDisplayConfig, HDR) and GDI mode helper
│   ├── Native/           Win32 P/Invoke structs & Job Object definitions
│   ├── Themes/           Calm iOS-inspired Liquid Glass WPF theme
│   └── UI/               Main window, view model, and smoked-glass system-tray icon
├── tests/AutoTVSwitch.Tests
│                         Unit tests for settings, ADB parsing, display disambiguation, modes, launch targets, hotkeys
├── packaging/winget      Ready-to-submit WinGet package manifests
├── tools/make-icon.ps1   Script used to generate Assets/app.ico
└── docs/                 Screenshots and social preview for documentation
```

## Related

Using a Fire TV? Check out **[clearTV](https://github.com/IsentoxP/clearTV)** — a calm, ad-free Liquid Glass Fire TV home screen with reversible system debloat and on-device DNS filtering (no root required).

## License

[GNU General Public License v3.0](LICENSE)
