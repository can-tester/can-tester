using CanReaderFD.Core.Abstractions;
using CanReaderFD.Core.Model;

namespace CanReaderFD.App.Services;

/// <summary>
/// Wynik auto-detekcji. Jesli <see cref="Channel"/> != null, to KANAL JUZ OTWARTY na wykrytej
/// predkosci (listen-only) - wolajacy ma go przejac i NIE otwierac urzadzenia drugi raz
/// (drugie otwarcie wiesza tanie klony gs_usb). Gdy null - nalezy otworzyc normalnie.
/// </summary>
public sealed record BitrateProbeResult(int Bitrate, int Frames, ICanChannel? Channel);

/// <summary>
/// Auto-detekcja predkosci w trybie listen-only: po kolei ustawia kandydujace predkosci
/// (bez zamykania USB - w locie) i liczy poprawne ramki. Zatrzymuje sie na pierwszym pewnym
/// trafieniu, zeby nie meczyc firmware klona kolejnymi zmianami trybu. Na zywej magistrali
/// o typowej predkosci oddaje otwarty kanal bez ani jednego zbednego przelaczenia.
/// UWAGA: na niemej magistrali nic nie wykryje (nie ma czego liczyc).
/// </summary>
public static class BitrateAutoDetect
{
    // Kolejnosc od najczestszych (auto/EV: 500k C-CAN, 250k, 125k komfort), potem rzadsze
    // (Fiat B-CAN 50k, Mercedes CAN-B 83.333k). Krotsza lista = mniej zmian trybu = mniejsze
    // ryzyko zawieszenia taniego klona, dlatego egzotyczne predkosci sa na koncu.
    public static readonly int[] Candidates = { 500_000, 250_000, 125_000, 1_000_000, 800_000, 50_000, 83_333 };

    // Tyle poprawnych ramek w oknie uznajemy za pewne trafienie i konczymy skan.
    private const int StrongHit = 5;

    public static async Task<BitrateProbeResult?> DetectAsync(
        ICanBackend backend,
        string device,
        int perBitrateMs = 300,
        int? preferredFirst = null,
        IProgress<int>? progress = null,
        CancellationToken ct = default)
    {
        // Najpierw sprobuj ostatnio uzywana predkosc - jak szyna ta sama, trafiamy od razu (0 zmian).
        var order = new List<int>();
        if (preferredFirst is int pf && Array.IndexOf(Candidates, pf) >= 0) order.Add(pf);
        foreach (var c in Candidates) if (!order.Contains(c)) order.Add(c);

        int count = 0;
        void OnFrame(object? s, CanFrame f) => Interlocked.Increment(ref count);

        // KLUCZOWE: otwieramy urzadzenie RAZ i tylko przestawiamy predkosc w locie (TryReconfigure).
        // Otwieranie/zamykanie USB w kolko wiesza tanie klony gs_usb (candleLight).
        var ch = backend.CreateChannel();
        ch.FrameReceived += OnFrame;
        bool opened = false;
        bool strong = false;
        int lastBitrate = 0;
        int bestBitrate = 0, bestFrames = 0;
        try
        {
            foreach (var bitrate in order)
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
                    lastBitrate = bitrate;

                    await Task.Delay(perBitrateMs, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (NotSupportedException) { continue; } // ta predkosc niewspierana przy tym zegarze
                catch { /* chwilowy blad - pomijamy te predkosc */ }

                int c = Volatile.Read(ref count);
                if (c > bestFrames) { bestFrames = c; bestBitrate = bitrate; }
                if (c >= StrongHit) { strong = true; break; } // pewne trafienie - konczymy, nie meczymy klona
            }
        }
        finally
        {
            ch.FrameReceived -= OnFrame;
            // Jesli pewne trafienie i kanal stoi juz na tej predkosci - ODDAJEMY otwarty kanal.
            // W innym razie zamykamy (polaczenie zrobi swieze, lagodne otwarcie).
            if (!(strong && opened && lastBitrate == bestBitrate && bestFrames > 0))
            {
                await ch.DisposeAsync().ConfigureAwait(false);
                ch = null;
            }
        }

        if (bestFrames <= 0)
        {
            if (ch is not null) await ch.DisposeAsync().ConfigureAwait(false);
            return null;
        }

        return new BitrateProbeResult(bestBitrate, bestFrames, ch);
    }
}
