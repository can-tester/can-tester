using System;
using Velopack;

namespace CanReaderFD.App;

/// <summary>
/// Jawny punkt wejscia. Velopack musi wystartowac jako pierwsza rzecz w Main -
/// przy hookach instalacji/aktualizacji/odinstalowania konczy proces, zanim ruszy WPF.
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
