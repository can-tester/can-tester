using System.Buffers.Binary;

namespace CanReaderFD.Core.Backends.GsUsb;

/// <summary>
/// Stale i struktury protokolu gs_usb (candleLight) - wg sterownika Linux drivers/net/can/usb/gs_usb.c.
/// Wszystkie pola little-endian, struktury packed (bez wyrownania).
/// </summary>
internal static class GsUsbProtocol
{
    // enum gs_usb_breq - numery control requestow
    public const byte BREQ_HOST_FORMAT = 0;
    public const byte BREQ_BITTIMING = 1;
    public const byte BREQ_MODE = 2;
    public const byte BREQ_BT_CONST = 4;
    public const byte BREQ_DEVICE_CONFIG = 5;
    public const byte BREQ_DATA_BITTIMING = 10;
    public const byte BREQ_BT_CONST_EXT = 11;

    // gs_can_mode
    public const uint MODE_RESET = 0;
    public const uint MODE_START = 1;

    // flagi trybu / cech (BIT(n))
    public const uint MODE_LISTEN_ONLY = 1u << 0;
    public const uint MODE_LOOP_BACK = 1u << 1;
    public const uint MODE_TRIPLE_SAMPLE = 1u << 2;
    public const uint MODE_ONE_SHOT = 1u << 3;
    public const uint MODE_HW_TIMESTAMP = 1u << 4;
    public const uint MODE_FD = 1u << 8;

    // cechy zwracane w gs_device_bt_const.feature
    public const uint FEATURE_LISTEN_ONLY = 1u << 0;
    public const uint FEATURE_HW_TIMESTAMP = 1u << 4;
    public const uint FEATURE_FD = 1u << 8;
    public const uint FEATURE_BT_CONST_EXT = 1u << 10;

    // flagi w gs_host_frame.flags
    public const byte FLAG_OVERFLOW = 1 << 0;
    public const byte FLAG_FD = 1 << 1;
    public const byte FLAG_BRS = 1 << 2;
    public const byte FLAG_ESI = 1 << 3;

    public const uint ECHO_ID_RX = 0xFFFFFFFF;

    // host byte-order marker (candleLight = little-endian): 0x0000beef
    public const uint HOST_MAGIC = 0x0000beef;

    // maski/flagi can_id wg Linux can.h
    public const uint CAN_EFF_FLAG = 0x80000000;
    public const uint CAN_RTR_FLAG = 0x40000000;
    public const uint CAN_ERR_FLAG = 0x20000000;
    public const uint CAN_EFF_MASK = 0x1FFFFFFF;
    public const uint CAN_SFF_MASK = 0x000007FF;

    // naglowek gs_host_frame = 12 bajtow, dane od offsetu 12
    public const int FrameHeaderSize = 12;
    public const int ClassicFrameSize = FrameHeaderSize + 8;   // 20

    /// <summary>Znane VID:PID urzadzen gs_usb (do czytelnej nazwy).</summary>
    public static string DescribeDevice(ushort vid, ushort pid) => (vid, pid) switch
    {
        (0x1d50, 0x606f) => "candleLight / CANable",
        (0x1209, 0x2323) => "candleLight (bytewerk)",
        (0x1cd2, 0x606f) => "CES CANext FD",
        (0x16d0, 0x10b8) => "ABE CANdebugger FD",
        (0x16d0, 0x0f30) => "Xylanta SAINT3",
        (0x1209, 0xca01) => "CANnectivity",
        _ => $"gs_usb {vid:X4}:{pid:X4}",
    };

    // --- budowanie pakietow control ---

    public static byte[] HostConfig() => Le32(HOST_MAGIC);

    public static byte[] Mode(uint mode, uint flags)
    {
        var b = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0), mode);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), flags);
        return b;
    }

    public static byte[] BitTiming(BitTiming t)
    {
        var b = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0), t.PropSeg);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), t.PhaseSeg1);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), t.PhaseSeg2);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12), t.Sjw);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), t.Brp);
        return b;
    }

    private static byte[] Le32(uint v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        return b;
    }
}

/// <summary>Parametry bit-timingu (segmenty w kwantach czasu).</summary>
internal readonly record struct BitTiming(uint PropSeg, uint PhaseSeg1, uint PhaseSeg2, uint Sjw, uint Brp);

/// <summary>Zakresy z gs_device_bt_const (40 bajtow) - czesc nominalna.</summary>
internal sealed class BtConst
{
    public uint Feature;
    public uint FclkCan;        // zegar rdzenia CAN w Hz (np. 48 MHz dla STM32F072)
    public uint Tseg1Min, Tseg1Max, Tseg2Min, Tseg2Max, SjwMax, BrpMin, BrpMax, BrpInc;

    public static BtConst Parse(byte[] d)
    {
        uint R(int o) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
        return new BtConst
        {
            Feature = R(0), FclkCan = R(4),
            Tseg1Min = R(8), Tseg1Max = R(12), Tseg2Min = R(16), Tseg2Max = R(20),
            SjwMax = R(24), BrpMin = R(28), BrpMax = R(32), BrpInc = R(36),
        };
    }
}

/// <summary>
/// Kalkulator bit-timingu: z zegara rdzenia i zadanej predkosci wylicza segmenty
/// przy punkcie probkowania ~87.5% (standard CiA dla CAN klasycznego).
/// </summary>
internal static class BitTimingCalculator
{
    public static bool TryCalculate(uint fclk, int bitrate, BtConst c, out BitTiming timing)
    {
        timing = default;
        if (fclk == 0 || bitrate <= 0) return false;

        const double targetSp = 0.875;
        double bestSpErr = double.MaxValue;
        bool found = false;

        uint brpInc = c.BrpInc == 0 ? 1 : c.BrpInc;
        uint brpMin = Math.Max(1, c.BrpMin);
        uint brpMax = c.BrpMax == 0 ? 1024 : c.BrpMax;
        uint tseg1Min = Math.Max(1, c.Tseg1Min), tseg1Max = c.Tseg1Max == 0 ? 16 : c.Tseg1Max;
        uint tseg2Min = Math.Max(1, c.Tseg2Min), tseg2Max = c.Tseg2Max == 0 ? 8 : c.Tseg2Max;

        for (uint brp = brpMin; brp <= brpMax; brp += brpInc)
        {
            long denom = (long)bitrate * brp;
            if (fclk % denom != 0) continue;          // tylko dokladne dopasowania
            long ntq = fclk / denom;                  // kwanty czasu na bit
            uint minTq = 1 + tseg1Min + tseg2Min;
            uint maxTq = 1 + tseg1Max + tseg2Max;
            if (ntq < minTq || ntq > maxTq) continue;

            // tseg1 = prop+phase1, tseg2 = phase2; dobierz pod punkt probkowania
            long tseg1 = (long)Math.Round(targetSp * ntq) - 1;
            tseg1 = Math.Clamp(tseg1, tseg1Min, tseg1Max);
            long tseg2 = ntq - 1 - tseg1;
            if (tseg2 < tseg2Min) { tseg2 = tseg2Min; tseg1 = ntq - 1 - tseg2; }
            if (tseg2 > tseg2Max) { tseg2 = tseg2Max; tseg1 = ntq - 1 - tseg2; }
            if (tseg1 < tseg1Min || tseg1 > tseg1Max) continue;

            double sp = (1.0 + tseg1) / ntq;
            double err = Math.Abs(sp - targetSp);
            if (err < bestSpErr)
            {
                bestSpErr = err;
                uint sjw = Math.Min(Math.Min(c.SjwMax == 0 ? 4 : c.SjwMax, 4u), (uint)tseg2);
                if (sjw == 0) sjw = 1;
                // prop_seg=1, phase_seg1=tseg1-1 => suma = tseg1 (firmware: TS1 = prop+phase1-1)
                uint prop = 1, phase1 = (uint)(tseg1 - 1);
                if (phase1 == 0) { prop = 0; phase1 = (uint)tseg1; }
                timing = new BitTiming(prop, phase1, (uint)tseg2, sjw, brp);
                found = true;
            }
        }
        return found;
    }
}
