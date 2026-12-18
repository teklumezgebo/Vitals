using VitalSigns.Core.Protocol;

namespace VitalSigns.Core.Tests.Protocol;

public class FrameParserTests
{
    // docs/protocol.md section 7: VITALS, SEQ 7, HR 72, SpO2 98, no flags
    private static readonly byte[] Example = { 0xAA, 0x07, 0x01, 0x03, 0x48, 0x62, 0x00, 0x98, 0x2E };

    private static byte[] MakeFrame(byte seq, byte type, params byte[] payload)
    {
        var body = new List<byte> { seq, type, (byte)payload.Length };
        body.AddRange(payload);
        ushort crc = Crc16.Compute(body.ToArray());
        return [FrameParser.Sync, .. body, (byte)crc, (byte)(crc >> 8)];
    }

    [Fact]
    public void WorkedExample_DecodesToVitals()
    {
        var frame = Assert.Single(new FrameParser().Feed(Example));

        Assert.Equal(7, frame.Seq);
        Assert.Equal(new Vitals(72, 98, false), Vitals.Decode(frame.Payload));
    }

    [Fact] // Section 4: a frame may be split across reads
    public void FrameSplitByteByByte_IsDeliveredOnce()
    {
        var parser = new FrameParser();
        var frames = Example.SelectMany(b => parser.Feed(new[] { b })).ToList();

        Assert.Single(frames);
    }

    [Fact] // P-04, P-30: boot text before the frame is skipped
    public void GarbageBeforeFrame_IsDiscarded()
    {
        var parser = new FrameParser();
        byte[] garbage = "ets Jun  8 2016\r\n"u8.ToArray();

        Assert.Single(parser.Feed([.. garbage, .. Example]));
        Assert.Equal(garbage.Length, parser.BytesDiscarded);
    }

    [Fact] // P-33: bad CRC drops only SYNC, so the next good frame is still found
    public void CorruptFrame_IsDroppedAndNextFrameKept()
    {
        var parser = new FrameParser();
        byte[] bad = (byte[])Example.Clone();
        bad[5] ^= 0x01;

        var frames = parser.Feed([.. bad, .. MakeFrame(8, 0x01, 72, 98, 0)]);

        Assert.Equal(8, Assert.Single(frames).Seq);
        Assert.Equal(1, parser.CrcErrors);
    }

    [Fact] // P-31: LEN > 32 is rejected at once instead of waiting for more bytes
    public void LengthOverMax_IsLengthError()
    {
        var parser = new FrameParser();
        parser.Feed(new byte[] { 0xAA, 0x00, 0x01, 0xFA });

        Assert.Equal(1, parser.LengthErrors);
    }

    [Fact] // P-34 and P-35
    public void UnknownTypeAndWrongLength_AreCountedNotDelivered()
    {
        var parser = new FrameParser();
        var frames = parser.Feed([.. MakeFrame(0, 0x7F, 1), .. MakeFrame(1, 0x01, 72, 98)]);

        Assert.Empty(frames);
        Assert.Equal(1, parser.UnknownTypes);
        Assert.Equal(1, parser.LengthErrors);
    }

    [Fact] // P-81, P-82: gap counted with wrap-around, first frame never a gap
    public void SequenceGap_CountsDroppedFrames()
    {
        var parser = new FrameParser();
        parser.Feed([.. MakeFrame(254, 0x01, 0, 0, 7), .. MakeFrame(1, 0x01, 0, 0, 7)]);

        Assert.Equal(2, parser.DroppedFrames); // 255 and 0 missing
    }

    [Theory] // P-40, P-41, P-42
    [InlineData(0x01, 98, null, null, true)]  // sensor off: both invalid even with flags 1-2 clear
    [InlineData(0x04, 98, 72, null, false)]   // SPO2_INVALID
    [InlineData(0x02, 98, null, 98, false)]   // HR_INVALID
    [InlineData(0x00, 101, 72, null, false)]  // SpO2 > 100 treated as invalid
    public void Flags_HideInvalidValues(byte flags, byte spo2, int? hr, int? expectedSpo2, bool off)
    {
        Assert.Equal(new Vitals(hr, expectedSpo2, off), Vitals.Decode([72, spo2, flags]));
    }
}
