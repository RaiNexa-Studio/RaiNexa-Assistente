using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace RaiNexa.Core.Services;

/// <summary>
/// One Claude Code process kept open for a whole task: no start-up cost per step, and the
/// conversation stays cached. Renewed now and then, because every old screenshot in it is paid for again at each step.
/// Requests run one at a time.
/// </summary>
/// <param name="turnsPerProcess">Fewer turns keep unrelated questions apart, and use less of the plan.</param>
public sealed class ClaudeSession(string executable, string model, int turnsPerProcess = 10, string effort = "") : IDisposable
{
    private readonly SemaphoreSlim _one = new(1, 1);
    private Running? _now;
    private Running? _next;
    private string _lastError = "";

    public string Model => model;
    public string Effort => effort;

    private sealed class Running(Process process, string folder)
    {
        public Process Process => process;
        public int Turns;
        public string LastError = "";
        public bool Alive => !process.HasExited;

        public void Stop()
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process.Dispose();
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Opens the process ahead of time, so the first answer does not wait for it. Call it while nothing is being sent.</summary>
    public void Warm(string system)
    {
        if (_now is { Alive: true }) return;
        Stop();
        try { _now = Start(system); }
        catch (System.ComponentModel.Win32Exception) { } // The first request reports it.
    }

    public async Task<LlmResponse> SendAsync(LlmRequest request, CancellationToken ct)
    {
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // The tool sometimes closes while starting, mostly on a busy PC. Asking again in a new process settles it.
            return await SendOneAsync(request, ct).ConfigureAwait(false)
                ?? await SendOneAsync(request, ct).ConfigureAwait(false)
                ?? CliLlm.Error(502, "o Claude fechou sozinho" + Reason);
        }
        finally { _one.Release(); }
    }

    private string Reason => _lastError.Length == 0 ? "." : ": " + _lastError;

    /// <returns>Null when the tool closed before saying anything, so the same request can be sent again.</returns>
    private async Task<LlmResponse?> SendOneAsync(LlmRequest request, CancellationToken ct)
    {
        var (system, user) = CliLlm.SplitMessages(request.JsonBody!);
        if (_now is not { Alive: true } || _now.Turns >= turnsPerProcess)
        {
            _now?.Stop();
            (_now, _next) = (_next, null);
            if (_now is not { Alive: true })
            {
                Stop();
                try { _now = Start(system); }
                catch (System.ComponentModel.Win32Exception ex) { return CliLlm.Error(500, "Não consegui abrir o Claude Code: " + ex.Message); }
            }
        }

        var now = _now;
        now.Turns++;
        var answered = false;
        DateTimeOffset? limitUntil = null;
        try
        {
            await now.Process.StandardInput.WriteAsync(CliLlm.ClaudeStreamInput(user, CliLlm.Images(request.JsonBody!)).AsMemory(), ct).ConfigureAwait(false);
            await now.Process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
            while (await now.Process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                JsonObject? json = null;
                try { json = JsonNode.Parse(line) as JsonObject; }
                catch (System.Text.Json.JsonException) { }
                var type = LlmApiTransport.StringValue(json?["type"]);
                if (type == "stream_event" && json!["event"]?["delta"] is JsonObject delta && LlmApiTransport.StringValue(delta["type"]) == "text_delta")
                {
                    answered = true;
                    request.OnText?.Invoke(LlmApiTransport.StringValue(delta["text"]) ?? "");
                }

                if (type == "rate_limit_event") limitUntil = Accounts.HearLimits(json!["rate_limit_info"] as JsonObject);
                if (type != "result") continue;
                var text = LlmApiTransport.StringValue(json!["result"]) ?? "";
                if (json["is_error"] is JsonValue e && e.TryGetValue<bool>(out var failed) && failed)
                {
                    Stop();
                    return limitUntil is { } until
                        ? CliLlm.LimitReached("Acabou o limite do Claude. Renova " + UsageLimit.Hour(until) + ".", until)
                        : CliLlm.Error(502, "Claude Code: " + (text.Length != 0 ? text : "erro sem detalhes"));
                }

                // The one that takes over gets ready while this one still has a turn left.
                if (now.Turns == turnsPerProcess - 1 && _next is null)
                {
                    try { _next = Start(system); }
                    catch (System.ComponentModel.Win32Exception) { } // Tried again when it is needed.
                }

                return CliLlm.Success(text);
            }

            return Closed(now, answered);
        }
        catch (IOException)
        {
            return Closed(now, answered);
        }
        catch (OperationCanceledException)
        {
            Stop(); // A late reply must not be mistaken for the next one.
            throw;
        }
    }

    /// <summary>Keeps why it closed. Half an answer may already have been acted on, so that one is not repeated.</summary>
    private LlmResponse? Closed(Running now, bool answered)
    {
        try
        {
            // The second wait lets the last error lines arrive.
            if (now.Process.WaitForExit(2000)) now.Process.WaitForExit(500);
            _lastError = (now.Process.HasExited ? $"código {now.Process.ExitCode}" : "") + (now.LastError.Length == 0 ? "" : ", " + now.LastError);
        }
        catch (InvalidOperationException) { }

        Stop();
        return answered ? CliLlm.Error(502, "o Claude fechou no meio da resposta" + Reason) : null;
    }

    private Running Start(string system)
    {
        var folder = Directory.CreateTempSubdirectory("rainexa-ai-").FullName;
        var systemFile = Path.Combine(folder, "system.txt");
        File.WriteAllText(systemFile, system);
        // The placeholder image only selects the stream-json arguments.
        var info = CliLlm.StartInfo(executable, [.. CliLlm.Arguments(AiProviders.Claude, model, systemFile, "", ["stream"], effort), "--include-partial-messages"], folder);
        // Each step follows within minutes. Keeping it for an hour, the default, takes more of the plan.
        info.Environment["FORCE_PROMPT_CACHING_5M"] = "1";
        var running = new Running(Process.Start(info) ?? throw new System.ComponentModel.Win32Exception("O processo não iniciou."), folder);
        running.Process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data?.Trim() is { Length: > 0 } line) running.LastError = line.Length > 160 ? line[..160] + "…" : line;
        };
        running.Process.BeginErrorReadLine();
        return running;
    }

    private void Stop()
    {
        _now?.Stop();
        _next?.Stop();
        _now = _next = null;
    }

    public void Dispose() => Stop();
}
