namespace CanReaderFD.Core.Io;

/// <summary>Metadane zapisu trace - trafiaja do naglowka pliku .trc (komentarze, nie psuja formatu).</summary>
public sealed class TraceMeta
{
    public string ProgramName { get; init; } = "CAN_Tester_tomoff";
    /// <summary>Czytelna nazwa urzadzenia/polaczenia (np. "PCAN-USB Pro FD — kanał 1").</summary>
    public string DeviceName { get; init; } = "";
    /// <summary>Predkosc nominalna w bit/s, z jaka czytano magistrale.</summary>
    public int NominalBitrate { get; init; }
    /// <summary>Predkosc danych FD (bit/s), gdy FD.</summary>
    public int DataBitrate { get; init; }
    public bool Fd { get; init; }
    public bool ListenOnly { get; init; }
    /// <summary>Opis pomiaru wpisany przez uzytkownika (moze byc wieloliniowy).</summary>
    public string? Description { get; init; }
}
