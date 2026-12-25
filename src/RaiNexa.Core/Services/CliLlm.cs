using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RaiNexa.Core.Services;

/// <summary>Where text requests (cleanup, Edit Mode, voice commands) are sent.</summary>
public static class AiProviders
{
    public const string Api = "api";
    public const string Claude = "claude";
    public const string Codex = "codex";

    /// <summary>Google AI Studio API key. Google forbids other programs from using the Gemini CLI sign-in.</summary>
    public const string Gemini = "gemini";
    public const string GeminiBaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai";
    public const string GeminiDefaultModel = "gemini-flash-latest";

    public const string Grok = "grok";

    /// <summary>Any service that speaks the OpenAI chat format, on the internet or on this PC: address, key and model given by the user.</summary>
    public const string Other = "other";
    public static readonly IReadOnlyList<string> KnownAddresses =
        ["https://openrouter.ai/api/v1", "https://api.mistral.ai/v1", "http://localhost:11434/v1", "http://localhost:1234/v1"];

    /// <summary>Those used through the company's own program and the user's plan.</summary>
    public static readonly IReadOnlyList<string> WithSignIn = [Claude, Codex, Grok];

    public static bool HasSignIn(string provider) => WithSignIn.Contains(provider);

    /// <summary>The name the user knows.</summary>
    public static string Name(string provider) => provider switch
    {
        Codex => "ChatGPT",
        Grok => "Grok",
        Gemini => "Gemini",
        Api => "Groq",
        Other => "Outra IA",
        _ => "Claude",
    };

    public static string Normalize(string? value) => value is Claude or Codex or Grok or Gemini or Other ? value : Api;
}

/// <summary>
/// Sends chat requests through the official Claude Code or Codex command line tool, which uses
/// whatever account the user signed in to. RaiNexa never reads or stores those credentials.
/// Prompts travel over stdin only, so dictated text can never become a command-line argument.
/// </summary>
public static class CliLlm
{
    private static readonly Regex SafeModel = new(@"^[A-Za-z0-9._:\-\[\]]{1,80}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public const double MinimumTimeoutSeconds = 60;

    public static LlmTransport Transport(string provider, string model, string? executablePath = null, string effort = "") =>
        provider == AiProviders.Grok
            ? (executablePath ?? Locate(provider)) is { } grok ? GrokAgent.Transport(grok, model, effort) : (_, _) => Task.FromResult(Error(500, "O Grok não está instalado."))
            : (request, ct) => SendAsync(provider, model, effort, executablePath ?? Locate(provider), request, ct);

    internal static bool IsSafeModel(string model) => SafeModel.IsMatch(model);

    /// <summary>Finds claude / codex on PATH and in the usual Windows install folders.</summary>
    public static string? Locate(string provider)
    {
        var name = provider switch { AiProviders.Codex => "codex", AiProviders.Grok => "grok", _ => "claude" };
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));
        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "OpenAI", "Codex", "bin"));
        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".grok", "bin"));
        // Installed while RaiNexa was open: this process still has the old PATH.
        if (OperatingSystem.IsWindows()) folders.AddRange((Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".cmd"] : [""];
        foreach (var folder in folders)
        {
            foreach (var extension in extensions)
            {
                var candidate = Path.Combine(folder.Trim('"'), name + extension);
                if (Path.IsPathFullyQualified(candidate) && File.Exists(candidate)) return candidate;
            }
        }

        return null;
    }

    /// <summary>Base64 JPEG/PNG images attached to the user messages as data URLs.</summary>
    public static IReadOnlyList<(string MediaType, string Base64)> Images(JsonObject body)
    {
        var images = new List<(string, string)>();
        foreach (var message in body["messages"] as JsonArray ?? [])
        {
            foreach (var part in message?["content"] as JsonArray ?? [])
            {
                var url = LlmApiTransport.StringValue(part?["image_url"]?["url"]);
                var comma = url?.IndexOf(";base64,", StringComparison.Ordinal) ?? -1;
                if (url is null || comma < 0 || !url.StartsWith("data:", StringComparison.Ordinal)) continue;
                images.Add((url[5..comma], url[(comma + 8)..]));
            }
        }

        return images;
    }

    /// <summary>One stream-json user message: how Claude Code takes images on stdin.</summary>
    public static string ClaudeStreamInput(string user, IReadOnlyList<(string MediaType, string Base64)> images)
    {
        var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = user });
        foreach (var (mediaType, data) in images)
        {
            content.Add((JsonNode)new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = mediaType, ["data"] = data } });
        }

        return new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = content } }.ToJsonString() + "\n";
    }

    private static string? ClaudeStreamResult(string output)
    {
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (System.Text.Json.Nodes.JsonNode.Parse(line) is JsonObject o && LlmApiTransport.StringValue(o["type"]) == "result")
                {
                    return LlmApiTransport.StringValue(o["result"]);
                }
            }
            catch (System.Text.Json.JsonException) { }
        }

        return null;
    }

    /// <summary>Splits a chat-completions body into system and user text.</summary>
    public static (string System, string User) SplitMessages(JsonObject body)
    {
        var system = new StringBuilder();
        var user = new StringBuilder();
        foreach (var message in body["messages"] as JsonArray ?? [])
        {
            var target = LlmApiTransport.StringValue(message?["role"]) == "system" ? system : user;
            var content = message?["content"];
            if (LlmApiTransport.StringValue(content) is { } text)
            {
                target.AppendLine(text);
            }
            else if (content is JsonArray parts)
            {
                foreach (var part in parts)
                {
                    if (LlmApiTransport.StringValue(part?["text"]) is { } partText) target.AppendLine(partText);
                }
            }
        }

        return (system.ToString().Trim(), user.ToString().Trim());
    }

    /// <summary>Arguments that turn each tool into a plain text model: no tools, no user plugins or hooks.</summary>
    public static IReadOnlyList<string> Arguments(string provider, string model, string systemPromptFile, string outputFile, IReadOnlyList<string>? imageFiles = null, string effort = "")
    {
        var args = new List<string>();
        effort = Accounts.NormalizeEffort(effort);
        if (provider == AiProviders.Codex)
        {
            args.AddRange(["exec", "--skip-git-repo-check", "--ephemeral", "--ignore-user-config", "--ignore-rules",
                "--sandbox", "read-only", "--web-search", "disabled", "--color", "never"]);
            foreach (var feature in new[] { "shell_tool", "unified_exec", "apps", "plugins", "hooks", "browser_use", "computer_use", "image_generation", "multi_agent" })
            {
                args.AddRange(["--disable", feature]);
            }

            if (SafeModel.IsMatch(model)) args.AddRange(["--model", model]);
            if (effort.Length != 0) args.AddRange(["-c", "model_reasoning_effort=" + effort]);
            foreach (var image in imageFiles ?? []) args.AddRange(["--image", image]);
            args.AddRange(["--output-last-message", outputFile, "-"]);
        }
        else
        {
            args.AddRange(["-p", "--output-format", "text", "--tools", "", "--strict-mcp-config", "--setting-sources", "",
                "--disable-slash-commands", "--no-session-persistence", "--system-prompt-file", systemPromptFile]);
            if (SafeModel.IsMatch(model)) args.AddRange(["--model", model]);
            if (effort.Length != 0) args.AddRange(["--effort", effort]);
            if (imageFiles is { Count: > 0 })
            {
                args[args.IndexOf("text")] = "stream-json";
                args.AddRange(["--input-format", "stream-json", "--verbose"]);
            }
        }

        return args;
    }

    private static async Task<LlmResponse> SendAsync(string provider, string model, string effort, string? executable, LlmRequest request, CancellationToken ct)
    {
        var toolName = provider == AiProviders.Codex ? "Codex" : "Claude Code";
        if (executable is null) return Error(500, $"{toolName} was not found. Install it and sign in, then try again.");
        if (request.JsonBody is null) return Error(500, "Unsupported request.");

        var work = Directory.CreateTempSubdirectory("rainexa-ai-").FullName;
        try
        {
            var (system, user) = SplitMessages(request.JsonBody);
            var systemFile = Path.Combine(work, "system.txt");
            var outputFile = Path.Combine(work, "output.txt");
            await File.WriteAllTextAsync(systemFile, system, ct).ConfigureAwait(false);
            // Codex has no system prompt option, so both parts travel together.
            var input = provider == AiProviders.Codex
                ? "Follow these instructions exactly and reply with the result only.\n\n" + system + "\n\n---\n\n" + user
                : user;
            var images = Images(request.JsonBody);
            var imageFiles = new List<string>();
            foreach (var (mediaType, data) in images)
            {
                var file = Path.Combine(work, $"screen{imageFiles.Count}.{(mediaType == "image/png" ? "png" : "jpg")}");
                await File.WriteAllBytesAsync(file, Convert.FromBase64String(data), ct).ConfigureAwait(false);
                imageFiles.Add(file);
            }

            var claudeImages = provider != AiProviders.Codex && images.Count > 0;
            if (claudeImages) input = ClaudeStreamInput(user, images);
            var (exitCode, output, error) = await RunAsync(executable, Arguments(provider, model, systemFile, outputFile, imageFiles, effort), work, input, ct).ConfigureAwait(false);
            if (exitCode != 0)
            {
                var detail = (error.Trim().Length != 0 ? error : output).Trim();
                if (detail.Length > 300) detail = detail[^300..];
                return Error(502, $"{toolName} failed (exit {exitCode}): {detail}");
            }

            if (claudeImages) output = ClaudeStreamResult(output) ?? "";
            if (provider == AiProviders.Codex) output = File.Exists(outputFile) ? await File.ReadAllTextAsync(outputFile, ct).ConfigureAwait(false) : "";
            return Success(output);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return Error(500, $"Could not start {toolName}: {ex.Message}");
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static LlmResponse Success(string text) => new(200, Encoding.UTF8.GetBytes(new JsonObject
    {
        ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = text.Trim() } }),
    }.ToJsonString()));

    internal static LlmResponse Error(int status, string message) =>
        new(status, Encoding.UTF8.GetBytes(new JsonObject { ["error"] = new JsonObject { ["message"] = message } }.ToJsonString()));

    internal static LlmResponse LimitReached(string message, DateTimeOffset until) =>
        new(429, Encoding.UTF8.GetBytes(new JsonObject { ["error"] = new JsonObject { ["message"] = message, ["resets_at"] = until.ToUnixTimeSeconds() } }.ToJsonString()));

    internal static ProcessStartInfo StartInfo(string executable, IReadOnlyList<string> arguments, string workingDirectory)
    {
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
        };
        if (executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            // npm installs are batch files. Every argument is fixed text, a validated model name or our own temp path.
            start.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            start.Arguments = "/d /s /c \"\"" + executable + "\" " + string.Join(' ', arguments.Select(a => "\"" + a + "\"")) + "\"";
        }
        else
        {
            start.FileName = executable;
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
        }

        // Use the signed-in subscription, not an API key that happens to be in the environment.
        foreach (var variable in new[] { "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "OPENAI_API_KEY", "CODEX_API_KEY", "XAI_API_KEY" }) start.Environment.Remove(variable);
        return start;
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        string executable, IReadOnlyList<string> arguments, string workingDirectory, string input, CancellationToken ct)
    {
        var start = StartInfo(executable, arguments, workingDirectory);
        using var process = Process.Start(start) ?? throw new System.ComponentModel.Win32Exception("The process did not start.");
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        try
        {
            try
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), ct).ConfigureAwait(false);
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // The tool exited early; its exit code and stderr explain why.
            }

            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            throw;
        }
    }
}
