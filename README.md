# ROG Control

One screen for every setting on the ROG Strix SCAR 18 (G835LXG), in place of Armoury Crate.
Native Windows (C#, WinForms, .NET 10). Runs as a normal user; no service, no driver.

## Performance compared with Armoury Crate

Measured on a ROG Strix SCAR 18 (G835LXG) with 24 logical processors, on 2026-12-21.

| | Armoury Crate + AURA Creator | ROG Control |
|---|---|---|
| CPU with an animated lighting layer | **0.59%** of the whole CPU | **0.18%** (Swirl) |
| CPU with nothing animating | **0.50%**: its lighting service runs all the time | **0%**: sends one frame, then does nothing |
| Animation frame rate on the keyboard | 15.6 fps (63 ms between frames) | 30 fps |
| Frames sent when the lighting is static | about 1 a second, without end | 1, once |
| Processes | 23 | 1 |
| Memory | about 1 GB | 61 MB |
| Background services | 11, plus 5 scheduled tasks | none |

So ROG Control animates at twice the frame rate for about a third of the CPU, and costs nothing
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
- **ROG Control:** the app works out each frame itself and sends nothing while the lighting is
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
| Lights per power state (boot, awake, sleep, shutdown) | Aura `0x5D 0xBD` | awake bits confirmed: keys 0x08, light bar 0x04 (2026-12-22). Windows sleep (Modern Standby) turns all lights off; the firmware's sleep lighting shows when the lid is closed. Shutdown bits not yet confirmed; see docs/LOG.md |
| Per-key colours | HID `0B05:19B6` direct mode (`5D BC`, 16 LEDs a packet; LEDs 0-166 keys on a 21-wide grid, 167-184 light bar and other zones), as in OpenRGB's Aura Core laptop controller | works (confirmed on a G835LXG 2026-12-21); key names come from the in-app mapping, saved in `%APPDATA%\RogControl\keymap.json`; reapplied at sign-in and on wake (the firmware does not keep it). The light bar has its own packet, `5D BC 02 01 00 00 00 00 00` + 12 RGB segments, found by capturing AURA Creator with USBPcap (2026-12-21); keys are sent as 168 LEDs, then the bar, then the closing packet (logo). Any effect command leaves per-key mode cleanly, and the app's next per-key frame takes over again (both confirmed 2026-12-22) |
| Movement over per-key colours: Cloud, Swirl, Rainbow sweep, Colour wave, Breathe, Light bar chase | per-key frames streamed at 30 a second from a background thread (one open handle) | works (all six confirmed on a G835LXG, 2026-12-21/22); 0.18% CPU at 30 fps (see "Performance" above); pauses when the screen is locked or the laptop sleeps; runs only while the app runs |
| Lid matrix (AniMe/Slash, 68x34) | HID `0B05:193B` report `0x5E`, 640 bytes | not in this app; see AniMe Studio |

Settings are saved in `%APPDATA%\RogControl\settings.json`; a short diagnostic log is kept in `%LOCALAPPDATA%\RogControl\log.txt`. With "Start with Windows" on, the app
starts in the tray at sign-in and applies them. Closing the window sends it to the tray; use Quit
from the tray menu to exit.

## Armoury Crate

Its services override these settings, so they are disabled (`tools\Disable-ArmouryCrate.ps1`, run
elevated). The prior state is in `C:\ProgramData\RogControl\armoury-crate-before.json`,
and `tools\Restore-ArmouryCrate.ps1` (or the button in the app) puts it back.

## Build

    dotnet build src\RogControl -c Release
    dotnet publish src\RogControl -c Release -o publish

## Install

    powershell -ExecutionPolicy Bypass -File install.ps1

Publishes to `%LOCALAPPDATA%\Programs\RogControl`, sets the HKCU Run entry
(`RogControl.exe --tray`, which reapplies saved settings at sign-in) and starts it. Run it again to
update; `-NoStartup` removes the Run entry, `-NoLaunch` skips starting it. No admin needed.

Needs the .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10`).

## Licence

GPL-3.0; see `LICENSE`.

Not affiliated with or endorsed by ASUS. ROG, Armoury Crate and AURA are ASUS trademarks, used here
only to say which hardware and software this works with. It writes to the laptop's firmware
interfaces directly; use it at your own risk. Tested only on the ROG Strix SCAR 18 (G835LXG).
