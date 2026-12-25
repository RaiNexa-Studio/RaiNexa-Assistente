using System.Reflection;
using RaiNexa.Core.Services;
using RaiNexa.Windows.Platform;

namespace RaiNexa.Windows.UI;

/// <summary>Notification-area icon and menu. Port of the macOS MenuBarView.</summary>
internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly AppController _controller;
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _statusItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _recordItem = new();
    private readonly ToolStripMenuItem _limitsItem = new("Contas e limites…");
    private readonly ToolStripMenuItem _pasteAgainItem = new("Colar o último texto");
    private readonly ToolStripMenuItem _lastTranscriptItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _microphoneMenu = new("Qual microfone");
    private readonly ToolStripMenuItem _launchAtLoginItem = new("Abrir junto com o Windows");
    private readonly ToolStripMenuItem _listenItem = new("Microfone sempre ouvindo");
    private SettingsForm? _settingsForm;
    private ApiSetupForm? _setupForm;

    public TrayApplicationContext(AppController controller)
    {
        _controller = controller;
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem($"RaiNexa v{version}") { Enabled = false });
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        _listenItem.Click += (_, _) =>
        {
            var settings = _controller.Settings;
            settings.AlwaysListening = !settings.AlwaysListening;
            _controller.ApplySettings(settings, _controller.ApiKey, _controller.TranscriptionApiKey);
        };
        menu.Items.Add(_listenItem);
        _recordItem.Click += (_, _) => _controller.ToggleRecording();
        menu.Items.Add(_recordItem);
        _pasteAgainItem.Click += (_, _) => _controller.PasteLastTranscript();
        menu.Items.Add(_pasteAgainItem);
        menu.Items.Add(_lastTranscriptItem);
        menu.Items.Add("Histórico", null, (_, _) => ShowSettings(SettingsForm.RunLogTab));
        menu.Items.Add("Ver o que eu fiz", null, (_, _) => OpenDiary());
        menu.Items.Add("Ensinar a palavra copiada", null, (_, _) => AddClipboardWord());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_microphoneMenu);
        _launchAtLoginItem.Click += (_, _) => ToggleLaunchAtLogin();
        menu.Items.Add(_launchAtLoginItem);
        _limitsItem.Click += (_, _) => ShowSettings(0);
        menu.Items.Add(_limitsItem);
        menu.Items.Add("Configurar do começo…", null, (_, _) => ShowSetup());
        menu.Items.Add("Configurações…", null, (_, _) => ShowSettings(0));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Fechar a RaiNexa", null, (_, _) => ExitThread());
        menu.Opening += (_, _) => RefreshMenu();

        _tray = new NotifyIcon { Icon = TrayIcons.Idle, ContextMenuStrip = menu, Visible = true, Text = "RaiNexa" };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowSettings(0);
        };
        _controller.Capsule.MouseClick += (_, e) =>
        {
            if (e.Button is MouseButtons.Left or MouseButtons.Right) menu.Show(Cursor.Position);
        };
        _controller.StateChanged += RefreshState;
        RefreshState();
        RefreshMenu();
        if (!_controller.Settings.HasCompletedSetup) ShowSetup();
        else _ = AskForAccountAsync();
    }

    /// <summary>Opening without an account to work with, the first thing shown is where to sign in.</summary>
    private async Task AskForAccountAsync()
    {
        if (TestMode.DataDirectory is not null || !AiProviders.HasSignIn(_controller.WorkerProvider)) return;
        var account = await Task.Run(() => Accounts.RefreshAsync(_controller.WorkerProvider, askLimits: false, CancellationToken.None)).ConfigureAwait(true);
        if (!account.SignedIn) ShowSettings(0);
    }

    private void RefreshState()
    {
        var status = _controller.ErrorMessage is { Length: > 0 } error && _controller.Status == "Error" ? "Error: " + error : _controller.Status;
        _statusItem.Text = status.Length > 80 ? status[..77] + "…" : status;
        _listenItem.Checked = _controller.IsListening;
        var tip = "RaiNexa: " + (_controller.IsListening && status == "Ready" ? "ouvindo, é só chamar" : status);
        _tray.Text = tip.Length > 127 ? tip[..126] : tip;
        _tray.Icon = _controller.IsRecording ? TrayIcons.Recording : _controller.IsTranscribing ? TrayIcons.Transcribing : TrayIcons.Idle;
        _recordItem.Text = _controller.IsRecording ? "Parar de ditar" : "Começar a ditar";
    }

    private void RefreshMenu()
    {
        RefreshState();
        var limits = Accounts.Of(_controller.WorkerProvider).Limits;
        _limitsItem.Text = "Contas e limites…" + (limits.Count == 0 ? "" : " (" + string.Join(", ", limits.Select(l => l.Name.ToLowerInvariant() + " " + l.Percent)) + ")");
        var last = _controller.LastTranscript;
        _pasteAgainItem.Enabled = last.Length != 0;
        _lastTranscriptItem.Text = last.Length == 0 ? "Nada ditado ainda" : "“" + (last.Length > 60 ? last[..57] + "…" : last) + "”";
        _launchAtLoginItem.Checked = ApiSetupForm.SafeStartupEnabled();
        _microphoneMenu.DropDownItems.Clear();
        var selected = _controller.Settings.SelectedMicrophoneId;
        AddMicrophone("", "O padrão do Windows", selected);
        try
        {
            foreach (var device in AudioRecorder.ListDevices()) AddMicrophone(device.Id, device.Name, selected);
        }
        catch (AudioRecorderException)
        {
            // Keep only the system default entry.
        }
    }

    private void AddMicrophone(string id, string name, string selected)
    {
        var item = new ToolStripMenuItem(name) { Checked = id == selected };
        item.Click += (_, _) =>
        {
            var settings = _controller.Settings;
            settings.SelectedMicrophoneId = id;
            _controller.ApplySettings(settings, _controller.ApiKey, _controller.TranscriptionApiKey);
        };
        _microphoneMenu.DropDownItems.Add(item);
    }

    private void ToggleLaunchAtLogin()
    {
        try
        {
            StartupRegistration.SetEnabled(!ApiSetupForm.SafeStartupEnabled());
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            _tray.ShowBalloonTip(4000, "RaiNexa", "Não consegui mudar essa opção.", ToolTipIcon.Warning);
        }
    }

    private static void OpenDiary()
    {
        if (RaiNexa.Core.Voice.Diary.File is not { } file) return;
        if (!File.Exists(file))
        {
            MessageBox.Show("Ainda não fiz nada pra contar.", "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception ex) { MessageBox.Show("Não consegui abrir: " + ex.Message, "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void AddClipboardWord()
    {
        var added = _controller.AddClipboardToVocabulary();
        _tray.ShowBalloonTip(3000, "RaiNexa", added is null ? "Copie uma palavra primeiro e escolha de novo." : "Aprendi: " + added, ToolTipIcon.Info);
    }

    private void ShowSetup()
    {
        if (_setupForm is { IsDisposed: false })
        {
            _setupForm.Activate();
            return;
        }

        _setupForm = new ApiSetupForm(_controller);
        _setupForm.FormClosed += (_, _) => _setupForm = null;
        _setupForm.Show();
        _setupForm.Activate();
    }

    private void ShowSettings(int tab)
    {
        if (_settingsForm is not { IsDisposed: false })
        {
            _settingsForm = new SettingsForm(_controller);
            _settingsForm.FormClosed += (_, _) => _settingsForm = null;
        }

        _settingsForm.SelectTab(tab);
        _settingsForm.Show();
        if (_settingsForm.WindowState == FormWindowState.Minimized) _settingsForm.WindowState = FormWindowState.Normal;
        _settingsForm.Activate();
    }

    protected override void ExitThreadCore()
    {
        _controller.StateChanged -= RefreshState;
        _settingsForm?.Close();
        _setupForm?.Close();
        _tray.Visible = false;
        _tray.Dispose();
        base.ExitThreadCore();
    }
}
