using System.Globalization;

namespace RaiNexa.Core.Voice;

/// <summary>
/// A plain text file, only on this PC, with what RaiNexa did and why something failed.
/// Typed text never goes in: it can be a password.
/// </summary>
public static class Diary
{
    private const long Longest = 1_000_000;
    private static readonly Lock Gate = new();

    /// <summary>Null until the app says where; then nothing is written.</summary>
    public static string? File { get; set; }

    public static void Add(string line)
    {
        if (File is not { } file) return;
        lock (Gate)
        {
            try
            {
                if (System.IO.File.Exists(file) && new FileInfo(file).Length > Longest) System.IO.File.Move(file, file + ".antigo.txt", overwrite: true);
                System.IO.File.AppendAllText(file, DateTime.Now.ToString("dd/MM HH:mm:ss", CultureInfo.InvariantCulture) + "  " + line.ReplaceLineEndings(" ") + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Work never stops because of it.
        }
    }

    public static string Describe(VoiceAction? action)
    {
        var text = action?.Kind is VoiceActionKind.TypeText ? "Digitar (o texto não fica guardado)" : action?.Describe() ?? "?";
        return text.Length > 160 ? text[..160] + "…" : text;
    }
}
