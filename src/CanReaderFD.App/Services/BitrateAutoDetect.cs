using CanReaderFD.Core.Abstractions;
using CanReaderFD.Core.Model;

namespace CanReaderFD.App.Services;

public sealed record BitrateProbeResult(int Bitrate, int Frames);

/// <summary>
/// Auto-detekcja predkosci: w trybie listen-only przelatuje kandydujace predkosci,
/// na kazdej slucha chwile i liczy poprawne ramki. Wygrywa ta z najwiekszym ruchem.
/// UWAGA: dziala tylko gdy magistrala w tym czasie "gada" - na niemej szynie nic nie wykryje.
/// </summary>
public static class BitrateAutoDetect
{
    public static readonly int[] Candidates = { 1_000_000, 500_000, 250_000, 125_000, 800_000, 100_000, 50_000 };

    public static async Task<BitrateProbeResult?> DetectAsync(
        ICanBackend backend,
        string device,
        int perBitrateMs = 400,
        IProgress<int>? progress = null,
        CancellationToken ct = default)
    {
        BitrateProbeResult? best = null;
        int count = 0;
        void OnFrame(object? s, CanFrame f) => Interlocked.Increment(ref count);

        // KLUCZOWE: otwieramy urzadzenie RAZ i tylko przestawiamy predkosc w locie (TryReconfigure).
        // Otwieranie/zamykanie USB w kolko wiesza tanie klony gs_usb (candleLight).
        var ch = backend.CreateChannel();
        ch.FrameReceived += OnFrame;
        bool opened = false;
        try
        {
            foreach (var bitrate in Candidates)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(bitrate);
                Interlocked.Exchange(ref count, 0);

                var cfg = new ChannelConfig { Device = device, NominalBitrate = bitrate, ListenOnly = true };
                try
                {
                    if (!opened)
                    {
                        await ch.OpenAsync(cfg, ct).ConfigureAwait(false);
                        opened = true;
                    }
                    else if (!await ch.TryReconfigureAsync(cfg, ct).ConfigureAwait(false))
                    {
                        // backend nie wspiera zmiany w locie - pelny reopen (np. nietypowy sprzet)
                        await ch.CloseAsync().ConfigureAwait(false);
                        await ch.OpenAsync(cfg, ct).ConfigureAwait(false);
                    }

                    await Task.Delay(perBitrateMs, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (NotSupportedException) { continue; } // ta predkosc niewspierana przy tym zegarze
                catch { /* chwilowy blad - pomijamy te predkosc */ }

                int c = Volatile.Read(ref count);
                if (c > 0 && (best is null || c > best.Frames))
                    best = new BitrateProbeResult(bitrate, c);
            }
        }
        finally
        {
            ch.FrameReceived -= OnFrame;
            await ch.DisposeAsync().ConfigureAwait(false);
        }

        return best;
    }
}
