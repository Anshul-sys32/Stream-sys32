using System.Windows;
using System.Threading;
using StreamSys32.Studio;

namespace StreamSys32.Desktop;

public partial class MainWindow
{
    private CancellationTokenSource? ingestHealthStop;
    private string ingestHealthText="";
    private void StartIngestHealth(IReadOnlyList<Target> targets)
    {
        StopIngestHealth();
        if(ProviderHealthEnabled.IsChecked!=true||targets.Count==0)return;
        var yt=youtube?.IsConnected==true?youtube:null;
        var streams=(YouTubeStreams.ItemsSource as IEnumerable<YouTubeStream>)?.ToArray()??Array.Empty<YouTubeStream>();
        var ytMatches=targets.Select(t=>(Target:t,Stream:streams.FirstOrDefault(s=>s.Key==t.Key&&Uri.TryCreate(s.Server,UriKind.Absolute,out var uri)&&uri==t.Server)))
            .Where(x=>x.Stream!=null).ToArray();
        var accounts=platformChatAccounts.Values.ToArray();
        var matches=targets.Select(t=>(Target:t,Account:accounts.FirstOrDefault(a=>a.Key==t.Key&&Uri.TryCreate(a.Server,UriKind.Absolute,out var uri)&&uri==t.Server)))
            .Where(x=>x.Account!=null).ToArray();
        if(ytMatches.Length==0&&matches.Length==0){ingestHealthText="Provider status: no matching authorized destinations.";return;}
        var stop=new CancellationTokenSource();ingestHealthStop=stop;
        ingestHealthText="Provider status: checking authorized destinations…";
        _=PollIngestHealth(yt,ytMatches,matches,stop);
    }
    private async Task PollIngestHealth(YouTubeOAuth? api,(Target Target,YouTubeStream? Stream)[] streams,(Target Target,PlatformAccount? Account)[] accounts,CancellationTokenSource stop)
    {
        try
        {
            while(!stop.IsCancellationRequested)
            {
                var lines=new List<string>();
                if(api!=null&&streams.Length>0)
                {
                    try
                    {
                        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                        timeout.CancelAfter(TimeSpan.FromSeconds(15));
                        var statuses=await api.ReadIngestHealth(streams.Select(s=>s.Stream!.Id),timeout.Token);
                        foreach(var item in streams)lines.Add(item.Target.Label+": "+statuses.GetValueOrDefault(item.Stream!.Id,"YouTube ingest status unavailable"));
                    }
                    catch when(!stop.IsCancellationRequested){lines.Add("YouTube ingest status unavailable (API access or quota).");}
                }
                // Limit parallel metadata requests; poll only metadata on the PC default connection when opted in.
                using var limit=new SemaphoreSlim(3);
                var reports=await Task.WhenAll(accounts.Select(async item=>{
                    await limit.WaitAsync(stop.Token);
                    try
                    {
                        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                        timeout.CancelAfter(TimeSpan.FromSeconds(12));
                        return item.Target.Label+": "+await PlatformOAuth.ReadLiveStatus(item.Account!,timeout.Token);
                    }
                    catch when(!stop.IsCancellationRequested){return item.Target.Label+": provider status unavailable";}
                    finally{limit.Release();}
                }));
                lines.AddRange(reports);
                if(ingestHealthStop==stop)
                    ingestHealthText="Provider check "+DateTime.Now.ToString("HH:mm:ss")+" (metadata only; may lag):\n"+string.Join("\n",lines);
                await Task.Delay(TimeSpan.FromSeconds(60),stop.Token);
            }
        }
        catch when(stop.IsCancellationRequested){}
        catch{if(ingestHealthStop==stop)ingestHealthText="Provider status unavailable.";}
        finally{if(ingestHealthStop==stop)ingestHealthStop=null;stop.Dispose();}
    }
    private void StopIngestHealth()
    {
        var previous=ingestHealthStop;ingestHealthStop=null;previous?.Cancel();ingestHealthText="";
    }
    private string CombinedRecoveryHealth()
    {
        var health=session?.HealthSummary()??"Recovery telemetry: idle";
        return string.IsNullOrEmpty(ingestHealthText)?health:health+"\n\n"+ingestHealthText;
    }
}
