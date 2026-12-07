using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamSys32.Studio;

public sealed class PlatformAccount
{
    public string Platform {get;}
    public string Id {get;}
    public string Name {get;}
    public string? ChannelSlug {get;}
    public string Server {get;}
    public string Key {get;}
    internal string? ChatToken {get;private set;}
    internal string ClientId {get;}
    public DateTimeOffset Expires {get;}
    internal PlatformAccount(string platform,string id,string name,string server,string key,string token,int seconds,string? channelSlug=null,string clientId="")
    {Platform=platform;Id=id;Name=name;Server=server;Key=key;ChatToken=token;ChannelSlug=channelSlug;ClientId=clientId;Expires=DateTimeOffset.UtcNow.AddSeconds(seconds);}
    public void Disconnect()=>ChatToken=null;
    public string RequireChatToken()=>ChatToken!=null&&DateTimeOffset.UtcNow<Expires?ChatToken:throw new InvalidOperationException("Account authorization expired; reconnect before using chat.");
    public override string ToString()=>Platform+" — "+Name;
}
public static class PlatformOAuth
{
    private static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
    {Timeout=TimeSpan.FromSeconds(20),MaxResponseContentBufferSize=2*1024*1024};
    public const string TwitchRedirect="http://localhost:53681/";
    public const string KickRedirect="http://localhost:53682/";
    private static string Query(Dictionary<string,string> fields)=>string.Join("&",fields.Select(p=>Uri.EscapeDataString(p.Key)+"="+Uri.EscapeDataString(p.Value)));
    private static bool Credential(string s)=>Regex.IsMatch(s,@"\A[A-Za-z0-9_-]{1,512}\z");
    public static bool SafeIngest(string? value,bool kick)
    {
        if(!Uri.TryCreate(value,UriKind.Absolute,out var uri)||uri.Scheme!="rtmps"||uri.HostNameType!=UriHostNameType.Dns||
           uri.Port is not (-1 or 443)||uri.UserInfo.Length!=0||uri.Query.Length!=0||uri.Fragment.Length!=0||
           uri.AbsolutePath.Length>256)return false;
        string h=uri.IdnHost;
        return kick?(Regex.IsMatch(h,@"\A[a-z0-9-]+\.global-contribute\.live-video\.net\z",RegexOptions.IgnoreCase)&&uri.AbsolutePath.Trim('/')=="app")||
            (h.Equals("stream.kick.com",StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(uri.AbsolutePath,@"\A/[A-Za-z0-9_-]{1,128}/?\z")):
            h.Equals("ingest.global-contribute.live-video.net",StringComparison.OrdinalIgnoreCase)&&uri.AbsolutePath.Trim('/')=="app";
    }
    private static string String(JsonElement item,string key)=>item.GetProperty(key).GetString()??"";
    private static string Clean(string value)=>new string(value.Where(c=>!char.IsControl(c)).Take(100).ToArray()).Trim();
    private static async Task<JsonDocument> Get(string url,string token,string? clientId,CancellationToken ct,bool validate=false)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,url);
        request.Headers.Authorization=new AuthenticationHeaderValue(validate?"OAuth":"Bearer",token);
        if(clientId!=null)request.Headers.Add("Client-Id",clientId);
        using var response=await Http.SendAsync(request,ct);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException("Platform API request failed (HTTP "+(int)response.StatusCode+"). Check permissions and channel eligibility.");
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }
    public static async Task<long?> ReadViewerCount(PlatformAccount account,CancellationToken ct)
    {
        if(account.Platform=="Twitch")
        {
            using var doc=await Get("https://api.twitch.tv/helix/streams?user_id="+Uri.EscapeDataString(account.Id),account.RequireChatToken(),account.ClientId,ct);
            foreach(var item in doc.RootElement.GetProperty("data").EnumerateArray())
                if(String(item,"user_id")==account.Id&&String(item,"type")=="live"&&item.TryGetProperty("viewer_count",out var count)&&count.TryGetInt64(out long n)&&n>=0)return n;
        }
        if(account.Platform=="Kick")
        {
            using var doc=await Get("https://api.kick.com/public/v1/channels?broadcaster_user_id="+Uri.EscapeDataString(account.Id),account.RequireChatToken(),null,ct);
            foreach(var item in doc.RootElement.GetProperty("data").EnumerateArray())
                if(item.GetProperty("broadcaster_user_id").ToString()==account.Id&&item.TryGetProperty("stream",out var stream)&&stream.ValueKind==JsonValueKind.Object&&stream.TryGetProperty("is_live",out var live)&&live.ValueKind==JsonValueKind.True&&stream.TryGetProperty("viewer_count",out var count)&&count.TryGetInt64(out long n)&&n>=0)return n;
        }
        return null;
    }
    public static async Task<string> ReadLiveStatus(PlatformAccount account,CancellationToken ct)
    {
        if(account.Platform=="Twitch")
        {
            using var doc=await Get("https://api.twitch.tv/helix/streams?user_id="+Uri.EscapeDataString(account.Id),account.RequireChatToken(),account.ClientId,ct);
            bool live=doc.RootElement.GetProperty("data").EnumerateArray().Any(x=>String(x,"user_id")==account.Id&&String(x,"type")=="live");
            return live?"Twitch reports channel live (not ingest confirmation)":"Twitch reports channel not live";
        }
        if(account.Platform=="Kick")
        {
            using var doc=await Get("https://api.kick.com/public/v1/channels?broadcaster_user_id="+Uri.EscapeDataString(account.Id),account.RequireChatToken(),null,ct);
            var item=doc.RootElement.GetProperty("data").EnumerateArray().Single();
            if(item.GetProperty("broadcaster_user_id").ToString()!=account.Id)throw new InvalidOperationException("Account mismatch.");
            if(!item.TryGetProperty("stream",out var stream)||stream.ValueKind!=JsonValueKind.Object||!stream.TryGetProperty("is_live",out var live)||live.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return "Kick channel status unavailable";
            return live.GetBoolean()?"Kick reports channel live (not ingest confirmation)":"Kick reports channel not live";
        }
        return "Provider status unavailable";
    }
    public static async Task<PlatformAccount> Connect(bool kick,string clientId,string? personalSecret,Action<string> openBrowser,CancellationToken cancellation,Uri? kickBackend=null,bool requestKickEvents=false)
    {
        if(kickBackend!=null&&(!kick||kickBackend.Scheme!="https"||kickBackend.UserInfo.Length!=0||kickBackend.AbsolutePath!="/"||kickBackend.Query.Length!=0||kickBackend.Fragment.Length!=0))throw new ArgumentException("Invalid Kick OAuth backend origin.");
        if(!Credential(clientId)||(kick&&kickBackend==null&&(personalSecret==null||!Credential(personalSecret))))
            throw new ArgumentException("Enter valid developer application credentials.");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));var ct=timeout.Token;
        string redirect=kick?KickRedirect:TwitchRedirect;
        string verifier=YouTubeOAuth.Base64Url(RandomNumberGenerator.GetBytes(48)),state=YouTubeOAuth.Base64Url(RandomNumberGenerator.GetBytes(32));
        var listener=new TcpListener(IPAddress.Loopback,kick?53682:53681);
        listener.Server.ExclusiveAddressUse=true;
        listener.Start(4);
        string code;
        try
        {
            var parameters=new Dictionary<string,string>{
                ["client_id"]=clientId,["redirect_uri"]=redirect,["response_type"]="code",["state"]=state,
                ["scope"]=kick?("user:read channel:read streamkey:read chat:write"+(requestKickEvents?" events:subscribe":"")):"channel:read:stream_key chat:read chat:edit",
                ["code_challenge"]=YouTubeOAuth.Challenge(verifier),["code_challenge_method"]="S256"
            };
            if(!kick)parameters["force_verify"]="true";
            openBrowser((kick?"https://id.kick.com/oauth/authorize":"https://id.twitch.tv/oauth2/authorize")+"?"+Query(parameters));
            while(true)
            {
                using var peer=await listener.AcceptTcpClientAsync(ct);
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    using var stream=peer.GetStream();
                    string header=await YouTubeOAuth.ReadHeader(stream,deadline.Token);
                    var first=header.Split("\r\n")[0].Split(' ');
                    var result=YouTubeOAuth.ParseCallback(first.Length==3&&first[0]=="GET"?first[1]:null,state);
                    if(result.ValidState&&result.Error){await YouTubeOAuth.Reply(stream,"Authorization declined.",true,deadline.Token);throw new UnauthorizedAccessException();}
                    if(result.ValidState&&result.Code!=null){code=result.Code;await YouTubeOAuth.Reply(stream,"Return to Stream-sys32.",true,deadline.Token);break;}
                    await YouTubeOAuth.Reply(stream,"Invalid request.",false,deadline.Token);
                }
                catch(IOException) when(!ct.IsCancellationRequested){}
                catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
            }
        }
        finally{listener.Stop();}
        var form=new Dictionary<string,string>{{"client_id",clientId},{"redirect_uri",redirect},{"code",code},{"code_verifier",verifier},{"grant_type","authorization_code"}};
        if(kick&&kickBackend==null)form["client_secret"]=personalSecret!;
        using var body=new FormUrlEncodedContent(form);
        string endpoint=kickBackend!=null?new Uri(kickBackend,"/oauth/token").AbsoluteUri:kick?"https://id.kick.com/oauth/token":"https://id.twitch.tv/oauth2/token";
        using var response=await Http.PostAsync(endpoint,body,ct);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException("Token exchange failed (HTTP "+(int)response.StatusCode+"). Verify application type and registered callback.");
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        string token=String(json.RootElement,"access_token");
        if(token.Length is <16 or >8192||token.Any(c=>c<=32||c>126))throw new InvalidOperationException("Invalid token response.");
        string id,name,key,server;string? slug=null;
        if(!kick)
        {
            using var validated=await Get("https://id.twitch.tv/oauth2/validate",token,null,ct,true);
            var v=validated.RootElement;
            if(String(v,"client_id")!=clientId||!v.GetProperty("scopes").EnumerateArray().Any(x=>x.GetString()=="channel:read:stream_key"))throw new InvalidOperationException("Twitch authorization did not grant the required scope.");
            id=String(v,"user_id");name=String(v,"login");
            using var data=await Get("https://api.twitch.tv/helix/streams/key?broadcaster_id="+Uri.EscapeDataString(id),token,clientId,ct);
            key=String(data.RootElement.GetProperty("data")[0],"stream_key");
            server="rtmps://ingest.global-contribute.live-video.net/app";
        }
        else
        {
            using var users=await Get("https://api.kick.com/public/v1/users",token,null,ct);
            var user=users.RootElement.GetProperty("data").EnumerateArray().Single();
            id=user.GetProperty("user_id").GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture);name=String(user,"name");
            using var channels=await Get("https://api.kick.com/public/v1/channels?broadcaster_user_id="+Uri.EscapeDataString(id),token,null,ct);
            var channel=channels.RootElement.GetProperty("data").EnumerateArray().Single();
            if(channel.GetProperty("broadcaster_user_id").GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture)!=id)throw new InvalidOperationException("Channel identity mismatch.");
            if(channel.TryGetProperty("slug",out var channelSlug)&&channelSlug.ValueKind==JsonValueKind.String&&KickDirectChat.ValidSlug(channelSlug.GetString()))slug=channelSlug.GetString();
            var stream=channel.GetProperty("stream");key=String(stream,"key");server=String(stream,"url").TrimEnd('/');
            if(Uri.TryCreate(server,UriKind.Absolute,out var uri)&&uri.AbsolutePath=="/")server+="/app";
        }
        if(!SafeIngest(server,kick)||key.Length is <1 or >512||key.Any(c=>c<33||c>126)||id.Length==0||Clean(name).Length==0)
            throw new InvalidOperationException("No compatible secure ingest credentials were returned. Check creator access or use manual destination setup.");
        // Keep the short-lived user token in memory for live chat; never persist it.
        int seconds=json.RootElement.TryGetProperty("expires_in",out var expiry)&&expiry.TryGetInt32(out int ttl)?Math.Clamp(ttl,1,86400):3600;
        return new PlatformAccount(kick?"Kick":"Twitch",id,Clean(name),server,key,token,seconds,slug,clientId);
    }
}
