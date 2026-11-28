namespace CanReaderFD.Core.Abstractions;

/// <summary>Opis wykrytego urzadzenia danego backendu.</summary>
public sealed class CanDeviceInfo
{
    /// <summary>Id backendu, ktory to wykryl (np. "slcan").</summary>
    public string BackendId { get; init; } = "";
    /// <summary>Identyfikator urzadzenia przekazywany do ChannelConfig.Device.</summary>
    public string Device { get; init; } = "";
    /// <summary>Nazwa czytelna dla czlowieka.</summary>
    public string DisplayName { get; init; } = "";
    /// <summary>Czy urzadzenie wspiera CAN FD (pokazuje w kreatorze dodatkowe skale predkosci danych).</summary>
    public bool SupportsFd { get; init; }
}

/// <summary>
/// Backend = jedna rodzina sprzetu / protokolu. Rejestrowany w <see cref="BackendRegistry"/>.
/// Dokladanie nowego sprzetu przez update = dorzucenie nowej implementacji tego interfejsu.
/// </summary>
public interface ICanBackend
{
    /// <summary>Stabilny identyfikator (np. "slcan", "gs_usb", "pcan", "virtual").</summary>
    string Id { get; }

    /// <summary>Nazwa dla UI.</summary>
    string DisplayName { get; }

    /// <summary>Czy backend da sie w ogole zaladowac w tym srodowisku (sterowniki/DLL obecne).</summary>
    bool IsAvailable { get; }

    /// <summary>Wykrywa podlaczone urzadzenia tego backendu.</summary>
    IReadOnlyList<CanDeviceInfo> Enumerate();

    /// <summary>Tworzy (jeszcze nieotwarty) kanal.</summary>
    ICanChannel CreateChannel();
}
