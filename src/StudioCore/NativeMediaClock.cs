namespace StreamSys32.Studio;

/// <summary>One monotonic time origin for an experimental media session.
/// Capture timestamps must be in the same clock domain as OriginTicks.
/// Audio sample counts are relative to an independently measured first-sample tick.
/// This does not correct device clock drift; producers must measure and correct it.</summary>
public sealed class NativeMediaClock(long originTicks, long frequency)
{
    public long OriginTicks { get; } = originTicks;
    public long Frequency { get; } = frequency > 0 ? frequency : throw new ArgumentOutOfRangeException(nameof(frequency));

    public uint VideoMilliseconds(long captureTicks) => ToMilliseconds((Int128)captureTicks - OriginTicks, Frequency);

    public uint AudioMilliseconds(long firstSampleTicks, long sampleFrames, int sampleRate = 48000)
    {
        if (sampleFrames < 0 || sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleFrames));
        Int128 elapsed = (Int128)firstSampleTicks - OriginTicks;
        if (elapsed < 0) throw new ArgumentOutOfRangeException(nameof(firstSampleTicks));
        return ToMilliseconds(elapsed * sampleRate + (Int128)sampleFrames * Frequency, (Int128)Frequency * sampleRate);
    }

    private static uint ToMilliseconds(Int128 value, Int128 divisor)
    {
        if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
        Int128 result = value * 1000 / divisor;
        if (result > uint.MaxValue) throw new InvalidOperationException("Native media timestamp requires a new session before FLV rollover.");
        return (uint)result;
    }
}

/// <summary>Bounded DTS interleaver for one configured H.264 video track and optional AAC track.
/// Single owner serializes calls. Input is encoded data only; no network I/O, sleeps or unbounded waiting.
/// Call CompleteTrack when a producer ends normally; on stall/failure abort the outer session.
/// Codec configuration must precede media and be emitted by the caller.</summary>
public sealed class NativePacketInterleaver
{
    private readonly bool audio,recoverStalls;
    private readonly int maxBytes, maxPackets;
    private readonly uint maxSkew;
    private readonly Queue<FlvPacket> videoQueue = new(), audioQueue = new();
    private uint? lastVideo, lastAudio, lastOutput;
    private bool videoComplete, audioComplete, failed, videoGap,audioGap;
    private uint gapStart;
    public int RecoveryCount{get;private set;}
    public int DroppedPackets{get;private set;}
    public int FailureCode{get;private set;}
    private int pendingBytes;
    public int PendingBytes => pendingBytes;
    public int PendingPackets => videoQueue.Count + audioQueue.Count;

    public NativePacketInterleaver(bool audio = true, int maxBytes = 8*1024*1024, int maxPackets = 512, uint maxSkewMilliseconds = 2000,bool recoverStalls=false)
    {
        if (maxBytes <= 0 || maxPackets <= 0 || maxSkewMilliseconds == 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        this.recoverStalls=recoverStalls;this.audio = audio; this.maxBytes = maxBytes; this.maxPackets = maxPackets; maxSkew = maxSkewMilliseconds;
        audioComplete = !audio;
    }

    /// <summary>The video producer is recovering a lost capture or encoder session and will resume with a fresh IDR.
    /// Held audio is released and audio is no longer paced against the (absent) video watermark, so a recovery longer
    /// than the skew bound cannot fail the session. The next video packet must be an IDR; its timestamp is never
    /// allowed to precede audio already written, so output order stays monotonic.</summary>
    public IReadOnlyList<FlvPacket> BeginVideoGap()
    {
        EnsureUsable();
        if (videoComplete) return Array.Empty<FlvPacket>();
        videoGap = true;
        return Drain();
    }
    public bool InVideoGap => videoGap;

    /// <summary>Returns all packets safe to send in DTS order. An exception invalidates this interleaver.</summary>
    public IReadOnlyList<FlvPacket> Offer(FlvPacket packet)
    {
        EnsureUsable();
        ArgumentNullException.ThrowIfNull(packet);
        bool video = packet.Type == 9;
        if(recoverStalls)
        {
            if ((!video && (packet.Type != 8 || !audio)) || packet.Raw.Length < (video ? 21 : 18) || packet.Raw[0]!=packet.Type || packet.Raw[12]!=1 || (video?videoComplete:audioComplete))return Fail("Expected an active encoded AVC or AAC media track.",1);
            if((videoGap||audioGap)&&packet.Timestamp>gapStart&&packet.Timestamp-gapStart>5000)return Fail("Native producer recovery deadline exceeded.",6);
            // Only after both tracks start: startup failures retain the strict bound.
            if(!videoGap&&!audioGap&&lastVideo.HasValue&&lastAudio.HasValue&&!videoComplete&&!audioComplete)
            {
                uint other=video?lastAudio.Value:lastVideo.Value;
                if(packet.Timestamp>other&&packet.Timestamp-other>750)
                {gapStart=other;if(video)audioGap=true;else videoGap=true;RecoveryCount++;}
            }
            if(videoGap&&video&&(!packet.IsKeyframe||lastOutput.HasValue&&packet.Timestamp<lastOutput.Value))
            {DroppedPackets++;return Drain();}
            if(audioGap&&!video)
            {
                if(lastOutput.HasValue&&packet.Timestamp<lastOutput.Value||lastAudio.HasValue&&packet.Timestamp<lastAudio.Value){DroppedPackets++;return Drain();}
                audioGap=false;
            }
        }
        if (video && videoGap && packet.Raw.Length >= 21 && packet.Raw[0] == 9 && packet.Raw[12] == 1)
        {
            if (!packet.IsKeyframe) return Fail("Native video must resume with an IDR after recovery.");
            if (lastOutput.HasValue && packet.Timestamp < lastOutput.Value) packet = new FlvPacket(packet.AtTimestamp(lastOutput.Value), 9, lastOutput.Value);
            if (lastVideo.HasValue && packet.Timestamp < lastVideo.Value) packet = new FlvPacket(packet.AtTimestamp(lastVideo.Value), 9, lastVideo.Value);
            videoGap = false;
        }
        if ((!video && (packet.Type != 8 || !audio)) || packet.Raw.Length < (video ? 21 : 18) ||
            packet.Raw[0] != packet.Type || packet.Raw[12] != 1 || (video ? videoComplete : audioComplete))
            return Fail("Expected an active encoded AVC or AAC media track.");
        uint? previous = video ? lastVideo : lastAudio;
        if (previous.HasValue && packet.Timestamp < previous.Value ||
            lastOutput.HasValue && packet.Timestamp < lastOutput.Value)
            return Fail("Native media timestamps moved backwards.",2);
        if (video && !lastVideo.HasValue && !packet.IsKeyframe)
            return Fail("Native video must start with an IDR.");
        if (PendingPackets >= maxPackets || packet.Raw.Length > maxBytes - pendingBytes)
            return Fail("Native media interleave queue exceeded its bound.",3);
        if (video) { videoQueue.Enqueue(packet); lastVideo = packet.Timestamp; }
        else { audioQueue.Enqueue(packet); lastAudio = packet.Timestamp; }
        pendingBytes += packet.Raw.Length;
        // Compare producer watermarks even if the leading track's queue is currently empty.
        if (!videoComplete && !audioComplete && !videoGap && !audioGap)
        {
            uint v = lastVideo ?? 0, a = lastAudio ?? 0;
            if ((v >= a ? v-a : a-v) > maxSkew) return Fail("Native audio/video producer skew exceeded its bound.",4);
        }
        return Drain();
    }

    public IReadOnlyList<FlvPacket> CompleteTrack(byte type)
    {
        EnsureUsable();
        if (type == 9 && !videoComplete) videoComplete = true;
        else if (type == 8 && audio && !audioComplete) audioComplete = true;
        else return Fail("Unknown or already completed media track.");
        return Drain();
    }

    private IReadOnlyList<FlvPacket> Drain()
    {
        var result = new List<FlvPacket>();
        while (videoQueue.Count != 0 || audioQueue.Count != 0)
        {
            bool takeVideo = videoQueue.Count != 0 &&
                (audioQueue.Count == 0 ? audioComplete || audioGap || lastAudio.HasValue && videoQueue.Peek().Timestamp <= lastAudio.Value
                    : videoQueue.Peek().Timestamp <= audioQueue.Peek().Timestamp);
            bool takeAudio = !takeVideo && audioQueue.Count != 0 &&
                (videoQueue.Count != 0 || videoComplete || videoGap || lastVideo.HasValue && audioQueue.Peek().Timestamp <= lastVideo.Value);
            if (!takeVideo && !takeAudio) break;
            var next = takeVideo ? videoQueue.Dequeue() : audioQueue.Dequeue();
            if (lastOutput.HasValue && next.Timestamp < lastOutput.Value) return Fail("Native packet order violated.",5);
            lastOutput = next.Timestamp;
            pendingBytes -= next.Raw.Length;
            result.Add(next);
        }
        return result;
    }

    private void EnsureUsable()
    {
        if (failed) throw new InvalidOperationException("Native media interleaver has failed.");
    }

    private IReadOnlyList<FlvPacket> Fail(string message,int code=1)
    {
        FailureCode=code;failed = true; videoQueue.Clear(); audioQueue.Clear(); pendingBytes = 0;
        throw new InvalidOperationException(message);
    }
}

/// <summary>Bounded discontinuity policy for 48 kHz, 20 ms PCM. A transient
/// missing interval is filled with silence, never repeated captured audio.
/// An ahead-of-clock input block is discarded rather than moving timestamps backwards.</summary>
public static class NativeAudioGap
{
    public const int BlockFrames=960, SoftLimit=4800, HardLimit=36000;
    public readonly record struct Decision(int SilenceFrames,bool DropInput,bool Fatal);
    public static Decision Plan(double error,bool resilient=false)
    {
        if(!double.IsFinite(error)||Math.Abs(error)>(resilient?72000:HardLimit))return new(0,false,true);
        if(error>SoftLimit)return new((int)Math.Round(error),false,false);
        if(error< -SoftLimit)return new(0,true,false);
        return default;
    }
}
