using RaiNexa.Core.Shortcuts;

namespace RaiNexa.Core.Settings;

public sealed class VoiceMacro
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Command { get; set; } = "";
    public string Payload { get; set; } = "";
}

/// <summary>
/// Non-secret user preferences, persisted as JSON. API keys are stored separately and encrypted.
/// Defaults mirror the macOS app's UserDefaults defaults.
/// </summary>
public sealed class AppSettings
{
    public const string DefaultTranscriptionModel = "whisper-large-v3";
    public const string DefaultPostProcessingModel = "openai/gpt-oss-20b";
    public const string DefaultPostProcessingFallbackModel = "qwen/qwen3.8-27b";
    public const string DefaultContextModel = "qwen/qwen3.8-27b";
    public const int DefaultContextScreenshotMaxDimension = 1024;
    public static readonly int[] ContextScreenshotDimensionOptions = [1024, 768, 640, 512];

    public static readonly (string Code, string Name)[] TranscriptionLanguageOptions =
    [
        ("", "Auto-detect"), ("en", "English"), ("es", "Spanish"), ("fr", "French"), ("de", "German"),
        ("it", "Italian"), ("pt", "Portuguese"), ("nl", "Dutch"), ("ru", "Russian"), ("ja", "Japanese"),
        ("ko", "Korean"), ("zh", "Chinese"), ("ar", "Arabic"), ("hi", "Hindi"), ("tr", "Turkish"),
        ("pl", "Polish"), ("uk", "Ukrainian"), ("sv", "Swedish"), ("no", "Norwegian"), ("da", "Danish"),
        ("fi", "Finnish"), ("cs", "Czech"), ("el", "Greek"), ("he", "Hebrew"), ("vi", "Vietnamese"),
        ("th", "Thai"), ("id", "Indonesian"), ("ro", "Romanian"), ("hu", "Hungarian"), ("ca", "Catalan"),
    ];

    public int SchemaVersion { get; set; } = 4;
    public bool HasCompletedSetup { get; set; }
    public string ApiBaseUrl { get; set; } = Services.ProviderUrls.DefaultBaseUrl;
    public string TranscriptionApiUrl { get; set; } = "";
    public string TranscriptionModel { get; set; } = DefaultTranscriptionModel;
    public string PostProcessingModel { get; set; } = DefaultPostProcessingModel;
    public string PostProcessingFallbackModel { get; set; } = DefaultPostProcessingFallbackModel;
    public string ContextModel { get; set; } = DefaultContextModel;

    public ShortcutBinding HoldShortcut { get; set; } = ShortcutBinding.DefaultHold;
    public ShortcutBinding ToggleShortcut { get; set; } = ShortcutBinding.DefaultToggle;
    public ShortcutBinding CopyAgainShortcut { get; set; } = ShortcutBinding.Disabled;
    public ShortcutBinding? SavedHoldCustomShortcut { get; set; }
    public ShortcutBinding? SavedToggleCustomShortcut { get; set; }
    public ShortcutBinding? SavedCopyAgainCustomShortcut { get; set; }

    /// <summary>"api" (key), "claude" or "codex" (signed-in command line tool). Transcription always uses the API.</summary>
    public string AiProvider { get; set; } = Services.AiProviders.Claude;
    public string CliModel { get; set; } = "";
    public bool VoiceControlEnabled { get; set; } = true;
    public string VoiceControlWakeWord { get; set; } = "rainexa";
    public bool VoiceControlPowerShellAllowed { get; set; }
    public string AgentModel { get; set; } = "";

    /// <summary>How long a reply stays at the corner of the screen.</summary>
    public int ReplySeconds { get; set; } = 10;

    public string OtherAiUrl { get; set; } = "";
    public string OtherAiModel { get; set; } = "";

    /// <summary>How long the agent thinks: empty = the model's own default. Low is fast and spends less of the plan.</summary>
    public string AgentEffort { get; set; } = "low";
    public bool AgentAutonomous { get; set; }
    /// <summary>Zero means no limit.</summary>
    public int AgentMaxSteps { get; set; }
    /// <summary>Empty = same as <see cref="AiProvider"/>; "api" = the API key's vision model.</summary>
    public string AgentProvider { get; set; } = "";
    /// <summary>The user has decided whether it works without asking.</summary>
    public bool AgentModeChosen { get; set; }
    public string Routines { get; set; } = "";
    public bool ThinkWhileSpeaking { get; set; } = true;

    /// <summary>Steps that repeat are done without asking the AI each time.</summary>
    public bool FastMode { get; set; } = true;

    /// <summary>The microphone stays open and answers to its name, without a shortcut.</summary>
    public bool AlwaysListening { get; set; } = true;
    public bool SpeakReplies { get; set; }

    /// <summary>Speech is understood on this PC, without a key and without sending audio anywhere.</summary>
    public bool LocalVoice { get; set; } = true;

    /// <summary>The small face at the top of the screen.</summary>
    public bool ShowCapsule { get; set; } = true;

    /// <summary>How the user wants every task done, one per line; also filled in by voice ("de agora em diante…").</summary>
    public string AgentRules { get; set; } = "";

    public bool CommandModeEnabled { get; set; }
    public CommandModeStyle CommandModeStyle { get; set; } = CommandModeStyle.Automatic;
    public CommandModeManualModifier CommandModeManualModifier { get; set; } = CommandModeManualModifier.Alt;

    public string CustomVocabulary { get; set; } = "";
    public string TranscriptionLanguage { get; set; } = "";
    public string CustomSystemPrompt { get; set; } = "";
    public string CustomContextPrompt { get; set; } = "";
    public string CustomSystemPromptLastModified { get; set; } = "";
    public string CustomContextPromptLastModified { get; set; } = "";
    public bool ContextCaptureEnabled { get; set; } = true;
    public bool InstructionExecutionGuardEnabled { get; set; } = true;
    public bool DesktopScreenshotFallbackEnabled { get; set; } = true;
    public int ContextScreenshotMaxDimension { get; set; } = DefaultContextScreenshotMaxDimension;
    public string OutputLanguage { get; set; } = "";
    public double ShortcutStartDelay { get; set; }
    public bool DoubleTapToToggleEnabled { get; set; }
    public bool RealtimeStreamingEnabled { get; set; }
    public string RealtimeStreamingModel { get; set; } = "";
    public bool DictationAudioInterruptionEnabled { get; set; }
    public bool OriginalFieldInsertionEnabled { get; set; }
    public bool PreserveClipboard { get; set; } = true;
    public bool PreserveExactWording { get; set; }
    public ShortcutCleanupPreference HoldShortcutCleanupPreference { get; set; } = ShortcutCleanupPreference.Inherit;
    public ShortcutCleanupPreference ToggleShortcutCleanupPreference { get; set; } = ShortcutCleanupPreference.Inherit;
    public bool KeepDictationInClipboardHistory { get; set; }
    public bool PressEnterVoiceCommandEnabled { get; set; } = true;
    public bool AlertSoundsEnabled { get; set; } = true;
    public double SoundVolume { get; set; } = 1.0;
    public List<VoiceMacro> VoiceMacros { get; set; } = [];
    public string SelectedMicrophoneId { get; set; } = "";
    public bool ShowRecordingTimer { get; set; }

    /// <summary>Request timeouts; zero or negative means the 20-second default.</summary>
    public double TranscriptionTimeoutSeconds { get; set; }
    public double PostProcessingTimeoutSeconds { get; set; }
    public double ContextRequestTimeoutSeconds { get; set; }

    public static double EffectiveTimeout(double value) => value > 0 && double.IsFinite(value) ? Math.Min(value, 600) : 20;

    /// <summary>Clamps values loaded from disk so a hand-edited file cannot break the app.</summary>
    public void Normalize()
    {
        ApiBaseUrl = string.IsNullOrWhiteSpace(ApiBaseUrl) ? Services.ProviderUrls.DefaultBaseUrl : ApiBaseUrl.Trim();
        TranscriptionApiUrl = (TranscriptionApiUrl ?? "").Trim();
        TranscriptionModel = string.IsNullOrWhiteSpace(TranscriptionModel) ? DefaultTranscriptionModel : TranscriptionModel.Trim();
        PostProcessingModel = string.IsNullOrWhiteSpace(PostProcessingModel) ? DefaultPostProcessingModel : PostProcessingModel.Trim();
        PostProcessingFallbackModel = string.IsNullOrWhiteSpace(PostProcessingFallbackModel) ? DefaultPostProcessingFallbackModel : PostProcessingFallbackModel.Trim();
        ContextModel = string.IsNullOrWhiteSpace(ContextModel) ? DefaultContextModel : ContextModel.Trim();
        PostProcessingModel = ModelConfiguration.MigrateGroqSelection(PostProcessingModel, ApiBaseUrl) ?? PostProcessingModel;
        PostProcessingFallbackModel = ModelConfiguration.MigrateGroqSelection(PostProcessingFallbackModel, ApiBaseUrl) ?? PostProcessingFallbackModel;
        ContextModel = ModelConfiguration.MigrateGroqSelection(ContextModel, ApiBaseUrl) ?? ContextModel;
        HoldShortcut = (HoldShortcut ?? ShortcutBinding.DefaultHold).NormalizedForStorageMigration();
        ToggleShortcut = (ToggleShortcut ?? ShortcutBinding.DefaultToggle).NormalizedForStorageMigration();
        CopyAgainShortcut = (CopyAgainShortcut ?? ShortcutBinding.Disabled).NormalizedForStorageMigration();
        // Version 1 saved "api" before the Claude subscription became the default.
        if (SchemaVersion < 2)
        {
            AiProvider = Services.AiProviders.Claude;
            if (VoiceControlWakeWord == "computador") VoiceControlWakeWord = "rainexa";
        }

        // Version 2 answered to two more names and read its replies aloud.
        if (SchemaVersion < 3)
        {
            if (VoiceControlWakeWord == "rainexa, nexa, computador") VoiceControlWakeWord = "rainexa";
            SpeakReplies = false;
        }

        // Version 3 asked how to work on the first order; now the setup window does, before any work.
        if (SchemaVersion < 4)
        {
            HasCompletedSetup = HasCompletedSetup && AgentModeChosen;
            SchemaVersion = 4;
        }

        AiProvider = Services.AiProviders.Normalize(AiProvider);
        AgentModel = (AgentModel ?? "").Trim();
        OtherAiUrl = (OtherAiUrl ?? "").Trim();
        ReplySeconds = Math.Clamp(ReplySeconds, 3, 120);
        OtherAiModel = (OtherAiModel ?? "").Trim();
        AgentEffort = Services.Accounts.NormalizeEffort(AgentEffort);
        AgentMaxSteps = Math.Max(AgentMaxSteps, 0);
        AgentProvider = AgentProvider is { Length: > 0 } ? Services.AiProviders.Normalize(AgentProvider) : "";
        Routines ??= "";
        AgentRules ??= "";
        CliModel = (CliModel ?? "").Trim();
        VoiceControlWakeWord = string.IsNullOrWhiteSpace(VoiceControlWakeWord) ? "rainexa" : VoiceControlWakeWord.Trim();
        CustomVocabulary ??= "";
        CustomSystemPrompt ??= "";
        CustomContextPrompt ??= "";
        CustomSystemPromptLastModified ??= "";
        CustomContextPromptLastModified ??= "";
        OutputLanguage = (OutputLanguage ?? "").Trim();
        RealtimeStreamingModel ??= "";
        SelectedMicrophoneId ??= "";
        TranscriptionLanguage = TranscriptionLanguageOptions.Any(o => o.Code == (TranscriptionLanguage ?? "").Trim())
            ? (TranscriptionLanguage ?? "").Trim()
            : "";
        if (!ContextScreenshotDimensionOptions.Contains(ContextScreenshotMaxDimension)) ContextScreenshotMaxDimension = DefaultContextScreenshotMaxDimension;
        if (!double.IsFinite(ShortcutStartDelay) || ShortcutStartDelay < 0) ShortcutStartDelay = 0;
        ShortcutStartDelay = Math.Min(ShortcutStartDelay, 2);
        if (!double.IsFinite(SoundVolume)) SoundVolume = 1;
        SoundVolume = Math.Clamp(SoundVolume, 0, 1);
        VoiceMacros = (VoiceMacros ?? []).Where(m => m is not null).ToList();
        foreach (var macro in VoiceMacros)
        {
            macro.Command ??= "";
            macro.Payload ??= "";
        }
    }

    public string DictationLanguageName =>
        TranscriptionLanguageOptions.FirstOrDefault(o => o.Code == TranscriptionLanguage && o.Code.Length != 0).Name ?? "";
}
