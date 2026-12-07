namespace StreamSys32.Studio;

// Identity is captured when the user approves a window, never inferred from its title.
public readonly record struct AppWindowIdentity(long Handle,int ProcessId,long ProcessStartedUtcTicks,int ThreadId,string WindowClass);
public static class AppPrivacyPolicy
{
    public static bool MayPublish(AppWindowIdentity? foreground,AppWindowIdentity? captured,long now,long capturedAt,IReadOnlyCollection<AppWindowIdentity> approved)
        => foreground.HasValue&&captured.HasValue&&foreground.Value==captured.Value&&approved.Contains(foreground.Value)&&now>=capturedAt&&now-capturedAt<=180;
}
