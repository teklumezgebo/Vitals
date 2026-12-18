namespace VitalSigns.Core.Protocol;

public readonly record struct Frame(byte Seq, byte Type, byte[] Payload);

/// <summary>
/// Stream parser for docs/protocol.md sections 2 and 4. Feed bytes in any chunk size;
/// returns the valid frames of known type. Not thread-safe: feed from one thread.
/// </summary>
public sealed class FrameParser
{
    public const byte Sync = 0xAA;
    public const int MaxPayload = 32;

    // Expected LEN per known TYPE (section 5)
    private static readonly Dictionary<byte, int> KnownLengths = new() { [0x01] = 3, [0x02] = 10, [0x03] = 6, [0x04] = 2 };

    private readonly List<byte> _buf = new();
    private int? _lastSeq;

    public int FramesOk { get; private set; }
    public int CrcErrors { get; private set; }
    public int LengthErrors { get; private set; }
    public int UnknownTypes { get; private set; }
    public int BytesDiscarded { get; private set; }
    public int DroppedFrames { get; private set; }

    /// <summary>Call after (re)connecting so the first frame does not count as a gap (P-82).</summary>
    public void Reset()
    {
        _buf.Clear();
        _lastSeq = null;
    }

    public List<Frame> Feed(ReadOnlySpan<byte> data)
    {
        _buf.AddRange(data.ToArray());
        var frames = new List<Frame>();

        while (_buf.Count > 0)
        {
            if (_buf[0] != Sync) // P-30
            {
                _buf.RemoveAt(0);
                BytesDiscarded++;
                continue;
            }
            if (_buf.Count < 4) break;

            int len = _buf[3];
            if (len > MaxPayload) { LengthErrors++; _buf.RemoveAt(0); continue; } // P-31, P-33

            int size = 6 + len;
            if (_buf.Count < size) break; // P-32

            byte[] body = _buf.GetRange(1, 3 + len).ToArray(); // SEQ..PAYLOAD
            ushort crc = (ushort)(_buf[size - 2] | _buf[size - 1] << 8);
            if (Crc16.Compute(body) != crc) { CrcErrors++; _buf.RemoveAt(0); continue; } // P-33

            _buf.RemoveRange(0, size);
            byte seq = body[0], type = body[1];

            // Sequence counts for any frame with a valid CRC: the device sent it
            if (_lastSeq is int last) DroppedFrames += (seq - last - 1) & 0xFF; // P-81
            _lastSeq = seq;

            if (!KnownLengths.TryGetValue(type, out int expected)) { UnknownTypes++; continue; } // P-34
            if (len != expected) { LengthErrors++; continue; } // P-35

            FramesOk++;
            frames.Add(new Frame(seq, type, body[3..]));
        }
        return frames;
    }
}
