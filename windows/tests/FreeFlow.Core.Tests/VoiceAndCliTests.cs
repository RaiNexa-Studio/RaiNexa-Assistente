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

    private static void Rejects(string json, bool powerShell = false)
    {
        try { VoiceControl.ParsePlan(json, powerShell); }
        catch (VoicePlanException) { return; }
        throw new InvalidOperationException("accepted: " + json);
    }

    private static string Plan(string type, string value) =>
        new JsonObject { ["summary"] = "x", ["actions"] = new JsonArray(new JsonObject { ["type"] = type, ["value"] = value }) }.ToJsonString();

    public static void TestWakeWord()
    {
        Check(VoiceControl.ExtractCommand("Computador, abra o bloco de notas.", "computador") == "abra o bloco de notas.", "basic");
        Check(VoiceControl.ExtractCommand("assistente abra", "Assistênte") == "abra", "accents");
        Check(VoiceControl.ExtractCommand("Computadores são caros", "computador") is null, "longer word");
        Check(VoiceControl.ExtractCommand("meu computador quebrou", "computador") is null, "middle");
        Check(VoiceControl.ExtractCommand("Computador.", "computador") is null, "empty");
    }

    public static void TestPlanParsing()
    {
        var plan = VoiceControl.ParsePlan("```json\n" + Plan("open_app", "Notepad") + "\n```", false);
        Check(plan.Actions is [{ Kind: VoiceActionKind.OpenApp, Value: "Notepad" }], "fenced json");
        Check(VoiceControl.ParsePlan("{\"actions\":[{\"type\":\"wait\",\"value\":500}]}", false).Actions.Count == 1, "numeric wait");
    }

    public static void TestPlanRejections()
    {
        Rejects("não sei");
        Rejects(Plan("format_disk", "c"));
        Rejects(Plan("powershell", "Get-Date"));
        Rejects(Plan("open_url", "file:///c:/windows/system32/cmd.exe"));
        Rejects(Plan("open_app", "C:\\temp\\x.exe"));
        Rejects(Plan("press_keys", "win+r"));
        Rejects(Plan("press_keys", "ctrl+banana"));
        Rejects(Plan("wait", "999999"));
        var many = string.Join(",", Enumerable.Repeat("{\"type\":\"wait\",\"value\":\"1\"}", 11));
        Rejects("{\"actions\":[" + many + "]}");
        Check(VoiceControl.ParsePlan(Plan("powershell", "Get-Date"), true).Actions.Count == 1, "allowed powershell");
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

    public static async Task TestPlannerSurfacesProviderError()
    {
        LlmTransport failing = (_, _) => Task.FromResult(new LlmResponse(500, Encoding.UTF8.GetBytes("{\"error\":{\"message\":\"Claude Code was not found.\"}}")));
        try
        {
            await VoiceControl.PlanAsync("abra", null, null, [], false, "", "https://api.groq.com/openai/v1", "m", failing, 5, CancellationToken.None);
        }
        catch (VoicePlanException ex) when (ex.Message.Contains("not found", StringComparison.Ordinal))
        {
            return;
        }

        throw new InvalidOperationException("expected a readable error");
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
