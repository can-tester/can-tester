using CanReaderFD.Core.Abstractions;
using CanReaderFD.Core.Model;

Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.WriteLine("=== CAN-Tester :: Probe gs_usb / wykrywanie sprzetu ===\n");

var registry = BackendRegistry.CreateDefault();

Console.WriteLine("Backendy:");
foreach (var b in registry.Backends)
    Console.WriteLine($"  - {b.Id,-8} available={b.IsAvailable}  ({b.DisplayName})");

Console.WriteLine("\nWykryte urzadzenia (EnumerateAll):");
var all = registry.EnumerateAll();
if (all.Count == 0) Console.WriteLine("  (brak)");
foreach (var d in all)
    Console.WriteLine($"  [{d.BackendId}] {d.DisplayName}\n        dev = {d.Device}");

var gs = registry.Find("gs_usb");
var gsDev = all.FirstOrDefault(d => d.BackendId == "gs_usb");
if (gs is null || gsDev is null)
{
    Console.WriteLine("\nBrak urzadzenia gs_usb/candleLight do testu otwarcia.");
    return;
}

int bitrate = args.Length > 0 && int.TryParse(args[0], out var br) ? br : 500_000;
int stress = args.Length > 1 && int.TryParse(args[1], out var sc) ? sc : 0;

// Odtworzenie scenariusza auto-detekcji NOWA metoda: otworz raz, przestawiaj predkosc w locie.
if (stress > 0)
{
    Console.WriteLine("\nStres (lagodny, jak nowa auto-detekcja): otworz RAZ + zmiana predkosci w locie...");
    int[] probe = { 1_000_000, 500_000, 250_000, 125_000, 800_000, 100_000, 50_000 };
    var c = gs.CreateChannel();
    try
    {
        await c.OpenAsync(new ChannelConfig { Device = gsDev.Device, NominalBitrate = probe[0], ListenOnly = true });
        Console.WriteLine($"  open OK ({probe[0]})");
        for (int i = 1; i < probe.Length; i++)
        {
            bool r = await c.TryReconfigureAsync(new ChannelConfig { Device = gsDev.Device, NominalBitrate = probe[i], ListenOnly = true });
            await Task.Delay(300);
            Console.WriteLine($"  reconfig {probe[i]}: {(r ? "OK" : "nieobslugiwane")}");
        }
    }
    catch (Exception ex) { Console.WriteLine($"  blad w stresie: {ex.GetType().Name}: {ex.Message}"); }
    finally { await c.DisposeAsync(); }
    Console.WriteLine("Koniec stresu. Teraz OSOBNE otwarcie (jak klikniecie Polacz po auto-detekcji)...");
}

Console.WriteLine($"\nOtwieram gs_usb @ {bitrate} bit/s (listen-only)...");

var ch = gs.CreateChannel();
int count = 0;
ch.BusStatusChanged += (_, e) => Console.WriteLine($"  [bus] {e.Status}  {e.Message}");
ch.FrameReceived += (_, f) =>
{
    int n = System.Threading.Interlocked.Increment(ref count);
    if (n <= 30)
    {
        string id = f.IsExtended ? f.Id.ToString("X8") : f.Id.ToString("X3");
        string dir = f.Direction == CanDirection.Tx ? "TX" : "RX";
        Console.WriteLine($"  {f.Timestamp.TotalMilliseconds,9:F1}ms {dir} {id,-8} [{f.Length}] {Convert.ToHexString(f.Data)}");
    }
};

try
{
    await ch.OpenAsync(new ChannelConfig
    {
        Device = gsDev.Device,
        NominalBitrate = bitrate,
        ListenOnly = true,
    });
    Console.WriteLine("  OTWARTE. Nasluch 6 s (podaj ruch na magistrali, zeby zobaczyc ramki)...\n");
    await Task.Delay(6000);
}
catch (Exception ex)
{
    Console.WriteLine($"\n  BLAD otwarcia: {ex.GetType().Name}: {ex.Message}");
}
finally
{
    await ch.CloseAsync();
}

Console.WriteLine($"\nOdebrano ramek: {count}");
Console.WriteLine("Koniec.");
