using System.Windows;
using CanReaderFD.App.Settings;
using CanReaderFD.App.Views;
using CanReaderFD.Core.Abstractions;

namespace CanReaderFD.App;

public partial class App : Application
{
    public const string ProductName = "CAN_Tester_tomoff";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var settings = SettingsStore.Load();
        var registry = BackendRegistry.CreateDefault();

        bool startAtSpeed = false;
        while (true)
        {
            var wizard = new ConnectionWindow(registry, settings, startAtSpeed);
            bool? ok = wizard.ShowDialog();
            if (ok != true || wizard.OpenedChannel is null) break; // anulowano kreator -> koniec

            var channel = wizard.OpenedChannel;
            var main = new MainWindow(channel, wizard.ResultConfig!, settings);
            MainWindow = main;
            main.ShowDialog(); // modalnie, blokuje do zamkniecia

            if (main.GoBackRequested)
            {
                // "Wstecz" - kanal juz zamkniety przez MainWindow; wroc do kreatora na wyborze predkosci.
                startAtSpeed = true;
                continue;
            }

            // Zamkniecie przez X - zamknij kanal czysto (wazne dla gs_usb) i zakoncz.
            try { channel.CloseAsync().GetAwaiter().GetResult(); } catch { }
            break;
        }

        Shutdown();
    }
}
