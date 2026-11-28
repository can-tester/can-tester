using System.IO.Ports;
using CanReaderFD.Core.Abstractions;

namespace CanReaderFD.Core.Backends.Slcan;

/// <summary>
/// Backend slcan (LAWICEL ASCII po wirtualnym porcie COM).
/// Obsluguje CANable Pro V1.0 (STM32F072 + ADM3053) z firmware slcan - klasyczny CAN.
/// Parser rozumie tez ramki FD (d/D/b/B), wiec gdy podlaczysz adapter slcan-FD, zadziala.
/// </summary>
public sealed class SlcanBackend : ICanBackend
{
    public string Id => "slcan";
    public string DisplayName => "slcan (CANable / COM)";
    public bool IsAvailable => true;

    public IReadOnlyList<CanDeviceInfo> Enumerate()
    {
        var list = new List<CanDeviceInfo>();
        foreach (var port in SerialPort.GetPortNames().Distinct().OrderBy(p => p))
        {
            list.Add(new CanDeviceInfo
            {
                BackendId = Id,
                Device = port,
                DisplayName = $"{port} (slcan)",
            });
        }
        return list;
    }

    public ICanChannel CreateChannel() => new SlcanChannel();
}
