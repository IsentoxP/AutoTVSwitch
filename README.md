<div align="center">

<img src="docs/banner.png" alt="Two dark desktop monitors and a glowing TV showing AutoTVSwitch. Pick the HDMI input, Windows follows." width="100%">

<br><br>

<a href="https://github.com/IsentoxP/AutoTVSwitch/releases/latest"><img src="https://img.shields.io/github/v/release/IsentoxP/AutoTVSwitch?style=flat-square&label=Release&color=3c414d&labelColor=14161b" alt="Latest release"></a>
<a href="https://github.com/IsentoxP/AutoTVSwitch/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/IsentoxP/AutoTVSwitch/ci.yml?style=flat-square&label=Build&labelColor=14161b" alt="Build status"></a>
<img src="https://img.shields.io/badge/Windows-10%20%2F%2011-353a45?style=flat-square&labelColor=14161b" alt="Windows 10 and 11">
<a href="LICENSE"><img src="https://img.shields.io/badge/License-GPL--3.0-444956?style=flat-square&labelColor=14161b" alt="GPL-3.0"></a>

### [Download](https://github.com/IsentoxP/AutoTVSwitch/releases/latest) &nbsp;·&nbsp; [Setup](#setup) &nbsp;·&nbsp; [Automatic switching](#automatic-switching) &nbsp;·&nbsp; [Command line](#command-line)

</div>

AutoTVSwitch is for a PC that is connected to desk monitors and a TV. It turns the monitors off and the TV on, with the resolution, refresh rate, HDR setting and audio device you chose for it. Switching back restores every monitor to its old position and refresh rate.

You can switch with a hotkey, from the tray or from a script. With an Android TV, Google TV or Fire TV it can also happen by itself, after a [one-time setup](#automatic-switching): select the PC's HDMI input on the TV and Windows switches over, press Home and you are back at the desk.

<a href="https://cdn.jsdelivr.net/gh/IsentoxP/AutoTVSwitch@main/docs/film.mp4"><img src="docs/images/film.jpg" alt="Watch the 18-second film: a living room where the picture moves from two desk monitors to the TV" width="100%"></a>

<div align="center"><sub>Watch the 18-second film. It is a 3D rendering; the app on the screens is the real interface.</sub></div>

<table>
  <tr>
    <td width="50%"><img src="docs/images/overview.png" alt="Overview page with the current output, quick switch tiles and the active display layout"></td>
    <td width="50%"><img src="docs/images/modes.png" alt="TV Modes page with resolution, refresh rate, HDR and launch app per mode"></td>
  </tr>
</table>

## What it does

| | |
|---|---|
| **Monitors** | Restores position, rotation, refresh rate and primary monitor, including two identical models. If a monitor is switched off, the others still come back. |
| **TV modes** | As many presets as you like, for example 4K 60 Hz, 24 Hz for movies or 1080p 120 Hz. Each has its own HDR setting and hotkey. |
| **Sound** | Changes the Windows playback device together with the picture. |
| **Apps** | Starts Steam Big Picture, Playnite or Kodi on the TV and closes or minimizes it when you return. |
| **TV power** | Wakes Android-based TVs through ADB. For other TVs it can send a Wake-on-LAN packet, if the TV supports that. |
| **Way back** | `Ctrl+Alt+0` returns to the desk, even if the TV shows no picture. |

The app is a single `.exe` that sits in the tray. It is about 150 MB because it brings its own .NET runtime. No installer, account, ads or telemetry. It only contacts GitHub when you click *Check for Updates*.

## Setup

1. Download `AutoTVSwitch.exe` from the [latest release](https://github.com/IsentoxP/AutoTVSwitch/releases/latest) and put it in a folder where it can stay.
2. Start it, open **Settings** and pick your TV under **TV Display**.
3. Arrange your monitors in Windows the way you want them, then click **Capture Current Layout**.
4. Optional: choose a playback device for the desk and one for the TV. Windows usually lists the TV only while it is active, so switch to it once first.

Default hotkeys are `Ctrl+Alt+0` for the desk and `Ctrl+Alt+1` to `4` for the TV modes. You can change all of them.

> [!NOTE]
> The file is not code-signed, so Windows SmartScreen may warn on the first start (*More info → Run anyway*). You can compare the SHA-256 checksum on the release page or [build it yourself](#build).

## Automatic switching

This part needs a TV that runs Android TV, Google TV or Fire OS. It uses ADB, Android's debugging connection, over your home network. It is off until you enable it.

<img src="docs/images/how-it-works.svg" alt="Animation: HDMI 1 is selected on the TV, the desk monitors turn off and Windows appears on the TV. Pressing Home brings the monitors back." width="100%">

1. Install [Android Platform-Tools](https://developer.android.com/tools/releases/platform-tools), for example with `winget install Google.PlatformTools`.
2. On the TV, enable **ADB debugging** in the developer options.
3. In **Settings → TV Control**, enable ADB, enter the TV's IP address and click **Test Connection**. Accept the prompt on the TV.
4. Enter the HDMI port, switch the TV to the PC and click **Detect Input ID**.

If you don't want a permanent connection, turn off **Switch automatically on HDMI change**. The app then connects only while you switch from the PC, to wake the TV and select the input.

> [!IMPORTANT]
> ADB gives full control over the TV. Only accept the prompt for your own PC, and never forward port 5555 in your router.

<details>
<summary>The TV can't be woken up</summary>

<br>

Some TVs turn off their network in standby, so ADB cannot reach them. Enter the TV's MAC address under **Settings → TV Display** to send a Wake-on-LAN packet first. You may have to allow this on the TV (*Wake on LAN*, *Quick Start* or *Network standby*), and not every TV supports it. My Fire TV set ignores the packet but wakes through ADB.

</details>

<details>
<summary>1080p at 120 Hz on 4K 60 Hz TVs (DLG, experimental)</summary>

<br>

Some MediaTek-based Fire TVs only offer 120 Hz after *DLG* is enabled in the picture menu. With ADB enabled, a TV mode can set this for you by operating that menu. The menu differs between firmware versions, so you may have to adjust `TvMenuPictureIndex` and `TvMenuDlgIndex` in `settings.json`.

</details>

## Command line

Use these with a Stream Deck, Task Scheduler, Playnite or your own scripts. If the app is already running, the command is passed on to it.

| Command | Effect |
|---|---|
| `AutoTVSwitch.exe --tv` | Switch to the default TV mode |
| `AutoTVSwitch.exe --tv "Movies"` | Switch to a mode by name or number |
| `AutoTVSwitch.exe --desktop` | Back to the monitors |
| `AutoTVSwitch.exe --toggle` | Switch to the other one |
| `AutoTVSwitch.exe --tray` | Start without opening the window |
| `AutoTVSwitch.exe --exit` | Quit |

## Good to know

- **Other tools may suit you better.** For an LG webOS TV, look at [LGTV Companion](https://github.com/JPersson77/LGTVCompanion), which talks to the TV directly. If you only need the Windows side, `Win+P` or a monitor profile tool may be enough.
- **Settings and log** are in `%APPDATA%\AutoTVSwitch`. To uninstall, turn off *Start with Windows*, quit the app and delete the `.exe` and that folder.
- **Something not working?** Open an [issue](https://github.com/IsentoxP/AutoTVSwitch/issues) with your TV model and the text from **Log → Copy**. Check it for names or addresses you'd rather not share.

## Build

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). There are no NuGet dependencies.

```powershell
dotnet build AutoTVSwitch.slnx -c Release
dotnet run --project tests/AutoTVSwitch.Tests -c Release --no-build
dotnet publish src/AutoTVSwitch -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist
```

`tools/Screenshots/render.ps1` regenerates the images on this page from the real UI with sample data. `tools/Film` contains the path tracer that renders the film in Microsoft Edge.

---

<div align="center">
<sub><a href="LICENSE">GPL-3.0</a> &nbsp;·&nbsp; Have a Fire TV? See also <a href="https://github.com/IsentoxP/clearTV">clearTV</a>, a calm, ad-free home screen for it.</sub>
</div>
