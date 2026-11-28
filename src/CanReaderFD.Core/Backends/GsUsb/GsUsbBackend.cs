using CanReaderFD.Core.Abstractions;

namespace CanReaderFD.Core.Backends.GsUsb;

/// <summary>
/// Backend gs_usb / candleLight - natywny USB (WinUSB), bez portu COM.
/// Obejmuje CANable, CANable Pro, MKS, DSD TECH, Innomaker i inne klony na firmware candleLight
/// (wspolny GUID interfejsu). Klasyczny CAN 2.0A/B; FD dolozymy, gdy pojawi sie sprzet FD.
/// </summary>
public sealed class GsUsbBackend : ICanBackend
{
    public string Id => "gs_usb";
    public string DisplayName => "candleLight / gs_usb (CANable i klony)";

    // WinUSB jest zawsze obecny w Windows 10/11.
    public bool IsAvailable => OperatingSystem.IsWindows();

    public IReadOnlyList<CanDeviceInfo> Enumerate()
    {
        var list = new List<CanDeviceInfo>();
        foreach (var dev in WinUsbDevice.Enumerate(WinUsbDevice.CandleLightInterfaceGuid))
        {
            list.Add(new CanDeviceInfo
            {
                BackendId = Id,
                Device = dev.DevicePath, // pelna sciezka interfejsu = unikalny identyfikator
                DisplayName = GsUsbProtocol.DescribeDevice(dev.Vid, dev.Pid),
            });
            dev.Dispose();
        }
        return list;
    }

    public ICanChannel CreateChannel() => new GsUsbChannel();
}
