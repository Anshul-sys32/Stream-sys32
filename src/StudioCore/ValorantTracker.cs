using System.Globalization;
using System.Text.Json;

namespace StreamSys32.Studio;

public sealed record ValorantTrackerStats(string Rank="Unranked",int? Rr=null,int Wins=0,int Losses=0,int Kills=0,int Deaths=0,int Assists=0)
{
    public static readonly IReadOnlyList<string> Ranks=Array.AsReadOnly(new[]{"Unranked","Iron 1","Iron 2","Iron 3","Bronze 1","Bronze 2","Bronze 3","Silver 1","Silver 2","Silver 3","Gold 1","Gold 2","Gold 3","Platinum 1","Platinum 2","Platinum 3","Diamond 1","Diamond 2","Diamond 3","Ascendant 1","Ascendant 2","Ascendant 3","Immortal 1","Immortal 2","Immortal 3","Radiant"});
    public static readonly IReadOnlyList<string> Keys=Array.AsReadOnly(new[]{"valorant.rank","valorant.rank_icon","valorant.rr","valorant.wins","valorant.losses","valorant.winrate","valorant.kills","valorant.deaths","valorant.assists","valorant.kd","valorant.kda"});
    public void Validate()
    {
        if(!Ranks.Contains(Rank,StringComparer.Ordinal)||Rr is <0 or >100000||Wins is <0 or >99999||Losses is <0 or >99999||Kills is <0 or >999||Deaths is <0 or >999||Assists is <0 or >999)throw new ArgumentException("Invalid tracker stats.");
    }
    public byte[] Snapshot()
    {
        Validate();
        string N(int n)=>n.ToString(CultureInfo.InvariantCulture);
        string Ratio(double n)=>n.ToString("0.00",CultureInfo.InvariantCulture);
        var values=new Dictionary<string,string>{
            ["valorant.rank"]=Rank,["valorant.rank_icon"]=Rank.ToLowerInvariant().Replace(' ','_'),
            ["valorant.rr"]=Rr.HasValue?N(Rr.Value):"—",["valorant.wins"]=N(Wins),["valorant.losses"]=N(Losses),
            ["valorant.winrate"]=Wins+Losses==0?"—":(100d*Wins/(Wins+Losses)).ToString("0.0",CultureInfo.InvariantCulture)+"%",
            ["valorant.kills"]=N(Kills),["valorant.deaths"]=N(Deaths),["valorant.assists"]=N(Assists),
            ["valorant.kd"]=Ratio((double)Kills/Math.Max(1,Deaths)),["valorant.kda"]=$"{N(Kills)}/{N(Deaths)}/{N(Assists)}"
        };
        return JsonSerializer.SerializeToUtf8Bytes(new {schema=1,values});
    }
}
