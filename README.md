<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/hero-dark.png">
  <source media="(prefers-color-scheme: light)" srcset="docs/images/hero-light.png">
  <img src="docs/images/hero-light.png" alt="AutoTVSwitch — A calm Liquid Glass Windows tray app for seamless Desktop ⇄ TV switching" width="100%">
</picture>

<br><br>

<p>
  <a href="https://github.com/IsentoxP/AutoTVSwitch/releases/latest"><img src="https://img.shields.io/github/v/release/IsentoxP/AutoTVSwitch?style=flat-square&label=Release&color=3c414d&labelColor=14161b" alt="Latest Release"></a>
  <a href="https://github.com/IsentoxP/AutoTVSwitch/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/IsentoxP/AutoTVSwitch/ci.yml?style=flat-square&label=CI%20Build&labelColor=14161b" alt="CI Build"></a>
  <img src="https://img.shields.io/badge/Windows-10%2F11%20%C2%B7%20Standalone-353a45?style=flat-square&labelColor=14161b" alt="Windows 10/11 Standalone">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-GPL--3.0-444956?style=flat-square&labelColor=14161b" alt="GPL-3.0 License"></a>
</p>

<p>
  <a href="#features">Features</a> &nbsp;·&nbsp;
  <a href="#quick-start">Quick Start</a> &nbsp;·&nbsp;
  <a href="#adb-automation">ADB Automation</a> &nbsp;·&nbsp;
  <a href="#how-it-compares">Compare</a> &nbsp;·&nbsp;
  <a href="#build-from-source">Build</a>
</p>

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/details-dark.png">
  <source media="(prefers-color-scheme: light)" srcset="docs/images/details-light.png">
  <img src="docs/images/details-light.png" alt="AutoTVSwitch TV Mode Presets and Display, Audio & ADB Settings" width="100%">
</picture>

</div>

---

## Features

<table>
  <tr>
    <td width="50%" valign="top">

### 🖥️ Exact Multi-Monitor Restore

- **Single-step CCD switching** — Uses Windows’ `QueryDisplayConfig` / `SetDisplayConfig` API to snapshot and restore exact monitor coordinates, portrait/vertical orientations, primary display, and high refresh rates in one transition.
- **Identical dual-monitor support** — Disambiguates identical monitor models via connector port UID so dual identical monitors are never dropped.
- **Live layout preview** — Visualizes your active display topology directly on the Overview page.
- **Global failsafe hotkey** — Press `Ctrl+Alt+0` anytime to jump straight back to your desktop monitors.

    </td>
    <td width="50%" valign="top">

### 🎬 TV Modes, HDR & Couch Gaming

- **Custom TV presets** — Configure resolution, refresh rate (60 / 50 / 24 / 120 Hz), icon, and global hotkeys (`Ctrl+Alt+1..4`).
- **Windows HDR per mode & desktop return** — Automatically switch Windows HDR (`On` / `Off` / `Unchanged`) on TV modes and optionally restore Desktop HDR/SDR when returning to your monitors.
- **Launch & desktop return actions** — Launch `steam://open/bigpicture`, `Playnite.FullscreenApp.exe`, or Kodi on TV switch, and optionally run `steam://close/bigpicture` or `close:` / `minimize:` an app on Desktop return.
- **One-click mode detection** — Click any chip under *Supported TV Display Modes* to create a matching preset immediately.

    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">

### 🔊 Audio & Android TV / Fire OS ADB

- **Automatic & quick tray audio switching** — Switches the default Windows playback device alongside your display (e.g. USB DAC / desk headphones ⇄ HDMI TV / AVR) with automatic HDMI wake retry, plus an **Audio Output** submenu right in the system tray.
- **Remote-driven HDMI & Home sync** — Select your PC’s HDMI input on an Android TV / Fire OS TV → Windows switches in under a second. Press Home or sleep → desktop monitors & audio return. Switch back to Desktop manually from the PC → TV returns directly to its Home screen instead of showing "No signal".
- **~0.04% TV CPU, 0 wakelocks** — Single event-driven `logcat` ADB shell with RSA auth and 1-click **Detect Input ID** in Settings.
- **Works offline with any TV** — ADB is off by default; manual switching works with LG, Samsung, Sony, or any HDMI display.

    </td>
    <td width="50%" valign="top">

### 🪟 Calm Liquid Glass & Clean Lifecycle

- **Smoked Crystal Liquid Glass UI** — Calm monochrome frosted glass aesthetic designed as a desktop companion to [clearTV](https://github.com/IsentoxP/clearTV), with optional calm accent tints (*Slate*, *Petrol*, *Warm Stone*).
- **~50 MB RAM in the tray** — Closing the window destroys the WPF UI and trims working set completely while staying active in the system tray.
- **Zero orphaned processes** — Windows Job Objects (`KILL_ON_JOB_CLOSE`) guarantee no stray `adb.exe` survives even a forced termination.
- **Zero telemetry, zero NuGet deps** — Pure C# / WPF (.NET 10) standalone `.exe` with optional manual-only *Check for Updates*, GPL-3.0 open source.

    </td>
  </tr>
</table>

---

## Quick Start

1. **Download** `AutoTVSwitch.exe` from the [**Latest Release**](https://github.com/IsentoxP/AutoTVSwitch/releases/latest) (standalone single file — no .NET runtime required) and place it in a permanent folder such as `C:\Program Files\AutoTVSwitch`.
2. **Launch** `AutoTVSwitch.exe` and open **Settings**:
   - Select your TV under **TV Display**.
   - Arrange your desktop monitors in Windows, then click **Capture Current Layout**.
   - *(Optional)* Choose your **Desktop Audio Output** and **TV Audio Output** under **Audio Output Switching**.
3. **Switch anytime** using Quick Switch glass tiles, the system tray menu, or global hotkeys:

| Preset | Resolution | Refresh Rate | Default Hotkey |
|---|---|---|---|
| **Desktop** | Saved layout | Saved rates | `Ctrl+Alt+0` |
| **Standard** | 3840 × 2160 | 60 Hz | `Ctrl+Alt+1` |
| **Movies** | 3840 × 2160 | 24 Hz *(48 → 24 Hz fallback)* | `Ctrl+Alt+2` |
| **Sports / TV** | 3840 × 2160 | 50 Hz | `Ctrl+Alt+3` |
| **120 Hz Gaming** | 1920 × 1080 | 120 Hz | `Ctrl+Alt+4` |

> [!NOTE]
> **Windows SmartScreen:** Because this is an independent open-source release without a paid code-signing certificate, SmartScreen may prompt on first run (*More info → Run anyway*). Every release includes a verified **SHA-256 checksum**, or you can [build directly from source](#build-from-source).

Settings and logs are stored locally in `%APPDATA%\AutoTVSwitch`. Run `AutoTVSwitch.exe --exit` to exit a running instance cleanly.

---

## ADB Automation

ADB is **disabled by default** — AutoTVSwitch works completely offline with any TV brand. If your TV runs **Android TV**, **Google TV**, or **Fire OS**, you can enable automatic HDMI detection and remote wake-up:

| Mode | Behavior |
|---|---|
| **ADB Off** *(default)* | Offline manual switching via tiles, tray menu, or hotkeys; `adb.exe` is never started. |
| **ADB On + Auto-Switch On** | Persistent event-driven ADB monitor (~0.04% TV CPU). Selecting PC HDMI on the TV switches Windows automatically; pressing Home, changing inputs, or sleeping restores your desktop. |
| **ADB On + Auto-Switch Off** | On-demand only. Connects briefly during manual PC switches (to wake TV, select HDMI, or toggle DLG), then disconnects and stops `adb`. |

<details>
<summary><b>📡 Step-by-step ADB setup (Android TV / Google TV / Fire OS)</b></summary>

<br>

1. Install [Android Platform-Tools](https://developer.android.com/tools/releases/platform-tools) (e.g. `winget install Google.PlatformTools` or extract to `C:\platform-tools`). AutoTVSwitch auto-detects `adb.exe` from the app folder, `C:\platform-tools`, Android SDK, `PATH`, or WinGet — or pick it via **Browse...** in Settings.
2. On your TV, enable **Developer Options → ADB Debugging** (network debugging).
3. In **Settings → TV Control (ADB)**, enable **Connect to TV via ADB**, enter your TV’s static LAN IP, and click **Test Connection** (accept the RSA prompt on your TV screen).
4. Set your **HDMI Port** (`1`–`4`), switch your TV to the PC HDMI input, and click **Detect Input ID** to auto-fill the Input ID suffix (e.g. `HW2` or `HW5`).

*Manual fallback:*
```powershell
adb shell dumpsys tv_input | Select-String "inputId:"
```

</details>

<details>
<summary><b>⚡ Experimental: DLG (1080p @ 120 Hz) automation on Fire OS / MediaTek TVs</b></summary>

<br>

Some 4K 60 Hz MediaTek / Fire OS TVs unlock 1080p @ 120 Hz only when **DLG (Dual Line Gate)** is enabled in the TV’s picture menu.

- By default, all modes leave DLG set to **Unchanged**.
- Set `DLG: On` on your 120 Hz preset (and `DLG: Off` on 4K modes that require DLG off) on the **TV Modes** page.
- Menu indices vary by TV firmware and can be tuned via `TvMenuPictureIndex` and `TvMenuDlgIndex` in `%APPDATA%\AutoTVSwitch\settings.json`.

</details>

---

## How It Compares

Many modern Smart TVs keep HDMI hotplug alive and respond to ping even in standby, breaking simple Windows or ping triggers — while existing TV tools focus solely on LG webOS or skip audio/HDR/multi-monitor precision.

| Capability | AutoTVSwitch | Monitor Profile Switcher | DisplayFusion | LGTV Companion |
|---|---|---|---|---|
| Exact 1-step CCD restore (incl. identical dual monitors) | **Yes** | Yes | Paid | Partial |
| Per-mode resolution, refresh rate & Windows HDR | **Yes** | Profiles | Paid | No |
| Automatic Windows audio output switching | **Yes** | No | Paid | No |
| Launch app on switch (Steam Big Picture / Playnite) | **Yes** | No | Paid | No |
| Auto-switch on TV HDMI input (Android TV / Fire OS) | **Yes (ADB)** | No | No | LG webOS only |
| Free & Open Source (GPL-3.0, zero telemetry) | **Yes** | Yes | Proprietary | Yes |

---

## Build from Source

<details>
<summary><b>🛠️ Compile, run unit tests & publish standalone executable (.NET 10 SDK)</b></summary>

<br>

```powershell
# Build & run all 19 unit tests
dotnet build AutoTVSwitch.slnx -c Release
dotnet run --project tests/AutoTVSwitch.Tests/AutoTVSwitch.Tests.csproj -c Release --no-build

# Publish standalone single-file executable (dist\AutoTVSwitch.exe)
dotnet publish src\AutoTVSwitch\AutoTVSwitch.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist
```

> `EnableCompressionInSingleFile` is intentionally omitted: the binary is larger on disk, but uses ~75 MB less RAM at runtime.

</details>

<details>
<summary><b>📁 Project layout</b></summary>

<br>

| Path | Contents |
|---|---|
| `src/AutoTVSwitch/Core/` | Settings, switch controller, Core Audio switcher, ADB remote, TV watcher, hotkeys, logger |
| `src/AutoTVSwitch/Display/` | Windows CCD API (`QueryDisplayConfig` / `SetDisplayConfig`, HDR) & GDI mode selector |
| `src/AutoTVSwitch/Native/` | Win32 P/Invoke structs & Job Object definitions |
| `src/AutoTVSwitch/Themes/` | Calm Smoked-Crystal iOS Liquid Glass WPF theme |
| `src/AutoTVSwitch/UI/` | Main window, view model & smoked-glass system tray icon |
| `src/AutoTVSwitch/Assets/` | App icon & on-TV ADB shell scripts (`tv_poll.sh`, `tv_watch.sh`, `tv_dlg.sh`) |
| `tests/AutoTVSwitch.Tests/` | Unit tests for settings, display disambiguation, ADB parsing, launch targets & hotkeys |
| `packaging/winget/` | Ready-to-submit WinGet 1.6.0 manifests |

</details>

---

## Related

Using a Fire TV? Check out **[clearTV](https://github.com/IsentoxP/clearTV)** — a calm, ad-free Liquid Glass Fire TV home screen with reversible system debloat and on-device DNS filtering (no root required).

<div align="center">

<br>

<sub>
  Released under the <a href="LICENSE">GNU GPL v3.0 License</a> &nbsp;·&nbsp;
  Built for Windows 10 &amp; 11 with zero telemetry &nbsp;·&nbsp;
  Companion to <a href="https://github.com/IsentoxP/clearTV">clearTV</a>
</sub>

</div>
