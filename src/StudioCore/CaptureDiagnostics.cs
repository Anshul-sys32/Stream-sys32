using System.Text.RegularExpressions;

namespace StreamSys32.Studio;

/// <summary>Classify engine errors without disclosing raw FFmpeg arguments, paths, device names, or credentials.</summary>
public static class CaptureDiagnostics
{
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
        if(Has("Invalid argument"))return "FFmpeg reported an invalid argument.";
        if(Has("I/O error")||Has("Input/output error"))return "Capture input or output reported an I/O failure.";
        return null;
    }
}
