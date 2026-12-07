namespace StreamSys32.Studio;
public static class EncoderCompatibility
{
    private static readonly string[] Hardware={"h264_nvenc","h264_amf","h264_qsv"};
    public static IReadOnlyList<string> Candidates(string preference)=>preference=="auto"?Hardware.Append("libx264").ToArray():
        Hardware.Contains(preference)||preference=="libx264"?new[]{preference}:Array.Empty<string>();
    public static bool RequiresOlderNvenc(string detail)=>detail.Contains("required nvenc API version",StringComparison.OrdinalIgnoreCase)||
        detail.Contains("minimum required Nvidia driver",StringComparison.OrdinalIgnoreCase);
}
