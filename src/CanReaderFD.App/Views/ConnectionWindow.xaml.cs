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

    // Przyciski na wierzchu = tylko powszechnie stosowane predkosci. Rzadsze (stare auta)
    // sa schowane pod przyciskiem "Stare", by nie zasmiecac UI.
    private static readonly int[] CommonClassic = { 125_000, 250_000, 500_000, 1_000_000 };
    //   50k      - Fiat/Alfa B-CAN (komfort)
    //   83.333k  - Mercedes CAN-B (W203/W211/W220); slcan tego nie ma (tylko standardowe Sx)
    //   100k     - VAG / starsze BMW (komfort)
    //   800k     - rzadka posrednia
    // Pomijamy jednoprzewodowe/niszowe (33.3k SW-CAN/GMLAN, 95.24k GM) - sprzet, zwlaszcza
    // chinskie klony, i tak ich nie obsluguje.
    private static readonly int[] OldClassicFull = { 50_000, 83_333, 100_000, 800_000 };

    // CAN FD: na wierzchu dwie najczestsze pary arbitraz/dane; reszta pod "Inne" (pelne skale).
    private static readonly (int Arb, int Data)[] CommonFd = { (500_000, 2_000_000), (500_000, 5_000_000) };
    private static readonly int[] FdArbRates = { 250_000, 500_000, 1_000_000 };
    private static readonly int[] FdDataRates = { 1_000_000, 2_000_000, 4_000_000, 5_000_000, 8_000_000 };

    private readonly List<Button> _classicButtons = new();   // common + old (Tag=int bitrate)
    private readonly List<Button> _fdComboButtons = new();    // Tag=FdCombo
    private readonly List<Button> _fdArbButtons = new();      // Tag=int
    private readonly List<Button> _fdDataButtons = new();     // Tag=int

    private int _selectedBitrate = 500_000;   // klasyczny = nominalna; FD = arbitraz
    private int _selectedData = 2_000_000;
    private bool _fdMode;
    private bool _slcan;

    private readonly record struct FdCombo(int Arb, int Data);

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

        _slcan = dev.BackendId == "slcan";
        BuildRateUi();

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

    /// <summary>Buduje wszystkie zestawy przyciskow (klasyczny common+stare, FD combo+pelne skale).</summary>
    private void BuildRateUi()
    {
        var oldClassic = _slcan ? OldClassicFull.Where(x => x != 83_333).ToArray() : OldClassicFull;

        // --- KLASYCZNY: common na wierzchu + [Stare ▾] ---
        BitratePanel.Children.Clear();
        OldBitratePanel.Children.Clear();
        _classicButtons.Clear();

        foreach (var br in CommonClassic) AddClassicButton(br, BitratePanel);

        if (oldClassic.Length > 0)
        {
            var toggle = new Button { Content = "Stare ▾", Margin = new Thickness(0, 0, 8, 8), MinWidth = 64 };
            toggle.Click += (_, _) =>
            {
                bool show = OldBitratePanel.Visibility != Visibility.Visible;
                OldBitratePanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                toggle.Content = show ? "Stare ▴" : "Stare ▾";
            };
            BitratePanel.Children.Add(toggle);
            foreach (var br in oldClassic) AddClassicButton(br, OldBitratePanel);
        }

        // --- FD: dwa combo na wierzchu + [Inne ▾] (pelne skale arbitraz/dane) ---
        FdComboPanel.Children.Clear();
        FdArbPanel.Children.Clear();
        FdDataPanel.Children.Clear();
        _fdComboButtons.Clear();
        _fdArbButtons.Clear();
        _fdDataButtons.Clear();

        foreach (var (arb, data) in CommonFd)
        {
            var combo = new FdCombo(arb, data);
            var btn = new Button { Content = $"{FormatBitrate(arb)} / {FormatBitrate(data)}", Margin = new Thickness(0, 0, 8, 8), Tag = combo, MinWidth = 90 };
            btn.Click += (_, _) => { _selectedBitrate = arb; _selectedData = data; RefreshSelection(); };
            _fdComboButtons.Add(btn);
            FdComboPanel.Children.Add(btn);
        }
        var fdToggle = new Button { Content = "Inne ▾", Margin = new Thickness(0, 0, 8, 8), MinWidth = 64 };
        fdToggle.Click += (_, _) =>
        {
            bool show = FdCustomPanel.Visibility != Visibility.Visible;
            FdCustomPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            fdToggle.Content = show ? "Inne ▴" : "Inne ▾";
        };
        FdComboPanel.Children.Add(fdToggle);

        foreach (var br in FdArbRates)
        {
            var btn = new Button { Content = FormatBitrate(br), Margin = new Thickness(0, 0, 8, 8), Tag = br, MinWidth = 64 };
            btn.Click += (_, _) => { _selectedBitrate = br; RefreshSelection(); };
            _fdArbButtons.Add(btn);
            FdArbPanel.Children.Add(btn);
        }
        foreach (var br in FdDataRates)
        {
            var btn = new Button { Content = FormatBitrate(br), Margin = new Thickness(0, 0, 8, 8), Tag = br, MinWidth = 64 };
            btn.Click += (_, _) => { _selectedData = br; RefreshSelection(); };
            _fdDataButtons.Add(btn);
            FdDataPanel.Children.Add(btn);
        }

        // Jesli zapamietana predkosc jest "stara" - rozwin panel, by zaznaczenie bylo widoczne.
        if (oldClassic.Contains(_selectedBitrate)) OldBitratePanel.Visibility = Visibility.Visible;
    }

    private void AddClassicButton(int br, System.Windows.Controls.Panel host)
    {
        var btn = new Button { Content = FormatBitrate(br), Margin = new Thickness(0, 0, 8, 8), Tag = br, MinWidth = 64 };
        btn.Click += (_, _) => { _selectedBitrate = br; RefreshSelection(); };
        _classicButtons.Add(btn);
        host.Children.Add(btn);
    }

    /// <summary>Odswiezenie podswietlenia wszystkich przyciskow wg aktualnego wyboru i trybu.</summary>
    private void RefreshSelection()
    {
        var accent = (Style)FindResource("AccentButton");
        var normal = (Style)FindResource(typeof(Button));
        foreach (var b in _classicButtons) b.Style = (!_fdMode && (int)b.Tag! == _selectedBitrate) ? accent : normal;
        foreach (var b in _fdComboButtons) { var c = (FdCombo)b.Tag!; b.Style = (_fdMode && c.Arb == _selectedBitrate && c.Data == _selectedData) ? accent : normal; }
        foreach (var b in _fdArbButtons) b.Style = (_fdMode && (int)b.Tag! == _selectedBitrate) ? accent : normal;
        foreach (var b in _fdDataButtons) b.Style = (_fdMode && (int)b.Tag! == _selectedData) ? accent : normal;
    }

    private void SetFdMode(bool fd)
    {
        _fdMode = fd;
        ClassicPanel.Visibility = fd ? Visibility.Collapsed : Visibility.Visible;
        FdPanel.Visibility = fd ? Visibility.Visible : Visibility.Collapsed;

        // W trybie FD wybrana para musi byc sensowna (domyslnie 500k/2M); jesli wybor spoza combo - rozwin "Inne".
        if (fd)
        {
            if (!FdArbRates.Contains(_selectedBitrate)) _selectedBitrate = 500_000;
            if (!FdDataRates.Contains(_selectedData)) _selectedData = 2_000_000;
            bool isCommon = CommonFd.Any(c => c.Arb == _selectedBitrate && c.Data == _selectedData);
            if (!isCommon) FdCustomPanel.Visibility = Visibility.Visible;
        }
        else if (!CommonClassic.Contains(_selectedBitrate) && !OldClassicFull.Contains(_selectedBitrate))
        {
            _selectedBitrate = 500_000;
        }

        var accent = (Style)FindResource("AccentButton");
        var normal = (Style)FindResource(typeof(Button));
        ModeFdBtn.Style = fd ? accent : normal;
        ModeCanBtn.Style = fd ? normal : accent;
        RefreshSelection();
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
                // Wykryta "stara" predkosc - rozwin panel, by podswietlenie bylo widoczne.
                if (OldClassicFull.Contains(_selectedBitrate)) OldBitratePanel.Visibility = Visibility.Visible;
                RefreshSelection();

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
