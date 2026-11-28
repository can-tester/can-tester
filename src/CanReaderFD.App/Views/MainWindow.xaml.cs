using System.Collections.Specialized;
using System.IO;
using System.Windows;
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
    }

    private void OnTraceChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            // Straznik: lista mogla zostac wyczyszczona zanim ten callback sie wykonal.
            int n = TraceGrid.Items.Count;
            if (n == 0) return;
            var last = TraceGrid.Items[n - 1];
            if (last is not null) TraceGrid.ScrollIntoView(last);
        });
    }

    private void Capture_Click(object sender, RoutedEventArgs e) => _vm.ToggleCapture();

    private async void Save_Click(object sender, RoutedEventArgs e) => await DoSaveAsync(alsoSend: false);

    private async void Send_Click(object sender, RoutedEventArgs e) => await DoSaveAsync(alsoSend: true);

    private async Task DoSaveAsync(bool alsoSend)
    {
        if (!_vm.CanSave) return;

        var dlg = new SaveFileDialog
        {
            Title = alsoSend ? "Zapisz i wyślij nagranie" : "Zapisz nagranie",
            Filter = "PCAN trace (*.trc)|*.trc|Wszystkie pliki (*.*)|*.*",
            DefaultExt = ".trc",
            FileName = $"can_{DateTime.Now:yyyyMMdd_HHmmss}.trc",
        };
        if (dlg.ShowDialog(this) != true) return;

        // Okno OPIS - warunki pomiaru / co dokladnie robiono (trafia do naglowka .trc).
        var descDlg = new DescriptionWindow(dlg.FileName) { Owner = this };
        if (descDlg.ShowDialog() != true) return;
        string? description = descDlg.Description;

        try
        {
            await _vm.SaveCaptureAsync(dlg.FileName, description);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Nie udało się zapisać pliku:\n" + ex.Message, App.ProductName,
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (!alsoSend)
        {
            MessageBox.Show(this, "Zapisano:\n" + dlg.FileName, App.ProductName,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Dodatkowo: wyslij kopie do repozytorium (katalog users_frame) jako backup.
        try
        {
            string url = await RepoUploader.UploadAsync(_settings.UpdateUrl, dlg.FileName, "users_frame", description);
            MessageBox.Show(this, "Zapisano na dysku i wysłano do repozytorium:\n" + url, App.ProductName,
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Plik zapisano na dysku, ale wysyłka do repozytorium się nie powiodła:\n" + ex.Message +
                "\n\n(Wysyłka wymaga zainstalowanego i zalogowanego GitHub CLI „gh”.)",
                App.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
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
