using System.Drawing;
using FreeFlow.Core.Voice;

namespace FreeFlow.Windows.UI;

/// <summary>Shows exactly what a voice command will do. Nothing runs without a click on "Executar".</summary>
internal sealed class ConfirmActionsForm : Form
{
    public ConfirmActionsForm(string command, VoicePlan plan)
    {
        Text = "FreeFlow: confirmar comando de voz";
        Icon = TrayIcons.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont ?? Font;
        ClientSize = new Size(620, 380);
        MinimizeBox = false;
        TopMost = true;

        var text = "Você disse: " + command + "\r\n\r\n" + plan.Summary + "\r\n\r\n"
            + string.Join("\r\n\r\n", plan.Actions.Select((a, i) => $"{i + 1}. {a.Describe()}"));
        var box = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
            Text = text.ReplaceLineEndings("\r\n"), TabStop = false,
        };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8) };
        var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, AutoSize = true };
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
