using System.Collections.Concurrent;
using System.Collections.ObjectModel;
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
    private readonly List<CanFrame> _capture = new();   // bufor do zapisu (wszystko od "Start")
    private readonly DispatcherTimer _flush;
    private readonly DispatcherTimer _perSecond;

    private int _totalFrames;
    private int _framesSinceSecond;
    private int _nextNumber = 1;

    public ObservableCollection<FrameRow> TraceRows { get; } = new();
    public ObservableCollection<MonitorRow> MonitorRows { get; } = new();

    public MainViewModel(ICanChannel channel, ChannelConfig config, AppSettings settings)
    {
        _channel = channel;
        _config = config;

        _channel.FrameReceived += (_, f) => _incoming.Enqueue(f);
        _channel.BusStatusChanged += (_, s) =>
            BusStatusText = s.Message is null ? s.Status.ToString() : $"{s.Status} · {s.Message}";

        string devName = string.IsNullOrWhiteSpace(config.DisplayName) ? config.Device : config.DisplayName;
        ConnectionText = $"{devName}  ·  {FormatBitrate(config.NominalBitrate)}  ·  {(config.ListenOnly ? "listen-only" : "normalny")}";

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

    private void Flush()
    {
        int processed = 0;
        bool grew = false;
        while (processed < 4000 && _incoming.TryDequeue(out var f))
        {
            processed++;
            _totalFrames++;
            _framesSinceSecond++;

            // Monitor (grupowanie po ID) - ZAWSZE na zywo, niezaleznie od nagrywania.
            ulong key = ((ulong)(f.IsExtended ? 1 : 0) << 32) | f.Id;
            if (!_monitorIndex.TryGetValue(key, out var row))
            {
                row = new MonitorRow(f.IsExtended ? f.Id.ToString("X8") : f.Id.ToString("X3"), f.IsExtended);
                _monitorIndex[key] = row;
                MonitorRows.Add(row);
            }
            row.Update(f);

            // Trace + bufor tylko gdy NAGRYWAMY (stan Recording).
            if (_state == CaptureState.Recording)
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

    private static string FormatBitrate(int br) => br >= 1_000_000 ? $"{br / 1_000_000} Mbit/s" : $"{br / 1000} kbit/s";

    public void Dispose() { }
}
