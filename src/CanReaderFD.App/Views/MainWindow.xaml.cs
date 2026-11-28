using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using CanReaderFD.App.Services;
using CanReaderFD.App.Settings;
using CanReaderFD.App.ViewModels;
using CanReaderFD.Core.Abstractions;
using Microsoft.Win32;

namespace CanReaderFD.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly AppSettings _settings;

    /// <summary>true = zamknieto przez "Wstecz" (wroc do wyboru predkosci), nie przez X (zamknij program).</summary>
    public bool GoBackRequested { get; private set; }

    public MainWindow(ICanChannel channel, ChannelConfig config, AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        _vm = new MainViewModel(channel, config, settings);
        DataContext = _vm;

        _vm.TraceRows.CollectionChanged += OnTraceChanged;
        Closed += (_, _) => _vm.Dispose();

        // Ciche sprawdzenie aktualizacji przy starcie (nie blokuje UI; cicho gdy brak neta/aktualizacji).
        if (settings.CheckUpdatesOnStartup)
            Loaded += async (_, _) => await UpdateService.CheckAsync(_settings, this, silent: true);
    }

    private void OnTraceChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_vm.Paused || e.Action != NotifyCollectionChangedAction.Add) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            // Straznik: lista mogla zostac wyczyszczona zanim ten callback sie wykonal.
            int n = TraceGrid.Items.Count;
            if (n == 0) return;
            var last = TraceGrid.Items[n - 1];
            if (last is not null) TraceGrid.ScrollIntoView(last);
        });
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsRecording)
        {
            _vm.StopRecording();
            RecordBtn.Content = "● Nagrywaj";
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Zapisz nagranie",
            Filter = "PCAN trace (*.trc)|*.trc|Wszystkie pliki (*.*)|*.*",
            DefaultExt = ".trc",
            FileName = $"can_{DateTime.Now:yyyyMMdd_HHmmss}.trc",
        };
        if (dlg.ShowDialog(this) == true)
        {
            _vm.StartRecording(dlg.FileName);
            RecordBtn.Content = "■ Stop";
        }
    }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        _vm.Paused = !_vm.Paused;
        PauseBtn.Content = _vm.Paused ? "▶ Wznów" : "⏸ Pauza";
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => _vm.ClearView();

    private async void Back_Click(object sender, RoutedEventArgs e)
    {
        // Zatrzymaj nasluch i wroc do wyboru predkosci (App pokaze kreator ponownie).
        GoBackRequested = true;
        await _vm.DisconnectAsync();
        Close();
    }
}
