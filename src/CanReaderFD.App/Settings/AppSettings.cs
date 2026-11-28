namespace CanReaderFD.App.Settings;

/// <summary>Zapamietywane ustawienia uzytkownika (JSON w %AppData%\CAN-Tester).</summary>
public sealed class AppSettings
{
    public string BackendId { get; set; } = "gs_usb";
    public string Device { get; set; } = "";
    public int NominalBitrate { get; set; } = 500_000;
    public int DataBitrate { get; set; } = 2_000_000;
    public bool UseFd { get; set; }
    /// <summary>
    /// Listen-only = cichy nasluch bez ACK. Domyslnie FALSE (tryb normalny z ACK, jak PCAN-View):
    /// na benchu z jednym aktywnym ECU brak ACK powoduje, ze nadajnik retransmituje ta sama ramke
    /// w nieskonczonosc i zasłania reszte ruchu. Listen-only wlaczaj swiadomie, gdy na szynie sa
    /// inne wezly, ktore ACK-uja (podsluch zywej magistrali bez wplywu na nia).
    /// </summary>
    public bool ListenOnly { get; set; } = false;
    /// <summary>Po starcie od razu laczy z ostatnim ustawieniem (pomija reczne klikanie).</summary>
    public bool AutoConnect { get; set; }
    public string Language { get; set; } = "pl";

    /// <summary>
    /// Feed aktualizacji = adres repo GitHub (np. https://github.com/uzytkownik/can-tester).
    /// Pusty = sprawdzanie aktualizacji wylaczone. Ustawiane tez przez generator wydan.
    /// </summary>
    public string UpdateUrl { get; set; } = "https://github.com/can-tester/can-tester";

    /// <summary>Sprawdzaj aktualizacje przy starcie (po cichu, w tle).</summary>
    public bool CheckUpdatesOnStartup { get; set; } = true;

    /// <summary>Ostatni katalog zapisu nagran (pamietany w oknie zapisu).</summary>
    public string LastSaveDir { get; set; } = "";

    // Pamiec ukladu okna.
    public double WindowWidth { get; set; } = 1100;
    public double WindowHeight { get; set; } = 720;
}
