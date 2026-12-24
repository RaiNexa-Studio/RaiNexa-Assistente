using System.Drawing;
using FreeFlow.Core.Voice;

namespace FreeFlow.Windows.UI;

/// <summary>Asks before a sensitive agent step, when autonomous mode is off.</summary>
internal sealed class ConfirmActionsForm : Form
{
    public ConfirmActionsForm(VoiceAction action, string why)
    {
        Text = "RaiNexa: confirmar ação";
        Icon = TrayIcons.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont ?? Font;
        ClientSize = new Size(620, 300);
        MinimizeBox = false;
        TopMost = true;

        var box = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
            Text = (why + "\r\n\r\n" + action.Describe()).ReplaceLineEndings("\r\n"), TabStop = false,
        };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8) };
        var cancel = new Button { Text = "Parar", DialogResult = DialogResult.Cancel, AutoSize = true };
        // Not the default button: a stray Enter or Space must not run anything.
        var run = new Button { Text = "Executar", DialogResult = DialogResult.OK, AutoSize = true };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(run);
        Controls.Add(box);
        Controls.Add(buttons);
        AcceptButton = cancel;
        CancelButton = cancel;
        ActiveControl = cancel;
    }
}
