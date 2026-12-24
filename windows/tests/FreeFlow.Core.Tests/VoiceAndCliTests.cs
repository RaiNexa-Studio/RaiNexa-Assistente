using System.Text;
using System.Text.Json.Nodes;
using FreeFlow.Core.Pipeline;
using FreeFlow.Core.Services;
using FreeFlow.Core.Voice;

namespace FreeFlow.Core.Tests;

internal static class VoiceAndCliTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Rejects(string type, string value, bool powerShell = false)
    {
        try { VoiceControl.ParseAction(type, value, powerShell); }
        catch (VoicePlanException) { return; }
        throw new InvalidOperationException($"accepted: {type} {value}");
    }

    public static void TestWakeWord()
    {
        Check(VoiceControl.ExtractCommand("Computador, abra o bloco de notas.", "computador") == "abra o bloco de notas.", "basic");
        Check(VoiceControl.ExtractCommand("assistente abra", "Assistênte") == "abra", "accents");
        Check(VoiceControl.ExtractCommand("Computadores são caros", "computador") is null, "longer word");
        Check(VoiceControl.ExtractCommand("meu computador quebrou", "computador") is null, "middle");
        Check(VoiceControl.ExtractCommand("Computador.", "computador") is null, "empty");
        foreach (var heard in new[] { "Rainexa, abra", "Rai Nexa abra", "rainecha, abra", "Reinesha abra", "Hainex, abra", "Hainexa abra", "computador abra" })
        {
            Check(VoiceControl.ExtractCommand(heard, "rainexa, computador") == "abra", heard);
        }

        foreach (var text in new[] { "Rainha Elizabeth abriu", "raiz quadrada de nove", "hoje eu abro", "relaxa e abra" })
        {
            Check(VoiceControl.ExtractCommand(text, "rainexa, computador") is null, text);
        }
    }

    public static void TestActionRejections()
    {
        Rejects("format_disk", "c");
        Rejects("powershell", "Get-Date");
        Rejects("open_url", "file:///c:/windows/system32/cmd.exe");
        Rejects("open_app", "C:\\temp\\x.exe");
        Rejects("press_keys", "win+r");
        Rejects("click_at", "abc");
        Rejects("scroll", "1,2,sideways");
        Rejects("wait", "999999");
        Check(VoiceControl.ParseAction("powershell", "Get-Date", true).Kind == VoiceActionKind.PowerShell, "allowed powershell");
    }

    private sealed class FakeDesktop : IAgentEnvironment
    {
        public List<VoiceAction> Done { get; } = [];
        public int Asked;
        public Task<ScreenShot> CaptureAsync(CancellationToken ct) => Task.FromResult(new ScreenShot("data:image/jpeg;base64,AA==", 100, 100, "app", "w"));
        public Task<ActionResult> ExecuteAsync(VoiceAction action, CancellationToken ct)
        {
            Done.Add(action);
            return Task.FromResult(action.Kind == VoiceActionKind.ReadPage ? new ActionResult(null, "PAGE TEXT") : new ActionResult());
        }

        public Task<bool> ConfirmAsync(VoiceAction action, string why, CancellationToken ct) { Asked++; return Task.FromResult(false); }
        public void Report(int step, string text) { }
    }

    private static LlmTransport Replies(params string[] replies)
    {
        var queue = new Queue<string>(replies);
        return (_, _) => Task.FromResult(new LlmResponse(200, Encoding.UTF8.GetBytes(new JsonObject
        {
            ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = queue.Count > 1 ? queue.Dequeue() : queue.Peek() } }),
        }.ToJsonString())));
    }

    private static AgentOptions Options(bool autonomous, int max = 10) => new(autonomous, false, max, "m", 5, "", "https://api.groq.com/openai/v1");

    private const string Risky = "{\"say\":\"apagar\",\"status\":\"continue\",\"actions\":[{\"type\":\"click_at\",\"value\":\"5,5\",\"risky\":true}]}";
    private const string Done = "{\"say\":\"pronto\",\"status\":\"done\"}";

    public static async Task TestAgentConfirmsRiskyStepsUnlessAutonomous()
    {
        var careful = new FakeDesktop();
        var stopped = await new ScreenAgent(careful, Replies(Risky, Done), Options(false)).RunAsync("x", CancellationToken.None);
        Check(!stopped.Completed && careful.Asked == 1 && careful.Done.Count == 0, "must ask and stop");

        var free = new FakeDesktop();
        var finished = await new ScreenAgent(free, Replies(Risky, Done), Options(true)).RunAsync("x", CancellationToken.None);
        Check(finished.Completed && free.Asked == 0 && free.Done.Count == 1, "autonomous never asks");
    }

    public static async Task TestAgentStopsOnLimitAndRepeatedFailures()
    {
        var click = Risky.Replace("true", "false", StringComparison.Ordinal);
        var limited = await new ScreenAgent(new FakeDesktop(), Replies(click), Options(true, 4)).RunAsync("x", CancellationToken.None);
        Check(!limited.Completed && limited.Turns == 4, "step limit");
        var outside = click.Replace("5,5", "500,5", StringComparison.Ordinal);
        var failed = await new ScreenAgent(new FakeDesktop(), Replies(outside), Options(true, 0)).RunAsync("x", CancellationToken.None);
        Check(!failed.Completed && failed.Turns == 8, "repeated failures");
    }

    public static async Task TestAgentBatchesAndReadsResults()
    {
        var prompts = new List<string>();
        var queue = new Queue<string>([
            "{\"status\":\"continue\",\"memory\":\"m1\",\"actions\":[{\"type\":\"note\",\"value\":\"a\"},{\"type\":\"read_page\",\"value\":\"all\"},{\"type\":\"note\",\"value\":\"late\"}]}",
            Done]);
        LlmTransport transport = (r, _) =>
        {
            prompts.Add(CliLlm.SplitMessages(r.JsonBody!).User);
            return Task.FromResult(CliReply(queue.Dequeue()));
        };
        var desktop = new FakeDesktop();
        var result = await new ScreenAgent(desktop, transport, Options(true)).RunAsync("x", CancellationToken.None);
        Check(result is { Completed: true, Turns: 2, Actions: 2 } && desktop.Done.Count == 2, "stops the batch when there is something to read");
        Check(prompts[1].Contains("PAGE TEXT", StringComparison.Ordinal) && prompts[1].Contains("m1", StringComparison.Ordinal), "result and memory reach the model");
    }

    public static async Task TestAgentHoldsActionsWhileUserSpeaks()
    {
        const string type = "{\"status\":\"continue\",\"actions\":[{\"type\":\"open_app\",\"value\":\"Notepad\"},{\"type\":\"type_text\",\"value\":\"oi\"}]}";
        var desktop = new FakeDesktop();
        var live = new LiveTask("abra o bloco de notas", speaking: true);
        var run = new ScreenAgent(desktop, Replies(type, type, Done), Options(true)).RunAsync(live, CancellationToken.None);
        await Task.Delay(100);
        Check(!run.IsCompleted && desktop.Done is [{ Kind: VoiceActionKind.OpenApp }], "prepares, but does not type yet");
        live.Update("abra o bloco de notas e escreva oi", speaking: false);
        Check((await run).Completed && desktop.Done.Any(a => a.Kind == VoiceActionKind.TypeText), "finishes after the sentence ends");
    }

    public static void TestNameInConversation()
    {
        const string wakes = "rainexa, nexa";
        foreach (var heard in new[] { "Hi Nexa, abre o Word", "Oi, Nexa, abre o Word", "Ei Rainexa abre o Word", "Nexa, abre o Word", "Olá, Rai Nexa. abre o Word" })
        {
            Check(VoiceControl.ExtractCommand(heard, wakes) == "abre o Word", heard);
        }

        foreach (var text in new[] { "Anexa esse arquivo", "oi, tudo bem?", "conexão caiu", "próxima aula", "Oi." }) Check(VoiceControl.ExtractCommand(text, wakes) is null && !VoiceControl.IsOnlyName(text, wakes), text);
        Check(VoiceControl.IsOnlyName("Hi Nexa!", wakes) && VoiceControl.IsOnlyName("Rainexa?", wakes) && !VoiceControl.IsOnlyName("Rainexa, para", wakes), "only the name");
    }

    private sealed class Talk
    {
        public readonly List<string> Said = [];
        public readonly List<AgentJob> Started = [];
        public readonly Dictionary<AgentJob, TaskCompletionSource<AgentResult>> Open = [];
        public readonly Queue<string> Router = new();
        public readonly Conversation Conversation;

        public Talk() => Conversation = new Conversation(
            (job, ct) =>
            {
                Started.Add(job);
                var done = new TaskCompletionSource<AgentResult>();
                ct.Register(() => done.TrySetCanceled(ct));
                Open[job] = done;
                return done.Task;
            },
            (_, _, _) => Task.FromResult(Router.Dequeue()),
            (text, _) => Said.Add(text));

        public async Task Hear(string text)
        {
            await Conversation.HearAsync(text);
            await Task.Delay(20);
        }
    }

    public static async Task TestConversationPausesAndContinues()
    {
        var talk = new Talk();
        await talk.Hear("faz o curso");
        var course = talk.Started.Single();
        course.State.Memory = "aula 3";

        talk.Router.Enqueue("{\"kind\":\"question\",\"say\":\"Estou na aula 3.\"}");
        await talk.Hear("como está indo?");
        Check(talk.Conversation.Current == course && talk.Said[^1] == "Estou na aula 3.", "talking does not stop the work");

        talk.Router.Enqueue("{\"kind\":\"adjust\",\"text\":\"baixar os PDFs\"}");
        await talk.Hear("baixa os PDFs também");
        Check(talk.Conversation.Current == course && course.Task.Current.Text.Contains("baixar os PDFs", StringComparison.Ordinal), "adjusts in place");

        talk.Router.Enqueue("{\"kind\":\"new\",\"text\":\"abrir o e-mail\"}");
        await talk.Hear("abre meu e-mail");
        var mail = talk.Started[^1];
        Check(talk.Started.Count == 2 && mail != course && talk.Conversation.Paused.Single() == course, "another task pauses the first");

        talk.Open[mail].SetResult(new AgentResult(true, "Abri.", 1, 1));
        await Task.Delay(20);
        Check(talk.Said[^1].Contains("Quer que eu volte para: faz o curso", StringComparison.Ordinal), "offers to go back");
        await talk.Hear("Sim!");
        Check(talk.Conversation.Current == course && talk.Started.Count == 3 && course.State.Memory == "aula 3" && talk.Conversation.Paused.Count == 0, "continues with its memory");

        await talk.Hear("para");
        Check(talk.Conversation.Current is null && talk.Conversation.Paused.Count == 1, "stops at once");
        await talk.Hear("Pode continuar, por favor.");
        Check(talk.Conversation.Current == course, "continues when asked");
        await talk.Hear("cancela");
        Check(talk.Conversation.IsIdle, "cancelled for good");
        talk.Router.Enqueue("{\"kind\":\"none\"}");
        await talk.Conversation.HearAsync("compre agora mesmo", named: false);
        Check(talk.Conversation.IsIdle && talk.Router.Count == 0, "speech from a video starts nothing");
    }

    public static async Task TestConversationEarlyStart()
    {
        var talk = new Talk();
        Check(talk.Conversation.StartEarly("para") is null, "a stop word is not a task");
        var early = talk.Conversation.StartEarly("abre o")!;
        await Task.Delay(20);
        Check(early.Task.Current.Speaking, "still speaking");
        await talk.Conversation.HearAsync("abre o Word", early);
        Check(talk.Started.Count == 1 && early.Task.Current is { Speaking: false, Text: "abre o Word" }, "one task, complete text");
        talk.Open[early].SetResult(new AgentResult(true, "Pronto.", 1, 1));
        await Task.Delay(20);
        await talk.Hear("continua e salva em PDF");
        Check(talk.Started.Count == 2 && talk.Started[1] == early, "goes on with the finished task");
    }

    public static void TestSpeechSegmenter()
    {
        static byte[] Sound(double seconds, int amplitude)
        {
            var pcm = new byte[(int)(seconds * 16000) * 2];
            for (var i = 0; i < pcm.Length / 2; i++) BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), (short)(amplitude * Math.Sin(i * 0.2)));
            return pcm;
        }

        var heads = 0;
        var ended = new List<(FreeFlow.Core.Audio.Utterance U, int Bytes)>();
        var segmenter = new FreeFlow.Core.Audio.SpeechSegmenter();
        segmenter.HeadReady += (_, _) => heads++;
        segmenter.Ended += (u, pcm) => ended.Add((u, pcm.Length));
        segmenter.Feed(Sound(3, 60));
        segmenter.Feed(Sound(1, 6000));
        segmenter.Feed(Sound(2, 60));
        Check(heads == 0 && ended.Count == 1 && !ended[0].U.HasHead, "short sentence");
        segmenter.Feed(Sound(4, 6000));
        Check(heads == 1 && ended.Count == 1, "the start of a long sentence comes early");
        segmenter.Feed(Sound(2, 60));
        Check(ended.Count == 2 && ended[1].Bytes is > 4 * 32000 and < 6 * 32000, "long sentence");
        segmenter.Feed(Sound(0.1, 6000));
        segmenter.Feed(Sound(2, 60));
        Check(ended.Count == 2, "a click is not speech");
    }

    public static void TestScreenWatch()
    {
        var before = new byte[ScreenWatch.Width * ScreenWatch.Height];
        var after = (byte[])before.Clone();
        Check(ScreenWatch.Difference(before, after) == 0 && !ScreenWatch.TargetChanged(before, after, 0.5, 0.5), "same screen");
        for (var y = 80; y < 100; y++) after[(y * ScreenWatch.Width) + 160] = 255; // a caret
        Check(!ScreenWatch.TargetChanged(before, after, 0.5, 0.5), "a caret is not a new target");
        for (var y = 60; y < 120; y++) Array.Fill(after, (byte)200, (y * ScreenWatch.Width) + 100, 120); // a popup
        Check(ScreenWatch.TargetChanged(before, after, 0.5, 0.5) && !ScreenWatch.TargetChanged(before, after, 0.05, 0.05), "popup only affects what it covers");
        Check(ScreenWatch.TargetChanged([], after, 0.5, 0.5), "no earlier look");
        Rejects("wait_change", "601");
        Check(VoiceControl.ParseAction("wait_change", "30", false).Kind == VoiceActionKind.WaitChange, "wait_change");
    }

    public static void TestRoutines()
    {
        var routines = Routines.Parse("08:00 | resumir e-mails\nlixo\n25:00 | x\n9:30|curso");
        Check(routines.Count == 2, "parse");
        var day = new DateTime(2026, 1, 5);
        Check(Routines.Due(routines, day.AddMinutes(479.5), day.AddMinutes(480.1))?.Task == "resumir e-mails", "due");
        Check(Routines.Due(routines, day.AddMinutes(480.1), day.AddMinutes(480.5)) is null, "not twice");
        Check(Routines.Due(routines, day.AddHours(1), day.AddHours(20)) is null, "not replayed after sleep");
    }

    public static async Task TestClaudeSessionReusesProcess()
    {
        if (OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("ff-test-").FullName;
        var tool = Path.Combine(folder, "claude");
        File.WriteAllText(tool, "#!/bin/sh\nn=0\nwhile read -r l; do n=$((n+1)); echo '{\"type\":\"system\"}'; echo \"{\\\"type\\\":\\\"result\\\",\\\"is_error\\\":false,\\\"result\\\":\\\"r$n\\\"}\"; [ $n = 2 ] && exit 0; done\n");
        File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            using var session = new ClaudeSession(tool, "sonnet");
            var texts = new List<string>();
            for (var i = 0; i < 3; i++)
            {
                texts.Add((string)JsonNode.Parse((await session.SendAsync(Request("a"), CancellationToken.None)).Body)!["choices"]![0]!["message"]!["content"]!);
                await Task.Delay(100);
            }

            Check(texts is ["r1", "r2", "r1"], "same process, then a clean restart: " + string.Join(",", texts));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static LlmResponse CliReply(string content) => new(200, Encoding.UTF8.GetBytes(new JsonObject
    {
        ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = content } }),
    }.ToJsonString()));

    public static void TestClaudeIsDefaultAndOldSettingsMigrate()
    {
        Check(new FreeFlow.Core.Settings.AppSettings().AiProvider == "claude", "default");
        var old = new FreeFlow.Core.Settings.AppSettings { SchemaVersion = 1, AiProvider = "api" };
        old.Normalize();
        Check(old.AiProvider == "claude" && !old.AgentAutonomous, "migrated, confirmations on");
    }

    public static void TestClaudeImageArguments()
    {
        var args = CliLlm.Arguments(AiProviders.Claude, "sonnet", "s", "o", ["a.jpg"]);
        Check(args.Contains("--input-format") && !args.Contains("text"), "stream json");
        var body = new JsonObject { ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = new JsonArray(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:image/jpeg;base64,AA==" } }) }) };
        Check(CliLlm.Images(body) is [("image/jpeg", "AA==")], "image extraction");
    }

    public static void TestKeyChord()
    {
        Check(KeyChord.Parse("Ctrl+Shift+S") is [0x11, 0x10, 0x53], "letters");
        Check(KeyChord.Parse("alt+F4") is [0x12, 0x73], "function key");
        Check(KeyChord.Parse("") is null, "empty");
    }

    public static void TestPortuguesePressEnter()
    {
        foreach (var phrase in new[] { "oi tudo bem, aperta enter.", "oi tudo bem pressione Enter", "oi tudo bem, dá enter" })
        {
            var parsed = TranscriptCommands.Parse(phrase, true);
            Check(parsed.ShouldPressEnterAfterPaste && parsed.Transcript == "oi tudo bem", phrase + " => " + parsed.Transcript);
        }
    }

    public static void TestCliArgumentsDisableTools()
    {
        var claude = CliLlm.Arguments(AiProviders.Claude, "haiku", "s.txt", "o.txt").ToList();
        Check(claude[claude.IndexOf("--tools") + 1] == "", "claude tools off");
        var codex = CliLlm.Arguments(AiProviders.Codex, "", "s.txt", "o.txt");
        Check(codex.Contains("read-only") && codex.Contains("shell_tool") && !codex.Contains("--model"), "codex locked down");
        Check(!CliLlm.Arguments(AiProviders.Claude, "x\" & calc", "s", "o").Contains("--model"), "unsafe model dropped");
    }

    public static async Task TestCliTransportRoundTrip()
    {
        if (OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("ff-test-").FullName;
        var tool = Path.Combine(folder, "claude");
        File.WriteAllText(tool, "#!/bin/sh\nprintf 'got:'; cat\nprintf ' key=%s' \"$ANTHROPIC_API_KEY\"\n");
        File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "should-not-leak");
        try
        {
            var response = await CliLlm.Transport(AiProviders.Claude, "", tool)(Request("olá; $(rm -rf x)"), CancellationToken.None);
            var content = (string?)JsonNode.Parse(response.Body)!["choices"]![0]!["message"]!["content"];
            Check(response.StatusCode == 200 && content == "got:olá; $(rm -rf x) key=", "unexpected: " + content);

            File.WriteAllText(tool, "#!/bin/sh\necho 'not logged in' >&2\nexit 1\n");
            var failed = await CliLlm.Transport(AiProviders.Claude, "", tool)(Request("a"), CancellationToken.None);
            Check(failed.StatusCode == 502 && failed.BodyText.Contains("not logged in", StringComparison.Ordinal), failed.BodyText);

            File.WriteAllText(tool, "#!/bin/sh\nsleep 30\n");
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            var cancelled = false;
            try { await CliLlm.Transport(AiProviders.Claude, "", tool)(Request("a"), cancel.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "timeout must kill the tool");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", null);
            Directory.Delete(folder, true);
        }
    }

    private static LlmRequest Request(string user) => new()
    {
        Url = new Uri("https://example.invalid/"),
        JsonBody = new JsonObject
        {
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = "s" },
                new JsonObject { ["role"] = "user", ["content"] = user }),
        },
    };
}
