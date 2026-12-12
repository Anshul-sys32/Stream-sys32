namespace StreamSys32.Studio;

public static class LocalStressFeeds
{
    public static BitrateFeed[] Select(int mode,int defaultKbps,Func<BitrateFeed[]> configured)
    {
        if(defaultKbps is <500 or >25000)throw new ArgumentOutOfRangeException(nameof(defaultKbps));
        return mode switch
        {
            0=>configured() is {Length:>0} feeds?feeds:new[]{new BitrateFeed(false,defaultKbps)},
            1=>new[]{new BitrateFeed(false,defaultKbps)},
            2=>new[]{new BitrateFeed(true,defaultKbps)},
            3=>new[]{new BitrateFeed(false,defaultKbps),new BitrateFeed(true,defaultKbps)},
            _=>throw new ArgumentException("Select a local stress-test format.")
        };
    }
}
