using System.Diagnostics;
using System.Globalization;
using CanReaderFD.Core.Abstractions;
using CanReaderFD.Core.Model;

namespace CanReaderFD.Core.Backends.Pcan;

/// <summary>Jeden kanal PEAK przez PCANBasic. Klasyczny CAN (FD osobnym etapem).</summary>
public sealed class PcanChannel : ICanChannel
{
    private ushort _handle;
    private bool _initialized;
    private bool _fd;
    private readonly Stopwatch _clock = new();
    private CancellationTokenSource? _cts;
    private Task? _reader;

    private static readonly Dictionary<int, ushort> BaudMap = new()
    {
        [1_000_000] = PcanBasic.BAUD_1M, [800_000] = PcanBasic.BAUD_800K, [500_000] = PcanBasic.BAUD_500K,
        [250_000] = PcanBasic.BAUD_250K, [125_000] = PcanBasic.BAUD_125K, [100_000] = PcanBasic.BAUD_100K,
        [95_000] = PcanBasic.BAUD_95K, [83_000] = PcanBasic.BAUD_83K, [50_000] = PcanBasic.BAUD_50K,
        [47_000] = PcanBasic.BAUD_47K, [33_000] = PcanBasic.BAUD_33K, [20_000] = PcanBasic.BAUD_20K,
        [10_000] = PcanBasic.BAUD_10K, [5_000] = PcanBasic.BAUD_5K,
    };

    public CanCapabilities Capabilities { get; private set; } = new();
    public bool IsOpen { get; private set; }

    public event EventHandler<CanFrame>? FrameReceived;
    public event EventHandler<BusStatusEventArgs>? BusStatusChanged;

    private static ushort ParseHandle(string device)
    {
        // Format "PCAN:81" (uchwyt dziesietnie). Dla pewnosci akceptujemy tez samo "81".
        string s = device.Contains(':') ? device[(device.IndexOf(':') + 1)..] : device;
        return ushort.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) ? h : (ushort)0;
    }

    private static ushort Baud(int bitrate) =>
        BaudMap.TryGetValue(bitrate, out var b) ? b
        : throw new NotSupportedException($"PCAN nie ma standardowej predkosci {bitrate} bit/s.");

    public async Task OpenAsync(ChannelConfig config, CancellationToken ct = default)
    {
        if (IsOpen) return;
        _handle = ParseHandle(config.Device);
        if (_handle == 0) throw new InvalidOperationException("Nieprawidlowy uchwyt kanalu PCAN.");

        _fd = config.UseFd;
        ushort baud = _fd ? (ushort)0 : Baud(config.NominalBitrate);
        string fdBitrate = _fd ? PcanBasic.BuildFdBitrate(config.NominalBitrate, config.DataBitrate) : "";

        await Task.Run(() =>
        {
            uint st = _fd
                ? PcanBasic.CAN_InitializeFD(_handle, fdBitrate)
                : PcanBasic.CAN_Initialize(_handle, baud, 0, 0, 0);
            if (st != PcanBasic.ERROR_OK)
                throw new InvalidOperationException($"CAN_Initialize{(_fd ? "FD" : "")}: {PcanBasic.ErrorText(st)}");
            _initialized = true;

            if (config.ListenOnly)
            {
                uint on = PcanBasic.PARAMETER_ON;
                PcanBasic.CAN_SetValue(_handle, PcanBasic.PCAN_LISTEN_ONLY, ref on, 4);
            }
        }, ct).ConfigureAwait(false);

        _clock.Restart();
        IsOpen = true;
        Capabilities = new CanCapabilities
        {
            SupportsCanFd = _fd,
            SupportsBitrateSwitch = _fd,
            SupportsListenOnly = true,
            NominalBitrates = BaudMap.Keys.OrderBy(x => x).ToArray(),
        };

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _reader = Task.Run(() => ReadLoop(_cts.Token));
        BusStatusChanged?.Invoke(this, new BusStatusEventArgs
        {
            Status = BusStatus.Active,
            Message = $"PCAN @ {config.NominalBitrate} bit/s{(config.ListenOnly ? " (listen-only)" : "")}",
        });
    }

    private void ReadLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _initialized)
        {
            PcanBasic.TPCANMsgFD mf = default;
            PcanBasic.TPCANMsg m = default;
            uint st = _fd
                ? PcanBasic.CAN_ReadFD(_handle, out mf, out _)
                : PcanBasic.CAN_Read(_handle, out m, out _);

            if (st == PcanBasic.ERROR_QRCVEMPTY) { Thread.Sleep(1); continue; }
            if (st != PcanBasic.ERROR_OK)
            {
                // Statusy magistrali (BUSOFF/HEAVY/LIGHT/PASSIVE) tez przychodza tu - zglos i jedz dalej.
                if ((st & (PcanBasic.ERROR_BUSOFF | PcanBasic.ERROR_BUSPASSIVE | PcanBasic.ERROR_BUSHEAVY | PcanBasic.ERROR_BUSLIGHT)) != 0)
                {
                    if (!ct.IsCancellationRequested)
                        BusStatusChanged?.Invoke(this, new BusStatusEventArgs { Status = BusStatus.Warning, Message = PcanBasic.ErrorText(st) });
                }
                Thread.Sleep(st == 0 ? 0 : 1);
                continue;
            }

            CanFrame? frame = _fd ? ParseFd(mf) : ParseClassic(m);
            if (frame is not null) FrameReceived?.Invoke(this, frame);
        }
    }

    private CanFrame? ParseClassic(PcanBasic.TPCANMsg msg)
    {
        if ((msg.MSGTYPE & PcanBasic.MSG_STATUS) != 0) return null; // ramka statusowa - nie dane
        bool rtr = (msg.MSGTYPE & PcanBasic.MSG_RTR) != 0;
        int len = rtr ? 0 : Math.Min(msg.LEN, (byte)8);
        var data = new byte[len];
        if (len > 0 && msg.DATA is not null) Array.Copy(msg.DATA, data, len);
        return new CanFrame
        {
            Timestamp = _clock.Elapsed,
            Id = msg.ID,
            IsExtended = (msg.MSGTYPE & PcanBasic.MSG_EXTENDED) != 0,
            IsRemote = rtr,
            IsErrorFrame = (msg.MSGTYPE & PcanBasic.MSG_ERRFRAME) != 0,
            Data = data,
            Direction = CanDirection.Rx,
        };
    }

    private CanFrame? ParseFd(PcanBasic.TPCANMsgFD msg)
    {
        if ((msg.MSGTYPE & PcanBasic.MSG_STATUS) != 0) return null;
        bool fd = (msg.MSGTYPE & PcanBasic.MSG_FD) != 0;
        bool rtr = (msg.MSGTYPE & PcanBasic.MSG_RTR) != 0;
        int dlc = msg.DLC & 0x0F;
        int len = rtr ? 0 : (fd ? PcanBasic.FdDlcToLen[dlc] : Math.Min(dlc, 8));
        var data = new byte[len];
        if (len > 0 && msg.DATA is not null) Array.Copy(msg.DATA, data, Math.Min(len, msg.DATA.Length));
        return new CanFrame
        {
            Timestamp = _clock.Elapsed,
            Id = msg.ID,
            IsExtended = (msg.MSGTYPE & PcanBasic.MSG_EXTENDED) != 0,
            IsRemote = rtr,
            IsFd = fd,
            BitrateSwitch = (msg.MSGTYPE & PcanBasic.MSG_BRS) != 0,
            ErrorStateIndicator = (msg.MSGTYPE & PcanBasic.MSG_ESI) != 0,
            IsErrorFrame = (msg.MSGTYPE & PcanBasic.MSG_ERRFRAME) != 0,
            Data = data,
            Direction = CanDirection.Rx,
        };
    }

    public Task SendAsync(CanFrame frame, CancellationToken ct = default)
    {
        if (!IsOpen || !_initialized) return Task.CompletedTask;
        var msg = new TPCANMsgBuild(frame);
        return Task.Run(() =>
        {
            var m = msg.Msg;
            PcanBasic.CAN_Write(_handle, ref m);
        }, ct);
    }

    // Maly pomocnik budujacy TPCANMsg z CanFrame (klasyczny, max 8 bajtow).
    private readonly struct TPCANMsgBuild
    {
        public readonly PcanBasic.TPCANMsg Msg;
        public TPCANMsgBuild(CanFrame f)
        {
            byte type = f.IsExtended ? PcanBasic.MSG_EXTENDED : PcanBasic.MSG_STANDARD;
            if (f.IsRemote) type |= PcanBasic.MSG_RTR;
            int len = f.IsRemote ? 0 : Math.Min(f.Length, 8);
            var data = new byte[8];
            for (int i = 0; i < len; i++) data[i] = f.Data[i];
            Msg = new PcanBasic.TPCANMsg
            {
                ID = f.IsExtended ? f.Id & 0x1FFFFFFF : f.Id & 0x7FF,
                MSGTYPE = type,
                LEN = (byte)len,
                DATA = data,
            };
        }
    }

    public Task<bool> TryReconfigureAsync(ChannelConfig config, CancellationToken ct = default)
    {
        if (!IsOpen || !_initialized) return Task.FromResult(false);
        bool fd = config.UseFd;
        // Policz parametry z gory (rzuci NotSupported przy nietypowej predkosci) - przed uninit.
        ushort baud = fd ? (ushort)0 : Baud(config.NominalBitrate);
        string fdBitrate = fd ? PcanBasic.BuildFdBitrate(config.NominalBitrate, config.DataBitrate) : "";
        return Task.Run(() =>
        {
            // PCAN znosi re-init bez problemu (to nie kruchy klon): uninit -> init -> listen-only.
            PcanBasic.CAN_Uninitialize(_handle);
            uint st = fd ? PcanBasic.CAN_InitializeFD(_handle, fdBitrate)
                         : PcanBasic.CAN_Initialize(_handle, baud, 0, 0, 0);
            if (st != PcanBasic.ERROR_OK)
            {
                _initialized = false;
                throw new InvalidOperationException($"CAN_Initialize{(fd ? "FD" : "")}: {PcanBasic.ErrorText(st)}");
            }
            _fd = fd;
            if (config.ListenOnly)
            {
                uint on = PcanBasic.PARAMETER_ON;
                PcanBasic.CAN_SetValue(_handle, PcanBasic.PCAN_LISTEN_ONLY, ref on, 4);
            }
            return true;
        }, ct);
    }

    public async Task CloseAsync()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _cts?.Cancel();
        if (_reader is not null) { try { await _reader.ConfigureAwait(false); } catch { } }
        if (_initialized)
        {
            try { PcanBasic.CAN_Uninitialize(_handle); } catch { }
            _initialized = false;
        }
        BusStatusChanged?.Invoke(this, new BusStatusEventArgs { Status = BusStatus.Offline });
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        _cts?.Dispose();
    }
}
