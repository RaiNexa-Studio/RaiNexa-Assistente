using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace FreeFlow.Windows.UI;

internal enum CapsuleMood
{
    /// <summary>Microphone closed.</summary>
    Off,

    /// <summary>Listening for its name.</summary>
    Waiting,

    /// <summary>A call is open: everything said is for it.</summary>
    Call,

    /// <summary>The user is talking to it.</summary>
    Hearing,

    Working,
    Paused,
}

/// <summary>RaiNexa's little face at the top of the screen: it shows that it is there, whether it hears you, and what it is doing.</summary>
internal sealed class Capsule : LayeredWindow
{
    private const int FaceSize = 34;
    private const int MaxTextWidth = 460;
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 33 };
    private readonly Font _font = new("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
    private CapsuleMood _mood = CapsuleMood.Off;
    private string _text = "";
    private string _step = "";
    private DateTime _textUntil;
    private double _width = FaceSize;
    private double _height = FaceSize;
    private float _level;
    private double _progress = -1;
    private string _drawn = "";
    private Point _place;

    public Capsule() : base(clickThrough: false)
    {
        Text = "Rainexa"; // Never drawn; names the window for screen readers and tests.
        Cursor = Cursors.Hand;
        _clock.Tick += (_, _) =>
        {
            Ticked?.Invoke();
            Draw();
        };
    }

    /// <summary>About thirty times a second while it is shown, before it is redrawn.</summary>
    public event Action? Ticked;

    public CapsuleMood Mood
    {
        get => _mood;
        set
        {
            if (value != CapsuleMood.Working) _step = "";
            _mood = value;
        }
    }

    public void SetShown(bool shown)
    {
        if (shown == _clock.Enabled) return;
        _clock.Enabled = shown;
        _drawn = "";
        if (!shown)
        {
            Hide();
            return;
        }

        if (!Visible) Show();
        Draw();
    }

    /// <summary>Loudness of the user's voice, from any thread.</summary>
    public void Hear(float level) => _level = Math.Max(_level * 0.8f, Math.Clamp(level * 9, 0, 1));

    /// <summary>What it is doing; stays until the work ends.</summary>
    public void Step(string text) => _step = text;

    /// <summary>A reply or caption, shown long enough to be read.</summary>
    public void Tell(string text, bool brief = false)
    {
        _text = text;
        _textUntil = DateTime.UtcNow + (brief ? TimeSpan.FromSeconds(2.5) : ReadingTime(text));
    }

    /// <summary>0 to 1 while something is being downloaded; negative when done.</summary>
    public void Progress(double value) => _progress = value;

    public static TimeSpan ReadingTime(string text) => TimeSpan.FromSeconds(Math.Clamp(2.5 + (text.Length / 16.0), 4, 14));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clock.Dispose();
            _font.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Draw()
    {
        if (!IsHandleCreated || IsDisposed) return;
        var replying = DateTime.UtcNow < _textUntil;
        var text = replying ? _text : _progress >= 0 ? $"Aprendendo a te ouvir… {_progress:P0}" : _step;
        var time = Environment.TickCount64 / 1000.0;
        var scale = DeviceDpi / 96f;
        var area = Screen.PrimaryScreen!.Bounds;

        var size = Measure(text, replying ? 3 : 1);
        var targetWidth = text.Length == 0 ? FaceSize : FaceSize + 8 + size.Width + 16;
        var targetHeight = Math.Max(FaceSize, size.Height + 16);
        _width = Approach(_width, targetWidth);
        _height = Approach(_height, targetHeight);

        var look = CapsuleArt.LookAt(_mood, time, _level);
        _level *= 0.85f;
        // An idle face is redrawn only when something in it moved.
        var frame = $"{text}|{_width:F0}|{_height:F0}|{_mood}|{look}|{_progress:F2}|{scale}|{area}";
        if (frame == _drawn) return;
        _drawn = frame;

        var margin = 6;
        using var picture = Canvas((int)Math.Ceiling((_width + (margin * 2)) * scale), (int)Math.Ceiling((_height + (margin * 2)) * scale));
        using (var g = Graphics.FromImage(picture))
        {
            g.ScaleTransform(scale, scale);
            g.TranslateTransform(margin, margin);
            CapsuleArt.Paint(g, (float)_width, (float)_height, _mood, look, text, _font, _progress);
        }

        _place = new Point(area.X + ((area.Width - picture.Width) / 2), area.Y);
        Present(picture, _place);
    }

    private SizeF Measure(string text, int lines)
    {
        if (text.Length == 0) return SizeF.Empty;
        using var picture = Canvas(1, 1);
        using var g = Graphics.FromImage(picture);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var line = _font.GetHeight(g);
        var needed = g.MeasureString(text, _font, MaxTextWidth, CapsuleArt.TextFormat);
        return new SizeF(Math.Min(needed.Width + 2, MaxTextWidth), Math.Min(needed.Height, line * lines));
    }

    private static double Approach(double now, double target) => Math.Abs(target - now) < 1 ? target : now + ((target - now) * 0.35);
}

/// <summary>Drawing of the face, apart from the window so it can be looked at on its own.</summary>
internal static class CapsuleArt
{
    public static readonly StringFormat TextFormat = new(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.LineLimit };

    /// <param name="Open">How open the eyes are, 0 to 1.</param>
    /// <param name="Side">Where they look, -1 to 1.</param>
    /// <param name="Glow">Strength of the ring, 0 to 1.</param>
    /// <param name="Turn">Rotation of the ring in degrees.</param>
    public sealed record Look(float Open, float Side, float Glow, float Turn);

    public static Look LookAt(CapsuleMood mood, double time, float level)
    {
        var blink = time % 4.2 is < 0.14 ? 0.1f : 1f;
        return mood switch
        {
            CapsuleMood.Off => new Look(0, 0, 0, 0),
            CapsuleMood.Paused => new Look(0.35f, 0, 0.45f, 0),
            CapsuleMood.Hearing => new Look(Round(1.15f * blink), 0, Round(0.75f + (level * 0.25f)), 0),
            CapsuleMood.Working => new Look(blink, Round((float)Math.Sin(time * 1.7) * 0.9f), 1, (float)(time * 220 % 360)),
            CapsuleMood.Call => new Look(blink, 0, Round(0.85f + ((float)Math.Sin(time * 2.2) * 0.15f)), 0),
            _ => new Look(0.8f * blink, 0, 0.55f, 0),
        };
    }

    private static float Round(float value) => MathF.Round(value * 20) / 20;

    public static void Paint(Graphics g, float width, float height, CapsuleMood mood, Look look, string text, Font font, double progress)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        var body = new RectangleF(0, 0, width, height);
        for (var i = 3; i > 0; i--)
        {
            using var soft = Round(RectangleF.Inflate(body, i, i), 17 + i);
            using var shade = new SolidBrush(Color.FromArgb(16, 0, 0, 0));
            g.FillPath(shade, soft);
        }

        using (var shape = Round(body, 17))
        using (var fill = new SolidBrush(Color.FromArgb(242, Brand.Graphite)))
        using (var edge = new Pen(Color.FromArgb(40, Brand.Light), 1))
        {
            g.FillPath(fill, shape);
            g.DrawPath(edge, shape);
        }

        PaintFace(g, new PointF(17, height / 2), mood, look, progress);
        if (text.Length == 0 || width < 60) return;
        var lines = new RectangleF(42, 8, width - 42 - 14, height - 16);
        using var ink = new SolidBrush(Color.FromArgb((int)Math.Clamp((width - 60) * 4, 0, 255), Brand.Light));
        var needed = g.MeasureString(text, font, (int)lines.Width + 1, TextFormat).Height;
        if (needed < lines.Height) lines = new RectangleF(lines.X, (height - needed) / 2, lines.Width + 1, needed + 1);
        g.DrawString(text, font, ink, lines, TextFormat);
    }

    private static void PaintFace(Graphics g, PointF center, CapsuleMood mood, Look look, double progress)
    {
        const float radius = 11.5f;
        var ring = new RectangleF(center.X - radius, center.Y - radius, radius * 2, radius * 2);
        if (progress >= 0)
        {
            using var track = new Pen(Color.FromArgb(50, Brand.Light), 2.4f);
            using var done = new Pen(Brand.Teal, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawEllipse(track, ring);
            g.DrawArc(done, ring, -90, (float)Math.Max(4, progress * 360));
        }
        else if (mood == CapsuleMood.Off)
        {
            using var grey = new Pen(Color.FromArgb(90, Brand.Light), 2);
            g.DrawEllipse(grey, ring);
        }
        else
        {
            var alpha = (int)(255 * Math.Clamp(look.Glow, 0, 1));
            // The brand gradient, turning while it works.
            using var gradient = new LinearGradientBrush(RectangleF.Inflate(ring, 3, 3), Color.Black, Color.White, 45 + look.Turn)
            {
                InterpolationColors = new ColorBlend
                {
                    Colors = [Color.FromArgb(alpha, Brand.Purple), Color.FromArgb(alpha, Brand.Blue), Color.FromArgb(alpha, Brand.Teal)],
                    Positions = [0, 0.5f, 1],
                },
            };
            using var pen = new Pen(gradient, mood == CapsuleMood.Hearing ? 1.6f + (look.Glow * 1.6f) : 2.4f);
            g.DrawEllipse(pen, ring);
        }

        using var eye = new SolidBrush(mood == CapsuleMood.Off ? Color.FromArgb(120, Brand.Light) : Color.White);
        var tall = Math.Max(1.6f, 7.5f * look.Open);
        foreach (var side in new[] { -1, 1 })
        {
            var x = center.X + (side * 3.6f) + (look.Side * 2.2f);
            using var shape = Round(new RectangleF(x - 1.5f, center.Y - (tall / 2), 3, tall), 1.5f);
            g.FillPath(eye, shape);
        }
    }

    private static GraphicsPath Round(RectangleF r, float radius)
    {
        var d = Math.Min(Math.Min(radius * 2, r.Height), r.Width);
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
