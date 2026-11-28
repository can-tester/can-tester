using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CanReaderFD.App.Settings;

/// <summary>
/// Dane logowania FTP do wysylki nagran. Trzymane LOKALNIE i zaszyfrowane DPAPI (CurrentUser) -
/// tylko na tym koncie Windows da sie je odczytac. Haslo nigdy nie trafia do settings.json ani do repo.
/// </summary>
public sealed class FtpSettings
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 21;
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    /// <summary>Katalog na serwerze, do ktorego wrzucamy pliki (np. "/users_frame").</summary>
    public string RemoteDir { get; set; } = "/";
    /// <summary>Krotka etykieta uzytkownika - podkatalog, zeby pliki roznych osob sie nie mieszaly.</summary>
    public string Nick { get; set; } = "";
    public bool Passive { get; set; } = true;
    /// <summary>FTPS (jawny TLS) jesli serwer wymaga.</summary>
    public bool UseTls { get; set; }

    public bool IsComplete => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(User);
}

/// <summary>Zapis/odczyt FtpSettings do %AppData%\CAN-Tester\ftp.dat (zaszyfrowane DPAPI).</summary>
public static class FtpSettingsStore
{
    private static string FilePath => Path.Combine(SettingsStore.Dir, "ftp.dat");

    public static FtpSettings? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            byte[] enc = File.ReadAllBytes(FilePath);
            byte[] raw = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<FtpSettings>(Encoding.UTF8.GetString(raw));
        }
        catch { return null; }
    }

    public static void Save(FtpSettings s)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.Dir);
            byte[] raw = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(s));
            byte[] enc = ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(FilePath, enc);
        }
        catch { /* brak uprawnien - ignorujemy */ }
    }
}
