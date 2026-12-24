using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace FreeFlow.Windows.UI;

/// <summary>A circle and a short note on top of the screen, to show the user where something is. Clicks pass through.</summary>
internal sealed class Pointer : LayeredWindow
{
    private readonly System.Windows.Forms.Timer _end = new();

    public Pointer() : base(clickThrough: true)
    {
        _end.Tick += (_, _) =>
        {
            _end.Stop();
            Hide();
        };
    }

    public void ShowAt(Point target, string note)
    {
        var screen = Screen.FromPoint(target).Bounds;
        if (!Visible) Show();
        var scale = DeviceDpi / 96f;
        using var font = new Font("Segoe UI", 15 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        var ring = 30 * scale;
        var gap = 12 * scale;
        SizeF text;
        using (var probe = Canvas(1, 1))
        using (var g = Graphics.FromImage(probe)) text = g.MeasureString(note, font, (int)(300 * scale));
        var noteWidth = note.Length == 0 ? 0 : text.Width + gap;
        var half = ring + (6 * scale);
        var onLeft = target.X + half + gap + noteWidth > screen.Right;
        var height = (int)Math.Max(half * 2, text.Height + gap);
        using var picture = Canvas((int)(half * 2 + gap + noteWidth), height);
        var center = new PointF(onLeft ? picture.Width - half : half, height / 2f);
        using (var g = Graphics.FromImage(picture))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var line = new Pen(Brand.Purple, 5 * scale);
            using var light = new Pen(Color.FromArgb(200, Color.White), 1.5f * scale);
            g.DrawEllipse(line, center.X - ring, center.Y - ring, ring * 2, ring * 2);
            g.DrawEllipse(light, center.X - ring, center.Y - ring, ring * 2, ring * 2);
            if (note.Length != 0)
            {
                var box = new RectangleF(onLeft ? 0 : (half * 2) + gap, (height - text.Height - (8 * scale)) / 2, noteWidth, text.Height + (8 * scale));
                using var fill = new SolidBrush(Color.FromArgb(245, Brand.Graphite));
                using var ink = new SolidBrush(Color.White);
                g.FillRectangle(fill, box);
                g.DrawString(note, font, ink, new RectangleF(box.X + (6 * scale), box.Y + (4 * scale), text.Width + 1, text.Height + 1));
            }
        }

        Present(picture, new Point((int)(target.X - center.X), (int)(target.Y - center.Y)));
        _end.Stop();
        _end.Interval = (int)Capsule.ReadingTime(note).TotalMilliseconds;
        _end.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _end.Dispose();
        base.Dispose(disposing);
    }
}
