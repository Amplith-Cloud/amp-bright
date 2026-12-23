using AmplithianControl.Native;

namespace AmplithianControl;

/// <summary>
/// Where each LED sits, in grid cells: the keys on the 21-wide grid, framed by the light bar
/// (back edge on top, front edge below), the logo and other zones in a row under that.
/// Used both to draw the editor and to move animations across the laptop.
/// </summary>
static class LedLayout
{
    public const int Cols = Aura.GridWidth + 2; // keys plus a bar column each side

    /// <summary>The light bar, clockwise seen from above, starting at the back-left corner (LED offsets from BarStart).</summary>
    public static readonly int[] RingClockwise = { 7, 8, 9, 10, 11, 0, 1, 2, 3, 4, 5, 6 };

    /// <summary>The last key row that has an LED (row 7 of the grid is empty on the SCAR 18).</summary>
    public static int LastKeyRow(KeyMap map) =>
        Enumerable.Range(0, Aura.KeyLeds).Where(i => !map.Absent.Contains(i)).Select(i => i / Aura.GridWidth).DefaultIfEmpty(7).Max();

    /// <summary>Front edge row of the bar.</summary>
    public static int Bottom(KeyMap map) => LastKeyRow(map) + 2;

    /// <summary>Cells c0..c1, r0..r1 (inclusive) covered by LED i.</summary>
    public static (int c0, int r0, int c1, int r1) Cells(int i, int bottom)
    {
        if (i < Aura.KeyLeds) { int c = i % Aura.GridWidth + 1, r = i / Aura.GridWidth + 1; return (c, r, c, r); }
        if (i >= Aura.BarStart)
        {
            int mid = bottom / 2, r = Cols - 1, half = Aura.GridWidth / 2;
            // Segment order as mapped on a G835LXG, 2026-12-21: round the laptop from the right front side.
            return (i - Aura.BarStart) switch
            {
                0 => (r, mid + 1, r, bottom - 1),        // Right Front Side
                1 => (r, bottom, r, bottom),             // Right Front Corner
                2 => (half + 2, bottom, r - 1, bottom),  // Right Front
                3 => (1, bottom, half, bottom),          // Left Front
                4 => (0, bottom, 0, bottom),             // Left Front Corner
                5 => (0, mid + 1, 0, bottom - 1),        // Left Front Side
                6 => (0, 1, 0, mid),                     // Left Back Side
                7 => (0, 0, 0, 0),                       // Left Back Corner
                8 => (1, 0, half, 0),                    // Left Back
                9 => (half + 2, 0, r - 1, 0),            // Right Back
                10 => (r, 0, r, 0),                      // Right Back Corner
                _ => (r, 1, r, mid),                     // Right Back Side
            };
        }
        int z = i - Aura.KeyLeds; // logo and other zones
        return (z, bottom + 2, z, bottom + 2);
    }

    /// <summary>Centre of LED i in grid units (x across, 0 = left; y down, 0 = back).</summary>
    public static (float x, float y) Center(int i, int bottom)
    {
        var (c0, r0, c1, r1) = Cells(i, bottom);
        return ((c0 + c1 + 1) / 2f, (r0 + r1 + 1) / 2f);
    }
}
