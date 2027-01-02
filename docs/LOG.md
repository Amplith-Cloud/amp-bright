# ROG Control: work log

Laptop: ROG Strix SCAR 18 (G835LXG), Windows 11, 24 logical processors.

## 2026-12-19: first version

- One window for performance mode, fans and temperatures, GPU mode and MUX, battery limit, refresh
  rate, panel overdrive, Mini LED, boot sound, keyboard effects, brightness and power-state lights.
- Each Aura report is sent only to the HID collection with its report id. Writing to COL03
  (report `0x5A`) turned the keyboard dark. The app never writes there, and the
  "Lights on (reset)" button brings the keyboard back.
- Power-state bits: for the keyboard, boot is bit 0, awake 1, sleep 2 and shutdown 3. The light
  bar's bits are one higher. The older layout put "awake" at bit 2, which turned the keys off.
- Armoury Crate's services override the app's settings. `tools\Disable-ArmouryCrate.ps1` turns
  them off and `tools\Restore-ArmouryCrate.ps1` turns them back on.

## 2026-12-20: install and start-up

- `install.ps1` publishes to `%LOCALAPPDATA%\Programs\RogControl`. It sets the HKCU Run entry
  `RogControl.exe --tray`, which applies the saved settings at sign-in.
- On this laptop, closing the lid does nothing and idle sleep is off, in every power plan.

## 2026-12-21: per-key colours

### Direct mode

Device `0B05:19B6`, collection COL04 (`FF31:0079`), feature report `0x5D`, 64 bytes.

| Packet | Bytes |
|---|---|
| Enter direct mode | `5D BC` |
| Keys, 16 LEDs a packet | `5D BC 00 01 01 01 <start> <count> 00` + RGB... (168 key LEDs; the last packet has count 8) |
| Light bar, 12 segments | `5D BC 02 01 00 00 00 00 00` + 12 RGB |
| Closing packet (logo first) | `5D BC 00 01 04 00 00 00 00` + RGB |
| Whole keyboard one colour | `5D BC 01 01 ...` |

- Any effect command (`B3` or `B4`) leaves direct mode.
- The firmware does not keep per-key colours. The app sends them again at sign-in and on wake.
- The key packets came from OpenRGB's Aura Core laptop controller. Those alone left the light bar
  dark, and changing the LED range or header bytes did not help. A USBPcap capture of AURA Creator
  turned up the separate `5D BC 02` bar packet.

### Key mapping

- The editor lights one LED at a time. You press the matching key, or mark it "Nothing lit", or
  give it a name.
- A low-level keyboard hook catches each press and swallows it. Only the first key of a chord is
  counted, because the Copilot key sends Win+Shift+F23.
- The map is saved to `%APPDATA%\RogControl\keymap.json`: 114 keys and 12 bar segments.

### LED numbering in the app

| LEDs | What |
|---|---|
| 0-166 | keys on a 21-wide grid (row * 21 + col) |
| 167 | logo |
| 168-184 | sent in the closing packet; nothing lights on this model |
| 185-196 | light bar |

The bar segments, as offsets from 185:

| Offset | Segment |
|---|---|
| 0 | Right Front Side |
| 1 | Right Front Corner |
| 2 | Right Front |
| 3 | Left Front |
| 4 | Left Front Corner |
| 5 | Left Front Side |
| 6 | Left Back Side |
| 7 | Left Back Corner |
| 8 | Left Back |
| 9 | Right Back |
| 10 | Right Back Corner |
| 11 | Right Back Side |

The editor draws the bar as a ring around the keys. Going clockwise from the back-left corner, the
order is 7, 8, 9, 10, 11, 0, 1, 2, 3, 4, 5, 6.

### Movement

The animations run on top of your per-key colours. They are streamed at 30 frames a second over one
open HID handle, from a background thread. They pause while the screen is locked or the laptop is
asleep.

| Movement | What it does |
|---|---|
| Cloud | four sine waves added together, mapped to the full colour wheel, with slow drift |
| Swirl | colour follows the angle around the keyboard's centre, with a twist that grows outward over time |
| Rainbow sweep | rainbow moving left/right, back/front, or around |
| Colour wave | a soft band of one colour passing over your layout |
| Breathe | your layout fading between 8% and 100% |
| Light bar chase | a trail four segments long running round the bar; keys keep your colours |

## 2026-12-21: ROG Control compared with Armoury Crate

What was measured:

- CPU from Windows performance counters, averaged over 60 s (30 samples of 2 s), as a percentage
  of the whole machine.
- Frame rate from a USBPcap capture of the keyboard over the same 60 s.

| | Armoury Crate, idle | AURA Creator, moving layer | ROG Control, Swirl |
|---|---|---|---|
| CPU, % of whole machine | 0.50 | 0.59 | 0.18 |
| CPU with nothing moving | 0.50 | 0.50 | 0 (one frame, then idle) |
| Frames sent to the keyboard | about 1 a second, even for a static layer | 15.6 a second (63 ms median gap, 58-82 ms) | 30 a second |
| Processes / memory | 23 processes, about 1 GB | adds AuraEditor, 245 MB | 1 process, 61 MB |

Armoury Crate's CPU by process:

| Process | Idle (AURA Creator closed) | Moving layer |
|---|---|---|
| LightingService | 0.445 | 0.454 |
| AuraEditor (AURA Creator) | not running | 0.071 |
| ArmouryCrate | 0.000 | 0.035 |
| Aura Wallpaper Service | 0.018 | 0.018 |
| ArmouryCrate.UserSessionHelper | 0.013 | 0.011 |
| ArmouryCrate.Service | 0.012 | 0.003 |
| ROG Live Service | 0.008 | below 0.001 |

### How each one drives the keyboard

Both use the same direct mode: each frame is 12 key packets plus 1 light-bar packet.

- **Armoury Crate:** AURA Creator only edits the design. LightingService, a background service that
  is always on, works out every frame and sends it. It keeps resending even when nothing moves.
- **ROG Control:** the app works out and sends each frame itself, at twice the rate, for about a
  third of the CPU. A static layout is sent once.

Armoury Crate's constant resending overrides anything else that writes to the keyboard, so it
has to be off for ROG Control's lighting to stay. It is off on this laptop.

## 2026-12-22: movement checked

Rainbow sweep (left to right), Colour wave (white band), Breathe and Light bar chase (clockwise)
were each run on the keyboard and work as described. Cloud and Swirl had already been confirmed
the day before.

## 2026-12-22: effects after per-key mode

With the keyboard showing a per-key frame (Swirl, app stopped), a plain effect command
(`B3` static green, then `B5`, `B4`) turned the keys and the light bar solid green, and the
firmware's Breathing effect (red and blue) then ran as normal. Starting the app again put Swirl
back. So the two modes switch cleanly in both directions, with no reset needed.

## 2026-12-22: power-state lighting (`5D BD 01 kb bar logo rear FF`)

What was tested, one value at a time, with you looking at the laptop:

| Byte | Value | Keys / bar while awake |
|---|---|---|
| keyboard | 0x01, 0x02, 0x04, 0x07 | keys dark |
| keyboard | 0x08 | keys lit (per-key mode and effect mode) |
| light bar | 0x10 | bar dark |
| light bar | 0x04 | bar lit |

- The keyboard's awake bit is 0x08. The 2026-12-19 note ("bit 1") was wrong, and the app's old
  default (0x03) turned the keys off. That was the first bug you reported.
- The light bar's awake bit is 0x04, as the code already had it.
- The keyboard byte probably uses the interleaved layout from asusctl (logo boot 0x01, keys boot
  0x02, logo awake 0x04, keys awake 0x08, sleep 0x10/0x20, shutdown 0x40/0x80). Only the keys' awake
  bit is confirmed.
- **Sleep:** Windows sleep on this laptop is Modern Standby. It turned every light off, even with
  every bit on (three sleeps, 8-30 s each).
- **Lid closed** (lid set to do nothing) is what brings in the firmware's sleep lighting. With the
  bar's sleep bit (0x08) on, closing the lid made the bar, logo and lid panel pulse, and opening
  it left the keys pulsing too: the firmware had left per-key mode. With that bit off, the bar and
  logo keep swirling and the keys go dark while the lid is shut.
- The light settings for boot and awake are now the default (keys 0x5F, bar 0x06): no sleep
  pulse while the lid is shut.

## 2026-12-22: three fixes found while testing

- **Opening the window from the tray crashed the app.** The cause was a stack overflow: setting
  ShowInTaskbar while minimised rebuilt the window, which raised Resize, which set it again. There
  were three crashes in the Windows error archive, read with dotnet-dump.
- **The app's power settings used the wrong keyboard bit.** Fixed as above.
- **The animation did not start when the app was started any way except at sign-in** (for example
  after `install.ps1`). The keyboard held the old copy's last frame. Saved settings now apply on
  every start.

Added at the same time:
- A watchdog restarts per-key movement if it should be running and isn't.
- The stream re-sends the per-key mode switch every 2 s, so it recovers if the firmware takes over.
- A short log at `%LOCALAPPDATA%\RogControl\log.txt`.

## Not yet checked

- Shutdown lighting bits (tried 2026-12-24, no effect seen), and the logo and rear bytes.
- Performance mode 3 and the names of the Mini LED modes.

## 2026-12-23

**New look.** Dark theme with custom-drawn controls (angled buttons, switches, sliders, dark
drop-downs and scroll bars, dark title bar), a sidebar of pages, and a strip of live readings.

**AniMe Vision lid, driven directly.** Armoury Crate was turned back on for a few minutes and played a
GIF on the lid while USBPcap recorded the lid's USB device (`0B05:193B`): 4,450 frames in 5.5
minutes, about 16 a second (63 ms apart). Each frame is three 640-byte feature reports on report
`0x5E`: two halves of a 1,254-byte buffer (`5E C0 02 01 00 73 02`, `5E C0 02 74 02 73 02`) and a show
command (`5E C0 03`). Start-up: `5E "ASUS Tech.Inc."`, `5E C4 01 80`, `5E C3 01`, `5E C0 04 03`.
Bytes 1-810 carry the 810 LEDs; byte 0 was never lit.

LED order, tested on the lid: lighting LEDs 1-68 gave a triangle in the band's top corner (not a line
along the band), and LEDs 391-420 gave one horizontal row across the middle. So the order is by
rows from the top corner, left to right, rows of 2, 4, ... 30 LEDs and then 30 each. Armoury Crate
was disabled again afterwards with the same script.

AniMe Studio's editor was then ported into the app as the AniMe Vision page and checked on the lid
(scrolling text played, Stop darkened it).

**Renamed to Amplithian Control** (0.2.0). Settings, key map and lid library move from the old
`RogControl` folders on first start; the installers remove the old copy and its start-up entry.

### Lighting page: which mode is in use

- A **Keyboard shows** card at the top of the Lighting page has two radio buttons: *Firmware effect* and *Per-key colours*. The one in use is filled, and its card below is outlined in red and tagged IN USE.
- Choosing *Firmware effect* closes the per-key editor if it is open and applies the effect set in its card. Choosing *Per-key colours* puts the saved colours and movement back; with none saved, it opens the editor. Apply effect and the editor still switch modes, and the radio buttons follow.
- Brightness moved into that card: one setting covers the keyboard and light bar in either mode.

### NVIDIA readings

- The ASUS firmware's GPU temperature (0x00120097) reads 0 on this laptop, so the strip's GPU tile showed "—". The app now reads the GPU from NVML (`nvml.dll`, installed by the NVIDIA driver; what `nvidia-smi` reads): temperature, power, clock, VRAM clock, load and VRAM used, on a new NVIDIA GPU card on the Graphics page, and the strip's GPU temperature.
- Matches the NVIDIA app (57 °C, about 102 W, 2782 MHz, 14101 MHz, 78%). NVML has no GPU voltage; NVIDIA keeps that to its private NvAPI.
- Asking NVML wakes a sleeping hybrid GPU, so: never read in Eco; always in Ultimate; in Standard only while the window is open, and the driver handle is closed otherwise.

## 2026-12-24

### Fixes

- **Opening the window from the tray** could leave it minimised with no taskbar button, so it looked
  as if the app had crashed. Changing ShowInTaskbar rebuilds the window, and every rebuild while
  minimised or hidden went wrong. The taskbar button is no longer switched: minimise and close hide
  the window, the tray restores it, and `--tray` starts it hidden.
- **Breathe** dimmed in a straight line down to 8% power, which looked like a hard dip near off on
  every breath. It now swings in perceived brightness, from 40% to full, through a 2.2 gamma.
- **Keys painted off lit up** as soon as a movement was chosen: cloud, swirl and rainbow make their own
  colour for every key, and wave and chase pass a colour over all of them. Off now stays off under
  every movement, unless nothing at all is painted.
- **The light bar blinked every two seconds** while a movement ran. The stream resent the keyboard's
  start-up and per-key mode switch on that timer (added 2026-12-22, above). It is now sent with the
  first frame, and again when the lid opens (the lid-switch power-setting notification) or the screen
  unlocks. Opening the lid also puts still per-key colours back.

### Power off and on

Shutdown lighting was turned on for the keys (`0x80`) and the light bar (`0x10`) for this test.

| Test | Lights while off | After sign-in |
|---|---|---|
| Shut down (Fast Startup on, so Windows hibernates: Kernel-Power 42) | every light dark, the laptop fully off | app started from the sign-in entry in the tray; movement and lid animation running |
| Restart (full boot) | keys, light bar and lid stayed lit through the restart | the same |

- Both times the power plans (lid does nothing, no sleep or hibernate timeouts), the ASUS services,
  the sign-in entry and the app's settings were unchanged, and the log showed no failures.
- The shutdown bits made no visible difference when the laptop was off. Lights staying on through a
  restart does not prove them either: a restart may never take power from the keyboard. Still
  unconfirmed. They were turned back off after the test.

## 2026-12-28: lights went dark (bug, open)

Reported by the owner. Nothing below was set by hand:
- In per-key mode (key mapping), the top macro keys M1 to M5 (LEDs 2 to 6) went dark. They were not painted off: the saved per-key colours for them are red and blue, not black.
- Switching "Keyboard shows" to firmware lit the keyboard. Then the brightness control flip-flopped a few times and went to 0, so the keys, bar and logo went dark. settings.json was saved with `AuraBrightness: 0` at 12:00:34, ten seconds after the app started.
- The running build was a stale 0.2.0 test build (`publish\`, de68901) opened from Start search, not the installed 0.2.1. It is not yet known whether 0.2.1 has the same bugs.
- Leads to check: the brightness slider's change handler firing during the radio-card switch, or a firmware read-back while `_loading` is false; the two-second per-key watchdog re-entering per-key against a firmware choice (the flip-flop); per-key frames not reaching LEDs 2 to 6.
- Done: brightness set back to 3, installed 0.2.1 restarted in the tray, Start menu shortcut added (Install.ps1 still makes none), stale `publish\` deleted.

## 2026-12-31: lid animations in sections

- An animation's frames can be marked as intro, pause and end, in that order. The intro plays once, the
  end loops after it, and the pause loops while the screen is locked; unlocking carries on where the
  intro or end had got to. With no marks it loops whole, as before.
- Stored in project.json as `"sections": {"pause": n, "end": n}` (first frame of each, from 0; either may
  be missing). AniMe Studio ignores it, and drops it if it saves the project. GIFs hold every frame in order.
- The lid player now keeps "asleep" and "screen locked" apart, so waking while still locked no longer
  starts the main animation behind the lock screen.
- Checked with a harness (playing order, marks moving with added and removed frames, save and load, the
  editor page). Not yet checked on the lid with a real screen lock.

### Lid LED order corrected

- A video of the lid showed pictures leaning, smeared sideways and with stray LEDs at the left edge. The
  order worked out on 2026-12-23 was wrong in two ways: each grid row is really two rows of LEDs (even
  columns, then odd columns half a row lower), sent one after the other, not zigzag; and the first LED is
  `buf[0]`, not `buf[1]`. Rows are 1, 1, 2, 2 .. 14, 14, then 15 LEDs each.
- Found by laying the frames that were sent over the video: with the corrected order every lit LED falls
  where it should, and it fits best at all six moments sampled (climb, bull, flag).
- Low levels look much brighter on the lid than in the editor (23 of 255 reads as clearly lit).
- Confirmed on the lid the same day from a second video: the climber stands upright and the bull is symmetrical, with no stray LEDs.

## 2027-01-01: ready-made lid animations

- Added 14 animations that ship inside the exe: the twelve zodiac signs, Happy New Year fireworks, and
  Mountain Climb with the Taurus sign as its pause section. Library > "Add ready-made" copies in those
  not already in the library; it never overwrites.
- `animations/make_animations.py` draws them (Python and Pillow, nothing else from this PC).
- Checked in previews and a harness; not yet seen on the lid.

### M1 to M5 going dark (2026-12-28 bug): likely cause, fix on test

- The owner saw them go dark and come back as light-bar segments were clicked, in what looked like a
  cycle of six, and also with no click at all.
- M1 to M5 (LEDs 2 to 6) are the only lit LEDs in the first colour packet (LEDs 0 to 15). Each click sent
  the mode switch and then that packet at once, and still colours were sent only once. A missed first
  packet would darken exactly these keys. Not proven: the keyboard gives no answer. The cycle of six, and
  what darkens them without a click, are not explained.
- Now still colours go through the same open stream as movement: no mode switch on a click, the frame
  sent twice after a change, then once a second. 0.02% CPU. Waiting for the owner's test.

### Typed words

- Create > Type (T): a word, how each letter enters (nine ways, all alike or letter by letter), how long
  it stays, how it leaves (ten ways). It previews in the lid view without touching the animation, then goes
  at the end, after the current frame, or in place of everything. Drawn by `LidType.cs`.
- The Happy New Year fireworks no longer end by fading HAPPY back in, so a word can follow them.
- Checked with a harness and pictures of every effect; not yet seen on the lid.

### Quit and the tray icon

- Quit dropped an unsaved lid animation without a word, and one was lost that way. It now asks: save,
  quit without saving, or cancel. A failed save cancels the quit. Windows shutting down is not held up.
- One click on the tray icon opens the window (it took a double-click).

### Keyboard lights follow the lid (2027-01-01, not yet seen on the laptop)

- `LidLights`: the lid player hands over each frame it has sent; the keyboard's Animator puts the result
  over its own colours at 30 fps while frames keep coming, then goes back to one frame a second.
- A burst is 24 LEDs' worth of new light in a frame, 1.4 times the frame before and twice the median of
  the last half second. In Happy New Year that finds the words and the shells; the zodiac signs set off none.
- Left and right change places between lid and keyboard, because the lid is drawn as seen from behind.
- Bar segments painted off do light in a flash; keys painted off stay off.

### Typed words that were never saved (2027-01-01)

- The preview looked like the animation, the buttons that place the words were below the fold, and Save
  kept the near-empty animation. Save and Play on lid now put previewed words in first (all of it if the
  animation is blank, else at the end; changed words replace the ones put in before), and the buttons sit
  under the text box. Quit and New count words not yet placed as unsaved.
- Words that need more than 600 frames are sped up evenly to fit; the last ones used to be cut off.
