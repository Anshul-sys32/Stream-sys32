using System.Globalization;

namespace StreamSys32.Studio;

public sealed record RelayMetrics(string State,long Bytes,int Tags,long AgeMilliseconds,long DroppedTags,long UploadKbps,long Reconnects,long PeerAckAgeMilliseconds=-1)
{
    public static bool TryParse(string line,int destinations,out int index,out RelayMetrics? report)
    {
        index=-1;report=null;
        if(line.Length>512)return false;
        var p=line.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(p.Length is not (9 or 10)||p[0]!="M"||!int.TryParse(p[1],NumberStyles.None,CultureInfo.InvariantCulture,out index)||index<0||index>=destinations||
            p[2] is not ("connecting" or "reconnecting" or "waiting-keyframe" or "publishing" or "discarding" or "buffer-full" or "stalled" or "failed" or "ended"))return false;
        var n=new long[6];
        for(int i=0;i<n.Length;i++)if(!long.TryParse(p[i+3],NumberStyles.None,CultureInfo.InvariantCulture,out n[i])||n[i]<0)return false;
        if(n[0]>8*1024*1024||n[1]>1024||n[2]>60000||n[4]>1000000)return false;
        long ack=-1;
        if(p.Length==10&&(!long.TryParse(p[9],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out ack)||ack< -1))return false;
        report=new(p[2],n[0],(int)n[1],n[2],n[3],n[4],n[5],ack);return true;
    }
}

/// <summary>Suggest a lower session bitrate only after sustained observed congestion.
/// Local socket writes are not provider playback/ingest confirmation.</summary>
public sealed class RecoveryQualityAdvisor
{
    private readonly int configured,maximum;
    private int congestedSamples,stableSamples;
    public int RecommendedKbps{get;private set;}
    public bool ReadyToApply{get;private set;}
    private readonly bool localDiscard;
    public RecoveryQualityAdvisor(int configuredKbps,int? ceilingKbps=null,bool localDiscard=false)
    {
        this.localDiscard=localDiscard;
        configured=Math.Clamp(configuredKbps,500,25000);
        maximum=Math.Clamp(ceilingKbps??configured,configured,25000);
        RecommendedKbps=configured;
    }
    public int Observe(IReadOnlyList<RelayMetrics> reports)
    {
        ReadyToApply=false;
        // Never lower the shared encoder for an isolated platform outage, or probe
        // a dead connection. Sustained congestion across every destination is needed.
        bool congestion=reports.Count>0&&reports.All(r=>
            (r.AgeMilliseconds>=900||r.State is "buffer-full" or "stalled")&&
            (localDiscard?r.State=="discarding":r.State is not ("failed" or "ended" or "discarding")));
        bool measured=reports.Any(r=>r.UploadKbps>200);
        if(congestion&&measured)
        {
            stableSamples=0;
            congestedSamples=Math.Min(30,congestedSamples+1);
            if(congestedSamples>=5)
            {
                long capacity=reports.Where(r=>r.UploadKbps>200).Min(r=>r.UploadKbps);
                RecommendedKbps=Math.Clamp((int)Math.Min(configured*8L/10,Math.Max(0,capacity*8/10-160)),500,configured);
                ReadyToApply=RecommendedKbps<configured;
            }
        }
        else
        {
            congestedSamples=0;
            if(reports.Count>0&&reports.All(r=>r.State==(localDiscard?"discarding":"publishing")&&r.AgeMilliseconds<250&&r.UploadKbps>0))
            {
                stableSamples=Math.Min(120,stableSamples+1);
                if(stableSamples>=90&&configured<maximum)
                {
                    RecommendedKbps=Math.Min(maximum,configured+Math.Max(100,configured/10));
                    ReadyToApply=true;
                }
            }
            else stableSamples=0;
        }
        return RecommendedKbps;
    }
}

// Only discard reports are eligible for LAN-only rate advice. Queue age is
// measured on the PC transport, not fabricated from remote platform status.
public static class LocalRelayQuality
{
    public static RelayMetrics WithPcQueue(RelayMetrics report,RecoveryBufferStats queue)
        =>report.State=="discarding"?report with {Bytes=queue.Bytes,Tags=queue.Tags,AgeMilliseconds=queue.AgeMilliseconds,DroppedTags=queue.DroppedTags}:report;
}
