using System;
using System.Globalization;
using UnityEngine;

public static class CooldownTime
{
    /// "2026-09-30T14:00:00.000Z" -> the same instant in the headset's local time zone.
    /// Null/empty/unparseable -> null (treated as "not locked").
    public static DateTimeOffset? ParseUtcToLocal(string isoUtc)
    {
        if (string.IsNullOrWhiteSpace(isoUtc)) return null;

        if (!DateTimeOffset.TryParse(isoUtc, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset utc))
        {
            Debug.LogWarning($"[Cooldown] Could not parse time '{isoUtc}'.");
            return null;
        }

        return utc.ToLocalTime();      // offset-aware local time
    }

    /// Time left until `unlockLocal`, measured against the headset's local clock. Never negative.
    public static TimeSpan RemainingUntil(DateTimeOffset? unlockLocal)
    {
        if (unlockLocal == null) return TimeSpan.Zero;
        TimeSpan left = unlockLocal.Value - DateTimeOffset.Now;   // local - local, DST-safe
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// "3h 50m 12s" / "12m 05s" / "45s"
    public static string FormatRemaining(TimeSpan t)
    {
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes:00}m {t.Seconds:00}s";
        if (t.TotalMinutes >= 1) return $"{t.Minutes}m {t.Seconds:00}s";
        return $"{t.Seconds}s";
    }

    /// Local wall-clock time for display, in the device's own format, e.g. "14:00" or "2:00 PM".
    public static string FormatLocal(DateTimeOffset local)
    {
        bool sameDay = local.Date == DateTimeOffset.Now.Date;
        return sameDay
            ? local.ToString("t", CultureInfo.CurrentCulture)       // time only
            : local.ToString("g", CultureInfo.CurrentCulture);      // date + time
    }
}