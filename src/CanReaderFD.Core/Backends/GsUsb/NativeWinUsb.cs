using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CanReaderFD.Core.Backends.GsUsb;

/// <summary>
/// Cienka warstwa dostepu do urzadzenia przez WinUSB - sam P/Invoke (SetupAPI + winusb.dll).
/// Bez libusb, bez Zadiga: candleLight sam binduje WinUSB (MS OS descriptors), wiec wystarczy
/// znalezc sciezke interfejsu po GUID i otworzyc ja CreateFile + WinUsb_Initialize.
/// </summary>
internal sealed class WinUsbDevice : IDisposable
{
    // GUID interfejsu zaszyty w firmware candleLight - wspolny dla CANable, MKS, DSD TECH, Innomaker...
    public static readonly Guid CandleLightInterfaceGuid = new("c15b4308-04d3-11e6-b3ea-6057189e6443");

    private SafeFileHandle? _file;
    private IntPtr _winUsb = IntPtr.Zero;
    private bool _readTimeoutSet;

    public string DevicePath { get; }
    public ushort Vid { get; }
    public ushort Pid { get; }
    public byte InterfaceNumber { get; private set; }
    public byte BulkInPipe { get; private set; }
    public byte BulkOutPipe { get; private set; }

    private WinUsbDevice(string path, ushort vid, ushort pid)
    {
        DevicePath = path;
        Vid = vid;
        Pid = pid;
    }

    /// <summary>Wyszukuje wszystkie obecne urzadzenia o danym GUID interfejsu.</summary>
    public static List<WinUsbDevice> Enumerate(Guid interfaceGuid)
    {
        var result = new List<WinUsbDevice>();
        IntPtr hDev = SetupDiGetClassDevs(ref interfaceGuid, IntPtr.Zero, IntPtr.Zero,
            DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (hDev == INVALID_HANDLE_VALUE) return result;

        try
        {
            var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInterfaces(hDev, IntPtr.Zero, ref interfaceGuid, i, ref ifData); i++)
            {
                string? path = GetDevicePath(hDev, ref ifData);
                if (path is null) continue;
                (ushort vid, ushort pid) = ParseVidPid(path);
                result.Add(new WinUsbDevice(path, vid, pid));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(hDev);
        }
        return result;
    }

    private static string? GetDevicePath(IntPtr hDev, ref SP_DEVICE_INTERFACE_DATA ifData)
    {
        SetupDiGetDeviceInterfaceDetail(hDev, ref ifData, IntPtr.Zero, 0, out uint required, IntPtr.Zero);
        if (required == 0) return null;

        IntPtr detail = Marshal.AllocHGlobal((int)required);
        try
        {
            // cbSize pola naglowka: 8 na x64, 6 na x86 (DWORD + WCHAR z wyrownaniem).
            Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
            if (!SetupDiGetDeviceInterfaceDetail(hDev, ref ifData, detail, required, out _, IntPtr.Zero))
                return null;
            return Marshal.PtrToStringUni(detail + 4); // sciezka zaraz za cbSize
        }
        finally
        {
            Marshal.FreeHGlobal(detail);
        }
    }

    private static (ushort vid, ushort pid) ParseVidPid(string path)
    {
        ushort vid = 0, pid = 0;
        string lower = path.ToLowerInvariant();
        int v = lower.IndexOf("vid_", StringComparison.Ordinal);
        if (v >= 0 && v + 8 <= lower.Length) ushort.TryParse(lower.Substring(v + 4, 4), System.Globalization.NumberStyles.HexNumber, null, out vid);
        int p = lower.IndexOf("pid_", StringComparison.Ordinal);
        if (p >= 0 && p + 8 <= lower.Length) ushort.TryParse(lower.Substring(p + 4, 4), System.Globalization.NumberStyles.HexNumber, null, out pid);
        return (vid, pid);
    }

    /// <summary>Otwiera urzadzenie: CreateFile + WinUsb_Initialize + odczyt endpointow bulk.</summary>
    public void Open()
    {
        // WinUSB wymaga uchwytu otwartego w trybie overlapped; wywolania robimy synchronicznie (NULL overlapped).
        _file = CreateFile(DevicePath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (_file.IsInvalid)
            throw new InvalidOperationException($"CreateFile nie powiodlo sie (err {Marshal.GetLastWin32Error()}). Czy urzadzenie jest wolne?");

        if (!WinUsb_Initialize(_file, out _winUsb))
            throw new InvalidOperationException($"WinUsb_Initialize nie powiodlo sie (err {Marshal.GetLastWin32Error()}).");

        if (WinUsb_QueryInterfaceSettings(_winUsb, 0, out USB_INTERFACE_DESCRIPTOR ifd))
            InterfaceNumber = ifd.bInterfaceNumber;

        // Znajdz endpointy bulk IN/OUT (bit 7 PipeId = kierunek IN).
        byte eps = WinUsb_QueryInterfaceSettings(_winUsb, 0, out ifd) ? ifd.bNumEndpoints : (byte)16;
        for (byte idx = 0; idx < eps; idx++)
        {
            if (!WinUsb_QueryPipe(_winUsb, 0, idx, out WINUSB_PIPE_INFORMATION pipe)) continue;
            if (pipe.PipeType != USBD_PIPE_TYPE.Bulk) continue;
            if ((pipe.PipeId & 0x80) != 0) BulkInPipe = pipe.PipeId;
            else BulkOutPipe = pipe.PipeId;
        }
        if (BulkInPipe == 0 || BulkOutPipe == 0)
            throw new InvalidOperationException("Nie znaleziono endpointow bulk IN/OUT.");
    }

    /// <summary>Control transfer OUT (host -> urzadzenie), recipient = interface.</summary>
    public void ControlOut(byte request, ushort value, ushort index, byte[] data)
    {
        var setup = new WINUSB_SETUP_PACKET
        {
            RequestType = 0x41, // OUT | VENDOR | INTERFACE
            Request = request,
            Value = value,
            Index = index,
            Length = (ushort)data.Length,
        };
        if (!WinUsb_ControlTransfer(_winUsb, setup, data, (uint)data.Length, out _, IntPtr.Zero))
            throw new InvalidOperationException($"ControlOut req=0x{request:X2} err {Marshal.GetLastWin32Error()}");
    }

    /// <summary>Control transfer IN (urzadzenie -> host), recipient = interface.</summary>
    public byte[] ControlIn(byte request, ushort value, ushort index, int length)
    {
        var buf = new byte[length];
        var setup = new WINUSB_SETUP_PACKET
        {
            RequestType = 0xC1, // IN | VENDOR | INTERFACE
            Request = request,
            Value = value,
            Index = index,
            Length = (ushort)length,
        };
        if (!WinUsb_ControlTransfer(_winUsb, setup, buf, (uint)length, out uint got, IntPtr.Zero))
            throw new InvalidOperationException($"ControlIn req=0x{request:X2} err {Marshal.GetLastWin32Error()}");
        if (got != length) Array.Resize(ref buf, (int)got);
        return buf;
    }

    /// <summary>Jeden odczyt z endpointu bulk IN. false = timeout (brak danych).</summary>
    public bool ReadBulk(byte[] buffer, out int transferred, int timeoutMs)
    {
        if (!_readTimeoutSet)
        {
            uint to = (uint)timeoutMs;
            WinUsb_SetPipePolicy(_winUsb, BulkInPipe, PIPE_TRANSFER_TIMEOUT, sizeof(uint), ref to);
            _readTimeoutSet = true;
        }
        if (WinUsb_ReadPipe(_winUsb, BulkInPipe, buffer, (uint)buffer.Length, out uint got, IntPtr.Zero))
        {
            transferred = (int)got;
            return true;
        }
        transferred = 0;
        int err = Marshal.GetLastWin32Error();
        if (err == ERROR_SEM_TIMEOUT || err == ERROR_IO_INCOMPLETE || err == 0) return false; // brak danych
        throw new InvalidOperationException($"ReadPipe err {err}");
    }

    /// <summary>
    /// Anuluje zaległe transfery na obu pipe'ach bulk. Wywolywane przy zamykaniu, zeby czysto
    /// przerwac strumien (szczegolnie przy wysokich predkosciach) - inaczej firmware taniego
    /// klona potrafi sie zawiesic po ucieciu transferu w locie.
    /// </summary>
    public void AbortPipes()
    {
        if (_winUsb == IntPtr.Zero) return;
        try { if (BulkInPipe != 0) WinUsb_AbortPipe(_winUsb, BulkInPipe); } catch { }
        try { if (BulkOutPipe != 0) WinUsb_AbortPipe(_winUsb, BulkOutPipe); } catch { }
    }

    /// <summary>Zapis na endpoint bulk OUT (wysylka ramki).</summary>
    public void WriteBulk(byte[] data)
    {
        if (!WinUsb_WritePipe(_winUsb, BulkOutPipe, data, (uint)data.Length, out _, IntPtr.Zero))
            throw new InvalidOperationException($"WritePipe err {Marshal.GetLastWin32Error()}");
    }

    public void Dispose()
    {
        if (_winUsb != IntPtr.Zero) { WinUsb_Free(_winUsb); _winUsb = IntPtr.Zero; }
        _file?.Dispose();
        _file = null;
    }

    // ---------------- P/Invoke ----------------

    private const uint DIGCF_PRESENT = 0x02;
    private const uint DIGCF_DEVICEINTERFACE = 0x10;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x01;
    private const uint FILE_SHARE_WRITE = 0x02;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint PIPE_TRANSFER_TIMEOUT = 0x03;
    private const int ERROR_SEM_TIMEOUT = 121;
    private const int ERROR_IO_INCOMPLETE = 996;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WINUSB_SETUP_PACKET
    {
        public byte RequestType;
        public byte Request;
        public ushort Value;
        public ushort Index;
        public ushort Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct USB_INTERFACE_DESCRIPTOR
    {
        public byte bLength;
        public byte bDescriptorType;
        public byte bInterfaceNumber;
        public byte bAlternateSetting;
        public byte bNumEndpoints;
        public byte bInterfaceClass;
        public byte bInterfaceSubClass;
        public byte bInterfaceProtocol;
        public byte iInterface;
    }

    private enum USBD_PIPE_TYPE { Control = 0, Isochronous = 1, Bulk = 2, Interrupt = 3 }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINUSB_PIPE_INFORMATION
    {
        public USBD_PIPE_TYPE PipeType;
        public byte PipeId;
        public ushort MaximumPacketSize;
        public byte Interval;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr hDevInfo, IntPtr devInfoData,
        ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA interfaceData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "SetupDiGetDeviceInterfaceDetailW")]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr hDevInfo, ref SP_DEVICE_INTERFACE_DATA interfaceData,
        IntPtr detailData, uint detailSize, out uint requiredSize, IntPtr devInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr hDevInfo);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string fileName, uint access, uint share, IntPtr security,
        uint creationDisposition, uint flags, IntPtr template);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_Initialize(SafeFileHandle deviceHandle, out IntPtr interfaceHandle);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_Free(IntPtr interfaceHandle);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_QueryInterfaceSettings(IntPtr interfaceHandle, byte altSettingNumber,
        out USB_INTERFACE_DESCRIPTOR descriptor);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_QueryPipe(IntPtr interfaceHandle, byte altSettingNumber, byte pipeIndex,
        out WINUSB_PIPE_INFORMATION pipeInfo);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_SetPipePolicy(IntPtr interfaceHandle, byte pipeId, uint policyType,
        uint valueLength, ref uint value);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_ControlTransfer(IntPtr interfaceHandle, WINUSB_SETUP_PACKET setupPacket,
        byte[] buffer, uint bufferLength, out uint lengthTransferred, IntPtr overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_ReadPipe(IntPtr interfaceHandle, byte pipeId, byte[] buffer, uint bufferLength,
        out uint lengthTransferred, IntPtr overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_WritePipe(IntPtr interfaceHandle, byte pipeId, byte[] buffer, uint bufferLength,
        out uint lengthTransferred, IntPtr overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_AbortPipe(IntPtr interfaceHandle, byte pipeId);
}
