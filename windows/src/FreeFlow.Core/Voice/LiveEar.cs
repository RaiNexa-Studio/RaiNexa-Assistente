using FreeFlow.Core.Audio;

namespace FreeFlow.Core.Voice;

/// <summary>The app around the ear: microphone rules, voice, and the hands for instant orders.</summary>
public interface IEarHost
{
    /// <summary>Comma-separated names it answers to.</summary>
    string Names { get; }

    /// <summary>Speech is understood on this PC, so it can be read as often as needed.</summary>
    bool Local { get; }

    /// <summary>Something else is using the microphone.</summary>
    bool Busy { get; }

    bool ActWhileSpeaking { get; }
    bool AllowRisky { get; }
    bool IsConfirming { get; }

    /// <summary>What RaiNexa was saying on the speakers during the utterance, or "".</summary>
    string SpokenDuring(Utterance utterance);

    Task<string?> TranscribeAsync(byte[] pcm);
    Task<bool> RunAsync(VoiceAction action);
    void Answer(bool yes);
    void Say(string text);
    void StopSpeaking();
    void Caption(string text, bool final);
}

/// <summary>
/// Follows everything said near the microphone, but acts only on what comes after its name. Then it understands
/// speech while it is still going on: complete orders are carried out at once, and the rest goes to the agent
/// before the sentence ends. Use from one thread.
/// </summary>
public sealed class LiveEar(Conversation talk, IEarHost host)
{
    private const int BytesPerSecond = 32000;

    /// <summary>Talk that is not for it is dropped after this much; the last bit is kept, in case the name has just begun.</summary>
    private const int LongestAside = 6 * BytesPerSecond, KeptTail = 3 * BytesPerSecond / 2;

    /// <summary>After only its name, the order may come after a breath.</summary>
    private static readonly TimeSpan AfterCalled = TimeSpan.FromSeconds(6);

    private DateTime _calledUntil;
    private readonly Dictionary<Utterance, Hearing> _hearing = [];

    private sealed class Hearing(bool allowRisky)
    {
        public readonly LiveCommand Live = new(allowRisky);
        public Task Work = Task.CompletedTask;
        public SpeechSoFar? Pending;
        public bool Working, Over, Dismissed, Mine, OnlyName, Stop, Stopped;
        public string Command = "";
        public string Text = "";
        public string Obeyed = "";
        public int TextVoiced = -1;
        public int From;
        public int LastFrames;
        public AgentJob? Early;
    }

    /// <summary>For a caption: true while someone is speaking to RaiNexa.</summary>
    public bool IsHearing => _hearing.Values.Any(h => h.Mine);

    public void Forget() => _hearing.Clear();

    public void Growing(Utterance utterance, SpeechSoFar speech)
    {
        if (!_hearing.TryGetValue(utterance, out var h)) _hearing[utterance] = h = new Hearing(host.AllowRisky);
        // Over the internet only one look is affordable: the first two seconds, to find the name.
        if (h.Over || h.Dismissed || host.Busy || (!host.Local && (h.Mine || speech.Frames < SpeechSegmenter.HeadFrames))) return;
        // A long talk with someone else is only checked now and then.
        if (!h.Mine && !speech.Pause && speech.Pcm.Length - h.From > 3 * BytesPerSecond && speech.Frames - h.LastFrames < 14) return;
        // A pause is worth more than the latest half word.
        if (h.Pending is not { Pause: true } || speech.Pause) h.Pending = speech;
        if (!h.Working) h.Work = CatchUpAsync(utterance, h);
    }

    private async Task CatchUpAsync(Utterance utterance, Hearing h)
    {
        h.Working = true;
        try
        {
            while (h.Pending is { } speech && !h.Over && !h.Dismissed)
            {
                h.Pending = null;
                await PartAsync(utterance, h, speech).ConfigureAwait(true);
            }
        }
        finally
        {
            h.Working = false;
        }
    }

    private async Task PartAsync(Utterance utterance, Hearing h, SpeechSoFar speech)
    {
        h.LastFrames = speech.Frames;
        if (await host.TranscribeAsync(speech.Pcm[h.From..]).ConfigureAwait(true) is not { Length: > 0 } heard) return;
        if (speech.Pause) (h.Text, h.TextVoiced) = (heard, speech.Voiced);
        Address(utterance, h, heard);
        if (!h.Mine)
        {
            h.Dismissed = !host.Local;
            // A short piece is kept whole: cut in the middle of a word, it is understood much worse.
            if (speech.Pcm.Length - h.From > (speech.Pause ? LongestAside / 2 : LongestAside)) h.From = Math.Max(h.From, speech.Pcm.Length - KeptTail) & ~1;
            return;
        }

        StopIfAsked(h);
        if (h.OnlyName || h.Command.Length == 0 || host.IsConfirming) return;
        host.Caption(h.Command, false);
        if (Conversation.IsControl(h.Command))
        {
            if (!speech.Pause || h.Obeyed.Length != 0) return;
            h.Obeyed = Conversation.Plain(h.Command);
            await talk.HearAsync(h.Command).ConfigureAwait(true);
            return;
        }

        await ActAsync(h, speech.Pause, final: false).ConfigureAwait(true);
    }

    /// <summary>Works out whether the words are for RaiNexa, and which ones.</summary>
    private void Address(Utterance utterance, Hearing h, string heard)
    {
        var said = host.SpokenDuring(utterance);
        var text = said.Length == 0 ? heard : WithoutEcho(heard, said);
        h.Mine = h.OnlyName = h.Stop = false;
        h.Command = "";
        if (text.Length == 0 || IsHesitation(text)) return;
        if (Addressing.Find(text, host.Names, host.Local) is { } command)
        {
            h.Mine = true;
            h.OnlyName = command.Length == 0;
            h.Command = command;
        }
        else if (utterance.StartedAt < _calledUntil)
        {
            h.Mine = true;
            h.Command = text.Trim();
        }

        // "Para" is so short that it is often misheard, even as "paga". A lone "pa…" right after the name is always a stop.
        if (h.Mine && !h.OnlyName && IsStop(h.Command)) h.Command = "para";
        else if (!h.Mine && host.Local && talk.Current is not null && Addressing.LooselyNamed(text) is { } misheard && IsStop(misheard)) (h.Mine, h.Command) = (true, "para");

        // "…a resposta de cada questão. Rainexa, para.": the stop is said in the same breath as another order.
        if (h.Mine && BeforeStop(h.Command) is { } before)
        {
            h.Command = before;
            h.Stop = true;
        }

        // The user talks over RaiNexa: it gives way, like a person on the phone.
        if (h.Mine) host.StopSpeaking();
    }

    private void StopIfAsked(Hearing h)
    {
        if (!h.Stop || h.Stopped) return;
        h.Stopped = true;
        talk.Pause(Conversation.PausedNote);
    }

    private static bool IsStop(string command) => Conversation.IsPause(command)
        || (!command.Contains(' ', StringComparison.Ordinal) && VoiceControl.Fold(command).Trim('.', '!', ',') is { Length: >= 2 and <= 5 } word
            && (word.StartsWith("pa", StringComparison.Ordinal) || word is "but" or "part"));

    /// <returns>What came before a closing "Rainexa, para", or null when there is none.</returns>
    private string? BeforeStop(string command)
    {
        var words = command.Split(' ');
        for (var i = Math.Max(1, words.Length - 5); i < words.Length - 1; i++)
        {
            var end = string.Join(' ', words[i..]);
            var order = Addressing.AtStart(end, host.Names, host.Local) ?? (host.Local ? Addressing.LooselyNamed(end) : null);
            if (order is { Length: > 0 } && IsStop(order)) return string.Join(' ', words[..i]);
        }

        return null;
    }

    private async Task ActAsync(Hearing h, bool settled, bool final)
    {
        h.Live.Hear(h.Command, settled);
        if (h.Early is null && talk.Current is null && (final || host.ActWhileSpeaking))
        {
            while (h.Live.Next() is { } actions)
            {
                var ok = true;
                foreach (var action in actions) ok = ok && await host.RunAsync(action).ConfigureAwait(true);
                if (ok) h.Live.Succeeded();
                else h.Live.Failed();
            }
        }

        if (final || !host.ActWhileSpeaking || h.Over) return;
        if (h.Early is not null)
        {
            h.Early.Task.Update(h.Live.Rest, speaking: true, h.Live.Finished);
        }
        else if (talk.IsIdle && h.Live.NeedsAi)
        {
            h.Early = talk.StartEarly(h.Live.Rest, h.Live.Done);
        }

        if (settled && h.Early is null && h.Live.Rest.Length != 0) talk.Prepare(h.Live.Rest);
    }

    public async Task EndedAsync(Utterance utterance, SpeechSoFar speech)
    {
        if (!_hearing.Remove(utterance, out var h)) h = new Hearing(host.AllowRisky);
        h.Pending = null;
        try
        {
            await h.Work.ConfigureAwait(true);
            h.Over = true;
            if (h.Dismissed || host.Busy) return;
            var heard = h.TextVoiced == speech.Voiced ? h.Text : await host.TranscribeAsync(speech.Pcm[h.From..]).ConfigureAwait(true);
            if (string.IsNullOrEmpty(heard)) return;
            Address(utterance, h, heard);
            if (!h.Mine) return;
            _calledUntil = default;
            StopIfAsked(h);
            if (h.Stopped && h.Early is not null) return;
            if (host.IsConfirming)
            {
                if (Conversation.YesOrNo(h.Command) is { } yes) host.Answer(yes);
                return;
            }

            if (h.OnlyName)
            {
                _calledUntil = DateTime.UtcNow + AfterCalled;
                host.Say("Oi?");
                return;
            }

            var plain = Conversation.Plain(h.Command);
            host.Caption(h.Command, true);
            if (h.Obeyed.Length != 0 && h.Obeyed == plain) return;
            if (!Conversation.IsControl(h.Command)) await ActAsync(h, settled: true, final: true).ConfigureAwait(true);
            else h.Live.Hear(h.Command, true);
            if (h.Live.Rest.Length == 0) return;
            var early = h.Early;
            h.Early = null;
            await talk.HearAsync(h.Live.Rest, early, h.Live.Done).ConfigureAwait(true);
        }
        finally
        {
            if (h.Early is not null) talk.Drop(h.Early);
        }
    }

    private static bool IsHesitation(string text) => VoiceControl.Fold(text).Trim(' ', '.', ',', '!', '?', '…') is "" or "hum" or "hm" or "hmm" or "ah" or "eh" or "e" or "a" or "o" or "uh" or "um";

    /// <summary>
    /// Removes RaiNexa's own voice, picked up from the speakers, from the start of what was heard.
    /// What is left is the user talking over it.
    /// </summary>
    public static string WithoutEcho(string heard, string said)
    {
        var own = Words(said);
        var words = heard.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var echo = 0;
        var strangers = 0;
        for (var i = 0; i < words.Length && strangers < 2; i++)
        {
            // Recognition is never exact, so one odd word between known ones is still the echo.
            if (Words(words[i]).All(own.Contains))
            {
                echo = i + 1;
                strangers = 0;
            }
            else
            {
                strangers++;
            }
        }

        var rest = words[echo..];
        return rest.Length == 1 && echo > 2 && rest[0].Length < 4 ? "" : string.Join(' ', rest);
    }

    private static HashSet<string> Words(string text) =>
        [.. VoiceControl.Fold(new string(text.Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())).Split(' ', StringSplitOptions.RemoveEmptyEntries)];
}

/// <summary>
/// Tells whether someone is talking to RaiNexa, and not about it or to somebody else in the room.
/// The recognizer writes the invented name in many ways: "Hainexa", "A Nexa", "Anexa", "Nets". Tuned on recordings; see the tests.
/// </summary>
public static partial class Addressing
{
    [System.Text.RegularExpressions.GeneratedRegex(@"^(?:r|h|k|c|t|j|er)?(?:a|e|i|ai|ei|ara|era|erra)?n{1,2}[ei](?:x|xs|cs|ks|ts|tz|sh|tsh)(?:a|an|ia|on|e)?$|^(?!con|desco|ane)[a-z]{0,4}nexa$")]
    private static partial System.Text.RegularExpressions.Regex Close();

    private static readonly HashSet<string> Words = ["anexa", "anexe", "nexo", "anexo", "next", "anexos"];

    /// <summary>Real words and names it is misheard as. Never enough on their own: a Vanessa may live in the house.</summary>
    private static readonly HashSet<string> Similar = ["anexa", "nessa", "anessa", "neta", "neto", "netson", "nelson", "nice", "mexa", "niza", "next", "rainetson", "nesta", "nesse"];
    private static readonly HashSet<string> Greetings = ["oi", "ei", "hi", "hey", "ola", "ok", "eai", "e", "a", "o", "er", "era", "erra", "errar", "rai", "kai", "cai", "hai", "ai", "ah", "ta", "ren"];
    private static readonly HashSet<string> Articles = ["a", "o", "da", "na", "pra", "para", "pela", "com", "essa", "esta", "minha", "nossa", "uma", "de", "e", "ou", "que", "chama", "chamada"];
    private static readonly HashSet<string> Statements = ["é", "foi", "era", "fez", "ficou", "tava", "estava", "será", "seria"];

    /// <summary>Looks for the name anywhere in what was heard.</summary>
    /// <param name="loose">Accept the spellings of the recognizer on this PC.</param>
    /// <returns>What was asked ("" for only the name), or null when it is not for RaiNexa.</returns>
    public static string? Find(string text, string names, bool loose)
    {
        var words = Split(text);
        for (var i = 0; i < words.Length; i++)
        {
            var newSentence = i == 0 || words[i - 1][^1] is ',' or '.' or '!' or '?' or '…' or ':';
            if (!newSentence && (Articles.Contains(Bare(words[i - 1])) || Bare(words[i]) is not ['r' or 'h' or 'k', 'a' or 'e' or 'i', ..])) continue;
            if (AtStart(string.Join(' ', words[i..]), names, loose) is not { } asked) continue;
            if (newSentence || InstantCommands.IsOrder(asked) || Conversation.IsControl(asked)) return asked;
        }

        return null;
    }

    /// <summary>What follows the name when the text begins with it, perhaps after a greeting.</summary>
    public static string? AtStart(string text, string names, bool loose)
    {
        var words = Split(text);
        if (words.Length == 0) return null;
        // "A Rainexa abre programas" talks about it; "A Nexa abre…" is how "Rainexa, abre…" is often written.
        if (words.Length > 1 && Bare(words[0]) is "a" or "o" or "e" && char.IsLetter(words[0][^1])
            && Bare(words[1]) is ['r', ..] and var name && (VoiceControl.IsOnlyName(words[1], names) || Close().IsMatch(name))) return null;
        var asked = VoiceControl.IsOnlyName(text, names) ? "" : VoiceControl.ExtractCommand(text, names);
        if (asked is null && loose) asked = After(words);
        if (asked is { Length: > 0 } && Statements.Contains(asked.Split(' ')[0].ToLowerInvariant()) && !text[..^asked.Length].Contains(',', StringComparison.Ordinal)) return null;
        return asked;
    }

    /// <summary>For stopping only, where a false alarm costs little: also counts everyday words that sound like the name.</summary>
    public static string? LooselyNamed(string text)
    {
        var words = Split(text);
        var at = words.Length > 1 && Greetings.Contains(Bare(words[0])) ? 1 : 0;
        return at < words.Length - 1 && Similar.Contains(Bare(words[at])) ? Rest(words, at) : null;
    }

    private static string? After(string[] words)
    {
        var skipped = 0;
        while (skipped < Math.Min(2, words.Length - 1) && Greetings.Contains(Bare(words[skipped]))) skipped++;
        for (var i = skipped; i >= 0; i--)
        {
            var word = Bare(words[i]);
            var rest = Rest(words, i);
            if (Close().IsMatch(word) && !Words.Contains(word)) return rest;
            // "Anexa, abre o Word" is the name; "Anexa esse arquivo" is not.
            if (word == "anexa" && rest.Length != 0 && (words[i][^1] is ',' or '.' or '!' || InstantCommands.IsOrder(rest) || Conversation.IsControl(rest))) return rest;
        }

        return null;
    }

    private static string Rest(string[] words, int name) => string.Join(' ', words[(name + 1)..]).TrimStart(',', '.', '!', '?', ' ').Trim();

    private static string[] Split(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Bare(string word) => new(VoiceControl.Fold(word).Where(char.IsLetterOrDigit).ToArray());
}
