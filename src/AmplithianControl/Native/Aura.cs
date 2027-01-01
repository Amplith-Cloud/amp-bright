using System.Drawing;
using System.Text;

namespace AmplithianControl.Native;

public enum AuraMode : byte
{
    Static = 0, Breathe = 1, ColorCycle = 2, Rainbow = 3, Starry = 4, Rain = 5,
    Highlight = 6, Laser = 7, Ripple = 8, Pulse = 10, Comet = 11, Flash = 12,
}

public enum AuraSpeed : byte { Slow = 0xE1, Medium = 0xEB, Fast = 0xF5 }

/// <summary>Which lights are on in each power state, per zone.</summary>
public sealed class AuraPower
{
    public bool[] Keyboard { get; set; } = { true, true, false, false }; // boot, awake, sleep, shutdown
    public bool[] Lightbar { get; set; } = { true, true, false, false };
    public bool[] Logo { get; set; } = { true, true, false, false };
    public bool[] Rear { get; set; } = { true, true, false, false };
}

/// <summary>
/// ASUS Aura over the keyboard's vendor HID collection (0B05:19B6, usage page FF31, report 0x5D).
/// Effects, colours, brightness and power states use the long-established Aura messages.
/// Per-key colour is "direct" mode on the same collection (5D BC ...), as OpenRGB's Aura Core
/// laptop controller does it; confirmed on a G835LXG 2026-12-21 (LED 21 = Esc).
/// 0B05:193B (report 0x5E, 640 bytes) is the lid's AniMe/Slash matrix, not the keyboard.
/// </summary>
public static class Aura
{
    const byte Id = 0x5D;
    public const ushort Vid = 0x0B05, KeyboardPid = 0x19B6, LightingPid = 0x193B;

    /// <summary>
    /// LED numbering used by this app (kept stable so saved maps and colours still fit):
    ///   0..166   keys, a grid 21 wide (index = row * 21 + column)
    ///   167..184 the frame's closing packet: 167 is the logo, the rest unused on the SCAR 18
    ///   185..196 the light bar, 12 segments, in its own packet (5D BC 02 01 ...)
    /// Seen from AURA Creator with USBPcap on 2026-12-21: keys go 16 a packet up to 168 LEDs (the last
    /// packet carries 8), then the bar packet with 12 colours, then the closing packet.
    /// </summary>
    public const int KeyLeds = 167, ExtraLeds = 18, BarStart = KeyLeds + ExtraLeds, BarLeds = 12,
        TotalLeds = BarStart + BarLeds, GridWidth = 21, KeyPacketLeds = 168;

    // The keyboard has two FF31 collections: COL04 takes report 0x5D (Aura), COL03 takes 0x5A (input).
    // A report sent to a collection with another id is refused, so each goes only where its id belongs.
    // Only 0x5D is written: see SetBrightness.

    /// <summary>The Aura collections (feature report 0x5D).</summary>
    public static List<Hid.Device> Devices() =>
        Hid.Find(Vid, KeyboardPid, 0xFF31).Where(d => d.FeatureReportId == Id).ToList();

    static bool Send(IEnumerable<byte[]> reports, byte id = Id)
    {
        var devs = Hid.Find(Vid, KeyboardPid, 0xFF31).Where(d => d.FeatureReportId == id).ToList();
        if (devs.Count == 0) return false;
        bool ok = true;
        foreach (var d in devs)
            foreach (var r in reports)
                ok &= Hid.SetFeature(d, r);
        return ok;
    }

    static IEnumerable<byte[]> Init(byte id = Id) => new[]
    {
        new byte[] { id, 0xB9 },
        Encoding.ASCII.GetBytes(((char)id) + "ASUS Tech.Inc."), // ']' is 0x5D, 'Z' is 0x5A
        new byte[] { id, 0x05, 0x20, 0x31, 0x00, 0x1A },
    };

    public static bool SetEffect(AuraMode mode, Color c1, Color c2, AuraSpeed speed)
    {
        var m = new byte[17];
        m[0] = Id; m[1] = 0xB3; m[2] = 0x00; // zone 0: everything
        m[3] = (byte)mode;
        m[4] = c1.R; m[5] = c1.G; m[6] = c1.B;
        m[7] = (byte)speed;
        m[8] = 0x00; // direction
        m[9] = (byte)(mode == AuraMode.Breathe ? 0x01 : 0x00); // second colour in use
        m[10] = c2.R; m[11] = c2.G; m[12] = c2.B;
        return Send(Init().Concat(new[] { m, new byte[] { Id, 0xB5, 0, 0, 0 }, new byte[] { Id, 0xB4 } }));
    }

    /// <summary>0 off .. 3 brightest.</summary>
    public static bool SetBrightness(int level)
    {
        // 0x5D only. A copy sent to the input collection (0x5A, COL03) on 2026-12-19 was followed by
        // every light going dark; nothing about that collection is known, so nothing is sent there.
        byte l = (byte)Math.Clamp(level, 0, 3);
        return Send(Init().Append(new byte[] { Id, 0xBA, 0xC5, 0xC4, l }));
    }

    /// <summary>
    /// Lights back on: every zone allowed in every power state, full brightness, then the given effect.
    /// Brought the test laptop's keyboard back on 2026-12-19 after it went dark.
    /// </summary>
    public static bool LightsOn(AuraMode mode, Color c1, Color c2, AuraSpeed speed)
    {
        bool ok = Send(Init().Append(new byte[] { Id, 0xBD, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }));
        ok &= SetBrightness(3);
        ok &= SetEffect(mode, c1, c2, speed);
        return ok;
    }

    /// <summary>
    /// One colour per LED (TotalLeds of them). Switches the keyboard to direct mode (5D BC), then
    /// sends the keys 16 per packet: 5D BC 00 01 01 01 [start] [count] 00 R G B ..., the light bar
    /// as 5D BC 02 01 00 00 00 00 00 R G B x12, then the closing packet 5D BC 00 01 04 00 00 00 00
    /// R G B ... (logo first).
    /// The firmware does not keep it: it is gone after a power cycle, so it is sent again at sign-in.
    /// One frame on its own, for the key mapper; everything else goes through DirectStream. The frame is
    /// sent twice: see Animator.Run for what can happen to the first packet after the mode switch.
    /// </summary>
    public static bool SetDirect(IReadOnlyList<Color> leds)
    {
        bool ok = Send(Init().Append(new byte[] { Id, 0xBC }).Concat(DirectFrame(leds)));
        Thread.Sleep(40);
        return ok & Send(DirectFrame(leds));
    }

    /// <summary>The reports for one per-key frame (keys, light bar, closing packet), no mode switch.</summary>
    static List<byte[]> DirectFrame(IReadOnlyList<Color> leds)
    {
        var reports = new List<byte[]>(13);
        Color At(int i) => i < leds.Count ? leds[i] : Color.Black;
        for (int start = 0; start < KeyPacketLeds; start += 16)
        {
            int n = Math.Min(16, KeyPacketLeds - start);
            var m = new byte[64];
            m[0] = Id; m[1] = 0xBC; m[2] = 0x00; m[3] = 0x01; m[4] = 0x01; m[5] = 0x01;
            m[6] = (byte)start; m[7] = (byte)n; m[8] = 0x00;
            for (int k = 0; k < n; k++) { var c = start + k < KeyLeds ? At(start + k) : Color.Black; m[9 + k * 3] = c.R; m[10 + k * 3] = c.G; m[11 + k * 3] = c.B; }
            reports.Add(m);
        }
        var bar = new byte[64];
        bar[0] = Id; bar[1] = 0xBC; bar[2] = 0x02; bar[3] = 0x01;
        for (int k = 0; k < BarLeds; k++) { var c = At(BarStart + k); bar[9 + k * 3] = c.R; bar[10 + k * 3] = c.G; bar[11 + k * 3] = c.B; }
        reports.Add(bar);
        var last = new byte[64];
        last[0] = Id; last[1] = 0xBC; last[2] = 0x00; last[3] = 0x01; last[4] = 0x04;
        for (int k = 0; k < ExtraLeds; k++) { var c = At(KeyLeds + k); last[9 + k * 3] = c.R; last[10 + k * 3] = c.G; last[11 + k * 3] = c.B; }
        reports.Add(last);
        return reports;
    }

    /// <summary>
    /// Per-key frames many times a second (animation): the collection stays open. If a write fails
    /// (device gone, sleep), the next frame reopens it. The mode switch goes with the first frame and
    /// again only when asked (Resync): the firmware can leave per-key mode on its own (closing the
    /// lid with sleep lighting on starts its pulse), and frames sent outside per-key mode are ignored
    /// without an error. It used to be sent every two seconds, and each one blinked the light bar.
    /// </summary>
    public sealed class DirectStream : IDisposable
    {
        Hid.Writer? _w;
        volatile bool _needMode = true;

        /// <summary>Send the mode switch again with the next frame.</summary>
        public void Resync() => _needMode = true;

        public bool Frame(IReadOnlyList<Color> leds)
        {
            if (_w == null)
            {
                var d = Devices().FirstOrDefault();
                if (d == null || (_w = Hid.Writer.Open(d)) == null) return false;
                _needMode = true;
            }
            if (_needMode)
            {
                _needMode = false;
                foreach (var r in Init().Append(new byte[] { Id, 0xBC })) _w.Send(r);
            }
            bool ok = true;
            foreach (var r in DirectFrame(leds)) ok &= _w.Send(r);
            if (!ok) { _w.Dispose(); _w = null; }
            return ok;
        }

        public void Dispose() { _w?.Dispose(); _w = null; }
    }

    /// <summary>
    /// 5D BD 01 [keyboard] [light bar] [logo] [rear] FF.
    ///   Keyboard byte, awake: bit 3 (0x08), tested on a G835LXG 2026-12-22 in per-key and in effect
    ///   mode: 0x08 lights the keys; 0x01, 0x02, 0x04 and 0x07 leave them dark. (The 2026-12-19 note
    ///   "awake is bit 1" was wrong, and the old default 0x03 turned the keys off.) The rest of the
    ///   byte is probably asusctl's interleaved layout (logo boot 0x01, keys boot 0x02, logo awake
    ///   0x04, keys awake 0x08, then sleep 0x10/0x20, shutdown 0x40/0x80), not confirmed.
    ///   Light bar byte, awake: bit 2 (0x04), tested the same day (0x10 leaves it dark); boot 1,
    ///   sleep 3, shutdown 4 assumed.
    ///   Logo and rear bytes: not worked out.
    /// Sleep: Windows sleep here is Modern Standby, and it turns every light off whatever the bits.
    /// Closing the lid (set to do nothing) is what brings in the firmware's sleep lighting: with the
    /// bar's sleep bit on, the bar, logo and lid panel pulse; with it off, they keep their awake
    /// lighting and the keys go dark. Shutdown bits not yet tested.
    /// </summary>
    public static bool SetPower(AuraPower p)
    {
        static byte Bits(bool[] s, int shift) =>
            (byte)(((s[0] ? 1 : 0) | (s[1] ? 2 : 0) | (s[2] ? 4 : 0) | (s[3] ? 8 : 0)) << shift);
        // Keyboard: keys boot/awake/sleep/shutdown at 0x02/0x08/0x20/0x80 (awake confirmed);
        // the logo bits between them are left on, as they were before these settings were touched.
        static byte Keys(bool[] s) =>
            (byte)(0x55 | (s[0] ? 0x02 : 0) | (s[1] ? 0x08 : 0) | (s[2] ? 0x20 : 0) | (s[3] ? 0x80 : 0));
        return Send(Init().Append(new byte[] { Id, 0xBD, 0x01, Keys(p.Keyboard), Bits(p.Lightbar, 1), Bits(p.Logo, 0), Bits(p.Rear, 0), 0xFF }));
    }
}
