namespace PCNemuNemu;

public enum RestrictionKind { None, Scheduled, DailyLimit, EmergencyBypass }

public readonly record struct RestrictionWarning(
    double Seconds, string Reason, DateTime? Time, RestrictionKind Kind);

public static class TimeRules
{
    public static DateOnly UsageDay(DateTime localNow, int resetMinute)
        => DateOnly.FromDateTime(localNow.AddMinutes(-resetMinute));

    public static DateTime NextReset(DateTime localNow, int resetMinute)
    {
        DateTime reset = localNow.Date.AddMinutes(resetMinute);
        return localNow < reset ? reset : reset.AddDays(1);
    }

    public static bool IsBlocked(DateTime localNow, IReadOnlyList<DayRule> days)
    {
        int minute = localNow.Hour * 60 + localNow.Minute;
        DayRule today = days.Single(d => d.Day == localNow.DayOfWeek);
        if (!today.BlockedEnabled) return false;
        if (today.Ranges.Any(r => r.StartMinute < r.EndMinute
                ? minute >= r.StartMinute && minute < r.EndMinute
                : minute >= r.StartMinute)) return true;

        DayRule yesterday = days.Single(d => d.Day == localNow.AddDays(-1).DayOfWeek);
        return yesterday.BlockedEnabled && yesterday.Ranges.Any(r => r.StartMinute > r.EndMinute && minute < r.EndMinute);
    }

    public static DateTime? NextBlockedStart(DateTime localNow, IReadOnlyList<DayRule> days)
    {
        DateTime? best = null;
        for (int offset = 0; offset <= 7; offset++)
        {
            DateTime date = localNow.Date.AddDays(offset);
            DayRule day = days.Single(d => d.Day == date.DayOfWeek);
            if (!day.BlockedEnabled) continue;
            foreach (BlockedRange range in day.Ranges)
            {
                DateTime start = date.AddMinutes(range.StartMinute);
                if (start > localNow && (best is null || start < best)) best = start;
            }
        }
        return best;
    }

    public static int? MinutesUntilBlocked(DateTime localNow, IReadOnlyList<DayRule> days)
    {
        if (IsBlocked(localNow, days)) return 0;
        DateTime? next = NextBlockedStart(localNow, days);
        // Round up so the last partial minute does not show zero before blocking starts.
        return next is null ? null : (int)Math.Ceiling((next.Value - localNow).TotalMinutes);
    }

    public static RestrictionKind Evaluate(DateTime localNow, IReadOnlyList<DayRule> days, int resetMinute,
        double usedSeconds, bool bypass)
    {
        if (bypass) return RestrictionKind.EmergencyBypass;
        if (IsBlocked(localNow, days)) return RestrictionKind.Scheduled;
        DayRule usageRule = days.Single(d => d.Day == UsageDay(localNow, resetMinute).DayOfWeek);
        return usageRule.LimitEnabled && usedSeconds >= usageRule.LimitMinutes * 60.0
            ? RestrictionKind.DailyLimit : RestrictionKind.None;
    }

    public static RestrictionWarning NextWarning(
        DateTime localNow, IReadOnlyList<DayRule> days, int resetMinute, double usedSeconds)
    {
        DateTime? blocked = NextBlockedStart(localNow, days);
        double seconds = blocked is null ? double.PositiveInfinity : (blocked.Value - localNow).TotalSeconds;
        string reason = "使用禁止時間帯";
        DateTime? time = blocked;
        RestrictionKind kind = RestrictionKind.Scheduled;

        DayRule usageRule = days.Single(d => d.Day == UsageDay(localNow, resetMinute).DayOfWeek);
        if (usageRule.LimitEnabled)
        {
            double quota = usageRule.LimitMinutes * 60.0 - usedSeconds;
            if (quota < seconds)
            {
                seconds = quota;
                reason = "利用上限（使い続けた場合の目安）";
                time = localNow.AddSeconds(Math.Max(0, quota));
                kind = RestrictionKind.DailyLimit;
            }
        }
        return new RestrictionWarning(seconds, reason, time, kind);
    }
}
