using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;
using CanReaderFD.App.Mvvm;
using CanReaderFD.App.Settings;
using CanReaderFD.Core.Abstractions;
using CanReaderFD.Core.Io;
using CanReaderFD.Core.Model;

namespace CanReaderFD.App.ViewModels;

/// <summary>Stan nagrywania do bufora: Start -> (nagrywa) Pauza -> (wstrzymane) Wznow -> ...</summary>
public enum CaptureState { Idle, Recording, Paused }

public sealed class MainViewModel : ViewModelBase, IDisposable
{
    private const int TraceDisplayCap = 5000;       // ile wierszy trzymamy w widoku Trace
    private const int CaptureCap = 2_000_000;        // twardy limit bufora (ochrona pamieci)

    private readonly ICanChannel _channel;
    private readonly ChannelConfig _config;

    private readonly ConcurrentQueue<CanFrame> _incoming = new();
    private readonly Dictionary<ulong, MonitorRow> _monitorIndex = new();
    private readonly Dictionary<ulong, IdFilterRow> _filterIndex = new();   // filtr ID: klucz -> wiersz
    private readonly List<CanFrame> _capture = new();   // bufor do zapisu (wszystko od "Start")
    private readonly DispatcherTimer _flush;
    private readonly DispatcherTimer _perSecond;

    private ICollectionView? _monitorView;   // widok Monitora z filtrem ID
    private bool _suppressRefresh;            // przy masowym zaznacz/odznacz odswiezamy raz na koncu

    private int _totalFrames;
    private int _framesSinceSecond;
    private int _nextNumber = 1;

    public ObservableCollection<FrameRow> TraceRows { get; } = new();
    public ObservableCollection<MonitorRow> MonitorRows { get; } = new();

    /// <summary>Boczny panel filtra ID - uzupelnia sie na zywo; odznaczone ID sa ukryte i niezapisywane.</summary>
    public ObservableCollection<IdFilterRow> Filters { get; } = new();

    public MainViewModel(ICanChannel channel, ChannelConfig config, AppSettings settings)
    {
        _channel = channel;
        _config = config;

        _channel.FrameReceived += (_, f) => _incoming.Enqueue(f);
        _channel.BusStatusChanged += (_, s) =>
            BusStatusText = s.Message is null ? s.Status.ToString() : $"{s.Status} · {s.Message}";

        string devName = string.IsNullOrWhiteSpace(config.DisplayName) ? config.Device : config.DisplayName;
        ConnectionText = $"{devName}  ·  {FormatBitrate(config.NominalBitrate)}  ·  {(config.ListenOnly ? "listen-only" : "normalny")}";

        // Widok Monitora z filtrem ID: odznaczone ID znikaja z siatki (dane lecą dalej w tle).
        _monitorView = CollectionViewSource.GetDefaultView(MonitorRows);
        _monitorView.Filter = o => o is MonitorRow r && IsIdEnabled(r.Key);

        _flush = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _flush.Tick += (_, _) => Flush();
        _flush.Start();

        _perSecond = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _perSecond.Tick += (_, _) => { FramesPerSecond = _framesSinceSecond; _framesSinceSecond = 0; };
        _perSecond.Start();
    }

    // --- wlasciwosci do bindingu ---
    private string _busStatusText = "—";
    public string BusStatusText { get => _busStatusText; set => Set(ref _busStatusText, value); }

    private int _framesPerSecond;
    public int FramesPerSecond { get => _framesPerSecond; set => Set(ref _framesPerSecond, value); }

    public int TotalFrames { get => _totalFrames; private set => Set(ref _totalFrames, value); }

    public string ConnectionText { get; }

    private CaptureState _state = CaptureState.Idle;
    public CaptureState State
    {
        get => _state;
        private set { if (Set(ref _state, value)) { Raise(nameof(CaptureButtonText)); Raise(nameof(CanSave)); Raise(nameof(CaptureInfo)); } }
    }

    /// <summary>Napis na przycisku Start/Pauza/Wznow zaleznie od stanu.</summary>
    public string CaptureButtonText => _state switch
    {
        CaptureState.Idle => "▶ Start",
        CaptureState.Recording => "⏸ Pauza",
        CaptureState.Paused => "▶ Wznów",
        _ => "▶ Start",
    };

    /// <summary>Zapis aktywny tylko podczas pauzy (jest co zapisac i nic nie dochodzi).</summary>
    public bool CanSave => _state == CaptureState.Paused && _capture.Count > 0;

    public string CaptureInfo => _state switch
    {
        CaptureState.Recording => $"● nagrywa do bufora: {_capture.Count} ramek",
        CaptureState.Paused => $"⏸ pauza: {_capture.Count} ramek w buforze (możesz zapisać)",
        _ => _capture.Count > 0 ? $"bufor: {_capture.Count} ramek" : "gotowy — kliknij Start, aby nagrywać",
    };

    public int CaptureCount => _capture.Count;

    /// <summary>Jeden przycisk: Start -> Pauza -> Wznow -> Pauza ...</summary>
    public void ToggleCapture()
    {
        switch (_state)
        {
            case CaptureState.Idle:       // Start: czysty bufor i zaczynamy nagrywac
                _capture.Clear();
                TraceRows.Clear();
                _nextNumber = 1;
                State = CaptureState.Recording;
                break;
            case CaptureState.Recording:  // Pauza
                State = CaptureState.Paused;
                break;
            case CaptureState.Paused:     // Wznow: dogrywamy dalej do tego samego bufora
                State = CaptureState.Recording;
                break;
        }
    }

    // --- filtr ID ---

    private bool IsIdEnabled(ulong key) => !_filterIndex.TryGetValue(key, out var fr) || fr.Enabled;

    private void OnFilterToggled(IdFilterRow _)
    {
        if (!_suppressRefresh) _monitorView?.Refresh();
    }

    private void InsertFilterSorted(IdFilterRow fr)
    {
        // Rosnaco po kluczu (standardowe ID przed rozszerzonymi, w obrebie rosnaco po wartosci).
        int i = 0;
        while (i < Filters.Count && Filters[i].Key < fr.Key) i++;
        Filters.Insert(i, fr);
    }

    /// <summary>Zaznacz / odznacz wszystkie ID naraz (przyciski „Wszystkie”/„Żadne”).</summary>
    public void SetAllFilters(bool on)
    {
        _suppressRefresh = true;
        foreach (var fr in Filters) fr.Enabled = on;
        _suppressRefresh = false;
        _monitorView?.Refresh();
    }

    private void Flush()
    {
        int processed = 0;
        bool grew = false;
        while (processed < 4000 && _incoming.TryDequeue(out var f))
        {
            processed++;
            _totalFrames++;
            _framesSinceSecond++;

            ulong key = ((ulong)(f.IsExtended ? 1 : 0) << 32) | f.Id;
            string idText = f.IsExtended ? f.Id.ToString("X8") : f.Id.ToString("X3");

            // Filtr ID (boczny panel) - nowe ID dopisujemy na zywo, domyslnie zaznaczone.
            if (!_filterIndex.TryGetValue(key, out var filter))
            {
                filter = new IdFilterRow(key, idText, f.IsExtended, OnFilterToggled);
                _filterIndex[key] = filter;
                InsertFilterSorted(filter);
            }
            filter.Count++;
            bool pass = filter.Enabled;

            // Monitor (grupowanie po ID) - ZAWSZE aktualizowany; widok i tak ukrywa odznaczone ID.
            if (!_monitorIndex.TryGetValue(key, out var row))
            {
                row = new MonitorRow(key, idText, f.IsExtended);
                _monitorIndex[key] = row;
                MonitorRows.Add(row);
            }
            row.Update(f);

            // Trace + bufor tylko gdy NAGRYWAMY i ID jest zaznaczone (reszta pomijana).
            if (_state == CaptureState.Recording && pass)
            {
                if (_capture.Count < CaptureCap) { _capture.Add(f); grew = true; }
                TraceRows.Add(FrameRow.From(_nextNumber++, f));
                if (TraceRows.Count > TraceDisplayCap) TraceRows.RemoveAt(0);
            }
        }
        if (processed > 0)
        {
            TotalFrames = _totalFrames;
            if (grew) Raise(nameof(CaptureInfo));
        }
    }

    /// <summary>Zapisuje bufor do pliku .trc (z metadanymi/opisem). Po zapisie wraca do stanu Idle (Start).</summary>
    public async Task SaveCaptureAsync(string path, string? description)
    {
        var snapshot = _capture.ToArray();
        var meta = new TraceMeta
        {
            ProgramName = App.ProductName,
            DeviceName = string.IsNullOrWhiteSpace(_config.DisplayName) ? _config.Device : _config.DisplayName,
            NominalBitrate = _config.NominalBitrate,
            DataBitrate = _config.DataBitrate,
            Fd = _config.UseFd,
            ListenOnly = _config.ListenOnly,
            Description = description,
        };
        await Task.Run(() =>
        {
            using var w = new TrcWriter(path, meta);
            foreach (var f in snapshot) w.Write(f);
        }).ConfigureAwait(true);

        State = CaptureState.Idle; // "od nowa jest Start"
    }

    public void ClearView()
    {
        TraceRows.Clear();
        MonitorRows.Clear();
        _monitorIndex.Clear();
        Filters.Clear();
        _filterIndex.Clear();
        _capture.Clear();
        _nextNumber = 1;
        State = CaptureState.Idle;
        Raise(nameof(CaptureInfo));
    }

    public async Task DisconnectAsync()
    {
        _flush.Stop();
        _perSecond.Stop();
        await _channel.CloseAsync();
    }

    private static string FormatBitrate(int br)
    {
        if (br >= 1_000_000)
        {
            double m = br / 1_000_000.0;
            return (m == Math.Floor(m) ? ((int)m).ToString() : m.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)) + " Mbit/s";
        }
        double k = br / 1000.0;
        return (k == Math.Floor(k) ? ((int)k).ToString() : k.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)) + " kbit/s";
    }

    public void Dispose() { }
}
