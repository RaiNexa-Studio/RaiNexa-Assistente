using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace FreeFlow.Core.Services;

/// <summary>
/// One Claude Code process kept open for a whole task: no start-up cost per step, and the
/// conversation stays cached. Restarted now and then so old screenshots do not pile up.
/// Requests must be sent one at a time.
/// </summary>
public sealed class ClaudeSession(string executable, string model) : IDisposable
{
    private const int TurnsPerProcess = 20;
    private Process? _process;
    private string? _folder;
    private int _turns;

    public async Task<LlmResponse> SendAsync(LlmRequest request, CancellationToken ct)
    {
        var (system, user) = CliLlm.SplitMessages(request.JsonBody!);
        if (_process is null or { HasExited: true } || _turns >= TurnsPerProcess)
        {
            Stop();
            try { Start(system); }
            catch (System.ComponentModel.Win32Exception ex) { return CliLlm.Error(500, "Não consegui abrir o Claude Code: " + ex.Message); }
        }

        _turns++;
        try
        {
            var process = _process!;
            await process.StandardInput.WriteAsync(CliLlm.ClaudeStreamInput(user, CliLlm.Images(request.JsonBody!)).AsMemory(), ct).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
            while (await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                JsonObject? json = null;
                try { json = JsonNode.Parse(line) as JsonObject; }
                catch (System.Text.Json.JsonException) { }
                if (LlmApiTransport.StringValue(json?["type"]) != "result") continue;
                var text = LlmApiTransport.StringValue(json!["result"]) ?? "";
                if (json["is_error"] is JsonValue e && e.TryGetValue<bool>(out var failed) && failed)
                {
                    Stop();
                    return CliLlm.Error(502, "Claude Code: " + (text.Length != 0 ? text : "erro sem detalhes"));
                }

                return CliLlm.Success(text);
            }

            Stop();
            return CliLlm.Error(502, "O Claude Code fechou sem responder. Abra um terminal, rode \"claude\" e confira o login.");
        }
        catch (IOException)
        {
            Stop();
            return CliLlm.Error(502, "O Claude Code fechou. Abra um terminal, rode \"claude\" e confira o login.");
        }
        catch (OperationCanceledException)
        {
            Stop(); // A late reply must not be mistaken for the next one.
            throw;
        }
    }

    private void Start(string system)
    {
        _folder = Directory.CreateTempSubdirectory("rainexa-ai-").FullName;
        var systemFile = Path.Combine(_folder, "system.txt");
        File.WriteAllText(systemFile, system);
        // The placeholder image only selects the stream-json arguments.
        var info = CliLlm.StartInfo(executable, CliLlm.Arguments(AiProviders.Claude, model, systemFile, "", ["stream"]), _folder);
        _process = Process.Start(info) ?? throw new System.ComponentModel.Win32Exception("O processo não iniciou.");
        _process.ErrorDataReceived += (_, _) => { };
        _process.BeginErrorReadLine();
        _turns = 0;
    }

    private void Stop()
    {
        if (_process is { } process)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process.Dispose();
            _process = null;
        }

        if (_folder is not null)
        {
            try { Directory.Delete(_folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            _folder = null;
        }
    }

    public void Dispose() => Stop();
}
