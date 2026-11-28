using CanReaderFD.Core.Abstractions;

namespace CanReaderFD.Core.Backends.Pcan;

/// <summary>
/// Backend PEAK (PCAN-USB / Pro / FD i klony przez PCANBasic.dll). Sterownik OEM sam
/// zglasza podlaczone kanaly - my tylko pytamy o liste i podpinamy sie do wybranego.
/// Wersje wielokanalowe (np. Pro FD) zglaszaja kazdy kanal osobno (kanal 1, kanal 2).
/// </summary>
public sealed class PcanBackend : ICanBackend
{
    private static readonly bool _available = PcanBasic.IsDllPresent();

    public string Id => "pcan";
    public string DisplayName => "PEAK PCAN (PCANBasic)";
    public bool IsAvailable => _available;

    public IReadOnlyList<CanDeviceInfo> Enumerate()
    {
        var list = new List<CanDeviceInfo>();
        if (!_available) return list;

        foreach (var (handle, name, condition, fd) in PcanBasic.ListAttached())
        {
            string suffix = condition == PcanBasic.CHANNEL_OCCUPIED ? " (zajety)" : "";
            list.Add(new CanDeviceInfo
            {
                BackendId = Id,
                Device = $"PCAN:{handle}",   // uchwyt kanalu - parsowany w PcanChannel
                DisplayName = name + (fd ? " · FD" : "") + suffix,
                SupportsFd = fd,
            });
        }
        return list;
    }

    public ICanChannel CreateChannel() => new PcanChannel();
}
