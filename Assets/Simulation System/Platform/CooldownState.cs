using System;
using UnityEngine;

public static class CooldownState
{
    public static CooldownInfo Info { get; private set; }

    public static DateTimeOffset? GuidedUnlockLocal { get; private set; }
    public static DateTimeOffset? AssessmentUnlockLocal { get; private set; }
    public static DateTimeOffset? ReassessmentUnlockLocal { get; private set; }

    public static DateTimeOffset? LastGuidedLocal { get; private set; }
    public static DateTimeOffset? LastAssessmentLocal { get; private set; }

    public static void Store(CooldownInfo info)
    {
        Info = info;
        if (info == null) return;

        GuidedUnlockLocal = UnlockOf(info.guided);
        AssessmentUnlockLocal = UnlockOf(info.assessment);
        ReassessmentUnlockLocal = UnlockOf(info.reassessment);

        LastGuidedLocal = CooldownTime.ParseUtcToLocal(info.last_guided_completed_at);
        LastAssessmentLocal = CooldownTime.ParseUtcToLocal(info.last_assessment_completed_at);

        CheckClock(info.guided, GuidedUnlockLocal);
        CheckClock(info.assessment, AssessmentUnlockLocal);
    }

    // is_locked false, or unlock_at null -> no unlock time -> unlocked.
    private static DateTimeOffset? UnlockOf(CooldownRule rule) =>
        rule != null && rule.is_locked ? CooldownTime.ParseUtcToLocal(rule.unlock_at) : null;

    public static TimeSpan GuidedRemaining => CooldownTime.RemainingUntil(GuidedUnlockLocal);

    // Assessment needs BOTH assessment and reassessment unlocked -> whichever unlocks later.
    public static DateTimeOffset? AssessmentGateLocal =>
        Later(AssessmentUnlockLocal, ReassessmentUnlockLocal);

    public static TimeSpan AssessmentRemaining => CooldownTime.RemainingUntil(AssessmentGateLocal);

    public static bool IsGuidedLocked => GuidedRemaining > TimeSpan.Zero;
    public static bool IsAssessmentLocked => AssessmentRemaining > TimeSpan.Zero;

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b)
    {
        if (a == null) return b;
        if (b == null) return a;
        return a.Value >= b.Value ? a : b;
    }

    // The computed time depends on the headset clock. If it disagrees with the server's own
    // remaining_seconds by more than a minute, the device clock (or time zone) is off - log it.
    private static void CheckClock(CooldownRule rule, DateTimeOffset? unlockLocal)
    {
        if (rule == null || !rule.is_locked || unlockLocal == null) return;
        double local = CooldownTime.RemainingUntil(unlockLocal).TotalSeconds;
        if (Math.Abs(local - rule.remaining_seconds) > 60)
            Debug.LogWarning($"[Cooldown] Device clock differs from server: local {local:0}s vs server {rule.remaining_seconds}s.");
    }
}