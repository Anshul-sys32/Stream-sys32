namespace StreamSys32.Studio;

/// <summary>Who asked the streaming session to stop. Numeric values are persisted in diagnostics; never renumber.</summary>
public enum StopInitiator
{
    Unknown = 0, User = 1, Hotkey = 2, WindowClose = 3, GameProtection = 4, Privacy = 5,
    Engine = 6, Power = 7, Recovery = 8, Relay = 9, Audio = 10, Capture = 11
}

/// <summary>Why the session was asked to stop. Numeric values are persisted in diagnostics; never renumber.</summary>
public enum StopReason
{
    Unspecified = 0, StopButton = 1, EmergencyHotkey = 2, WindowClosing = 3, WindowsSessionEnding = 4,
    GameRouteLost = 5, AdapterUnverifiable = 6, MicrophoneUnconfirmed = 7, SceneUnconfirmed = 8,
    WorkerFailed = 9, CaptureProcessFailed = 10, AudioPipelineFailed = 11, RecoveryBudgetExhausted = 12,
    RecoveryDeadline = 13, AdaptiveRestart = 14, StartupFailed = 15, GainUnconfirmed = 16, PowerUnrecoverable = 17
}

public sealed record StopRecord(StopInitiator Initiator, StopReason Reason, int Detail, long ElapsedMilliseconds);

public static class StopVocabulary
{
    /// <summary>Fixed, non-sensitive identifiers. These are the only strings a diagnostic record may carry for a stop.</summary>
    public static string Id(StopInitiator value) => value switch
    {
        StopInitiator.User => "user", StopInitiator.Hotkey => "hotkey", StopInitiator.WindowClose => "window-close",
        StopInitiator.GameProtection => "game-protection", StopInitiator.Privacy => "privacy", StopInitiator.Engine => "engine",
        StopInitiator.Power => "power", StopInitiator.Recovery => "recovery", StopInitiator.Relay => "relay",
        StopInitiator.Audio => "audio", StopInitiator.Capture => "capture", _ => "unknown"
    };
    public static string Id(StopReason value) => value switch
    {
        StopReason.StopButton => "stop-button", StopReason.EmergencyHotkey => "emergency-hotkey", StopReason.WindowClosing => "window-closing",
        StopReason.WindowsSessionEnding => "windows-session-ending", StopReason.GameRouteLost => "game-route-lost",
        StopReason.AdapterUnverifiable => "adapter-unverifiable", StopReason.MicrophoneUnconfirmed => "microphone-unconfirmed",
        StopReason.SceneUnconfirmed => "scene-unconfirmed", StopReason.WorkerFailed => "worker-failed",
        StopReason.CaptureProcessFailed => "capture-process-failed", StopReason.AudioPipelineFailed => "audio-pipeline-failed",
        StopReason.RecoveryBudgetExhausted => "recovery-budget-exhausted", StopReason.RecoveryDeadline => "recovery-deadline",
        StopReason.AdaptiveRestart => "adaptive-restart", StopReason.StartupFailed => "startup-failed",
        StopReason.GainUnconfirmed => "gain-unconfirmed", StopReason.PowerUnrecoverable => "power-unrecoverable", _ => "unspecified"
    };
}

/// <summary>First stop request wins. Later requests (including the cascade of failures that follow a
/// cancellation) never overwrite the original initiator and reason.</summary>
public sealed class StopCoordinator
{
    private StopRecord? first;
    private readonly Func<long> clock;
    private readonly long began;
    public StopCoordinator(Func<long>? clock = null) { this.clock = clock ?? (() => Environment.TickCount64); began = this.clock(); }
    public StopRecord? Record => Volatile.Read(ref first);
    public bool Requested => Record != null;
    /// <summary>Returns true only for the request that actually initiated the stop.</summary>
    public bool Request(StopInitiator initiator, StopReason reason, int detail = 0)
    {
        var item = new StopRecord(initiator, reason, detail, Math.Max(0, clock() - began));
        return Interlocked.CompareExchange(ref first, item, null) == null;
    }
}

/// <summary>Deterministic bounded exponential delay: base, 2x, 4x ... capped. No randomness, so behaviour is testable.</summary>
public sealed class RecoveryBackoff
{
    private readonly int baseMs, capMs;
    private readonly long stableMs;
    private int attempt;
    public RecoveryBackoff(int baseMilliseconds = 250, int capMilliseconds = 5000, int stableMilliseconds = 30000)
    {
        if (baseMilliseconds < 1 || capMilliseconds < baseMilliseconds || stableMilliseconds < 1) throw new ArgumentOutOfRangeException(nameof(baseMilliseconds));
        baseMs = baseMilliseconds; capMs = capMilliseconds; stableMs = stableMilliseconds;
    }
    public int Attempts => attempt;
    public int NextDelayMilliseconds()
    {
        long delay = (long)baseMs << Math.Min(attempt, 20);
        attempt = Math.Min(attempt + 1, 1000);
        return (int)Math.Min(delay, capMs);
    }
    public void Reset() => attempt = 0;
    /// <summary>A long enough healthy run forgets earlier failures.</summary>
    public void NoteHealthyRun(long runMilliseconds) { if (runMilliseconds >= stableMs) Reset(); }
}

/// <summary>Sliding-window limit on recovery attempts so a persistently failing device ends the session
/// with a recorded reason rather than looping forever.</summary>
public sealed class RecoveryBudget
{
    private readonly int maxAttempts;
    private readonly long windowMs;
    private readonly Queue<long> attempts = new();
    public RecoveryBudget(int maxAttempts = 6, int windowMilliseconds = 120_000)
    {
        if (maxAttempts < 1 || windowMilliseconds < 1) throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        this.maxAttempts = maxAttempts; windowMs = windowMilliseconds;
    }
    public int Used => attempts.Count;
    public bool TryBegin(long nowMilliseconds)
    {
        while (attempts.Count > 0 && nowMilliseconds - attempts.Peek() >= windowMs) attempts.Dequeue();
        if (attempts.Count >= maxAttempts) return false;
        attempts.Enqueue(nowMilliseconds);
        return true;
    }
    public static bool DeadlineExceeded(long startedMilliseconds, long nowMilliseconds, long deadlineMilliseconds) => nowMilliseconds - startedMilliseconds >= deadlineMilliseconds;
}

/// <summary>Numeric values are persisted in diagnostics; never renumber.</summary>
public enum PowerEventKind
{
    AcOnline = 1, OnBattery = 2, Suspend = 3, Resume = 4, DisplayOff = 5, DisplayOn = 6,
    DisplayChanged = 7, NetworkChanged = 8, GpuDeviceLost = 9, LidClosed = 10, LidOpened = 11, SessionLocked = 12, SessionUnlocked = 13
}

public static class PowerVocabulary
{
    public static string Id(PowerEventKind kind) => kind switch
    {
        PowerEventKind.AcOnline => "ac-online", PowerEventKind.OnBattery => "on-battery", PowerEventKind.Suspend => "suspend",
        PowerEventKind.Resume => "resume", PowerEventKind.DisplayOff => "display-off", PowerEventKind.DisplayOn => "display-on",
        PowerEventKind.DisplayChanged => "display-changed", PowerEventKind.NetworkChanged => "network-changed",
        PowerEventKind.GpuDeviceLost => "gpu-device-lost", PowerEventKind.LidClosed => "lid-closed", PowerEventKind.LidOpened => "lid-opened",
        PowerEventKind.SessionLocked => "session-locked", PowerEventKind.SessionUnlocked => "session-unlocked", _ => "unknown"
    };
}

/// <summary>Remembers recent platform transitions. Safety checks that normally fail closed (for example an adapter
/// momentarily reporting down) may use a short, bounded grace period only while a transition is recent.</summary>
public sealed class TransitionTracker
{
    private readonly object gate = new();
    private long lastAt = long.MinValue;
    private PowerEventKind? last;
    private bool onBattery;
    private int total;
    public int Total { get { lock (gate) return total; } }
    public bool? OnBattery { get { lock (gate) return last == null ? null : onBattery; } }
    public PowerEventKind? Last { get { lock (gate) return last; } }
    public void Note(PowerEventKind kind, long nowMilliseconds)
    {
        lock (gate)
        {
            last = kind; lastAt = nowMilliseconds; total++;
            if (kind == PowerEventKind.OnBattery) onBattery = true;
            else if (kind == PowerEventKind.AcOnline) onBattery = false;
        }
    }
    public bool RecentlyChanged(long nowMilliseconds, long windowMilliseconds)
    {
        lock (gate) return last != null && nowMilliseconds - lastAt >= 0 && nowMilliseconds - lastAt < windowMilliseconds;
    }
}

/// <summary>Classifies native HRESULT values. Only conditions that a fresh device, session or endpoint can cure are recoverable.</summary>
public static class RecoveryClassifier
{
    public static bool IsGpuDeviceLost(int hresult) => unchecked((uint)hresult) is
        0x887A0005 /* DXGI_ERROR_DEVICE_REMOVED */ or 0x887A0006 /* DEVICE_HUNG */ or 0x887A0007 /* DEVICE_RESET */ or
        0x887A0020 /* DRIVER_INTERNAL_ERROR */ or 0x887A0026 /* DXGI_ERROR_ACCESS_LOST */ or 0x887A0001 /* DXGI_ERROR_INVALID_CALL after reset */ or
        0x887A0022 /* DXGI_ERROR_NOT_CURRENTLY_AVAILABLE */ or 0x88760868 /* D3DDDIERR_DEVICEREMOVED */;
    public static bool IsAudioDeviceInvalid(int hresult) => unchecked((uint)hresult) is
        0x88890004 /* AUDCLNT_E_DEVICE_INVALIDATED */ or 0x88890010 /* AUDCLNT_E_SERVICE_NOT_RUNNING */ or 0x88890026 /* AUDCLNT_E_RESOURCES_INVALIDATED */ or
        0x8889000A /* AUDCLNT_E_DEVICE_IN_USE */ or 0x8889000F /* AUDCLNT_E_ENDPOINT_CREATE_FAILED */ or 0x88890002 /* AUDCLNT_E_NOT_INITIALIZED */ or
        0x80070490 /* E_NOTFOUND */ or 0x8007001F /* ERROR_GEN_FAILURE */ or 0x80070015 /* ERROR_NOT_READY */;
}

/// <summary>Recovery gave up; carries the reason that is recorded as the session stop reason.</summary>
public sealed class RecoveryAbortedException(StopReason reason, string message, Exception? inner = null) : IOException(message, inner)
{
    public StopReason Reason { get; } = reason;
}

public enum VideoFaultKind { None = 0, Capture = 1, Encoder = 2, Device = 3 }

/// <summary>A native video failure that a fresh capture item, D3D11 device or NVENC session may cure.</summary>
public sealed class RecoverableVideoFault(string message, VideoFaultKind kind, int stage, int error) : IOException(message)
{
    public VideoFaultKind Kind { get; } = kind;
    public int Stage { get; } = stage;
    public int NativeError { get; } = error;
}

public readonly record struct AudioClockAction(int SilenceSamples, bool DropBlock, bool Fatal);

/// <summary>Decides how the AAC producer reconciles a PCM gap or burst against the session clock.
/// A gap becomes inserted silence and a burst becomes dropped blocks; encoder timestamps remain sample-count
/// based, so they stay monotonic. Only an absurd gap, or a burst that never ends, is fatal.</summary>
public static class AudioClockPlanner
{
    public const int SampleRate = 48000;
    public const int BlockSamples = 960;           // 20 ms
    public const int ToleranceSamples = 4800;      // 100 ms, the previous hard-failure threshold
    public const int MaxSilenceSamples = SampleRate * 15;
    public const int MaxConsecutiveDrops = 150;    // 3 s of continuously early PCM
    public static AudioClockAction Plan(double errorSamples, int consecutiveDrops)
    {
        if (!double.IsFinite(errorSamples)) return new(0, false, true);
        if (errorSamples > ToleranceSamples)
        {
            if (errorSamples > MaxSilenceSamples) return new(0, false, true);
            int silence = (int)(Math.Floor(errorSamples / BlockSamples) * BlockSamples);
            return new(silence, false, false);
        }
        if (errorSamples < -ToleranceSamples)
            return consecutiveDrops >= MaxConsecutiveDrops ? new(0, false, true) : new(0, true, false);
        return new(0, false, false);
    }
}

/// <summary>Reconciles a device capture that stopped producing PCM. Used by capture workers that are re-acquired
/// after endpoint invalidation: while no device is attached the mixer receives silence, never stale audio.</summary>
public sealed class CaptureReacquirePolicy
{
    private readonly RecoveryBackoff backoff;
    private readonly RecoveryBudget budget;
    public CaptureReacquirePolicy(int maxAttempts = 20, int windowMilliseconds = 300_000)
    { backoff = new RecoveryBackoff(500, 8000, 20_000); budget = new RecoveryBudget(maxAttempts, windowMilliseconds); }
    /// <summary>Returns the delay before the next acquisition attempt, or null when the budget is spent.</summary>
    public int? NextDelay(long nowMilliseconds, long lastRunMilliseconds)
    {
        backoff.NoteHealthyRun(lastRunMilliseconds);
        return budget.TryBegin(nowMilliseconds) ? backoff.NextDelayMilliseconds() : null;
    }
}
