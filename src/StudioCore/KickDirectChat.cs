using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamSys32.Studio;

/// <summary>Undocumented, read-only public Pusher feed. Only use with platform authorization.
/// No cookies, OAuth tokens, private channels, proxying or anti-bot workarounds.</summary>
public static class KickDirectChat
{
    private static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=512*1024};
    private static readonly Uri SocketUrl=new("wss://ws-us2.pusher.com/app/32cbd69e4b950bf97679?protocol=7&client=stream-sys32&version=1.0");
    private const int MaxMessage=128*1024;
    public static bool ValidRoom(string? id)=>id!=null&&Regex.IsMatch(id,@"\A[1-9][0-9]{0,18}\z");
    public static bool ValidSlug(string? slug)=>slug!=null&&Regex.IsMatch(slug,@"\A[a-zA-Z0-9_-]{1,100}\z");
    public static async Task<string> ResolveRoom(string slug,CancellationToken ct)
    {
        if(!ValidSlug(slug))throw new InvalidOperationException("No valid Kick channel slug. Set the account's chatroom ID manually.");
        using var response=await Http.GetAsync("https://kick.com/api/v2/channels/"+Uri.EscapeDataString(slug),ct);
        if(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests)
            throw new UnauthorizedAccessException("Kick declined public chat lookup. Direct reading stopped; no access-control workaround is attempted.");
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException("Kick chatroom lookup unavailable. Enter an authorized chatroom ID or use official webhooks.");
        using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var root=doc.RootElement;
        if(!root.TryGetProperty("slug",out var found)||found.ValueKind!=JsonValueKind.String||!string.Equals(found.GetString(),slug,StringComparison.OrdinalIgnoreCase)||
           !root.TryGetProperty("chatroom",out var room)||!room.TryGetProperty("id",out var id)||!ValidRoom(id.ToString()))
            throw new InvalidDataException("Kick chatroom response changed.");
        return id.ToString();
    }
    public static string Channel(string room)
    {
        if(!ValidRoom(room))throw new ArgumentException("Enter a numeric Kick chatroom ID.");
        return "chatrooms."+room+".v2";
    }
    public static bool TryParseMessage(JsonElement frame,string channel,out ChatLine? message)
    {
        message=null;
        if(frame.ValueKind!=JsonValueKind.Object||!frame.TryGetProperty("event",out var evt)||evt.ValueKind!=JsonValueKind.String||
           evt.GetString()!=@"App\Events\ChatMessageEvent"||!frame.TryGetProperty("channel",out var ch)||ch.ValueKind!=JsonValueKind.String||
           ch.GetString()!=channel||!frame.TryGetProperty("data",out var data))return false;
        try
        {
            using var nested=data.ValueKind==JsonValueKind.String?JsonDocument.Parse(data.GetString()??""):null;
            var payload=nested?.RootElement??data;
            if(payload.ValueKind!=JsonValueKind.Object||!payload.TryGetProperty("id",out var id)||id.ValueKind!=JsonValueKind.String||
                !payload.TryGetProperty("content",out var content)||content.ValueKind!=JsonValueKind.String||
                !payload.TryGetProperty("sender",out var sender)||sender.ValueKind!=JsonValueKind.Object||
                !sender.TryGetProperty("username",out var name)||name.ValueKind!=JsonValueKind.String)return false;
            string key=id.GetString()??"",author=name.GetString()??"",text=content.GetString()??"";
            if(key.Length is <1 or >128||author.Length is <1 or >100||text.Length is <1 or >4000)return false;
            message=new ChatLine(key,author,text);return true;
        }
        catch(JsonException){return false;}
    }
    private static async Task Send(ClientWebSocket socket,object value,CancellationToken ct)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value);
        await socket.SendAsync(bytes.AsMemory(),WebSocketMessageType.Text,true,ct);
    }
    private static async Task<JsonDocument> Read(ClientWebSocket socket,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(150));
        using var stream=new MemoryStream();
        var buffer=new byte[8192];
        while(true)
        {
            var result=await socket.ReceiveAsync(buffer.AsMemory(),timeout.Token);
            if(result.MessageType==WebSocketMessageType.Close)
            {
                if(socket.CloseStatus is WebSocketCloseStatus.PolicyViolation or WebSocketCloseStatus.InvalidPayloadData)
                    throw new UnauthorizedAccessException("Kick direct chat rejected the connection.");
                throw new IOException("Chat disconnected.");
            }
            if(result.MessageType!=WebSocketMessageType.Text||stream.Length+result.Count>MaxMessage)throw new InvalidDataException("Invalid chat frame.");
            stream.Write(buffer,0,result.Count);
            if(result.EndOfMessage)return JsonDocument.Parse(stream.ToArray(),new JsonDocumentOptions{MaxDepth=16});
        }
    }
    public static async Task Run(string room,Action<ChatLine> receive,Action<string> status,CancellationToken ct)
    {
        string channel=Channel(room);
        for(int attempt=0;attempt<5&&!ct.IsCancellationRequested;attempt++)
        {
            try
            {
                using var socket=new ClientWebSocket();
                socket.Options.KeepAliveInterval=TimeSpan.FromSeconds(25);
                socket.Options.CollectHttpResponseDetails=true;
                using(var connect=CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    connect.CancelAfter(TimeSpan.FromSeconds(15));
                    status("Connecting to experimental Kick chat…");
                    try{await socket.ConnectAsync(SocketUrl,connect.Token);}
                    catch(WebSocketException) when(socket.HttpStatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests)
                    {throw new UnauthorizedAccessException("Kick direct chat denied or rate limited. Stopped without retrying.");}
                }
                
                {
                    bool subscribed=false,requested=false;
                    while(!ct.IsCancellationRequested)
                    {
                        using var doc=await Read(socket,ct);
                        var frame=doc.RootElement;
                        if(frame.ValueKind!=JsonValueKind.Object||!frame.TryGetProperty("event",out var ev)||ev.ValueKind!=JsonValueKind.String)continue;
                        switch(ev.GetString())
                        {
                            case "pusher:connection_established":
                                if(!requested){await Send(socket,new {@event="pusher:subscribe",data=new {channel}},ct);requested=true;}
                                break;
                            case "pusher:ping":
                                await Send(socket,new {@event="pusher:pong",data=new {}},ct);
                                break;
                            case "pusher_internal:subscription_succeeded":
                                if(requested&&frame.TryGetProperty("channel",out var target)&&target.ValueKind==JsonValueKind.String&&target.GetString()==channel)
                                {subscribed=true;status("Experimental Kick chat connected · webhooks off");}
                                break;
                            case "pusher:error":
                                throw new UnauthorizedAccessException("Direct chat rejected by provider. No fallback or bypass attempted.");
                            default:
                                if(subscribed&&TryParseMessage(frame,channel,out var line)&&line!=null)receive(line);
                                break;
                        }
                    }
                }
            }
            catch when(ct.IsCancellationRequested){return;}
            catch(UnauthorizedAccessException ex){status(ex.Message);return;}
            catch
            {
                if(attempt==4){status("Experimental Kick chat disconnected. Reopen comments to retry or use official webhooks.");return;}
                status("Experimental Kick chat disconnected · retrying…");
                try{await Task.Delay(TimeSpan.FromSeconds(5*(1<<attempt)),ct);}catch(OperationCanceledException){return;}
            }
        }
    }
}
