using Microsoft.Win32.SafeHandles;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wasapi.CoreAudioApi.Interfaces;
using NAudio.Wave;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

/// <summary>Process-tree loopback, independent of the default playback endpoint.
/// Based on the documented Windows ActivateAudioInterfaceAsync process-loopback
/// contract. Never opens a whole-system render endpoint.</summary>
internal static class SelectedAppAudio
{
    internal static bool Supported=>OperatingSystem.IsWindowsVersionAtLeast(10,0,20348);
    private const string VirtualDevice="VAD\\Process_Loopback";
    private const int VtBlob=65;
    [DllImport("kernel32.dll",SetLastError=true)]private static extern SafeProcessHandle OpenProcess(uint access,bool inherit,uint processId);
    [DllImport("kernel32.dll",SetLastError=true)]private static extern bool GetProcessTimes(SafeProcessHandle process,out long created,out long exited,out long kernel,out long user);
    [DllImport("kernel32.dll")]private static extern uint WaitForSingleObject(SafeProcessHandle handle,uint milliseconds);
    private static bool Alive(SafeProcessHandle handle)=>!handle.IsInvalid&&!handle.IsClosed&&WaitForSingleObject(handle,0)==258;
    [StructLayout(LayoutKind.Sequential)]
    private struct Blob {public int Length;public IntPtr Data;}
    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant
    {
        [FieldOffset(0)]public ushort Type;
        [FieldOffset(8)]public Blob Blob;
    }
    [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90")]
    private interface IAgileMarker {}
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    private sealed class CompletionHandler:IActivateAudioInterfaceCompletionHandler,IAgileMarker
    {
        internal readonly TaskCompletionSource<IAudioClient> Result=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            object? value=null;
            try
            {
                operation.GetActivateResult(out int hr,out var activated);
                value=activated;Marshal.ThrowExceptionForHR(hr);
                if(value is not IAudioClient client)throw new IOException("Process audio interface unavailable.");
                if(Result.TrySetResult(client))value=null;
            }
            catch(Exception e){Result.TrySetException(e);}
            finally{if(value!=null&&Marshal.IsComObject(value))Marshal.ReleaseComObject(value);}
        }
    }
    [DllImport("Mmdevapi.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)]string device,ref Guid iid,ref PropVariant parameters,
        [MarshalAs(UnmanagedType.Interface)]IActivateAudioInterfaceCompletionHandler completion,
        [MarshalAs(UnmanagedType.Interface)]out IActivateAudioInterfaceAsyncOperation operation);

    private static async Task<IAudioClient> Activate(int pid)
    {
        // AUDIOCLIENT_ACTIVATION_PARAMS: activation type PROCESS_LOOPBACK (1),
        // target PID, INCLUDE_TARGET_PROCESS_TREE (0). VT_BLOB owns these 12
        // bytes until asynchronous activation completes.
        IntPtr data=Marshal.AllocHGlobal(12);
        try
        {
            Marshal.WriteInt32(data,0,1);Marshal.WriteInt32(data,4,pid);Marshal.WriteInt32(data,8,0);
            var parameters=new PropVariant{Type=VtBlob,Blob=new Blob{Length=12,Data=data}};
            var callback=new CompletionHandler();
            Guid iid=typeof(IAudioClient).GUID;
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(VirtualDevice,ref iid,ref parameters,callback,out var operation));
            try{return await callback.Result.Task.ConfigureAwait(false);}
            finally{GC.KeepAlive(callback);GC.KeepAlive(operation);}
        }
        finally{Marshal.FreeHGlobal(data);}
    }
    private sealed class Capture:IDisposable
    {
        private readonly AudioClient audio;
        private readonly EventWaitHandle signal=new(false,EventResetMode.AutoReset);
        private readonly BufferedWaveProvider buffer=new(new WaveFormat(AppAudioPolicy.SampleRate,16,2))
        {BufferDuration=TimeSpan.FromMilliseconds(100),DiscardOnBufferOverflow=true,ReadFully=true};
        private readonly byte[] packet=new byte[AppAudioPolicy.SampleRate*4];
        internal Capture(IAudioClient client)
        {
            audio=new AudioClient(client);
            try
            {
                audio.Initialize(AudioClientShareMode.Shared,AudioClientStreamFlags.Loopback|AudioClientStreamFlags.EventCallback|AudioClientStreamFlags.AutoConvertPcm,0,0,new WaveFormat(AppAudioPolicy.SampleRate,16,2),Guid.Empty);
                audio.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle());
                _=audio.AudioCaptureClient;
                audio.Start();
            }
            catch{Dispose();throw;}
        }
        internal void Read(byte[] destination)
        {
            var capture=audio.AudioCaptureClient;
            // Bound work per tick and discard excessive backlog instead of
            // exposing delayed samples after switching windows.
            for(int n=0;n<32&&capture.GetNextPacketSize()>0;n++)
            {
                IntPtr ptr=capture.GetBuffer(out int frames,out var flags);
                try
                {
                    if(frames<0||frames>packet.Length/4)throw new IOException("Unexpected audio packet size.");
                    int bytes=frames*4;
                    if((flags&AudioClientBufferFlags.DataDiscontinuity)!=0)buffer.ClearBuffer();
                    if((flags&AudioClientBufferFlags.Silent)!=0||ptr==IntPtr.Zero)Array.Clear(packet,0,bytes);
                    else Marshal.Copy(ptr,packet,0,bytes);
                    if(buffer.BufferedBytes+bytes>buffer.BufferLength)buffer.ClearBuffer();
                    buffer.AddSamples(packet,0,bytes);
                }
                finally{capture.ReleaseBuffer(frames);}
            }
            buffer.Read(destination,0,destination.Length);
        }
        public void Dispose()
        {
            try{audio.Stop();}catch{}
            try{audio.Dispose();}catch{}
            signal.Dispose();buffer.ClearBuffer();Array.Clear(packet);
        }
    }
    internal static async Task PublishAsync(IReadOnlyList<AppWindowChoice> choices,TcpListener listener,Action<string> state,CancellationToken ct,Action<string>? diagnostic=null)
    {
        using var peer=await listener.AcceptTcpClientAsync(ct);listener.Stop();
        using var close=ct.Register(peer.Dispose);
        var stream=peer.GetStream();
        long connectedAt=Environment.TickCount64;
        diagnostic?.Invoke("Selected-app audio transport connected (44100 Hz stereo PCM).");
        await CaptureBlocksAsync(choices,state,ct,async (block,_)=>{
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
            bool starting=Environment.TickCount64-connectedAt<15000;
            bool silent=Array.TrueForAll(block,b=>b==0);
            deadline.CancelAfter(TimeSpan.FromSeconds(starting&&silent?15:3));
            try{await stream.WriteAsync(block,deadline.Token);}
            catch(OperationCanceledException) when(!ct.IsCancellationRequested){diagnostic?.Invoke(starting?"Selected-app audio FFmpeg startup write timed out.":"Selected-app audio FFmpeg runtime write timed out.");throw new TimeoutException("Selected-app audio input backpressure.");}
        },diagnostic);
    }
    internal static async Task CaptureBlocksAsync(IReadOnlyList<AppWindowChoice> choices,Action<string> state,CancellationToken ct,Func<byte[],AppWindowIdentity?,Task> consume,Action<string>? diagnostic=null)
    {
        if(!Supported)throw new PlatformNotSupportedException("Process loopback requires Windows build 20348 or newer.");
        var approved=AppWindowCapture.CreateApproval(choices);
        using var timer=new PeriodicTimer(TimeSpan.FromMilliseconds(20));
        var block=new byte[AppAudioPolicy.BlockBytes];
        AppWindowIdentity? identity=null,pendingIdentity=null;
        SafeProcessHandle? process=null,pendingProcess=null;
        Capture? capture=null;
        Task<IAudioClient>? pending=null;
        long retryAt=0,pendingAt=0;
        string previous="";
        void Report(string value){if(previous!=value){previous=value;state(value);}}
        void Reset(){capture?.Dispose();capture=null;process?.Dispose();process=null;identity=null;}
        try
        {
            do
            {
                var foreground=AppWindowCapture.Foreground(approved);
                if(identity!=foreground)Reset();
                if(pending is {IsCompleted:true})
                {
                    try
                    {
                        var client=await pending;
                        if(foreground.HasValue&&foreground==pendingIdentity&&pendingProcess!=null&&Alive(pendingProcess))
                        {
                            capture=new Capture(client);identity=pendingIdentity;process=pendingProcess;pendingProcess=null;
                        }
                        else Marshal.ReleaseComObject(client);
                    }
                    catch(Exception e){retryAt=Environment.TickCount64+2000;diagnostic?.Invoke($"Selected-app audio activation or initialization failed ({e.GetType().Name}, HRESULT 0x{e.HResult:X8}); retrying with silence.");Report("App audio unavailable · retrying; silence");}
                    finally{pending=null;pendingIdentity=null;pendingProcess?.Dispose();pendingProcess=null;}
                }
                if(foreground.HasValue&&capture==null&&pending==null&&Environment.TickCount64>=retryAt)
                {
                    try
                    {
                        // Query-only access plus synchronization; never request
                        // memory access or PROCESS_ALL_ACCESS from a game.
                        pendingProcess=OpenProcess(0x00101000,false,(uint)foreground.Value.ProcessId);
                        if(!Alive(pendingProcess)||!GetProcessTimes(pendingProcess,out long created,out _,out _,out _)||DateTime.FromFileTimeUtc(created).Ticks!=foreground.Value.ProcessStartedUtcTicks)
                            throw new IOException("Process changed or is inaccessible.");
                        pendingIdentity=foreground;pendingAt=Environment.TickCount64;
                        pending=Activate(foreground.Value.ProcessId);
                    }
                    catch{pendingProcess?.Dispose();pendingProcess=null;retryAt=Environment.TickCount64+2000;}
                }
                Array.Clear(block);
                if(capture!=null&&identity.HasValue&&foreground==identity&&process!=null&&Alive(process))
                {
                    try
                    {
                        capture.Read(block);
                        if(AppAudioPolicy.MayForward(identity,foreground,AppWindowCapture.Foreground(approved)))
                            Report(block.Any(b=>b!=0)?"Selected app audio · signal detected":"Selected app audio · connected, silent");
                        else {Array.Clear(block);Reset();Report("App audio · privacy silence");}
                    }
                    catch{Array.Clear(block);Reset();retryAt=Environment.TickCount64+2000;Report("App audio unavailable · retrying; silence");}
                }
                else if(!foreground.HasValue)Report("App audio · privacy silence");
                else if(pending!=null)Report(Environment.TickCount64-pendingAt>5000?"App audio activation delayed · silence":"Connecting to selected app audio…");
                else Report("App audio unavailable · retrying; silence");
                // Check again immediately before handing off the block.
                bool permitted=AppAudioPolicy.MayForward(identity,foreground,AppWindowCapture.Foreground(approved));
                if(!permitted)Array.Clear(block);
                await consume(block,permitted?identity:null);
            }while(await timer.WaitForNextTickAsync(ct));
        }
        finally
        {
            Reset();Array.Clear(block);
            if(pending!=null)
            {
                // The Windows activation API has no cancellation. Retain the
                // target process handle until the single pending activation
                // completes and release any late COM result without using it.
                var held=pendingProcess;pendingProcess=null;
                _=pending.ContinueWith(task=>{try{if(task.Status==TaskStatus.RanToCompletion)Marshal.ReleaseComObject(task.Result);else _=task.Exception;}finally{held?.Dispose();}},TaskScheduler.Default);
            }
            pendingProcess?.Dispose();
        }
    }
}
