using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using FreeFlow.Core.Services;

namespace FreeFlow.Core.Voice;

/// <summary>Reads the agent's JSON reply while it is still being written and hands over each action once it is complete.</summary>
internal sealed class ReplyStream
{
    private readonly Channel<JsonNode?> _actions = Channel.CreateUnbounded<JsonNode?>();
    private readonly StringBuilder _text = new();
    private int _read;
    private int _depth;
    private int _start = -1;
    private int _stringStart = -1;
    private bool _escaped;
    private string _lastString = "";
    private string _key = "";
    private bool _inActions;

    public ChannelReader<JsonNode?> Actions => _actions.Reader;

    public bool IsEmpty => _text.Length == 0;

    /// <summary>Known by the time the first action arrives, when the reply keeps the requested order.</summary>
    public string Say { get; private set; } = "";

    public string? Status { get; private set; }

    public void Add(string piece)
    {
        _text.Append(piece);
        for (; _read < _text.Length; _read++) Read(_text[_read], _read);
    }

    public void Complete() => _actions.Writer.TryComplete();

    private void Read(char c, int at)
    {
        if (_stringStart >= 0)
        {
            if (_escaped) _escaped = false;
            else if (c == '\\') _escaped = true;
            else if (c == '"')
            {
                if (_depth == 1) EndString(_text.ToString(_stringStart, at - _stringStart + 1));
                _stringStart = -1;
            }

            return;
        }

        switch (c)
        {
            case '"' when _depth > 0:
                _stringStart = at;
                break;
            case ':' when _depth == 1:
                _key = _lastString;
                break;
            case ',' when _depth == 1:
                _key = "";
                break;
            case '{' or '[':
                if (_depth == 0 && c == '[') break; // Not the reply yet.
                _depth++;
                if (_depth == 2 && c == '[' && _key == "actions") _inActions = true;
                if (_depth == 3 && _inActions && c == '{') _start = at;
                break;
            case '}' or ']' when _depth > 0:
                _depth--;
                if (_depth == 1) _inActions = false;
                if (_depth == 2 && _start >= 0)
                {
                    _actions.Writer.TryWrite(Parse(_text.ToString(_start, at - _start + 1)));
                    _start = -1;
                }

                break;
        }
    }

    private void EndString(string quoted)
    {
        _lastString = LlmApiTransport.StringValue(Parse(quoted)) ?? "";
        if (_key == "say") Say = _lastString;
        else if (_key == "status") Status = _lastString;
    }

    private static JsonNode? Parse(string json)
    {
        try { return JsonNode.Parse(json); }
        catch (JsonException) { return null; }
    }
}
