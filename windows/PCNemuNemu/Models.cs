using System.Text.RegularExpressions;

namespace PCNemuNemu;

public sealed record BlockedRange(int StartMinute, int EndMinute);

public sealed class DayRule
{
    public DayOfWeek Day { get; init; }
    public bool LimitEnabled { get; set; } = true;
    public bool BlockedEnabled { get; set; } = true;
    public int LimitMinutes { get; set; } = 180;
    public List<BlockedRange> Ranges { get; set; } = [];
}

public sealed class AppSettings
{
    public int ResetMinute { get; set; } = 240;
    public int IdleThresholdMinutes { get; set; } = 5;
    public int[] WarningMinutes { get; set; } = [30, 10, 1];
    public bool TestMode { get; set; } = true;
    public bool AutoStart { get; set; }
    public string Language { get; set; } = "ja";
}

public sealed class ScheduleRow
{
    public DayOfWeek Day { get; init; }
    public string DayName => Day switch
    {
        DayOfWeek.Monday => "月曜日", DayOfWeek.Tuesday => "火曜日",
        DayOfWeek.Wednesday => "水曜日", DayOfWeek.Thursday => "木曜日",
        DayOfWeek.Friday => "金曜日", DayOfWeek.Saturday => "土曜日", _ => "日曜日"
    };
    public bool LimitEnabled { get; set; }
    public bool BlockedEnabled { get; set; }
    public int LimitMinutes { get; set; }
    public string Ranges { get; set; } = "";

    public DayRule ToRule() => new()
    {
        Day = Day, LimitEnabled = LimitEnabled, BlockedEnabled = BlockedEnabled, LimitMinutes = LimitMinutes,
        Ranges = ParseRanges(Ranges)
    };

    public static ScheduleRow FromRule(DayRule rule) => new()
    {
        Day = rule.Day, LimitEnabled = rule.LimitEnabled, BlockedEnabled = rule.BlockedEnabled, LimitMinutes = rule.LimitMinutes,
        Ranges = string.Join("; ", rule.Ranges.Select(r => $"{FormatMinute(r.StartMinute)}-{FormatMinute(r.EndMinute)}"))
    };

    public static List<BlockedRange> ParseRanges(string value)
    {
        var result = new List<BlockedRange>();
        if (string.IsNullOrWhiteSpace(value)) return result;
        foreach (string part in value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string[] ends = part.Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length != 2 || !TryMinute(ends[0], out int start) || !TryMinute(ends[1], out int end))
                throw new FormatException($"禁止時間帯「{part}」を読み取れません。例: 21:30-5:00（分は2桁）。");
            if (start == end)
                throw new FormatException($"禁止時間帯「{part}」の開始と終了は異なる時刻にしてください。");
            result.Add(new BlockedRange(start, end));
        }
        return result;
    }

    public static bool TryMinute(string value, out int minute)
    {
        minute = 0;
        Match match = Regex.Match(value, @"^([0-9]{1,2}):([0-9]{2})$");
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out int hour) ||
            !int.TryParse(match.Groups[2].Value, out int minutes) || hour > 23 || minutes > 59)
            return false;
        minute = hour * 60 + minutes;
        return true;
    }

    public static string FormatMinute(int minute) => $"{minute / 60:00}:{minute % 60:00}";
}
