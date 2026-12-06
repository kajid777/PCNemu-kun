using PCNemuNemu;
using Microsoft.Data.Sqlite;

static void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

var enteredRange = ScheduleRow.ParseRanges("21:30-5:00").Single();
Assert(enteredRange.StartMinute == 1290 && enteredRange.EndMinute == 300, "Single-digit hour is accepted");
Assert(ScheduleRow.TryMinute("05:00", out int paddedMinute) && paddedMinute == 300, "Padded hour is accepted");
Assert(!ScheduleRow.TryMinute("24:00", out _) && !ScheduleRow.TryMinute("5:0", out _), "Invalid clock times are rejected");

var days = Enum.GetValues<DayOfWeek>()
    .Select(d => new DayRule { Day = d, LimitEnabled = true, BlockedEnabled = true, LimitMinutes = 180 })
    .ToList();
days.Single(d => d.Day == DayOfWeek.Sunday).Ranges.Add(new BlockedRange(23 * 60, 2 * 60));
Assert(TimeRules.IsBlocked(new DateTime(2026, 10, 18, 23, 30, 0), days), "Sunday late block");
Assert(TimeRules.IsBlocked(new DateTime(2026, 10, 19, 1, 30, 0), days), "Cross-midnight block");
Assert(!TimeRules.IsBlocked(new DateTime(2026, 10, 19, 2, 0, 0), days), "Cross-midnight end is exclusive");
days.Single(d => d.Day == DayOfWeek.Monday).BlockedEnabled = false;
Assert(!TimeRules.IsBlocked(new DateTime(2026, 10, 19, 1, 30, 0), days), "Disabled day ignores overnight spill");
days.Single(d => d.Day == DayOfWeek.Monday).BlockedEnabled = true;
Assert(TimeRules.UsageDay(new DateTime(2026, 10, 14, 3, 59, 0), 240) == new DateOnly(2026, 10, 13), "Before reset");
Assert(TimeRules.UsageDay(new DateTime(2026, 10, 14, 4, 0, 0), 240) == new DateOnly(2026, 10, 14), "At reset");
Assert(TimeRules.Evaluate(new DateTime(2026, 10, 19, 1, 0, 0), days, 240, 1000 * 60, false) == RestrictionKind.Scheduled, "Schedule priority");
Assert(TimeRules.Evaluate(new DateTime(2026, 10, 19, 1, 0, 0), days, 240, 1000 * 60, true) == RestrictionKind.EmergencyBypass, "Emergency priority");
Assert(TimeRules.Evaluate(new DateTime(2026, 10, 19, 12, 0, 0), days, 240, 180 * 60, false) == RestrictionKind.DailyLimit, "Daily limit");
days.Single(d => d.Day == DayOfWeek.Monday).LimitEnabled = false;
Assert(TimeRules.Evaluate(new DateTime(2026, 10, 19, 12, 0, 0), days, 240, 1000 * 60, false) == RestrictionKind.None, "No daily cap while limit is disabled");
Assert(TimeRules.IsBlocked(new DateTime(2026, 10, 19, 1, 30, 0), days), "Blocked hours remain active without a daily cap");
days.Single(d => d.Day == DayOfWeek.Monday).LimitEnabled = true;
Assert(TimeRules.NextBlockedStart(new DateTime(2026, 10, 18, 22, 0, 0), days) == new DateTime(2026, 10, 18, 23, 0, 0), "Next blocked start");

var countdownDays = Enum.GetValues<DayOfWeek>()
    .Select(d => new DayRule { Day = d, LimitEnabled = false, BlockedEnabled = false }).ToList();
Assert(TimeRules.MinutesUntilBlocked(new DateTime(2026, 10, 19, 20, 30, 0), countdownDays) is null,
    "No enabled blocked hours means no countdown");
var countdownMonday = countdownDays.Single(d => d.Day == DayOfWeek.Monday);
countdownMonday.BlockedEnabled = true;
countdownMonday.Ranges = [new BlockedRange(22 * 60, 7 * 60)];
Assert(TimeRules.MinutesUntilBlocked(new DateTime(2026, 10, 19, 20, 30, 0), countdownDays) == 90,
    "Remaining time counts down to the next scheduled block without a daily cap");
Assert(TimeRules.MinutesUntilBlocked(new DateTime(2026, 10, 19, 20, 30, 1), countdownDays) == 90 &&
       TimeRules.MinutesUntilBlocked(new DateTime(2026, 10, 19, 20, 31, 0), countdownDays) == 89,
    "The countdown rounds partial minutes up and updates at minute boundaries");
Assert(TimeRules.MinutesUntilBlocked(new DateTime(2026, 10, 19, 21, 59, 59), countdownDays) == 1,
    "The final second before a block still shows one minute");
Assert(TimeRules.MinutesUntilBlocked(new DateTime(2026, 10, 19, 22, 0, 0), countdownDays) == 0,
    "A block that has just started shows zero, not next week's countdown");
countdownDays.Single(d => d.Day == DayOfWeek.Tuesday).BlockedEnabled = true;
Assert(TimeRules.MinutesUntilBlocked(new DateTime(2026, 10, 20, 1, 30, 0), countdownDays) == 0,
    "An active overnight block shows zero after midnight");
Assert(TimeRules.MinutesUntilBlocked(new DateTime(2026, 10, 20, 7, 0, 0), countdownDays) == 9540,
    "After a block ends the countdown finds next week's enabled interval");
countdownMonday.BlockedEnabled = false;
Assert(TimeRules.MinutesUntilBlocked(new DateTime(2026, 10, 19, 20, 30, 0), countdownDays) is null,
    "Disabled ranges do not create a countdown");

var warningDays = Enum.GetValues<DayOfWeek>()
    .Select(d => new DayRule { Day = d, LimitEnabled = false, BlockedEnabled = true }).ToList();
warningDays.Single(d => d.Day == DayOfWeek.Monday).Ranges =
    [new BlockedRange(10 * 60, 11 * 60), new BlockedRange(18 * 60, 19 * 60)];
var tracker = new WarningTracker();
DateOnly warningDay = new(2026, 10, 19);
int[] alertMinutes = [30, 10, 1];
RestrictionWarning WarningAt(int hour, int minute) =>
    TimeRules.NextWarning(new DateTime(2026, 10, 19, hour, minute, 0), warningDays, 240, 0);
Assert(tracker.TryMark(warningDay, WarningAt(9, 30), alertMinutes, out int first) && first == 30,
    "Morning interval gets its 30-minute warning");
Assert(!tracker.TryMark(warningDay, WarningAt(9, 31), alertMinutes, out _), "A warning is not repeated every tick");
Assert(tracker.TryMark(warningDay, WarningAt(9, 50), alertMinutes, out int closer) && closer == 10,
    "The closer threshold still fires");
Assert(tracker.TryMark(warningDay, WarningAt(17, 30), alertMinutes, out int second) && second == 30,
    "A second interval on the same day also gets its warning");
Assert(tracker.TryMark(warningDay, WarningAt(17, 59), alertMinutes, out int nearest) && nearest == 1,
    "A missed threshold uses the nearest warning");
Assert(!tracker.TryMark(warningDay, WarningAt(17, 55), alertMinutes, out _),
    "Older thresholds do not reappear after a clock adjustment");
var quota = new RestrictionWarning(600, "quota", new DateTime(2026, 10, 19, 12, 0, 0), RestrictionKind.DailyLimit);
Assert(tracker.TryMark(warningDay, quota, alertMinutes, out _), "Quota warning is independent of schedule warnings");
Assert(!tracker.TryMark(warningDay, quota with { Time = quota.Time!.Value.AddMinutes(5) }, alertMinutes, out _),
    "An idle-shifted quota ETA does not repeat a warning");
Assert(!tracker.TryMark(warningDay, quota with { Seconds = double.PositiveInfinity }, alertMinutes, out _),
    "An absent restriction never warns");

string dbPath = Path.Combine(AppContext.BaseDirectory, $"test-{Guid.NewGuid():N}.db");
try
{
    var store = new DataStore(dbPath);
    store.Initialize();
    var (settings, configuredDays) = store.LoadConfiguration();
    Assert(settings.TestMode && settings.ResetMinute == 240 && settings.Language == "ja", "Safe defaults");
    Assert(configuredDays.Count == 7, "Seven day schedule");
    store.SaveLanguage("en");
    var (languageOnly, _) = store.LoadConfiguration();
    Assert(languageOnly.Language == "en" && languageOnly.IdleThresholdMinutes == 5,
        "Language switches immediately without saving unrelated settings");
    configuredDays.Single(d => d.Day == DayOfWeek.Monday).LimitMinutes = 45;
    configuredDays.Single(d => d.Day == DayOfWeek.Monday).LimitEnabled = false;
    configuredDays.Single(d => d.Day == DayOfWeek.Monday).Ranges.Add(new BlockedRange(22 * 60, 1 * 60));
    settings.IdleThresholdMinutes = 7;
    settings.WarningMinutes = [25, 5, 1];
    settings.Language = "zh";
    store.SaveConfiguration(settings, configuredDays);
    var (reloaded, rules) = store.LoadConfiguration();
    Assert(reloaded.IdleThresholdMinutes == 7 && rules.Single(d => d.Day == DayOfWeek.Monday).LimitMinutes == 45, "Configuration persists");
    Assert(reloaded.WarningMinutes.SequenceEqual([25, 5, 1]), "Warning times persist");
    Assert(reloaded.Language == "zh", "Language persists with configuration");
    Assert(!rules.Single(d => d.Day == DayOfWeek.Monday).LimitEnabled && rules.Single(d => d.Day == DayOfWeek.Monday).BlockedEnabled, "Independent switches persist");
    Assert(rules.Single(d => d.Day == DayOfWeek.Monday).Ranges.Count == 2, "Blocked ranges persist");
    settings.Language = "en";
    configuredDays.Single(d => d.Day == DayOfWeek.Monday).Ranges.Clear();
    bool startupAttempted = false;
    try
    {
        store.SaveConfiguration(settings, configuredDays, () =>
        {
            startupAttempted = true;
            throw new IOException("Simulated startup registration failure");
        });
        throw new Exception("A failed startup update must fail the whole save");
    }
    catch (IOException) { }
    var (afterFailure, daysAfterFailure) = store.LoadConfiguration();
    Assert(startupAttempted && afterFailure.Language == "zh" &&
        daysAfterFailure.Single(d => d.Day == DayOfWeek.Monday).Ranges.Count == 2,
        "A startup failure rolls back every database setting and range");
    using (var db = new SqliteConnection($"Data Source={dbPath}"))
    {
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "CREATE TRIGGER fail_save BEFORE UPDATE ON settings BEGIN SELECT RAISE(ABORT, 'audit failure'); END";
        command.ExecuteNonQuery();
    }
    startupAttempted = false;
    try
    {
        store.SaveConfiguration(settings, configuredDays, () => startupAttempted = true);
        throw new Exception("An injected database failure must fail the save");
    }
    catch (SqliteException) { }
    var (afterDatabaseFailure, rangesAfterDatabaseFailure) = store.LoadConfiguration();
    Assert(!startupAttempted && afterDatabaseFailure.Language == "zh" &&
        rangesAfterDatabaseFailure.Single(d => d.Day == DayOfWeek.Monday).Ranges.Count == 2,
        "A database write failure rolls back configuration without touching startup registration");
    var day = new DateOnly(2026, 10, 14);
    store.AddUsage(day, 12.5);
    store.AddUsage(day, 3.5);
    Assert(Math.Abs(store.GetUsage(day) - 16) < 0.01, "Usage accumulates");
    store.AddBypass(day, "急用");
    Assert(store.HasBypass(day), "Emergency bypass persists");
    using (var db = new SqliteConnection($"Data Source={dbPath}"))
    {
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='restriction_events'";
        Assert((long)command.ExecuteScalar()! == 0, "History table is not created");
    }
}
finally
{
    SqliteConnection.ClearAllPools();
    if (File.Exists(dbPath)) File.Delete(dbPath);
}
string legacyPath = Path.Combine(AppContext.BaseDirectory, $"legacy-{Guid.NewGuid():N}.db");
try
{
    using (var db = new SqliteConnection($"Data Source={legacyPath}"))
    {
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "CREATE TABLE schedules(day INTEGER PRIMARY KEY, enabled INTEGER NOT NULL, limit_minutes INTEGER NOT NULL);";
        command.ExecuteNonQuery();
        for (int day = 0; day < 7; day++)
        {
            command.CommandText = $"INSERT INTO schedules(day,enabled,limit_minutes) VALUES({day},{(day == 1 ? 0 : 1)},180)";
            command.ExecuteNonQuery();
        }
    }
    var store = new DataStore(legacyPath);
    store.Initialize();
    var (_, rules) = store.LoadConfiguration();
    Assert(!rules.Single(d => d.Day == DayOfWeek.Monday).LimitEnabled &&
           !rules.Single(d => d.Day == DayOfWeek.Monday).BlockedEnabled, "Legacy disabled day migrates to both switches off");
    Assert(rules.Single(d => d.Day == DayOfWeek.Tuesday).LimitEnabled &&
           rules.Single(d => d.Day == DayOfWeek.Tuesday).BlockedEnabled, "Legacy enabled day migrates to both switches on");
}
finally
{
    SqliteConnection.ClearAllPools();
    if (File.Exists(legacyPath)) File.Delete(legacyPath);
}
Console.WriteLine("Time rules, per-interval warnings, SQLite rollback/persistence and history removal: PASS");
