using System.Diagnostics;
using System.IO;
using System.Threading.Channels;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal sealed class StreamPreview : IDisposable
{
    private readonly string ffmpeg;
    private readonly bool nativeOnly;
    private readonly object gate=new();
    private Channel<byte[]>? queue;
    private CancellationTokenSource? stop;
    private bool wanted,closed;
    private uint origin;
    private byte[]? image;
    public StreamPreview(string ffmpeg,bool nativeOnly=false){this.ffmpeg=ffmpeg;this.nativeOnly=nativeOnly;}
    public byte[]? Image=>Volatile.Read(ref image);
    public void Enable(bool value)
    {
        lock(gate){if(closed)return;wanted=value;if(!value)Reset();}
    }
    public bool NativeWanted{get{lock(gate)return nativeOnly&&wanted&&!closed;}}
    public void OfferNative(byte[] jpeg){lock(gate){if(nativeOnly&&wanted&&!closed)Volatile.Write(ref image,jpeg);}}
    public void ClearNative(){lock(gate){if(nativeOnly)Volatile.Write(ref image,null);}}
    private void Reset()
    {
        stop?.Cancel();queue?.Writer.TryComplete();queue=null;stop=null;
        Volatile.Write(ref image,null);
    }
    public void Offer(FlvStream flv,FlvPacket packet)
    {
        lock(gate)
        {
            if(nativeOnly||!wanted||closed||packet.Type!=9)return;
            if(queue==null)
            {
                if(!packet.IsKeyframe||flv.VideoConfig==null)return;
                var q=Channel.CreateBounded<byte[]>(new BoundedChannelOptions(96){SingleReader=true,SingleWriter=true,FullMode=BoundedChannelFullMode.Wait});
                var cancel=new CancellationTokenSource();queue=q;stop=cancel;origin=packet.Timestamp;
                foreach(var part in flv.Bootstrap(packet))if(!q.Writer.TryWrite(part)){Reset();cancel.Dispose();return;}
                _=Task.Run(()=>Decode(q,cancel));
            }
            else if(!queue.Writer.TryWrite(packet.AtTimestamp(packet.Timestamp>=origin?packet.Timestamp-origin:0)))Reset();
        }
    }
    private async Task Decode(Channel<byte[]> q,CancellationTokenSource cancel)
    {
        var ct=cancel.Token;
        try
        {
            var info=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"-hide_banner","-nostdin","-loglevel","error","-threads","1","-probesize","32768","-analyzeduration","0","-f","flv","-i","pipe:0","-an","-vf","fps=2,scale=480:270:force_original_aspect_ratio=decrease:force_divisible_by=2","-threads","1","-c:v","mjpeg","-q:v","5","-f","image2pipe","pipe:1"})info.ArgumentList.Add(arg);
            using var p=Process.Start(info)??throw new IOException();
            void Kill(){try{if(!p.HasExited)p.Kill(true);}catch{}}
            using var reg=ct.Register(Kill);
            p.ErrorDataReceived+=(_,_)=>{};p.BeginErrorReadLine();
            async Task Write(){await foreach(var part in q.Reader.ReadAllAsync(ct))await p.StandardInput.BaseStream.WriteAsync(part,ct);}
            async Task Read()
            {
                var b=new byte[8192];using var jpeg=new MemoryStream();int last=-1;bool inside=false;
                while(true)
                {
                    int n=await p.StandardOutput.BaseStream.ReadAsync(b,ct);if(n==0)break;
                    for(int i=0;i<n;i++)
                    {
                        int v=b[i];
                        if(!inside&&last==255&&v==216){jpeg.SetLength(0);jpeg.WriteByte(255);inside=true;}
                        if(inside)
                        {
                            jpeg.WriteByte((byte)v);
                            if(jpeg.Length>256*1024){inside=false;jpeg.SetLength(0);}
                            else if(last==255&&v==217)
                            {
                                lock(gate){if(queue==q&&wanted&&!closed)Volatile.Write(ref image,jpeg.ToArray());}
                                inside=false;
                            }
                        }
                        last=v;
                    }
                }
            }
            var write=Write();var read=Read();
            try{await await Task.WhenAny(write,read,p.WaitForExitAsync(ct));}
            finally{Kill();q.Writer.TryComplete();try{await Task.WhenAll(write,read);}catch{}}
        }
        catch{}
        finally{lock(gate){if(queue==q)Reset();}cancel.Dispose();}
    }
    public void Dispose(){lock(gate){closed=true;wanted=false;Reset();}}
}
