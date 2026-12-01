using System.Collections.Specialized;
using System.IO;
using System.Windows;
using CanReaderFD.App.Services;
using CanReaderFD.App.Settings;
using CanReaderFD.App.ViewModels;
using CanReaderFD.Core.Abstractions;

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

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.CanSave) return;

        // Wlasne okno zapisu (zastepuje natywne): nawigacja + nazwa + opis WYMAGANY + [Zapisz]/[Zapisz-Wyslij].
        string startDir = string.IsNullOrWhiteSpace(_settings.LastSaveDir)
            ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            : _settings.LastSaveDir;
        var dlg = new SaveRecordingWindow(startDir, $"can_{DateTime.Now:yyyyMMdd_HHmmss}") { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Action == SaveAction.None) return;

        _settings.LastSaveDir = Path.GetDirectoryName(dlg.FullPath) ?? _settings.LastSaveDir;
        SettingsStore.Save(_settings);

        // 1) Zapis na dysk (zawsze).
        try
        {
            await _vm.SaveCaptureAsync(dlg.FullPath, dlg.Opis);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Nie udało się zapisać pliku:\n" + ex.Message, App.ProductName,
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (dlg.Action == SaveAction.Save)
        {
            MessageBox.Show(this, "Zapisano:\n" + dlg.FullPath, App.ProductName,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // 2) Dodatkowo wyslij na FTP (Zapisz/Wyslij).
        await SendToFtpAsync(dlg.FullPath);
    }

    private async Task SendToFtpAsync(string localPath)
    {
        var cfg = FtpSettingsStore.Load();
        if (cfg is null || !cfg.IsComplete)
        {
            // Pierwsze uzycie - poproś o dane serwera (zapamietane lokalnie, zaszyfrowane DPAPI).
            var fw = new FtpConfigWindow(cfg) { Owner = this };
            if (fw.ShowDialog() != true)
            {
                MessageBox.Show(this, "Zapisano na dysk. Wysyłkę pominięto (brak danych FTP).", App.ProductName,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            cfg = fw.Result;
            FtpSettingsStore.Save(cfg);
        }

        try
        {
            string remote = await FtpUploader.UploadAsync(cfg, localPath);
            MessageBox.Show(this, "Zapisano na dysku i wysłano na FTP:\n" + remote, App.ProductName,
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Plik zapisano na dysku, ale wysyłka na FTP się nie powiodła:\n" + ex.Message +
                "\n\nSprawdź dane serwera (otworzą się ponownie przy kolejnej wysyłce, jeśli je wyczyścisz).",
                App.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => _vm.ClearView();

    private void FilterAll_Click(object sender, RoutedEventArgs e) => _vm.SetAllFilters(true);
    private void FilterNone_Click(object sender, RoutedEventArgs e) => _vm.SetAllFilters(false);

    private async void Back_Click(object sender, RoutedEventArgs e)
    {
        // Zatrzymaj nasluch i wroc do wyboru predkosci (App pokaze kreator ponownie).
        GoBackRequested = true;
        await _vm.DisconnectAsync();
        Close();
    }
}
