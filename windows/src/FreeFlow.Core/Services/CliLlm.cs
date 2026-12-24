using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FreeFlow.Core.Services;

/// <summary>Where text requests (cleanup, Edit Mode, voice commands) are sent.</summary>
public static class AiProviders
{
    public const string Api = "api";
    public const string Claude = "claude";
    public const string Codex = "codex";

    public static string Normalize(string? value) => value is Claude or Codex ? value : Api;
}

/// <summary>
/// Sends chat requests through the official Claude Code or Codex command line tool, which uses
/// whatever account the user signed in to. FreeFlow never reads or stores those credentials.
/// Prompts travel over stdin only, so dictated text can never become a command-line argument.
/// </summary>
public static class CliLlm
{
    private static readonly Regex SafeModel = new(@"^[A-Za-z0-9._:\-\[\]]{1,80}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public const double MinimumTimeoutSeconds = 60;

    public static LlmTransport Transport(string provider, string model, string? executablePath = null) =>
        (request, ct) => SendAsync(provider, model, executablePath ?? Locate(provider), request, ct);

    /// <summary>Finds claude / codex on PATH and in the usual Windows install folders.</summary>
    public static string? Locate(string provider)
    {
        var name = provider == AiProviders.Codex ? "codex" : "claude";
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));
        folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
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

    /// <summary>Splits a chat-completions body into system and user text. Images are not forwarded.</summary>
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
    public static IReadOnlyList<string> Arguments(string provider, string model, string systemPromptFile, string outputFile)
    {
        var args = new List<string>();
        if (provider == AiProviders.Codex)
        {
            args.AddRange(["exec", "--skip-git-repo-check", "--ephemeral", "--ignore-user-config", "--ignore-rules",
                "--sandbox", "read-only", "--web-search", "disabled", "--color", "never"]);
            foreach (var feature in new[] { "shell_tool", "unified_exec", "apps", "plugins", "hooks", "browser_use", "computer_use", "image_generation", "multi_agent" })
            {
                args.AddRange(["--disable", feature]);
            }

            if (SafeModel.IsMatch(model)) args.AddRange(["--model", model]);
            args.AddRange(["--output-last-message", outputFile, "-"]);
        }
        else
        {
            args.AddRange(["-p", "--output-format", "text", "--tools", "", "--strict-mcp-config", "--setting-sources", "",
                "--disable-slash-commands", "--no-session-persistence", "--system-prompt-file", systemPromptFile]);
            if (SafeModel.IsMatch(model)) args.AddRange(["--model", model]);
        }

        return args;
    }

    private static async Task<LlmResponse> SendAsync(string provider, string model, string? executable, LlmRequest request, CancellationToken ct)
    {
        var toolName = provider == AiProviders.Codex ? "Codex" : "Claude Code";
        if (executable is null) return Error(500, $"{toolName} was not found. Install it and sign in, then try again.");
        if (request.JsonBody is null) return Error(500, "Unsupported request.");

        var work = Directory.CreateTempSubdirectory("freeflow-ai-").FullName;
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
            var (exitCode, output, error) = await RunAsync(executable, Arguments(provider, model, systemFile, outputFile), work, input, ct).ConfigureAwait(false);
            if (exitCode != 0)
            {
                var detail = (error.Trim().Length != 0 ? error : output).Trim();
                if (detail.Length > 300) detail = detail[^300..];
                return Error(502, $"{toolName} failed (exit {exitCode}): {detail}");
            }

            if (provider == AiProviders.Codex) output = File.Exists(outputFile) ? await File.ReadAllTextAsync(outputFile, ct).ConfigureAwait(false) : "";
            var json = new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = output.Trim() } }) };
            return new LlmResponse(200, Encoding.UTF8.GetBytes(json.ToJsonString()));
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

    private static LlmResponse Error(int status, string message) =>
        new(status, Encoding.UTF8.GetBytes(new JsonObject { ["error"] = new JsonObject { ["message"] = message } }.ToJsonString()));

    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        string executable, IReadOnlyList<string> arguments, string workingDirectory, string input, CancellationToken ct)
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
        foreach (var variable in new[] { "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "OPENAI_API_KEY", "CODEX_API_KEY" }) start.Environment.Remove(variable);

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
