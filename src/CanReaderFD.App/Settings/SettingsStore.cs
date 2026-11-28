using System.IO;
using System.Text.Json;

namespace CanReaderFD.App.Settings;

/// <summary>Zapis/odczyt ustawien do %AppData%\CAN-Tester\settings.json (przezywa update).</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CAN-Tester");

    public static string FilePath => Path.Combine(Dir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var s = JsonSerializer.Deserialize<AppSettings>(json, Options);
                if (s is not null) return s;
            }
        }
        catch { /* uszkodzony plik - wracamy do domyslnych */ }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options));
        }
        catch { /* brak uprawnien do zapisu - ignorujemy */ }
    }
}
