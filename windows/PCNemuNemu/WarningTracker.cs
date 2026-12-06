namespace PCNemuNemu;

public sealed class WarningTracker
{
    private readonly HashSet<(DateOnly Day, RestrictionKind Kind, DateTime? Start, int Minutes)> _shown = [];

    public void Clear() => _shown.Clear();

    public bool TryMark(DateOnly usageDay, RestrictionWarning warning, IReadOnlyList<int> minutes, out int threshold)
    {
        threshold = 0;
        if (warning.Seconds <= 0 || !double.IsFinite(warning.Seconds)) return false;
        threshold = minutes.Where(x => warning.Seconds <= x * 60).DefaultIfEmpty(0).Min();
        if (threshold == 0) return false;

        // Scheduled ranges have separate start times. A daily quota's ETA can move
        // while idle, so its identity stays attached to the usage day instead.
        DateTime? start = warning.Kind == RestrictionKind.Scheduled ? warning.Time : null;
        if (!_shown.Add((usageDay, warning.Kind, start, threshold))) return false;
        foreach (int higher in minutes)
            if (higher > threshold) _shown.Add((usageDay, warning.Kind, start, higher));
        return true;
    }
}
