using System.Text;
using VitalSigns.Core.Protocol;

namespace VitalSigns.Core.Tests.Protocol;

public class Crc16Tests
{
    [Fact] // P-20: standard check value for CRC-16/CCITT-FALSE
    public void CheckValue_MatchesStandard()
    {
        Assert.Equal(0x29B1, Crc16.Compute(Encoding.ASCII.GetBytes("123456789")));
    }

    [Fact] // docs/protocol.md section 7: CRC over SEQ..PAYLOAD of the worked example
    public void WorkedExampleFrame_MatchesDoc()
    {
        byte[] seqToPayload = { 0x07, 0x01, 0x03, 0x48, 0x62, 0x00 };
        Assert.Equal(0x2E98, Crc16.Compute(seqToPayload));
    }

    [Fact] // A single flipped bit (noise) must change the CRC
    public void SingleBitFlip_ChangesCrc()
    {
        byte[] good = { 0x07, 0x01, 0x03, 0x48, 0x62, 0x00 };
        byte[] bad = (byte[])good.Clone();
        bad[4] ^= 0x01; // SpO2 98 -> 99

        Assert.NotEqual(Crc16.Compute(good), Crc16.Compute(bad));
    }
}
