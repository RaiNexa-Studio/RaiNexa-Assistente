using System.Text;
using System.Text.RegularExpressions;

namespace FreeFlow.Core.Voice;

/// <summary>Everyday orders understood on this PC, without asking an AI, so they happen as they are spoken.</summary>
public static partial class InstantCommands
{
    private const string Verbs =
        "abre|abra|abrir|clica|clique|rola|role|desce|desca|sobe|suba|digita|digite|escreve|escreva|fecha|feche|reabre|reabra|aperta|aperte|copia|copie|cola|cole|salva|salve|" +
        "volta|volte|avanca|avance|vai|pesquisa|pesquise|procura|procure|busca|busque|baixa|baixe|responde|responda|anota|anote|faz|faca|manda|mande|envia|envie|coloca|coloque|" +
        "muda|mude|troca|troque|seleciona|selecione|minimiza|minimize|maximiza|maximize|atualiza|atualize|recarrega|recarregue|aumenta|aumente|diminui|diminua|abaixa|abaixe|" +
        "desfaz|refaz|entra|acessa|acesse|cria|crie|mostra|mostre|marca|marque|assiste|assista|le|leia|resume|resuma|toca|toque|pausa|liga|desliga|tira|tire|termina|termine|continua|continue";

    // "…, clica em salvar", "… e depois fecha a aba", "… e abre o Word"
    [GeneratedRegex(@"(?:\s*[,.;!?]+\s*(?:(?:e|ai|depois|entao|dai|agora)\s+)*|\s+(?:e|depois|entao|dai)\s+(?:(?:ai|depois|entao|dai|agora)\s+)*)(?=(?:me\s+)?(?:" + Verbs + @")\b)")]
    private static partial Regex Boundary();

    [GeneratedRegex(@"\s+(?:por favor|pra mim|para mim|pra eu|ai|agora|rapidinho|entao)$")]
    private static partial Regex Filler();

    [GeneratedRegex(@"^(?:abre|abra|abrir|entra|acessa|acesse|vai)\s+(?:(?:pra|para|em|no|na|o|a|ao)\s+)?(?:(?:site|pagina)\s+(?:do|da|de|o|a)?\s*)?(?<name>.+)$")]
    private static partial Regex Open();

    [GeneratedRegex(@"^(?:clica|clique)\s+(?:em|no|na|nos|nas|o|a)\s+(?:(?:botao|link|menu|aba)\s+(?:de\s+)?)?(?<name>.+)$")]
    private static partial Regex Click();

    [GeneratedRegex(@"^(?:procura|procure|pesquisa|pesquise|busca|busque)\s+(?:(?:por|um|uns|o|os)\s+)*videos?\s+(?:(?:de|do|da|dos|das|sobre|com|que)\s+)?(?<q>.+?)(?:\s+no youtube)?$")]
    private static partial Regex Video();

    [GeneratedRegex(@"^(?:procura|procure|pesquisa|pesquise|busca|busque)\s+(?:por\s+)?(?<q>.+?)\s+no\s+(?<where>youtube|google)$")]
    private static partial Regex Search();

    [GeneratedRegex(@"^[a-z0-9-]+(?:\.[a-z0-9-]+)+$")]
    private static partial Regex Domain();

    private static readonly string[] RiskyNames =
        ["envi", "compr", "pag", "exclu", "apag", "delet", "remov", "public", "post", "finaliz", "confirm", "assin", "transfer", "send", "buy", "delete", "remove", "publish", "submit", "cancel"];

    private static readonly Dictionary<string, string> Sites = new(StringComparer.Ordinal)
    {
        ["youtube"] = "https://www.youtube.com/", ["google"] = "https://www.google.com/", ["gmail"] = "https://mail.google.com/",
        ["whatsapp web"] = "https://web.whatsapp.com/", ["google drive"] = "https://drive.google.com/", ["netflix"] = "https://www.netflix.com/",
        ["instagram"] = "https://www.instagram.com/", ["facebook"] = "https://www.facebook.com/", ["chatgpt"] = "https://chatgpt.com/", ["claude"] = "https://claude.ai/",
    };

    private static readonly Dictionary<string, VoiceAction[]> Fixed = Build(
        ("rola pra baixo|rola a tela pra baixo|rola a pagina pra baixo|desce|desce a tela|desce a pagina|desce mais|desce um pouco|rola a tela|rola mais|rola", Scroll("down")),
        ("rola pra cima|rola a tela pra cima|rola a pagina pra cima|sobe|sobe a tela|sobe a pagina|sobe mais|sobe um pouco", Scroll("up")),
        ("vai pro topo|vai pro inicio da pagina|volta pro topo|sobe tudo", Keys("ctrl+home")),
        ("vai pro final|vai pro final da pagina|vai pro fim da pagina|desce tudo", Keys("ctrl+end")),
        ("volta a pagina|volta uma pagina|volta pra pagina anterior|vai pra pagina anterior", Keys("alt+left")),
        ("avanca a pagina|avanca uma pagina", Keys("alt+right")),
        ("abre uma nova aba|abre nova aba|abre outra aba|abre uma aba nova|nova aba", Keys("ctrl+t")),
        ("fecha a aba|fecha essa aba|fecha esta aba", Keys("ctrl+w")),
        ("reabre a aba|abre a aba que eu fechei", Keys("ctrl+shift+t")),
        ("vai pra proxima aba|proxima aba|muda de aba|troca de aba", Keys("ctrl+tab")),
        ("aba anterior|vai pra aba anterior|volta pra aba anterior|volta uma aba", Keys("ctrl+shift+tab")),
        ("atualiza a pagina|recarrega a pagina|atualiza", Keys("f5")),
        ("copia|copia isso", Keys("ctrl+c")), ("cola|cola aqui|cola isso", Keys("ctrl+v")), ("desfaz|desfaz isso", Keys("ctrl+z")), ("refaz", Keys("ctrl+y")),
        ("salva|salva isso|salva o arquivo", Keys("ctrl+s")), ("seleciona tudo", Keys("ctrl+a")),
        ("aperta enter|da enter", Keys("enter")), ("aperta esc|aperta escape", Keys("esc")), ("aperta tab", Keys("tab")), ("aperta espaco", Keys("space")),
        ("minimiza tudo|mostra a area de trabalho", Keys("win+d")), ("maximiza|maximiza a janela", Keys("win+up")),
        ("aumenta o volume|aumenta o som|aumenta o volume um pouco", Repeat("volumeup", 5)),
        ("diminui o volume|diminui o som|abaixa o volume|abaixa o som|diminui o volume um pouco", Repeat("volumedown", 5)),
        ("tira o som|muda o som|liga o som", Keys("mute")),
        ("pausa o video|pausa a musica|da play|da play no video|continua o video|toca o video", Keys("playpause")));

    private static VoiceAction[] Scroll(string way) => [new(VoiceActionKind.Scroll, "0,0," + way)];
    private static VoiceAction[] Keys(string chord) => [new(VoiceActionKind.PressKeys, chord)];
    private static VoiceAction[] Repeat(string chord, int times) => Enumerable.Repeat(new VoiceAction(VoiceActionKind.PressKeys, chord), times).ToArray();

    private static Dictionary<string, VoiceAction[]> Build(params (string Phrases, VoiceAction[] Actions)[] table) =>
        table.SelectMany(t => t.Phrases.Split('|').Select(p => (p, t.Actions))).ToDictionary(x => x.p, x => x.Actions, StringComparer.Ordinal);

    /// <summary>The separate orders in a sentence, in the user's own words.</summary>
    public static IReadOnlyList<string> Split(string command)
    {
        command = command.Normalize(NormalizationForm.FormC);
        var plain = VoiceControl.Fold(command);
        if (plain.Length != command.Length) return [command.Trim()]; // Positions would not match.
        var clauses = new List<string>();
        var start = 0;
        foreach (Match cut in Boundary().Matches(plain))
        {
            if (command[start..cut.Index].Trim() is { Length: > 0 } clause) clauses.Add(clause);
            start = cut.Index + cut.Length;
        }

        if (command[start..].Trim() is { Length: > 0 } last) clauses.Add(last);
        return clauses;
    }

    /// <summary>What to do for one order, or null when it needs the AI.</summary>
    /// <param name="allowRisky">Whether buttons that send, buy or delete may be clicked without the agent's checks.</param>
    public static IReadOnlyList<VoiceAction>? Match(string clause, bool allowRisky)
    {
        var plain = Simplify(clause);
        if (Fixed.TryGetValue(plain, out var actions)) return actions;
        if (Click().Match(plain) is { Success: true } click)
        {
            var name = click.Groups["name"].Value;
            // A pointed-at place ("no segundo vídeo") needs eyes; a button name does not.
            if (name.Split(' ').Length > 4 || Pointing().IsMatch(name)) return null;
            if (!allowRisky && RiskyNames.Any(r => name.Split(' ').Any(w => w.StartsWith(r, StringComparison.Ordinal)))) return null;
            return [new VoiceAction(VoiceActionKind.Click, Original(clause, name))];
        }

        if (Video().Match(plain) is { Success: true } video) return [SearchPage(true, Original(clause, video.Groups["q"].Value))];
        if (Search().Match(plain) is { Success: true } search) return [SearchPage(search.Groups["where"].Value == "youtube", Original(clause, search.Groups["q"].Value))];
        if (Open().Match(plain) is { Success: true } open)
        {
            var name = open.Groups["name"].Value.Replace(" ponto ", ".", StringComparison.Ordinal);
            if (Sites.TryGetValue(name, out var url)) return [new VoiceAction(VoiceActionKind.OpenUrl, url)];
            if (Domain().IsMatch(name)) return [new VoiceAction(VoiceActionKind.OpenUrl, "https://" + name)];
            if (plain.StartsWith("ab", StringComparison.Ordinal) && name.Split(' ').Length <= 3 && !Pointing().IsMatch(name)) return [new VoiceAction(VoiceActionKind.OpenApp, Original(clause, name))];
        }

        return null;
    }

    private static VoiceAction SearchPage(bool videos, string query) =>
        new(VoiceActionKind.OpenUrl, (videos ? "https://www.youtube.com/results?search_query=" : "https://www.google.com/search?q=") + Uri.EscapeDataString(query));

    [GeneratedRegex(@"\b(?:primeir[oa]|segund[oa]|terceir[oa]|ultim[oa]|outr[oa]|ess[ea]|est[ea]|aquel[ea]|isso|isto|meu|minha|resposta|cima|baixo|lado|direita|esquerda)\b")]
    private static partial Regex Pointing();

    /// <summary>True when the sentence begins by telling someone to do something.</summary>
    public static bool IsOrder(string clause) => OrderVerbs.Contains(Simplify(clause).Split(' ')[0]);

    private static readonly HashSet<string> OrderVerbs = [.. Verbs.Split('|')];

    internal static bool StartsWithVerb(string clause)
    {
        var first = Simplify(clause).Split(' ')[0];
        return OrderVerbs.Contains(first) && first is not ("faz" or "faca" or "responde" or "responda" or "anota" or "anote" or "baixa" or "baixe" or "cria" or "crie" or "resume" or "resuma");
    }

    private static string Simplify(string clause)
    {
        var plain = VoiceControl.Fold(clause).Trim(' ', ',', '.', '!', '?', ';', ':');
        plain = plain.Replace(" para ", " pra ", StringComparison.Ordinal).Replace(" pra o ", " pro ", StringComparison.Ordinal).Replace(" ate o ", " pro ", StringComparison.Ordinal);
        while (Filler().Match(plain) is { Success: true } filler && filler.Index > 0) plain = plain[..filler.Index];
        // One spelling per verb keeps the table short: "role" and "rola" are the same order.
        var space = plain.IndexOf(' ', StringComparison.Ordinal);
        var verb = space < 0 ? plain : plain[..space];
        var standard = verb switch
        {
            "role" => "rola", "desca" => "desce", "suba" => "sobe", "volte" => "volta", "avance" => "avanca", "feche" => "fecha", "reabra" => "reabre", "atualize" => "atualiza",
            "recarregue" => "recarrega", "copie" => "copia", "cole" => "cola", "salve" => "salva", "selecione" => "seleciona", "aperte" => "aperta", "minimize" => "minimiza",
            "maximize" => "maximiza", "aumente" => "aumenta", "diminua" => "diminui", "abaixe" => "abaixa", "tire" => "tira", "mude" => "muda", "troque" => "troca", "toque" => "toca", _ => verb,
        };
        return space < 0 ? standard : standard + plain[space..];
    }

    /// <summary>The name with its accents and capitals, as it is written on screen.</summary>
    private static string Original(string clause, string name)
    {
        clause = clause.Normalize(NormalizationForm.FormC);
        var at = VoiceControl.Fold(clause).LastIndexOf(name, StringComparison.Ordinal);
        return at >= 0 && at + name.Length <= clause.Length ? clause.Substring(at, name.Length) : name;
    }
}

/// <summary>
/// Follows one sentence while it is being spoken: instant orders are handed out as soon as each is complete,
/// in the order they were said, and the first one that needs the AI keeps everything after it.
/// </summary>
public sealed class LiveCommand(bool allowRisky)
{
    private readonly List<string> _done = [];
    private IReadOnlyList<string> _clauses = [];
    private IReadOnlyList<string> _before = [];
    private bool _settled;
    private bool _needsAi;

    public IReadOnlyList<string> Done => _done;

    /// <summary>What is still to be done, in the user's words.</summary>
    public string Rest => string.Join(", ", _clauses.Skip(_done.Count));

    /// <summary>The part of <see cref="Rest"/> the user has already moved on from.</summary>
    public string Finished => string.Join(", ", _clauses.Skip(_done.Count).SkipLast(_settled ? 0 : 1));

    /// <summary>True once something was said that only the AI can do.</summary>
    public bool NeedsAi => _clauses.Count > _done.Count
        && (_needsAi || (_clauses[_done.Count] is var open && open.Count(c => c == ' ') >= (InstantCommands.StartsWithVerb(open) ? 5 : 2)
            && InstantCommands.Match(open, allowRisky) is null));

    /// <param name="settled">The user paused or finished, so the last order is complete too.</param>
    public void Hear(string command, bool settled)
    {
        _before = _clauses;
        _clauses = InstantCommands.Split(command);
        _settled = settled;
    }

    /// <summary>The next order that can run right now. Report back with <see cref="Succeeded"/> or <see cref="Failed"/>.</summary>
    public IReadOnlyList<VoiceAction>? Next()
    {
        var index = _done.Count;
        if (_needsAi || index >= _clauses.Count) return null;
        var clause = _clauses[index];
        var actions = InstantCommands.Match(clause, allowRisky);
        var movedOn = index < _clauses.Count - 1;
        var seenTwice = index < _before.Count && Same(_before[index], clause);
        // Opening or scrolling by mistake is easily undone, so it does not wait for the sentence to go on.
        if (!(_settled || (movedOn && (seenTwice || IsLight(actions))) || (seenTwice && IsLight(actions)))) return null;
        _needsAi = actions is null;
        return actions;
    }

    private static bool IsLight(IReadOnlyList<VoiceAction>? actions) => actions is not null
        && actions.All(a => a.Kind is VoiceActionKind.OpenApp or VoiceActionKind.Scroll || (a.Kind == VoiceActionKind.OpenUrl && !a.Value.Contains('?', StringComparison.Ordinal)));

    public void Succeeded() => _done.Add(_clauses[_done.Count]);

    public void Failed() => _needsAi = true;

    private static bool Same(string a, string b) => VoiceControl.Fold(a).Trim('.', ',', '!', '?') == VoiceControl.Fold(b).Trim('.', ',', '!', '?');
}
