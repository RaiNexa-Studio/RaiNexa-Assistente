namespace FreeFlow.Core.Audio;

/// <summary>One stretch of speech picked out of the open microphone.</summary>
public sealed class Utterance(DateTime startedAt)
{
    public DateTime StartedAt { get; } = startedAt;
}

/// <param name="Voiced">Frames with speech in them: equal numbers mean nothing was said in between.</param>
/// <param name="Pause">The speaker has just gone quiet, perhaps only to breathe.</param>
public sealed record SpeechSoFar(byte[] Pcm, int Frames, int Voiced, bool Pause);

/// <summary>
/// Cuts a continuous 16 kHz PCM16 stream into utterances on this PC, so silence is never sent anywhere.
/// Speech is also reported while it grows, about four times a second, so it can be acted on before it ends.
/// </summary>
public sealed class SpeechSegmenter
{
    private const int FrameBytes = 1600; // 50 ms
    private const int PreRollFrames = 8;
    private const int EndSilenceFrames = 17;
    private const int PauseFrames = 6;
    private const int FirstReportFrames = 12;
    private const int ReportEvery = 5;
    private const int MaxFrames = 120 * 20;
    private const int MinVoicedFrames = 5;
    private const int HistoryFrames = 160;
    private const float QuietestThreshold = 0.008f;

    private readonly Queue<byte[]> _preRoll = new();
    private readonly Queue<float> _levels = new();
    private readonly List<byte> _pending = [];
    private MemoryStream _audio = new();
    private Utterance? _current;
    private float _threshold = QuietestThreshold;
    private int _frames;
    private int _voiced;
    private int _silent;
    private int _loudInARow;

    /// <summary>Frames in two seconds and a bit: enough to have heard a name at the start.</summary>
    public const int HeadFrames = 46;

    public event Action<Utterance, SpeechSoFar>? Growing;
    public event Action<Utterance, SpeechSoFar>? Ended;

    public void Feed(byte[] pcm)
    {
        _pending.AddRange(pcm);
        var offset = 0;
        for (; _pending.Count - offset >= FrameBytes; offset += FrameBytes) Frame(_pending.GetRange(offset, FrameBytes).ToArray());
        _pending.RemoveRange(0, offset);
    }

    private void Frame(byte[] frame)
    {
        var level = WavEncoder.Rms(frame);
        _levels.Enqueue(level);
        if (_levels.Count > HistoryFrames) _levels.Dequeue();
        if (_current is null)
        {
            // Follows the room: a fan or a lesson on the speakers raises the bar the user's voice has to pass.
            _threshold = Math.Max(QuietestThreshold, _levels.Order().ElementAt(_levels.Count / 5) * 2.8f);
            _preRoll.Enqueue(frame);
            if (_preRoll.Count > PreRollFrames) _preRoll.Dequeue();
            _loudInARow = level > _threshold ? _loudInARow + 1 : 0;
            if (_loudInARow < 3) return;
            _current = new Utterance(DateTime.UtcNow);
            _audio = new MemoryStream();
            foreach (var earlier in _preRoll) _audio.Write(earlier);
            _preRoll.Clear();
            _frames = _voiced = _loudInARow;
            _silent = _loudInARow = 0;
            return;
        }

        _audio.Write(frame);
        _frames++;
        if (level > _threshold * 0.7f)
        {
            _voiced++;
            _silent = 0;
        }
        else
        {
            _silent++;
        }

        if (_silent >= EndSilenceFrames || _frames >= MaxFrames)
        {
            var finished = _current;
            _current = null;
            if (_voiced >= MinVoicedFrames) Ended?.Invoke(finished, SoFar(true));
        }
        else if (_voiced >= MinVoicedFrames && (_silent == PauseFrames || (_silent == 0 && _frames >= FirstReportFrames && _frames % ReportEvery == 0)))
        {
            Growing?.Invoke(_current, SoFar(_silent != 0));
        }
    }

    private SpeechSoFar SoFar(bool pause) => new(_audio.ToArray(), _frames, _voiced, pause);
}
