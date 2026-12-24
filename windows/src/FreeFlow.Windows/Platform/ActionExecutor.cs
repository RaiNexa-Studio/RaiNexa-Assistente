using System.Diagnostics;
using System.Text;
using System.Windows.Automation;
using FreeFlow.Core.Voice;

namespace FreeFlow.Windows.Platform;

/// <summary>Program, keyboard and script actions.</summary>
internal static class ActionExecutor
{
    private static readonly ControlType[] Clickable =
    [
        ControlType.Button, ControlType.MenuItem, ControlType.Hyperlink, ControlType.TabItem,
        ControlType.ListItem, ControlType.CheckBox, ControlType.RadioButton, ControlType.TreeItem,
    ];

    private static IEnumerable<AutomationElement> Elements(IntPtr window)
    {
        var condition = new OrCondition(Clickable.Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());
        return AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, condition).Cast<AutomationElement>();
    }

    public static async Task<bool> RunOneAsync(VoiceAction action)
    {
        switch (action.Kind)
        {
            case VoiceActionKind.OpenApp:
                return OpenApp(action.Value);
            case VoiceActionKind.OpenUrl:
                Process.Start(new ProcessStartInfo(new Uri(action.Value).AbsoluteUri) { UseShellExecute = true });
                return true;
            case VoiceActionKind.TypeText:
                return InputInjector.SendText(action.Value);
            case VoiceActionKind.PressKeys:
                return KeyChord.Parse(action.Value) is { } keys && InputInjector.SendChord(keys);
            case VoiceActionKind.Click:
                return Click(action.Value);
            case VoiceActionKind.PowerShell:
                return await PowerShellAsync(action.Value).ConfigureAwait(true);
            default:
                await Task.Delay(int.Parse(action.Value, System.Globalization.CultureInfo.InvariantCulture)).ConfigureAwait(true);
                return true;
        }
    }

    private static bool OpenApp(string name)
    {
        var shortcuts = new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }
            .Select(Environment.GetFolderPath)
            .Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateFiles(f, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            .ToList();
        // Exact name first, then the shortest name containing it, never an uninstaller.
        var match = shortcuts.FirstOrDefault(p => string.Equals(Path.GetFileNameWithoutExtension(p), name, StringComparison.CurrentCultureIgnoreCase))
            ?? shortcuts.Where(p => Path.GetFileNameWithoutExtension(p).Contains(name, StringComparison.CurrentCultureIgnoreCase))
                .Where(p => !Path.GetFileNameWithoutExtension(p).Contains("uninstall", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFileNameWithoutExtension(p).Contains("desinstalar", StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => Path.GetFileNameWithoutExtension(p).Length)
                .FirstOrDefault();
        var builtIn = name.ToLowerInvariant() switch
        {
            "notepad" or "bloco de notas" => "notepad.exe",
            "calculator" or "calculadora" => "calc.exe",
            "paint" => "mspaint.exe",
            "explorer" or "file explorer" or "explorador de arquivos" => "explorer.exe",
            _ => null,
        };
        var launch = match ?? builtIn;
        if (launch is null) return false;
        Process.Start(new ProcessStartInfo(launch) { UseShellExecute = true });
        return true;
    }

    /// <summary>Clicks by accessible name; on-screen matches win, but items scrolled out of view work too.</summary>
    private static bool Click(string name)
    {
        var element = Elements(WindowActivation.Foreground)
            .Where(e => string.Equals(e.Current.Name.Trim(), name.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(e => e.Current.IsOffscreen)
            .FirstOrDefault();
        if (element is null) return false;
        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke)) ((InvokePattern)invoke).Invoke();
        else if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select)) ((SelectionItemPattern)select).Select();
        else if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle)) ((TogglePattern)toggle).Toggle();
        else if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand)) ((ExpandCollapsePattern)expand).Expand();
        else return false;
        return true;
    }

    private static async Task<bool> PowerShellAsync(string script)
    {
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start);
        if (process is null) return false;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            return false;
        }

        return process.ExitCode == 0;
    }
}
