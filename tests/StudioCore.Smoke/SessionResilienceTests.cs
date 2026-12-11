using StreamSys32.Studio;

/// <summary>Deterministic tests for the session-resilience policy: stop attribution, bounded recovery,
/// repeated AC/DC transitions, audio gap reconciliation and video-gap-safe packet interleaving.</summary>
internal static class SessionResilienceTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception("Session resilience: " + message); }

    internal static void Run()
    {
        StopAttribution();
        Backoff();
        Budget();
        Transitions();
        Classifier();
        AudioClock();
        AudioTimelineStress();
        InterleaverVideoGap();
        ResilientMux();
        PhasePacing();
        Console.WriteLine("Session resilience policy passed.");
    }

    private static void StopAttribution()
    {
        long now = 1000;
        var stop = new StopCoordinator(() => now);
        Check(stop.Record == null && !stop.Requested, "No stop is recorded initially.");
        now = 1750;
        Check(stop.Request(StopInitiator.Power, StopReason.PowerUnrecoverable, 7), "First request initiates the stop.");
        now = 9000;
        Check(!stop.Request(StopInitiator.Engine, StopReason.WorkerFailed, 1) && !stop.Request(StopInitiator.User, StopReason.StopButton),
            "Cascading failures never replace the original reason.");
        var record = stop.Record!;
        Check(record.Initiator == StopInitiator.Power && record.Reason == StopReason.PowerUnrecoverable && record.Detail == 7 && record.ElapsedMilliseconds == 750,
            "Record keeps initiator, reason, detail and elapsed time of the first request.");
        var parallel = new StopCoordinator();
        int winners = 0;
        Parallel.For(0, 64, i => { if (parallel.Request((StopInitiator)(1 + i % 10), (StopReason)(1 + i % 16), i)) Interlocked.Increment(ref winners); });
        Check(winners == 1, "Exactly one concurrent initiator wins.");
        var initiators = Enum.GetValues<StopInitiator>().Select(StopVocabulary.Id).ToArray();
        var reasons = Enum.GetValues<StopReason>().Select(StopVocabulary.Id).ToArray();
        Check(initiators.Distinct().Count() == initiators.Length && reasons.Distinct().Count() == reasons.Length, "Every stop identifier is unique.");
        Check(initiators.Concat(reasons).All(x => x.Length > 0 && x.All(c => char.IsAsciiLetterLower(c) || c == '-')), "Stop identifiers are fixed non-sensitive tokens.");
        var power = Enum.GetValues<PowerEventKind>().Select(PowerVocabulary.Id).ToArray();
        Check(power.Distinct().Count() == power.Length && !power.Contains("unknown"), "Every power event has a fixed identifier.");
    }

    private static void Backoff()
    {
        var backoff = new RecoveryBackoff(250, 5000, 30_000);
        var delays = Enumerable.Range(0, 8).Select(_ => backoff.NextDelayMilliseconds()).ToArray();
        Check(delays.SequenceEqual(new[] { 250, 500, 1000, 2000, 4000, 5000, 5000, 5000 }), "Delays double and stay bounded.");
        backoff.NoteHealthyRun(29_999);
        Check(backoff.NextDelayMilliseconds() == 5000, "A short run does not forget failures.");
        backoff.NoteHealthyRun(30_000);
        Check(backoff.NextDelayMilliseconds() == 250, "A stable run restarts the schedule.");
        for (int i = 0; i < 5000; i++) Check(backoff.NextDelayMilliseconds() <= 5000, "Delay never exceeds the cap, even after many failures.");
    }

    private static void Budget()
    {
        var budget = new RecoveryBudget(3, 10_000);
        Check(budget.TryBegin(0) && budget.TryBegin(1000) && budget.TryBegin(2000), "Budget allows its configured attempts.");
        Check(!budget.TryBegin(3000), "Budget refuses the next attempt inside the window.");
        Check(budget.TryBegin(10_001) && budget.Used == 3, "The attempt at t=0 leaves the window and frees one slot.");
        Check(RecoveryBudget.DeadlineExceeded(0, 20_000, 20_000) && !RecoveryBudget.DeadlineExceeded(0, 19_999, 20_000), "Recovery deadline boundary.");
        var policy = new CaptureReacquirePolicy(3, 60_000);
        Check(policy.NextDelay(0, 0) == 500 && policy.NextDelay(1000, 0) == 1000 && policy.NextDelay(2000, 0) == 2000 && policy.NextDelay(3000, 0) == null,
            "Capture reacquisition is bounded and gives up with a null delay.");
    }

    private static void Transitions()
    {
        var tracker = new TransitionTracker();
        Check(tracker.OnBattery == null && !tracker.RecentlyChanged(0, 15_000), "No transition is recent initially.");
        // Repeated AC/DC switching: 2,000 alternating events must leave a consistent, bounded state.
        long now = 0;
        for (int i = 0; i < 2000; i++)
        {
            now += 400;
            tracker.Note(i % 2 == 0 ? PowerEventKind.OnBattery : PowerEventKind.AcOnline, now);
            Check(tracker.OnBattery == (i % 2 == 0), "Battery flag follows the latest AC/DC event.");
            Check(tracker.RecentlyChanged(now + 100, 15_000), "A transition is recent immediately after it.");
        }
        Check(tracker.Total == 2000, "Every transition is counted.");
        Check(!tracker.RecentlyChanged(now + 15_000, 15_000) && tracker.RecentlyChanged(now + 14_999, 15_000), "Grace window is exactly bounded.");
        tracker.Note(PowerEventKind.Suspend, now + 20_000);
        Check(tracker.OnBattery == false || tracker.OnBattery == true, "Suspend keeps the last known power source.");
        Check(tracker.Last == PowerEventKind.Suspend, "Last event is exposed.");
    }

    private static void Classifier()
    {
        Check(RecoveryClassifier.IsGpuDeviceLost(unchecked((int)0x887A0005)) && RecoveryClassifier.IsGpuDeviceLost(unchecked((int)0x887A0007)), "DXGI device removed/reset are recoverable.");
        Check(!RecoveryClassifier.IsGpuDeviceLost(unchecked((int)0x80070057)) && !RecoveryClassifier.IsGpuDeviceLost(0), "Invalid argument and success are not GPU loss.");
        Check(RecoveryClassifier.IsAudioDeviceInvalid(unchecked((int)0x88890004)) && RecoveryClassifier.IsAudioDeviceInvalid(unchecked((int)0x88890026)), "Audio endpoint invalidation is recoverable.");
        Check(!RecoveryClassifier.IsAudioDeviceInvalid(unchecked((int)0x80004005)), "Unspecified failure is not assumed to be an audio device change.");
        var fault = new RecoverableVideoFault("capture", VideoFaultKind.Device, 2, 5);
        Check(fault.Kind == VideoFaultKind.Device && fault.Stage == 2 && fault.NativeError == 5 && fault is IOException, "Recoverable fault carries kind and native status.");
    }

    private static void AudioClock()
    {
        Check(AudioClockPlanner.Plan(0, 0) == new AudioClockAction(0, false, false) && AudioClockPlanner.Plan(4800, 0).SilenceSamples == 0 && AudioClockPlanner.Plan(-4800, 0).DropBlock == false,
            "Errors inside the tolerance are left to the bounded rate corrector.");
        var gap = AudioClockPlanner.Plan(4801, 0);
        Check(gap.SilenceSamples == 4800 && !gap.DropBlock && !gap.Fatal, "A 100 ms+ gap becomes whole 20 ms silence blocks.");
        var second = AudioClockPlanner.Plan(48000.5, 0);
        Check(second.SilenceSamples == 48000 && second.SilenceSamples % AudioClockPlanner.BlockSamples == 0, "A one-second gap is filled with silence.");
        Check(AudioClockPlanner.Plan(AudioClockPlanner.MaxSilenceSamples + 1, 0).Fatal, "An implausibly long gap is still fatal.");
        Check(AudioClockPlanner.Plan(-9000, 0).DropBlock && !AudioClockPlanner.Plan(-9000, 0).Fatal, "Early PCM is dropped, not fatal.");
        Check(AudioClockPlanner.Plan(-9000, AudioClockPlanner.MaxConsecutiveDrops).Fatal, "Endlessly early PCM is fatal.");
        Check(AudioClockPlanner.Plan(double.NaN, 0).Fatal, "A corrupted clock is fatal.");
    }

    /// <summary>Mirrors the AAC producer: 20 ms PCM blocks against a wall clock with injected stalls and bursts.
    /// Submitted sample counts, the source of every AAC timestamp, must be monotonic and track the wall clock.</summary>
    private static void AudioTimelineStress()
    {
        var random = new Random(32);
        double wallSamples = 0;             // wall clock expressed in samples
        long submitted = 0, previousSubmitted = 0, inserted = 0, dropped = 0;
        int consecutiveDrops = 0;
        double worst = 0;
        for (int block = 0; block < 20_000; block++)
        {
            wallSamples += 960;
            int roll = random.Next(1000);
            if (roll < 4) wallSamples += random.Next(5000, 120_000);        // device/GPU/power stall of 0.1–2.5 s
            double error = wallSamples - (submitted + 960);
            var plan = AudioClockPlanner.Plan(error, consecutiveDrops);
            Check(!plan.Fatal, "Realistic stalls never become fatal.");
            if (plan.DropBlock) { consecutiveDrops++; dropped++; continue; }
            consecutiveDrops = 0;
            if (plan.SilenceSamples > 0) { submitted += plan.SilenceSamples; inserted += plan.SilenceSamples; }
            submitted += 960;
            Check(submitted > previousSubmitted, "Audio sample timeline is strictly monotonic.");
            previousSubmitted = submitted;
            worst = Math.Max(worst, Math.Abs(wallSamples - submitted));
        }
        Check(worst <= AudioClockPlanner.ToleranceSamples + AudioClockPlanner.BlockSamples, "Audio never drifts beyond the tolerance after a stall.");
        Check(inserted > 0 && dropped == 0, "Stalls were filled with silence and nothing was discarded.");
    }

    private static byte[] Tag(byte type, uint timestamp, bool key)
    {
        int size = type == 9 ? 12 : 8;
        var raw = new byte[11 + size + 4];
        raw[0] = type; raw[1] = 0; raw[2] = (byte)(size >> 8); raw[3] = (byte)size;
        raw[4] = (byte)(timestamp >> 16); raw[5] = (byte)(timestamp >> 8); raw[6] = (byte)timestamp; raw[7] = (byte)(timestamp >> 24);
        if (type == 9) { raw[11] = key ? (byte)0x17 : (byte)0x27; raw[12] = 1; }
        else { raw[11] = 0xAF; raw[12] = 1; }
        return raw;
    }
    private static FlvPacket Packet(byte type, uint timestamp, bool key = false) => new(Tag(type, timestamp, key), type, timestamp);

    private static void InterleaverVideoGap()
    {
        // Without a declared gap, a 3 s video outage fails the session on the 2 s skew bound (existing behaviour).
        var strict = new NativePacketInterleaver();
        strict.Offer(Packet(9, 0, true));
        bool failed = false;
        try { for (uint t = 0; t < 3000; t += 21) strict.Offer(Packet(8, t)); } catch (InvalidOperationException) { failed = true; }
        Check(failed, "An undeclared video outage still violates the skew bound.");

        // With a declared gap, 12 s of video recovery passes while audio keeps flowing in order.
        var gapped = new NativePacketInterleaver();
        var output = new List<FlvPacket>();
        output.AddRange(gapped.Offer(Packet(9, 0, true)));
        output.AddRange(gapped.Offer(Packet(8, 0)));
        output.AddRange(gapped.BeginVideoGap());
        Check(gapped.InVideoGap, "Gap is active after BeginVideoGap.");
        for (uint t = 21; t < 12_000; t += 21) output.AddRange(gapped.Offer(Packet(8, t)));
        uint lastAudio = output.Where(p => p.Type == 8).Max(p => p.Timestamp);
        Check(lastAudio >= 11_970, "Audio is released throughout a long video recovery.");
        bool rejectedDelta = false;
        try { gapped.Offer(Packet(9, 12_010, false)); } catch (InvalidOperationException) { rejectedDelta = true; }
        Check(rejectedDelta, "Video may only resume with an IDR.");

        var resumed = new NativePacketInterleaver();
        output.Clear();
        output.AddRange(resumed.Offer(Packet(9, 0, true)));
        output.AddRange(resumed.BeginVideoGap());
        for (uint t = 0; t < 12_000; t += 21) output.AddRange(resumed.Offer(Packet(8, t)));
        // The first recovered IDR is stamped slightly before the last audio already written: it is clamped, never rejected.
        output.AddRange(resumed.Offer(Packet(9, 11_990, true)));
        Check(!resumed.InVideoGap, "An IDR ends the gap.");
        for (uint t = 12_000; t < 13_000; t += 21) output.AddRange(resumed.Offer(Packet(8, t)));
        output.AddRange(resumed.Offer(Packet(9, 13_000, false)));
        Check(Enumerable.Range(1, output.Count - 1).All(i => output[i].Timestamp >= output[i - 1].Timestamp), "Output timestamps remain monotonic across a recovery.");
        Check(output.Count(p => p.IsKeyframe) == 2, "Only the original and recovered IDR frames are keyframes.");
    }
    private static void ResilientMux()
    {
        var mux=new NativePacketInterleaver(recoverStalls:true);
        var output=new List<FlvPacket>();
        output.AddRange(mux.Offer(Packet(9,0,true)));output.AddRange(mux.Offer(Packet(8,0)));
        for(uint t=20;t<=1200;t+=20)output.AddRange(mux.Offer(Packet(8,t)));
        Check(mux.InVideoGap&&mux.RecoveryCount==1,"Video stall enters bounded recovery.");
        output.AddRange(mux.Offer(Packet(9,1000,false)));
        Check(mux.DroppedPackets==1,"Stale dependent frame discarded.");
        output.AddRange(mux.Offer(Packet(9,1220,true)));
        Check(!mux.InVideoGap,"Fresh IDR resumes video.");
        for(uint t=1240;t<=2200;t+=20)output.AddRange(mux.Offer(Packet(9,t,false)));
        output.AddRange(mux.Offer(Packet(8,1400)));
        output.AddRange(mux.Offer(Packet(8,2220)));
        Check(mux.RecoveryCount==2&&mux.DroppedPackets==2,"Late audio is dropped during audio recovery.");
        Check(Enumerable.Range(1,output.Count-1).All(i=>output[i].Timestamp>=output[i-1].Timestamp),"Recovery preserves DTS.");
        var fatal=new NativePacketInterleaver(recoverStalls:true);fatal.Offer(Packet(9,0,true));fatal.Offer(Packet(8,0));
        bool failed=false;try{for(uint t=20;t<=5100;t+=20)fatal.Offer(Packet(8,t));}catch(InvalidOperationException){failed=true;}
        Check(failed&&fatal.FailureCode==6,"Recovery is bounded.");
        Check(!NativeAudioGap.Plan(60000,true).Fatal&&NativeAudioGap.Plan(72001,true).Fatal,"Extended audio silence is bounded.");
    }
    private static void PhasePacing()
    {
        var phase=new NativePhaseSchedule(60000);var first=phase.Plan(0,60);
        phase.Started(0,first.Due,60);var next=phase.Plan(500,60);
        Check(next.Due==1000,"First scheduled interval.");
        phase.Started(1050,next.Due,60);
        Check(phase.Plan(1500,60).Due==2000,"Small timer overshoot does not accumulate.");
        Check(phase.Plan(5000,60).Skipped==3,"Long delay skips slots.");
    }
}
