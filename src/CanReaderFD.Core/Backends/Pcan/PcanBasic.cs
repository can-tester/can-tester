using System.Runtime.InteropServices;
using System.Text;

namespace CanReaderFD.Core.Backends.Pcan;

/// <summary>
/// Cienka warstwa P/Invoke do PCANBasic.dll (PEAK). DLL instaluje sterownik PEAK
/// (jest w System32 po instalacji PCAN-View / PCAN-Basic API). Tu tylko to, czego uzywamy:
/// enumeracja podlaczonych kanalow, init/uninit, odczyt/zapis, listen-only, teksty bledow.
/// </summary>
internal static class PcanBasic
{
    private const string Dll = "PCANBasic.dll";

    // --- uchwyty kanalow ---
    public const ushort PCAN_NONEBUS = 0x00;

    // --- predkosci (TPCANBaudrate = Btr0Btr1) ---
    public const ushort BAUD_1M = 0x0014;
    public const ushort BAUD_800K = 0x0016;
    public const ushort BAUD_500K = 0x001C;
    public const ushort BAUD_250K = 0x011C;
    public const ushort BAUD_125K = 0x031C;
    public const ushort BAUD_100K = 0x432F;
    public const ushort BAUD_95K = 0xC34E;
    public const ushort BAUD_83K = 0x852B;
    public const ushort BAUD_50K = 0x472F;
    public const ushort BAUD_47K = 0x1414;
    public const ushort BAUD_33K = 0x8B2F;
    public const ushort BAUD_20K = 0x532F;
    public const ushort BAUD_10K = 0x672F;
    public const ushort BAUD_5K = 0x7F7F;

    // --- parametry (TPCANParameter) ---
    public const byte PCAN_API_VERSION = 0x05;
    public const byte PCAN_LISTEN_ONLY = 0x08;
    public const byte PCAN_CHANNEL_CONDITION = 0x0D;
    public const byte PCAN_HARDWARE_NAME = 0x0E;
    public const byte PCAN_CHANNEL_FEATURES = 0x16;
    public const byte PCAN_ATTACHED_CHANNELS_COUNT = 0x2A;
    public const byte PCAN_ATTACHED_CHANNELS = 0x2B;

    public const uint PARAMETER_OFF = 0x00;
    public const uint PARAMETER_ON = 0x01;

    // channel_condition
    public const uint CHANNEL_UNAVAILABLE = 0x00;
    public const uint CHANNEL_AVAILABLE = 0x01;
    public const uint CHANNEL_OCCUPIED = 0x02;

    // FEATURE
    public const uint FEATURE_FD_CAPABLE = 0x01;

    // --- status (TPCANStatus) ---
    public const uint ERROR_OK = 0x00000;
    public const uint ERROR_XMTFULL = 0x00001;
    public const uint ERROR_OVERRUN = 0x00002;
    public const uint ERROR_BUSLIGHT = 0x00004;
    public const uint ERROR_BUSHEAVY = 0x00008;
    public const uint ERROR_BUSOFF = 0x00010;
    public const uint ERROR_QRCVEMPTY = 0x00020;
    public const uint ERROR_QOVERRUN = 0x00040;
    public const uint ERROR_BUSPASSIVE = 0x40000;

    // --- typy wiadomosci (MSGTYPE) ---
    public const byte MSG_STANDARD = 0x00;
    public const byte MSG_RTR = 0x01;
    public const byte MSG_EXTENDED = 0x02;
    public const byte MSG_FD = 0x04;
    public const byte MSG_BRS = 0x08;
    public const byte MSG_ESI = 0x10;
    public const byte MSG_ERRFRAME = 0x40;
    public const byte MSG_STATUS = 0x80;

    [StructLayout(LayoutKind.Sequential)]
    public struct TPCANMsg
    {
        public uint ID;
        public byte MSGTYPE;
        public byte LEN;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public byte[] DATA;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TPCANTimestamp
    {
        public uint millis;
        public ushort millis_overflow;
        public ushort micros;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TPCANMsgFD
    {
        public uint ID;
        public byte MSGTYPE;
        public byte DLC; // kod dlugosci 0..15 (nie liczba bajtow!)
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]
        public byte[] DATA;
    }

    // Kod DLC (0..15) -> realna liczba bajtow danych (CAN FD).
    public static readonly int[] FdDlcToLen = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 12, 16, 20, 24, 32, 48, 64 };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct TPCANChannelInformation
    {
        public ushort channel_handle;
        public byte device_type;
        public byte controller_number;
        public uint device_features;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 33)]
        public string device_name;
        public uint device_id;
        public uint channel_condition;
    }

    [DllImport(Dll, EntryPoint = "CAN_Initialize")]
    public static extern uint CAN_Initialize(ushort channel, ushort btr0btr1, byte hwType, uint ioPort, ushort interrupt);

    [DllImport(Dll, EntryPoint = "CAN_Uninitialize")]
    public static extern uint CAN_Uninitialize(ushort channel);

    [DllImport(Dll, EntryPoint = "CAN_Read")]
    public static extern uint CAN_Read(ushort channel, out TPCANMsg message, out TPCANTimestamp timestamp);

    [DllImport(Dll, EntryPoint = "CAN_InitializeFD")]
    public static extern uint CAN_InitializeFD(ushort channel, [MarshalAs(UnmanagedType.LPStr)] string bitrateFD);

    [DllImport(Dll, EntryPoint = "CAN_ReadFD")]
    public static extern uint CAN_ReadFD(ushort channel, out TPCANMsgFD message, out ulong timestamp);

    [DllImport(Dll, EntryPoint = "CAN_Write")]
    public static extern uint CAN_Write(ushort channel, ref TPCANMsg message);

    [DllImport(Dll, EntryPoint = "CAN_GetValue")]
    public static extern uint CAN_GetValue(ushort channel, byte parameter, byte[] buffer, uint bufferLength);

    [DllImport(Dll, EntryPoint = "CAN_GetValue")]
    public static extern uint CAN_GetValue(ushort channel, byte parameter, IntPtr buffer, uint bufferLength);

    [DllImport(Dll, EntryPoint = "CAN_SetValue")]
    public static extern uint CAN_SetValue(ushort channel, byte parameter, ref uint value, uint bufferLength);

    [DllImport(Dll, EntryPoint = "CAN_GetErrorText")]
    public static extern uint CAN_GetErrorText(uint error, ushort language, StringBuilder buffer);

    /// <summary>Czy PCANBasic.dll w ogole da sie zaladowac (sterownik PEAK zainstalowany).</summary>
    public static bool IsDllPresent()
    {
        try
        {
            var buf = new byte[64];
            CAN_GetValue(PCAN_NONEBUS, PCAN_API_VERSION, buf, (uint)buf.Length);
            return true;
        }
        catch (DllNotFoundException) { return false; }
        catch (EntryPointNotFoundException) { return false; }
        catch { return false; }
    }

    /// <summary>
    /// Buduje string bit-timingu dla CAN_InitializeFD (zegar 80 MHz - standard dla PCAN-USB Pro FD/FD).
    /// nominal = faza arbitrazu (naglowek), data = faza danych FD. Rzuca, gdy predkosci nie da sie ulozyc.
    /// </summary>
    public static string BuildFdBitrate(int nominal, int data)
    {
        const long Fclk = 80_000_000;
        // Limity rejestrow PCAN FD: nominal tseg1<=256, tseg2<=128; data tseg1<=32, tseg2<=16.
        if (!CalcSegments(Fclk, nominal, 256, 128, out int nb, out int nt1, out int nt2, out int nsjw))
            throw new NotSupportedException($"PCAN FD: nie da sie ulozyc predkosci nominalnej {nominal} bit/s przy 80 MHz.");
        if (!CalcSegments(Fclk, data, 32, 16, out int db, out int dt1, out int dt2, out int dsjw))
            throw new NotSupportedException($"PCAN FD: nie da sie ulozyc predkosci danych {data} bit/s przy 80 MHz.");

        return $"f_clock_mhz=80,nom_brp={nb},nom_tseg1={nt1},nom_tseg2={nt2},nom_sjw={nsjw}," +
               $"data_brp={db},data_tseg1={dt1},data_tseg2={dt2},data_sjw={dsjw}";
    }

    // Znajduje najmniejszy brp dajacy DOKLADNY podzial i segmenty w limitach (punkt probkowania ~80%).
    private static bool CalcSegments(long fclk, int bitrate, int maxTseg1, int maxTseg2,
                                     out int brp, out int tseg1, out int tseg2, out int sjw)
    {
        brp = tseg1 = tseg2 = sjw = 0;
        if (bitrate <= 0) return false;
        for (int b = 1; b <= 1024; b++)
        {
            long denom = (long)bitrate * b;
            if (fclk % denom != 0) continue;         // wymagamy dokladnego podzialu
            long total = fclk / denom;                // liczba kwantow czasu (tq)
            if (total < 8 || total > 1 + maxTseg1 + maxTseg2) continue;

            int t1 = (int)Math.Round(total * 0.8) - 1; // prop_seg + phase_seg1
            int t2 = (int)total - 1 - t1;              // phase_seg2
            if (t1 < 1 || t1 > maxTseg1) continue;
            if (t2 < 1 || t2 > maxTseg2) continue;

            brp = b; tseg1 = t1; tseg2 = t2;
            sjw = Math.Min(t2, maxTseg2);
            return true;
        }
        return false;
    }

    public static string ErrorText(uint status)
    {
        try
        {
            var sb = new StringBuilder(256);
            if (CAN_GetErrorText(status, 0, sb) == ERROR_OK) return sb.ToString();
        }
        catch { }
        return $"PCAN status 0x{status:X}";
    }

    /// <summary>Lista podlaczonych kanalow (uchwyt + opis + stan). Bez inicjalizacji kanalu.</summary>
    public static List<(ushort handle, string name, uint condition, bool fd)> ListAttached()
    {
        var result = new List<(ushort, string, uint, bool)>();
        try
        {
            var cntBuf = new byte[4];
            if (CAN_GetValue(PCAN_NONEBUS, PCAN_ATTACHED_CHANNELS_COUNT, cntBuf, 4) != ERROR_OK) return result;
            uint count = BitConverter.ToUInt32(cntBuf, 0);
            if (count == 0) return result;

            int size = Marshal.SizeOf<TPCANChannelInformation>();
            IntPtr p = Marshal.AllocHGlobal(size * (int)count);
            try
            {
                if (CAN_GetValue(PCAN_NONEBUS, PCAN_ATTACHED_CHANNELS, p, (uint)(size * count)) != ERROR_OK) return result;
                for (int i = 0; i < count; i++)
                {
                    var info = Marshal.PtrToStructure<TPCANChannelInformation>(p + i * size);
                    string name = (info.device_name ?? "PCAN").Trim();
                    bool fd = (info.device_features & FEATURE_FD_CAPABLE) != 0;
                    // Numer kanalu w ramach urzadzenia (dla wersji wielokanalowych jak Pro FD).
                    string label = $"{name} — kanał {info.controller_number + 1}";
                    result.Add((info.channel_handle, label, info.channel_condition, fd));
                }
            }
            finally { Marshal.FreeHGlobal(p); }
        }
        catch { /* brak DLL / sterownika - pusto */ }
        return result;
    }
}
