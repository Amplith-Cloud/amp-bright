# Amplithian Control

One program for every setting on the ASUS ROG Strix SCAR 18 (G835LXG), in place of Armoury Crate:
performance and fans, GPU mode, display, battery, keyboard and light-bar lighting with per-key colours
and movement, and an editor that draws and plays animations on the AniMe Vision lid.

One install, one window, one process. Native Windows (C#, WinForms, .NET 10). Runs as a normal
user: no service, no driver, no admin rights.

![Lighting page](docs/screenshots/lighting.png)

## Install

1. Download `AmplithianControl-<version>-win-x64.zip` from [Releases](../../releases) and unzip it.
2. Right-click `Install.ps1`, **Run with PowerShell** (or `powershell -ExecutionPolicy Bypass -File Install.ps1`).

It copies the app to `%LOCALAPPDATA%\Programs\AmplithianControl`, starts it, and starts it with
Windows in the tray. Nothing else is needed: the exe carries its own .NET. `Install.ps1 -NoStartup`
skips the start-up entry; `Install.ps1 -Uninstall` removes the app (settings stay in
`%APPDATA%\AmplithianControl`). Closing the window sends it to the tray; click the tray icon to open it again. Quit is in the tray icon's right-click menu.

Armoury Crate's services override the laptop settings this app makes, so stop them: run
`tools\Disable-ArmouryCrate.ps1` as administrator. It saves their prior state, and
`tools\Restore-ArmouryCrate.ps1` (or the button on the System page) puts them back.

## Screens

| | |
|---|---|
| ![Performance](docs/screenshots/performance.png) | ![Graphics](docs/screenshots/graphics.png) |
| ![AniMe Vision](docs/screenshots/anime-vision.png) | ![Per-key colours](docs/screenshots/per-key.png) |

## AniMe Vision

The lid's LED panel, drawn and played from the app; Armoury Crate's GIF player is not needed.

- **Draw:** pen, eraser, line, box and fill, 4 brightness levels, brush sizes, nudge, invert, undo.
  A lid view (LEDs where they sit) and a slash view (the band straightened).
- **Frames:** a timeline with add, duplicate, reorder and delete; preview at any frame rate.
- **Type:** type a word and choose how each letter enters (spring, drop, fly, zoom, spin and more, all alike or
  letter by letter), how long it stays and how it leaves; preview it, then add it to the end or after any frame.
- **Create:** scrolling text and effects.
- **Import:** pictures, GIFs and video (through Windows Media Foundation), fitted to the band.
- **Play on lid:** streams the animation to the lid; "Play at start-up" plays it at every sign-in.
- **Sections:** an animation can be split into an intro (plays once), a pause (loops while the screen is
  locked) and an end (loops after the intro). Pick a frame, then *Pause from here* or *End from here*.
  Without sections the whole animation loops, and holds still while the screen is locked.
- **Ready-made:** *Add ready-made* in the Library copies in the animations that come with the app: the twelve
  zodiac signs, Happy New Year fireworks, and Mountain Climb (a climber raises a flag at the summit; the
  Taurus sign zooms in while the screen is locked). They are drawn by `animations/make_animations.py`.
- **Keyboard with the lid** (top bar): with per-key colours on, the light bar and logo, or the keys as well,
  flash in colour when something bursts on the lid (fireworks, a word landing), or glow with the picture.
- **Library:** projects are kept in `%APPDATA%\AmplithianControl\lid-library`; GIF export is still
  there for sharing.

How the lid is driven (captured from Armoury Crate with USBPcap, then confirmed on the lid):

| | |
|---|---|
| Device | USB `0B05:193B`, HID collection 2 (usage page `FF31`), feature report `0x5E`, 640 bytes |
| Start | `5E "ASUS Tech.Inc."`, `5E C4 01 80`, `5E C3 01`, `5E C0 04 03` |
| One frame | `5E C0 02 01 00 73 02` + bytes 0-626, `5E C0 02 74 02 73 02` + bytes 627-1253, `5E C0 03` |
| Pixels | 810 LEDs, one brightness byte each (0-255), at bytes 1-810 |
| Order | 34 rows from the top corner, left to right; rows of 2, 4, ... 30 LEDs, then 30 each |

The editor began as AniMe Studio (MIT); see "Licence".

## Performance compared with Armoury Crate

Measured on a ROG Strix SCAR 18 (G835LXG) with 24 logical processors, on 2026-12-21.

| | Armoury Crate + AURA Creator | Amplithian Control |
|---|---|---|
| CPU with an animated lighting layer | **0.59%** of the whole CPU | **0.18%** (Swirl) |
| CPU with nothing animating | **0.50%**: its lighting service runs all the time | **0%**: sends one frame, then does nothing |
| Animation frame rate on the keyboard | 15.6 fps (63 ms between frames) | 30 fps |
| Frames sent when the lighting is static | about 1 a second, without end | 1, once |
| Processes | 23 | 1 |
| Memory | about 1 GB | 61 MB (built for an installed .NET); the self-contained release build: 145 MB working set, 70 MB private |
| Background services | 11, plus 5 scheduled tasks | none |

So Amplithian Control animates at twice the frame rate for about a third of the CPU, and costs nothing
when the lights aren't moving.

Where Armoury Crate's CPU goes:

| Process | Idle | Animated layer |
|---|---|---|
| LightingService | 0.445% | 0.454% |
| AuraEditor (AURA Creator) | not running | 0.071% |
| ArmouryCrate | 0.000% | 0.035% |
| Aura Wallpaper Service | 0.018% | 0.018% |
| ArmouryCrate.UserSessionHelper | 0.013% | 0.011% |
| ArmouryCrate.Service | 0.012% | 0.003% |
| ROG Live Service | 0.008% | below 0.001% |

Both programs drive the keyboard the same way: a per-key frame of 12 key packets plus 1 light-bar
packet. The difference is where the work happens:

- **Armoury Crate:** AURA Creator only edits the design. LightingService, a background service,
  works out every frame and resends it about once a second even when nothing changes.
- **Amplithian Control:** the app works out each frame itself and sends nothing while the lighting is
  static.

Because LightingService keeps resending, it also overwrites any other program's lighting.

**How it was measured:**
- CPU: Windows performance counters (`\Process(*)\% Processor Time`), 30 samples of 2 seconds,
  divided by the 24 logical processors.
- Frames: a USBPcap capture of the keyboard over the same 60 seconds, counting the light-bar
  packet that ends each frame.
- Memory: working set.

Details are in [docs/LOG.md](docs/LOG.md).

## What it controls

| Area | How | State |
|---|---|---|
| Performance mode (Silent, Balanced, Turbo) | ATKACPI `0x00120075` | works |
| Temperatures and fans (live) | ATKACPI `0x00120094`, `0x00110013/14/31` | works; GPU temp reads 0 on this model |
| GPU: Eco, Standard, Ultimate (MUX) | ATKACPI `0x00090020`, `0x00090016` | MUX changes need a restart |
| Battery charge limit | ATKACPI `0x00120057` | write only; the app remembers it and sets it again at sign-in |
| Refresh rate | Windows display settings | works |
| Panel overdrive, Mini LED, boot sound | ATKACPI `0x00050019`, `0x0005002E`, `0x00130022` | Mini LED modes not yet named |
| Keyboard effect, colours, speed, brightness | Aura HID `0B05:19B6`, usage page `FF31`, report `0x5D` | works (confirmed on a G835LXG) |
| Lights per power state (boot, awake, sleep, shutdown) | Aura `0x5D 0xBD` | awake bits confirmed: keys 0x08, light bar 0x04 (2026-12-22). Windows sleep (Modern Standby) turns all lights off; the firmware's sleep lighting shows when the lid is closed. Shutdown bits not confirmed: with them on, the lights were dark after Shut down (2026-12-24); see docs/LOG.md |
| Per-key colours | HID `0B05:19B6` direct mode (`5D BC`, 16 LEDs a packet; LEDs 0-166 keys on a 21-wide grid, 167-184 light bar and other zones), as in OpenRGB's Aura Core laptop controller | works (confirmed on a G835LXG 2026-12-21); key names come from the in-app mapping, saved in `%APPDATA%\AmplithianControl\keymap.json`; reapplied at sign-in and on wake (the firmware does not keep it). The light bar has its own packet, `5D BC 02 01 00 00 00 00 00` + 12 RGB segments, found by capturing AURA Creator with USBPcap (2026-12-21); keys are sent as 168 LEDs, then the bar, then the closing packet (logo). Any effect command leaves per-key mode cleanly, and the app's next per-key frame takes over again (both confirmed 2026-12-22) |
| Movement over per-key colours: Cloud, Swirl, Rainbow sweep, Colour wave, Breathe, Light bar chase | per-key frames streamed at 30 a second from a background thread (one open handle) | works (all six confirmed on a G835LXG, 2026-12-21/22); 0.18% CPU at 30 fps (see "Performance" above); pauses when the screen is locked or the laptop sleeps; runs only while the app runs |
| AniMe Vision lid (810 LEDs) | HID `0B05:193B` collection 2 (usage page `FF31`), feature report `0x5E`, 640 bytes; see "AniMe Vision" below | works (confirmed on a G835LXG, 2026-12-23) |

Settings are saved in `%APPDATA%\AmplithianControl\settings.json`; a short diagnostic log is kept in `%LOCALAPPDATA%\AmplithianControl\log.txt`. With "Start with Windows" on, the app
starts in the tray at sign-in and applies them. Closing the window sends it to the tray; click the
tray icon to open it. Quit, in its right-click menu, exits and offers to save an unsaved lid animation.

## Armoury Crate

Its services override these settings, so they are disabled (`tools\Disable-ArmouryCrate.ps1`, run
elevated). The prior state is in `C:\ProgramData\AmplithianControl\armoury-crate-before.json`,
and `tools\Restore-ArmouryCrate.ps1` (or the button in the app) puts it back.

## Build from source

Needs the .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10`).

    dotnet build src\AmplithianControl -c Release
    powershell -ExecutionPolicy Bypass -File install.ps1             # build and install for this user
    powershell -ExecutionPolicy Bypass -File tools\Build-Release.ps1  # the release zip, in dist\

`install.ps1` builds, copies to `%LOCALAPPDATA%\Programs\AmplithianControl`, sets the start-up
entry and starts the app; run it again to update. Earlier versions were called ROG Control: both
installers replace that copy, and the app moves its settings to the new folders on first start.

## Licence

Copyright (C) 2026 Amplithian AI (Applied Intelligence) Studios LLC.

GPL-3.0-or-later; see `LICENSE`. The AniMe Vision editor is ported from AniMe Studio, released under
the MIT licence; its notice is in `licenses/AniMe-Studio-MIT.txt`.

Not affiliated with or endorsed by ASUS. ASUS, ROG, Strix, Armoury Crate, AURA and AniMe Vision are
ASUS trademarks, used here only to say which hardware and software this works with. It writes to
the laptop's firmware interfaces directly; use it at your own risk. Tested only on the ROG Strix
SCAR 18 (G835LXG).
