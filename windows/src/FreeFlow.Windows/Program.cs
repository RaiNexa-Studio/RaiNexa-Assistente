using FreeFlow.Core.Settings;
using FreeFlow.Windows.Platform;
using FreeFlow.Windows.UI;
using Microsoft.Win32;

namespace FreeFlow.Windows;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        // One instance per user session: a second keyboard hook would double-handle shortcuts.
        using var mutex = new Mutex(initiallyOwned: true, @"Local\RaiNexa.Windows.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show("RaiNexa is already running. Look for its icon in the notification area (system tray).", "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetColorMode(SystemColorMode.Dark);
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ReportUnexpected(e.Exception);

        var directory = TestMode.DataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RaiNexa");
        CopyFreeFlowData(directory);
        SettingsStore store;
        try
        {
            store = new SettingsStore(directory, new DpapiProtector());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("RaiNexa could not open its settings folder: " + ex.Message, "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        // A WindowsFormsSynchronizationContext must exist before the controller captures it.
        using var bootstrap = new Control();
        _ = bootstrap.Handle;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        using var controller = new AppController(store, TestMode.LoadAudioPcm());
        try
        {
            controller.Start();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show("RaiNexa could not install its keyboard shortcut handler: " + ex.Message, "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        void OnSessionSwitch(object? sender, SessionSwitchEventArgs e) => controller.HandleSessionSwitch();
        SystemEvents.SessionSwitch += OnSessionSwitch;
        try
        {
            using var context = new TrayApplicationContext(controller);
            Application.Run(context);
        }
        finally
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
        }

        return 0;
    }

    /// <summary>First run: keep the key and settings from the earlier FreeFlow test build.</summary>
    private static void CopyFreeFlowData(string directory)
    {
        var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FreeFlow");
        if (TestMode.DataDirectory is not null || Directory.Exists(directory) || !Directory.Exists(old)) return;
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var file in Directory.EnumerateFiles(old)) File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Setup simply asks for the key again.
        }
    }

    /// <summary>Shows a generic message; never includes transcripts, clipboard or other user content.</summary>
    private static void ReportUnexpected(Exception ex)
    {
        MessageBox.Show(
            "RaiNexa hit an unexpected error and recovered (" + ex.GetType().Name + "). If dictation misbehaves, quit and restart RaiNexa from the tray menu.",
            "RaiNexa",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }
}
