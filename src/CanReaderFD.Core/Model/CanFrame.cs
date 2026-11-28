namespace CanReaderFD.Core.Model;

/// <summary>Kierunek ramki na magistrali.</summary>
public enum CanDirection
{
    Rx = 0,
    Tx = 1,
}

/// <summary>
/// Pojedyncza ramka CAN / CAN FD. Model jest FD-ready od poczatku:
/// ramka klasyczna to po prostu podzbior (IsFd=false, max 8 bajtow, bez BRS/ESI).
/// Sprzet (backend) decyduje, ktore pola realnie wypelni.
/// </summary>
public sealed class CanFrame
{
    /// <summary>Znacznik czasu odbioru/wyslania (monotoniczny, od startu sesji).</summary>
    public TimeSpan Timestamp { get; init; }

    /// <summary>Identyfikator CAN (11-bit lub 29-bit, bez bitow RTR/IDE).</summary>
    public uint Id { get; init; }

    /// <summary>true = ramka rozszerzona (29-bit), false = standardowa (11-bit).</summary>
    public bool IsExtended { get; init; }

    /// <summary>true = ramka zdalna (Remote Request). Dane wtedy puste.</summary>
    public bool IsRemote { get; init; }

    /// <summary>true = ramka CAN FD. false = klasyczna 2.0A/B.</summary>
    public bool IsFd { get; init; }

    /// <summary>CAN FD: Bit Rate Switch (szybka faza danych). Ignorowane dla klasycznych.</summary>
    public bool BitrateSwitch { get; init; }

    /// <summary>CAN FD: Error State Indicator.</summary>
    public bool ErrorStateIndicator { get; init; }

    /// <summary>true = ramka bledu / status magistrali (nie jest zwyklym data frame).</summary>
    public bool IsErrorFrame { get; init; }

    /// <summary>Kierunek (Rx/Tx).</summary>
    public CanDirection Direction { get; init; } = CanDirection.Rx;

    /// <summary>Numer kanalu (dla wersji wielokanalowych; na razie zawsze 1).</summary>
    public int Channel { get; init; } = 1;

    /// <summary>Dane. Klasyczne: 0..8 bajtow. FD: 0..64 bajty.</summary>
    public byte[] Data { get; init; } = Array.Empty<byte>();

    /// <summary>Realna liczba bajtow danych.</summary>
    public int Length => Data.Length;

    public override string ToString()
    {
        string id = IsExtended ? Id.ToString("X8") : Id.ToString("X3");
        string type = IsErrorFrame ? "ERR" : IsRemote ? "RTR" : IsFd ? (BitrateSwitch ? "FB" : "FD") : "DT";
        string data = IsRemote ? "" : Convert.ToHexString(Data);
        return $"{Timestamp.TotalMilliseconds,10:F1}ms  {id,-8} {type} L{Length,-2} {data}";
    }
}
