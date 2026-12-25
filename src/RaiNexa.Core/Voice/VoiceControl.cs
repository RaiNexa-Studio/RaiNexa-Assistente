using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RaiNexa.Core.Services;

namespace RaiNexa.Core.Voice;

public enum VoiceActionKind { OpenApp, OpenUrl, TypeText, PressKeys, Click, ClickAt, DoubleClickAt, RightClickAt, Scroll, ReadPage, Listen, PowerShell, Wait, WaitChange, Note, Show, Repeat }

public sealed record VoiceAction(VoiceActionKind Kind, string Value)
{
    public string Describe() => Kind switch
    {
        VoiceActionKind.OpenApp => "Abrir o programa: " + Value,
        VoiceActionKind.OpenUrl => "Abrir o site: " + Value,
        VoiceActionKind.TypeText => "Digitar: " + Value,
        VoiceActionKind.PressKeys => "Pressionar: " + Value,
        VoiceActionKind.Click => "Clicar em: " + Value,
        VoiceActionKind.ClickAt => "Clicar no ponto " + Value,
        VoiceActionKind.DoubleClickAt => "Clique duplo no ponto " + Value,
        VoiceActionKind.RightClickAt => "Clique direito no ponto " + Value,
        VoiceActionKind.Scroll => "Rolar: " + Value,
        VoiceActionKind.PowerShell => "EXECUTAR NO POWERSHELL: " + Value,
        VoiceActionKind.ReadPage => "Ler a página inteira",
        VoiceActionKind.Listen => $"Ouvir o áudio por {Value} s",
        VoiceActionKind.Note => "Anotar: " + Value,
        VoiceActionKind.Show => "Mostrar na tela: " + Value,
        VoiceActionKind.Repeat => $"Modo rápido: repetir até {Value} vezes",
        VoiceActionKind.WaitChange => $"Vigiar a tela por até {Value} s",
        _ => $"Esperar {Value} ms",
    };
}

public class VoicePlanException(string message) : Exception(message);

/// <summary>The plan has nothing left until then.</summary>
public sealed class PlanLimitException(string message, DateTimeOffset until) : VoicePlanException(message)
{
    public DateTimeOffset Until => until;
}

/// <summary>Detects spoken commands and validates what the model asks to do.</summary>
public static class VoiceControl
{
    /// <summary>
    /// Returns the request after any of the comma-separated wake words, or null for ordinary dictation.
    /// Speech-to-text spells invented names in many ways ("Rai Nexa", "Rainecha"), so sound-alikes count.
    /// </summary>
    public static string? ExtractCommand(string transcript, string wakeWords)
    {
        var text = transcript.TrimStart();
        return NameEnd(text, wakeWords) is { } end && AfterName(text, end) is { Length: > 0 } command ? command : null;
    }

    /// <summary>True when the user only called the name, with nothing after it.</summary>
    public static bool IsOnlyName(string transcript, string wakeWords)
    {
        var text = transcript.TrimStart();
        return NameEnd(text, wakeWords) is { } end && AfterName(text, end).Length == 0;
    }

    private static string AfterName(string text, int end) => text[end..].TrimStart(' ', ',', '.', ':', ';', '!', '?', '-', '…', '\r', '\n').Trim();

    private static int? NameEnd(string text, string wakeWords)
    {
        var wakes = wakeWords.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Sound).Where(w => w.Length > 2).ToList();
        return NameEnd(text, 0, wakes) ?? (AfterGreeting(text) is var start and > 0 ? NameEnd(text, start, wakes) : null);
    }

    /// <summary>Skips "oi", "ei", "hey" and the like before the name, and the "a" that "Rainexa" often starts with in writing.</summary>
    private static int AfterGreeting(string text)
    {
        var position = 0;
        while (position < text.Length && char.IsLetter(text[position])) position++;
        if (Fold(text[..position]) is not ("oi" or "ei" or "hi" or "hey" or "ola" or "ok" or "eai" or "alo" or "a")) return 0;
        while (position < text.Length && !char.IsLetterOrDigit(text[position])) position++;
        return position;
    }

    private static int? NameEnd(string text, int position, List<string> wakes)
    {
        var spoken = new StringBuilder();
        for (var words = 0; words < 3 && position < text.Length; words++)
        {
            var start = position;
            while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] == '\'')) position++;
            spoken.Append(text, start, position - start);
            var heard = Sound(spoken.ToString());
            if (wakes.Any(w => SoundsLike(heard, w))) return position;

            // Only a plain space or hyphen can be inside a split name.
            if (position < text.Length && text[position] is not (' ' or '-')) break;
            while (position < text.Length && (text[position] is ' ' or '-')) position++;
        }

        return null;
    }

    private static bool SoundsLike(string heard, string wake)
    {
        if (heard == wake) return true;
        if (wake.Length < 6 || heard.Length == 0 || heard[0] != wake[0] || heard.StartsWith(wake, StringComparison.Ordinal)) return false;
        return Distance(heard, wake) <= 1;
    }

    private static string Sound(string value)
    {
        var sound = SoundOf(value);
        // A Portuguese initial R sounds like H, so "Rainexa" is often written "Hainexa".
        return sound.StartsWith('h') ? "r" + sound[1..] : sound;
    }

    private static string SoundOf(string value) => new string(Fold(value).Where(char.IsLetterOrDigit).ToArray())
        .Replace("ch", "x", StringComparison.Ordinal).Replace("sh", "x", StringComparison.Ordinal)
        .Replace("ks", "x", StringComparison.Ordinal).Replace("cs", "x", StringComparison.Ordinal).Replace("cx", "x", StringComparison.Ordinal)
        .Replace('y', 'i').Replace("ei", "ai", StringComparison.Ordinal).Replace("nn", "n", StringComparison.Ordinal);

    private static int Distance(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                current[j] = Math.Min(Math.Min(current[j - 1], previous[j]) + 1, previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }

            previous = current;
        }

        return previous[b.Length];
    }

    public static string Fold(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    public static (int X, int Y)? ParsePoint(string value)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        return parts.Length >= 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var x)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? (x, y) : null;
    }

    public static VoiceAction ParseAction(string? type, string? value, bool allowPowerShell)
    {
        var kind = type switch
        {
            "open_app" => VoiceActionKind.OpenApp,
            "open_url" => VoiceActionKind.OpenUrl,
            "type_text" => VoiceActionKind.TypeText,
            "press_keys" => VoiceActionKind.PressKeys,
            "click" => VoiceActionKind.Click,
            "click_at" => VoiceActionKind.ClickAt,
            "double_click_at" => VoiceActionKind.DoubleClickAt,
            "right_click_at" => VoiceActionKind.RightClickAt,
            "scroll" => VoiceActionKind.Scroll,
            "read_page" => VoiceActionKind.ReadPage,
            "listen" => VoiceActionKind.Listen,
            "wait" => VoiceActionKind.Wait,
            "wait_change" => VoiceActionKind.WaitChange,
            "note" => VoiceActionKind.Note,
            "show" => VoiceActionKind.Show,
            "repeat" => VoiceActionKind.Repeat,
            "powershell" => VoiceActionKind.PowerShell,
            _ => throw new VoicePlanException("Tipo de ação desconhecido: " + type),
        };
        if (string.IsNullOrEmpty(value) || value.Length > 8000) throw new VoicePlanException("Ação sem valor ou longa demais.");
        Validate(kind, value, allowPowerShell);
        return new VoiceAction(kind, value);
    }

    private static void Validate(VoiceActionKind kind, string value, bool allowPowerShell)
    {
        switch (kind)
        {
            case VoiceActionKind.PowerShell when !allowPowerShell:
                throw new VoicePlanException("O plano pede PowerShell, que está desativado nas configurações.");
            case VoiceActionKind.OpenUrl when !Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps):
                throw new VoicePlanException("Só endereços http e https podem ser abertos.");
            case VoiceActionKind.OpenApp when value.IndexOfAny(['\\', '/', ':', '"']) >= 0 || value.Any(char.IsControl):
                throw new VoicePlanException("Nome de programa inválido.");
            case VoiceActionKind.PressKeys:
                var keys = KeyChord.Parse(value) ?? throw new VoicePlanException("Atalho não reconhecido: " + value);
                // Win+R and Win+X open ways to run commands, which the PowerShell switch is meant to control.
                if (!allowPowerShell && keys.Contains((ushort)0x5B) && (keys.Contains((ushort)'R') || keys.Contains((ushort)'X')))
                {
                    throw new VoicePlanException("Esse atalho abre o executor de comandos, que está desativado.");
                }

                break;
            case VoiceActionKind.ClickAt or VoiceActionKind.DoubleClickAt or VoiceActionKind.RightClickAt when ParsePoint(value) is null:
                throw new VoicePlanException("Ponto inválido: " + value);
            case VoiceActionKind.Show when ParsePoint(value) is null || value.Split(',', 3) is not [_, _, { Length: > 1 }]:
                throw new VoicePlanException("Indicação inválida: " + value);
            case VoiceActionKind.Scroll when ParsePoint(value) is null || !(value.EndsWith("down", StringComparison.Ordinal) || value.EndsWith("up", StringComparison.Ordinal)):
                throw new VoicePlanException("Rolagem inválida: " + value);
            case VoiceActionKind.Listen when !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) || seconds is < 5 or > 600:
                throw new VoicePlanException("Duração inválida para ouvir.");
            case VoiceActionKind.Repeat when !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var times) || times is < 1 or > 30:
                throw new VoicePlanException("Quantidade inválida pra repetir (1 a 30).");
            case VoiceActionKind.WaitChange when !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var watch) || watch is < 1 or > 600:
            case VoiceActionKind.Wait when !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var wait) || wait > 5000:
                throw new VoicePlanException("Espera inválida.");
        }
    }
}

/// <summary>"ctrl+shift+s" to Windows virtual-key codes, modifiers first.</summary>
public static class KeyChord
{
    private static readonly Dictionary<string, ushort> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = 0x11, ["control"] = 0x11, ["shift"] = 0x10, ["alt"] = 0x12, ["win"] = 0x5B, ["windows"] = 0x5B,
        ["enter"] = 0x0D, ["esc"] = 0x1B, ["escape"] = 0x1B, ["tab"] = 0x09, ["space"] = 0x20, ["backspace"] = 0x08,
        ["delete"] = 0x2E, ["del"] = 0x2E, ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pagedown"] = 0x22,
        ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28, ["plus"] = 0xBB, ["minus"] = 0xBD,
        ["mute"] = 0xAD, ["volumedown"] = 0xAE, ["volumeup"] = 0xAF, ["playpause"] = 0xB3,
    };

    public static IReadOnlyList<ushort>? Parse(string chord)
    {
        var keys = new List<ushort>();
        foreach (var part in chord.Split('+', StringSplitOptions.TrimEntries))
        {
            if (Named.TryGetValue(part, out var key)) keys.Add(key);
            else if (part.Length == 1 && char.IsAsciiLetterOrDigit(part[0])) keys.Add(char.ToUpperInvariant(part[0]));
            else if (part.Length is 2 or 3 && part[0] is 'f' or 'F' && int.TryParse(part[1..], out var f) && f is >= 1 and <= 12) keys.Add((ushort)(0x6F + f));
            else return null;
        }

        return keys.Count is >= 1 and <= 4 ? keys : null;
    }
}
