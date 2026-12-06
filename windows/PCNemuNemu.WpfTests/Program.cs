using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using PCNemuNemu;

internal static class Program
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object? Call(MainWindow window, string name, params object?[] args) =>
        typeof(MainWindow).GetMethod(name, Private)!.Invoke(window, args);
    private static T Get<T>(MainWindow window, string name) =>
        (T)typeof(MainWindow).GetField(name, Private)!.GetValue(window)!;
    private static void Set(MainWindow window, string name, object? value) =>
        typeof(MainWindow).GetField(name, Private)!.SetValue(window, value);
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
    private static void DrainDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle,
            () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    [STAThread]
    private static void Main()
    {
        string path = Path.Combine(AppContext.BaseDirectory, $"wpf-test-{Guid.NewGuid():N}.db");
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        MainWindow? window = null;
        try
        {
            var store = new DataStore(path);
            store.Initialize();
            var (settings, days) = store.LoadConfiguration();
            foreach (var day in days) { day.BlockedEnabled = false; day.LimitEnabled = false; }
            store.SaveConfiguration(settings, days);
            DateOnly usageDay = TimeRules.UsageDay(DateTime.Now, settings.ResetMinute);
            store.AddBypass(usageDay, "isolated audit test");
            window = new MainWindow(store);
            var timer = Get<DispatcherTimer>(window, "_timer");
            timer.Stop();
            var status = (TextBlock)window.FindName("StatusText");
            Assert(status.Text == "今日だけ解除中", "Saved bypass must be visible on initial display");

            // Use the same stop and refresh paths as an I/O error, without opening
            // a modal error message or touching the user's live database.
            Call(window, "StopMonitoring");
            Assert(!timer.IsEnabled, "An error stops monitoring");
            foreach (string language in new[] { "en", "zh", "ja" })
            {
                Call(window, "SetLanguage", language);
                Assert(status.Text is "Stopped: save to resume" or "监控停止·保存设置以恢复" or "監視停止中・設定保存で再開",
                    "Language changes must retain the monitoring error state");
                Assert(!timer.IsEnabled, "Language changes must not silently resume monitoring");
            }
            settings.Language = "ja";
            store.SaveConfiguration(settings, days);
            Call(window, "ApplySavedConfiguration", settings, days, usageDay, 0d, true);
            Assert(timer.IsEnabled && !Get<bool>(window, "_monitoringFailed"),
                "A successful settings save resumes monitoring");
            Assert(status.Text == "今日だけ解除中", "Recovery restores the true restriction state");
            timer.Stop();

            // Simulate power notifications with test mode always enabled. Never
            // suspend or lock the actual workstation.
            Set(window, "_bypass", false);
            DateTime resumed = new(2026, 11, 2, 12, 0, 0);
            DayRule today = days.Single(d => d.Day == resumed.DayOfWeek);
            int minute = resumed.Hour * 60 + resumed.Minute;
            today.BlockedEnabled = true;
            today.Ranges = [new BlockedRange(minute, (minute + 5) % 1440)];
            foreach (PowerModes mode in new[] { PowerModes.Suspend, PowerModes.Resume })
            {
                Set(window, "_graceUntil", DateTime.Now.AddMinutes(-5));
                Set(window, "_restrictionHandled", true);
                Call(window, "PowerChanged", null, new PowerModeChangedEventArgs(mode));
                DrainDispatcher();
                Assert(Get<DateTime?>(window, "_graceUntil") is null && !Get<bool>(window, "_restrictionHandled"),
                    "Power transitions clear the expired grace countdown");
            }
            Call(window, "HandleRestriction", resumed);
            Assert(Get<DateTime?>(window, "_graceUntil") == resumed.AddSeconds(60),
                "A blocked user receives a fresh 60-second grace period after resume");
            Call(window, "CloseGrace");
            Console.WriteLine("WPF startup state, stopped-state localization, recovery and resume grace: PASS");
        }
        finally
        {
            if (window is not null) Call(window, "ExitApplication");
            else application.Shutdown();
            SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
