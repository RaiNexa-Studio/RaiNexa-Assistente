using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace RaiNexa.Windows.UI;

/// <summary>
/// What RaiNexa answers, in full, at the bottom right of the screen. It grows upwards with the text, up to about half the
/// screen, and leaves by itself. Clicks go through it, so it is never in the way of the user or of the work.
/// </summary>
internal sealed class ReplyPanel : LayeredWindow
{
    private const double FadeIn = 0.15;
    private const double FadeOut = 0.5;
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 33 };
    private Bitmap? _picture;
    private Point _place;
    private DateTime _since;
    private DateTime _until;
    private double _shown = -1;

    public ReplyPanel() : base(clickThrough: true)
    {
        _clock.Tick += (_, _) => Fade();
    }

    /// <summary>Time to notice it, look over and read it calmly.</summary>
    public static TimeSpan ReadingTime(string text) => TimeSpan.FromSeconds(Math.Clamp(4 + (text.Length / 13.0), 6, 75));

    public void Tell(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return;
        Text = text; // Never drawn from here; for screen readers.
        if (!IsHandleCreated) CreateHandle();
        var area = Screen.PrimaryScreen!.WorkingArea;
        var scale = DeviceDpi / 96f;
        _picture?.Dispose();
        _picture = ReplyArt.Paint(text, area.Size, scale);
        _place = new Point(area.Right - _picture.Width, area.Bottom - _picture.Height);
        var now = DateTime.UtcNow;
        // A reply that takes the place of another does not blink.
        _since = _clock.Enabled ? now - TimeSpan.FromSeconds(FadeIn) : now;
        _until = now + ReadingTime(text);
        _shown = -1;
        if (!Visible) Show();
        _clock.Start();
        Fade();
    }

    /// <summary>The user went on to something else.</summary>
    public void Dismiss()
    {
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(FadeOut);
        if (_until > end) _until = end;
    }

    private void Fade()
    {
        var now = DateTime.UtcNow;
        if (now >= _until || _picture is null)
        {
            _clock.Stop();
            Hide();
            return;
        }

        var opacity = Math.Clamp(Math.Min((now - _since).TotalSeconds / FadeIn, (_until - now).TotalSeconds / FadeOut), 0.02, 1);
        if (opacity == _shown) return;
        _shown = opacity;
        Present(_picture, _place, opacity);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clock.Dispose();
            _picture?.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Drawing of the reply, apart from the window so it can be looked at on its own.</summary>
internal static class ReplyArt
{
    private const int Margin = 14;
    private const int Side = 18;
    private const int Top = 44;
    private const int Bottom = 18;

    /// <summary>
    /// The size of letters and the width that keep the whole text within the lower half; only a text too long even for that
    /// goes higher, because a cut answer is worse than a tall one.
    /// </summary>
    private static (float Letters, float Width, float Height) Fit(Graphics g, string text, SizeF screen)
    {
        var half = (screen.Height / 2) - (Margin * 2) - Top - Bottom;
        var normal = Math.Min(380, screen.Width - (Margin * 2) - (Side * 2));
        var wide = Math.Max(normal, (screen.Width / 2) - (Margin * 2) - (Side * 2));
        foreach (var (letters, width) in new[] { (16f, normal), (15f, normal), (15f, (normal + wide) / 2), (14f, wide), (13f, wide) })
        {
            var size = Measure(g, text, letters, width);
            if (size.Height <= half) return (letters, size.Width, size.Height);
        }

        var last = Measure(g, text, 13f, wide);
        return (13f, last.Width, Math.Min(last.Height, screen.Height - (Margin * 2) - Top - Bottom));
    }

    private static SizeF Measure(Graphics g, string text, float letters, float width)
    {
        using var font = Letters(letters);
        var size = g.MeasureString(text, font, new SizeF(width, 100000), CapsuleArt.TextFormat);
        // A little to spare: a line that does not fit entirely would be left out.
        return new SizeF(Math.Min(width, size.Width + 4), size.Height + (letters / 2));
    }

    private static Font Letters(float size, FontStyle style = FontStyle.Regular) => new("Segoe UI", size, style, GraphicsUnit.Pixel);

    /// <param name="screen">Usable area, in pixels.</param>
    public static Bitmap Paint(string text, Size screen, float scale)
    {
        using var probe = new Bitmap(1, 1);
        using var ruler = Graphics.FromImage(probe);
        ruler.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var (letters, width, height) = Fit(ruler, text, new SizeF(screen.Width / scale, screen.Height / scale));
        width = Math.Max(width, 150);

        var body = new RectangleF(Margin, Margin, width + (Side * 2), height + Top + Bottom);
        var picture = LayeredWindow.Canvas((int)Math.Ceiling((body.Width + (Margin * 2)) * scale), (int)Math.Ceiling((body.Height + (Margin * 2)) * scale));
        using var g = Graphics.FromImage(picture);
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        for (var i = 5; i > 0; i--)
        {
            using var soft = CapsuleArt.Round(RectangleF.Inflate(body, i, i), 16 + i);
            using var shade = new SolidBrush(Color.FromArgb(14, 0, 0, 0));
            g.FillPath(shade, soft);
        }

        using (var shape = CapsuleArt.Round(body, 16))
        using (var fill = new SolidBrush(Color.FromArgb(246, Brand.Graphite)))
        using (var edge = new Pen(Color.FromArgb(48, Brand.Light), 1))
        {
            g.FillPath(fill, shape);
            g.DrawPath(edge, shape);
        }

        CapsuleArt.PaintFace(g, new PointF(body.X + Side + 11, body.Y + 24), CapsuleMood.Waiting, CapsuleArt.LookAt(CapsuleMood.Waiting, 1, 0), -1);
        using var name = Letters(13, FontStyle.Bold);
        using var teal = new SolidBrush(Brand.Teal);
        g.DrawString("Rainexa", name, teal, new PointF(body.X + Side + 32, body.Y + 24 - (name.GetHeight(96) / 2)), StringFormat.GenericTypographic);
        using var font = Letters(letters);
        using var ink = new SolidBrush(Brand.Light);
        g.DrawString(text, font, ink, new RectangleF(body.X + Side, body.Y + Top, width, height), CapsuleArt.TextFormat);
        return picture;
    }
}
