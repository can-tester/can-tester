using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CanReaderFD.App.Services;
using CanReaderFD.App.Settings;
using CanReaderFD.Core.Abstractions;

namespace CanReaderFD.App.Views;

public partial class ConnectionWindow : Window
{
    private readonly BackendRegistry _registry;
    private readonly AppSettings _settings;
    private readonly bool _startAtSpeed;

    // Pelny zestaw predkosci nominalnych (ustawiany per-sprzet w GoToStep2):
    //   50k   - Fiat B-CAN / komfort
    //   83.333k - Mercedes CAN-B (wnetrze); slcan tego nie ma (tylko standardowe Sx)
    private int[] _bitrates = { 50_000, 83_333, 125_000, 250_000, 500_000, 800_000, 1_000_000 };
    private readonly List<Button> _bitrateButtons = new();
    private int _selectedBitrate = 500_000;

    // CAN FD: skale prędkości danych + tryb (pokazywane tylko dla sprzetu FD-capable).
    private readonly int[] _dataRates = { 1_000_000, 2_000_000, 4_000_000, 5_000_000, 8_000_000 };
    private readonly List<Button> _dataButtons = new();
    private int _selectedData = 2_000_000;
    private bool _fdMode;

    // Auto-skan sprzetu na Kroku 1 - zeby podlaczony adapter pojawil sie sam.
    private DispatcherTimer? _rescan;
    private string _deviceSignature = "";

    // Kanal zostawiony otwarty przez udana auto-detekcje - przejmiemy go przy "Polacz",
    // zeby NIE otwierac urzadzenia drugi raz (drugie otwarcie wiesza tanie klony gs_usb).
    private ICanChannel? _autoChannel;
    private string _autoBackendId = "";
    private string _autoDevice = "";

    public ICanChannel? OpenedChannel { get; private set; }
    public ChannelConfig? ResultConfig { get; private set; }
    public ICanBackend? ResultBackend { get; private set; }

    public ConnectionWindow(BackendRegistry registry, AppSettings settings, bool startAtSpeed = false)
    {
        _registry = registry;
        _settings = settings;
        _startAtSpeed = startAtSpeed;
        _selectedBitrate = settings.NominalBitrate;
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += (_, _) => { StopRescan(); DiscardAutoChannel(); };
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        PopulateDevices();
        StartRescan();

        // "Wstecz" z monitora wraca od razu do wyboru predkosci dla ostatniego urzadzenia.
        if (_startAtSpeed && DeviceList.SelectedItem is DeviceItem dev)
        {
            GoToStep2(dev);
            return;
        }

        // Sprawdzenie aktualizacji zaraz po wyszukaniu sprzetu (tylko przy swiezym starcie, nie po "Wstecz").
        // Cicho, gdy brak neta/aktualizacji; okno aktualizuj/anuluj, gdy jest nowsza wersja.
        if (_settings.CheckUpdatesOnStartup)
            _ = UpdateService.CheckAsync(_settings, this, silent: true);
    }

    private sealed class DeviceItem
    {
        public string BackendId { get; init; } = "";
        public string Device { get; init; } = "";
        public string DisplayName { get; init; } = "";
        public string Detail { get; init; } = "";
        public string Glyph { get; init; } = "▦";
        public string Badge { get; init; } = "";
        public bool Fd { get; init; }
        public Visibility BadgeVisibility => string.IsNullOrEmpty(Badge) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void StartRescan()
    {
        _rescan ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _rescan.Tick -= Rescan_Tick;
        _rescan.Tick += Rescan_Tick;
        _rescan.Start();
    }

    private void StopRescan() => _rescan?.Stop();

    private void Rescan_Tick(object? sender, EventArgs e)
    {
        // Skanujemy tylko gdy jestesmy na Kroku 1 (wybor sprzetu / brak sprzetu).
        if (Step2Panel.Visibility == Visibility.Visible) return;
        if (Signature() != _deviceSignature) PopulateDevices();
    }

    private string Signature()
    {
        var devs = _registry.EnumerateAll();
        return string.Join("|", devs.Select(d => d.BackendId + ":" + d.Device));
    }

    private void PopulateDevices()
    {
        string prevKey = (DeviceList.SelectedItem as DeviceItem) is { } sel ? sel.BackendId + ":" + sel.Device : "";

        var items = new List<DeviceItem>();
        foreach (var dev in _registry.EnumerateAll())
        {
            bool isLast = dev.BackendId == _settings.BackendId && dev.Device == _settings.Device;
            items.Add(new DeviceItem
            {
                BackendId = dev.BackendId,
                Device = dev.Device,
                DisplayName = dev.DisplayName,
                Detail = dev.BackendId switch
                {
                    "pcan" => "PEAK · PCANBasic · klasyczny CAN",
                    "gs_usb" => "candleLight · USB natywny (WinUSB) · klasyczny CAN",
                    "slcan" => $"{dev.Device} · slcan · klasyczny CAN",
                    _ => dev.Device,
                },
                Glyph = dev.BackendId switch { "pcan" => "◆", "gs_usb" => "⚡", _ => "▦" },
                Badge = isLast ? "ostatnio używane" : "",
                Fd = dev.SupportsFd,
            });
        }

        _deviceSignature = string.Join("|", items.Select(i => i.BackendId + ":" + i.Device));
        DeviceList.ItemsSource = items;

        if (items.Count == 0)
        {
            Step1Panel.Visibility = Visibility.Collapsed;
            NoHwPanel.Visibility = Visibility.Visible;
            NextBtn.IsEnabled = false;
            ScanInfo.Text = "";
        }
        else
        {
            Step1Panel.Visibility = Visibility.Visible;
            NoHwPanel.Visibility = Visibility.Collapsed;
            ScanInfo.Text = $"Znaleziono {items.Count} urządzeń. Wybierz jedno i kliknij „Dalej”.";
            NextBtn.IsEnabled = true;

            int idx = prevKey != "" ? items.FindIndex(i => i.BackendId + ":" + i.Device == prevKey) : -1;
            if (idx < 0) idx = items.FindIndex(i => i.Badge != "");
            DeviceList.SelectedIndex = idx >= 0 ? idx : 0;
        }
    }

    private void Scan_Click(object sender, RoutedEventArgs e) { DiscardAutoChannel(); PopulateDevices(); }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceList.SelectedItem is not DeviceItem dev)
        {
            MessageBox.Show(this, "Wybierz urządzenie.", App.ProductName, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        GoToStep2(dev);
    }

    private void GoToStep2(DeviceItem dev)
    {
        StopRescan(); // na Kroku 2 nie przeskanowujemy listy
        Step2Info.Text = $"{dev.DisplayName}  ·  {dev.Device}";

        // slcan obsluguje tylko standardowe predkosci Sx - 83.333k (Mercedes) tam nie ma.
        _bitrates = dev.BackendId == "slcan"
            ? new[] { 50_000, 125_000, 250_000, 500_000, 800_000, 1_000_000 }
            : new[] { 50_000, 83_333, 125_000, 250_000, 500_000, 800_000, 1_000_000 };
        if (!_bitrates.Contains(_selectedBitrate)) _selectedBitrate = 500_000;
        BuildBitrateButtons();
        BuildDataButtons();

        // Tryb FD tylko dla sprzetu FD-capable; domyslnie klasyczny (chyba ze uzytkownik wczesniej wybral FD).
        bool fdCapable = dev.Fd;
        ModePanel.Visibility = fdCapable ? Visibility.Visible : Visibility.Collapsed;
        SetFdMode(fdCapable && _settings.UseFd);

        ListenOnlyCheck.IsChecked = _settings.ListenOnly;
        AutoConnectCheck.IsChecked = _settings.AutoConnect;

        Step1Panel.Visibility = Visibility.Collapsed;
        NoHwPanel.Visibility = Visibility.Collapsed;
        Step2Panel.Visibility = Visibility.Visible;
        ScanBtn.Visibility = Visibility.Collapsed;
        NextBtn.Visibility = Visibility.Collapsed;
        BackBtn.Visibility = Visibility.Visible;
        ConnectBtn.Visibility = Visibility.Visible;
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        DiscardAutoChannel();
        Step2Panel.Visibility = Visibility.Collapsed;
        Step1Panel.Visibility = Visibility.Visible;
        ScanBtn.Visibility = Visibility.Visible;
        NextBtn.Visibility = Visibility.Visible;
        BackBtn.Visibility = Visibility.Collapsed;
        ConnectBtn.Visibility = Visibility.Collapsed;
        PopulateDevices();
        StartRescan();
    }

    private void BuildBitrateButtons()
    {
        BitratePanel.Children.Clear();
        _bitrateButtons.Clear();
        foreach (var br in _bitrates)
        {
            var btn = new Button
            {
                Content = FormatBitrate(br),
                Margin = new Thickness(0, 0, 8, 8),
                Tag = br,
                MinWidth = 64,
            };
            btn.Click += (_, _) => { _selectedBitrate = br; UpdateBitrateSelection(); };
            _bitrateButtons.Add(btn);
            BitratePanel.Children.Add(btn);
        }
        UpdateBitrateSelection();
    }

    private void UpdateBitrateSelection()
    {
        var accent = (Style)FindResource("AccentButton");
        var normal = (Style)FindResource(typeof(Button));
        foreach (var btn in _bitrateButtons)
        {
            bool sel = (int)btn.Tag! == _selectedBitrate;
            btn.Style = sel ? accent : normal;
        }
    }

    private void BuildDataButtons()
    {
        DataBitratePanel.Children.Clear();
        _dataButtons.Clear();
        if (!_dataRates.Contains(_selectedData)) _selectedData = 2_000_000;
        foreach (var br in _dataRates)
        {
            var btn = new Button
            {
                Content = FormatBitrate(br),
                Margin = new Thickness(0, 0, 8, 8),
                Tag = br,
                MinWidth = 64,
            };
            btn.Click += (_, _) => { _selectedData = br; UpdateDataSelection(); };
            _dataButtons.Add(btn);
            DataBitratePanel.Children.Add(btn);
        }
        UpdateDataSelection();
    }

    private void UpdateDataSelection()
    {
        var accent = (Style)FindResource("AccentButton");
        var normal = (Style)FindResource(typeof(Button));
        foreach (var btn in _dataButtons)
            btn.Style = (int)btn.Tag! == _selectedData ? accent : normal;
    }

    private void SetFdMode(bool fd)
    {
        _fdMode = fd;
        DataRatePanel.Visibility = fd ? Visibility.Visible : Visibility.Collapsed;
        NominalLabel.Text = fd ? "Prędkość nagłówka / arbitrażu" : "Prędkość nominalna";

        var accent = (Style)FindResource("AccentButton");
        var normal = (Style)FindResource(typeof(Button));
        ModeFdBtn.Style = fd ? accent : normal;
        ModeCanBtn.Style = fd ? normal : accent;
    }

    private void ModeCan_Click(object sender, RoutedEventArgs e) => SetFdMode(false);
    private void ModeFd_Click(object sender, RoutedEventArgs e) => SetFdMode(true);

    private static string FormatBitrate(int br)
    {
        // Pokaz ulamek tylko gdy niecalkowite (83.333k -> "83.3k", 500000 -> "500k", 2000000 -> "2M").
        if (br >= 1_000_000)
        {
            double m = br / 1_000_000.0;
            return (m == Math.Floor(m) ? ((int)m).ToString() : m.ToString("0.#", CultureInfo.InvariantCulture)) + "M";
        }
        double k = br / 1000.0;
        return (k == Math.Floor(k) ? ((int)k).ToString() : k.ToString("0.#", CultureInfo.InvariantCulture)) + "k";
    }

    private async void AutoDetect_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceList.SelectedItem is not DeviceItem dev) return;
        var backend = _registry.Find(dev.BackendId);
        if (backend is null) return;

        AutoDetectBtn.IsEnabled = false;
        ConnectBtn.IsEnabled = false;
        AutoDetectStatus.Foreground = (Brush)FindResource("TextSecondary");
        AutoDetectStatus.Text = "Skanuję prędkości (listen-only)…";

        // Poprzedni kanal z detekcji (jesli byl) juz nieaktualny.
        DiscardAutoChannel();

        var progress = new Progress<int>(br => AutoDetectStatus.Text = $"Sprawdzam {FormatBitrate(br)}…");
        try
        {
            // Najpierw probujemy ostatnio wybrana predkosc - czesto trafia od razu, bez przelaczen.
            var result = await BitrateAutoDetect.DetectAsync(backend, dev.Device, 300, _selectedBitrate, progress);
            if (result is not null)
            {
                _selectedBitrate = result.Bitrate;
                UpdateBitrateSelection();

                // Jesli detekcja oddala otwarty kanal - trzymamy go i uzyjemy przy "Polacz"
                // (zero drugiego otwarcia USB = klon sie nie wiesza).
                if (result.Channel is not null)
                {
                    _autoChannel = result.Channel;
                    _autoBackendId = dev.BackendId;
                    _autoDevice = dev.Device;
                }

                AutoDetectStatus.Foreground = (Brush)FindResource("Success");
                AutoDetectStatus.Text = $"Wykryto {FormatBitrate(result.Bitrate)}  ({result.Frames} ramek). Ustawiono i zapamiętam.";
            }
            else
            {
                AutoDetectStatus.Foreground = (Brush)FindResource("Warning");
                AutoDetectStatus.Text = "Brak ruchu na magistrali — nie udało się wykryć. Wybierz prędkość ręcznie.";
            }
        }
        catch (Exception ex)
        {
            AutoDetectStatus.Foreground = (Brush)FindResource("Danger");
            AutoDetectStatus.Text = "Błąd auto-detekcji: " + ex.Message;
        }
        finally
        {
            AutoDetectBtn.IsEnabled = true;
            ConnectBtn.IsEnabled = true;
        }
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceList.SelectedItem is not DeviceItem dev) return;
        var backend = _registry.Find(dev.BackendId);
        if (backend is null) return;

        var config = new ChannelConfig
        {
            Device = dev.Device,
            DisplayName = dev.DisplayName,
            NominalBitrate = _selectedBitrate,
            DataBitrate = _selectedData,
            UseFd = _fdMode,
            ListenOnly = ListenOnlyCheck.IsChecked == true,
        };

        ConnectBtn.IsEnabled = false;
        try
        {
            ICanChannel? channel = null;

            // 1) Jesli mamy otwarty kanal z auto-detekcji dla TEGO urzadzenia - przejmij go
            //    i tylko przestaw na docelowa konfiguracje w locie (bez drugiego otwarcia USB).
            if (_autoChannel is not null && _autoBackendId == dev.BackendId && _autoDevice == dev.Device)
            {
                var auto = _autoChannel;
                _autoChannel = null; // przejete - nie zwalniac w Closed
                try
                {
                    if (await auto.TryReconfigureAsync(config))
                        channel = auto;
                    else
                        await auto.DisposeAsync(); // backend nie umie w locie - otworzymy swiezo
                }
                catch
                {
                    try { await auto.DisposeAsync(); } catch { }
                }
            }

            // 2) Brak gotowego kanalu - swieze otwarcie (lagodne, jednorazowe).
            if (channel is null)
            {
                channel = backend.CreateChannel();
                await channel.OpenAsync(config);
            }

            _settings.BackendId = dev.BackendId;
            _settings.Device = dev.Device;
            _settings.NominalBitrate = _selectedBitrate;
            _settings.DataBitrate = _selectedData;
            _settings.UseFd = _fdMode;
            _settings.ListenOnly = config.ListenOnly;
            _settings.AutoConnect = AutoConnectCheck.IsChecked == true;
            SettingsStore.Save(_settings);

            OpenedChannel = channel;
            ResultConfig = config;
            ResultBackend = backend;
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            ConnectBtn.IsEnabled = true;
            string msg = "Nie udało się połączyć:\n" + ex.Message;
            // Typowe zawieszenie taniego klona gs_usb - jedyny pewny ratunek to przepiecie USB.
            if (ex.Message.Contains("err 31") || ex.Message.Contains("err 5") || ex.Message.Contains("err 121"))
                msg += "\n\nAdapter prawdopodobnie się zaciął. Odłącz go z USB, odczekaj ~3 s i podłącz ponownie, potem spróbuj jeszcze raz.";
            MessageBox.Show(this, msg, App.ProductName, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void DiscardAutoChannel()
    {
        var ch = _autoChannel;
        _autoChannel = null;
        if (ch is not null) { try { await ch.DisposeAsync(); } catch { } }
    }
}
