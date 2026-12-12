using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal sealed record PhoneChatAccount(string Id,string Label,string Platform);
internal sealed record PhoneChatSnapshot(string Id,string Label,string Platform,string Status,bool CanSend,string[] Lines);
internal sealed record PhoneSceneChoice(int Index,string Name);
internal sealed record PhoneRateChoice(int Index,string Label,int Kbps);
internal sealed record PhoneLiveSnapshot(bool Active,bool BreakActive,bool CameraActive,bool CanBreak,bool CanCamera,bool Preview,byte[]? Image,PhoneChatAccount[] Accounts,PhoneChatSnapshot[] Chats,string Result,string RecoveryHealth,bool LocalTest=false,bool EndingActive=false,bool CanEnding=false,int CustomActive=-1,bool CanCustom=false,PhoneSceneChoice[]? Scenes=null,bool CanMic=false,bool MicMuted=true,bool Ptt=false,bool PttArmed=false,bool CanRate=false,PhoneRateChoice[]? Rates=null,bool CanStop=false);
internal sealed record PhoneLiveCommand(string Action,bool Enabled=false,string? Account=null,string? Text=null,int? Index=null,int? Kbps=null);

internal static class PhoneLiveControl
{
    private static readonly JsonSerializerOptions Json=new(){PropertyNamingPolicy=JsonNamingPolicy.CamelCase,PropertyNameCaseInsensitive=true,MaxDepth=12};
    private const int MaxSnapshot=2*1024*1024,MaxCommand=8192;
    public static async Task Run(RouteConfig route,Func<PhoneLiveSnapshot> snapshot,Func<PhoneLiveCommand,Task> handle,CancellationToken ct)
    {
        var adapter=route.Adapter??throw new ArgumentException();
        var phone=route.Phone??throw new ArgumentException();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        using var connection=await PhoneRelayConnection.OpenAsync(adapter,phone,route.Fingerprint,timeout.Token);
        var client=connection.Client;var tls=connection.Stream;
        using var close=ct.Register(client.Dispose);
        await tls.WriteAsync(Encoding.ASCII.GetBytes("SS32/LIVE/1\n"+route.Token+"\n"),timeout.Token);
        await tls.FlushAsync(timeout.Token);
        var ack=new byte[3];await tls.ReadExactlyAsync(ack,timeout.Token);
        if(!ack.AsSpan().SequenceEqual("OK\n"u8))throw new IOException("Phone live controls unavailable.");
        timeout.CancelAfter(Timeout.InfiniteTimeSpan);
        while(!ct.IsCancellationRequested)
        {
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            var data=JsonSerializer.SerializeToUtf8Bytes(snapshot(),Json);
            if(data.Length>MaxSnapshot)throw new IOException("Snapshot too large.");
            var prefix=new byte[4];BinaryPrimitives.WriteInt32BigEndian(prefix,data.Length);
            await tls.WriteAsync(prefix,deadline.Token);await tls.WriteAsync(data,deadline.Token);await tls.FlushAsync(deadline.Token);
            await tls.ReadExactlyAsync(prefix,deadline.Token);
            int length=BinaryPrimitives.ReadInt32BigEndian(prefix);
            if(length is <1 or >MaxCommand)throw new IOException("Invalid live command.");
            var command=new byte[length];await tls.ReadExactlyAsync(command,deadline.Token);
            var request=JsonSerializer.Deserialize<PhoneLiveCommand>(command,Json);
            if(request!=null&&request.Action is ("preview" or "break" or "camera" or "ending" or "custom" or "mic-mute" or "ptt-arm" or "native-rate" or "stop-test" or "chat-open" or "chat-close" or "chat-send"))
            {
                if(request.Account?.Length>256||request.Text?.Length>200)throw new IOException("Invalid command.");
                await handle(request);
            }
            await Task.Delay(500,ct);
        }
    }
}
