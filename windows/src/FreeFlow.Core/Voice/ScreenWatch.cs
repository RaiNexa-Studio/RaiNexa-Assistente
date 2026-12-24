namespace FreeFlow.Core.Voice;

/// <summary>Compares small grayscale pictures of the screen, taken several times a second between model turns.</summary>
public static class ScreenWatch
{
    public const int Width = 320;
    public const int Height = 180;
    private const int Noticeable = 24;

    /// <summary>Share of the picture that looks different, 0 to 1.</summary>
    public static double Difference(byte[] before, byte[] after) => Difference(before, after, 0, 0, Width, Height);

    /// <summary>
    /// True when what is under a point no longer looks like it did, so a click planned earlier would hit
    /// something else. Tolerates a blinking caret or a hover colour on part of the area.
    /// </summary>
    public static bool TargetChanged(byte[] before, byte[] after, double x, double y)
    {
        var cx = (int)(x * Width);
        var cy = (int)(y * Height);
        return Difference(before, after, Math.Max(0, cx - 10), Math.Max(0, cy - 4), Math.Min(Width, cx + 11), Math.Min(Height, cy + 5)) > 0.4;
    }

    private static double Difference(byte[] before, byte[] after, int left, int top, int right, int bottom)
    {
        if (before.Length != after.Length || right <= left || bottom <= top) return 1;
        var changed = 0;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                if (Math.Abs(before[(y * Width) + x] - after[(y * Width) + x]) > Noticeable) changed++;
            }
        }

        return (double)changed / ((right - left) * (bottom - top));
    }
}
