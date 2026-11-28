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

        foreach (var bitrate in Candidates)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(bitrate);

            int count = 0;
            var ch = backend.CreateChannel();
            void OnFrame(object? s, CanFrame f) => Interlocked.Increment(ref count);
            ch.FrameReceived += OnFrame;
            try
            {
                await ch.OpenAsync(new ChannelConfig
                {
                    Device = device,
                    NominalBitrate = bitrate,
                    ListenOnly = true,
                }, ct).ConfigureAwait(false);

                await Task.Delay(perBitrateMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch { /* ta predkosc nieobslugiwana / blad otwarcia - pomijamy */ }
            finally
            {
                ch.FrameReceived -= OnFrame;
                await ch.DisposeAsync().ConfigureAwait(false);
            }

            if (count > 0 && (best is null || count > best.Frames))
                best = new BitrateProbeResult(bitrate, count);
        }

        return best;
    }
}
