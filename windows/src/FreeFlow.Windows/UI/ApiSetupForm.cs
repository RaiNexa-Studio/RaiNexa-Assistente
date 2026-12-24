using System.Drawing;
using FreeFlow.Core.Services;
using FreeFlow.Core.Settings;
using FreeFlow.Windows.Platform;

namespace FreeFlow.Windows.UI;

/// <summary>First-run / "Re-run Setup" window: provider credentials and microphone. Port of SetupView.</summary>
internal sealed class ApiSetupForm : Form
{
    private readonly AppController _controller;
    private readonly TextBox _apiKey;
    private readonly TextBox _baseUrl;
    private readonly TextBox _transcriptionUrl;
    private readonly TextBox _transcriptionKey;
    private readonly ComboBox _microphone;
    private readonly CheckBox _launchAtLogin;
    private readonly CheckBox _alwaysListening;
    private readonly Button _save;
    private readonly Label _status;

    public ApiSetupForm(AppController controller)
    {
        _controller = controller;
        var settings = controller.Settings;
        Text = "RaiNexa Setup";
        Icon = TrayIcons.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont ?? Font;
        ClientSize = new Size(660, 640);
        MinimumSize = new Size(560, 480);

        var grid = FormLayout.Grid();
        FormLayout.Header(grid, "Bem-vindo à RaiNexa");
        FormLayout.Note(grid, "Diga \"Rainexa\" e o que você quer: ela olha a tela e faz. Para ditar um texto, segure Ctrl direito, fale e solte. "
            + "O áudio vai para o serviço configurado aqui (Groq, com uso gratuito).");
        var link = new LinkLabel { Text = "Criar minha chave gratuita do Groq (console.groq.com/keys)", AutoSize = true, LinkColor = Brand.Teal, Margin = new Padding(22, 0, 3, 8) };
        link.LinkClicked += (_, _) => FormLayout.OpenUrl("https://console.groq.com/keys");
        grid.RowCount++;
        grid.Controls.Add(link, 0, grid.RowCount - 1);
        grid.SetColumnSpan(link, 2);

        FormLayout.Header(grid, "Chave que transforma sua voz em texto");
        _apiKey = FormLayout.Row(grid, "Chave (API key)", new TextBox { UseSystemPasswordChar = true, Text = controller.ApiKey });
        _baseUrl = FormLayout.Row(grid, "Endereço da API", new TextBox { Text = settings.ApiBaseUrl },
            "Para o Groq, deixe como está.");
        _transcriptionUrl = FormLayout.Row(grid, "URL de transcrição", new TextBox { Text = settings.TranscriptionApiUrl, PlaceholderText = "Opcional: usa o endereço acima" });
        _transcriptionKey = FormLayout.Row(grid, "Chave de transcrição", new TextBox { UseSystemPasswordChar = true, Text = controller.TranscriptionApiKey, PlaceholderText = "Opcional: usa a chave acima" });

        FormLayout.Header(grid, "Microfone");
        _microphone = FormLayout.Row(grid, "Dispositivo", MicrophoneChoice(settings.SelectedMicrophoneId),
            "Se não gravar, libere o microfone para aplicativos em Configurações do Windows › Privacidade › Microfone.");
        _launchAtLogin = FormLayout.Check(grid, "Abrir a RaiNexa quando o Windows iniciar", SafeStartupEnabled());

        _alwaysListening = FormLayout.Check(grid, "Modo conversa: microfone sempre ouvindo", settings.AlwaysListening,
            "Chame \"Rainexa\" a qualquer momento. Para achar o nome, o começo de cada fala perto do microfone (até 2 segundos) vai para o Groq.");

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 48, Padding = new Padding(8) };
        _save = new Button { Text = "Validar e salvar", AutoSize = true };
        var cancel = new Button { Text = "Cancelar", AutoSize = true, DialogResult = DialogResult.Cancel };
        _status = new Label { AutoSize = true, Margin = new Padding(3, 9, 12, 3) };
        buttons.Controls.AddRange([_save, cancel, _status]);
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
        var options = new List<(string, string)> { ("", "System default") };
        try
        {
            options.AddRange(AudioRecorder.ListDevices().Select(d => (d.Id, d.Name)));
        }
        catch (AudioRecorderException)
        {
            // Listing failed; the system default still works.
        }

        if (selectedId.Length != 0 && options.All(o => o.Item1 != selectedId)) options.Add((selectedId, selectedId + " (not connected)"));
        return FormLayout.Choice(options, selectedId);
    }

    private async Task SaveAsync()
    {
        _save.Enabled = false;
        _status.Text = "Validando…";
        try
        {
            var validated = await ApiConfigurationSaveFlow.ValidateAsync(_apiKey.Text, _baseUrl.Text, _transcriptionUrl.Text, _transcriptionKey.Text).ConfigureAwait(true);
            if (validated is null)
            {
                _status.Text = "Chave ou endereço inválido. Confira e tente de novo.";
                return;
            }

            var settings = _controller.Settings;
            settings.ApiBaseUrl = validated.BaseUrl;
            settings.TranscriptionApiUrl = validated.TranscriptionApiUrl;
            settings.SelectedMicrophoneId = FormLayout.Selected(_microphone, "");
            settings.AlwaysListening = _alwaysListening.Checked;
            settings.HasCompletedSetup = true;
            _controller.ApplySettings(settings, validated.ApiKey, validated.TranscriptionApiKey);
            try
            {
                StartupRegistration.SetEnabled(_launchAtLogin.Checked);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // Non-fatal; the toggle is also in the tray menu.
            }

            DialogResult = DialogResult.OK;
        }
        catch (Exception ex) when (ex is TranscriptionException or HttpRequestException or UriFormatException or ProviderNetworkException or ProviderTimeoutException or TaskCanceledException)
        {
            _status.Text = "Could not validate: " + ex.Message;
        }
        finally
        {
            if (!IsDisposed) _save.Enabled = true;
        }
    }
}
