using System.Buffers.Binary;

namespace NetTime.Core;

public static class BinaryUtil
{
    public static uint ReadUInt32BigEndian(ReadOnlySpan<byte> buffer, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(buffer.Slice(offset, 4));

    public static void WriteUInt32BigEndian(Span<byte> buffer, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(buffer.Slice(offset, 4), value);
}
