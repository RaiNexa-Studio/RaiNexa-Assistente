using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RaiNexa.Core.Services;

/// <param name="Used">0 to 1.</param>
public sealed record UsageLimit(string Name, double Used, DateTimeOffset? Resets)
{
    private static readonly CultureInfo Brazil = CultureInfo.GetCultureInfo("pt-BR");

    public string Percent => Math.Round(Used * 100).ToString(CultureInfo.InvariantCulture) + "%";

    public static string Hour(DateTimeOffset when)
    {
        var local = when.ToLocalTime();
        return local.Date == DateTime.Today ? "às " + local.ToString("HH:mm", Brazil) : local.ToString("ddd dd/MM 'às' HH:mm", Brazil);
    }

    public override string ToString() => $"{Name}: {Percent} usado" + (Resets is { } r ? ", renova " + Hour(r) : "");
}

/// <param name="Efforts">Empty when it cannot be chosen for this model.</param>
public sealed record AiModel(string Id, string Title, IReadOnlyList<string> Efforts);

public sealed record Account(bool Installed, bool SignedIn, string Plan, IReadOnlyList<UsageLimit> Limits, DateTime? LimitsAt)
{
    public static readonly Account Unknown = new(false, false, "", [], null);
}

/// <summary>
/// The user's Claude and ChatGPT plans, seen only through the official programs of each company: they do the sign-in,
/// in their own window and the browser, and keep the credentials. RaiNexa never sees a password or a token.
/// </summary>
public static class Accounts
{
    private static readonly ConcurrentDictionary<string, Account> Known = new();

    /// <summary>Something new about an account; may come from any thread.</summary>
    public static event Action<string>? Changed;

    public static Account Of(string provider) => Known.GetValueOrDefault(provider, Account.Unknown);

    public static readonly IReadOnlyList<string> UsualEfforts = ["low", "medium", "high", "xhigh", "max"];

    /// <summary>Until the account tells which models it has.</summary>
    private static readonly ConcurrentDictionary<string, IReadOnlyList<AiModel>> KnownModels = new()
    {
        [AiProviders.Claude] =
        [
            Claude("sonnet", "Sonnet mais novo"), Claude("claude-sonnet-5-5", "Sonnet 5.5"), Claude("opus", "Opus mais novo"),
            Claude("fable", "Fable mais novo"), Claude("haiku", "Haiku mais novo"),
        ],
    };

    /// <summary>Every model this account may use, as its own program lists them.</summary>
    public static IReadOnlyList<AiModel> Models(string provider) => KnownModels.GetValueOrDefault(provider, []);

    private static AiModel Claude(string id, string name, IReadOnlyList<string>? efforts = null) => new(id, name + name.Split(' ')[0] switch
    {
        "Haiku" => ": rápido, o que menos gasta",
        "Sonnet" => ": equilíbrio",
        "Opus" => ": mais caprichoso, gasta mais",
        "Fable" => ": o mais forte, gasta muito",
        _ => "",
    }, efforts ?? UsualEfforts);

    public static string NormalizeEffort(string? effort) => effort is not null && UsualEfforts.Contains(effort) ? effort : "";

    private static void Set(string provider, Func<Account, Account> change)
    {
        Known.AddOrUpdate(provider, _ => change(Account.Unknown), (_, old) => change(old));
        Changed?.Invoke(provider);
    }

    // MARK: Claude

    /// <summary>Claude Code tells how much of the plan was used with every answer.</summary>
    public static DateTimeOffset? HearLimits(JsonObject? info)
    {
        if (info is null) return null;
        var limits = new List<UsageLimit>();
        foreach (var (name, window) in info["unifiedWindows"] as JsonObject ?? [])
        {
            if (Number(window?["utilization"]) is { } used) limits.Add(new UsageLimit(ClaudeName(name), used, Time(window!["resetsAt"])));
        }

        if (limits.Count == 0 && Number(info["utilization"]) is { } only) limits.Add(new UsageLimit(ClaudeName(LlmApiTransport.StringValue(info["rateLimitType"]) ?? ""), only, Time(info["resetsAt"])));
        if (limits.Count != 0) Set(AiProviders.Claude, a => a with { Installed = true, SignedIn = true, Limits = limits, LimitsAt = DateTime.Now });
        return LlmApiTransport.StringValue(info["status"]) == "rejected" ? Time(info["resetsAt"]) ?? DateTimeOffset.Now.AddMinutes(30) : null;
    }

    private static string ClaudeName(string window) => window switch
    {
        "five_hour" => "Sessão de 5 horas",
        "seven_day" => "Semana",
        "seven_day_opus" => "Semana (Opus)",
        "seven_day_sonnet" => "Semana (Sonnet)",
        _ => window.Replace('_', ' '),
    };

    private static double? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<double>(out var n) ? n : null;

    private static DateTimeOffset? Time(JsonNode? node) => Number(node) is { } seconds and > 0 ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : null;

    // MARK: Reading

    /// <param name="askLimits">For Claude the limits come only with an answer, so this sends a very small question.</param>
    public static async Task<Account> RefreshAsync(string provider, bool askLimits, CancellationToken ct, string? executable = null)
    {
        if ((executable ?? CliLlm.Locate(provider)) is not { } tool)
        {
            Set(provider, _ => Account.Unknown);
            return Of(provider);
        }

        using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
        patience.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            if (provider == AiProviders.Codex) await ReadCodexAsync(tool, patience.Token).ConfigureAwait(false);
            else if (provider == AiProviders.Grok) await ReadGrokAsync(tool, patience.Token).ConfigureAwait(false);
            else await ReadClaudeAsync(tool, askLimits, patience.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or JsonException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            Voice.Diary.Add($"Não consegui ver a conta ({provider}): {ex.Message}");
            Set(provider, a => a with { Installed = true });
        }

        return Of(provider);
    }

    private static async Task ReadClaudeAsync(string tool, bool askLimits, CancellationToken ct)
    {
        var output = "";
        await TalkAsync(tool, ["auth", "status"], null, line => { output += line + "\n"; return false; }, ct).ConfigureAwait(false);
        var first = output.IndexOf('{', StringComparison.Ordinal);
        var last = output.LastIndexOf('}');
        var status = first >= 0 && last > first ? JsonNode.Parse(output[first..(last + 1)]) as JsonObject : null;
        var signedIn = status?["loggedIn"] is JsonValue v && v.TryGetValue<bool>(out var yes) && yes;
        var plan = LlmApiTransport.StringValue(status?["subscriptionType"]) ?? "";
        Set(AiProviders.Claude, a => a with { Installed = true, SignedIn = signedIn, Plan = plan, Limits = signedIn ? a.Limits : [], LimitsAt = signedIn ? a.LimitsAt : null });
        if (!signedIn) return;
        await ReadClaudeModelsAsync(tool, ct).ConfigureAwait(false);
        if (!askLimits) return;
        using var session = new ClaudeSession(tool, "haiku", effort: "low");
        await session.SendAsync(new LlmRequest
        {
            Url = new Uri("https://localhost/"),
            JsonBody = new JsonObject
            {
                ["messages"] = new JsonArray(
                    new JsonObject { ["role"] = "system", ["content"] = "Reply with ok only." },
                    new JsonObject { ["role"] = "user", ["content"] = "ok?" }),
            },
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Claude Code answers this by itself, without using the plan.</summary>
    private static async Task ReadClaudeModelsAsync(string tool, CancellationToken ct)
    {
        JsonArray? list = null;
        await TalkAsync(tool, ["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--tools", "", "--strict-mcp-config", "--setting-sources", "", "--no-session-persistence"],
            ["""{"type":"control_request","request_id":"1","request":{"subtype":"initialize"}}"""],
            line =>
            {
                if (JsonNode.Parse(line) is not JsonObject o || LlmApiTransport.StringValue(o["type"]) != "control_response") return false;
                list = o["response"]?["response"]?["models"] as JsonArray;
                return true;
            }, ct).ConfigureAwait(false);
        var models = new List<AiModel>();
        foreach (var model in list ?? [])
        {
            if (LlmApiTransport.StringValue(model?["value"]) is not { } id || id == "default") continue;
            models.Add(Claude(id, LlmApiTransport.StringValue(model!["displayName"]) ?? id, Efforts(model["supportedEffortLevels"], e => e)));
        }

        if (models.Count == 0) return;
        KnownModels[AiProviders.Claude] = models;
        Changed?.Invoke(AiProviders.Claude);
    }

    private static List<string> Efforts(JsonNode? list, Func<JsonNode?, JsonNode?> name) =>
        (list as JsonArray ?? []).Select(e => LlmApiTransport.StringValue(name(e)) ?? "").Where(UsualEfforts.Contains).ToList();

    private static async Task ReadGrokAsync(string tool, CancellationToken ct)
    {
        using var grok = new GrokAgent(tool);
        var about = await grok.DescribeAsync(ct).ConfigureAwait(false);
        var models = new List<AiModel>();
        foreach (var model in about?["_meta"]?["modelState"]?["availableModels"] as JsonArray ?? [])
        {
            if (LlmApiTransport.StringValue(model?["modelId"]) is { } id) models.Add(new AiModel(id, LlmApiTransport.StringValue(model!["name"]) ?? id, Efforts(model["_meta"]?["reasoningEfforts"], e => e?["id"])));
        }

        if (models.Count != 0) KnownModels[AiProviders.Grok] = models;
        var signedIn = true;
        try { await grok.NewSessionAsync("", ct).ConfigureAwait(false); }
        catch (GrokAgent.SignedOutException) { signedIn = false; }
        Set(AiProviders.Grok, _ => new Account(true, signedIn, "", [], null));
    }

    /// <summary>Codex answers these questions itself, without using the plan.</summary>
    private static async Task ReadCodexAsync(string tool, CancellationToken ct)
    {
        var answers = new Dictionary<int, JsonNode?>();
        await TalkAsync(tool, ["app-server"],
        [
            """{"id":0,"method":"initialize","params":{"clientInfo":{"name":"rainexa","title":"RaiNexa","version":"0.5"}}}""",
            """{"method":"initialized"}""",
            """{"id":1,"method":"account/read","params":{}}""",
            """{"id":2,"method":"account/rateLimits/read","params":{}}""",
            """{"id":3,"method":"model/list","params":{}}""",
        ], line =>
        {
            if (JsonNode.Parse(line) is JsonObject o && o["id"] is JsonValue id && id.TryGetValue<int>(out var n)) answers[n] = o["result"];
            return answers.ContainsKey(1) && answers.ContainsKey(2) && answers.ContainsKey(3);
        }, ct).ConfigureAwait(false);

        var account = answers.GetValueOrDefault(1)?["account"] as JsonObject;
        var limits = new List<UsageLimit>();
        foreach (var key in new[] { "primary", "secondary" })
        {
            if (answers.GetValueOrDefault(2)?["rateLimits"]?[key] is not JsonObject window || Number(window["usedPercent"]) is not { } used) continue;
            limits.Add(new UsageLimit(CodexName(Number(window["windowDurationMins"])), used / 100, Time(window["resetsAt"])));
        }

        var models = new List<AiModel>();
        foreach (var model in answers.GetValueOrDefault(3)?["data"] as JsonArray ?? [])
        {
            if (LlmApiTransport.StringValue(model?["id"]) is not { } id || (model!["inputModalities"] is JsonArray seen && seen.All(m => LlmApiTransport.StringValue(m) != "image"))) continue;
            models.Add(new AiModel(id, LlmApiTransport.StringValue(model["displayName"]) ?? id, Efforts(model["supportedReasoningEfforts"], e => e?["reasoningEffort"])));
        }

        if (models.Count != 0) KnownModels[AiProviders.Codex] = models;
        Set(AiProviders.Codex, _ => new Account(true, account is not null, LlmApiTransport.StringValue(account?["planType"]) ?? "", limits, limits.Count != 0 ? DateTime.Now : null));
    }

    private static string CodexName(double? minutes) => minutes switch
    {
        null => "Limite",
        10080 => "Semana",
        >= 1440 => $"{Math.Round(minutes.Value / 1440)} dias",
        _ => $"Sessão de {Math.Round(minutes.Value / 60)} horas",
    };

    /// <summary>Runs a tool without a window and reads its lines, until one is enough or it ends.</summary>
    private static async Task TalkAsync(string tool, IReadOnlyList<string> arguments, IReadOnlyList<string>? input, Func<string, bool> enough, CancellationToken ct)
    {
        using var process = Process.Start(CliLlm.StartInfo(tool, arguments, Path.GetTempPath())) ?? throw new InvalidOperationException("O programa não abriu.");
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        try
        {
            foreach (var line in input ?? []) await process.StandardInput.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
            if (input is null) process.StandardInput.Close();
            while (await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (enough(line)) break;
            }
        }
        finally
        {
            try { if (!process.HasExited && input is not null) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    // MARK: Signing in

    /// <summary>
    /// The PowerShell line that installs the official program when it is missing and opens its own sign-in,
    /// in a window the user sees. The install lines are the ones each company publishes.
    /// </summary>
    public static string SignInScript(string provider, string? executable)
    {
        var name = AiProviders.Name(provider);
        var (installed, page, login) = provider switch
        {
            AiProviders.Codex => (@"$env:LOCALAPPDATA\Programs\OpenAI\Codex\bin\codex.exe", "https://chatgpt.com/codex/install.ps1", "login"),
            AiProviders.Grok => (@"$env:USERPROFILE\.grok\bin\grok.exe", "https://x.ai/cli/install.ps1", "login"),
            _ => (@"$env:USERPROFILE\.local\bin\claude.exe", "https://claude.ai/install.ps1", "auth login"),
        };
        var tool = executable is null ? "\"" + installed + "\"" : "'" + executable.Replace("'", "''", StringComparison.Ordinal) + "'";
        var install = executable is not null ? "" : $"Write-Host 'Instalando o programa oficial do {name}. Pode demorar alguns minutos.'; irm {page} | iex; ";
        return "$ErrorActionPreference='Continue'; " + install
            + $"Write-Host 'Vou abrir o navegador pra voce entrar na sua conta do {name}. Deixe esta janela aberta ate terminar.'; "
            + $"& {tool} {login}; "
            + "if ($LASTEXITCODE -ne 0) { Read-Host 'Nao deu certo. Tire uma foto desta janela e aperte Enter' }";
    }

    public static async Task SignInAsync(string provider, CancellationToken ct)
    {
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = true };
        foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", SignInScript(provider, CliLlm.Locate(provider)) }) start.ArgumentList.Add(argument);
        using var window = Process.Start(start) ?? throw new InvalidOperationException("Não consegui abrir a janela de login.");
        await window.WaitForExitAsync(ct).ConfigureAwait(false);
        if (provider == AiProviders.Grok) GrokAgent.CloseAll();
        await RefreshAsync(provider, askLimits: true, ct).ConfigureAwait(false);
    }
}
