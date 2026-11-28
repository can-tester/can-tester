using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CanReaderFD.App.Services;
using CanReaderFD.App.Settings;
using CanReaderFD.Core.Abstractions;

namespace CanReaderFD.App.Views;

public partial class ConnectionWindow : Window
{
    private readonly BackendRegistry _registry;
    private readonly AppSettings _settings;

    private readonly int[] _bitrates = { 125_000, 250_000, 500_000, 800_000, 1_000_000 };
    private readonly List<Button> _bitrateButtons = new();
    private int _selectedBitrate = 500_000;

    // Kanal zostawiony otwarty przez udana auto-detekcje - przejmiemy go przy "Polacz",
    // zeby NIE otwierac urzadzenia drugi raz (drugie otwarcie wiesza tanie klony gs_usb).
    private ICanChannel? _autoChannel;
    private string _autoBackendId = "";
    private string _autoDevice = "";

    public ICanChannel? OpenedChannel { get; private set; }
    public ChannelConfig? ResultConfig { get; private set; }
    public ICanBackend? ResultBackend { get; private set; }

    public ConnectionWindow(BackendRegistry registry, AppSettings settings)
    {
        _registry = registry;
        _settings = settings;
        _selectedBitrate = settings.NominalBitrate;
        InitializeComponent();
        Loaded += (_, _) => PopulateDevices();
        // Jesli okno zamkniete bez przejecia kanalu (anulowanie) - zwolnij ewentualny kanal z detekcji.
        Closed += (_, _) => DiscardAutoChannel();
    }

    private async void DiscardAutoChannel()
    {
        var ch = _autoChannel;
        _autoChannel = null;
        if (ch is not null) { try { await ch.DisposeAsync(); } catch { } }
    }

    private sealed class DeviceItem
    {
        public string BackendId { get; init; } = "";
        public string Device { get; init; } = "";
        public string DisplayName { get; init; } = "";
        public string Detail { get; init; } = "";
        public string Glyph { get; init; } = "▦";
        public string Badge { get; init; } = "";
        public Visibility BadgeVisibility => string.IsNullOrEmpty(Badge) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PopulateDevices()
    {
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
                    "virtual" => "symulator · klasyczny + FD",
                    "gs_usb" => "candleLight · USB natywny (WinUSB) · klasyczny CAN",
                    "slcan" => $"{dev.Device} · slcan · klasyczny CAN",
                    _ => dev.Device,
                },
                Glyph = dev.BackendId switch { "virtual" => "∿", "gs_usb" => "⚡", _ => "▦" },
                Badge = isLast ? "ostatnio używane" : "",
            });
        }

        DeviceList.ItemsSource = items;
        if (items.Count == 0)
        {
            ScanInfo.Text = "Nie znaleziono urządzeń. Podłącz adapter i kliknij „Skanuj ponownie”.";
            NextBtn.IsEnabled = false;
        }
        else
        {
            ScanInfo.Text = $"Znaleziono {items.Count} urządzeń. Wybierz jedno i kliknij „Dalej”.";
            NextBtn.IsEnabled = true;
            int lastIdx = items.FindIndex(i => i.Badge != "");
            DeviceList.SelectedIndex = lastIdx >= 0 ? lastIdx : 0;
        }
    }

    private void Scan_Click(object sender, RoutedEventArgs e) { DiscardAutoChannel(); PopulateDevices(); }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceList.SelectedItem is not DeviceItem dev)
        {
            MessageBox.Show(this, "Wybierz urządzenie.", "CAN-Tester", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Step2Info.Text = $"{dev.DisplayName}  ·  {dev.Device}";
        BuildBitrateButtons();

        ListenOnlyCheck.IsChecked = _settings.ListenOnly;
        AutoConnectCheck.IsChecked = _settings.AutoConnect;

        Step1Panel.Visibility = Visibility.Collapsed;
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

    private static string FormatBitrate(int br) => br >= 1_000_000 ? $"{br / 1_000_000}M" : $"{br / 1000}k";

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
            NominalBitrate = _selectedBitrate,
            DataBitrate = _settings.DataBitrate,
            UseFd = false,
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
            MessageBox.Show(this, msg, "CAN-Tester", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
