using CanReaderFD.Core.Model;

namespace CanReaderFD.Core.Abstractions;

/// <summary>Co dany sprzet realnie potrafi. UI wyszarza to, czego backend nie wspiera.</summary>
public sealed class CanCapabilities
{
    public bool SupportsCanFd { get; init; }
    public bool SupportsBitrateSwitch { get; init; }
    public bool SupportsListenOnly { get; init; }
    /// <summary>Dostepne predkosci nominalne (bit/s). Pusta lista = dowolna.</summary>
    public IReadOnlyList<int> NominalBitrates { get; init; } = Array.Empty<int>();
    /// <summary>Dostepne predkosci danych FD (bit/s). Pusta, gdy brak FD.</summary>
    public IReadOnlyList<int> DataBitrates { get; init; } = Array.Empty<int>();
}

/// <summary>Konfiguracja otwarcia kanalu.</summary>
public sealed class ChannelConfig
{
    /// <summary>Identyfikator urzadzenia wg backendu (np. "COM5", "gs_usb:0", "PCAN:81").</summary>
    public string Device { get; init; } = "";
    /// <summary>Nazwa czytelna do pokazania w UI (np. "PCAN-USB Pro FD — kanał 1"). Gdy pusto, UI uzyje Device.</summary>
    public string DisplayName { get; init; } = "";
    /// <summary>Predkosc nominalna w bit/s (faza arbitrazu).</summary>
    public int NominalBitrate { get; init; } = 500_000;
    /// <summary>Predkosc danych FD w bit/s. Uzywane tylko gdy UseFd=true.</summary>
    public int DataBitrate { get; init; } = 2_000_000;
    /// <summary>Wlacz tryb CAN FD (tylko gdy backend go wspiera).</summary>
    public bool UseFd { get; init; }
    /// <summary>Tryb nasluchu (listen-only / silent) - nie wysyla ACK/ramek.</summary>
    public bool ListenOnly { get; init; } = true;
}

/// <summary>Stan magistrali zglaszany przez backend.</summary>
public enum BusStatus { Offline, Active, Warning, Passive, BusOff, Error }

public sealed class BusStatusEventArgs : EventArgs
{
    public BusStatus Status { get; init; }
    public string? Message { get; init; }
}

/// <summary>
/// Abstrakcja jednego kanalu CAN. Kazdy backend (slcan, gs_usb, PCAN...) implementuje to samo.
/// Rdzen aplikacji gada wylacznie przez ten interfejs - stad latwe dokladanie sprzetu przez update.
/// </summary>
public interface ICanChannel : IAsyncDisposable
{
    /// <summary>Co ten sprzet potrafi (po otwarciu).</summary>
    CanCapabilities Capabilities { get; }

    bool IsOpen { get; }

    /// <summary>Przychodzaca ramka (Rx lub echo Tx).</summary>
    event EventHandler<CanFrame>? FrameReceived;

    /// <summary>Zmiana stanu magistrali / blad.</summary>
    event EventHandler<BusStatusEventArgs>? BusStatusChanged;

    /// <summary>Otwiera i startuje kanal wg konfiguracji.</summary>
    Task OpenAsync(ChannelConfig config, CancellationToken ct = default);

    /// <summary>Wysyla ramke (jesli nie listen-only).</summary>
    Task SendAsync(CanFrame frame, CancellationToken ct = default);

    /// <summary>
    /// Zmienia predkosc / tryb BEZ zamykania urzadzenia. Uzywane przez auto-detekcje, zeby nie
    /// otwierac/zamykac USB w kolko (co wiesza tanie klony gs_usb). Zwraca false, gdy backend
    /// tego nie wspiera - wtedy auto-detekcja robi pelny reopen. Rzuca, gdy predkosc niewspierana.
    /// </summary>
    Task<bool> TryReconfigureAsync(ChannelConfig config, CancellationToken ct = default);

    /// <summary>Zamyka kanal.</summary>
    Task CloseAsync();
}
