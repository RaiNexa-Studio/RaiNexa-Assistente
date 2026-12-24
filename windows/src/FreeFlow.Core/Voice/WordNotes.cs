using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace FreeFlow.Core.Voice;

/// <summary>The notes of one task, kept as a Word document that is saved again after every note.</summary>
/// <param name="file">Full path of the .docx.</param>
public sealed partial class WordNotes(string file, string title)
{
    private readonly StringBuilder _markdown = new();

    /// <summary>Where the notes were last saved, or null when nothing was noted yet.</summary>
    public string? SavedAs { get; private set; }

    /// <summary>Adds Markdown to the document. While Word has it open it cannot be replaced, so a copy beside it is used.</summary>
    public async Task AddAsync(string markdown, CancellationToken ct = default)
    {
        _markdown.Append(markdown.ReplaceLineEndings("\n")).Append("\n\n");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var document = Build(title, _markdown.ToString());
        for (var copy = 1; ; copy++)
        {
            var target = copy == 1 ? file : Path.ChangeExtension(file, null) + $" ({copy}).docx";
            var unfinished = target + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(unfinished, document, ct).ConfigureAwait(false);
                File.Move(unfinished, target, overwrite: true);
                SavedAs = target;
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && copy < 4)
            {
                try { File.Delete(unfinished); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>A file name made from what the user asked for.</summary>
    public static string FileName(string task, DateTime now)
    {
        var words = new string(task.Select(c => char.IsLetterOrDigit(c) || c == ' ' ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var name = string.Join(' ', words);
        if (name.Length > 50) name = name[..50].TrimEnd();
        return $"Anotações {now:yyyy-MM-dd HH'h'mm} {name}".TrimEnd() + ".docx";
    }

    [GeneratedRegex(@"\*\*(?<bold>.+?)\*\*|(?<![\w*])\*(?<italic>[^*\s][^*]*?)\*(?![\w*])|`(?<code>[^`]+)`|\[(?<text>[^\]]+)\]\((?<url>[^)\s]+)\)")]
    private static partial Regex Inline();

    [GeneratedRegex(@"^(?<indent>\s*)(?:(?<bullet>[-*+•])|(?<number>\d+)[.)])\s+(?<text>.+)$")]
    private static partial Regex ListItem();

    /// <summary>Headings, lists, tables, bold and italic; anything else is a paragraph.</summary>
    public static byte[] Build(string title, string markdown)
    {
        var body = new StringBuilder(Paragraph(title, "Title"));
        var lines = markdown.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (line.Trim().Length == 0 || line.Trim() is "---" or "***" || line.TrimStart().StartsWith("```", StringComparison.Ordinal)) continue;
            if (line.TrimStart().StartsWith('|'))
            {
                var rows = new List<string[]>();
                for (; i < lines.Length && lines[i].TrimStart().StartsWith('|'); i++)
                {
                    var cells = lines[i].Trim().Trim('|').Split('|', StringSplitOptions.TrimEntries);
                    if (!cells.All(c => c.Length != 0 && c.All(x => x is '-' or ':'))) rows.Add(cells);
                }

                i--;
                body.Append(Table(rows));
                continue;
            }

            var level = line.TakeWhile(c => c == '#').Count();
            if (level is > 0 and <= 6 && line.Length > level && line[level] == ' ') body.Append(Paragraph(line[level..].Trim(), "Heading" + Math.Min(level, 3)));
            else if (ListItem().Match(line) is { Success: true } item)
            {
                // Numbers are written as they came, so a list goes on correctly from one note to the next.
                var depth = Math.Min(item.Groups["indent"].Value.Replace("\t", "  ", StringComparison.Ordinal).Length / 2, 3);
                var mark = item.Groups["number"] is { Success: true } number ? number.Value + "." : "•";
                body.Append($"<w:p><w:pPr><w:spacing w:after=\"60\"/><w:ind w:left=\"{360 * (depth + 1)}\" w:hanging=\"360\"/></w:pPr>")
                    .Append(Run(mark, "")).Append("<w:r><w:tab/></w:r>").Append(Runs(item.Groups["text"].Value)).Append("</w:p>");
            }
            else body.Append(Paragraph(line.TrimStart('>', ' '), null));
        }

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/><Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/></Types>");
            Add(zip, "_rels/.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
            Add(zip, "word/_rels/document.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
            Add(zip, "word/styles.xml", $"<w:styles {Namespace}><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:cs=\"Calibri\"/><w:sz w:val=\"22\"/><w:lang w:val=\"pt-BR\"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after=\"120\" w:line=\"264\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>"
                + "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>"
                + Style("Title", "Title", 40, 0, 240, null) + Style("Heading1", "heading 1", 32, 320, 120, 0) + Style("Heading2", "heading 2", 26, 240, 80, 1) + Style("Heading3", "heading 3", 23, 180, 60, 2) + "</w:styles>");
            Add(zip, "word/document.xml", $"<w:document {Namespace}><w:body>{body}<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1418\" w:right=\"1418\" w:bottom=\"1418\" w:left=\"1418\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>");
        }

        return stream.ToArray();
    }

    private const string Namespace = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";

    private static void Add(ZipArchive zip, string name, string xml)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + xml);
    }

    private static string Style(string id, string name, int size, int before, int after, int? outline) =>
        $"<w:style w:type=\"paragraph\" w:styleId=\"{id}\"><w:name w:val=\"{name}\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:qFormat/><w:pPr><w:keepNext/><w:spacing w:before=\"{before}\" w:after=\"{after}\"/>"
        + (outline is { } o ? $"<w:outlineLvl w:val=\"{o}\"/>" : "") + $"</w:pPr><w:rPr><w:b/><w:color w:val=\"1F2A44\"/><w:sz w:val=\"{size}\"/></w:rPr></w:style>";

    private static string Paragraph(string text, string? style) =>
        "<w:p>" + (style is null ? "" : $"<w:pPr><w:pStyle w:val=\"{style}\"/></w:pPr>") + Runs(text) + "</w:p>";

    private static string Table(List<string[]> rows)
    {
        if (rows.Count == 0) return "";
        const int width = 9070;
        var columns = rows.Max(r => r.Length);
        var xml = new StringBuilder($"<w:tbl><w:tblPr><w:tblW w:w=\"{width}\" w:type=\"dxa\"/><w:tblBorders>");
        foreach (var side in new[] { "top", "left", "bottom", "right", "insideH", "insideV" }) xml.Append($"<w:{side} w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"BFC5D2\"/>");
        xml.Append("</w:tblBorders><w:tblCellMar><w:left w:w=\"100\" w:type=\"dxa\"/><w:right w:w=\"100\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid>");
        for (var c = 0; c < columns; c++) xml.Append($"<w:gridCol w:w=\"{width / columns}\"/>");
        xml.Append("</w:tblGrid>");
        for (var r = 0; r < rows.Count; r++)
        {
            xml.Append("<w:tr>");
            for (var c = 0; c < columns; c++)
            {
                var cell = c < rows[r].Length ? rows[r][c] : "";
                xml.Append($"<w:tc><w:tcPr><w:tcW w:w=\"{width / columns}\" w:type=\"dxa\"/></w:tcPr>").Append(r == 0 ? "<w:p>" + Run(cell.Replace("**", "", StringComparison.Ordinal), "<w:b/>") + "</w:p>" : Paragraph(cell, null)).Append("</w:tc>");
            }

            xml.Append("</w:tr>");
        }

        return xml.Append("</w:tbl><w:p/>").ToString();
    }

    private static string Runs(string text)
    {
        var xml = new StringBuilder();
        var at = 0;
        foreach (Match m in Inline().Matches(text))
        {
            xml.Append(Run(text[at..m.Index], ""));
            at = m.Index + m.Length;
            xml.Append(m.Groups["bold"].Success ? Run(m.Groups["bold"].Value, "<w:b/>")
                : m.Groups["italic"].Success ? Run(m.Groups["italic"].Value, "<w:i/>")
                : m.Groups["code"].Success ? Run(m.Groups["code"].Value, "<w:rFonts w:ascii=\"Consolas\" w:hAnsi=\"Consolas\"/>")
                : Run($"{m.Groups["text"].Value} ({m.Groups["url"].Value})", ""));
        }

        return xml.Append(Run(text[at..], "")).ToString();
    }

    private static string Run(string text, string format)
    {
        if (text.Length == 0) return "";
        // Page text can carry characters that XML does not allow, and Word refuses the whole file for one of them.
        var clean = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) clean.Append(text[i]).Append(text[++i]);
            else if (System.Xml.XmlConvert.IsXmlChar(text[i])) clean.Append(text[i]);
        }

        return "<w:r>" + (format.Length == 0 ? "" : $"<w:rPr>{format}</w:rPr>") + "<w:t xml:space=\"preserve\">" + System.Security.SecurityElement.Escape(clean.ToString()) + "</w:t></w:r>";
    }
}
