using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CanReaderFD.App.Services;

/// <summary>
/// Wysyla plik do repozytorium GitHub (katalog backupu) przez GitHub CLI „gh”.
/// gh trzyma token uzytkownika bezpiecznie - NIE przechowujemy zadnych sekretow w aplikacji.
/// Dziala tam, gdzie zainstalowano i zalogowano gh (gh auth login).
/// </summary>
public static class RepoUploader
{
    /// <summary>Zapisuje <paramref name="localPath"/> do repo w <paramref name="subdir"/>/. Zwraca URL pliku w repo.</summary>
    public static async Task<string> UploadAsync(string repoUrl, string localPath, string subdir, string? description)
    {
        var (owner, repo) = ParseRepo(repoUrl);
        if (owner is null || repo is null)
            throw new InvalidOperationException("Nie udało się odczytać adresu repozytorium z ustawień.");

        string gh = FindGh() ?? throw new InvalidOperationException("Nie znaleziono GitHub CLI „gh”.");

        string name = Path.GetFileName(localPath);
        string destPath = $"{subdir}/{name}";
        byte[] bytes = await File.ReadAllBytesAsync(localPath).ConfigureAwait(false);
        string b64 = Convert.ToBase64String(bytes);

        string msg = "users_frame: " + name;
        if (!string.IsNullOrWhiteSpace(description))
            msg += " — " + description.Replace("\r", " ").Replace("\n", " ").Trim();
        if (msg.Length > 180) msg = msg[..180];

        // Cialo zapytania przez plik (plik moze miec kilka MB -> nie da sie w argumentach).
        var body = new { message = msg, content = b64 };
        string tmp = Path.Combine(Path.GetTempPath(), "cantester_upload_" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(body)).ConfigureAwait(false);

        try
        {
            var (code, stdout, stderr) = await RunAsync(gh,
                new[] { "api", "-X", "PUT", $"repos/{owner}/{repo}/contents/{destPath}", "--input", tmp }).ConfigureAwait(false);

            if (code != 0)
            {
                string why = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                if (why.Contains("\"sha\"", StringComparison.OrdinalIgnoreCase) || why.Contains("already exists", StringComparison.OrdinalIgnoreCase))
                    why = "plik o tej nazwie już jest w repo (zmień nazwę).";
                throw new InvalidOperationException(why.Trim());
            }

            // Sprobuj wyciagnac html_url z odpowiedzi; jak sie nie uda - zbuduj typowy adres.
            try
            {
                using var doc = JsonDocument.Parse(stdout);
                if (doc.RootElement.TryGetProperty("content", out var c) &&
                    c.TryGetProperty("html_url", out var h) && h.GetString() is { } hs)
                    return hs;
            }
            catch { }
            return $"https://github.com/{owner}/{repo}/blob/main/{destPath}";
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }

    private static (string? owner, string? repo) ParseRepo(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return (null, null);
        // https://github.com/owner/repo(.git)
        var s = url.Trim().TrimEnd('/');
        int gh = s.IndexOf("github.com/", StringComparison.OrdinalIgnoreCase);
        if (gh < 0) return (null, null);
        var rest = s[(gh + "github.com/".Length)..];
        var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return (null, null);
        string owner = parts[0];
        string repo = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^4] : parts[1];
        return (owner, repo);
    }

    private static string? FindGh()
    {
        foreach (var p in new[]
        {
            "gh.exe",
            @"C:\Program Files\GitHub CLI\gh.exe",
            @"C:\Program Files (x86)\GitHub CLI\gh.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\GitHub CLI\gh.exe"),
        })
        {
            if (p == "gh.exe") { if (OnPath("gh.exe")) return "gh.exe"; }
            else if (File.Exists(p)) return p;
        }
        return null;
    }

    private static bool OnPath(string exe)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator))
        {
            try { if (File.Exists(Path.Combine(dir.Trim(), exe))) return true; } catch { }
        }
        return false;
    }

    private static async Task<(int code, string stdout, string stderr)> RunAsync(string exe, string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = new Process { StartInfo = psi };
        proc.Start();
        string outT = await proc.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        string errT = await proc.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await proc.WaitForExitAsync().ConfigureAwait(false);
        return (proc.ExitCode, outT, errT);
    }
}
