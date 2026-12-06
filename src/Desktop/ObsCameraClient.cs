using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StreamSys32.Desktop;

internal sealed record CameraPlacement(string Scene, string Source, int ItemId, bool Visible)
{
    public override string ToString() => $"{Scene} — {Source} (#{ItemId})";
}
internal sealed record CameraFilter(string Name, bool Enabled)
{
    public override string ToString() => Name;
}

internal sealed class ObsCameraClient : IDisposable
{
    private readonly ClientWebSocket socket = new();
    private readonly CancellationToken token;
    private ObsCameraClient(CancellationToken token) { this.token = token; socket.Options.Proxy = null; }
    internal static string Authenticate(string password,string salt,string challenge)
    {
        static string Hash(string value) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        return Hash(Hash(password+salt)+challenge);
    }
    public static async Task<ObsCameraClient> Connect(int port,string password,CancellationToken token)
    {
        if(port is <1 or >65535) throw new ArgumentException("Invalid OBS port.");
        var client=new ObsCameraClient(token);
        try
        {
            // Control connection is strictly local; no streaming or game network settings are changed.
            await client.socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"),token);
            var hello=await client.Receive();
            if(hello.GetProperty("op").GetInt32()!=0) throw new IOException("Unexpected OBS handshake.");
            var data=hello.GetProperty("d");
            var identify=new Dictionary<string,object> { ["rpcVersion"]=1,["eventSubscriptions"]=0 };
            if(data.TryGetProperty("authentication",out var auth))
                identify["authentication"]=Authenticate(password,auth.GetProperty("salt").GetString()!,auth.GetProperty("challenge").GetString()!);
            await client.Send(new {op=1,d=identify});
            if((await client.Receive()).GetProperty("op").GetInt32()!=2) throw new IOException("OBS authentication failed.");
            return client;
        }
        catch { client.Dispose(); throw; }
    }
    private async Task Send(object value)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value);
        await socket.SendAsync(bytes.AsMemory(),WebSocketMessageType.Text,true,token);
    }
    private async Task<JsonElement> Receive()
    {
        using var memory=new MemoryStream();
        byte[] buffer=new byte[8192];
        while(true)
        {
            var result=await socket.ReceiveAsync(buffer.AsMemory(),token);
            if(result.MessageType!=WebSocketMessageType.Text) throw new IOException("OBS connection closed or sent invalid data.");
            if(memory.Length+result.Count>4_194_304) throw new IOException("OBS response too large.");
            memory.Write(buffer,0,result.Count);
            if(result.EndOfMessage) break;
        }
        using var doc=JsonDocument.Parse(memory.ToArray(),new JsonDocumentOptions {MaxDepth=32});
        return doc.RootElement.Clone();
    }
    private async Task<JsonElement> Request(string type,object? payload=null)
    {
        string id=Guid.NewGuid().ToString("N");
        await Send(new {op=6,d=new {requestType=type,requestId=id,requestData=payload??new {}}});
        while(true)
        {
            var message=await Receive();
            if(message.GetProperty("op").GetInt32()!=7) continue;
            var data=message.GetProperty("d");
            if(data.GetProperty("requestId").GetString()!=id) continue;
            if(!data.GetProperty("requestStatus").GetProperty("result").GetBoolean())
                throw new IOException("OBS rejected "+type+".");
            return data.TryGetProperty("responseData",out var response)?response:default;
        }
    }
    public async Task<IReadOnlyList<CameraPlacement>> Cameras()
    {
        var result=new List<CameraPlacement>();
        var visited=new HashSet<string>(StringComparer.Ordinal);
        async Task Walk(string scene,bool group,int depth)
        {
            if(depth>8 || !visited.Add(scene)) return;
            if(visited.Count>256) throw new IOException("Too many scenes or groups.");
            var items=await Request(group?"GetGroupSceneItemList":"GetSceneItemList",new {sceneName=scene});
            foreach(var item in items.GetProperty("sceneItems").EnumerateArray())
            {
                var name=item.GetProperty("sourceName").GetString()!;
                if(item.TryGetProperty("isGroup",out var g) && g.ValueKind==JsonValueKind.True)
                { await Walk(name,true,depth+1); continue; }
                // Include all directly selectable placements: cameras can be virtual devices, NDI, browser sources, etc.
                result.Add(new CameraPlacement(scene,name,item.GetProperty("sceneItemId").GetInt32(),item.GetProperty("sceneItemEnabled").GetBoolean()));
            }
        }
        var scenes=await Request("GetSceneList");
        foreach(var scene in scenes.GetProperty("scenes").EnumerateArray()) await Walk(scene.GetProperty("sceneName").GetString()!,false,0);
        return result.OrderBy(p=>p.Scene).ThenBy(p=>p.Source).ThenBy(p=>p.ItemId).ToArray();
    }
    public async Task<IReadOnlyList<CameraFilter>> Filters(string source)
    {
        var data=await Request("GetSourceFilterList",new {sourceName=source});
        return data.GetProperty("filters").EnumerateArray().Select(f=>new CameraFilter(f.GetProperty("filterName").GetString()!,f.GetProperty("filterEnabled").GetBoolean())).ToArray();
    }
    private async Task VerifyPlacement(CameraPlacement placement)
    {
        var data=await Request("GetSceneItemSource",new {sceneName=placement.Scene,sceneItemId=placement.ItemId});
        if(data.GetProperty("sourceName").GetString()!=placement.Source) throw new IOException("Camera placement changed. Reload sources.");
    }
    public async Task<bool> Visible(CameraPlacement placement)
    {
        await VerifyPlacement(placement);
        var data=await Request("GetSceneItemEnabled",new {sceneName=placement.Scene,sceneItemId=placement.ItemId});
        return data.GetProperty("sceneItemEnabled").GetBoolean();
    }
    public async Task<bool> SetVisible(CameraPlacement placement,bool visible)
    {
        await VerifyPlacement(placement);
        await Request("SetSceneItemEnabled",new {sceneName=placement.Scene,sceneItemId=placement.ItemId,sceneItemEnabled=visible});
        return await Visible(placement);
    }
    public async Task<bool> FilterEnabled(string source,string filter)
    {
        var data=await Request("GetSourceFilter",new {sourceName=source,filterName=filter});
        return data.GetProperty("filterEnabled").GetBoolean();
    }
    public async Task<bool> SetFilter(string source,string filter,bool enabled)
    {
        await Request("SetSourceFilterEnabled",new {sourceName=source,filterName=filter,filterEnabled=enabled});
        return await FilterEnabled(source,filter);
    }
    public async Task<(string Current, string[] Scenes)> ProgramScenes()
    {
        var data = await Request("GetSceneList");
        var scenes = data.GetProperty("scenes").EnumerateArray().Select(x=>x.GetProperty("sceneName").GetString()!)
            .Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToArray();
        if (scenes.Length > 256) throw new IOException("Too many OBS scenes.");
        return (data.GetProperty("currentProgramSceneName").GetString() ?? "", scenes);
    }
    public async Task<string> SwitchProgramScene(string scene)
    {
        await Request("SetCurrentProgramScene",new {sceneName=scene});
        var state=await Request("GetCurrentProgramScene");
        return state.GetProperty("currentProgramSceneName").GetString() ?? "";
    }
    public async Task<string[]> Inputs()
    {
        var data=await Request("GetInputList");
        var names=data.GetProperty("inputs").EnumerateArray().Select(x=>x.GetProperty("inputName").GetString()!)
            .Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToArray();
        if (names.Length>256) throw new IOException("Too many OBS inputs.");
        return names;
    }
    public async Task<(bool Muted,double Volume)> AudioState(string input)
    {
        var mute=await Request("GetInputMute",new {inputName=input});
        var volume=await Request("GetInputVolume",new {inputName=input});
        double multiplier=volume.GetProperty("inputVolumeMul").GetDouble();
        if (!double.IsFinite(multiplier) || multiplier<0) throw new IOException("Invalid OBS volume.");
        return (mute.GetProperty("inputMuted").GetBoolean(),multiplier);
    }
    public async Task SetAudioMuted(string input,bool muted)
    {
        await Request("SetInputMute",new {inputName=input,inputMuted=muted});
    }
    public async Task SetAudioVolume(string input,double multiplier)
    {
        if (!double.IsFinite(multiplier) || multiplier<0 || multiplier>1) throw new ArgumentException("Volume outside range.");
        await Request("SetInputVolume",new {inputName=input,inputVolumeMul=multiplier});
    }
    public async Task<byte[]> ProgramSnapshot()
    {
        var current=await Request("GetCurrentProgramScene");
        var name=current.GetProperty("currentProgramSceneName").GetString() ?? throw new IOException("No scene selected.");
        var data=await Request("GetSourceScreenshot",new {sourceName=name,imageFormat="jpg",imageWidth=480,imageHeight=270,imageCompressionQuality=65});
        var uri=data.GetProperty("imageData").GetString() ?? "";
        string prefix = uri.StartsWith("data:image/jpeg;base64,",StringComparison.OrdinalIgnoreCase) ? "data:image/jpeg;base64," : "data:image/jpg;base64,";
        if(!uri.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) || uri.Length>1_400_000) throw new IOException("Unexpected preview format.");
        return Convert.FromBase64String(uri[prefix.Length..]);
    }
    public async Task<bool> ReplayActive()
    {
        var state=await Request("GetReplayBufferStatus");
        return state.GetProperty("outputActive").GetBoolean();
    }
    public async Task SetReplayActive(bool active)
    {
        if(await ReplayActive()!=active) await Request(active?"StartReplayBuffer":"StopReplayBuffer");
    }
    public async Task SaveReplay()
    {
        if(!await ReplayActive()) throw new InvalidOperationException("Replay buffer is not active.");
        await Request("SaveReplayBuffer");
    }
    public async Task<string> PerformanceSnapshot()
    {
        var s=await Request("GetStats");
        return $"OBS CPU {s.GetProperty("cpuUsage").GetDouble():F1}% · FPS {s.GetProperty("activeFps").GetDouble():F1} · render {s.GetProperty("averageFrameRenderTime").GetDouble():F2} ms\nRender skipped {s.GetProperty("renderSkippedFrames").GetInt64()}/{s.GetProperty("renderTotalFrames").GetInt64()} · output skipped {s.GetProperty("outputSkippedFrames").GetInt64()}/{s.GetProperty("outputTotalFrames").GetInt64()}";
    }
    public void Dispose()=>socket.Dispose();
}
