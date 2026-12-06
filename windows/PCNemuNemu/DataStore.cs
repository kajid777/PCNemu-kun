using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace PCNemuNemu;

public sealed class DataStore
{
    public static string DatabasePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCNemuNemu", "pcnemunemu.db");
    private readonly string _databasePath;
    public string FilePath => _databasePath;

    public DataStore(string? databasePath = null) => _databasePath = databasePath ?? DatabasePath;

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString());
        connection.Open();
        return connection;
    }

    public void Initialize()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS schedules (day INTEGER PRIMARY KEY, enabled INTEGER NOT NULL, limit_minutes INTEGER NOT NULL, limit_enabled INTEGER NOT NULL, blocked_enabled INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS blocked_ranges (id INTEGER PRIMARY KEY, day INTEGER NOT NULL, start_minute INTEGER NOT NULL, end_minute INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS daily_usage (day TEXT PRIMARY KEY, active_seconds REAL NOT NULL);
            CREATE TABLE IF NOT EXISTS emergency_bypass (day TEXT PRIMARY KEY, occurred_at TEXT NOT NULL, reason TEXT NOT NULL);
            """;
        command.ExecuteNonQuery();

        // Keep existing databases from the original single-toggle version usable.
        var scheduleColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var columns = db.CreateCommand())
        {
            columns.CommandText = "PRAGMA table_info(schedules)";
            using var reader = columns.ExecuteReader();
            while (reader.Read()) scheduleColumns.Add(reader.GetString(1));
        }
        if (!scheduleColumns.Contains("limit_enabled") || !scheduleColumns.Contains("blocked_enabled"))
        {
            using var migration = db.BeginTransaction();
            if (!scheduleColumns.Contains("limit_enabled"))
            {
                Execute(db, migration, "ALTER TABLE schedules ADD COLUMN limit_enabled INTEGER NOT NULL DEFAULT 1");
                Execute(db, migration, "UPDATE schedules SET limit_enabled=enabled");
            }
            if (!scheduleColumns.Contains("blocked_enabled"))
            {
                Execute(db, migration, "ALTER TABLE schedules ADD COLUMN blocked_enabled INTEGER NOT NULL DEFAULT 1");
                Execute(db, migration, "UPDATE schedules SET blocked_enabled=enabled");
            }
            migration.Commit();
        }

        using var count = db.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM schedules";
        if ((long)count.ExecuteScalar()! != 0) return;

        using var tx = db.BeginTransaction();
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            int limit = day switch { DayOfWeek.Friday => 300, DayOfWeek.Saturday or DayOfWeek.Sunday => 360, _ => 180 };
            int start = day switch { DayOfWeek.Friday => 90, DayOfWeek.Saturday or DayOfWeek.Sunday => 120, _ => 30 };
            int end = day is DayOfWeek.Saturday or DayOfWeek.Sunday ? 480 : 420;
            Execute(db, tx, "INSERT INTO schedules(day,enabled,limit_minutes,limit_enabled,blocked_enabled) VALUES($d,1,$l,1,1)", ("$d", (int)day), ("$l", limit));
            Execute(db, tx, "INSERT INTO blocked_ranges(day,start_minute,end_minute) VALUES($d,$s,$e)",
                ("$d", (int)day), ("$s", start), ("$e", end));
        }
        SaveSetting(db, tx, "reset_minute", "240");
        SaveSetting(db, tx, "idle_minutes", "5");
        SaveSetting(db, tx, "warning_minutes", "30,10,1");
        SaveSetting(db, tx, "test_mode", "1");
        SaveSetting(db, tx, "auto_start", "0");
        tx.Commit();
    }

    public (AppSettings Settings, List<DayRule> Days) LoadConfiguration()
    {
        using var db = Open();
        var settings = new AppSettings();
        using (var command = db.CreateCommand())
        {
            command.CommandText = "SELECT key,value FROM settings";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                string key = reader.GetString(0), value = reader.GetString(1);
                switch (key)
                {
                    case "reset_minute": settings.ResetMinute = int.Parse(value, CultureInfo.InvariantCulture); break;
                    case "idle_minutes": settings.IdleThresholdMinutes = int.Parse(value, CultureInfo.InvariantCulture); break;
                    case "warning_minutes": settings.WarningMinutes = value.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray(); break;
                    case "test_mode": settings.TestMode = value == "1"; break;
                    case "auto_start": settings.AutoStart = value == "1"; break;
                    case "language": settings.Language = value is "ja" or "en" or "zh" ? value : "ja"; break;
                }
            }
        }
        if (settings.ResetMinute is < 0 or >= 1440 || settings.IdleThresholdMinutes is < 1 or > 120 ||
            settings.WarningMinutes.Length is < 1 or > 10 || settings.WarningMinutes.Any(x => x is < 1 or > 1440) ||
            settings.WarningMinutes.Distinct().Count() != settings.WarningMinutes.Length)
            throw new InvalidDataException("設定値が不正です。");

        var days = new List<DayRule>();
        using (var command = db.CreateCommand())
        {
            command.CommandText = "SELECT day,limit_minutes,limit_enabled,blocked_enabled FROM schedules ORDER BY day";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                int day = reader.GetInt32(0), limit = reader.GetInt32(1);
                if (day is < 0 or > 6 || limit is < 1 or > 1440) throw new InvalidDataException("曜日設定が不正です。");
                days.Add(new DayRule
                {
                    Day = (DayOfWeek)day, LimitMinutes = limit,
                    LimitEnabled = reader.GetInt32(2) != 0,
                    BlockedEnabled = reader.GetInt32(3) != 0
                });
            }
        }
        if (days.Count != 7) throw new InvalidDataException("曜日設定が7日分ありません。");
        using (var command = db.CreateCommand())
        {
            command.CommandText = "SELECT day,start_minute,end_minute FROM blocked_ranges ORDER BY day,id";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                int day = reader.GetInt32(0), start = reader.GetInt32(1), end = reader.GetInt32(2);
                if (day is < 0 or > 6 || start is < 0 or >= 1440 || end is < 0 or >= 1440 || start == end)
                    throw new InvalidDataException("禁止時間帯の設定が不正です。");
                days.Single(d => (int)d.Day == day).Ranges.Add(new BlockedRange(start, end));
            }
        }
        return (settings, days);
    }

    public void SaveConfiguration(AppSettings settings, IReadOnlyList<DayRule> days, Action? beforeCommit = null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        Execute(db, tx, "DELETE FROM blocked_ranges");
        foreach (DayRule day in days)
        {
            Execute(db, tx, "INSERT INTO schedules(day,enabled,limit_minutes,limit_enabled,blocked_enabled) VALUES($d,$e,$l,$le,$be) " +
                "ON CONFLICT(day) DO UPDATE SET enabled=excluded.enabled,limit_minutes=excluded.limit_minutes," +
                "limit_enabled=excluded.limit_enabled,blocked_enabled=excluded.blocked_enabled",
                ("$d", (int)day.Day), ("$e", day.LimitEnabled && day.BlockedEnabled ? 1 : 0),
                ("$l", day.LimitMinutes), ("$le", day.LimitEnabled ? 1 : 0), ("$be", day.BlockedEnabled ? 1 : 0));
            foreach (BlockedRange range in day.Ranges)
                Execute(db, tx, "INSERT INTO blocked_ranges(day,start_minute,end_minute) VALUES($d,$s,$e)",
                    ("$d", (int)day.Day), ("$s", range.StartMinute), ("$e", range.EndMinute));
        }
        SaveSetting(db, tx, "reset_minute", settings.ResetMinute.ToString(CultureInfo.InvariantCulture));
        SaveSetting(db, tx, "idle_minutes", settings.IdleThresholdMinutes.ToString(CultureInfo.InvariantCulture));
        SaveSetting(db, tx, "warning_minutes", string.Join(',', settings.WarningMinutes));
        SaveSetting(db, tx, "test_mode", settings.TestMode ? "1" : "0");
        SaveSetting(db, tx, "auto_start", settings.AutoStart ? "1" : "0");
        SaveSetting(db, tx, "language", settings.Language);
        // External startup registration must succeed before the database commits.
        beforeCommit?.Invoke();
        tx.Commit();
    }

    public void SaveLanguage(string language)
    {
        if (language is not ("ja" or "en" or "zh")) throw new ArgumentOutOfRangeException(nameof(language));
        using var db = Open();
        Execute(db, null, "INSERT INTO settings(key,value) VALUES('language',$language) " +
            "ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$language", language));
    }

    public double GetUsage(DateOnly day)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT active_seconds FROM daily_usage WHERE day=$d";
        command.Parameters.AddWithValue("$d", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return command.ExecuteScalar() is double value ? value : 0;
    }

    public void AddUsage(DateOnly day, double seconds)
    {
        if (seconds <= 0) return;
        using var db = Open();
        Execute(db, null, "INSERT INTO daily_usage(day,active_seconds) VALUES($d,$s) " +
            "ON CONFLICT(day) DO UPDATE SET active_seconds=active_seconds+excluded.active_seconds",
            ("$d", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("$s", seconds));
    }

    public bool HasBypass(DateOnly day)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM emergency_bypass WHERE day=$d";
        command.Parameters.AddWithValue("$d", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return (long)command.ExecuteScalar()! > 0;
    }

    public void AddBypass(DateOnly day, string reason)
    {
        using var db = Open();
        Execute(db, null, "INSERT OR REPLACE INTO emergency_bypass(day,occurred_at,reason) VALUES($d,$t,$r)",
            ("$d", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("$t", DateTimeOffset.Now.ToString("O")), ("$r", reason));
    }

    private static void SaveSetting(SqliteConnection db, SqliteTransaction tx, string key, string value)
        => Execute(db, tx, "INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
            ("$k", key), ("$v", value));

    private static void Execute(SqliteConnection db, SqliteTransaction? tx, string sql, params (string Name, object Value)[] args)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in args) command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }
}
