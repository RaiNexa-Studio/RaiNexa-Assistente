using System.Drawing;
using RaiNexa.Core.Services;
using RaiNexa.Core.Settings;
using RaiNexa.Windows.Platform;

namespace RaiNexa.Windows.UI;

/// <summary>First-run / "Re-run Setup" window: provider credentials and microphone. </summary>
internal sealed class ApiSetupForm : Form
{
    private readonly AppController _controller;
    private readonly TextBox _apiKey;
    private readonly CheckBox _localVoice;
    private readonly ComboBox _microphone;
    private readonly CheckBox _launchAtLogin;
    private readonly CheckBox _alwaysListening;
    private readonly CheckBox _automatic;
    private readonly Button _save;
    private readonly Label _status;

    public ApiSetupForm(AppController controller)
    {
        _controller = controller;
        var settings = controller.Settings;
        Text = "RaiNexa";
        Icon = TrayIcons.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont ?? Font;
        ClientSize = new Size(660, 640);
        MinimumSize = new Size(560, 480);

        var grid = FormLayout.Grid();
        FormLayout.Header(grid, "Oi! Eu sou a Rainexa");
        FormLayout.Note(grid, "Eu fico numa carinha no alto da tela, sempre ouvindo. Só faço alguma coisa quando você fala o meu nome: \"Rainexa, faz esse curso pra mim\". Aí eu olho a tela e vou fazendo.");
        FormLayout.Note(grid, CliLlm.Locate(AiProviders.Claude) is not null
            ? "O Claude Code tá instalado neste PC. Vou usar a sua assinatura."
            : "Falta instalar o Claude Code e entrar na sua conta. O guia mostra como. Dá pra fazer isso depois de salvar aqui.");

        FormLayout.Header(grid, "Ouvido");
        _localVoice = FormLayout.Check(grid, "Entender a voz aqui no PC (recomendado)", settings.LocalVoice,
            "De graça, sem chave, e o som do microfone não sai do computador. Baixa 490 MB uma vez só e ocupa uns 650 MB.");
        _apiKey = FormLayout.Row(grid, "Chave do Groq (opcional)", new TextBox { UseSystemPasswordChar = true, Text = controller.ApiKey },
            "Só faz falta se o reconhecimento no PC ficar desligado, ou pra ditar textos longos com mais precisão.");
        var link = new LinkLabel { Text = "Criar uma chave grátis em console.groq.com/keys", AutoSize = true, LinkColor = Brand.Teal, Margin = new Padding(22, 0, 3, 8) };
        link.LinkClicked += (_, _) => FormLayout.OpenUrl("https://console.groq.com/keys");
        grid.RowCount++;
        grid.Controls.Add(link, 0, grid.RowCount - 1);
        grid.SetColumnSpan(link, 2);

        FormLayout.Header(grid, "Microfone");
        _microphone = FormLayout.Row(grid, "Dispositivo", MicrophoneChoice(settings.SelectedMicrophoneId),
            "Se não gravar, libere o microfone para aplicativos em Configurações do Windows › Privacidade › Microfone.");
        _launchAtLogin = FormLayout.Check(grid, "Abrir a RaiNexa quando o Windows iniciar", SafeStartupEnabled() || !settings.HasCompletedSetup);

        _alwaysListening = FormLayout.Check(grid, "Microfone sempre ouvindo", settings.AlwaysListening,
            "É só falar \"Rainexa\" e o que você quer. Conversa sem o meu nome eu ignoro.");

        FormLayout.Header(grid, "Trabalho");
        _automatic = FormLayout.Check(grid, "Fazer tudo sozinha, sem pedir confirmação", settings.AgentAutonomous || !settings.AgentModeChosen,
            "Inclui apagar arquivos, mandar mensagens, publicar e comprar, se a tarefa pedir. Se eu entender errado, ou se um site me enganar, pode não ter volta. Desmarcado, pergunto antes dessas. Pra parar: Esc ou \"Rainexa, para\".");

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 48, Padding = new Padding(8) };
        _save = new Button { Text = "Salvar e começar", AutoSize = true };
        var cancel = new Button { Text = "Cancelar", AutoSize = true, DialogResult = DialogResult.Cancel };
        _status = new Label { AutoSize = true, Margin = new Padding(3, 9, 12, 3) };
        buttons.Controls.AddRange([_save, cancel, _status]);
        cancel.Click += (_, _) => Close();
        _save.Click += async (_, _) => await SaveAsync();
        Controls.Add(grid);
        Controls.Add(buttons);
        Controls.Add(Brand.Header());
        Brand.Accent(_save);
        AcceptButton = _save;
        CancelButton = cancel;
    }

    internal static bool SafeStartupEnabled()
    {
        try
        {
            return StartupRegistration.IsEnabled;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    internal static ComboBox MicrophoneChoice(string selectedId)
    {
        var options = new List<(string, string)> { ("", "O padrão do Windows") };
        try
        {
            options.AddRange(AudioRecorder.ListDevices().Select(d => (d.Id, d.Name)));
        }
        catch (AudioRecorderException)
        {
            // Listing failed; the system default still works.
        }

        if (selectedId.Length != 0 && options.All(o => o.Item1 != selectedId)) options.Add((selectedId, selectedId + " (desconectado)"));
        return FormLayout.Choice(options, selectedId);
    }

    private async Task SaveAsync()
    {
        _save.Enabled = false;
        _status.Text = "Conferindo…";
        try
        {
            var settings = _controller.Settings;
            var key = _apiKey.Text.Trim();
            if (key.Length == 0 && !_localVoice.Checked)
            {
                _status.Text = "Marque o ouvido no PC ou coloque uma chave.";
                return;
            }

            if (key.Length != 0 && key != _controller.ApiKey)
            {
                var validated = await ApiConfigurationSaveFlow.ValidateAsync(key, settings.ApiBaseUrl, settings.TranscriptionApiUrl, _controller.TranscriptionApiKey).ConfigureAwait(true);
                if (validated is null)
                {
                    _status.Text = "Essa chave não funcionou. Confira e tente de novo.";
                    return;
                }

                key = validated.ApiKey;
            }

            settings.LocalVoice = _localVoice.Checked;
            settings.SelectedMicrophoneId = FormLayout.Selected(_microphone, "");
            settings.AlwaysListening = _alwaysListening.Checked;
            settings.AgentAutonomous = _automatic.Checked;
            settings.AgentModeChosen = true;
            settings.HasCompletedSetup = true;
            _controller.ApplySettings(settings, key, _controller.TranscriptionApiKey);
            try
            {
                StartupRegistration.SetEnabled(_launchAtLogin.Checked);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // Non-fatal; the toggle is also in the tray menu.
            }

            Close(); // Shown without blocking, so a DialogResult alone would leave it open.
        }
        catch (Exception ex) when (ex is TranscriptionException or HttpRequestException or UriFormatException or ProviderNetworkException or ProviderTimeoutException or TaskCanceledException)
        {
            _status.Text = "Não consegui conferir: " + ex.Message;
        }
        finally
        {
            if (!IsDisposed) _save.Enabled = true;
        }
    }
}
