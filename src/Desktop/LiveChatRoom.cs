using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

internal sealed class LiveChatRoom : IDisposable
{
    private static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(15),MaxResponseContentBufferSize=512*1024};
    private readonly CancellationTokenSource stop=new();
    private readonly object gate=new();
    private readonly Queue<string> lines=new();
    private readonly HashSet<string> seen=new();
    private readonly SemaphoreSlim writeGate=new(1,1);
    private readonly Func<string,CancellationToken,Task>? sendApi;
    private StreamWriter? irc;
    private DateTimeOffset lastSend=DateTimeOffset.MinValue;
    private int disposed;
    private string viewerText="Viewers: checking…";
    public string ViewerText=>Volatile.Read(ref viewerText);
    private void StartViewerPolling(Func<CancellationToken,Task<long?>> fetch)
    {
        _=Task.Run(async ()=>{
            while(!stop.IsCancellationRequested)
            {
                try{using var deadline=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);deadline.CancelAfter(TimeSpan.FromSeconds(15));var count=await fetch(deadline.Token);Volatile.Write(ref viewerText,count.HasValue?$"{count.Value:N0} watching":"Viewers: unavailable / offline");}
                catch when(!stop.IsCancellationRequested){Volatile.Write(ref viewerText,"Viewers: unavailable");}
                catch{break;}
                try{await Task.Delay(TimeSpan.FromSeconds(30),stop.Token);}catch{break;}
            }
        });
    }
    public string Id {get;}
    public string Label {get;}
    public string Platform {get;}
    public string Status {get;private set;}="Connecting…";
    public bool CanSend {get;private set;}
    public string[] Lines {get{lock(gate)return lines.ToArray();}}
    private LiveChatRoom(string id,string label,string platform,Func<string,CancellationToken,Task>? send)
    {Id=id;Label=label;Platform=platform;sendApi=send;}
    private static string Clean(string s,int max)=>new(s.Where(c=>!char.IsControl(c)).Take(max).ToArray());
    private void Add(string author,string text,string? id=null)
    {
        lock(gate)
        {
            if(!string.IsNullOrEmpty(id)&&!seen.Add(id))return;
            if(seen.Count>4000)seen.Clear();
            lines.Enqueue(Clean(author,100)+": "+Clean(text,500));
            while(lines.Count>100)lines.Dequeue();
        }
    }
    public static LiveChatRoom YouTube(YouTubeOAuth api,YouTubeBroadcast b)
    {
        string? chatId=null;
        var room=new LiveChatRoom("youtube:"+b.Id,"YouTube — "+b.Title,"YouTube",async (message,ct)=>{
            if(chatId==null||!api.IsConnected)throw new InvalidOperationException("Chat not ready. Reconnect YouTube.");
            await api.SendChat(chatId,message,ct);
        });
        room.StartViewerPolling(ct=>api.ReadViewerCount(b.Id,ct));
        _=Task.Run(async ()=>{
            try
            {
                chatId=await api.LiveChatId(b.Id,room.stop.Token);
                room.CanSend=true;room.Status="Live chat connected";
                string? page=null;
                while(!room.stop.IsCancellationRequested)
                {
                    var result=await api.ReadChat(chatId,page,room.stop.Token);
                    foreach(var line in result.Messages)room.Add(line.Author,line.Text,line.Id);
                    page=result.NextPage;
                    await Task.Delay(Math.Clamp(result.PollMilliseconds,2000,300000),room.stop.Token);
                }
            }
            catch when(room.stop.IsCancellationRequested){}
            catch{room.Status="YouTube chat unavailable or authorization expired. Reopen after reconnecting.";}
            finally{room.CanSend=false;}
        });
        return room;
    }
    public static LiveChatRoom Twitch(PlatformAccount account)
    {
        var room=new LiveChatRoom("twitch:"+account.Id,account.ToString(),"Twitch",null);
        room.StartViewerPolling(ct=>PlatformOAuth.ReadViewerCount(account,ct));
        _=Task.Run(()=>room.RunTwitch(account));return room;
    }
    private async Task RunTwitch(PlatformAccount account)
    {
        var ct=stop.Token;
        try
        {
            string login=account.Name.ToLowerInvariant();
            if(!Regex.IsMatch(login,@"\A[a-z0-9_]{1,25}\z"))throw new IOException();
            using var socket=new TcpClient();
            using var close=ct.Register(socket.Dispose);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            await socket.ConnectAsync("irc.chat.twitch.tv",6697,timeout.Token);
            using var tls=new SslStream(socket.GetStream());
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost="irc.chat.twitch.tv"},timeout.Token);
            using var reader=new StreamReader(tls,Encoding.UTF8,false,4096,true);
            using var writer=new StreamWriter(tls,new UTF8Encoding(false),4096,true){NewLine="\r\n",AutoFlush=true};
            await writer.WriteLineAsync("PASS oauth:"+account.RequireChatToken());
            await writer.WriteLineAsync("NICK "+login);
            await writer.WriteLineAsync("CAP REQ :twitch.tv/tags twitch.tv/commands");
            await writer.WriteLineAsync("JOIN #"+login);
            irc=writer;
            while(!ct.IsCancellationRequested&&DateTimeOffset.UtcNow<account.Expires)
            {
                string? line=await reader.ReadLineAsync(ct);
                if(line==null)throw new IOException();
                if(line.StartsWith("PING ",StringComparison.Ordinal))
                {
                    await writeGate.WaitAsync(ct);
                    try{await writer.WriteLineAsync("PONG "+line[5..]);}finally{writeGate.Release();}
                    continue;
                }
                if(line.Contains(" 366 ",StringComparison.Ordinal)||line.Contains(" JOIN #"+login,StringComparison.Ordinal))
                {CanSend=true;Status="Live chat connected";}
                if(line.Contains("Login authentication failed",StringComparison.OrdinalIgnoreCase))throw new IOException();
                int marker=line.IndexOf(" PRIVMSG #"+login+" :",StringComparison.Ordinal);
                if(marker>=0)
                {
                    string prefix=line[..marker];int colon=prefix.LastIndexOf(" :",StringComparison.Ordinal);
                    string nick=prefix[(colon>=0?colon+2:1)..].Split('!')[0];
                    Add(nick,line[(marker+(" PRIVMSG #"+login+" :").Length)..]);
                }
                if(line.Contains(" NOTICE #",StringComparison.Ordinal))Status="Twitch notice: "+Clean(line[(line.LastIndexOf(" :",StringComparison.Ordinal)+2)..],150);
            }
        }
        catch when(ct.IsCancellationRequested){}
        catch{Status="Twitch chat disconnected. Reconnect account and reopen chat.";}
        finally{CanSend=false;irc=null;}
    }
    public static LiveChatRoom Kick(PlatformAccount account,Uri? readerBase,string? readerToken,bool directEnabled=false,string? directRoom=null)
    {
        var room=new LiveChatRoom("kick:"+account.Id,account.ToString(),"Kick",async (message,ct)=>{
            using var req=new HttpRequestMessage(HttpMethod.Post,"https://api.kick.com/public/v1/chat");
            req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",account.RequireChatToken());
            req.Content=new StringContent(JsonSerializer.Serialize(new {broadcaster_user_id=long.Parse(account.Id,System.Globalization.CultureInfo.InvariantCulture),type="user",content=message}),Encoding.UTF8,"application/json");
            using var response=await Http.SendAsync(req,ct);
            if(!response.IsSuccessStatusCode)throw new InvalidOperationException("Kick rejected the message (HTTP "+(int)response.StatusCode+"). Reauthorize if needed.");
        });
        room.StartViewerPolling(ct=>PlatformOAuth.ReadViewerCount(account,ct));
        room.Status=readerBase!=null?"Connecting to Kick webhook reader…":directEnabled?"Connecting to experimental direct chat…":"Sending enabled · enable an authorized Kick chat reader in settings.";
        room.CanSend=true;
        if(directEnabled)
        {
            _=Task.Run(async ()=>{
                try
                {
                    var id=directRoom??await KickDirectChat.ResolveRoom(account.ChannelSlug??"",room.stop.Token);
                    await KickDirectChat.Run(id,line=>room.Add(line.Author,line.Text,line.Id),status=>room.Status=status,room.stop.Token);
                }
                catch when(room.stop.IsCancellationRequested){}
                catch(UnauthorizedAccessException ex){room.Status=ex.Message;}
                catch(InvalidOperationException ex){room.Status=ex.Message;}
                catch{room.Status="Experimental Kick reader unavailable. Check the chatroom ID and provider access.";}
            });
        }
        else if(readerBase!=null&&readerToken!=null)
        {
            _=Task.Run(async ()=>{
                while(!room.stop.IsCancellationRequested)
                {
                    try
                    {
                        using var req=new HttpRequestMessage(HttpMethod.Get,new Uri(readerBase,"/messages?channel="+Uri.EscapeDataString(account.Id)));
                        req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",readerToken);
                        using var response=await Http.SendAsync(req,room.stop.Token);
                        if(!response.IsSuccessStatusCode)throw new IOException();
                        if(response.Content.Headers.ContentLength>512*1024)throw new IOException();
                        var data=await response.Content.ReadAsByteArrayAsync(room.stop.Token);
                        if(data.Length>512*1024)throw new IOException();
                        using var doc=JsonDocument.Parse(data);
                        foreach(var line in doc.RootElement.GetProperty("messages").EnumerateArray().TakeLast(100))
                            room.Add(line.GetProperty("author").GetString()??"",line.GetProperty("text").GetString()??"",line.GetProperty("id").GetString());
                        room.Status="Kick chat reader connected · sending as "+account.Name;
                    }
                    catch when(room.stop.IsCancellationRequested){break;}
                    catch{room.Status="Kick reader unavailable; check the webhook URL, token and channel allowlist.";}
                    try{await Task.Delay(2500,room.stop.Token);}catch(OperationCanceledException){break;}
                }
            });
        }
        return room;
    }
    public async Task Send(string message)
    {
        message=message.Trim();
        if(!CanSend||stop.IsCancellationRequested)throw new InvalidOperationException("Chat is not connected.");
        if(message.Length is <1 or >200||message.Any(char.IsControl))throw new ArgumentException("Enter 1–200 characters, without line breaks.");
        if(!await writeGate.WaitAsync(0))throw new InvalidOperationException("Another chat message is being sent.");
        try
        {
            if(DateTimeOffset.UtcNow-lastSend<TimeSpan.FromSeconds(2))throw new InvalidOperationException("Please wait before sending another message.");
            lastSend=DateTimeOffset.UtcNow;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);timeout.CancelAfter(TimeSpan.FromSeconds(15));
            if(sendApi!=null)await sendApi(message,timeout.Token);
            else
            {
                var writer=irc??throw new InvalidOperationException("Twitch chat disconnected.");
                string login=Label[(Label.IndexOf(" — ",StringComparison.Ordinal)+3)..].ToLowerInvariant();
                await writer.WriteLineAsync(("PRIVMSG #"+login+" :"+message).AsMemory(),timeout.Token);
            }
            Add("You",message);
        }
        finally{writeGate.Release();}
    }
    public void Dispose(){if(Interlocked.Exchange(ref disposed,1)==0){CanSend=false;stop.Cancel();}}
}
