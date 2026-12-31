using System.Text;

namespace AmplithianControl.Native;

/// <summary>
/// The AniMe Vision lid: 810 white LEDs behind the lid, USB 0B05:193B, HID collection COL02,
/// feature report 0x5E, 640 bytes. Worked out from Armoury Crate with USBPcap on 2026-12-23 and
/// confirmed on the lid the same day (LED order corrected later, below).
///   Init:  5E "ASUS Tech.Inc."   5E C4 01 80   5E C3 01   5E C0 04 03
///   Frame: 5E C0 02 01 00 73 02 + buf[0..626]
///          5E C0 02 74 02 73 02 + buf[627..1253]
///          5E C0 03
/// buf is 1254 bytes; LED n (0..809) is buf[n], brightness 0..255; the rest is unused.
/// LEDs run along each physical row, top to bottom: 1, 1, 2, 2 .. 14, 14, then 15 each (LidGeometry.Hw).
/// Order and start were corrected on 2026-12-31 from a video of the lid.
/// A still frame stays without refreshing. Nothing is ever written to the keyboard (0B05:19B6).
/// </summary>
public static class Lid
{
    public const ushort Vid = 0x0B05, Pid = 0x193B;
    const byte Id = 0x5E;
    public const int Leds = 810, BufLen = 1254, Half = 627;

    /// <summary>The lid's collection: report 0x5E with a 640-byte feature report (COL02).</summary>
    public static Hid.Device? Device() =>
        Hid.Find(Vid, Pid, null)
            .Where(d => d.FeatureReportId == Id && d.FeatureLength >= 640)
            .OrderByDescending(d => d.Path.Contains("col02", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();

    public static bool Present => Device() != null;

    static readonly byte[][] InitReports =
    {
        Encoding.ASCII.GetBytes("^ASUS Tech.Inc."), // '^' is 0x5E
        new byte[] { Id, 0xC4, 0x01, 0x80 },
        new byte[] { Id, 0xC3, 0x01 },
        new byte[] { Id, 0xC0, 0x04, 0x03 },
    };

    /// <summary>The three reports of one frame. leds is in AniMe Studio's order (810 bytes).</summary>
    public static byte[][] FrameReports(ReadOnlySpan<byte> leds)
    {
        var buf = new byte[BufLen];
        var hw = LidGeometry.Hw;
        for (int n = 0; n < Leds && n < leds.Length; n++) buf[hw[n]] = leds[n];
        var a = new byte[7 + Half];
        a[0] = Id; a[1] = 0xC0; a[2] = 0x02; a[3] = 0x01; a[4] = 0x00; a[5] = 0x73; a[6] = 0x02;
        Array.Copy(buf, 0, a, 7, Half);
        var b = new byte[7 + Half];
        b[0] = Id; b[1] = 0xC0; b[2] = 0x02; b[3] = 0x74; b[4] = 0x02; b[5] = 0x73; b[6] = 0x02;
        Array.Copy(buf, Half, b, 7, Half);
        return new[] { a, b, new byte[] { Id, 0xC0, 0x03 } };
    }

    /// <summary>One frame, opening the device for it (init included). For single sends; animation uses Stream.</summary>
    public static bool Show(byte[] leds)
    {
        using var s = new Stream();
        return s.Frame(leds);
    }

    /// <summary>All LEDs dark (a black frame: the display stays on).</summary>
    public static bool Clear() => Show(new byte[Leds]);

    /// <summary>
    /// Display off. 5E C3 01 is in the init and 5E C3 00 is very probably its opposite, but that is
    /// not confirmed, so Off sends a black frame; the next init turns the display back on anyway.
    /// </summary>
    public static bool Off() => Clear();

    /// <summary>
    /// The lid held open for frame after frame. Init is sent on open and again after Reinit (resume
    /// from sleep). A failed write closes it, and the next frame opens and inits it again.
    /// </summary>
    public sealed class Stream : IDisposable
    {
        Hid.Writer? _w;
        volatile bool _reinit;

        public void Reinit() => _reinit = true;

        public bool Frame(ReadOnlySpan<byte> leds)
        {
            if (_w == null)
            {
                var d = Device();
                if (d == null || (_w = Hid.Writer.Open(d)) == null) return false;
                _reinit = true;
            }
            bool ok = true;
            if (_reinit)
            {
                foreach (var r in InitReports) ok &= _w.Send(r);
                _reinit = !ok;
            }
            if (ok) foreach (var r in FrameReports(leds)) ok &= _w.Send(r);
            if (!ok) { _w.Dispose(); _w = null; }
            return ok;
        }

        public void Dispose() { _w?.Dispose(); _w = null; }
    }
}
