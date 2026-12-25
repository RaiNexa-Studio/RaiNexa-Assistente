using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace RaiNexa.Windows.UI;

/// <summary>A borderless window with soft, see-through edges. It never takes focus and stays out of screenshots.</summary>
internal abstract class LayeredWindow : Form
{
    private const int Transparent = 0x20;
    private bool _clickThrough;

    protected LayeredWindow(bool clickThrough)
    {
        _clickThrough = clickThrough;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x00080000 | 0x00000080 | 0x00000008; // no activate, layered, tool window, topmost
            if (_clickThrough) p.ExStyle |= Transparent;
            return p;
        }
    }

    /// <summary>While true, clicks reach the window underneath.</summary>
    public bool ClickThrough
    {
        get => _clickThrough;
        set
        {
            if (_clickThrough == value) return;
            _clickThrough = value;
            if (!IsHandleCreated) return;
            var style = GetWindowLong(Handle, -20);
            _ = SetWindowLong(Handle, -20, value ? style | Transparent : style & ~Transparent);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetWindowDisplayAffinity(Handle, 0x11); // excluded from capture
    }

    /// <summary>Shows the picture (premultiplied alpha) at a place on the screen.</summary>
    protected void Present(Bitmap picture, Point at, double opacity = 1)
    {
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var bitmap = picture.GetHbitmap(Color.FromArgb(0));
        var previous = SelectObject(memory, bitmap);
        try
        {
            var size = new Size(picture.Width, picture.Height);
            var source = Point.Empty;
            var blend = new Blend { SourceAlpha = (byte)(255 * opacity), Format = 1 };
            UpdateLayeredWindow(Handle, screen, ref at, ref size, memory, ref source, 0, ref blend, 2);
        }
        finally
        {
            SelectObject(memory, previous);
            DeleteObject(bitmap);
            DeleteDC(memory);
            _ = ReleaseDC(IntPtr.Zero, screen);
        }
    }

    internal static Bitmap Canvas(int width, int height) => new(Math.Max(1, width), Math.Max(1, height), PixelFormat.Format32bppPArgb);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Blend
    {
        public byte Operation, Flags, SourceAlpha, Format;
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr item);

    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point at, ref Size size, IntPtr source, ref Point sourceAt, int key, ref Blend blend, int flags);
}
