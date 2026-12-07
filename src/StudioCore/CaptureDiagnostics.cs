using System.Text.RegularExpressions;

namespace StreamSys32.Studio;

/// <summary>Classify engine errors without disclosing raw FFmpeg arguments, paths, device names, or credentials.</summary>
public static class CaptureDiagnostics
{
    // Capture subprocesses never receive publishing keys or remote URLs. Still
    // redact known private values, paths, endpoints and quoted text before logging.
    public static string RedactDetail(string line,IEnumerable<string> sensitive)
    {
        if(string.IsNullOrWhiteSpace(line))return "";
        line=new string(line.Where(ch=>!char.IsControl(ch)||ch=='\t').ToArray());
        foreach(var value in sensitive.Where(v=>!string.IsNullOrWhiteSpace(v)&&v.Length>=2).Distinct().OrderByDescending(v=>v.Length))
            line=line.Replace(value,"[redacted]",StringComparison.OrdinalIgnoreCase);
        line=Regex.Replace(line,@"(?i)\b(?:https?|rtmps?|tcp|udp|file)://[^\s'""<>]+","[endpoint]");
        line=Regex.Replace(line,@"(?i)(?:[a-z]:[\\/]|\\\\|/home/|/tmp/|/Users/)[^\r\n'""<>]*","[path]");
        line=Regex.Replace(line,@"(?:""[^""]*""|'[^']*')","[quoted value]");
        line=Regex.Replace(line,@"\b(?:\d{1,3}\.){3}\d{1,3}(?::\d+)?\b","[address]");
        line=Regex.Replace(line,@"\b[A-Za-z0-9_+=/-]{32,}\b","[redacted]");
        line=line.Trim();
        return line.Length>360?line[..360]:line;
    }
    public static string? Classify(string line)
    {
        if(string.IsNullOrWhiteSpace(line))return null;
        bool Has(string value)=>line.Contains(value,StringComparison.OrdinalIgnoreCase);
        if(Has("no capable devices found")||Has("cannot load nvcuda")||Has("cannot load nvencodeapi")||Has("driver does not support")||Has("no nvenc capable devices"))return "Hardware encoder unavailable: check GPU driver and encoder choice.";
        if(Has("OpenEncodeSessionEx failed")||Has("InitializeEncoder failed")||Has("failed to open encoder")||Has("error while opening encoder")||Has("Error initializing output stream")||Has("Error initializing an encoder"))return "Encoder could not initialize at the selected output format, bitrate or session count.";
        if(Has("Could not find audio only device")||Has("Could not find audio device")||Has("Could not find audio"))return "Selected DirectShow audio device was not found. Refresh audio devices.";
        if(Has("Could not find video device")||Has("Could not find video only device"))return "Selected camera device was not found. Refresh camera devices.";
        if(Has("Could not run graph")||Has("Could not set audio options")||Has("Could not set video options")||Has("Could not connect pins"))return "DirectShow device could not start; check privacy permissions, exclusive use and supported format.";
        if(Has("Capture area")||Has("outside the screen")||Has("Failed to capture image")||Has("Can't find window"))return "Desktop capture area or window could not be opened. Refresh displays and check the capture source.";
        if(Has("Address already in use")||Has("Could not bind"))return "Local capture/control port is already in use. Restart the session.";
        if(Has("No such filter")||Has("Filter not found"))return "Required FFmpeg filter unavailable. Install a compatible full FFmpeg build.";
        if(Has("No option name near")||Has("Error parsing a filter")||Has("Error applying option")||Has("Error initializing filter")||Has("Unable to parse option value")||Has("Invalid argument for option"))return "FFmpeg rejected a filter or option; check capture, scene and audio settings.";
        if(Has("matches no streams")||Has("Invalid stream specifier")||Has("unconnected output")||Has("does not exist in any defined filter graph"))return "FFmpeg stream mapping failed; an input or filter output is missing.";
        if(Has("Error reinitializing filters")||Has("Failed to configure output pad")||Has("Impossible to convert between the formats"))return "Audio/video format negotiation failed in the filter graph.";
        if(Has("Connection refused")||Has("Broken pipe")||Has("Connection reset"))return "Local media pipeline disconnected.";
        if(Has("Permission denied")||Has("Access is denied"))return "Capture engine was denied access to a device or file.";
        if(Has("thread_queue_size")&&Has("cannot be applied"))return "FFmpeg rejects the input queue option. Use automatic engine compatibility with default input buffering.";
        if(Has("Invalid argument"))return "FFmpeg reported an invalid argument.";
        if(Has("I/O error")||Has("Input/output error"))return "Capture input or output reported an I/O failure.";
        return null;
    }
}
