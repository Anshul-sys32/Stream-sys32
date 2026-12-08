using System.Buffers.Binary;

namespace StreamSys32.Studio;

/// <summary>In-process FLV framing for native AVC and AAC-LC encoders. No external process.
/// One caller must serialize packets in decode timestamp order using a shared media clock.
/// This class does not encode, resample, interleave or synchronize the inputs.</summary>
public static class NativeFlvMuxer
{
    private const int Limit = FlvStream.MaxTagSize;

    public static byte[] Header(bool audio = true) =>
        [70, 76, 86, 1, (byte)(audio ? 5 : 1), 0, 0, 0, 9, 0, 0, 0, 0];

    /// <summary>Single SPS/PPS, without Annex B start codes, four-byte NAL lengths.</summary>
    public static FlvPacket AvcConfig(ReadOnlySpan<byte> sps, ReadOnlySpan<byte> pps, uint timestamp = 0)
    {
        if (sps.Length is < 4 or > 65535 || pps.Length is < 2 or > 65535 ||
            (sps[0] & 0x9f) != 7 || (pps[0] & 0x9f) != 8)
            throw new ArgumentException("Expected unprefixed AVC SPS and PPS.");
        var raw = Tag(9, timestamp, 16 + sps.Length + pps.Length);
        var p = raw.AsSpan(11);
        p[0] = 0x17; // keyframe, AVC; packet type 0, composition time 0
        p[5] = 1; p[6] = sps[1]; p[7] = sps[2]; p[8] = sps[3];
        p[9] = 0xff; p[10] = 0xe1;
        BinaryPrimitives.WriteUInt16BigEndian(p[11..], (ushort)sps.Length);
        sps.CopyTo(p[13..]);
        int i = 13 + sps.Length;
        p[i++] = 1;
        BinaryPrimitives.WriteUInt16BigEndian(p[i..], (ushort)pps.Length);
        pps.CopyTo(p[(i + 2)..]);
        return new FlvPacket(raw, 9, timestamp);
    }

    /// <summary>One complete AVC access unit of unprefixed NAL units; composition offset is PTS minus DTS in milliseconds.</summary>
    public static FlvPacket AvcAccessUnit(IReadOnlyList<byte[]> units, uint decodeTimestamp, int compositionOffset = 0)
    {
        ArgumentNullException.ThrowIfNull(units);
        if (compositionOffset is < -8388608 or > 8388607)
            throw new ArgumentOutOfRangeException(nameof(compositionOffset));
        int size = 5;
        bool idr = false, nonIdr = false;
        foreach (var nal in units)
        {
            if (nal is null || nal.Length == 0 || (nal[0] & 0x80) != 0 ||
                (nal[0] & 31) is < 1 or > 23)
                throw new ArgumentException("Invalid unprefixed AVC NAL unit.", nameof(units));
            if (nal.Length > Limit - size - 4)
                throw new ArgumentException("AVC access unit exceeds FLV limit.", nameof(units));
            size += 4 + nal.Length;
            int type = nal[0] & 31;
            idr |= type == 5;
            nonIdr |= type is >= 1 and <= 4;
        }
        if (idr == nonIdr)
            throw new ArgumentException("Expected one AVC picture (IDR or non-IDR).", nameof(units));
        var raw = Tag(9, decodeTimestamp, size);
        var p = raw.AsSpan(11);
        p[0] = idr ? (byte)0x17 : (byte)0x27;
        p[1] = 1;
        U24(p[2..], unchecked((uint)compositionOffset));
        int i = 5;
        foreach (var nal in units)
        {
            BinaryPrimitives.WriteUInt32BigEndian(p[i..], (uint)nal.Length);
            nal.CopyTo(p[(i + 4)..]);
            i += 4 + nal.Length;
        }
        return new FlvPacket(raw, 9, decodeTimestamp);
    }

    /// <summary>AAC-LC, 48 kHz, stereo; AudioSpecificConfig 0x1190.</summary>
    public static FlvPacket AacConfig(uint timestamp = 0)
    {
        var raw = Tag(8, timestamp, 4);
        raw[11] = 0xaf; raw[12] = 0; raw[13] = 0x11; raw[14] = 0x90;
        return new FlvPacket(raw, 8, timestamp);
    }

    /// <summary>One raw AAC-LC access unit, without an ADTS transport header.</summary>
    public static FlvPacket AacAccessUnit(ReadOnlySpan<byte> aac, uint timestamp)
    {
        if (aac.IsEmpty || aac.Length > Limit - 2)
            throw new ArgumentException("Invalid AAC access unit length.", nameof(aac));
        var raw = Tag(8, timestamp, aac.Length + 2);
        raw[11] = 0xaf; raw[12] = 1;
        aac.CopyTo(raw.AsSpan(13));
        return new FlvPacket(raw, 8, timestamp);
    }

    private static byte[] Tag(byte type, uint timestamp, int size)
    {
        if (size < 1 || size > Limit) throw new ArgumentOutOfRangeException(nameof(size));
        var raw = new byte[size + 15];
        raw[0] = type;
        U24(raw.AsSpan(1), (uint)size);
        U24(raw.AsSpan(4), timestamp);
        raw[7] = (byte)(timestamp >> 24);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(size + 11), (uint)(size + 11));
        return raw;
    }

    private static void U24(Span<byte> bytes, uint value)
    {
        bytes[0] = (byte)(value >> 16);
        bytes[1] = (byte)(value >> 8);
        bytes[2] = (byte)value;
    }
}
