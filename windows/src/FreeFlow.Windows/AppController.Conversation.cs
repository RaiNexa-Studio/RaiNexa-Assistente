using FreeFlow.Core.Audio;
using FreeFlow.Core.Services;
using FreeFlow.Core.Voice;
using FreeFlow.Windows.Platform;
using FreeFlow.Windows.UI;

namespace FreeFlow.Windows;

/// <summary>The open line to the user: a microphone that answers to its name, or to everything in a call, while tasks run.</summary>
internal sealed partial class AppController : IEarHost
{
    private const int EarRequestsPerMinute = 14; // Without local speech: leaves room, within Groq's free 20 a minute, for lessons.
    private static readonly TimeSpan ReplyWindow = TimeSpan.FromSeconds(10);
    private static readonly string VoiceFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "RaiNexa", "voz");

    private readonly Speaker _speaker = new();
    private readonly Capsule _capsule = new();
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
    private bool _inCall;
    private string _earProblem = "";
    private AgentJob? _early;
    private ConfirmActionsForm? _confirm;
    private DateTime _replyUntil;
    private DateTime _hearingUntil;
    private DateTime _earAlive;

    public Capsule Capsule => _capsule;
    public bool IsListening => _ear is not null;
    public bool IsInCall => _inCall;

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
        ApplyListening();
    }

    /// <summary>Opens or closes the microphone to match the settings.</summary>
    private void ApplyListening()
    {
        _capsule.SetShown(_settings.ShowCapsule);
        var wanted = _settings.AlwaysListening && _settings.VoiceControlEnabled && _settings.HasCompletedSetup && _recorder.TestInputPcm is null;
        _ear?.Dispose();
        _ear = null;
        if (_settings.LocalVoice && _settings.HasCompletedSetup) _ = LoadEarsAsync();
        if (!wanted) _inCall = false;
        else if (CanHear) _ = OpenEarAsync();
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
            _capsule.Tell("Tô te ouvindo. É só falar: Rainexa…");
            if (_ear is null) ApplyListening();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Without a connection or disk space it tries again later; with a key it hears through Groq meanwhile.
            ErrorMessage = "Não consegui preparar o ouvido no PC: " + ex.Message;
            _capsule.Progress(-1);
            _capsule.Tell(ErrorMessage);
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
            if (_ear == ear && _earProblem != ex.Message) _capsule.Tell(ex.Message); // Said once, not at every retry.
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
            Say("Não consegui entender agora: " + ex.Message, false);
        }

        UpdateCapsule();
    }

    /// <summary>Opens or closes a call: while it is open, the name is not needed.</summary>
    public void SetCall(bool open)
    {
        if (open && _ear is null)
        {
            if (!CanHear)
            {
                _capsule.Tell("Ainda tô preparando o ouvido. Já já dá.");
                return;
            }

            _settings.AlwaysListening = true;
            _store.SaveSettings(_settings);
            ApplyListening();
        }

        _inCall = open;
        _capsule.Tell(open ? "Ligação aberta. Fala direto, sem chamar meu nome." : "Desliguei. Se precisar, me chama: Rainexa.");
        UpdateCapsule();
        StateChanged?.Invoke();
    }

    private void UpdateCapsule() => _capsule.Mood =
        _ear is null || _earProblem.Length != 0 ? CapsuleMood.Off
        : DateTime.UtcNow < _hearingUntil || _live.IsHearing ? CapsuleMood.Hearing
        : _talk.Current is not null ? CapsuleMood.Working
        : _inCall ? CapsuleMood.Call
        : _talk.Paused.Count != 0 ? CapsuleMood.Paused
        : CapsuleMood.Waiting;

    // MARK: What the ear needs from the app

    /// <summary>"computador" is too common a word to answer to with the microphone always open.</summary>
    string IEarHost.Names => string.Join(',', _settings.VoiceControlWakeWord.Split(',', StringSplitOptions.TrimEntries).Where(w => !w.Equals("computador", StringComparison.OrdinalIgnoreCase)));

    bool IEarHost.Local => _ears is not null;

    /// <summary>While a lesson plays on the speakers, its voice must not be taken for the user's.</summary>
    bool IEarHost.InCall => _inCall && _desktop is not { IsListeningToPc: true };

    /// <summary>The push-to-talk recording and the ear must not both answer.</summary>
    bool IEarHost.Busy => _isRecording || _isTranscribing;

    bool IEarHost.ActWhileSpeaking => _settings.ThinkWhileSpeaking;
    bool IEarHost.AllowRisky => _settings.AgentAutonomous;
    bool IEarHost.IsConfirming => _confirm is not null;

    /// <summary>Right after RaiNexa asks or answers, the user can reply without the name.</summary>
    bool IEarHost.ExpectsReply(Utterance utterance) =>
        (_confirm is not null || (_talk.Current is null && utterance.StartedAt < _replyUntil)) && utterance.StartedAt > _speaker.LastSpoke.AddMilliseconds(300);

    string IEarHost.SpokenDuring(Utterance utterance) => _speaker.LastSpoke > utterance.StartedAt.AddMilliseconds(-500) ? _speaker.LastText : "";

    Task<string?> IEarHost.TranscribeAsync(byte[] pcm) => HearAsync(pcm);

    async Task<bool> IEarHost.RunAsync(VoiceAction action)
    {
        _capsule.Tell(action.Describe(), brief: true);
        try { return await DesktopAgent.RunInstantAsync(action).ConfigureAwait(true); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; } // The agent tries by looking.
    }

    Task<bool> IEarHost.ReadyToActAsync(bool mayAsk)
    {
        if (!_settings.AgentModeChosen && mayAsk) ChooseAgentMode();
        return Task.FromResult(_settings.AgentModeChosen);
    }

    void IEarHost.Answer(bool yes)
    {
        if (_confirm is { } confirm) confirm.DialogResult = yes ? DialogResult.OK : DialogResult.Cancel;
    }

    void IEarHost.Say(string text, bool expectReply) => Say(text, expectReply);

    void IEarHost.StopSpeaking()
    {
        _speaker.Stop();
        _replyUntil = default;
    }

    void IEarHost.Caption(string text, bool final)
    {
        _hearingUntil = DateTime.UtcNow + TimeSpan.FromSeconds(final ? 0.4 : 1.5);
        _capsule.Tell("“" + text + "”", brief: true);
        UpdateCapsule();
    }

    void IEarHost.Call(bool open) => SetCall(open);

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

    private void Say(string text, bool expectReply)
    {
        LastTranscript = text;
        _capsule.Tell(text);
        if (!_settings.ShowCapsule) _overlay.ShowError(text, Capsule.ReadingTime(text));
        if (_settings.SpeakReplies) _speaker.Say(text);
        // Reading or hearing it takes a while; the window starts after that.
        _replyUntil = expectReply ? DateTime.UtcNow + ReplyWindow + Capsule.ReadingTime(text) : default;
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
        var mind = agent.Provider == AiProviders.Claude ? new ClaudeSession(claude, agent.Model) : null;
        _agentMind = mind;
        var system = ScreenAgent.SystemPrompt(_settings.VoiceControlPowerShellAllowed, _settings.AgentRules);
        if (_routers.Any(r => r.Model != router.Model)) DropRouters();
        if (router.Provider == AiProviders.Claude && _routers.Count == 0)
        {
            _routers.Push(new ClaudeSession(claude, router.Model, turnsPerProcess: 8));
            _routers.Push(new ClaudeSession(claude, router.Model, turnsPerProcess: 8));
        }

        foreach (var session in _routers) session.Warm(Conversation.RouterSystem);
        mind?.Warm(system);
    }

    private AiRoute AgentRoute() =>
        RouteFor(_settings.AgentProvider.Length != 0 ? _settings.AgentProvider : _settings.AiProvider, _settings.AgentModel, "sonnet", _settings.ContextModel, fallBack: false);

    private void DropRouters()
    {
        while (_routers.TryPop(out var session)) session.Dispose();
    }

    private async Task<string> ThinkAsync(string system, string user, CancellationToken ct)
    {
        var route = RouteFor(_settings.AiProvider, _settings.CliModel, "haiku", _settings.PostProcessingModel);
        if (route.Provider != AiProviders.Claude)
        {
            LlmTransport other = route.UsesTool ? CliLlm.Transport(route.Provider, route.Model) : LlmApiTransport.SendAsync;
            return await ScreenAgent.CompleteAsync(other, route.BaseUrl, route.ApiKey, route.Model, system, user, ct).ConfigureAwait(true);
        }

        // A guess that is dropped halfway leaves its process unusable, so there is a second one ready.
        if (!_routers.TryPop(out var session)) session = new ClaudeSession(CliLlm.Locate(AiProviders.Claude)!, route.Model, turnsPerProcess: 8);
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
        if (_talk?.Current is { } running) _talk.Drop(running);
        _ear?.Dispose();
        _ear = null;
        _speaker.Dispose();
        _agentMind?.Dispose();
        DropRouters();
        _ears?.Dispose();
        _capsule.Dispose();
        _pointer.Dispose();
    }
}
