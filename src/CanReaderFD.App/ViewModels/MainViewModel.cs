using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using CanReaderFD.App.Mvvm;
using CanReaderFD.App.Settings;
using CanReaderFD.Core.Abstractions;
using CanReaderFD.Core.Io;
using CanReaderFD.Core.Model;
using CanReaderFD.Core.Recording;

namespace CanReaderFD.App.ViewModels;

public sealed class MainViewModel : ViewModelBase, IDisposable
{
    private const int TraceCap = 5000;

    private readonly ICanChannel _channel;
    private readonly ChannelConfig _config;
    private readonly Recorder _recorder;

    private readonly ConcurrentQueue<CanFrame> _incoming = new();
    private readonly Dictionary<ulong, MonitorRow> _monitorIndex = new();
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
        _recorder = new Recorder(channel);
        _recorder.StateChanged += (_, _) => { Raise(nameof(RecordInfo)); Raise(nameof(IsRecording)); };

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

    public bool Paused { get; set; }

    public bool IsRecording => _recorder.IsRecording;
    public string RecordInfo => _recorder.IsRecording
        ? $"● REC  {Path.GetFileName(_recorder.CurrentFile)}  ({_recorder.FramesWritten})"
        : "nie nagrywa";

    private void Flush()
    {
        int processed = 0;
        while (processed < 2000 && _incoming.TryDequeue(out var f))
        {
            processed++;
            _totalFrames++;
            _framesSinceSecond++;

            // Monitor (grupowanie po ID)
            ulong key = ((ulong)(f.IsExtended ? 1 : 0) << 32) | f.Id;
            if (!_monitorIndex.TryGetValue(key, out var row))
            {
                row = new MonitorRow(f.IsExtended ? f.Id.ToString("X8") : f.Id.ToString("X3"), f.IsExtended);
                _monitorIndex[key] = row;
                MonitorRows.Add(row);
            }
            row.Update(f);

            // Trace (chronologicznie), chyba ze pauza
            if (!Paused)
            {
                TraceRows.Add(FrameRow.From(_nextNumber++, f));
                if (TraceRows.Count > TraceCap) TraceRows.RemoveAt(0);
            }
        }
        if (processed > 0)
        {
            TotalFrames = _totalFrames;
            Raise(nameof(RecordInfo));
        }
    }

    public void StartRecording(string path)
    {
        _recorder.Start(new TrcWriter(path), path);
    }

    public void StopRecording() => _recorder.Stop();

    public void ClearView()
    {
        TraceRows.Clear();
        MonitorRows.Clear();
        _monitorIndex.Clear();
        _nextNumber = 1;
    }

    public async Task DisconnectAsync()
    {
        _flush.Stop();
        _perSecond.Stop();
        _recorder.Stop();
        await _channel.CloseAsync();
    }

    private static string FormatBitrate(int br) => br >= 1_000_000 ? $"{br / 1_000_000} Mbit/s" : $"{br / 1000} kbit/s";

    public void Dispose()
    {
        _recorder.Dispose();
    }
}
