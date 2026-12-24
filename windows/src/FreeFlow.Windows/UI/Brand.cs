using System.Drawing;

namespace FreeFlow.Windows.UI;

/// <summary>RaiNexa brand palette and logo.</summary>
internal static class Brand
{
    public static readonly Color Purple = ColorTranslator.FromHtml("#7C3AED");
    public static readonly Color Blue = ColorTranslator.FromHtml("#2563EB");
    public static readonly Color Teal = ColorTranslator.FromHtml("#14B8A6");
    public static readonly Color Graphite = ColorTranslator.FromHtml("#0F172A");
    public static readonly Color Light = ColorTranslator.FromHtml("#E2E8F0");
    private static readonly Color Night = ColorTranslator.FromHtml("#0A0F1D");

    public static Control Header()
    {
        using var stream = typeof(Brand).Assembly.GetManifestResourceStream("logo.png")!;
        return new PictureBox { Dock = DockStyle.Top, Height = 84, BackColor = Night, SizeMode = PictureBoxSizeMode.Zoom, Image = Image.FromStream(stream), Padding = new Padding(6) };
    }

    /// <summary>The primary button of a window.</summary>
    public static void Accent(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = Blue;
        button.ForeColor = Color.White;
    }
}
