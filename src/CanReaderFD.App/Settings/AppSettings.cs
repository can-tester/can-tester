namespace CanReaderFD.App.Settings;

/// <summary>Zapamietywane ustawienia uzytkownika (JSON w %AppData%\CAN-Tester).</summary>
public sealed class AppSettings
{
    public string BackendId { get; set; } = "slcan";
    public string Device { get; set; } = "";
    public int NominalBitrate { get; set; } = 500_000;
    public int DataBitrate { get; set; } = 2_000_000;
    public bool UseFd { get; set; }
    public bool ListenOnly { get; set; } = true;
    /// <summary>Po starcie od razu laczy z ostatnim ustawieniem (pomija reczne klikanie).</summary>
    public bool AutoConnect { get; set; }
    public string Language { get; set; } = "pl";

    // Pamiec ukladu okna.
    public double WindowWidth { get; set; } = 1100;
    public double WindowHeight { get; set; } = 720;
}
