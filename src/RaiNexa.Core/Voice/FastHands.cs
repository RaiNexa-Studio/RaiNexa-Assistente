namespace RaiNexa.Core.Voice;

/// <summary>The whole screen in shades of grey, in the same pixels the actions refer to.</summary>
public sealed class ScreenFrame(int width, int height, byte[] pixels)
{
    private byte[]? _small;

    public int Width => width;
    public int Height => height;
    public byte[] Pixels => pixels;

    /// <summary>Shrunk to compare the layout as a whole.</summary>
    public byte[] Small => _small ??= Shrink();

    private byte[] Shrink()
    {
        var small = new byte[ScreenWatch.Width * ScreenWatch.Height];
        for (var y = 0; y < ScreenWatch.Height; y++)
        {
            var (top, bottom) = Span(y, ScreenWatch.Height, height);
            for (var x = 0; x < ScreenWatch.Width; x++)
            {
                var (left, right) = Span(x, ScreenWatch.Width, width);
                var sum = 0;
                for (var v = top; v < bottom; v++)
                {
                    for (var u = left; u < right; u++) sum += pixels[(v * width) + u];
                }

                small[(y * ScreenWatch.Width) + x] = (byte)(sum / ((bottom - top) * (right - left)));
            }
        }

        return small;
    }

    private static (int From, int To) Span(int i, int parts, int size)
    {
        var from = Math.Min(size - 1, i * size / parts);
        return (from, Math.Max(from + 1, Math.Min(size, (i + 1) * size / parts)));
    }

    /// <summary>Not even a line of text changed. A few pixels are forgiven, for a blinking caret.</summary>
    public bool SameAs(ScreenFrame other)
    {
        if (other.Width != width || other.Height != height) return false;
        var different = 0;
        for (var i = 0; i < pixels.Length; i++)
        {
            if (Math.Abs(pixels[i] - other.Pixels[i]) > 24 && ++different > 30) return false;
        }

        return true;
    }
}

/// <summary>How a button looked when it was clicked, to find it again without asking the AI.</summary>
public sealed class ButtonLook
{
    private const int Noticeable = 40;
    private readonly byte[] _look;
    private readonly int _width;
    private readonly int _height;
    private readonly int _left;
    private readonly int _top;
    private readonly int _dx;
    private readonly int _dy;

    private ButtonLook(ScreenFrame frame, int x, int y, int width, int height)
    {
        (_width, _height) = (width, height);
        _left = Math.Clamp(x - (width / 2), 0, frame.Width - width);
        _top = Math.Clamp(y - (height / 2), 0, frame.Height - height);
        (_dx, _dy) = (x - _left, y - _top);
        _look = new byte[width * height];
        for (var row = 0; row < height; row++) Array.Copy(frame.Pixels, ((_top + row) * frame.Width) + _left, _look, row * width, width);
    }

    /// <returns>Null when there is nothing there to recognise it by.</returns>
    public static ButtonLook? At(ScreenFrame frame, int x, int y)
    {
        if (x < 0 || y < 0 || x >= frame.Width || y >= frame.Height) return null;
        // The smallest piece with something in it: more around it would bring in what changes from page to page.
        foreach (var (width, height) in new[] { (56, 26), (110, 44), (180, 80) })
        {
            if (width > frame.Width || height > frame.Height) return null;
            var look = new ButtonLook(frame, x, y, width, height);
            if (look.HasDetail()) return look;
        }

        return null;
    }

    private bool HasDetail()
    {
        var mean = _look.Average(p => (double)p);
        return Math.Sqrt(_look.Average(p => (p - mean) * (p - mean))) > 14;
    }

    /// <summary>Where to click now. Null when it is not there, or when more than one place looks like it.</summary>
    public (int X, int Y)? Find(ScreenFrame frame)
    {
        if (frame.Width < _width || frame.Height < _height) return null;
        // Usually it did not move, or only a little.
        for (var away = 0; away <= 6; away++)
        {
            for (var top = _top - away; top <= _top + away; top++)
            {
                for (var left = _left - away; left <= _left + away; left++)
                {
                    if (Math.Max(Math.Abs(top - _top), Math.Abs(left - _left)) == away && Matches(frame, left, top)) return (left + _dx, top + _dy);
                }
            }
        }

        (int Left, int Top)? found = null;
        for (var top = 0; top <= frame.Height - _height; top++)
        {
            for (var left = 0; left <= frame.Width - _width; left++)
            {
                if (!Matches(frame, left, top)) continue;
                if (found is not { } first) found = (left, top);
                else if (Math.Abs(first.Left - left) > 8 || Math.Abs(first.Top - top) > 8) return null;
            }
        }

        return found is { } only ? (only.Left + _dx, only.Top + _dy) : null;
    }

    private bool Matches(ScreenFrame frame, int left, int top)
    {
        if (left < 0 || top < 0 || left + _width > frame.Width || top + _height > frame.Height) return false;
        // A few spread points first: nearly every wrong place is dropped by them.
        var sum = 0;
        const int probes = 24;
        for (var i = 0; i < probes; i++)
        {
            var at = (i * 7919) % _look.Length;
            sum += Math.Abs(_look[at] - frame.Pixels[((top + (at / _width)) * frame.Width) + left + (at % _width)]);
            if (sum > probes * 22) return false;
        }

        sum = 0;
        var different = 0;
        for (var row = 0; row < _height; row++)
        {
            var from = ((top + row) * frame.Width) + left;
            for (var column = 0; column < _width; column++)
            {
                var gap = Math.Abs(_look[(row * _width) + column] - frame.Pixels[from + column]);
                sum += gap;
                if (gap > Noticeable) different++;
            }
        }

        return sum <= _look.Length * 12 && different <= _look.Length * 0.07;
    }
}

/// <summary>
/// Learns what the AI keeps repeating ("play, wait, next") by watching its actions, and says where each step is now.
/// Nothing here thinks: when a button is not found or the page looks different, the AI is the one to look.
/// </summary>
public sealed class FastHands
{
    private const int Remembered = 40;
    private const int LongestRound = 8;

    /// <param name="Pauses">Waits the AI made before this step.</param>
    public sealed record Step(string Id, VoiceAction Action, ButtonLook? Look, IReadOnlyList<VoiceAction> Pauses, ScreenFrame Before, string Say)
    {
        /// <summary>How much of the page may differ from the last time.</summary>
        public double Tolerance { get; init; } = 0.15;

        public override string ToString() => string.Concat(Pauses.Select(p => p.Describe() + ", ")) + Action.Describe() + (Say.Length != 0 ? $" ({Say})" : "");
    }

    private readonly List<Step> _steps = [];
    private readonly List<VoiceAction> _pauses = [];
    private IReadOnlyList<Step> _known = [];
    private int _names;

    /// <summary>One round of what is being repeated, starting with the step that comes next. Empty while there is none.</summary>
    public IReadOnlyList<Step> Round { get; private set; } = [];

    /// <param name="mayRepeat">False for a step that needs the user's confirmation.</param>
    public void Saw(VoiceAction action, ScreenFrame? before, bool worked, bool mayRepeat, string say = "")
    {
        if (!worked || action.Kind is VoiceActionKind.Show) return;
        if (action.Kind is VoiceActionKind.Wait or VoiceActionKind.WaitChange)
        {
            _pauses.Add(action);
            return;
        }

        // The step before this one changed nothing on screen, like a click on what was already open: it is not part of the round.
        if (before is not null && _steps.Count != 0 && _steps[^1].Before.SameAs(before))
        {
            _pauses.InsertRange(0, _steps[^1].Pauses);
            _steps.RemoveAt(_steps.Count - 1);
        }

        var pauses = _pauses.ToArray();
        _pauses.Clear();
        if (before is null || !mayRepeat || Recognise(action, before) is not { } known)
        {
            // Reading, listening, writing: each time is different, so the AI must do it.
            _steps.Clear();
            Round = [];
            return;
        }

        _steps.Add(new Step(known.Id, action, known.Look, pauses, before, say));
        if (_steps.Count > Remembered) _steps.RemoveAt(0);
        Round = Repeated();
        if (Round.Count != 0) _known = Round;
        else Round = PickUp(known.Id);
        // Whole pictures of the screen are kept only for the steps still being compared.
        for (var i = 0; i < _steps.Count - (LongestRound * 3); i++) _steps[i] = _steps[i] with { Before = Empty };
    }

    private static readonly ScreenFrame Empty = new(1, 1, new byte[1]);

    private (string Id, ButtonLook? Look)? Recognise(VoiceAction action, ScreenFrame before)
    {
        switch (action.Kind)
        {
            case VoiceActionKind.PressKeys:
            case VoiceActionKind.Click:
                return (action.Kind + ":" + action.Value.ToLowerInvariant(), null);
            case VoiceActionKind.Scroll:
                return ("Scroll:" + action.Value[(action.Value.LastIndexOf(',') + 1)..], null);
            case VoiceActionKind.ClickAt or VoiceActionKind.DoubleClickAt or VoiceActionKind.RightClickAt:
                if (VoiceControl.ParsePoint(action.Value) is not { } p) return null;
                var tried = new HashSet<string>();
                foreach (var old in Enumerable.Reverse(_steps).Concat(_known))
                {
                    // The same button only if looking for it alone would have led to this same place.
                    if (old.Look is null || old.Action.Kind != action.Kind || !tried.Add(old.Id)) continue;
                    if (old.Look.Find(before) is { } q && Math.Abs(q.X - p.X) <= 30 && Math.Abs(q.Y - p.Y) <= 14) return (old.Id, old.Look);
                }

                return ButtonLook.At(before, p.X, p.Y) is { } look ? ($"{action.Kind}#{++_names}", look) : null;
            default:
                return null;
        }
    }

    /// <summary>The shortest round done twice in a row; a single step has to be done three times.</summary>
    private IReadOnlyList<Step> Repeated()
    {
        for (var length = 1; length <= LongestRound; length++)
        {
            var times = length == 1 ? 3 : 2;
            if (_steps.Count < length * times) return [];
            var last = _steps[^length..];
            var before = _steps[^(length * 2)..^length];
            var same = true;
            for (var i = 0; i < length && same; i++)
            {
                same = last[i].Id == before[i].Id && (times == 2 || _steps[^3].Id == last[i].Id);
            }

            if (!same) continue;
            return [.. last.Select((step, i) => step with
            {
                Pauses = Seconds(before[i].Pauses) > Seconds(step.Pauses) ? before[i].Pauses : step.Pauses,
                Say = step.Say.Length != 0 ? step.Say : before[i].Say,
                Tolerance = Math.Clamp(ScreenWatch.Difference(before[i].Before.Small, step.Before.Small) * 2, 0.15, 0.6),
            })];
        }

        return [];
    }

    /// <summary>After something out of the ordinary, a step of the round it already knows puts it back on track.</summary>
    private IReadOnlyList<Step> PickUp(string id)
    {
        for (var i = 0; i < _known.Count; i++)
        {
            if (_known[i].Id == id) return [.. _known.Skip(i + 1), .. _known.Take(i + 1)];
        }

        return [];
    }

    private static double Seconds(IReadOnlyList<VoiceAction> pauses) =>
        pauses.Sum(p => double.Parse(p.Value, System.Globalization.CultureInfo.InvariantCulture) / (p.Kind == VoiceActionKind.Wait ? 1000 : 1));

    /// <summary>The action for this step on the screen as it is now, or null when it does not look like it did.</summary>
    public static VoiceAction? Place(Step step, ScreenFrame now)
    {
        if (now.Width != step.Before.Width || now.Height != step.Before.Height) return null;
        if (ScreenWatch.Difference(step.Before.Small, now.Small) > step.Tolerance) return null;
        if (step.Look is null) return step.Action;
        return step.Look.Find(now) is { } at ? step.Action with { Value = $"{at.X},{at.Y}" } : null;
    }
}
