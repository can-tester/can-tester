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
bool full = args.Length > 1 && args[1] == "flow";

string dev = gsDev.Device;

// Odwzorowanie PELNEGO przeplywu aplikacji (nowa logika):
//   A) auto-detekcja: otworz RAZ, przestawiaj predkosc w locie, zatrzymaj na pierwszym trafieniu;
//   B) "Polacz": przejmij ten sam otwarty kanal (reconfig w locie) - BEZ drugiego otwarcia USB;
//   C) rozlacz (dispose);
//   D) ponowne "Polacz": swieze otwarcie (test rozlacz/polacz).
if (full)
{
    int[] probe = { bitrate, 500_000, 250_000, 125_000, 1_000_000, 800_000 };
    var seen = new HashSet<int>();
    var order = probe.Where(seen.Add).ToArray();

    Console.WriteLine("\n[A] Auto-detekcja: otworz RAZ + zmiana predkosci w locie (stop na trafieniu)...");
    var ch = gs.CreateChannel();
    int cnt = 0;
    ch.FrameReceived += (_, _) => Interlocked.Increment(ref cnt);
    int detected = 0;
    bool opened = false;
    try
    {
        foreach (var b in order)
        {
            Interlocked.Exchange(ref cnt, 0);
            var cfg = new ChannelConfig { Device = dev, NominalBitrate = b, ListenOnly = true };
            try
            {
                if (!opened) { await ch.OpenAsync(cfg); opened = true; Console.WriteLine($"  open OK ({b})"); }
                else { bool r = await ch.TryReconfigureAsync(cfg); Console.WriteLine($"  reconfig {b}: {(r ? "OK" : "nieobslugiwane")}"); }
                await Task.Delay(300);
            }
            catch (Exception ex) { Console.WriteLine($"  [{b}] blad: {ex.GetType().Name}: {ex.Message}"); continue; }

            int c = Volatile.Read(ref cnt);
            Console.WriteLine($"       ramek w oknie: {c}");
            if (c >= 5) { detected = b; Console.WriteLine($"  -> trafienie {b} ({c} ramek), konczymy skan."); break; }
            if (detected == 0 && c > 0) detected = b;
        }

        if (detected == 0) detected = bitrate;

        Console.WriteLine($"\n[B] \"Polacz\": przejmuje ten sam otwarty kanal @ {detected} (reconfig w locie, bez 2. otwarcia)...");
        bool used = await ch.TryReconfigureAsync(new ChannelConfig { Device = dev, NominalBitrate = detected, ListenOnly = true });
        Console.WriteLine($"  reconfig docelowy: {(used ? "OK" : "nieobslugiwane")}");
        Interlocked.Exchange(ref cnt, 0);
        await Task.Delay(3000);
        Console.WriteLine($"  ramek po przejeciu (3 s): {Volatile.Read(ref cnt)}");
    }
    catch (Exception ex) { Console.WriteLine($"  BLAD w przeplywie: {ex.GetType().Name}: {ex.Message}"); }
    finally { await ch.DisposeAsync(); }

    Console.WriteLine("\n[C] Rozlaczono (dispose).");
    Console.WriteLine($"\n[D] Ponowne \"Polacz\" @ {detected}: swieze otwarcie (test rozlacz/polacz)...");
    var ch2 = gs.CreateChannel();
    int cnt2 = 0;
    ch2.FrameReceived += (_, _) => Interlocked.Increment(ref cnt2);
    try
    {
        await ch2.OpenAsync(new ChannelConfig { Device = dev, NominalBitrate = detected, ListenOnly = true });
        Console.WriteLine("  open OK. Nasluch 2 s...");
        await Task.Delay(2000);
        Console.WriteLine($"  ramek: {Volatile.Read(ref cnt2)}");
    }
    catch (Exception ex) { Console.WriteLine($"  BLAD otwarcia: {ex.GetType().Name}: {ex.Message}"); }
    finally { await ch2.DisposeAsync(); }

    Console.WriteLine("\nKoniec testu przeplywu.");
    return;
}

// Prosty test: jedno otwarcie i nasluch.
Console.WriteLine($"\nOtwieram gs_usb @ {bitrate} bit/s (listen-only)...");
var single = gs.CreateChannel();
int count = 0;
single.BusStatusChanged += (_, e) => Console.WriteLine($"  [bus] {e.Status}  {e.Message}");
single.FrameReceived += (_, f) =>
{
    int n = Interlocked.Increment(ref count);
    if (n <= 30)
    {
        string id = f.IsExtended ? f.Id.ToString("X8") : f.Id.ToString("X3");
        string dir = f.Direction == CanDirection.Tx ? "TX" : "RX";
        Console.WriteLine($"  {f.Timestamp.TotalMilliseconds,9:F1}ms {dir} {id,-8} [{f.Length}] {Convert.ToHexString(f.Data)}");
    }
};
try
{
    await single.OpenAsync(new ChannelConfig { Device = dev, NominalBitrate = bitrate, ListenOnly = true });
    Console.WriteLine("  OTWARTE. Nasluch 6 s...\n");
    await Task.Delay(6000);
}
catch (Exception ex) { Console.WriteLine($"\n  BLAD otwarcia: {ex.GetType().Name}: {ex.Message}"); }
finally { await single.CloseAsync(); }

Console.WriteLine($"\nOdebrano ramek: {count}");
Console.WriteLine("Koniec.");
