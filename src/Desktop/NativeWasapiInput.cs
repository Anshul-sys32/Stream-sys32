using System.IO;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace StreamSys32.Desktop;

/// <summary>Experimental WASAPI capture-only input. Explicit endpoint selection, no default or loopback fallback.
/// Worker is synchronous so the COM objects remain on the same MTA thread.</summary>
internal static class NativeWasapiInput
{
    private const int BlockBytes=3840;
    internal static string[] ListCaptureSelections()
    {
        using var enumerator=new MMDeviceEnumerator();
        var endpoints=new List<(string Name,string Id)>();
        foreach(var endpoint in enumerator.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active))
            using(endpoint)endpoints.Add((endpoint.FriendlyName,endpoint.ID));
        return endpoints.Select(e=>endpoints.Count(other=>string.Equals(other.Name,e.Name,StringComparison.Ordinal))==1?e.Name:e.Id).Distinct(StringComparer.Ordinal).ToArray();
    }
    internal static string ResolveCaptureEndpoint(string exactSelection)
    {
        using var enumerator=new MMDeviceEnumerator();
        var ids=new List<string>();
        foreach(var endpoint in enumerator.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active))
        {
            using(endpoint)
            {
                if(string.Equals(endpoint.ID,exactSelection,StringComparison.Ordinal)||
                   string.Equals(endpoint.FriendlyName,exactSelection,StringComparison.Ordinal))
                    ids.Add(endpoint.ID);
            }
        }
        if(ids.Count!=1)throw new IOException("WASAPI input is missing or ambiguous. Select one uniquely named active Windows capture endpoint; no automatic input substitution.");
        return ids[0];
    }
    internal static void Capture(string id,Action<byte[]> consume,CancellationToken ct,Func<bool>? allow=null,Action? opened=null)
    {
        using var enumerator=new MMDeviceEnumerator();
        using var device=enumerator.GetDevice(id);
        if(device.State!=DeviceState.Active||device.DataFlow!=DataFlow.Capture)throw new IOException("Approved WASAPI endpoint unavailable.");
        using var audio=device.AudioClient;
        var format=new WaveFormat(48000,16,2);
        audio.Initialize(AudioClientShareMode.Shared,AudioClientStreamFlags.AutoConvertPcm,0,0,format,Guid.Empty);
        var client=audio.AudioCaptureClient;
        var buffer=new BufferedWaveProvider(format){BufferDuration=TimeSpan.FromMilliseconds(200),DiscardOnBufferOverflow=false,ReadFully=false};
        var packet=new byte[48000*4];
        var block=new byte[BlockBytes];
        try
        {
            audio.Start();opened?.Invoke();
            bool previousAllowed=false;
            while(!ct.IsCancellationRequested)
            {
                bool before=allow?.Invoke()??true;
                bool accept=allow==null||before&&previousAllowed;
                if(!accept)buffer.ClearBuffer();
                for(int n=0;n<32&&client.GetNextPacketSize()>0;n++)
                {
                    IntPtr ptr=client.GetBuffer(out int frames,out var flags);
                    try
                    {
                        if(frames<0||frames>packet.Length/4)throw new IOException("Unexpected WASAPI packet size.");
                        int bytes=frames*4;
                        if((flags&AudioClientBufferFlags.DataDiscontinuity)!=0)buffer.ClearBuffer();
                        if((flags&AudioClientBufferFlags.Silent)!=0||ptr==IntPtr.Zero)Array.Clear(packet,0,bytes);
                        else Marshal.Copy(ptr,packet,0,bytes);
                        if(!accept||bytes>buffer.BufferLength){buffer.ClearBuffer();continue;}
                        if(buffer.BufferedBytes+bytes>buffer.BufferLength)buffer.ClearBuffer();
                        buffer.AddSamples(packet,0,bytes);
                    }
                    finally{client.ReleaseBuffer(frames);}
                }
                // Drain only complete blocks. The mixer, not this device reader,
                // owns the 20 ms output clock and absorbs packet arrival jitter.
                bool after=allow?.Invoke()??true;
                if(!accept||!after)buffer.ClearBuffer();
                else while(buffer.BufferedBytes>=BlockBytes)
                {
                    if(!(allow?.Invoke()??true)){buffer.ClearBuffer();break;}
                    if(buffer.Read(block,0,BlockBytes)!=BlockBytes)throw new IOException("Incomplete PCM frame.");
                    if(!(allow?.Invoke()??true)){Array.Clear(block);buffer.ClearBuffer();break;}
                    consume(block);
                }
                previousAllowed=before&&after;
                if(ct.WaitHandle.WaitOne(4))break;
            }
        }
        finally
        {
            try{audio.Stop();}catch{}
            buffer.ClearBuffer();Array.Clear(packet);Array.Clear(block);
        }
    }
}
