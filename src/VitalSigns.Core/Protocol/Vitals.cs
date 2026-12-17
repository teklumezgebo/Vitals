namespace VitalSigns.Core.Protocol;

/// <summary>VITALS payload (docs/protocol.md 5.1). Values are null when they must not be used (P-41, P-42).</summary>
public sealed record Vitals(int? HeartRate, int? SpO2, bool SensorOff)
{
    public const byte Type = 0x01;

    public static Vitals Decode(byte[] payload)
    {
        byte hr = payload[0], spo2 = payload[1], flags = payload[2];
        bool sensorOff = (flags & 0x01) != 0;
        bool hrInvalid = sensorOff || (flags & 0x02) != 0; // P-40: sensor off implies both invalid
        bool spo2Invalid = sensorOff || (flags & 0x04) != 0 || spo2 > 100;
        return new Vitals(hrInvalid ? null : hr, spo2Invalid ? null : spo2, sensorOff);
    }
}
