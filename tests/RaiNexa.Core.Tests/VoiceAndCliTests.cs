using System.Text;
using System.Text.Json.Nodes;
using RaiNexa.Core.Pipeline;
using RaiNexa.Core.Services;
using RaiNexa.Core.Voice;

namespace RaiNexa.Core.Tests;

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
            Said.Add);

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
        Check(talk.Said[^1].Contains("Volto pra “faz o curso", StringComparison.Ordinal), "offers to go back");
        await talk.Hear("Sim!");
        Check(talk.Conversation.Current == course && talk.Started.Count == 3 && course.State.Memory == "aula 3" && talk.Conversation.Paused.Count == 0, "continues with its memory");

        await talk.Hear("para");
        Check(talk.Conversation.Current is null && talk.Conversation.Paused.Count == 1, "stops at once");
        await talk.Hear("Pode continuar, por favor.");
        Check(talk.Conversation.Current == course, "continues when asked");
        await talk.Hear("cancela");
        Check(talk.Conversation.IsIdle, "cancelled for good");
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

    public static async Task TestAnswerAfterTheTaskEnded()
    {
        var talk = new Talk();
        await talk.Hear("faz o curso e anota no Word");
        var course = talk.Started.Single();
        course.State.Memory = "aulas 1 a 24";
        course.State.LastStep = "Terminei. Falta o módulo 5, quer que eu faça?";
        talk.Open[course].SetResult(new AgentResult(true, "Terminei. Falta o módulo 5, quer que eu faça?", 1, 1));
        await Task.Delay(20);
        Check(talk.Conversation.StartEarly("pois faça") is null, "an answer is not a new task");
        await talk.Hear("Pois faça.");
        Check(talk.Started.Count == 2 && talk.Started[1] == course && course.Task.Current.Text.Contains("Pois faça", StringComparison.Ordinal), "goes on with what was offered");
        talk.Open[course].SetResult(new AgentResult(true, "Pronto.", 1, 1));
        await Task.Delay(20);
        await talk.Hear("salva uma cópia em PDF");
        var next = talk.Started[^1];
        Check(next != course && next.State.History.Any(h => h.Contains("aulas 1 a 24", StringComparison.Ordinal)), "a new task knows what came before");
    }

    public static async Task TestAccountsTellLimits()
    {
        var until = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds();
        var heard = Accounts.HearLimits(JsonNode.Parse($$$$"""{"status":"allowed_warning","unifiedWindows":{"five_hour":{"utilization":0.92,"resetsAt":{{{{until}}}}},"seven_day":{"utilization":0.33,"resetsAt":{{{{until}}}}}}}""") as JsonObject);
        var limits = Accounts.Of(AiProviders.Claude).Limits;
        Check(heard is null && limits is [{ Percent: "92%", Name: "Sessão de 5 horas" }, { Percent: "33%" }], string.Join(" / ", limits));
        if (OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("ff-test-").FullName;
        try
        {
            string Tool(string name, string script)
            {
                var file = Path.Combine(folder, name);
                File.WriteAllText(file, "#!/bin/sh\n" + script);
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                return file;
            }

            // Claude without anything left: the task must learn when to come back.
            var claude = Tool("claude", $$$$"""
                read -r l
                echo '{"type":"rate_limit_event","rate_limit_info":{"status":"rejected","resetsAt":{{{{until}}}},"rateLimitType":"five_hour","utilization":1}}'
                echo '{"type":"result","is_error":true,"result":"limit"}'
                """);
            using var session = new ClaudeSession(claude, "haiku", effort: "low");
            try
            {
                await ScreenAgent.CompleteAsync(session.SendAsync, "https://x.y", "", "m", "s", "u", CancellationToken.None);
                Check(false, "must not answer");
            }
            catch (PlanLimitException ex) { Check(ex.Until.ToUnixTimeSeconds() == until, ex.Message); }

            var codex = Tool("codex", $$$$"""
                read -r a; read -r b; read -r c; read -r d; read -r e
                echo '{"id":0,"result":{}}'
                echo '{"method":"account/updated","params":{}}'
                echo '{"id":3,"result":{"data":[{"id":"gpt-a","displayName":"GPT A","inputModalities":["text","image"],"supportedReasoningEfforts":[{"reasoningEffort":"low"},{"reasoningEffort":"ultra"}]},{"id":"so-texto","displayName":"T","inputModalities":["text"],"supportedReasoningEfforts":[]}]}}'
                echo '{"id":1,"result":{"account":{"type":"chatgpt","email":"a@b.c","planType":"plus"}}}'
                echo '{"id":2,"result":{"rateLimits":{"primary":{"usedPercent":40,"windowDurationMins":300,"resetsAt":{{{{until}}}}},"secondary":{"usedPercent":7,"windowDurationMins":10080,"resetsAt":{{{{until}}}} } } } }'
                sleep 30
                """);
            var account = await Accounts.RefreshAsync(AiProviders.Codex, false, CancellationToken.None, codex);
            Check(account is { SignedIn: true, Plan: "plus", Limits: [{ Percent: "40%", Name: "Sessão de 5 horas" }, { Percent: "7%", Name: "Semana" }] }, "codex: " + account);
            Check(Accounts.Models(AiProviders.Codex) is [{ Id: "gpt-a", Efforts: ["low"] }], "only models that see, only efforts offered");

            var out1 = Tool("out", """echo '{"loggedIn": false, "authMethod": "none"}'; exit 1""");
            Check(await Accounts.RefreshAsync(AiProviders.Claude, false, CancellationToken.None, out1) is { Installed: true, SignedIn: false, Limits.Count: 0 }, "signed out");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    public static async Task TestGrokAgent()
    {
        if (OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("ff-test-").FullName;
        try
        {
            // Speaks like "grok agent stdio": asks for permission in the middle, and answers only if it is refused.
            var tool = Path.Combine(folder, "grok");
            File.WriteAllText(tool, """
                #!/usr/bin/env python3
                import sys, json
                def say(o): print(json.dumps(o), flush=True)
                inside = signed = False
                sessions = 0
                for line in sys.stdin:
                    m = json.loads(line); method = m.get("method"); i = m.get("id")
                    if method == "initialize":
                        say({"id": i, "result": {"_meta": {"defaultAuthMethodId": "saved", "modelState": {"availableModels": [{"modelId": "grok-x", "name": "Grok X", "_meta": {"reasoningEfforts": [{"id": "low"}, {"id": "minimal"}]}}]}}}})
                    elif method == "authenticate": signed = m["params"]["methodId"] == "saved"; say({"id": i, "result": {}})
                    elif method == "session/new":
                        sessions += 1
                        rules = m["params"]["_meta"]["systemPromptOverride"]
                        say({"id": i, "result": {"sessionId": "s%d" % sessions}} if signed else {"id": i, "error": {"code": -32000, "message": "Authentication required"}})
                    elif method == "session/prompt":
                        asked, parts, sid = i, m["params"]["prompt"], m["params"]["sessionId"]
                        say({"id": "p1", "method": "session/request_permission", "params": {}})
                    elif i == "p1":
                        refused = m["result"]["outcome"]["outcome"] == "cancelled"
                        for t in [rules, " ", parts[0]["text"], " ", parts[1]["data"], " ", sid] if refused else ["no"]:
                            say({"method": "session/update", "params": {"sessionId": sid, "update": {"sessionUpdate": "agent_message_chunk", "content": {"type": "text", "text": t}}}})
                        say({"method": "session/update", "params": {"sessionId": sid, "update": {"sessionUpdate": "agent_thought_chunk", "content": {"type": "text", "text": "HIDDEN"}}}})
                        say({"id": asked, "result": {"stopReason": "end_turn"}})
                """);
            File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var account = await Accounts.RefreshAsync(AiProviders.Grok, false, CancellationToken.None, tool);
            Check(account.SignedIn && Accounts.Models(AiProviders.Grok) is [{ Id: "grok-x", Efforts: ["low"] }], "account: " + account);
            var send = CliLlm.Transport(AiProviders.Grok, "grok-x", tool, "low");
            async Task<string> Ask()
            {
                var streamed = "";
                await send(new LlmRequest
                {
                    Url = new Uri("https://x.y"),
                    OnText = text => streamed += text,
                    JsonBody = JsonNode.Parse("""{"messages":[{"role":"system","content":"RULES"},{"role":"user","content":[{"type":"text","text":"look"},{"type":"image_url","image_url":{"url":"data:image/jpeg;base64,QUJD"}}]}]}""") as JsonObject,
                }, CancellationToken.None);
                return streamed;
            }

            var first = await Ask();
            var second = await Ask();
            Check(first == "RULES look QUJD s1" && second == "RULES look QUJD s2", $"{first} | {second}");
        }
        finally
        {
            GrokAgent.CloseAll();
            Directory.Delete(folder, true);
        }
    }

    public static void TestEffortAndSignIn()
    {
        var claude = CliLlm.Arguments(AiProviders.Claude, "claude-sonnet-5-5", "s", "o", ["x"], "low").ToList();
        Check(claude[claude.IndexOf("--effort") + 1] == "low" && claude[claude.IndexOf("--model") + 1] == "claude-sonnet-5-5", "claude effort");
        Check(CliLlm.Arguments(AiProviders.Codex, "gpt-a", "s", "o", null, "high").Contains("model_reasoning_effort=high"), "codex effort");
        Check(!CliLlm.Arguments(AiProviders.Claude, "", "s", "o", null, "low & calc").Contains("--effort"), "unknown effort dropped");
        var missing = Accounts.SignInScript(AiProviders.Claude, null);
        Check(missing.Contains("https://claude.ai/install.ps1", StringComparison.Ordinal) && missing.Contains("auth login", StringComparison.Ordinal), missing);
        var there = Accounts.SignInScript(AiProviders.Codex, @"C:\Users\D'Avila Rocha\codex.exe");
        Check(!there.Contains("install.ps1", StringComparison.Ordinal) && there.Contains(@"& 'C:\Users\D''Avila Rocha\codex.exe' login", StringComparison.Ordinal), there);
    }

    public static void TestSpeechSegmenter()
    {
        static byte[] Sound(double seconds, int amplitude)
        {
            var pcm = new byte[(int)(seconds * 16000) * 2];
            for (var i = 0; i < pcm.Length / 2; i++) BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), (short)(amplitude * Math.Sin(i * 0.2)));
            return pcm;
        }

        var parts = 0;
        var pauses = 0;
        var ended = new List<(RaiNexa.Core.Audio.Utterance U, int Bytes)>();
        var segmenter = new RaiNexa.Core.Audio.SpeechSegmenter();
        segmenter.Growing += (_, speech) =>
        {
            parts++;
            if (speech.Pause) pauses++;
        };
        segmenter.Ended += (u, speech) => ended.Add((u, speech.Pcm.Length));
        segmenter.Feed(Sound(3, 60));
        segmenter.Feed(Sound(1, 6000));
        segmenter.Feed(Sound(2, 60));
        Check(parts >= 1 && pauses == 1 && ended.Count == 1, "short sentence");
        parts = 0;
        segmenter.Feed(Sound(4, 6000));
        Check(parts >= 8 && ended.Count == 1, "a long sentence is reported while it grows");
        segmenter.Feed(Sound(2, 60));
        Check(ended.Count == 2 && ended[1].Bytes is > 4 * 32000 and < 6 * 32000, "long sentence");
        segmenter.Feed(Sound(0.1, 6000));
        segmenter.Feed(Sound(2, 60));
        Check(ended.Count == 2, "a click is not speech");
    }

    public static void TestInstantCommands()
    {
        static string Go(string text) => string.Join(" ; ", InstantCommands.Split(text).Select(c => InstantCommands.Match(c, false) is { } a ? $"{a[0].Kind}:{a[0].Value}" : "IA"));
        Check(Go("Rola pra baixo.") == "Scroll:0,0,down", "scroll");
        Check(Go("Clica em Próxima Aula e depois fecha essa aba.") == "Click:Próxima Aula ; PressKeys:ctrl+w", "two orders keep the button's spelling: " + Go("Clica em Próxima Aula e depois fecha essa aba."));
        Check(Go("abre o YouTube, desce um pouco por favor") == "OpenUrl:https://www.youtube.com/ ; Scroll:0,0,down", "site and filler");
        Check(Go("entra no site globo ponto com") == "OpenUrl:https://globo.com", "spoken address");
        Check(Go("procura um vídeo de violão no YouTube") == "OpenUrl:https://www.youtube.com/results?search_query=viol%C3%A3o", "video search");
        Check(Go("pesquisa preço do dólar no Google") == "OpenUrl:https://www.google.com/search?q=pre%C3%A7o%20do%20d%C3%B3lar", "web search");
        Check(Go("Abra a Calculadora") == "OpenApp:Calculadora", "program");
        foreach (var text in new[] { "clica no segundo vídeo", "clica em enviar", "clica em comprar agora", "abre o meu curso", "faz o curso inteiro", "volta", "Quero a segunda opção" }) Check(Go(text) == "IA", text);
        Check(InstantCommands.Match("clica em Enviar", true) is not null, "automatic mode may click it");
        Check(InstantCommands.Split("resume o texto sobre pão e leite").Count == 1, "\"e\" inside a phrase does not cut it");
    }

    private sealed class Ear : IEarHost
    {
        public readonly Talk Talk = new();
        public readonly List<string> Ran = [];
        public readonly List<string> Said = [];
        public readonly LiveEar Live;
        public string Spoken = "";
        public string Next = "";
        public int Stops;
        public Ear() => Live = new LiveEar(Talk.Conversation, this);
        public string Names => "rainexa, nexa";
        public bool Local { get; set; } = true;
        public bool Busy => false;
        public bool ActWhileSpeaking => true;
        public bool AllowRisky => false;
        public bool IsConfirming => false;
        public string SpokenDuring(RaiNexa.Core.Audio.Utterance utterance) => Spoken;
        public Task<string?> TranscribeAsync(byte[] pcm) => Task.FromResult<string?>(Next);
        public Task<bool> RunAsync(VoiceAction action)
        {
            Ran.Add(action.Value);
            return Task.FromResult(action.Value != "Opção Sumida");
        }

        public void Answer(bool yes) { }
        public void Say(string text) => Said.Add(text);
        public void StopSpeaking() => Stops++;
        public void Caption(string text, bool final) { }

        /// <summary>Speaks in growing pieces; the last one is the whole sentence.</summary>
        public async Task Speak(bool end, params string[] parts)
        {
            var u = _open ??= new RaiNexa.Core.Audio.Utterance(DateTime.UtcNow);
            foreach (var part in parts)
            {
                Next = part;
                Live.Growing(u, new RaiNexa.Core.Audio.SpeechSoFar([], 60, ++_voiced, false));
                await Task.Delay(5);
            }

            if (!end) return;
            _open = null;
            await Live.EndedAsync(u, new RaiNexa.Core.Audio.SpeechSoFar([], 60, ++_voiced, true));
            await Task.Delay(20);
        }

        private RaiNexa.Core.Audio.Utterance? _open;
        private int _voiced;
    }

    public static async Task TestActsWhileTheUserSpeaks()
    {
        var ear = new Ear();
        await ear.Speak(false, "Nexa, abre o", "Nexa, abre o YouTube e desce", "Nexa, abre o YouTube e desce um pouco");
        Check(ear.Ran.SequenceEqual(["https://www.youtube.com/"]), "the first order runs while the second is being said");
        await ear.Speak(false, "Nexa, abre o YouTube e desce um pouco e depois procura uma aula de violão", "Nexa, abre o YouTube e desce um pouco e depois procura uma aula de violão pra iniciante");
        Check(ear.Ran.Count == 2 && ear.Talk.Started is [{ Task.Current.Speaking: true }], "the agent starts on the rest before the sentence ends");
        await ear.Speak(true, "Nexa, abre o YouTube e desce um pouco e depois procura uma aula de violão pra iniciante e toca");
        var job = ear.Talk.Started.Single();
        Check(job.Task.Current is { Speaking: false } task && task.Text.StartsWith("procura uma aula", StringComparison.Ordinal) && task.Text.EndsWith("toca", StringComparison.Ordinal), "with the full text");
        Check(job.State.History.Count == 1 && ear.Ran.Count == 2, "knows what was already done, and nothing runs twice");
    }

    public static async Task TestEarRules()
    {
        var ear = new Ear();
        await ear.Speak(true, "abre o YouTube");
        await ear.Speak(true, "Anexa esse arquivo no e-mail");
        Check(ear.Ran.Count == 0 && ear.Talk.Started.Count == 0, "without the name nothing happens");
        await ear.Speak(true, "Anexa, rola pra baixo");
        Check(ear.Ran.Count == 1, "\"Anexa\" before an order is the name");
        await ear.Speak(true, "Nexa, clica em Opção Sumida");
        Check(ear.Talk.Started.Single().Task.Current.Text == "clica em Opção Sumida", "an order that did not work goes to the agent");
        await ear.Speak(true, "Nexa, para");
        Check(ear.Talk.Conversation.Current is null && ear.Talk.Conversation.Paused.Count == 1, "stop");

        var idle = new Ear();
        await idle.Speak(true, "Rainexa, paga.");
        Check(idle.Talk.Started.Count == 0, "a misheard \"para\" must never become a payment");

        var called = new Ear();
        await called.Speak(true, "Rainexa?");
        Check(called.Talk.Said.Count == 0 && called.Said is ["Oi?"], "answers when only called");
        await called.Speak(true, "rola pra baixo");
        await called.Speak(true, "rola pra baixo");
        Check(called.Ran.Count == 1, "right after being called one order needs no name, the next one does");
        called.Spoken = "Encontrei três voos para Recife, o mais barato sai de manhã.";
        var stops = called.Stops;
        await called.Speak(true, "encontrei três voos para Recife o mais barato");
        Check(called.Stops == stops && called.Talk.Started.Count == 0, "does not answer its own voice");

        var both = new Ear();
        await both.Speak(true, "Rainexa, faz o curso inteiro");
        both.Talk.Router.Enqueue("""{"kind":"rule","text":"anotar as respostas","say":"Tá."}""");
        await both.Speak(true, "Rainexa, de agora em diante anota a resposta certa de cada questão. Rainexa, para.");
        Check(both.Talk.Conversation.Current is null && both.Talk.Conversation.Paused.Count == 1 && both.Talk.Router.Count == 0, "a stop at the end of another order");

        var cloud = new Ear { Local = false };
        await cloud.Speak(true, "conversa qualquer sem nome nenhum", "Nexa, abre o YouTube");
        Check(cloud.Ran.Count == 0, "over the internet, speech without the name at the start is dropped");
    }

    public static void TestNameAsItIsHeard()
    {
        // Real output of the recognizer for "Rainexa" and "Nexa" said by different voices.
        const string name = "rainexa";
        foreach (var (heard, rest) in new[]
        {
            ("Hainexa, abre o Word.", "abre o Word."), ("A Nexa continua.", "continua."), ("Anexa, em que parte você está?", "em que parte você está?"), ("A Nets para.", "para."),
            ("Ah, Netsha, para.", "para."), ("Ranexa, pá.", "pá."), ("Hinex clica em salvar", "clica em salvar"), ("Erra Nexa", ""),
            ("Carnexa continua", "continua"), ("Amorzador, Kai Nexa, abre a calculadora", "abre a calculadora"), ("Tá, Inexa, em que parte você está", "em que parte você está"),
            ("Oi, Rainexa, faz esse curso", "faz esse curso"),
            ("amor, já vou. Rainexa, abre a calculadora", "abre a calculadora"), ("tá bom então Rainexa abre a calculadora", "abre a calculadora"),
        }) Check(Addressing.Find(heard, name, true) == rest, $"{heard} -> {Addressing.Find(heard, name, true)}");
        Check(Addressing.LooselyNamed("Neto para.") == "para.", "a stop may be misheard more");
    }

    /// <summary>What a family says near an open microphone. None of it is for RaiNexa.</summary>
    internal static readonly string[] TalkAtHome =
    [
        "Anexa esse arquivo no e-mail", "Nessa aula a gente viu", "Oi, tudo bem?", "O próximo passo é", "Next episode", "Neto da minha tia", "E o nexo disso?", "A conexão caiu",
        "Vanessa, abre a porta", "Nessa, me liga mais tarde", "Neto, para com isso", "Nelson, abre o portão", "filho, abre a porta pra mim", "amor, fecha a janela",
        "a Rainexa abre programas sozinha", "eu tava usando a Rainexa ontem", "instalei a Rainexa no computador", "a minha Rainexa faz curso", "você viu a Rainexa que eu fiz?",
        "Rainexa é o nome do programa", "comprei uma mesa na feira", "não mexa nisso", "deixa anexo aí", "abre o YouTube aí pra mim", "para de gritar", "cancela a pizza",
        "apaga tudo isso", "manda mensagem pra sua avó", "pode ir", "sim", "continua", "a professora anexa abre amanhã", "Professora Nexa abre amanhã", "A Rinex abre e programa sozinha", "o mais barato é esse", "faz a lição, menino", "para, para, para!",
    ];

    public static async Task TestTalkAtHomeDoesNothing()
    {
        foreach (var working in new[] { false, true })
        {
            var ear = new Ear();
            if (working) await ear.Speak(true, "Rainexa, faz o curso inteiro");
            var (started, said) = (ear.Talk.Started.Count, ear.Talk.Said.Count + ear.Said.Count);
            foreach (var talk in TalkAtHome)
            {
                var words = talk.Split(' ');
                await ear.Speak(true, [.. Enumerable.Range(1, words.Length).Select(n => string.Join(' ', words[..n]))]);
                Check(ear.Ran.Count == 0 && ear.Talk.Started.Count == started && ear.Talk.Said.Count + ear.Said.Count == said, $"must be ignored (working: {working}): {talk}");
            }

            Check(working == ear.Talk.Conversation.Current is not null, "the work goes on");
        }
    }

    public static async Task TestWordNotes()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rainexa-" + Guid.NewGuid().ToString("N"));
        try
        {
            var file = Path.Combine(folder, WordNotes.FileName("faz o curso \"A/B: C?\" inteiro", new DateTime(2026, 1, 5, 8, 7, 0)));
            Check(Path.GetFileName(file) == "Anotações 2026-01-05 08h07 faz o curso A B C inteiro.docx", file);
            var notes = new WordNotes(file, "Anotações");
            await notes.AddAsync("# Aula 1\n- **Prazo**: 5 dias\n- a & b < c \u0001 \ud83d\ude00");
            await notes.AddAsync("| Pergunta | Resposta |\n|---|---|\n| 1 | B |\n\nFim com *calma*.");
            Check(notes.SavedAs == file && Directory.GetFiles(folder).Length == 1, "one file, no leftovers");
            if (OperatingSystem.IsWindows())
            {
                // Word keeps the file from being replaced while it is open.
                using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) await notes.AddAsync("Com o Word aberto.");
                Check(notes.SavedAs!.EndsWith("(2).docx", StringComparison.Ordinal) && Directory.GetFiles(folder).Length == 2, "a copy while it is open: " + notes.SavedAs);
            }

            using var zip = System.IO.Compression.ZipFile.OpenRead(file);
            foreach (var entry in zip.Entries)
            {
                using var part = entry.Open();
                var xml = System.Xml.Linq.XDocument.Load(part);
                if (entry.FullName != "word/document.xml") continue;
                Check(xml.Root!.Value.Contains("Prazo: 5 dias", StringComparison.Ordinal) && xml.Root.Value.Contains("a & b < c ", StringComparison.Ordinal) && xml.Root.Value.Contains("Fim com calma.", StringComparison.Ordinal), xml.Root.Value);
                Check(xml.Descendants().Count(e => e.Name.LocalName == "tr") == 2 && xml.Descendants().Any(e => e.Name.LocalName == "pStyle" && e.FirstAttribute!.Value == "Heading1"), "table and heading");
            }
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    /// <summary>Downloads the real speech model (490 MB), so it only runs when asked: RAINEXA_VOICE_TEST=folder.</summary>
    public static async Task TestRealEarsOnThisPc()
    {
        if (Environment.GetEnvironmentVariable("RAINEXA_VOICE_TEST") is not { Length: > 0 } folder) return;
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        await VoiceModels.InstallAsync(folder, [VoiceModels.Ears], http, null, CancellationToken.None);
        using var source = typeof(VoiceAndCliTests).Assembly.GetManifestResourceStream("frase.pcm")!;
        using var pcm = new MemoryStream();
        source.CopyTo(pcm);
        using var ears = new LocalEars(folder, ["Rainexa"]);
        ears.Transcribe(pcm.ToArray());
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var heard = ears.Transcribe(pcm.ToArray());
        Console.WriteLine($"     heard \"{heard}\" in {clock.ElapsedMilliseconds} ms");
        Check(VoiceControl.ExtractCommand(heard, "rainexa") is { } command && command.Contains("parte você está", StringComparison.Ordinal), heard);
    }

    public static async Task TestStandingRules()
    {
        var talk = new Talk();
        var rules = new List<string>();
        talk.Conversation.RuleGiven += rules.Add;
        await talk.Hear("faz o curso");
        talk.Router.Enqueue("""{"kind":"rule","text":"Salvar os PDFs na pasta Estudos","say":""}""");
        await talk.Hear("de agora em diante salva sempre os PDFs na pasta Estudos");
        Check(rules is ["Salvar os PDFs na pasta Estudos"] && talk.Started[0].Task.Current.Text.Contains("Estudos", StringComparison.Ordinal), "kept, and used right away");
        Check(ScreenAgent.SystemPrompt(false, rules[0]).Contains("standing rules", StringComparison.Ordinal) && !ScreenAgent.SystemPrompt(false).Contains("standing rules", StringComparison.Ordinal), "in the prompt");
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

    public static async Task TestActsBeforeTheReplyEnds()
    {
        var environment = new FakeDesktop();
        var asked = 0;
        var early = -1;
        LlmTransport transport = async (request, ct) =>
        {
            if (asked++ > 0) return CliReply("""{"say":"Pronto","status":"done","actions":[]}""");
            const string reply = """{"say":"Abro \"tudo\", já","status":"continue","actions":[{"type":"type_text","value":"a}]\"b"},{"type":"open_app","value":"dois"}],"memory":"m"}""";
            foreach (var c in reply)
            {
                request.OnText!(c.ToString());
                if (c == '}' && early < 1) { await Task.Delay(60, ct); early = environment.Done.Count; }
            }

            return CliReply(reply);
        };
        var state = new AgentState();
        var result = await new ScreenAgent(environment, transport, new AgentOptions(true, false, 5, "m", 10, "", "http://x")).RunAsync(new LiveTask("t"), state, CancellationToken.None);
        Check(result.Completed && early == 1 && environment.Done.Count == 2 && state.Memory == "m", $"acted while the reply was being written: {early}/{environment.Done.Count} {result.Message}");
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

    public static async Task TestClaudeSessionTriesAgain()
    {
        if (OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("ff-test-").FullName;
        var tool = Path.Combine(folder, "claude");
        try
        {
            // The first start closes without a word, the second one answers.
            File.WriteAllText(tool, $"#!/bin/sh\nread -r l\nif [ ! -e '{folder}/x' ]; then touch '{folder}/x'; echo 'sem memoria' >&2; exit 3; fi\necho '{{\"type\":\"result\",\"is_error\":false,\"result\":\"ok\"}}'\nread -r l\n");
            File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            using (var session = new ClaudeSession(tool, "haiku"))
            {
                var answer = await session.SendAsync(Request("a"), CancellationToken.None);
                Check(answer.StatusCode == 200, "asked again by itself");
            }

            File.WriteAllText(tool, "#!/bin/sh\nread -r l\necho 'sem memoria' >&2\nexit 3\n");
            using var broken = new ClaudeSession(tool, "haiku");
            var failed = await broken.SendAsync(Request("a"), CancellationToken.None);
            var why = (string)JsonNode.Parse(failed.Body)!["error"]!["message"]!;
            Check(failed.StatusCode == 502 && why.Contains("código 3, sem memoria", StringComparison.Ordinal), "says why: " + why);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    public static async Task TestOrderSurvivesBrokenRouter()
    {
        var said = new List<string>();
        var talk = new Conversation(
            async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return new AgentResult(true, "", 0, 0); },
            (_, _, _) => throw new VoicePlanException("fechou"),
            said.Add);
        await talk.HearAsync("faça o curso");
        var course = talk.Current!;
        await talk.HearAsync("cria uma pasta na área de trabalho");
        Check(talk.Current == course && course.Task.Current.Text.Contains("cria uma pasta", StringComparison.Ordinal), "the running task gets the order");
        await talk.HearAsync("para");
        await talk.HearAsync("abre meu e-mail e lê o último");
        Check(talk.Current is { } mail && mail != course && talk.Paused.Single() == course, "with nothing running it starts");
        talk.Drop(talk.Current!);
    }

    public static async Task TestDiaryTellsWhatHappenedWithoutTypedText()
    {
        var folder = Directory.CreateTempSubdirectory("ff-test-").FullName;
        Diary.File = Path.Combine(folder, "diario.txt");
        try
        {
            await new ScreenAgent(new FakeDesktop(), Replies(
                """{"say":"entrando","status":"continue","actions":[{"type":"type_text","value":"segredo123"},{"type":"listen","value":"90"}]}""",
                """{"say":"pronto","status":"done","actions":[]}"""), Options(true)).RunAsync("entra no site", CancellationToken.None);
            var text = File.ReadAllText(Diary.File);
            Check(text.Contains("Ouvir o áudio por 90 s -> ok", StringComparison.Ordinal) && !text.Contains("segredo123", StringComparison.Ordinal), text);
        }
        finally
        {
            Diary.File = null;
            Directory.Delete(folder, true);
        }
    }

    public static async Task TestNotesAskedAreWritten()
    {
        var desktop = new FakeDesktop();
        var state = new AgentState();
        var result = await new ScreenAgent(desktop, Replies(
            """{"say":"pronto","status":"done","actions":[]}""",
            """{"say":"ouvindo","status":"continue","actions":[{"type":"listen","value":"90"},{"type":"note","value":"# Aula 1"}]}""",
            """{"say":"pronto","status":"done","actions":[]}"""), Options(true)).RunAsync(new LiveTask("faça o curso e vá anotando no Word"), state, CancellationToken.None);
        Check(result.Completed && state is { Notes: 1, ListenedSeconds: 90 }, $"not done without notes: {result.Message} {state.Notes} {state.ListenedSeconds}");
    }

    private static LlmResponse CliReply(string content) => new(200, Encoding.UTF8.GetBytes(new JsonObject
    {
        ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = content } }),
    }.ToJsonString()));

    public static void TestClaudeIsDefaultAndOldSettingsMigrate()
    {
        Check(new RaiNexa.Core.Settings.AppSettings().AiProvider == "claude", "default");
        var old = new RaiNexa.Core.Settings.AppSettings { SchemaVersion = 1, AiProvider = "api" };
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
