namespace FreeFlow.Windows.Platform;

/// <summary>Says short replies with the voices built into Windows. UI thread only.</summary>
internal sealed class Speaker : IDisposable
{
    private const int SpeakAsync = 1, PurgeFirst = 2, NotXml = 16;
    private const int MaxLength = 400;
    private readonly dynamic? _voice;
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 100 };

    public Speaker()
    {
        try
        {
            if (Type.GetTypeFromProgID("SAPI.SpVoice") is not { } type) return;
            _voice = Activator.CreateInstance(type);
            foreach (var language in new[] { "Language=416", "Language=816" }) // Brazil, then Portugal
            {
                var voices = _voice!.GetVoices(language, "");
                if (voices.Count == 0) continue;
                _voice.Voice = voices.Item(0);
                break;
            }

            _voice!.Rate = 2;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) // A broken voice must never stop the app.
        {
            _voice = null; // No voice installed: replies are only shown.
        }

        _watch.Tick += (_, _) =>
        {
            if (IsSpeaking) LastSpoke = DateTime.UtcNow;
            else _watch.Stop();
        };
    }

    public string LastText { get; private set; } = "";

    /// <summary>When its own voice was last on the speakers, so the microphone does not take it for the user.</summary>
    public DateTime LastSpoke { get; private set; }

    public bool IsSpeaking
    {
        get
        {
            try { return _voice is not null && (int)_voice.Status.RunningState == 2; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
        }
    }

    public void Say(string text)
    {
        if (_voice is null || text.Length == 0) return;
        if (text.Length > MaxLength)
        {
            var end = text.LastIndexOfAny(['.', '!', '?'], MaxLength);
            text = end > 0 ? text[..(end + 1)] : text[..MaxLength];
        }

        LastSpoke = DateTime.UtcNow;
        LastText = text;
        try { _voice.Speak(text, SpeakAsync | PurgeFirst | NotXml); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return; }
        _watch.Start();
    }

    public void Stop()
    {
        try { if (IsSpeaking) _voice!.Speak("", SpeakAsync | PurgeFirst); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    public void Dispose()
    {
        Stop();
        _watch.Dispose();
    }
}
