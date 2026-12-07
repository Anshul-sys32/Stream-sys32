namespace StreamSys32.Studio;

public static class AppAudioPolicy
{
    // PCM is accepted only from the exact approved window/process lifetime
    // observed at the beginning and end of the block. Never mix other inputs.
    public static bool MayForward(AppWindowIdentity? source,AppWindowIdentity? before,AppWindowIdentity? after)
        =>source.HasValue&&source==before&&source==after;
    public const int SampleRate=44100;
    public const int BlockBytes=SampleRate*4/50; // stereo s16, 20 ms
    public static string[] InputArguments(bool queue,string endpoint)
        =>CaptureInputOptions.Queue(queue,4).Concat(new[]{"-f","s16le","-ar","44100","-ac","2","-i",endpoint}).ToArray();
}
