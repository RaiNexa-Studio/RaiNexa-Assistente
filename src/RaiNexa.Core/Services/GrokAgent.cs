using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RaiNexa.Core.Services;

/// <summary>
/// The official Grok program in the mode it offers to other apps (Agent Client Protocol, JSON lines over stdin/stdout),
/// with the user's own sign-in. One process stays open; each request is a new conversation in it, so old screenshots are not sent again.
/// It only thinks: its own tools are removed and anything it asks permission for is refused.
/// </summary>
public sealed class GrokAgent : IDisposable
{
    private const string OwnTools = "run_terminal_cmd,read_file,list_dir,grep,write,search_replace,web_search,web_fetch,todo_write,Agent";
    private static readonly ConcurrentDictionary<string, GrokAgent> Open = new();

    private readonly Process _process;
    private readonly string _folder = Directory.CreateTempSubdirectory("rainexa-ai-").FullName;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _waiting = new();
    private readonly ConcurrentDictionary<string, Action<string>> _listening = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly Lazy<Task<JsonObject?>> _ready;
    private int _lastId;
    private string _lastError = "";

    /// <summary>The program is there and answers, but nobody signed in.</summary>
    public sealed class SignedOutException() : InvalidOperationException("Falta entrar na conta do Grok.");

    public GrokAgent(string executable, string model = "", string effort = "")
    {
        // A tools list that names nothing would leave them all on, so they are removed one by one.
        var arguments = new List<string> { "--disallowed-tools", OwnTools, "agent", "--no-leader" };
        if (CliLlm.IsSafeModel(model)) arguments.AddRange(["--model", model]);
        if (Accounts.NormalizeEffort(effort) is { Length: > 0 } level) arguments.AddRange(["--reasoning-effort", level]);
        arguments.Add("stdio");
        _process = Process.Start(CliLlm.StartInfo(executable, arguments, _folder)) ?? throw new System.ComponentModel.Win32Exception("O processo não iniciou.");
        _process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data?.Trim() is { Length: > 0 } line) _lastError = line.Length > 160 ? line[..160] + "…" : line;
        };
        _process.BeginErrorReadLine();
        _ = ListenAsync();
        _ready = new Lazy<Task<JsonObject?>>(PrepareAsync);
    }

    public static LlmTransport Transport(string executable, string model, string effort) => async (request, ct) =>
    {
        if (request.JsonBody is null) return CliLlm.Error(500, "Unsupported request.");
        var key = $"{executable}|{model}|{effort}";
        try
        {
            if (Open.TryGetValue(key, out var agent) && agent._process.HasExited && Open.TryRemove(new KeyValuePair<string, GrokAgent>(key, agent))) agent.Dispose();
            agent = Open.GetOrAdd(key, _ => new GrokAgent(executable, model, effort));
            var (system, user) = CliLlm.SplitMessages(request.JsonBody);
            return CliLlm.Success(await agent.AskAsync(system, user, CliLlm.Images(request.JsonBody), request.OnText, ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            return CliLlm.Error(502, "Grok: " + ex.Message);
        }
    };

    /// <summary>Another account may have signed in.</summary>
    public static void CloseAll()
    {
        foreach (var key in Open.Keys)
        {
            if (Open.TryRemove(key, out var agent)) agent.Dispose();
        }
    }

    /// <summary>What the program says about itself: its models are in there.</summary>
    public Task<JsonObject?> DescribeAsync(CancellationToken ct) => _ready.Value.WaitAsync(ct);

    public async Task<string> AskAsync(string system, string user, IReadOnlyList<(string MediaType, string Base64)> images, Action<string>? onText, CancellationToken ct)
    {
        var session = await NewSessionAsync(system, ct).ConfigureAwait(false);
        var answer = new StringBuilder();
        _listening[session] = text =>
        {
            answer.Append(text);
            onText?.Invoke(text);
        };
        try
        {
            var prompt = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = user });
            foreach (var (mediaType, data) in images) prompt.Add((JsonNode)new JsonObject { ["type"] = "image", ["mimeType"] = mediaType, ["data"] = data });
            await RequestAsync("session/prompt", new JsonObject { ["sessionId"] = session, ["prompt"] = prompt }, ct).ConfigureAwait(false);
            return answer.ToString();
        }
        catch (OperationCanceledException)
        {
            await WriteAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "session/cancel", ["params"] = new JsonObject { ["sessionId"] = session } }, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        finally { _listening.TryRemove(session, out _); }
    }

    /// <exception cref="SignedOutException"/>
    public async Task<string> NewSessionAsync(string system, CancellationToken ct)
    {
        await _ready.Value.WaitAsync(ct).ConfigureAwait(false);
        var made = await RequestAsync("session/new", new JsonObject
        {
            ["cwd"] = _folder,
            ["mcpServers"] = new JsonArray(),
            ["_meta"] = new JsonObject { ["systemPromptOverride"] = system },
        }, ct).ConfigureAwait(false);
        return LlmApiTransport.StringValue(made["sessionId"]) ?? throw new InvalidOperationException("Resposta inesperada.");
    }

    private async Task<JsonObject?> PrepareAsync()
    {
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var about = await RequestAsync("initialize", new JsonObject { ["protocolVersion"] = 1, ["clientCapabilities"] = new JsonObject() }, patience.Token).ConfigureAwait(false);
        // Set only when there is a saved sign-in. Any other method would open the browser out of the blue.
        if (LlmApiTransport.StringValue(about["_meta"]?["defaultAuthMethodId"]) is { Length: > 0 } saved)
        {
            await RequestAsync("authenticate", new JsonObject { ["methodId"] = saved }, patience.Token).ConfigureAwait(false);
        }

        return about;
    }

    private async Task<JsonObject> RequestAsync(string method, JsonObject parameters, CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _lastId);
        var answer = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[id] = answer;
        try
        {
            if (_process.HasExited) throw Closed();
            await WriteAsync(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters }, ct).ConfigureAwait(false);
            return await answer.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        finally { _waiting.TryRemove(id, out _); }
    }

    private async Task WriteAsync(JsonObject message, CancellationToken ct)
    {
        await _writing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Half a line would spoil the next one, so once started it is written to the end.
            await _process.StandardInput.WriteAsync(message.ToJsonString() + "\n").ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally { _writing.Release(); }
    }

    private InvalidOperationException Closed() => new("o programa fechou sozinho" + (_lastError.Length == 0 ? "." : ": " + _lastError));

    private async Task ListenAsync()
    {
        try
        {
            while (await _process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                JsonObject? message = null;
                try { message = JsonNode.Parse(line) as JsonObject; }
                catch (JsonException) { }
                if (message is not null) await HearAsync(message).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }

        foreach (var waiting in _waiting.Values) waiting.TrySetException(Closed());
    }

    private async Task HearAsync(JsonObject message)
    {
        if (LlmApiTransport.StringValue(message["method"]) is { } method)
        {
            if (method == "session/update" && message["params"] is JsonObject news
                && LlmApiTransport.StringValue(news["update"]?["sessionUpdate"]) == "agent_message_chunk"
                && LlmApiTransport.StringValue(news["sessionId"]) is { } session && _listening.TryGetValue(session, out var listener))
            {
                listener(LlmApiTransport.StringValue(news["update"]!["content"]?["text"]) ?? "");
            }
            else if (message["id"] is { } asked)
            {
                var reply = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = asked.DeepClone() };
                if (method == "session/request_permission") reply["result"] = new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } };
                else reply["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Not supported" };
                await WriteAsync(reply, CancellationToken.None).ConfigureAwait(false);
            }

            return;
        }

        if (message["id"] is not JsonValue number || !number.TryGetValue<int>(out var id) || !_waiting.TryGetValue(id, out var waiting)) return;
        if (message["error"] is not JsonObject error)
        {
            waiting.TrySetResult(message["result"] as JsonObject ?? []);
            return;
        }

        var text = LlmApiTransport.StringValue(error["message"]) ?? "erro sem detalhes";
        var signedOut = error["code"] is JsonValue code && code.TryGetValue<int>(out var c) && c == -32000 && text.Contains("uthentication", StringComparison.Ordinal);
        var detail = LlmApiTransport.StringValue(error["data"]);
        waiting.TrySetException(signedOut ? new SignedOutException() : new InvalidOperationException(detail is null ? text : text + ": " + detail));
    }

    public void Dispose()
    {
        try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        _process.Dispose();
        try { Directory.Delete(_folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
