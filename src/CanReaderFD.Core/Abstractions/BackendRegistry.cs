using CanReaderFD.Core.Backends.GsUsb;
using CanReaderFD.Core.Backends.Slcan;
using CanReaderFD.Core.Backends.Virtual;

namespace CanReaderFD.Core.Abstractions;

/// <summary>
/// Rejestr dostepnych backendow. Tu w jednym miejscu wpisujemy obslugiwany sprzet.
/// Kolejne (gs_usb, PCAN...) dokladamy przez update - jedna linijka Register(...).
/// </summary>
public sealed class BackendRegistry
{
    private readonly List<ICanBackend> _backends = new();

    public IReadOnlyList<ICanBackend> Backends => _backends;

    /// <summary>Tworzy rejestr z backendami wbudowanymi w ta wersje.</summary>
    public static BackendRegistry CreateDefault()
    {
        var r = new BackendRegistry();
        r.Register(new GsUsbBackend());      // candleLight / gs_usb (CANable i klony) - natywny USB
        r.Register(new SlcanBackend());      // CANable z firmware slcan - wirtualny port COM
        r.Register(new VirtualBackend());    // generator ramek - do testow bez sprzetu
        // TODO (update): r.Register(new PcanBackend());     // PEAK + klony (PCAN-Basic), FD
        // TODO (update): r.Register(new UsbCanABackend());   // tanie dongle CH340 "USB-CAN-A"
        return r;
    }

    public void Register(ICanBackend backend) => _backends.Add(backend);

    public ICanBackend? Find(string id) =>
        _backends.FirstOrDefault(b => string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Wszystkie wykryte urzadzenia ze wszystkich dostepnych backendow.</summary>
    public IReadOnlyList<CanDeviceInfo> EnumerateAll()
    {
        var list = new List<CanDeviceInfo>();
        foreach (var b in _backends.Where(b => b.IsAvailable))
        {
            try { list.AddRange(b.Enumerate()); }
            catch { /* backend moze rzucic, gdy sterownik zniknie - ignorujemy */ }
        }
        return list;
    }
}
