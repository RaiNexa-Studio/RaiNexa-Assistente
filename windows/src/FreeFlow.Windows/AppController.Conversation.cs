using FreeFlow.Core.Audio;
using FreeFlow.Core.Services;
using FreeFlow.Core.Voice;
using FreeFlow.Windows.Platform;
using FreeFlow.Windows.UI;

namespace FreeFlow.Windows;

/// <summary>Conversation mode: an open microphone that answers to its name while tasks run.</summary>
internal sealed partial class AppController
{
    private const int EarRequestsPerMinute = 14; // Leaves room, within Groq's free 20 a minute, for lessons and dictation.
    private static readonly TimeSpan ReplyWindow = TimeSpan.FromSeconds(12);

    private readonly Speaker _speaker = new();
    private readonly Queue<DateTime> _earRequests = new();
    private readonly Dictionary<Utterance, Task<EarHead>> _heads = [];
    private readonly SynchronizationContext _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
    private AudioRecorder? _ear;
    private Conversation _talk = null!;
    private AgentJob? _early;
    private ConfirmActionsForm? _confirm;
    private DateTime _replyUntil;
    private DateTime _earAlive;

    /// <param name="Mine">The user is talking to RaiNexa.</param>
    private sealed record EarHead(bool Mine, AgentJob? Early);

    public bool IsListening => _ear is not null;

    private void StartConversation()
    {
        _talk = new Conversation(RunJobAsync, ThinkAsync, Say);
        _talk.Changed += UpdateEscapeFlag;
        ApplyListening();
    }

    /// <summary>Opens or closes the microphone to match the settings.</summary>
    private void ApplyListening()
    {
        var wanted = _settings.AlwaysListening && _settings.VoiceControlEnabled && _settings.HasCompletedSetup && HasApiKey && _recorder.TestInputPcm is null;
        _ear?.Dispose();
        _ear = null;
        if (wanted) _ = OpenEarAsync();
    }

    private async Task OpenEarAsync()
    {
        var segmenter = new SpeechSegmenter();
        var ear = new AudioRecorder { KeepsRecording = false };
        segmenter.HeadReady += (u, pcm) => _ui.Post(_ => { if (_ear == ear) _heads[u] = HeadAsync(u, pcm); }, null);
        segmenter.Ended += (u, pcm) => _ui.Post(_ => { if (_ear == ear) _ = UtteranceAsync(u, pcm); }, null);
        ear.SamplesAvailable += pcm =>
        {
            _earAlive = DateTime.UtcNow;
            segmenter.Feed(pcm);
        };
        _ear = ear;
        _earAlive = DateTime.UtcNow;
        _heads.Clear();
        try
        {
            await ear.StartAsync(_settings.SelectedMicrophoneId).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The check in the routine timer tries again, for example after a headset is plugged in.
            ErrorMessage = ex.Message;
        }

        StateChanged?.Invoke();
    }

    /// <summary>Reopens a microphone that stopped sending sound (unplugged, or the PC slept).</summary>
    private void CheckEar()
    {
        if (_ear is not null && DateTime.UtcNow - _earAlive > TimeSpan.FromSeconds(15)) ApplyListening();
    }

    /// <summary>
    /// Checks the first two seconds of a long sentence. Without the name, the rest never leaves this PC;
    /// with it, the work starts before the user finishes.
    /// </summary>
    private async Task<EarHead> HeadAsync(Utterance utterance, byte[] pcm)
    {
        if (!MayListen(utterance)) return new EarHead(false, null);
        if (ExpectsReply(utterance)) return new EarHead(true, null);
        var heard = await EarTranscribeAsync(pcm).ConfigureAwait(true);
        if (heard is null) return new EarHead(false, null);
        if (VoiceControl.ExtractCommand(heard, EarNames) is not { } command) return new EarHead(VoiceControl.IsOnlyName(heard, EarNames), null);
        _speaker.Stop();
        var early = _settings is { ThinkWhileSpeaking: true, AgentModeChosen: true } && command.Contains(' ', StringComparison.Ordinal) ? _talk.StartEarly(command) : null;
        return new EarHead(true, early);
    }

    private async Task UtteranceAsync(Utterance utterance, byte[] pcm)
    {
        AgentJob? early = null;
        try
        {
            if (_heads.Remove(utterance, out var pending))
            {
                var head = await pending.ConfigureAwait(true);
                early = head.Early;
                if (!head.Mine) return;
            }
            else if (!MayListen(utterance))
            {
                return;
            }

            var answering = ExpectsReply(utterance);
            var heard = await EarTranscribeAsync(pcm).ConfigureAwait(true);
            if (heard is null) return;
            var called = VoiceControl.ExtractCommand(heard, EarNames);
            if (_confirm is { } confirm)
            {
                if (Conversation.YesOrNo(called ?? heard) is { } answer) confirm.DialogResult = answer ? DialogResult.OK : DialogResult.Cancel;
                return;
            }

            if (called is null && VoiceControl.IsOnlyName(heard, EarNames))
            {
                Say("Oi?", true);
                return;
            }

            var command = called ?? (answering ? heard.Trim() : "");
            if (command.Length == 0) return;
            _speaker.Stop();
            _replyUntil = default;
            if (!_settings.AgentModeChosen) ChooseAgentMode();
            var started = early;
            early = null;
            await _talk.HearAsync(command, started, named: called is not null).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Say("Não consegui entender agora: " + ex.Message, false);
        }
        finally
        {
            if (early is not null) _talk.Drop(early);
        }
    }

    /// <summary>"computador" is too common a word to answer to with the microphone always open.</summary>
    private string EarNames => string.Join(',', _settings.VoiceControlWakeWord.Split(',', StringSplitOptions.TrimEntries).Where(w => !w.Equals("computador", StringComparison.OrdinalIgnoreCase)));

    /// <summary>The push-to-talk recording and the ear must not both answer.</summary>
    private bool MayListen(Utterance utterance) => !_isRecording && !_isTranscribing;

    /// <summary>Right after RaiNexa speaks, the user can answer without the name; its own voice does not count.</summary>
    private bool ExpectsReply(Utterance utterance) =>
        (_confirm is not null || (_talk.Current is null && utterance.StartedAt < _replyUntil)) && utterance.StartedAt > _speaker.LastSpoke.AddMilliseconds(300);

    private async Task<string?> EarTranscribeAsync(byte[] pcm)
    {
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

    private void Say(string text, bool expectReply)
    {
        LastTranscript = text;
        _overlay.ShowError(text, TimeSpan.FromSeconds(5));
        if (_settings.SpeakReplies) _speaker.Say(text);
        // Speech runs at about 15 characters a second; the window starts when it ends.
        _replyUntil = expectReply ? DateTime.UtcNow + ReplyWindow + TimeSpan.FromSeconds(_settings.SpeakReplies ? Math.Min(text.Length, 400) / 15.0 : 0) : default;
    }

    private async Task<string> ThinkAsync(string system, string user, CancellationToken ct)
    {
        var route = RouteFor(_settings.AiProvider, _settings.CliModel, "haiku", _settings.PostProcessingModel);
        LlmTransport transport = route.UsesTool ? CliLlm.Transport(route.Provider, route.Model) : LlmApiTransport.SendAsync;
        return await ScreenAgent.CompleteAsync(transport, route.BaseUrl, route.ApiKey, route.Model, system, user, ct).ConfigureAwait(true);
    }
}
