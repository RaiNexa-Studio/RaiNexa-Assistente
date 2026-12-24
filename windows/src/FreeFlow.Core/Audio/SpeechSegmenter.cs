namespace FreeFlow.Core.Audio;

/// <summary>One stretch of speech picked out of the open microphone.</summary>
public sealed class Utterance(DateTime startedAt)
{
    public DateTime StartedAt { get; } = startedAt;

    /// <summary>True when <see cref="SpeechSegmenter.HeadReady"/> was raised for it.</summary>
    public bool HasHead { get; internal set; }
}

/// <summary>
/// Cuts a continuous 16 kHz PCM16 stream into utterances on this PC, so silence is never sent anywhere.
/// The first two seconds are reported early: whoever listens can check for the name and drop the rest.
/// </summary>
public sealed class SpeechSegmenter
{
    private const int FrameBytes = 1600; // 50 ms
    private const int PreRollFrames = 8;
    private const int EndSilenceFrames = 17;
    private const int HeadFrames = 46;
    private const int MaxFrames = 45 * 20;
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

    public event Action<Utterance, byte[]>? HeadReady;
    public event Action<Utterance, byte[]>? Ended;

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
            if (_voiced >= MinVoicedFrames) Ended?.Invoke(finished, _audio.ToArray());
        }
        else if (_frames == HeadFrames)
        {
            _current.HasHead = true;
            HeadReady?.Invoke(_current, _audio.ToArray());
        }
    }
}
