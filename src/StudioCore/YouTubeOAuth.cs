using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamSys32.Studio;

public sealed class YouTubeClientConfig
{
    public string ClientId { get; }
    internal string ClientSecret { get; }
    private YouTubeClientConfig(string id,string secret) { ClientId=id; ClientSecret=secret; }
    public static YouTubeClientConfig Parse(string json)
    {
        if(string.IsNullOrWhiteSpace(json)||json.Length>65536) throw new ArgumentException("Invalid desktop OAuth JSON.");
        using var doc=JsonDocument.Parse(json,new JsonDocumentOptions {MaxDepth=8});
        if(!doc.RootElement.TryGetProperty("installed",out var installed)||installed.ValueKind!=JsonValueKind.Object)
            throw new ArgumentException("Select Google OAuth Desktop app JSON, not web or service account credentials.");
        string id=installed.GetProperty("client_id").GetString()??"";
        string secret=installed.TryGetProperty("client_secret",out var s)?s.GetString()??"":"";
        if(!Regex.IsMatch(id,@"\A[A-Za-z0-9_-]{1,200}\.apps\.googleusercontent\.com\z")||
            secret.Length>512||secret.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='-'&&c!='_'))
            throw new ArgumentException("Invalid Google desktop client configuration.");
        return new(id,secret);
    }
}

public sealed class YouTubeStream
{
    public string Id {get;}
    public string Title {get;}
    public string Server {get;}
    public string Key {get;}
    public string Status {get;}
    internal YouTubeStream(string id,string title,string server,string key,string status)
    {Id=id;Title=title;Server=server;Key=key;Status=status;}
    public override string ToString()=>Title+" · "+Status;
}

public sealed record ChatLine(string Id,string Author,string Text);
public sealed record ChatPage(IReadOnlyList<ChatLine> Messages,string? NextPage,int PollMilliseconds);

public sealed record YouTubeBroadcast(string Id,string Title,string Status,string StreamId,string Privacy="unknown",bool MonitorStream=false)
{
    public override string ToString()=>Title+" · "+Status;
}

public sealed class YouTubeOAuth : IDisposable
{
    public const string Scope="https://www.googleapis.com/auth/youtube.force-ssl";
    private static readonly HttpClient Http=new(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false}) {
        Timeout=TimeSpan.FromSeconds(20), MaxResponseContentBufferSize=2*1024*1024
    };
    private string? accessToken;
    private readonly DateTimeOffset expires;
    private YouTubeOAuth(string token,int seconds) { accessToken=token;expires=DateTimeOffset.UtcNow.AddSeconds(seconds); }
    public bool IsConnected=>accessToken!=null && DateTimeOffset.UtcNow<expires;
    public void Dispose()=>accessToken=null;
    public static string Base64Url(byte[] bytes)=>Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');
    public static string Challenge(string verifier)=>Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    private static string Query(IEnumerable<KeyValuePair<string,string>> values)=>string.Join("&",values.Select(p=>Uri.EscapeDataString(p.Key)+"="+Uri.EscapeDataString(p.Value)));

    // No endpoint from an imported file is trusted. Browser and token URLs are fixed.
    public static async Task<YouTubeOAuth> Connect(YouTubeClientConfig config,Action<string> openBrowser,CancellationToken cancellation)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var ct=timeout.Token;
        var verifier=Base64Url(RandomNumberGenerator.GetBytes(48));
        var state=Base64Url(RandomNumberGenerator.GetBytes(32));
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start(4);
        try
        {
            int port=((IPEndPoint)listener.LocalEndpoint).Port;
            var redirect=$"http://127.0.0.1:{port}/";
            var parameters=new Dictionary<string,string> {
                ["client_id"]=config.ClientId,["redirect_uri"]=redirect,["response_type"]="code",
                ["scope"]=Scope,["state"]=state,["code_challenge"]=Challenge(verifier),
                ["code_challenge_method"]="S256",["access_type"]="online",["prompt"]="select_account"
            };
            openBrowser("https://accounts.google.com/o/oauth2/v2/auth?"+Query(parameters));
            string code;
            while(true)
            {
                using var peer=await listener.AcceptTcpClientAsync(ct);
                using var requestTimeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                requestTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    using var stream=peer.GetStream();
                    string header=await ReadHeader(stream,requestTimeout.Token);
                    var first=header.Split("\r\n",StringSplitOptions.None)[0].Split(' ');
                    string? target=first.Length==3&&first[0]=="GET"?first[1]:null;
                    var result=ParseCallback(target,state);
                    if(result.ValidState && result.Error)
                    {
                        await Reply(stream,"Authorization was declined. Return to Stream-sys32.",true,requestTimeout.Token);
                        throw new UnauthorizedAccessException("Google authorization was declined.");
                    }
                    if(result.ValidState && result.Code!=null)
                    {
                        code=result.Code;
                        await Reply(stream,"Authorization response received. Return to Stream-sys32.",true,requestTimeout.Token);
                        break;
                    }
                    await Reply(stream,"Invalid or expired authorization request.",false,requestTimeout.Token);
                }
                catch(OperationCanceledException) when(!ct.IsCancellationRequested) {}
                catch(IOException) when(!ct.IsCancellationRequested) {}
            }
            listener.Stop();
            var form=new Dictionary<string,string> {
                ["code"]=code,["client_id"]=config.ClientId,["redirect_uri"]=redirect,
                ["grant_type"]="authorization_code",["code_verifier"]=verifier
            };
            if(config.ClientSecret.Length>0) form["client_secret"]=config.ClientSecret;
            using var body=new FormUrlEncodedContent(form);
            using var response=await Http.PostAsync("https://oauth2.googleapis.com/token",body,ct);
            if(!response.IsSuccessStatusCode) throw new InvalidOperationException($"Google token exchange failed (HTTP {(int)response.StatusCode}). Check the desktop client configuration.");
            using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root=json.RootElement;
            var token=root.GetProperty("access_token").GetString()??"";
            var seconds=root.GetProperty("expires_in").GetInt32();
            if(token.Length is <16 or >8192 || seconds is <1 or >86400 || token.Any(c=>c<=32||c>126))
                throw new InvalidOperationException("Invalid token response.");
            return new(token,seconds);
        }
        finally {listener.Stop();}
    }

    public static (bool ValidState,string? Code,bool Error) ParseCallback(string? target,string state)
    {
        if(target==null||target.Length>8192||!target.StartsWith("/?",StringComparison.Ordinal)||target.Contains('#')) return (false,null,false);
        var query=new Dictionary<string,string>(StringComparer.Ordinal);
        try
        {
            foreach(var pair in target[2..].Split('&'))
            {
                var kv=pair.Split('=',2);
                if(kv.Length!=2||!query.TryAdd(Uri.UnescapeDataString(kv[0].Replace('+',' ')),Uri.UnescapeDataString(kv[1].Replace('+',' ')))) return (false,null,false);
            }
        }
        catch(FormatException){return (false,null,false);}
        if(!query.TryGetValue("state",out var actual)||actual.Length!=state.Length||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(actual),Encoding.UTF8.GetBytes(state))) return (false,null,false);
        if(query.ContainsKey("error")) return (true,null,true);
        if(!query.TryGetValue("code",out var code)||code.Length is <1 or >4096||code.Any(char.IsControl)) return (false,null,false);
        return (true,code,false);
    }
    internal static async Task<string> ReadHeader(NetworkStream stream,CancellationToken ct)
    {
        var data=new byte[16384];int count=0;
        while(count<data.Length)
        {
            int n=await stream.ReadAsync(data.AsMemory(count,1),ct);
            if(n==0)throw new IOException();
            count++;
            if(count>=4&&data[count-4]==13&&data[count-3]==10&&data[count-2]==13&&data[count-1]==10)
                return Encoding.ASCII.GetString(data,0,count);
        }
        throw new IOException("Header too large.");
    }
    internal static async Task Reply(NetworkStream stream,string text,bool ok,CancellationToken ct)
    {
        var body=Encoding.UTF8.GetBytes(text);
        var headers=Encoding.ASCII.GetBytes($"HTTP/1.1 {(ok?"200 OK":"400 Bad Request")}\r\nContent-Type: text/plain; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(headers,ct);await stream.WriteAsync(body,ct);await stream.FlushAsync(ct);
    }
    private async Task<JsonDocument> Get(string path,CancellationToken ct)
    {
        var token=accessToken;
        if(token==null||!IsConnected)throw new InvalidOperationException("Session expired. Sign in again.");
        using var request=new HttpRequestMessage(HttpMethod.Get,"https://youtube.googleapis.com/youtube/v3/"+path);
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        using var response=await Http.SendAsync(request,ct);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException($"YouTube API request failed (HTTP {(int)response.StatusCode}). Verify API access, quota and channel live eligibility.");
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }
    private async Task<JsonDocument> Write(string path,object? body,CancellationToken ct)
    {
        var token=accessToken;
        if(token==null||!IsConnected)throw new InvalidOperationException("Session expired. Sign in again.");
        using var request=new HttpRequestMessage(HttpMethod.Post,"https://youtube.googleapis.com/youtube/v3/"+path);
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        if(body!=null)request.Content=new StringContent(JsonSerializer.Serialize(body),Encoding.UTF8,"application/json");
        using var response=await Http.SendAsync(request,ct);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException($"YouTube rejected the operation (HTTP {(int)response.StatusCode}). Check broadcast state, ingest health and permissions.");
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }
    private static YouTubeBroadcast Broadcast(JsonElement item)
    {
        var details=item.GetProperty("contentDetails");
        return new(item.GetProperty("id").GetString()??"",
            Clean(item.GetProperty("snippet").GetProperty("title").GetString(),"YouTube broadcast"),
            item.GetProperty("status").GetProperty("lifeCycleStatus").GetString()??"unknown",
            details.TryGetProperty("boundStreamId",out var bound)?bound.GetString()??"":"",
            item.GetProperty("status").TryGetProperty("privacyStatus",out var privacy)?privacy.GetString()??"unknown":"unknown",
            details.TryGetProperty("monitorStream",out var monitor)&&monitor.TryGetProperty("enableMonitorStream",out var enabled)&&enabled.ValueKind==JsonValueKind.True);
    }
    public async Task<IReadOnlyList<YouTubeBroadcast>> Broadcasts(CancellationToken ct)
    {
        var list=new List<YouTubeBroadcast>();
        foreach(var state in new[]{"active","upcoming","completed"})
        {
            string page="";
            for(int i=0;i<4;i++)
            {
                using var doc=await Get("liveBroadcasts?part=snippet,status,contentDetails&broadcastStatus="+state+"&broadcastType=all&maxResults=50"+(page.Length>0?"&pageToken="+Uri.EscapeDataString(page):""),ct);
                foreach(var item in doc.RootElement.GetProperty("items").EnumerateArray())list.Add(Broadcast(item));
                page=doc.RootElement.TryGetProperty("nextPageToken",out var next)?next.GetString()??"":"";
                if(page.Length==0)break;
            }
        }
        return list.DistinctBy(b=>b.Id).ToArray();
    }
    public async Task<YouTubeStream> CreateStream(string title,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(title)||title.Length>100)throw new ArgumentException("Enter a stream title of up to 100 characters.");
        using var doc=await Write("liveStreams?part=snippet,cdn,contentDetails,status",new {
            snippet=new {title=title.Trim()},
            cdn=new {ingestionType="rtmp",resolution="variable",frameRate="variable"},
            contentDetails=new {isReusable=false}
        },ct);
        var item=doc.RootElement;
        var info=item.GetProperty("cdn").GetProperty("ingestionInfo");
        var server=info.GetProperty("rtmpsIngestionAddress").GetString();
        var key=info.GetProperty("streamName").GetString();
        var id=item.GetProperty("id").GetString();
        if(!SafeIngest(server)||string.IsNullOrEmpty(key)||key.Length>512||key.Any(ch=>ch<33||ch>126)||string.IsNullOrWhiteSpace(id))
            throw new InvalidOperationException("YouTube did not return a usable secure ingest endpoint.");
        return new YouTubeStream(id,title.Trim(),server!,key,"created");
    }
    public async Task<long?> ReadViewerCount(string id,CancellationToken ct)
    {
        using var doc=await Get("videos?part=liveStreamingDetails&id="+Uri.EscapeDataString(id),ct);
        var items=doc.RootElement.GetProperty("items");
        if(items.GetArrayLength()!=1||!items[0].TryGetProperty("liveStreamingDetails",out var details)||!details.TryGetProperty("concurrentViewers",out var viewers))return null;
        return long.TryParse(viewers.ToString(),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out long count)&&count>=0?count:null;
    }
    public async Task<YouTubeBroadcast> ReadBroadcast(string id,CancellationToken ct)
    {
        using var doc=await Get("liveBroadcasts?part=snippet,status,contentDetails&id="+Uri.EscapeDataString(id),ct);
        var items=doc.RootElement.GetProperty("items");
        if(items.GetArrayLength()!=1)throw new InvalidOperationException("YouTube broadcast unavailable.");
        return Broadcast(items[0]);
    }
    public async Task<YouTubeStream> ReadStream(string id,CancellationToken ct)
    {
        using var doc=await Get("liveStreams?part=snippet,cdn,status&id="+Uri.EscapeDataString(id),ct);
        var items=doc.RootElement.GetProperty("items");
        if(items.GetArrayLength()!=1)throw new InvalidOperationException("Bound ingest stream is not available to this account.");
        var item=items[0];var info=item.GetProperty("cdn").GetProperty("ingestionInfo");
        var endpoint=info.TryGetProperty("rtmpsIngestionAddress",out var secure)?secure.GetString():null;
        var key=info.GetProperty("streamName").GetString();
        if(!SafeIngest(endpoint)||string.IsNullOrEmpty(key)||key.Length>512||key.Any(ch=>ch<33||ch>126))
            throw new InvalidOperationException("The bound stream has no supported secure RTMPS endpoint.");
        var title=Clean(item.GetProperty("snippet").GetProperty("title").GetString(),"YouTube stream");
        var state=item.GetProperty("status").GetProperty("streamStatus").GetString()??"unknown";
        return new(id,title,endpoint!,key,state);
    }
    public async Task<YouTubeBroadcast> BindBroadcast(string broadcastId,string streamId,CancellationToken ct)
    {
        var current=await ReadBroadcast(broadcastId,ct);
        if(current.Status is not ("created" or "ready"))
            throw new InvalidOperationException("Only upcoming broadcasts can be bound or rebound.");
        if(current.StreamId==streamId)return current;
        using var bound=await Write("liveBroadcasts/bind?part=snippet,status,contentDetails&id="+Uri.EscapeDataString(broadcastId)+"&streamId="+Uri.EscapeDataString(streamId),null,ct);
        return Broadcast(bound.RootElement);
    }
    public async Task<YouTubeBroadcast> CreateBroadcast(string title,string privacy,string streamId,bool madeForKids,CancellationToken ct,string description="")
    {
        if(string.IsNullOrWhiteSpace(title)||title.Length>100||description.Length>5000||privacy is not ("private" or "unlisted" or "public")||string.IsNullOrWhiteSpace(streamId))
            throw new ArgumentException("Enter a title, privacy and existing stream.");
        using var doc=await Write("liveBroadcasts?part=snippet,status,contentDetails",new {
            snippet=new {title=title.Trim(),description,scheduledStartTime=DateTimeOffset.UtcNow.AddMinutes(1).ToString("O")},
            status=new {privacyStatus=privacy,selfDeclaredMadeForKids=madeForKids},
            contentDetails=new {enableAutoStart=false,enableAutoStop=false,monitorStream=new {enableMonitorStream=false}}
        },ct);
        var created=Broadcast(doc.RootElement);
        try
        {
            using var bound=await Write("liveBroadcasts/bind?part=snippet,status,contentDetails&id="+Uri.EscapeDataString(created.Id)+"&streamId="+Uri.EscapeDataString(streamId),null,ct);
            return Broadcast(bound.RootElement);
        }
        catch(InvalidOperationException){throw new InvalidOperationException("Broadcast created but binding failed. Refresh broadcasts before retrying.");}
    }
    public async Task<YouTubeBroadcast> Transition(string id,string state,CancellationToken ct)
    {
        if(state is not ("live" or "complete" or "testing"))throw new ArgumentException("Unsupported broadcast transition.");
        using var doc=await Write("liveBroadcasts/transition?part=snippet,status,contentDetails&id="+Uri.EscapeDataString(id)+"&broadcastStatus="+state,null,ct);
        return Broadcast(doc.RootElement);
    }
    public async Task SetThumbnail(string videoId,byte[] data,CancellationToken ct)
    {
        if(!Regex.IsMatch(videoId,@"\A[A-Za-z0-9_-]{1,128}\z")||data.Length is <8 or >2000000)
            throw new ArgumentException("Choose a JPEG or PNG thumbnail smaller than 2 MB.");
        string? mime=data.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})?"image/png":
            data[0]==255&&data[1]==216&&data[2]==255?"image/jpeg":null;
        if(mime==null)throw new ArgumentException("Only JPEG and PNG images are supported.");
        var token=accessToken;
        if(token==null||!IsConnected)throw new InvalidOperationException("Session expired. Sign in again.");
        using var request=new HttpRequestMessage(HttpMethod.Post,"https://youtube.googleapis.com/upload/youtube/v3/thumbnails/set?uploadType=media&videoId="+Uri.EscapeDataString(videoId));
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        request.Content=new ByteArrayContent(data);
        request.Content.Headers.ContentType=new MediaTypeHeaderValue(mime);
        using var response=await Http.SendAsync(request,ct);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException($"Thumbnail upload rejected (HTTP {(int)response.StatusCode}). Check custom thumbnail eligibility and permissions.");
    }
    public async Task<string> LiveChatId(string broadcastId,CancellationToken ct)
    {
        using var doc=await Get("liveBroadcasts?part=snippet&id="+Uri.EscapeDataString(broadcastId),ct);
        var items=doc.RootElement.GetProperty("items");
        if(items.GetArrayLength()!=1||!items[0].GetProperty("snippet").TryGetProperty("liveChatId",out var chat))
            throw new InvalidOperationException("The selected broadcast has no accessible live chat.");
        return chat.GetString()??throw new InvalidOperationException("Live chat unavailable.");
    }
    public async Task<ChatPage> ReadChat(string id,string? page,CancellationToken ct)
    {
        using var doc=await Get("liveChat/messages?part=snippet,authorDetails&maxResults=200&liveChatId="+Uri.EscapeDataString(id)+(page==null?"":"&pageToken="+Uri.EscapeDataString(page)),ct);
        var root=doc.RootElement;
        var messages=new List<ChatLine>();
        foreach(var item in root.GetProperty("items").EnumerateArray())
        {
            var snippet=item.GetProperty("snippet");
            if(!snippet.TryGetProperty("displayMessage",out var message)||!item.TryGetProperty("authorDetails",out var author))continue;
            messages.Add(new ChatLine(item.GetProperty("id").GetString()??"",author.GetProperty("displayName").GetString()??"",message.GetString()??""));
        }
        return new ChatPage(messages,root.GetProperty("nextPageToken").GetString(),Math.Max(2000,root.GetProperty("pollingIntervalMillis").GetInt32()));
    }
    public async Task SendChat(string id,string message,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(message)||message.Length>200)throw new ArgumentException("Enter a message of up to 200 characters.");
        using var doc=await Write("liveChat/messages?part=snippet",new {snippet=new {liveChatId=id,type="textMessageEvent",textMessageDetails=new {messageText=message}}},ct);
    }
    public async Task<string> ChannelTitle(CancellationToken ct)
    {
        using var doc=await Get("channels?part=snippet&mine=true&maxResults=50",ct);
        var items=doc.RootElement.GetProperty("items");
        if(items.GetArrayLength()!=1)throw new InvalidOperationException("Choose one YouTube channel in Google's account chooser.");
        return Clean(items[0].GetProperty("snippet").GetProperty("title").GetString(),"YouTube channel");
    }
    private static string Clean(string? text,string fallback)
    {
        var value=new string((text??"").Where(c=>!char.IsControl(c)).Take(100).ToArray()).Trim();
        return value.Length==0?fallback:value;
    }
    public static bool SafeIngest(string? raw)
    {
        return Uri.TryCreate(raw,UriKind.Absolute,out var uri)&&uri.Scheme=="rtmps"&&
            uri.HostNameType==UriHostNameType.Dns&&
            (uri.IdnHost.Equals("rtmps.youtube.com",StringComparison.OrdinalIgnoreCase)||uri.IdnHost.EndsWith(".rtmps.youtube.com",StringComparison.OrdinalIgnoreCase))&&
            uri.Port is -1 or 443&&uri.AbsolutePath.Trim('/')=="live2"&&
            uri.UserInfo.Length==0&&uri.Query.Length==0&&uri.Fragment.Length==0;
    }
    public async Task<IReadOnlyDictionary<string,string>> ReadIngestHealth(IEnumerable<string> ids,CancellationToken ct)
    {
        var requested=ids.Distinct(StringComparer.Ordinal).ToArray();
        if(requested.Length is <1 or >16||requested.Any(id=>id.Length is <1 or >128||!id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-'||c=='_')))throw new ArgumentException("Invalid stream IDs.");
        using var doc=await Get("liveStreams?part=status&id="+Uri.EscapeDataString(string.Join(",",requested)),ct);
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var item in doc.RootElement.GetProperty("items").EnumerateArray())
        {
            string id=item.GetProperty("id").GetString()??"";
            if(!requested.Contains(id))continue;
            var state=item.GetProperty("status");
            string status=state.GetProperty("streamStatus").GetString()??"";
            string quality=state.TryGetProperty("healthStatus",out var health)&&health.TryGetProperty("status",out var code)?code.GetString()??"":"";
            if(quality is not ("good" or "ok" or "bad" or "noData"))quality="unknown";
            result[id]=status switch
            {
                "active"=>"YouTube ingest receiving data · health "+quality,
                "inactive"=>"YouTube ingest inactive (not receiving data)",
                "ready"=>"YouTube ingest ready; receiving data not confirmed",
                _=>"YouTube ingest status unavailable"
            };
        }
        return result;
    }
    public async Task<IReadOnlyList<YouTubeStream>> Streams(CancellationToken ct)
    {
        var streams=new List<YouTubeStream>();
        string page="";
        for(int i=0;i<4;i++)
        {
            using var doc=await Get("liveStreams?part=snippet,cdn,status&mine=true&maxResults=50"+(page.Length>0?"&pageToken="+Uri.EscapeDataString(page):""),ct);
            foreach(var item in doc.RootElement.GetProperty("items").EnumerateArray())
            {
                if(!item.TryGetProperty("cdn",out var cdn)||!cdn.TryGetProperty("ingestionInfo",out var info)||
                    !info.TryGetProperty("rtmpsIngestionAddress",out var endpoint)||!info.TryGetProperty("streamName",out var keyNode))continue;
                var server=endpoint.GetString();var key=keyNode.GetString();
                if(!SafeIngest(server)||string.IsNullOrEmpty(key)||key.Length>512||key.Any(c=>c<33||c>126))continue;
                var id=item.GetProperty("id").GetString()??"";
                if(id.Length==0)continue;
                var title=Clean(item.GetProperty("snippet").GetProperty("title").GetString(),"YouTube stream");
                var status=item.TryGetProperty("status",out var st)&&st.TryGetProperty("streamStatus",out var ss)?Clean(ss.GetString(),"unknown"):"unknown";
                streams.Add(new(id,title,server!,key,status));
            }
            page=doc.RootElement.TryGetProperty("nextPageToken",out var next)?next.GetString()??"":"";
            if(page.Length==0)break;
        }
        return streams;
    }
}
