using System.Drawing;
using System.Runtime.InteropServices;

namespace FreeFlow.Windows.UI;

/// <summary>Click-through banner showing the current step. Hidden from screenshots, never takes focus.</summary>
internal sealed class AgentStatusForm : Form
{
    private readonly Label _label = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Brand.Light, AutoEllipsis = true };

    public AgentStatusForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Brand.Graphite;
        Opacity = 0.9;
        var area = Screen.PrimaryScreen!.WorkingArea;
        Bounds = new Rectangle(area.X + (area.Width - 700) / 2, area.Y + 6, 700, 40);
        Controls.Add(_label);
        Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 3, BackColor = Brand.Purple });
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x00080000 | 0x00000020 | 0x00000080; // no activate, layered, click-through, tool window
            return p;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetWindowDisplayAffinity(Handle, 0x11); // excluded from capture
    }

    public void ShowStep(int step, string text)
    {
        _label.Text = $"Passo {step}: {text}   (para parar: Esc, mouse ou “Rainexa, para”)";
        if (!Visible) Show();
    }
}
