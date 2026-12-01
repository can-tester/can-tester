using System.Buffers.Binary;
using System.Diagnostics;
using CanReaderFD.Core.Abstractions;
using CanReaderFD.Core.Model;

namespace CanReaderFD.Core.Backends.GsUsb;

/// <summary>Jeden kanal gs_usb (candleLight) po WinUSB. Klasyczny CAN.</summary>
public sealed class GsUsbChannel : ICanChannel
{
    private const byte Channel0 = 0;

    private WinUsbDevice? _dev;
    private readonly Stopwatch _clock = new();
    private CancellationTokenSource? _cts;
    private Task? _reader;
    private int _echoCounter;
    private BtConst? _btConst;   // zapamietane zakresy/zegar - do zmiany predkosci w locie
    private uint _fclk;

    private static readonly int[] StdBitrates =
        { 10_000, 20_000, 50_000, 83_333, 100_000, 125_000, 250_000, 500_000, 800_000, 1_000_000 };

    public CanCapabilities Capabilities { get; private set; } = new();
    public bool IsOpen { get; private set; }

    public event EventHandler<CanFrame>? FrameReceived;
    public event EventHandler<BusStatusEventArgs>? BusStatusChanged;

    public async Task OpenAsync(ChannelConfig config, CancellationToken ct = default)
    {
        if (IsOpen) return;

        await Task.Run(() =>
        {
            Exception? last = null;
            // candleLight potrafi byc chwilowo zajety tuz po wpieciu i pierwsza komenda pada.
            // Ponawiamy RAZ (ze zwolnieniem urzadzenia). Wiecej prob nie ma sensu: jesli klon sie
            // zacial (err 31/5), pomoze tylko przepiecie USB - kolejne otwarcia tylko to pogarszaja.
            // Blednej predkosci (NotSupported) nie ponawiamy.
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                try { _dev = OpenAndInit(config); return; }
                catch (NotSupportedException) { throw; }
                catch (Exception ex)
                {
                    last = ex;
                    if (attempt < 2) Thread.Sleep(250);
                }
            }
            throw last ?? new InvalidOperationException("Nie udalo sie otworzyc gs_usb.");
        }, ct).ConfigureAwait(false);

        _clock.Restart();
        IsOpen = true;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _reader = Task.Run(() => ReadLoop(_cts.Token));
        BusStatusChanged?.Invoke(this, new BusStatusEventArgs
        {
            Status = BusStatus.Active,
            Message = $"gs_usb @ {config.NominalBitrate} bit/s{(config.ListenOnly ? " (listen-only)" : "")}",
        });
    }

    /// <summary>Jedna proba: znajdz urzadzenie, otworz, przejdz sekwencje konfiguracji. Przy bledzie zwalnia urzadzenie.</summary>
    private WinUsbDevice OpenAndInit(ChannelConfig config)
    {
        // Znajdz urzadzenie po sciezce (lub pierwsze dostepne).
        WinUsbDevice? dev = null;
        foreach (var d in WinUsbDevice.Enumerate(WinUsbDevice.CandleLightInterfaceGuid))
        {
            bool match = string.IsNullOrEmpty(config.Device) ||
                         string.Equals(d.DevicePath, config.Device, StringComparison.OrdinalIgnoreCase);
            if (match && dev is null) dev = d; else d.Dispose();
        }
        if (dev is null)
            throw new InvalidOperationException("Nie znaleziono urzadzenia candleLight/gs_usb.");

        try
        {
            dev.Open();

            // 1. host format (kolejnosc bajtow)
            dev.ControlOut(GsUsbProtocol.BREQ_HOST_FORMAT, 1, dev.InterfaceNumber, GsUsbProtocol.HostConfig());
            // 2. konfiguracja urzadzenia (liczba kanalow w icount - nam wystarczy kanal 0)
            _ = dev.ControlIn(GsUsbProtocol.BREQ_DEVICE_CONFIG, 1, dev.InterfaceNumber, 12);
            // 3. zakresy bit-timingu + cechy
            var btConst = BtConst.Parse(dev.ControlIn(GsUsbProtocol.BREQ_BT_CONST, Channel0, 0, 40));
            uint fclk = btConst.FclkCan != 0 ? btConst.FclkCan : 48_000_000; // F072 CANable = 48 MHz
            _btConst = btConst;
            _fclk = fclk;

            if (!BitTimingCalculator.TryCalculate(fclk, config.NominalBitrate, btConst, out var timing))
                throw new NotSupportedException(
                    $"Nie da sie ustawic {config.NominalBitrate} bit/s przy zegarze {fclk / 1_000_000.0:0.##} MHz.");

            // 4. bit timing
            dev.ControlOut(GsUsbProtocol.BREQ_BITTIMING, Channel0, 0, GsUsbProtocol.BitTiming(timing));
            // 5. start kanalu (ewentualnie listen-only)
            uint flags = 0;
            if (config.ListenOnly) flags |= GsUsbProtocol.MODE_LISTEN_ONLY;
            dev.ControlOut(GsUsbProtocol.BREQ_MODE, Channel0, 0, GsUsbProtocol.Mode(GsUsbProtocol.MODE_START, flags));

            Capabilities = new CanCapabilities
            {
                SupportsCanFd = false, // F072/candleLight = klasyczny; FD osobnym etapem
                SupportsBitrateSwitch = false,
                SupportsListenOnly = (btConst.Feature & GsUsbProtocol.FEATURE_LISTEN_ONLY) != 0,
                NominalBitrates = StdBitrates,
            };
            return dev;
        }
        catch
        {
            dev.Dispose(); // zwolnij, zeby kolejna proba dostala czyste urzadzenie
            throw;
        }
    }

    private void ReadLoop(CancellationToken ct)
    {
        var buf = new byte[64]; // naglowek 12 + do 8 danych (klasyczny); zapas na wariant z timestampem
        while (!ct.IsCancellationRequested && _dev is not null)
        {
            bool got;
            int n;
            try { got = _dev.ReadBulk(buf, out n, 100); }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested)
                    BusStatusChanged?.Invoke(this, new BusStatusEventArgs { Status = BusStatus.Error, Message = ex.Message });
                break;
            }
            if (!got || n < GsUsbProtocol.FrameHeaderSize) continue;

            uint echoId = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(0));
            uint canId = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(4));
            int dlc = buf[8];

            bool ext = (canId & GsUsbProtocol.CAN_EFF_FLAG) != 0;
            bool rtr = (canId & GsUsbProtocol.CAN_RTR_FLAG) != 0;
            bool err = (canId & GsUsbProtocol.CAN_ERR_FLAG) != 0;
            uint id = ext ? canId & GsUsbProtocol.CAN_EFF_MASK : canId & GsUsbProtocol.CAN_SFF_MASK;

            int len = rtr ? 0 : Math.Min(dlc, 8);
            if (n < GsUsbProtocol.FrameHeaderSize + len) len = Math.Max(0, n - GsUsbProtocol.FrameHeaderSize);
            var data = new byte[len];
            Array.Copy(buf, GsUsbProtocol.FrameHeaderSize, data, 0, len);

            FrameReceived?.Invoke(this, new CanFrame
            {
                Timestamp = _clock.Elapsed,
                Id = id,
                IsExtended = ext,
                IsRemote = rtr,
                IsErrorFrame = err,
                Data = data,
                // echo_id != 0xFFFFFFFF => to echo naszej wyslanej ramki (potwierdzenie Tx)
                Direction = echoId == GsUsbProtocol.ECHO_ID_RX ? CanDirection.Rx : CanDirection.Tx,
            });
        }
    }

    public Task SendAsync(CanFrame frame, CancellationToken ct = default)
    {
        if (_dev is null || !IsOpen) return Task.CompletedTask;

        uint canId = frame.IsExtended
            ? (frame.Id & GsUsbProtocol.CAN_EFF_MASK) | GsUsbProtocol.CAN_EFF_FLAG
            : frame.Id & GsUsbProtocol.CAN_SFF_MASK;
        if (frame.IsRemote) canId |= GsUsbProtocol.CAN_RTR_FLAG;

        int len = frame.IsRemote ? 0 : Math.Min(frame.Length, 8);
        var pkt = new byte[GsUsbProtocol.ClassicFrameSize]; // 20 bajtow
        uint echo = (uint)(System.Threading.Interlocked.Increment(ref _echoCounter) & 0x0F); // 0..15
        BinaryPrimitives.WriteUInt32LittleEndian(pkt.AsSpan(0), echo);
        BinaryPrimitives.WriteUInt32LittleEndian(pkt.AsSpan(4), canId);
        pkt[8] = (byte)Math.Min(frame.Length, 8); // can_dlc
        pkt[9] = Channel0;
        pkt[10] = 0; // flags
        pkt[11] = 0; // reserved
        for (int i = 0; i < len; i++) pkt[GsUsbProtocol.FrameHeaderSize + i] = frame.Data[i];

        var dev = _dev;
        return Task.Run(() => dev.WriteBulk(pkt), ct);
    }

    public Task<bool> TryReconfigureAsync(ChannelConfig config, CancellationToken ct = default)
    {
        if (!IsOpen || _dev is null || _btConst is null) return Task.FromResult(false);
        var dev = _dev;
        var bt = _btConst;
        uint fclk = _fclk;
        // Zmiana predkosci bez zamykania USB: RESET -> BITTIMING -> START. Chroni klona przed zawieszeniem.
        return Task.Run(() =>
        {
            if (!BitTimingCalculator.TryCalculate(fclk, config.NominalBitrate, bt, out var timing))
                throw new NotSupportedException(
                    $"Nie da sie ustawic {config.NominalBitrate} bit/s przy zegarze {fclk / 1_000_000.0:0.##} MHz.");
            dev.ControlOut(GsUsbProtocol.BREQ_MODE, Channel0, 0, GsUsbProtocol.Mode(GsUsbProtocol.MODE_RESET, 0));
            Thread.Sleep(15); // daj firmware klona chwile po zatrzymaniu kanalu (inaczej MODE_START potrafi zawisnac)
            dev.ControlOut(GsUsbProtocol.BREQ_BITTIMING, Channel0, 0, GsUsbProtocol.BitTiming(timing));
            Thread.Sleep(5);
            uint flags = config.ListenOnly ? GsUsbProtocol.MODE_LISTEN_ONLY : 0;
            dev.ControlOut(GsUsbProtocol.BREQ_MODE, Channel0, 0, GsUsbProtocol.Mode(GsUsbProtocol.MODE_START, flags));
            return true;
        }, ct);
    }

    public async Task CloseAsync()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _cts?.Cancel();
        // Najpierw przerwij strumien bulk (odblokowuje zawieszony ReadPipe i nie zostawia transferu w locie).
        try { _dev?.AbortPipes(); } catch { }
        if (_reader is not null) { try { await _reader.ConfigureAwait(false); } catch { } }

        if (_dev is not null)
        {
            try { _dev.ControlOut(GsUsbProtocol.BREQ_MODE, Channel0, 0, GsUsbProtocol.Mode(GsUsbProtocol.MODE_RESET, 0)); }
            catch { /* best-effort reset */ }
            _dev.Dispose();
            _dev = null;
        }
        BusStatusChanged?.Invoke(this, new BusStatusEventArgs { Status = BusStatus.Offline });
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        _cts?.Dispose();
    }
}
