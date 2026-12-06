using System.Buffers.Binary;

namespace StreamSys32.Studio;

/// <summary>Bounded FLV framing for reconnectable H.264/AAC publishers.</summary>
public sealed class FlvStream
{
    public const int MaxTagSize = 4 * 1024 * 1024;
    private readonly Stream stream;
    public byte[] Header { get; }
    public FlvPacket? Metadata { get; private set; }
    public FlvPacket? VideoConfig { get; private set; }
    public FlvPacket? AudioConfig { get; private set; }

    private FlvStream(Stream stream, byte[] header) { this.stream = stream; Header = header; }
    public static async Task<FlvStream> OpenAsync(Stream stream, CancellationToken ct)
    {
        var h = new byte[9];
        await stream.ReadExactlyAsync(h, ct);
        if (!h.AsSpan(0,3).SequenceEqual("FLV"u8) || h[3] != 1) throw new InvalidDataException("Invalid FLV header.");
        var offset = BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(5));
        if (offset is < 9 or > 4096) throw new InvalidDataException("Invalid FLV offset.");
        var header = new byte[(int)offset + 4];
        h.CopyTo(header, 0);
        await stream.ReadExactlyAsync(header.AsMemory(9), ct);
        if (BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan((int)offset)) != 0) throw new InvalidDataException("Invalid FLV initial tag size.");
        return new FlvStream(stream, header);
    }
    private static int U24(byte[] b, int i) => b[i] << 16 | b[i+1] << 8 | b[i+2];
    public async Task<FlvPacket?> ReadAsync(CancellationToken ct)
    {
        var h = new byte[11];
        if (await stream.ReadAsync(h.AsMemory(0,1), ct) == 0) return null;
        await stream.ReadExactlyAsync(h.AsMemory(1), ct);
        int size = U24(h,1);
        if (h[0] is not (8 or 9 or 18) || size is < 1 or > MaxTagSize || U24(h,8) != 0)
            throw new InvalidDataException("Unsupported FLV tag.");
        var raw = new byte[size+15];
        h.CopyTo(raw,0);
        await stream.ReadExactlyAsync(raw.AsMemory(11),ct);
        if (BinaryPrimitives.ReadUInt32BigEndian(raw.AsSpan(size+11)) != (uint)(size+11))
            throw new InvalidDataException("Invalid FLV previous tag size.");
        if (h[0] == 9 && (size < 5 || (raw[11] & 15) != 7)) throw new InvalidDataException("Expected H.264.");
        if (h[0] == 8 && (size < 2 || (raw[11] & 240) != 160)) throw new InvalidDataException("Expected AAC.");
        var packet = new FlvPacket(raw, h[0], ((uint)h[7] << 24) | (uint)U24(h,4));
        if (packet.Type == 18) Metadata = packet;
        if (packet.Type == 9 && raw[12] == 0) VideoConfig = packet;
        if (packet.Type == 8 && raw[12] == 0) AudioConfig = packet;
        return packet;
    }
    public IEnumerable<byte[]> Bootstrap(FlvPacket keyframe)
    {
        if (!keyframe.IsKeyframe || VideoConfig is null) throw new InvalidOperationException("A configured keyframe is required.");
        yield return Header;
        foreach (var packet in new[] { Metadata, VideoConfig, AudioConfig })
            if (packet is not null) yield return packet.AtTimestamp(0);
        yield return keyframe.AtTimestamp(0);
    }
}

public sealed record FlvPacket(byte[] Raw, byte Type, uint Timestamp)
{
    public bool IsKeyframe => Type == 9 && Raw.Length >= 20 && (Raw[11] & 240) == 16 && Raw[12] == 1;
    public byte[] AtTimestamp(uint timestamp)
    {
        var bytes = (byte[])Raw.Clone();
        bytes[4]=(byte)(timestamp>>16); bytes[5]=(byte)(timestamp>>8); bytes[6]=(byte)timestamp; bytes[7]=(byte)(timestamp>>24);
        return bytes;
    }
}

public static class PublisherRetry
{
    public const int MaxRetries = 4;
    public static TimeSpan Delay(int retry)
    {
        if (retry is < 1 or > MaxRetries) throw new ArgumentOutOfRangeException(nameof(retry));
        return TimeSpan.FromSeconds(1 << (retry - 1));
    }
}
