using CanReaderFD.Core.Abstractions;
using CanReaderFD.Core.Io;
using CanReaderFD.Core.Model;

namespace CanReaderFD.Core.Recording;

/// <summary>
/// Spina kanal z zapisem do pliku. Subskrybuje FrameReceived i podaje ramki do writera.
/// Watek-bezpieczny zapis (lock), bo ramki przychodza z watku czytajacego backend.
/// </summary>
public sealed class Recorder : IDisposable
{
    private readonly ICanChannel _channel;
    private ITraceWriter? _writer;
    private readonly object _lock = new();

    public bool IsRecording { get; private set; }
    public int FramesWritten { get; private set; }
    public string? CurrentFile { get; private set; }

    public event EventHandler? StateChanged;

    public Recorder(ICanChannel channel)
    {
        _channel = channel;
        _channel.FrameReceived += OnFrame;
    }

    public void Start(ITraceWriter writer, string? file = null)
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = writer;
            FramesWritten = 0;
            CurrentFile = file;
            IsRecording = true;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
            IsRecording = false;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnFrame(object? sender, CanFrame frame)
    {
        lock (_lock)
        {
            if (!IsRecording || _writer is null) return;
            _writer.Write(frame);
            FramesWritten = _writer.Count;
        }
    }

    public void Dispose()
    {
        _channel.FrameReceived -= OnFrame;
        Stop();
    }
}
