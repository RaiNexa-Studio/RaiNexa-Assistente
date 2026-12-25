using RaiNexa.Core.Audio;
using RaiNexa.Core.Services;
using RaiNexa.Core.Voice;
using RaiNexa.Windows.Platform;
using RaiNexa.Windows.UI;

namespace RaiNexa.Windows;

/// <summary>The open line to the user: a microphone that is always open and answers only to its name, while tasks run.</summary>
internal sealed partial class AppController : IEarHost
{
    private const int EarRequestsPerMinute = 14; // Without local speech: leaves room, within Groq's free 20 a minute, for lessons.
    private static readonly string VoiceFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "RaiNexa", "voz");

    private readonly Speaker _speaker = new();
    private readonly Capsule _capsule = new();
    private readonly ReplyPanel _reply = new();
    private readonly Pointer _pointer = new();
    private readonly Queue<DateTime> _earRequests = new();
    private readonly Stack<ClaudeSession> _routers = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly SynchronizationContext _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
    private AudioRecorder? _ear;
    private Conversation _talk = null!;
    private LiveEar _live = null!;
    private LocalEars? _ears;
    private bool _earsLoading;
    private DateTime _earsTried;
    private string _earProblem = "";
    private AgentJob? _early;
    private ConfirmActionsForm? _confirm;
    private DateTime _hearingUntil;
    private DateTime _earAlive;

    public Capsule Capsule => _capsule;
    public bool IsListening => _ear is not null;

    /// <summary>Speech can be turned into text, here or with the key.</summary>
    public bool CanHear => _ears is not null || HasApiKey;

    private void StartConversation()
    {
        _talk = new Conversation(RunJobAsync, ThinkAsync, Say);
        _live = new LiveEar(_talk, this);
        _capsule.Ticked += UpdateCapsule;
        _talk.Changed += () =>
        {
            UpdateEscapeFlag();
            UpdateCapsule();
        };
        _talk.RuleGiven += rule =>
        {
            _settings.AgentRules = (_settings.AgentRules.TrimEnd() + "\n" + rule.ReplaceLineEndings(" ")).Trim();
            _store.SaveSettings(_settings);
            WarmAgent(renew: true);
        };
        Accounts.Changed += OnAccountChanged;
        ApplyListening();
    }

    private void OnAccountChanged(string provider) => _ui.Post(_ => { if (!_closing.IsCancellationRequested) TellLimits(provider); }, null);

    /// <summary>Opens or closes the microphone to match the settings.</summary>
    private void ApplyListening()
    {
        _capsule.SetShown(_settings.ShowCapsule);
        _reply.Seconds = _settings.ReplySeconds;
        var wanted = _settings.AlwaysListening && _settings.VoiceControlEnabled && _settings.HasCompletedSetup && _recorder.TestInputPcm is null;
        _ear?.Dispose();
        _ear = null;
        if (_settings.LocalVoice && _settings.HasCompletedSetup) _ = LoadEarsAsync();
        if (wanted && CanHear) _ = OpenEarAsync();
        if (_settings.HasCompletedSetup) WarmAgent(renew: true);
        UpdateCapsule();
    }

    /// <summary>Gets speech recognition onto this PC (one download) and ready.</summary>
    private async Task LoadEarsAsync()
    {
        if (_ears is not null || _earsLoading) return;
        _earsLoading = true;
        _earsTried = DateTime.UtcNow;
        try
        {
            if (!VoiceModels.Installed(VoiceFolder, VoiceModels.Ears))
            {
                using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
                await VoiceModels.InstallAsync(VoiceFolder, [VoiceModels.Ears], http, new Progress<double>(_capsule.Progress), _closing.Token).ConfigureAwait(true);
            }

            var words = _settings.VoiceControlWakeWord.Split(',').Concat(_settings.CustomVocabulary.Split('\n', ',')).ToArray();
            var ears = await Task.Run(() => new LocalEars(VoiceFolder, words)).ConfigureAwait(true);
            if (_closing.IsCancellationRequested)
            {
                ears.Dispose();
                return;
            }

            _ears = ears;
            _capsule.Progress(-1);
            _reply.Tell("Tô te ouvindo. É só falar: Rainexa…");
            if (_ear is null) ApplyListening();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Without a connection or disk space it tries again later; with a key it hears through Groq meanwhile.
            ErrorMessage = "Não consegui preparar o ouvido no PC: " + ex.Message;
            _capsule.Progress(-1);
            _reply.Tell(ErrorMessage);
        }
        finally
        {
            _earsLoading = false;
            StateChanged?.Invoke();
        }
    }

    private async Task OpenEarAsync()
    {
        var segmenter = new SpeechSegmenter();
        var ear = new AudioRecorder { KeepsRecording = false };
        segmenter.Growing += (u, speech) => _ui.Post(_ => { if (_ear == ear) _live.Growing(u, speech); }, null);
        segmenter.Ended += (u, speech) => _ui.Post(_ => { if (_ear == ear) _ = UtteranceAsync(u, speech); }, null);
        ear.SamplesAvailable += pcm =>
        {
            _earAlive = DateTime.UtcNow;
            _capsule.Hear(WavEncoder.Rms(pcm));
            segmenter.Feed(pcm);
        };
        _ear = ear;
        _earAlive = DateTime.UtcNow;
        _live.Forget();
        try
        {
            await ear.StartAsync(_settings.SelectedMicrophoneId).ConfigureAwait(true);
            _earProblem = "";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The check in the routine timer tries again, for example after a headset is plugged in.
            ErrorMessage = ex.Message;
            if (_ear == ear && _earProblem != ex.Message) _reply.Tell(ex.Message); // Said once, not at every retry.
            _earProblem = ex.Message;
        }

        UpdateCapsule();
        StateChanged?.Invoke();
    }

    /// <summary>Reopens a microphone that stopped sending sound (unplugged, or the PC slept).</summary>
    private void CheckEar()
    {
        if (_settings is { LocalVoice: true, HasCompletedSetup: true } && _ears is null && DateTime.UtcNow - _earsTried > TimeSpan.FromMinutes(2)) _ = LoadEarsAsync();
        if (_ear is null || DateTime.UtcNow - _earAlive <= TimeSpan.FromSeconds(15)) return;
        _ear.Dispose();
        _ = OpenEarAsync();
    }

    private async Task UtteranceAsync(Utterance utterance, SpeechSoFar speech)
    {
        try
        {
            await _live.EndedAsync(utterance, speech).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Say("Não consegui entender agora: " + ex.Message);
        }

        UpdateCapsule();
    }

    private void UpdateCapsule() => _capsule.Mood =
        _ear is null || _earProblem.Length != 0 ? CapsuleMood.Off
        : DateTime.UtcNow < _hearingUntil || _live.IsHearing ? CapsuleMood.Hearing
        : _talk.Current is not null ? CapsuleMood.Working
        : _talk.Paused.Count != 0 ? CapsuleMood.Paused
        : CapsuleMood.Waiting;

    // MARK: What the ear needs from the app

    /// <summary>"computador" is too common a word to answer to with the microphone always open.</summary>
    string IEarHost.Names => string.Join(',', _settings.VoiceControlWakeWord.Split(',', StringSplitOptions.TrimEntries).Where(w => !w.Equals("computador", StringComparison.OrdinalIgnoreCase)));

    bool IEarHost.Local => _ears is not null;

    /// <summary>The push-to-talk recording and the ear must not both answer.</summary>
    bool IEarHost.Busy => _isRecording || _isTranscribing;

    bool IEarHost.ActWhileSpeaking => _settings.ThinkWhileSpeaking;
    bool IEarHost.AllowRisky => _settings.AgentAutonomous;
    bool IEarHost.IsConfirming => _confirm is not null;

    string IEarHost.SpokenDuring(Utterance utterance) => _speaker.LastSpoke > utterance.StartedAt.AddMilliseconds(-500) ? _speaker.LastText : "";

    Task<string?> IEarHost.TranscribeAsync(byte[] pcm) => HearAsync(pcm);

    async Task<bool> IEarHost.RunAsync(VoiceAction action)
    {
        _capsule.Caption(action.Describe());
        try { return await DesktopAgent.RunInstantAsync(action).ConfigureAwait(true); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; } // The agent tries by looking.
    }

    void IEarHost.Answer(bool yes)
    {
        if (_confirm is { } confirm) confirm.DialogResult = yes ? DialogResult.OK : DialogResult.Cancel;
    }

    void IEarHost.Say(string text) => Say(text);

    void IEarHost.StopSpeaking() => _speaker.Stop();

    void IEarHost.Caption(string text, bool final)
    {
        _hearingUntil = DateTime.UtcNow + TimeSpan.FromSeconds(final ? 0.4 : 1.5);
        _capsule.Caption("“" + text + "”");
        _reply.Dismiss();
        UpdateCapsule();
    }

    /// <summary>Short speech to text: on this PC when possible, else with the key and within its limits. Null when it cannot.</summary>
    private async Task<string?> HearAsync(byte[] pcm)
    {
        if (_ears is { } ears) return await Task.Run(() => ears.Transcribe(pcm)).ConfigureAwait(true);
        if (!HasApiKey) return null;
        var now = DateTime.UtcNow;
        while (_earRequests.Count != 0 && now - _earRequests.Peek() > TimeSpan.FromMinutes(1)) _earRequests.Dequeue();
        if (_earRequests.Count >= EarRequestsPerMinute) return null;
        _earRequests.Enqueue(now);
        try
        {
            var service = new TranscriptionService(ResolvedTranscriptionApiKey, ResolvedTranscriptionBaseUrl, FastTranscriptionModel, ResolvedTranscriptionLanguage, 12);
            return await service.TranscribeAsync(WavEncoder.Encode(pcm, AudioRecorder.SampleRate), "fala.wav", CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is TranscriptionException or ProviderNetworkException or ProviderTimeoutException)
        {
            ErrorMessage = ex.Message;
            return null;
        }
    }

    /// <summary>A whole recording (16 kHz mono WAV) to text: lessons always here, dictation here when there is no key.</summary>
    private Task<string> TranscribeFileAsync(byte[] wav, bool preferLocal, TranscriptionService service, string name, CancellationToken ct)
    {
        const int header = 44;
        return _ears is { } ears && (preferLocal || !HasApiKey)
            ? Task.Run(() => ears.Transcribe(wav.AsSpan(header)), ct)
            : service.TranscribeAsync(wav, name, ct);
    }

    private void Say(string text)
    {
        LastTranscript = text;
        _reply.Tell(text);
        if (_settings.SpeakReplies) _speaker.Say(text);
        UpdateCapsule();
    }

    // MARK: Minds kept warm

    private ClaudeSession? _agentMind;

    /// <summary>Has Claude Code open and waiting, so a task starts without its start-up time.</summary>
    private void WarmAgent(bool renew = false)
    {
        if (renew)
        {
            _agentMind?.Dispose();
            _agentMind = null;
        }

        if (_agentMind is not null || !_settings.VoiceControlEnabled || CliLlm.Locate(AiProviders.Claude) is not { } claude) return;
        var agent = AgentRoute();
        var router = RouteFor(_settings.AiProvider, _settings.CliModel, "haiku", _settings.PostProcessingModel);
        var mind = agent.Provider == AiProviders.Claude ? new ClaudeSession(claude, agent.Model, effort: agent.Effort) : null;
        _agentMind = mind;
        var system = ScreenAgent.SystemPrompt(_settings.VoiceControlPowerShellAllowed, _settings.AgentRules);
        if (_routers.Any(r => r.Model != router.Model)) DropRouters();
        if (router.Provider == AiProviders.Claude && _routers.Count == 0)
        {
            _routers.Push(new ClaudeSession(claude, router.Model, turnsPerProcess: 8, effort: router.Effort));
            _routers.Push(new ClaudeSession(claude, router.Model, turnsPerProcess: 8, effort: router.Effort));
        }

        foreach (var session in _routers) session.Warm(Conversation.RouterSystem);
        mind?.Warm(system);
    }

    private AiRoute AgentRoute() =>
        RouteFor(WorkerProvider, _settings.AgentModel, "sonnet", _settings.ContextModel, fallBack: false) with { Effort = _settings.AgentEffort };

    /// <summary>The AI that looks at the screen and acts.</summary>
    public string WorkerProvider => _settings.AgentProvider.Length != 0 ? _settings.AgentProvider : _settings.AiProvider;

    /// <summary>Another account was signed in: the processes waiting still belong to the old one.</summary>
    public void AccountChanged()
    {
        if (_closing.IsCancellationRequested) return;
        DropRouters();
        WarmAgent(renew: true);
    }

    private string _limitsTold = "";

    /// <summary>Says once when most of a limit is gone, and once more near its end.</summary>
    private void TellLimits(string provider)
    {
        if (provider != WorkerProvider) return;
        if (Accounts.Of(provider).Limits.Where(l => l.Used >= 0.8).MaxBy(l => l.Used) is not { } limit) return;
        var key = $"{provider}|{limit.Name}|{limit.Resets}|{(limit.Used >= 0.95 ? 95 : 80)}";
        if (key == _limitsTold) return;
        _limitsTold = key;
        _reply.Tell("Seu limite: " + limit);
    }

    private void DropRouters()
    {
        while (_routers.TryPop(out var session)) session.Dispose();
    }

    private async Task<string> ThinkAsync(string system, string user, CancellationToken ct)
    {
        var route = RouteFor(_settings.AiProvider, _settings.CliModel, "haiku", _settings.PostProcessingModel);
        if (route.Provider != AiProviders.Claude)
        {
            LlmTransport other = route.UsesTool ? CliLlm.Transport(route.Provider, route.Model, effort: route.Effort) : LlmApiTransport.SendAsync;
            return await ScreenAgent.CompleteAsync(other, route.BaseUrl, route.ApiKey, route.Model, system, user, ct).ConfigureAwait(true);
        }

        // A guess that is dropped halfway leaves its process unusable, so there is a second one ready.
        if (!_routers.TryPop(out var session)) session = new ClaudeSession(CliLlm.Locate(AiProviders.Claude)!, route.Model, turnsPerProcess: 8, effort: route.Effort);
        try
        {
            return await ScreenAgent.CompleteAsync(session.SendAsync, route.BaseUrl, route.ApiKey, route.Model, system, user, ct).ConfigureAwait(true);
        }
        finally
        {
            if (_closing.IsCancellationRequested || _routers.Count >= 2 || session.Model != route.Model) session.Dispose();
            else
            {
                session.Warm(system);
                _routers.Push(session);
            }
        }
    }

    private void CloseConversation()
    {
        _closing.Cancel();
        Accounts.Changed -= OnAccountChanged;
        if (_talk?.Current is { } running) _talk.Drop(running);
        _ear?.Dispose();
        _ear = null;
        _speaker.Dispose();
        _agentMind?.Dispose();
        RaiNexa.Core.Services.GrokAgent.CloseAll();
        DropRouters();
        _ears?.Dispose();
        _capsule.Dispose();
        _reply.Dispose();
        _pointer.Dispose();
    }
}
