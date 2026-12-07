namespace StreamSys32.Studio;

// Identity is captured when the user approves a window, never inferred from its title.
public readonly record struct AppWindowIdentity(long Handle,int ProcessId,long ProcessStartedUtcTicks,int ThreadId,string WindowClass);
public static class AppPrivacyPolicy
{
    public static bool IsApproved(AppWindowIdentity identity,string? executable,IReadOnlyCollection<AppWindowIdentity> windows,IReadOnlyCollection<string> paths)
        =>windows.Contains(identity)||(!string.IsNullOrWhiteSpace(executable)&&paths.Any(path=>string.Equals(path,executable,StringComparison.OrdinalIgnoreCase)));
    // Foreground must already have been verified against the frozen allowlist.
    public static bool FreshMatch(AppWindowIdentity? foreground,AppWindowIdentity? captured,long now,long capturedAt)
        =>foreground.HasValue&&captured.HasValue&&foreground.Value==captured.Value&&now>=capturedAt&&now-capturedAt<=180;
    public static bool MayPublish(AppWindowIdentity? foreground,AppWindowIdentity? captured,long now,long capturedAt,IReadOnlyCollection<AppWindowIdentity> approved)
        => foreground.HasValue&&captured.HasValue&&foreground.Value==captured.Value&&approved.Contains(foreground.Value)&&now>=capturedAt&&now-capturedAt<=180;
}
