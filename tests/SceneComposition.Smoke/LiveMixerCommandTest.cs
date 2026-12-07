using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using NetMQ;
using NetMQ.Sockets;
using StreamSys32.Studio;

internal static class LiveMixerCommandTest
{
    internal static async Task RunAsync()
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
        var info=new ProcessStartInfo("ffmpeg"){UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true};
        var args=new[]{"-hide_banner","-loglevel","error","-re","-f","lavfi","-i","color=black:s=16x16:r=5","-re","-f","lavfi","-i","sine=frequency=440:sample_rate=48000","-re","-f","lavfi","-i","sine=frequency=880:sample_rate=48000","-filter_complex_threads","2","-filter_complex",MicrophoneMix.BuildMixer(2,port,true,true,1),"-map","[aout0]","-f","s16le","pipe:1"};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        using var p=Process.Start(info)??throw new Exception("FFmpeg unavailable.");
        using var ct=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var kill=ct.Token.Register(()=>{try{p.Kill(true);}catch{}});
        var stderr=p.StandardError.ReadToEndAsync(ct.Token);
        async Task<(double Game,double Mic)> ReadTone()
        {
            // Measure half a second, discarding the first quarter second to
            // tolerate normal filter buffering and the limiter lookahead.
            byte[] data=new byte[48000*4*3/4];
            await p.StandardOutput.BaseStream.ReadExactlyAsync(data,ct.Token);
            double gSin=0,gCos=0,mSin=0,mCos=0;
            for(int i=12000;i<36000;i++)
            {
                double v=BitConverter.ToInt16(data,i*4);
                double g=2*Math.PI*440*i/48000,m=2*Math.PI*880*i/48000;
                gSin+=v*Math.Sin(g);gCos+=v*Math.Cos(g);mSin+=v*Math.Sin(m);mCos+=v*Math.Cos(m);
            }
            return (Math.Sqrt(gSin*gSin+gCos*gCos),Math.Sqrt(mSin*mSin+mCos*mCos));
        }
        async Task Send(string command)
        {
            // Continue draining PCM while FFmpeg processes the command.
            var send=Task.Run(()=>{
                using var req=new RequestSocket();req.Options.Linger=TimeSpan.Zero;req.Connect($"tcp://127.0.0.1:{port}");
                return req.TrySendFrame(TimeSpan.FromSeconds(2),command)&&req.TryReceiveFrameString(TimeSpan.FromSeconds(3),out var reply)&&reply.StartsWith("0 ",StringComparison.Ordinal);
            });
            while(!send.IsCompleted)await ReadTone();
            if(!await send)throw new Exception("Live mixer command not acknowledged: "+command);
        }
        void Check(bool ok,string message){if(!ok)throw new Exception(message);}
        try
        {
            var initial=await ReadTone();
            Check(initial.Game>1000&&initial.Mic<initial.Game*0.05,"Initial mute failed.");
            await Send(MicrophoneMix.GainCommand(true,6));
            var muted=await ReadTone();
            Check(muted.Mic<muted.Game*0.05,"Gain command unmuted microphone.");
            await Send(MicrophoneMix.MuteCommand(false));
            var live=await ReadTone();
            Check(live.Mic/live.Game>1.7&&live.Mic/live.Game<2.3,"Unmute must preserve microphone gain.");
            await Send(MicrophoneMix.GainCommand(false,6));
            var boosted=await ReadTone();
            Check(boosted.Game/live.Game>1.7&&boosted.Game/live.Game<2.3,"Live system gain failed.");
            Check(boosted.Mic/live.Mic>0.85&&boosted.Mic/live.Mic<1.15,"Game gain changed microphone.");
            await Send(MicrophoneMix.MuteCommand(true));
            var again=await ReadTone();
            Check(again.Mic<again.Game*0.05&&again.Game>initial.Game*1.7,"Mute must preserve system gain.");
            Console.WriteLine("Live mixer ZMQ commands, independent gain and mute passed.");
        }
        finally
        {
            try{if(!p.HasExited)p.Kill(true);}catch{}
            try{await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));await stderr;}catch{}
        }
    }
}
