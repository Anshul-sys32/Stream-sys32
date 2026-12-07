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
            p[2] is not ("connecting" or "reconnecting" or "waiting-keyframe" or "publishing" or "buffer-full" or "stalled" or "failed" or "ended"))return false;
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
public sealed class RecoveryQualityAdvisor(int configuredKbps)
{
    private readonly int maximum=Math.Max(1,configuredKbps);
    private int samples,stable;
    public int RecommendedKbps{get;private set;}=Math.Max(1,configuredKbps);
    public int Observe(IReadOnlyList<RelayMetrics> reports)
    {
        if(reports.Count==0)return RecommendedKbps;
        var congested=reports.Where(r=>r.State is "publishing" or "buffer-full" or "stalled" or "reconnecting")
            .Where(r=>r.AgeMilliseconds>=900||r.State is "buffer-full" or "stalled").ToArray();
        if(congested.Length>0)
        {
            stable=0;
            if(++samples>=3)
            {
                samples=0;
                var measured=congested.Where(r=>r.UploadKbps>200).Select(r=>r.UploadKbps).DefaultIfEmpty(RecommendedKbps*8L/10).Min();
                int floor=Math.Min(maximum,500);
                RecommendedKbps=Math.Clamp((int)Math.Min(RecommendedKbps*8L/10,Math.Max(0,measured*8/10-160)),floor,maximum);
            }
        }
        else
        {
            samples=0;
            if(reports.All(r=>r.State=="publishing"&&r.AgeMilliseconds<250&&r.UploadKbps>0))
            {
                if(++stable>=30){stable=0;RecommendedKbps=(int)Math.Min(maximum,RecommendedKbps+Math.Max(100,RecommendedKbps/10));}
            }
            else stable=0;
        }
        return RecommendedKbps;
    }
}
