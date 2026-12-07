namespace StreamSys32.Studio;

public sealed record BandwidthEstimate(double PcUplinkMbps, double CellularUplinkMbps, double SuggestedPcMbps, double SuggestedCellularMbps, int EncodedFeeds);

public static class BandwidthPlan
{
    // Payload estimate only, not a measurement or promise of ISP capacity.
    public static BandwidthEstimate Estimate(int horizontal, int vertical, int videoKbps, int audioKbps, bool phoneFanout, bool phoneTunnel)
    {
        if (horizontal < 0 || vertical < 0 || (long)horizontal+vertical > 16 || videoKbps is < 500 or > 25000 || audioKbps is < 0 or > 512 ||
            (phoneFanout && phoneTunnel)) throw new ArgumentException("Invalid bandwidth inputs.");
        return Estimate(Enumerable.Repeat(new BitrateFeed(false,videoKbps),horizontal).Concat(Enumerable.Repeat(new BitrateFeed(true,videoKbps),vertical)),audioKbps,phoneFanout,phoneTunnel);
    }
    public static BandwidthEstimate Estimate(IEnumerable<BitrateFeed> destinations,int audioKbps,bool phoneFanout,bool phoneTunnel)
    {
        if(audioKbps is <0 or >512||phoneFanout&&phoneTunnel)throw new ArgumentException("Invalid bandwidth inputs.");
        var inputs=destinations.ToArray();
        var groups=BitrateGroups.Plan(inputs);
        double Payload(BitrateFeed feed)=>(feed.Kbps+audioKbps)/1000.0;
        double aggregate=inputs.Sum(Payload);
        double pc=phoneFanout?groups.Sum(Payload):aggregate;
        double cell=phoneFanout||phoneTunnel?aggregate:0;
        return new(pc,cell,pc*1.3,cell*1.3,groups.Length);
    }
}
