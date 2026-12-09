namespace StreamSys32.Studio;

/// <summary>Bounded Annex B access-unit parser for native H.264 encoder output.
/// Returns NAL payloads without three/four-byte start codes.</summary>
public static class NativeAnnexB
{
    public static byte[][] Parse(ReadOnlySpan<byte> data)
    {
        if(data.Length<4||data.Length>FlvStream.MaxTagSize)throw new ArgumentException("Invalid Annex B length.");
        int Start(int index,ReadOnlySpan<byte> source)
        {
            for(int i=index;i+2<source.Length;i++)
                if(source[i]==0&&source[i+1]==0&&source[i+2]==1)return i;
            return -1;
        }
        int start=Start(0,data);
        if(start<0||start>1)throw new ArgumentException("Expected Annex B start code.");
        if(start==1&&data[0]!=0)throw new ArgumentException("Invalid Annex B leading byte.");
        var result=new List<byte[]>();
        while(start>=0)
        {
            int payload=start+3;
            int next=Start(payload,data);
            int end=next<0?data.Length:next;
            // Zero bytes immediately preceding a start code are trailing_zero_8bits.
            while(end>payload&&data[end-1]==0)end--;
            if(end==payload||result.Count>=256)throw new ArgumentException("Invalid Annex B NAL unit.");
            result.Add(data[payload..end].ToArray());
            start=next;
        }
        return result.ToArray();
    }
}
