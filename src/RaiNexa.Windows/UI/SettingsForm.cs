using System.Drawing;
using System.Text;
using RaiNexa.Core;
using RaiNexa.Core.History;
using RaiNexa.Core.Services;
using RaiNexa.Core.Settings;
using RaiNexa.Core.Shortcuts;
using RaiNexa.Windows.Platform;

namespace RaiNexa.Windows.UI;

/// <summary>Settings window: general options, shortcuts and Edit Mode, prompts, voice macros, run log. Port of SettingsView.</summary>
internal sealed class SettingsForm : Form
{
    public const int RunLogTab = 6;

    private readonly AppController _controller;
    private readonly AppSettings _draft;
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };

    // General
    private readonly TextBox _apiKey;
    private readonly AccountsSection _accounts;
    private readonly CheckBox _voiceControl;
    private readonly TextBox _wakeWord;
    private readonly CheckBox _alwaysListening;
    private readonly CheckBox _speakReplies;
    private readonly CheckBox _localVoice;
    private readonly CheckBox _capsule;
    private readonly CheckBox _fastMode;
    private readonly NumericUpDown _replySeconds;
    private readonly TextBox _rules;
    private readonly CheckBox _powerShell;
    private readonly CheckBox _autonomous;
    private readonly TextBox _geminiKey;
    private readonly ComboBox _otherUrl;
    private readonly TextBox _otherKey;
    private readonly TextBox _otherModel;
    private readonly CheckBox _thinkAhead;
    private readonly TextBox _routines;
    private readonly NumericUpDown _maxSteps;
    private readonly ComboBox _transcriptionModel;
    private readonly ComboBox _postModel;
    private readonly ComboBox _fallbackModel;
    private readonly ComboBox _contextModel;
    private readonly ComboBox _language;
    private readonly TextBox _outputLanguage;
    private readonly ComboBox _microphone;
    private readonly CheckBox _preserveExact;
    private readonly CheckBox _pressEnter;
    private readonly CheckBox _preserveClipboard;
    private readonly CheckBox _keepClipboardHistory;
    private readonly CheckBox _originalField;
    private readonly CheckBox _contextCapture;
    private readonly CheckBox _desktopFallback;
    private readonly ComboBox _screenshotDimension;
    private readonly CheckBox _instructionGuard;
    private readonly CheckBox _muteAudio;
    private readonly CheckBox _realtime;
    private readonly TextBox _realtimeModel;
    private readonly CheckBox _sounds;
    private readonly TrackBar _volume;
    private readonly CheckBox _timer;
    private readonly CheckBox _launchAtLogin;
    private readonly NumericUpDown _transcriptionTimeout;
    private readonly NumericUpDown _postTimeout;
    private readonly NumericUpDown _contextTimeout;

    // Shortcuts
    private readonly ShortcutPicker _hold;
    private readonly ShortcutPicker _toggle;
    private readonly ShortcutPicker _copyAgain;
    private readonly ComboBox _holdCleanup;
    private readonly ComboBox _toggleCleanup;
    private readonly NumericUpDown _startDelay;
    private readonly CheckBox _doubleTap;
    private readonly CheckBox _commandMode;
    private readonly ComboBox _commandStyle;
    private readonly ComboBox _commandModifier;

    // Prompts
    private readonly TextBox _systemPrompt;
    private readonly TextBox _contextPrompt;
    private readonly TextBox _vocabulary;

    // Macros
    private readonly DataGridView _macros;

    // Run log
    private readonly ListView _historyList;
    private readonly TextBox _historyDetail;
    private readonly Button _retry;
    private readonly Button _delete;

    public SettingsForm(AppController controller)
    {
        _controller = controller;
        _draft = Clone(controller.Settings);
        var s = _draft;
        Text = "RaiNexa: configurações";
        Icon = TrayIcons.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont ?? Font;
        ClientSize = new Size(760, 640);
        MinimumSize = new Size(640, 480);

        // ---- RaiNexa ----
        var agent = FormLayout.Grid();
        // ---- Accounts ----
        var accounts = FormLayout.Grid();
        _accounts = new AccountsSection(accounts, controller);
        FormLayout.Header(accounts, "Outras IAs");
        _geminiKey = FormLayout.Row(accounts, "Chave do Gemini", new TextBox { UseSystemPasswordChar = true, Text = controller.GeminiApiKey },
            "Gratuita em aistudio.google.com. O login da conta Google não dá: o Google proíbe usar o Gemini assim em outros programas e pode bloquear a conta.");

        _otherUrl = FormLayout.Row(accounts, "Outra IA: endereço", FormLayout.EditableModel(s.OtherAiUrl, AiProviders.KnownAddresses),
            "Serve qualquer serviço compatível com a API da OpenAI: OpenRouter, Mistral, ou uma IA no próprio PC (Ollama é o que termina em 11434, LM Studio em 1234).");
        _otherKey = FormLayout.Row(accounts, "Outra IA: chave", new TextBox { UseSystemPasswordChar = true, Text = controller.OtherAiKey });
        _otherModel = FormLayout.Row(accounts, "Outra IA: modelo", new TextBox { Text = s.OtherAiModel },
            "O nome exato do modelo. Pra fazer o trabalho, ele precisa enxergar imagens.");

        AddTab("Contas e limites", accounts);

        FormLayout.Header(agent, "Comandos de voz");
        _voiceControl = FormLayout.Check(agent, "Executar comandos falados no computador", s.VoiceControlEnabled,
            "Ela olha a tela e vai agindo passo a passo. Pra isso, imagens da tela inteira vão pra IA escolhida.");
        _autonomous = FormLayout.Check(agent, "Modo automático: não pedir confirmação para nada", s.AgentAutonomous,
            "O agente poderá apagar, enviar, publicar e comprar sem perguntar, inclusive se um site ou mensagem na tela o enganar. Muitas dessas ações não têm volta.");
        _alwaysListening = FormLayout.Check(agent, "Microfone sempre ouvindo", s.AlwaysListening,
            "Ela ouve o tempo todo, mas só age quando você fala o nome: \"Rainexa, faz tal coisa\". O resto da conversa ela ignora.");
        _localVoice = FormLayout.Check(agent, "Entender a voz aqui no PC", s.LocalVoice,
            "O som do microfone não sai do computador. Baixa um arquivo de 490 MB uma vez só e ocupa uns 650 MB. Desligado, usa a chave do Groq.");
        _capsule = FormLayout.Check(agent, "Mostrar a carinha no alto da tela", s.ShowCapsule);
        _replySeconds = FormLayout.Row(agent, "Tempo da resposta (segundos)", new NumericUpDown { Minimum = 3, Maximum = 120, Value = s.ReplySeconds, Width = 80 },
            "Quando eu respondo, o texto aparece no canto direito da tela e some sozinho depois desse tempo. Aumente se quiser mais tempo pra ler, diminua se atrapalhar. Vai de 3 a 120. Se você falar comigo antes, ele some na hora.");
        _speakReplies = FormLayout.Check(agent, "Falar as respostas em voz alta (normalmente ela só escreve)", s.SpeakReplies);
        _thinkAhead = FormLayout.Check(agent, "Começar a agir enquanto eu falo", s.ThinkWhileSpeaking,
            "Com Ctrl direito + Shift ela já age durante a fala. Segurando só o Ctrl direito, ela pensa e age assim que você solta.");
        _fastMode = FormLayout.Check(agent, "Modo rápido no que se repete", s.FastMode,
            "Quando eu faço a mesma sequência duas vezes (play, próxima, play, próxima), passo a achar os botões e clicar sozinha, sem perguntar pra IA a cada passo. É bem mais rápido e gasta menos do limite. Se aparecer algo diferente, eu paro e olho com calma.");
        _routines = FormLayout.Row(agent, "Rotinas diárias", new TextBox { Text = s.Routines.Replace("\n", "\r\n", StringComparison.Ordinal), Multiline = true, Height = 70, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true },
            "Uma por linha: 08:00 | abra meu e-mail e resuma o que chegou. Só funciona com o PC ligado e desbloqueado.");
        _rules = FormLayout.Row(agent, "Regras de sempre", new TextBox { Text = s.AgentRules.Replace("\n", "\r\n", StringComparison.Ordinal), Multiline = true, Height = 70, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true },
            "Uma por linha, valem pra toda tarefa. Também dá pra falar: \"Rainexa, de agora em diante anota tudo em tópicos\".");
        _maxSteps = FormLayout.Row(agent, "Limite de rodadas (0 = sem limite)", new NumericUpDown { Minimum = 0, Maximum = 100000, Value = Math.Min(s.AgentMaxSteps, 100000), Width = 90 });
        _wakeWord = FormLayout.Row(agent, "Palavra de ativação", new TextBox { Text = s.VoiceControlWakeWord });
        _powerShell = FormLayout.Check(agent, "Permitir comandos do PowerShell (avançado)", s.VoiceControlPowerShellAllowed,
            "Um script do PowerShell pode alterar ou apagar qualquer coisa que você possa. Leia antes de confirmar.");
        AddTab("RaiNexa", agent);

        // ---- General ----
        var general = FormLayout.Grid();
        FormLayout.Header(general, "Provider");
        _apiKey = FormLayout.Row(general, "API key", new TextBox { UseSystemPasswordChar = true, Text = controller.ApiKey },
            "Stored encrypted for your Windows account (DPAPI). Use Re-run Setup in the tray menu to change URLs.");
        _transcriptionModel = FormLayout.Row(general, "Transcription model", FormLayout.EditableModel(s.TranscriptionModel, ModelConfiguration.TranscriptionModels));
        _postModel = FormLayout.Row(general, "Cleanup model", FormLayout.EditableModel(s.PostProcessingModel, ModelConfiguration.LlmModels));
        _fallbackModel = FormLayout.Row(general, "Fallback model", FormLayout.EditableModel(s.PostProcessingFallbackModel, ModelConfiguration.LlmModels));
        _contextModel = FormLayout.Row(general, "Context model", FormLayout.EditableModel(s.ContextModel, ModelConfiguration.VisionModels.Concat(ModelConfiguration.LlmModels)));

        FormLayout.Header(general, "Language");
        _language = FormLayout.Row(general, "Dictation language", FormLayout.Choice(AppSettings.TranscriptionLanguageOptions.Select(o => (o.Code, o.Name)), s.TranscriptionLanguage));
        _outputLanguage = FormLayout.Row(general, "Output language", new TextBox { Text = s.OutputLanguage, PlaceholderText = "Same as spoken" },
            "Optional: translate the result into this language (e.g. English).");

        FormLayout.Header(general, "Microphone");
        _microphone = FormLayout.Row(general, "Input device", ApiSetupForm.MicrophoneChoice(s.SelectedMicrophoneId));
        _muteAudio = FormLayout.Check(general, "Mute other audio while dictating", s.DictationAudioInterruptionEnabled);

        FormLayout.Header(general, "Output");
        _preserveExact = FormLayout.Check(general, "Preserve exact wording (skip cleanup)", s.PreserveExactWording);
        _pressEnter = FormLayout.Check(general, "“Press enter” voice command", s.PressEnterVoiceCommandEnabled,
            "Ending a dictation with “press enter” pastes the text and then presses Enter.");
        _preserveClipboard = FormLayout.Check(general, "Restore my clipboard after pasting", s.PreserveClipboard);
        _keepClipboardHistory = FormLayout.Check(general, "Keep dictations in Windows clipboard history (Win+V)", s.KeepDictationInClipboardHistory,
            "Off by default: dictated text is marked so clipboard history and cloud clipboard sync skip it.");
        _originalField = FormLayout.Check(general, "Paste into the window where recording started", s.OriginalFieldInsertionEnabled,
            "If you switch windows while RaiNexa is transcribing, it switches back before pasting. If that window is gone, use Paste Again.");

        FormLayout.Header(general, "Context");
        _contextCapture = FormLayout.Check(general, "Use the active window as context", s.ContextCaptureEnabled,
            "Sends the active app name, window title, selected text and a screenshot of the active window to your context model to improve cleanup. Turn off to send audio/transcript only.");
        _desktopFallback = FormLayout.Check(general, "Fall back to a full-desktop screenshot", s.DesktopScreenshotFallbackEnabled);
        _screenshotDimension = FormLayout.Row(general, "Screenshot size", FormLayout.Choice(AppSettings.ContextScreenshotDimensionOptions.Select(d => (d, d + " px")), s.ContextScreenshotMaxDimension));
        _instructionGuard = FormLayout.Check(general, "Guard against the model following spoken instructions", s.InstructionExecutionGuardEnabled);

        FormLayout.Header(general, "Realtime streaming");
        _realtime = FormLayout.Check(general, "Stream audio while recording (OpenAI-compatible realtime API)", s.RealtimeStreamingEnabled,
            "Falls back to normal transcription if streaming fails.");
        _realtimeModel = FormLayout.Row(general, "Realtime model", new TextBox { Text = s.RealtimeStreamingModel, PlaceholderText = "Provider default" });

        FormLayout.Header(general, "Feedback");
        _sounds = FormLayout.Check(general, "Play sounds", s.AlertSoundsEnabled);
        _volume = FormLayout.Row(general, "Volume", new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, Value = (int)Math.Round(s.SoundVolume * 100), Width = 260 });
        _timer = FormLayout.Check(general, "Show recording timer", s.ShowRecordingTimer);
        _launchAtLogin = FormLayout.Check(general, "Launch at login", ApiSetupForm.SafeStartupEnabled());

        FormLayout.Header(general, "Timeouts (seconds, 0 = default 20)");
        _transcriptionTimeout = FormLayout.Row(general, "Transcription", Seconds(s.TranscriptionTimeoutSeconds));
        _postTimeout = FormLayout.Row(general, "Cleanup", Seconds(s.PostProcessingTimeoutSeconds));
        _contextTimeout = FormLayout.Row(general, "Context", Seconds(s.ContextRequestTimeoutSeconds));
        AddTab("Geral", general);

        // ---- Shortcuts ----
        var shortcuts = FormLayout.Grid();
        FormLayout.Header(shortcuts, "Dictation shortcuts");
        _hold = FormLayout.Row(shortcuts, "Hold to Talk", new ShortcutPicker(controller.Hotkeys, ShortcutRole.Hold, allowDisabled: true) { SavedCustom = s.SavedHoldCustomShortcut });
        _hold.Value = s.HoldShortcut;
        _toggle = FormLayout.Row(shortcuts, "Tap to Toggle", new ShortcutPicker(controller.Hotkeys, ShortcutRole.Toggle, allowDisabled: true) { SavedCustom = s.SavedToggleCustomShortcut });
        _toggle.Value = s.ToggleShortcut;
        _copyAgain = FormLayout.Row(shortcuts, "Paste Again", new ShortcutPicker(controller.Hotkeys, ShortcutRole.CopyAgain, allowDisabled: true) { SavedCustom = s.SavedCopyAgainCustomShortcut });
        _copyAgain.Value = s.CopyAgainShortcut;
        FormLayout.Note(shortcuts, "Esc cancels a toggle recording or a transcription in progress. RaiNexa never blocks your modifier keys, so Ctrl/Alt/Shift combinations keep working.");
        _hold.Validate = b => ValidateShortcut(b, ShortcutRole.Hold);
        _toggle.Validate = b => ValidateShortcut(b, ShortcutRole.Toggle);
        _copyAgain.Validate = b => ValidateShortcut(b, ShortcutRole.CopyAgain);
        var cleanupOptions = new[]
        {
            (ShortcutCleanupPreference.Inherit, "Use global setting"),
            (ShortcutCleanupPreference.Cleanup, "Always clean up"),
            (ShortcutCleanupPreference.PreserveExactWording, "Always preserve exact wording"),
        };
        _holdCleanup = FormLayout.Row(shortcuts, "Hold cleanup", FormLayout.Choice(cleanupOptions, s.HoldShortcutCleanupPreference));
        _toggleCleanup = FormLayout.Row(shortcuts, "Toggle cleanup", FormLayout.Choice(cleanupOptions, s.ToggleShortcutCleanupPreference));
        _startDelay = FormLayout.Row(shortcuts, "Start delay (s)", new NumericUpDown { DecimalPlaces = 2, Increment = 0.05m, Minimum = 0, Maximum = 2, Value = (decimal)s.ShortcutStartDelay, Width = 90 },
            "Wait this long after the shortcut is pressed before recording, to avoid accidental starts.");
        _doubleTap = FormLayout.Check(shortcuts, "Double-tap the hold shortcut to switch to toggle mode", s.DoubleTapToToggleEnabled);

        FormLayout.Header(shortcuts, "Edit Mode");
        _commandMode = FormLayout.Check(shortcuts, "Enable Edit Mode (speak an instruction to rewrite selected text)", s.CommandModeEnabled);
        _commandStyle = FormLayout.Row(shortcuts, "Activation", FormLayout.Choice(
            [(CommandModeStyle.Automatic, "Automatic — when text is selected"), (CommandModeStyle.Manual, "Manual — hold a modifier with the shortcut")], s.CommandModeStyle));
        _commandModifier = FormLayout.Row(shortcuts, "Modifier", FormLayout.Choice(Enum.GetValues<CommandModeManualModifier>().Select(m => (m, m.Title())), s.CommandModeManualModifier),
            "Selected text is read through Windows UI Automation; some apps don't expose it.");
        AddTab("Atalhos", shortcuts);

        // ---- Prompts ----
        var prompts = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(12) };
        _systemPrompt = PromptBox(prompts, "Cleanup system prompt (empty = default)", s.CustomSystemPrompt, Prompts.DefaultSystemPrompt);
        _contextPrompt = PromptBox(prompts, "Context prompt (empty = default)", s.CustomContextPrompt, Prompts.DefaultContextPrompt);
        _vocabulary = PromptBox(prompts, "Custom vocabulary (comma or newline separated)", s.CustomVocabulary, null);
        AddTab("Instruções", prompts);

        // ---- Voice macros ----
        var macroPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        _macros = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = true,
            AllowUserToDeleteRows = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersWidth = 28,
        };
        _macros.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "When I say", FillWeight = 35 });
        _macros.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Paste this", FillWeight = 65, DefaultCellStyle = { WrapMode = DataGridViewTriState.True } });
        foreach (var macro in s.VoiceMacros) _macros.Rows.Add(macro.Command, macro.Payload);
        macroPanel.Controls.Add(_macros);
        macroPanel.Controls.Add(new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            Text = "If a dictation matches a phrase exactly (ignoring case and punctuation), RaiNexa pastes the text instead — no AI processing.",
        });
        AddTab("Frases prontas", macroPanel);

        // ---- Run log ----
        var log = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 220 };
        _historyList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
        _historyList.Columns.Add("Time", 130);
        _historyList.Columns.Add("App", 120);
        _historyList.Columns.Add("Result", 440);
        _historyList.SelectedIndexChanged += (_, _) => ShowHistoryDetail();
        _historyDetail = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = true, Font = new Font(FontFamily.GenericMonospace, 9f) };
        var logButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(4) };
        _retry = new Button { Text = "Retry", AutoSize = true };
        _delete = new Button { Text = "Delete", AutoSize = true };
        var copy = new Button { Text = "Copy Result", AutoSize = true };
        var clear = new Button { Text = "Clear All", AutoSize = true };
        _retry.Click += async (_, _) => await RetrySelectedAsync();
        _delete.Click += (_, _) =>
        {
            if (SelectedHistory is { } item) _controller.DeleteHistoryItem(item.Id);
        };
        copy.Click += (_, _) =>
        {
            if (SelectedHistory is { PostProcessedTranscript.Length: > 0 } item) Clipboard.SetText(item.PostProcessedTranscript);
        };
        clear.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Delete all run log entries and their audio?", "RaiNexa", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _controller.ClearHistory();
            }
        };
        logButtons.Controls.AddRange([_retry, _delete, copy, clear]);
        log.Panel1.Controls.Add(_historyList);
        log.Panel2.Controls.Add(_historyDetail);
        log.Panel2.Controls.Add(logButtons);
        var logPage = new Panel { Dock = DockStyle.Fill };
        logPage.Controls.Add(log);
        logPage.Controls.Add(new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            Padding = new Padding(8, 8, 8, 0),
            Text = $"The last {AppController.MaxPipelineHistoryCount} runs, stored encrypted on this PC only. Includes audio for retry.",
        });
        AddTab("Histórico", logPage);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 46, Padding = new Padding(8) };
        var save = new Button { Text = "Salvar", AutoSize = true };
        var cancel = new Button { Text = "Fechar", AutoSize = true };
        save.Click += (_, _) => Save();
        cancel.Click += (_, _) => Close();
        buttons.Controls.AddRange([save, cancel]);
        Controls.Add(_tabs);
        Controls.Add(buttons);
        Controls.Add(Brand.Header());
        Brand.Accent(save);
        CancelButton = cancel;

        _controller.HistoryChanged += ReloadHistory;
        ReloadHistory();
    }

    public void SelectTab(int index)
    {
        if (index >= 0 && index < _tabs.TabCount) _tabs.SelectedIndex = index;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _controller.HistoryChanged -= ReloadHistory;
        base.OnFormClosed(e);
    }

    private void AddTab(string title, Control content)
    {
        var page = new TabPage(title) { UseVisualStyleBackColor = true };
        page.Controls.Add(content);
        _tabs.TabPages.Add(page);
    }

    private static NumericUpDown Seconds(double value) =>
        new() { Minimum = 0, Maximum = 600, Value = (decimal)Math.Clamp(double.IsFinite(value) ? value : 0, 0, 600), Width = 90 };

    private static TextBox PromptBox(TableLayoutPanel panel, string title, string value, string? defaultText)
    {
        var header = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
        header.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(0, 6, 8, 0) });
        var box = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = value.Replace("\n", "\r\n", StringComparison.Ordinal) };
        if (defaultText is not null)
        {
            box.PlaceholderText = defaultText.Length > 200 ? defaultText[..200] + "…" : defaultText;
            var showDefault = new LinkLabel { Text = "Copy default into editor", AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
            showDefault.LinkClicked += (_, _) => box.Text = defaultText.Replace("\n", "\r\n", StringComparison.Ordinal);
            header.Controls.Add(showDefault);
        }

        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.Controls.Add(header);
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 33));
        panel.Controls.Add(box);
        return box;
    }

    private string? ValidateShortcut(ShortcutBinding binding, ShortcutRole role)
    {
        var hold = role == ShortcutRole.Hold ? binding : _hold.Value;
        var toggle = role == ShortcutRole.Toggle ? binding : _toggle.Value;
        var copyAgain = role == ShortcutRole.CopyAgain ? binding : _copyAgain.Value;
        if (binding.IsDisabled) return null;
        var manual = _commandMode.Checked && FormLayout.Selected(_commandStyle, CommandModeStyle.Automatic) == CommandModeStyle.Manual;
        return ShortcutRules.ValidateAssignment(binding, role, hold, toggle, copyAgain, manual, FormLayout.Selected(_commandModifier, CommandModeManualModifier.Alt));
    }

    private void Save()
    {
        // Start from the live settings so changes made elsewhere while this window was open (tray
        // microphone/vocabulary, Setup URLs) are kept; fields below come from this form.
        var s = Clone(_controller.Settings);
        _accounts.Save(s);
        s.OtherAiUrl = _otherUrl.Text.Trim();
        s.OtherAiModel = _otherModel.Text.Trim();
        if (_autonomous.Checked != s.AgentAutonomous) s.AgentModeChosen = true;
        s.AgentAutonomous = _autonomous.Checked;
        s.ThinkWhileSpeaking = _thinkAhead.Checked;
        s.FastMode = _fastMode.Checked;
        s.AlwaysListening = _alwaysListening.Checked;
        s.SpeakReplies = _speakReplies.Checked;
        s.LocalVoice = _localVoice.Checked;
        s.ShowCapsule = _capsule.Checked;
        s.ReplySeconds = (int)_replySeconds.Value;
        s.AgentRules = Normalize(_rules.Text);
        s.Routines = Normalize(_routines.Text);
        _controller.SetGeminiApiKey(_geminiKey.Text.Trim());
        _controller.SetOtherAiKey(_otherKey.Text.Trim());
        s.AgentMaxSteps = (int)_maxSteps.Value;
        s.VoiceControlEnabled = _voiceControl.Checked;
        s.VoiceControlWakeWord = _wakeWord.Text.Trim();
        s.VoiceControlPowerShellAllowed = _powerShell.Checked;
        s.TranscriptionModel = _transcriptionModel.Text.Trim();
        s.PostProcessingModel = _postModel.Text.Trim();
        s.PostProcessingFallbackModel = _fallbackModel.Text.Trim();
        s.ContextModel = _contextModel.Text.Trim();
        s.TranscriptionLanguage = FormLayout.Selected(_language, "");
        s.OutputLanguage = _outputLanguage.Text.Trim();
        var microphone = FormLayout.Selected(_microphone, "");
        if (microphone != _draft.SelectedMicrophoneId) s.SelectedMicrophoneId = microphone;
        s.DictationAudioInterruptionEnabled = _muteAudio.Checked;
        s.PreserveExactWording = _preserveExact.Checked;
        s.PressEnterVoiceCommandEnabled = _pressEnter.Checked;
        s.PreserveClipboard = _preserveClipboard.Checked;
        s.KeepDictationInClipboardHistory = _keepClipboardHistory.Checked;
        s.OriginalFieldInsertionEnabled = _originalField.Checked;
        s.ContextCaptureEnabled = _contextCapture.Checked;
        s.DesktopScreenshotFallbackEnabled = _desktopFallback.Checked;
        s.ContextScreenshotMaxDimension = FormLayout.Selected(_screenshotDimension, AppSettings.DefaultContextScreenshotMaxDimension);
        s.InstructionExecutionGuardEnabled = _instructionGuard.Checked;
        s.RealtimeStreamingEnabled = _realtime.Checked;
        s.RealtimeStreamingModel = _realtimeModel.Text.Trim();
        s.AlertSoundsEnabled = _sounds.Checked;
        s.SoundVolume = _volume.Value / 100.0;
        s.ShowRecordingTimer = _timer.Checked;
        s.TranscriptionTimeoutSeconds = (double)_transcriptionTimeout.Value;
        s.PostProcessingTimeoutSeconds = (double)_postTimeout.Value;
        s.ContextRequestTimeoutSeconds = (double)_contextTimeout.Value;

        s.HoldShortcut = _hold.Value;
        s.ToggleShortcut = _toggle.Value;
        s.CopyAgainShortcut = _copyAgain.Value;
        s.SavedHoldCustomShortcut = _hold.SavedCustom;
        s.SavedToggleCustomShortcut = _toggle.SavedCustom;
        s.SavedCopyAgainCustomShortcut = _copyAgain.SavedCustom;
        s.HoldShortcutCleanupPreference = FormLayout.Selected(_holdCleanup, ShortcutCleanupPreference.Inherit);
        s.ToggleShortcutCleanupPreference = FormLayout.Selected(_toggleCleanup, ShortcutCleanupPreference.Inherit);
        s.ShortcutStartDelay = (double)_startDelay.Value;
        s.DoubleTapToToggleEnabled = _doubleTap.Checked;
        s.CommandModeEnabled = _commandMode.Checked;
        s.CommandModeStyle = FormLayout.Selected(_commandStyle, CommandModeStyle.Automatic);
        s.CommandModeManualModifier = FormLayout.Selected(_commandModifier, CommandModeManualModifier.Alt);

        var systemPrompt = Normalize(_systemPrompt.Text);
        if (systemPrompt != s.CustomSystemPrompt) s.CustomSystemPromptLastModified = DateTimeOffset.Now.ToString("O");
        s.CustomSystemPrompt = systemPrompt;
        var contextPrompt = Normalize(_contextPrompt.Text);
        if (contextPrompt != s.CustomContextPrompt) s.CustomContextPromptLastModified = DateTimeOffset.Now.ToString("O");
        s.CustomContextPrompt = contextPrompt;
        var vocabulary = Normalize(_vocabulary.Text);
        if (vocabulary != Normalize(_draft.CustomVocabulary)) s.CustomVocabulary = vocabulary;

        var macros = new List<VoiceMacro>();
        foreach (DataGridViewRow row in _macros.Rows)
        {
            if (row.IsNewRow) continue;
            var command = (row.Cells[0].Value as string ?? "").Trim();
            var payload = row.Cells[1].Value as string ?? "";
            if (command.Length == 0 && payload.Length == 0) continue;
            if (command.Length == 0)
            {
                MessageBox.Show(this, "Every voice macro needs a phrase.", "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _tabs.SelectedIndex = 5;
                return;
            }

            macros.Add(new VoiceMacro { Command = command, Payload = payload.Replace("\r\n", "\n", StringComparison.Ordinal) });
        }

        s.VoiceMacros = macros;

        foreach (var (binding, role) in new[] { (s.HoldShortcut, ShortcutRole.Hold), (s.ToggleShortcut, ShortcutRole.Toggle), (s.CopyAgainShortcut, ShortcutRole.CopyAgain) })
        {
            if (ValidateShortcut(binding, role) is { } error)
            {
                MessageBox.Show(this, error, "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _tabs.SelectedIndex = 3;
                return;
            }
        }

        if (s.CommandModeEnabled && s.CommandModeStyle == CommandModeStyle.Manual
            && ShortcutRules.ManualModifierCollisionMessage(s.CommandModeManualModifier, s.HoldShortcut, s.ToggleShortcut, s.CopyAgainShortcut) is { } collision)
        {
            MessageBox.Show(this, collision, "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _tabs.SelectedIndex = 3;
            return;
        }

        try
        {
            if (_launchAtLogin.Checked != ApiSetupForm.SafeStartupEnabled()) StartupRegistration.SetEnabled(_launchAtLogin.Checked);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            MessageBox.Show(this, "Could not change the startup setting.", "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        _controller.ApplySettings(Clone(s), _apiKey.Text.Trim(), _controller.TranscriptionApiKey);
        Close();
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    private static AppSettings Clone(AppSettings settings)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(settings, SettingsStore.JsonOptions);
        var copy = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, SettingsStore.JsonOptions) ?? new AppSettings();
        copy.Normalize();
        return copy;
    }

    // ---- Run log ----

    private PipelineHistoryItem? SelectedHistory => _historyList.SelectedItems.Count == 1 ? _historyList.SelectedItems[0].Tag as PipelineHistoryItem : null;

    private void ReloadHistory()
    {
        if (IsDisposed) return;
        var selectedId = SelectedHistory?.Id;
        _historyList.BeginUpdate();
        _historyList.Items.Clear();
        foreach (var item in _controller.LoadHistory())
        {
            var result = item.PostProcessedTranscript.Length != 0 ? item.PostProcessedTranscript : item.PostProcessingStatus;
            var row = new ListViewItem([item.Timestamp.LocalDateTime.ToString("g"), item.ContextAppName ?? "", result.ReplaceLineEndings(" ")]) { Tag = item };
            if (_controller.IsRetrying(item.Id)) row.ForeColor = SystemColors.GrayText;
            _historyList.Items.Add(row);
            if (item.Id == selectedId) row.Selected = true;
        }

        _historyList.EndUpdate();
        ShowHistoryDetail();
    }

    private void ShowHistoryDetail()
    {
        var item = SelectedHistory;
        _retry.Enabled = item is { AudioFileName: not null } && !_controller.IsRetrying(item.Id);
        _delete.Enabled = item is not null;
        if (item is null)
        {
            _historyDetail.Text = "";
            return;
        }

        var b = new StringBuilder();
        void Line(string label, string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            b.Append(label).Append(":\r\n").Append(value.ReplaceLineEndings("\r\n")).Append("\r\n\r\n");
        }

        Line("Time", item.Timestamp.LocalDateTime.ToString("F"));
        Line("Mode", item.Intent.ToString());
        Line("Status", item.PostProcessingStatus);
        Line("Final", item.PostProcessedTranscript);
        Line("Raw transcript", item.RawTranscript);
        Line("Selected text (Edit Mode)", item.SelectedText);
        Line("App", item.ContextAppName);
        Line("Process", item.ContextProcessName);
        Line("Window", item.ContextWindowTitle);
        Line("Context summary", item.ContextSummary);
        Line("Screenshot", item.ContextScreenshotStatus);
        Line("Vocabulary", item.CustomVocabulary);
        Line("Cleanup prompt", item.PostProcessingPrompt);
        Line("Debug", item.DebugStatus);
        _historyDetail.Text = b.ToString();
    }

    private async Task RetrySelectedAsync()
    {
        if (SelectedHistory is not { } item) return;
        _retry.Enabled = false;
        await _controller.RetryAsync(item).ConfigureAwait(true);
    }
}
