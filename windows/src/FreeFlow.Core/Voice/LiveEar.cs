using FreeFlow.Core.Audio;

namespace FreeFlow.Core.Voice;

/// <summary>The app around the ear: microphone rules, voice, and the hands for instant orders.</summary>
public interface IEarHost
{
    /// <summary>Comma-separated names it answers to.</summary>
    string Names { get; }

    /// <summary>Speech is understood on this PC, so it can be read as often as needed.</summary>
    bool Local { get; }

    /// <summary>A call is open: everything said is for RaiNexa, without the name.</summary>
    bool InCall { get; }

    /// <summary>Something else is using the microphone.</summary>
    bool Busy { get; }

    bool ActWhileSpeaking { get; }
    bool AllowRisky { get; }
    bool IsConfirming { get; }

    /// <summary>RaiNexa has just asked something, so the answer does not need the name.</summary>
    bool ExpectsReply(Utterance utterance);

    /// <summary>What RaiNexa was saying on the speakers during the utterance, or "".</summary>
    string SpokenDuring(Utterance utterance);

    Task<string?> TranscribeAsync(byte[] pcm);
    Task<bool> RunAsync(VoiceAction action);
    Task<bool> ReadyToActAsync(bool mayAsk);
    void Answer(bool yes);
    void Say(string text, bool expectReply);
    void StopSpeaking();
    void Caption(string text, bool final);
    void Call(bool open);
}

/// <summary>
/// Understands speech while it is still going on: stops talking when the user talks, carries out complete orders
/// at once, and gives the rest to the agent before the sentence ends. Use from one thread.
/// </summary>
public sealed class LiveEar(Conversation talk, IEarHost host)
{
    private const int WordsWithoutName = 8;
    private static readonly string[] CallWords =
        ["me liga", "liga pra mim", "liga para mim", "inicia a ligacao", "iniciar ligacao", "comeca a ligacao", "abre a ligacao", "modo ligacao", "vamos conversar", "faz uma ligacao"];

    private static readonly string[] HangUpWords =
        ["desliga", "pode desligar", "desliga a ligacao", "encerra a ligacao", "encerra", "fim da ligacao", "tchau", "tchau tchau", "tchau nexa", "tchau rainexa"];

    private readonly Dictionary<Utterance, Hearing> _hearing = [];

    private sealed class Hearing(bool allowRisky)
    {
        public readonly LiveCommand Live = new(allowRisky);
        public Task Work = Task.CompletedTask;
        public SpeechSoFar? Pending;
        public bool Working, Over, Dismissed, Mine, Named, OnlyName, Led, Stop, Stopped;
        public string Command = "";
        public string Text = "";
        public string Obeyed = "";
        public int TextVoiced = -1;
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
        if (await host.TranscribeAsync(speech.Pcm).ConfigureAwait(true) is not { Length: > 0 } heard) return;
        if (speech.Pause) (h.Text, h.TextVoiced) = (heard, speech.Voiced);
        Address(utterance, h, heard);
        if (!h.Mine)
        {
            h.Dismissed = !host.Local || heard.Count(c => c == ' ') >= WordsWithoutName;
            return;
        }

        StopIfAsked(h);
        if (h.OnlyName || h.Command.Length == 0 || host.IsConfirming) return;
        host.Caption(h.Command, false);
        if (Conversation.IsControl(h.Command))
        {
            if (!speech.Pause || h.Obeyed.Length != 0 || (!h.Named && !host.InCall)) return;
            h.Obeyed = Conversation.Plain(h.Command);
            await talk.HearAsync(h.Command, named: true).ConfigureAwait(true);
            return;
        }

        await ActAsync(h, speech.Pause, final: false).ConfigureAwait(true);
    }

    /// <summary>Works out whether the words are for RaiNexa, and which ones.</summary>
    private void Address(Utterance utterance, Hearing h, string heard)
    {
        var said = host.SpokenDuring(utterance);
        var text = said.Length == 0 ? heard : WithoutEcho(heard, said);
        h.Mine = h.Named = h.OnlyName = h.Stop = false;
        h.Command = "";
        if (text.Length == 0 || IsHesitation(text)) return;
        var command = VoiceControl.ExtractCommand(text, host.Names);
        if (command is null && host.Local && SpokenName.After(text) is { } after)
        {
            if (after.Length != 0) command = after;
            else h.Mine = h.Named = h.OnlyName = true;
        }

        if (command is not null)
        {
            h.Mine = h.Named = true;
            h.Command = command;
        }
        else if (h.OnlyName || VoiceControl.IsOnlyName(text, host.Names))
        {
            h.Mine = h.Named = h.OnlyName = true;
        }
        else if (host.IsConfirming || host.InCall || host.ExpectsReply(utterance))
        {
            h.Mine = true;
            h.Command = text.Trim();
        }

        // "Para" is so short that it is often misheard. With work going on, a lone "pa…" right after the name stops it.
        if (h.Named && talk.Current is not null && IsStop(h.Command)) h.Command = "para";

        // "…a resposta de cada questão. Rainexa, para.": the stop is said in the same breath as another order.
        if (h.Mine && BeforeStop(h.Command) is { } before)
        {
            h.Command = before;
            h.Stop = h.Named = true;
        }

        // The user talks over RaiNexa: it gives way, like a person on the phone.
        if (h.Named || (h.Mine && h.Command.Contains(' ', StringComparison.Ordinal))) host.StopSpeaking();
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
            var order = VoiceControl.ExtractCommand(end, host.Names) ?? (host.Local ? SpokenName.After(end) : null);
            if (order is { Length: > 0 } && IsStop(order)) return string.Join(' ', words[..i]);
        }

        return null;
    }

    private async Task ActAsync(Hearing h, bool settled, bool final)
    {
        h.Live.Hear(h.Command, settled);
        var trusted = h.Named || host.InCall;
        if (h.Early is null && trusted && talk.Current is null && (final || host.ActWhileSpeaking) && await host.ReadyToActAsync(final).ConfigureAwait(true))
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
        else if (talk.IsIdle && h.Live.NeedsAi && await host.ReadyToActAsync(false).ConfigureAwait(true))
        {
            if (h.Named)
            {
                h.Early = talk.StartEarly(h.Live.Rest, h.Live.Done);
            }
            else if (host.InCall && !h.Led && h.Live.Rest.Count(c => c == ' ') >= 4)
            {
                h.Led = true;
                h.Early = await talk.LeadAsync(h.Live.Rest).ConfigureAwait(true);
            }
        }

        if (settled && h.Early is null && h.Live.Rest.Length != 0) talk.Prepare(h.Live.Rest, h.Named, host.InCall);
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
            var heard = h.TextVoiced == speech.Voiced ? h.Text : await host.TranscribeAsync(speech.Pcm).ConfigureAwait(true);
            if (string.IsNullOrEmpty(heard)) return;
            Address(utterance, h, heard);
            if (!h.Mine) return;
            StopIfAsked(h);
            if (h.Stopped && h.Early is not null) return;
            if (host.IsConfirming)
            {
                if (Conversation.YesOrNo(h.Command) is { } yes) host.Answer(yes);
                return;
            }

            if (h.OnlyName)
            {
                host.Say("Oi?", true);
                return;
            }

            var plain = Conversation.Plain(h.Command);
            host.Caption(h.Command, true);
            if (h.Obeyed.Length != 0 && h.Obeyed == plain) return;
            if (CallWords.Contains(plain) || (host.InCall && HangUpWords.Contains(plain)))
            {
                host.Call(CallWords.Contains(plain));
                return;
            }

            if (!Conversation.IsControl(h.Command)) await ActAsync(h, settled: true, final: true).ConfigureAwait(true);
            else h.Live.Hear(h.Command, true);
            if (h.Live.Rest.Length == 0) return;
            if (!await host.ReadyToActAsync(true).ConfigureAwait(true)) return;
            var early = h.Early;
            h.Early = null;
            await talk.HearAsync(h.Live.Rest, early, h.Named, h.Live.Done, host.InCall).ConfigureAwait(true);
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
/// Finds "Rainexa" or "Nexa" in the many ways a recognizer writes an invented name: "Hainexa", "A Nexa", "Anexa", "Nets".
/// Tuned on recordings of the name; see the tests.
/// </summary>
public static partial class SpokenName
{
    [System.Text.RegularExpressions.GeneratedRegex(@"^(?:r|h|k|c|t|j|er)?(?:a|e|i|ai|ei|ara|era|erra)?n{1,2}[ei](?:x|xs|cs|ks|ts|tz|sh|tsh)(?:a|an|ia|on|e)?$")]
    private static partial System.Text.RegularExpressions.Regex Close();

    private static readonly HashSet<string> Words = ["anexa", "anexe", "nexo", "anexo", "next", "anexos"];
    private static readonly HashSet<string> Similar = ["anexa", "nessa", "anessa", "neta", "neto", "netson", "nelson", "nice", "mexa", "alexa", "niza", "next", "rainetson", "renexa", "nesta", "nesse"];
    private static readonly HashSet<string> Greetings = ["oi", "ei", "hi", "hey", "ola", "ok", "eai", "e", "a", "o", "er", "era", "erra", "errar", "rai", "ah", "ta", "ren"];

    /// <returns>What follows the name ("" for nothing), or null when it was not said.</returns>
    public static string? After(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var skipped = 0;
        while (skipped < Math.Min(2, words.Length - 1) && Greetings.Contains(Bare(words[skipped]))) skipped++;
        // "Oi, tudo bem" greets someone; only what comes right after the greeting can be the name.
        for (var i = skipped; i >= 0; i--)
        {
            if (i >= words.Length) continue;
            var word = Bare(words[i]);
            var rest = string.Join(' ', words[(i + 1)..]).TrimStart(',', '.', '!', '?', ' ').Trim();
            var pause = words[i][^1] is ',' or '.' or '!' or '?';
            if (Close().IsMatch(word) && !Words.Contains(word)) return rest;
            // Everyday words that sound like the name: only with an order right behind them, or "Anexa," with a pause.
            if (!Similar.Contains(word)) continue;
            if (rest.Length != 0 && (InstantCommands.IsOrder(rest) || Conversation.IsControl(rest) || rest.StartsWith("me liga", StringComparison.OrdinalIgnoreCase))) return rest;
            if (word == "anexa" && (pause || i > 0) && rest.Length != 0) return rest;
        }

        return null;
    }

    private static string Bare(string word) => new(VoiceControl.Fold(word).Where(char.IsLetterOrDigit).ToArray());
}
