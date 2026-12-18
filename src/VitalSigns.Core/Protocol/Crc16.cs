namespace VitalSigns.Core.Protocol;

/// <summary>
/// CRC-16/CCITT-FALSE (docs/protocol.md section 3).
/// Poly 0x1021, init 0xFFFF, not reflected, no final XOR. Check value: "123456789" -> 0x29B1.
/// </summary>
public static class Crc16
{
    public static ushort Compute(ReadOnlySpan<byte> data)
    {
        // Bitwise version: mirrors the reference in the doc and the firmware.
        // A lookup table would be faster, but the link carries ~181 bytes/s.
        ushort crc = 0xFFFF;
        foreach (byte b in data)
        {
            crc ^= (ushort)(b << 8);
            for (int i = 0; i < 8; i++)
            {
                crc = (crc & 0x8000) != 0
                    ? (ushort)((crc << 1) ^ 0x1021)
                    : (ushort)(crc << 1);
            }
        }
        return crc;
    }
}
