namespace StreamSys32.Studio;

/// <summary>Camera mask in 192×192 normalized source coordinates, applied after crop.
/// Roundness is relative to the shorter side of the cropped image, not the uncropped texture.</summary>
public static class CameraLayerMask
{
    public const int Side=192;
    public static byte[] Create(LayerCrop crop,int roundness)
    {
        crop.Validate();
        if(roundness is <0 or >50)throw new ArgumentOutOfRangeException(nameof(roundness));
        var result=new byte[Side*Side];
        if(roundness==0){Array.Fill(result,(byte)255);return result;}
        double left=640*crop.Left/100.0,top=360*crop.Top/100.0;
        double w=640*(100-crop.Left-crop.Right)/100.0,h=360*(100-crop.Top-crop.Bottom)/100.0;
        double radius=Math.Min(w,h)*roundness/100.0;
        // Smooth the edge by approximately one mask texel in source pixels.
        double aa=Math.Max(640.0/Side,360.0/Side);
        for(int y=0;y<Side;y++)for(int x=0;x<Side;x++)
        {
            double px=(x+0.5)*640/Side-left,py=(y+0.5)*360/Side-top;
            double dx=Math.Abs(px-w/2)-(w/2-radius),dy=Math.Abs(py-h/2)-(h/2-radius);
            double distance=Math.Sqrt(Math.Max(dx,0)*Math.Max(dx,0)+Math.Max(dy,0)*Math.Max(dy,0))+Math.Min(Math.Max(dx,dy),0)-radius;
            result[y*Side+x]=(byte)Math.Round(255*Math.Clamp(0.5-distance/aa,0,1));
        }
        return result;
    }
    public static void Multiply(byte[] input,byte[] shape,byte[] output)
    {
        if(input.Length!=Side*Side||shape.Length!=Side*Side||output.Length!=Side*Side)throw new ArgumentException("Invalid camera mask.");
        for(int i=0;i<output.Length;i++)output[i]=(byte)((input[i]*shape[i]+127)/255);
    }
}
