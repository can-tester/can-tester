using System.Diagnostics;
using System.IO.Ports;
using System.Text;
using CanReaderFD.Core.Abstractions;
using CanReaderFD.Core.Model;

namespace CanReaderFD.Core.Backends.Slcan;

/// <summary>Kanal slcan na jednym porcie COM.</summary>
public sealed class SlcanChannel : ICanChannel
{
    private SerialPort? _port;
    private readonly Stopwatch _clock = new();
    private readonly StringBuilder _rx = new();
    private CancellationTokenSource? _cts;
    private Task? _reader;

    // Mapowanie predkosci nominalnej -> komenda slcan Sx.
    private static readonly Dictionary<int, char> BitrateCmd = new()
    {
        [10_000] = '0', [20_000] = '1', [50_000] = '2', [100_000] = '3',
        [125_000] = '4', [250_000] = '5', [500_000] = '6', [800_000] = '7',
        [1_000_000] = '8',
    };

    // Kod dlugosci FD (0..F) -> realna liczba bajtow.
    private static readonly int[] FdDlcToLen = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 12, 16, 20, 24, 32, 48, 64 };

    public CanCapabilities Capabilities { get; private set; } = new();
    public bool IsOpen { get; private set; }

    public event EventHandler<CanFrame>? FrameReceived;
    public event EventHandler<BusStatusEventArgs>? BusStatusChanged;

    public async Task OpenAsync(ChannelConfig config, CancellationToken ct = default)
    {
        if (IsOpen) return;

        if (!BitrateCmd.TryGetValue(config.NominalBitrate, out char brCmd))
            throw new NotSupportedException($"slcan nie wspiera predkosci {config.NominalBitrate} bit/s.");

        // Otwarcie portu: rozne adaptery slcan chca roznej predkosci UART. CANable (CDC) ignoruje baud,
        // ale niektore sterowniki ODRZUCAJA 2 Mbaud ("Parametr jest niepoprawny"). CH340 wymaga konkretnej.
        // Probujemy po kolei i wybieramy predkosc, przy ktorej adapter ODPOWIADA na komende wersji "V".
        _port = await Task.Run(() => OpenSlcanPort(config.Device), ct).ConfigureAwait(false);

        // Sekwencja inicjalizacji slcan.
        Write("C");                        // na wszelki wypadek zamknij ewentualny otwarty kanal
        await Task.Delay(50, ct).ConfigureAwait(false);
        Write($"S{brCmd}");                // predkosc nominalna
        Write(config.ListenOnly ? "L" : "O"); // L = listen-only, O = normalny

        _clock.Restart();
        IsOpen = true;

        // Klasyczny slcan (F072) - FD niewspierane; faktyczne FD zaleznie od firmware.
        Capabilities = new CanCapabilities
        {
            SupportsCanFd = false,
            SupportsBitrateSwitch = false,
            SupportsListenOnly = true,
            NominalBitrates = BitrateCmd.Keys.OrderBy(x => x).ToArray(),
        };

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _reader = Task.Run(() => ReadLoop(_cts.Token));
        BusStatusChanged?.Invoke(this, new BusStatusEventArgs { Status = BusStatus.Active, Message = $"{config.Device} @ {config.NominalBitrate} bit/s" });
    }

    // Kolejnosc prob predkosci UART (od najszybszych typowych dla slcan do bezpiecznej 115200).
    private static readonly int[] BaudCandidates = { 2_000_000, 1_000_000, 921_600, 460_800, 230_400, 115_200 };

    private static SerialPort MakePort(string device, int baud) => new(device, baud)
    {
        ReadTimeout = 150,
        WriteTimeout = 500,
        NewLine = "\r",
        Handshake = Handshake.None,
        DtrEnable = true,
        RtsEnable = true,
    };

    /// <summary>
    /// Otwiera port slcan dobierajac predkosc UART. Preferuje predkosc, przy ktorej adapter
    /// odpowiada na "V" (wersja). Gdy nikt nie odpowie - bierze pierwsza, ktora w ogole sie otworzyla
    /// (CDC, gdzie baud nie ma znaczenia). Rzuca czytelny blad, gdy portu nie da sie otworzyc wcale.
    /// </summary>
    private static SerialPort OpenSlcanPort(string device)
    {
        int firstOpenBaud = -1;
        Exception? last = null;

        foreach (int baud in BaudCandidates)
        {
            SerialPort? p = null;
            try
            {
                p = MakePort(device, baud);
                p.Open();
                if (firstOpenBaud < 0) firstOpenBaud = baud;

                // Zapytaj o wersje - jesli adapter odpowie, to jest wlasciwa predkosc.
                try
                {
                    p.DiscardInBuffer();
                    p.Write("C\r");
                    Thread.Sleep(30);
                    p.Write("V\r");
                }
                catch { }
                Thread.Sleep(120);

                if (p.BytesToRead > 0) { try { p.DiscardInBuffer(); } catch { } return p; }

                p.Close(); p.Dispose(); // ta predkosc otwarta, ale cisza - sprobuj nastepnej
            }
            catch (Exception ex)
            {
                last = ex;
                try { p?.Dispose(); } catch { }
            }
        }

        // Nikt nie odpowiedzial, ale cos sie otworzylo (np. czyste CDC) - uzyj tego.
        if (firstOpenBaud > 0)
        {
            var p = MakePort(device, firstOpenBaud);
            p.Open();
            return p;
        }

        throw new InvalidOperationException(
            $"Nie udało się otworzyć portu {device}. Czy adapter jest wolny (nie zajęty przez inny program) i ma sterownik? " +
            (last is not null ? "(" + last.Message + ")" : ""));
    }

    private void Write(string cmd)
    {
        if (_port is null) return;
        _port.Write(cmd + "\r");
    }

    private void ReadLoop(CancellationToken ct)
    {
        var buf = new byte[4096];
        while (!ct.IsCancellationRequested && _port is { IsOpen: true })
        {
            int n;
            try { n = _port.Read(buf, 0, buf.Length); }
            catch (TimeoutException) { continue; }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                BusStatusChanged?.Invoke(this, new BusStatusEventArgs { Status = BusStatus.Error, Message = ex.Message });
                break;
            }

            for (int i = 0; i < n; i++)
            {
                char c = (char)buf[i];
                if (c == '\r')
                {
                    if (_rx.Length > 0) { TryEmit(_rx.ToString()); _rx.Clear(); }
                }
                else if (c != '\n' && c != (char)0x07 /*BELL=blad komendy*/)
                {
                    _rx.Append(c);
                }
            }
        }
    }

    /// <summary>Parsuje pojedyncza linie slcan i emituje ramke.</summary>
    private void TryEmit(string line)
    {
        if (line.Length == 0) return;
        char t = line[0];
        try
        {
            switch (t)
            {
                case 't': EmitData(line, extended: false, fd: false, brs: false); break;
                case 'T': EmitData(line, extended: true, fd: false, brs: false); break;
                case 'r': EmitRemote(line, extended: false); break;
                case 'R': EmitRemote(line, extended: true); break;
                // Rozszerzenia FD (CANable 2.0 / slcan-FD):
                case 'd': EmitData(line, extended: false, fd: true, brs: false); break;
                case 'D': EmitData(line, extended: true, fd: true, brs: false); break;
                case 'b': EmitData(line, extended: false, fd: true, brs: true); break;
                case 'B': EmitData(line, extended: true, fd: true, brs: true); break;
                default: break; // 'z','Z',wersje,stany - pomijamy
            }
        }
        catch { /* uszkodzona linia - pomijamy */ }
    }

    private void EmitData(string line, bool extended, bool fd, bool brs)
    {
        int p = 1;
        int idLen = extended ? 8 : 3;
        uint id = Convert.ToUInt32(line.Substring(p, idLen), 16); p += idLen;
        int dlc = Convert.ToInt32(line.Substring(p, 1), 16); p += 1;
        int len = fd ? FdDlcToLen[dlc] : Math.Min(dlc, 8);

        var data = new byte[len];
        for (int b = 0; b < len; b++)
            data[b] = Convert.ToByte(line.Substring(p + b * 2, 2), 16);

        FrameReceived?.Invoke(this, new CanFrame
        {
            Timestamp = _clock.Elapsed,
            Id = id,
            IsExtended = extended,
            IsFd = fd,
            BitrateSwitch = brs,
            Data = data,
            Direction = CanDirection.Rx,
        });
    }

    private void EmitRemote(string line, bool extended)
    {
        int p = 1;
        int idLen = extended ? 8 : 3;
        uint id = Convert.ToUInt32(line.Substring(p, idLen), 16);

        FrameReceived?.Invoke(this, new CanFrame
        {
            Timestamp = _clock.Elapsed,
            Id = id,
            IsExtended = extended,
            IsRemote = true,
            Direction = CanDirection.Rx,
        });
    }

    public Task SendAsync(CanFrame frame, CancellationToken ct = default)
    {
        if (_port is not { IsOpen: true }) return Task.CompletedTask;
        var sb = new StringBuilder();
        char cmd = frame.IsExtended ? 'T' : 't';
        sb.Append(cmd);
        sb.Append(frame.IsExtended ? frame.Id.ToString("X8") : frame.Id.ToString("X3"));
        sb.Append(Math.Min(frame.Length, 8).ToString("X1"));
        for (int b = 0; b < Math.Min(frame.Length, 8); b++) sb.Append(frame.Data[b].ToString("X2"));
        Write(sb.ToString());
        return Task.CompletedTask;
    }

    public Task<bool> TryReconfigureAsync(ChannelConfig config, CancellationToken ct = default)
    {
        if (_port is not { IsOpen: true }) return Task.FromResult(false);
        if (!BitrateCmd.TryGetValue(config.NominalBitrate, out char brCmd))
            throw new NotSupportedException($"slcan nie wspiera predkosci {config.NominalBitrate} bit/s.");
        // slcan pozwala przestawic predkosc bez zamykania portu COM: C -> Sx -> O/L.
        Write("C");
        Write($"S{brCmd}");
        Write(config.ListenOnly ? "L" : "O");
        return Task.FromResult(true);
    }

    public async Task CloseAsync()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _cts?.Cancel();
        if (_reader is not null) { try { await _reader.ConfigureAwait(false); } catch { } }
        try { Write("C"); } catch { }
        try { _port?.Close(); } catch { }
        _port?.Dispose();
        _port = null;
        BusStatusChanged?.Invoke(this, new BusStatusEventArgs { Status = BusStatus.Offline });
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        _cts?.Dispose();
    }
}
