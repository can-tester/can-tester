using System.IO;
using CanReaderFD.App.Settings;
using FluentFTP;

namespace CanReaderFD.App.Services;

/// <summary>Wysyla plik na serwer FTP wg <see cref="FtpSettings"/> (FluentFTP).</summary>
public static class FtpUploader
{
    /// <summary>Wrzuca <paramref name="localPath"/> do RemoteDir[/Nick]/. Zwraca sciezke zdalna. Rzuca przy bledzie.</summary>
    public static async Task<string> UploadAsync(FtpSettings s, string localPath, CancellationToken ct = default)
    {
        string remoteDir = CombineRemote(s.RemoteDir, s.Nick);
        string remotePath = CombineRemote(remoteDir, Path.GetFileName(localPath));

        var client = new AsyncFtpClient(s.Host, s.User, s.Password, s.Port <= 0 ? 21 : s.Port);
        client.Config.DataConnectionType = s.Passive ? FtpDataConnectionType.AutoPassive : FtpDataConnectionType.AutoActive;
        if (s.UseTls)
        {
            client.Config.EncryptionMode = FtpEncryptionMode.Explicit;
            client.Config.ValidateAnyCertificate = true; // serwery hobbystyczne czesto maja self-signed
        }

        try
        {
            await client.Connect(ct).ConfigureAwait(false);
            var status = await client.UploadFile(localPath, remotePath, FtpRemoteExists.Overwrite,
                createRemoteDir: true, token: ct).ConfigureAwait(false);
            if (status == FtpStatus.Failed)
                throw new InvalidOperationException("Serwer FTP odrzucił wysyłkę pliku.");
            return remotePath;
        }
        finally
        {
            try { await client.Disconnect(ct).ConfigureAwait(false); } catch { }
            client.Dispose();
        }
    }

    private static string CombineRemote(string a, string? b)
    {
        a = (a ?? "").Replace('\\', '/').TrimEnd('/');
        if (string.IsNullOrEmpty(a)) a = "";
        b = (b ?? "").Replace('\\', '/').Trim('/');
        if (string.IsNullOrEmpty(b)) return string.IsNullOrEmpty(a) ? "/" : a;
        return (string.IsNullOrEmpty(a) ? "" : a) + "/" + b;
    }
}
