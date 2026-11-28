using System.Windows;
using CanReaderFD.App.Settings;
using CanReaderFD.App.Views;
using CanReaderFD.Core.Abstractions;

namespace CanReaderFD.App;

public partial class App : Application
{
    public const string ProductName = "CAN-Tester by tomoff";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var settings = SettingsStore.Load();
        var registry = BackendRegistry.CreateDefault();

        var wizard = new ConnectionWindow(registry, settings);
        bool? ok = wizard.ShowDialog();

        if (ok == true && wizard.OpenedChannel is not null)
        {
            var main = new MainWindow(wizard.OpenedChannel, wizard.ResultConfig!, settings);
            main.Closed += (_, _) => Shutdown();
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow = main;
            main.Show();
        }
        else
        {
            Shutdown();
        }
    }
}
