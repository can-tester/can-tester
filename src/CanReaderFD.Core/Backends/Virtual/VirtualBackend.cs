using System.Diagnostics;
using CanReaderFD.Core.Abstractions;
using CanReaderFD.Core.Model;

namespace CanReaderFD.Core.Backends.Virtual;

/// <summary>Backend testowy - nie wymaga sprzetu. Generuje syntetyczny ruch CAN.</summary>
public sealed class VirtualBackend : ICanBackend
{
    public string Id => "virtual";
    public string DisplayName => "Wirtualny (generator testowy)";
    public bool IsAvailable => true;

    public IReadOnlyList<CanDeviceInfo> Enumerate() => new[]
    {
        new CanDeviceInfo { BackendId = Id, Device = "sim", DisplayName = "Symulator magistrali" }
    };

    public ICanChannel CreateChannel() => new VirtualChannel();
}

/// <summary>Kanal wirtualny - emituje przykladowe ramki co kilkadziesiat ms.</summary>
public sealed class VirtualChannel : ICanChannel
{
    private readonly Stopwatch _clock = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public CanCapabilities Capabilities { get; } = new()
    {
        SupportsCanFd = true,            // symulator "umie" FD - do testow UI
        SupportsBitrateSwitch = true,
        SupportsListenOnly = true,
        NominalBitrates = new[] { 125_000, 250_000, 500_000, 1_000_000 },
        DataBitrates = new[] { 1_000_000, 2_000_000, 4_000_000, 5_000_000 },
    };

    public bool IsOpen { get; private set; }

    public event EventHandler<CanFrame>? FrameReceived;
    public event EventHandler<BusStatusEventArgs>? BusStatusChanged;

    public Task OpenAsync(ChannelConfig config, CancellationToken ct = default)
    {
        if (IsOpen) return Task.CompletedTask;
        _clock.Restart();
        IsOpen = true;
        BusStatusChanged?.Invoke(this, new BusStatusEventArgs { Status = BusStatus.Active, Message = "Symulator aktywny" });

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _loop = Task.Run(() => RunAsync(config, _cts.Token));
        return Task.CompletedTask;
    }

    private async Task RunAsync(ChannelConfig config, CancellationToken ct)
    {
        var rnd = new Random();
        uint counter = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(rnd.Next(20, 120), ct).ConfigureAwait(false);
                counter++;
                bool fd = config.UseFd && (counter % 5 == 0);
                int len = fd ? new[] { 12, 16, 24, 32, 48, 64 }[rnd.Next(6)] : rnd.Next(0, 9);
                var data = new byte[len];
                rnd.NextBytes(data);

                var frame = new CanFrame
                {
                    Timestamp = _clock.Elapsed,
                    Id = (uint)rnd.Next(0x100, 0x7FF),
                    IsExtended = counter % 7 == 0,
                    IsFd = fd,
                    BitrateSwitch = fd,
                    Data = data,
                    Direction = CanDirection.Rx,
                };
                FrameReceived?.Invoke(this, frame);
            }
        }
        catch (OperationCanceledException) { }
    }

    public Task SendAsync(CanFrame frame, CancellationToken ct = default) => Task.CompletedTask;

    // Symulator generuje niezaleznie od predkosci - "rekonfiguracja" jest natychmiastowa.
    public Task<bool> TryReconfigureAsync(ChannelConfig config, CancellationToken ct = default) => Task.FromResult(true);

    public async Task CloseAsync()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _cts?.Cancel();
        if (_loop is not null) { try { await _loop.ConfigureAwait(false); } catch { } }
        BusStatusChanged?.Invoke(this, new BusStatusEventArgs { Status = BusStatus.Offline });
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        _cts?.Dispose();
    }
}
