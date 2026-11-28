using System.Windows;
using CanReaderFD.App.Settings;
using Velopack;
using Velopack.Sources;

namespace CanReaderFD.App.Services;

/// <summary>
/// Sprawdzanie i instalacja aktualizacji przez Velopack. Feed = GitHub Releases
/// (adres repo w AppSettings.UpdateUrl). Dziala tylko w wersji zainstalowanej.
/// </summary>
public static class UpdateService
{
    /// <summary>Czy feed jest sensownie ustawiony (nie placeholder).</summary>
    public static bool IsConfigured(AppSettings s) =>
        !string.IsNullOrWhiteSpace(s.UpdateUrl) &&
        s.UpdateUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
        !s.UpdateUrl.Contains("TOMOFF", StringComparison.OrdinalIgnoreCase); // placeholder do podmiany

    private static UpdateManager? Build(AppSettings s)
    {
        if (!IsConfigured(s)) return null;
        try { return new UpdateManager(new GithubSource(s.UpdateUrl, null, false)); }
        catch { return null; }
    }

    /// <summary>
    /// Sprawdza aktualizacje i (po potwierdzeniu) instaluje z restartem.
    /// silent=true: przy starcie - nic nie pokazuj, gdy brak aktualizacji lub tryb deweloperski.
    /// </summary>
    public static async Task CheckAsync(AppSettings s, Window owner, bool silent)
    {
        var mgr = Build(s);
        if (mgr is null)
        {
            if (!silent) Info(owner, "Feed aktualizacji nie jest ustawiony.\nUstaw adres repo GitHub w generatorze wydań.");
            return;
        }

        if (!mgr.IsInstalled)
        {
            if (!silent) Info(owner, "Aktualizacje działają tylko w zainstalowanej wersji (nie w trybie deweloperskim).");
            return;
        }

        UpdateInfo? info;
        try
        {
            info = await mgr.CheckForUpdatesAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            if (!silent) Warn(owner, "Nie udało się sprawdzić aktualizacji:\n" + ex.Message);
            return;
        }

        if (info is null)
        {
            if (!silent) Info(owner, $"Masz najnowszą wersję ({mgr.CurrentVersion}).");
            return;
        }

        var ask = MessageBox.Show(owner,
            $"Dostępna aktualizacja {info.TargetFullRelease.Version} (masz {mgr.CurrentVersion}).\nPobrać i zainstalować teraz?",
            App.ProductName, MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes) return;

        try
        {
            await mgr.DownloadUpdatesAsync(info).ConfigureAwait(true);
            mgr.ApplyUpdatesAndRestart(info);
        }
        catch (Exception ex)
        {
            Warn(owner, "Aktualizacja nie powiodła się:\n" + ex.Message);
        }
    }

    private static void Info(Window o, string m) =>
        MessageBox.Show(o, m, App.ProductName, MessageBoxButton.OK, MessageBoxImage.Information);

    private static void Warn(Window o, string m) =>
        MessageBox.Show(o, m, App.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
}
