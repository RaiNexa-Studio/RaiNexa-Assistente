using RaiNexa.Core.Settings;
using RaiNexa.Windows.Platform;
using RaiNexa.Windows.UI;
using Microsoft.Win32;

namespace RaiNexa.Windows;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        // One instance per user session: a second keyboard hook would double-handle shortcuts.
        using var mutex = new Mutex(initiallyOwned: true, @"Local\RaiNexa.Windows.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show("A RaiNexa já tá aberta. Procure a carinha no alto da tela ou o ícone perto do relógio.", "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetColorMode(SystemColorMode.Dark);
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ReportUnexpected(e.Exception);

        var directory = TestMode.DataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RaiNexa");
        SettingsStore store;
        try
        {
            store = new SettingsStore(directory, new DpapiProtector());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("Não consegui abrir a pasta de configurações: " + ex.Message, "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        RaiNexa.Core.Voice.Diary.File = Path.Combine(directory, "diario.txt");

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
            MessageBox.Show("Não consegui ligar os atalhos do teclado: " + ex.Message, "RaiNexa", MessageBoxButtons.OK, MessageBoxIcon.Error);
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

    /// <summary>Shows a generic message; never includes transcripts, clipboard or other user content.</summary>
    private static void ReportUnexpected(Exception ex)
    {
        MessageBox.Show(
            "Deu um erro inesperado (" + ex.GetType().Name + "), mas continuo aberta. Se algo ficar estranho, feche e abra a RaiNexa de novo.",
            "RaiNexa",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning);
    }
}
