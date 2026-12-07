using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (T descendant in Visuals<T>(child)) yield return descendant;
        }
    }

    private static bool Hits(Window window, FrameworkElement element, Point localPoint)
    {
        var hit = window.InputHitTest(element.TranslatePoint(localPoint, window)) as DependencyObject;
        while (hit is not null)
        {
            if (ReferenceEquals(hit, element)) return true;
            hit = VisualTreeHelper.GetParent(hit);
        }
        return false;
    }

    private static void CheckCompactUi(MainWindow window)
    {
        Assert(window.Width == 720 && window.Height == 630 && window.MinWidth <= 720,
            "The official window uses the approved compact dimensions");
        var reset = (TextBox)window.FindName("ResetTimeBox");
        var idle = (TextBox)window.FindName("IdleMinutesBox");
        var warnings = (TextBox)window.FindName("WarningMinutesBox");
        var monday = (TextBox)window.FindName("MondayRanges");
        var originals = new[] { reset, idle, warnings, monday }.ToDictionary(x => x, x => x.Text);
        reset.Text = "05:30"; idle.Text = "7"; warnings.Text = "20,5"; monday.Text = "21:30-05:00";
        Assert(ReferenceEquals(Get<TextBox[]>(window, "_scheduleRanges")[0], monday),
            "The visible schedule editor remains the instance read by save handlers");
        Assert(!ReferenceEquals(reset.Parent, ((Viewbox)window.FindName("SettingPage")).Child),
            "Editors render directly at window resolution");
        string output = Path.Combine(AppContext.BaseDirectory, "compact-ui-screenshots");
        Directory.CreateDirectory(output);
        window.Show();
        DrainDispatcher();
        Assert((bool)typeof(MainWindow).GetProperty("FrameRegionInstalled", Private)!.GetValue(window)!,
            "The compact window installs its artwork contour");
        var root = (FrameworkElement)window.Content;
        foreach (string language in new[] { "ja", "en", "zh" })
        {
            Call(window, "SetLanguage", language);
            foreach (int page in new[] { 0, 1, 2 })
            {
                Call(window, "SelectPage", page);
                DrainDispatcher();
                window.UpdateLayout();
                string pageName = new[] { "Home", "Schedule", "Setting" }[page];
                var canvas = (Canvas)((Viewbox)window.FindName(pageName + "Page")).Child;
                foreach (Button button in canvas.Children.OfType<Button>())
                {
                    Assert(button.IsEnabled, "Production buttons are enabled: " + AutomationProperties.GetName(button));
                    Assert(Hits(window, button, new Point(button.ActualWidth / 2, button.ActualHeight / 2)),
                        "Visible button centers remain clickable after compact rendering");
                }
                foreach (TextBox input in Visuals<TextBox>(root).Where(x => x.IsVisible))
                {
                    Assert(input.IsEnabled && input.IsHitTestVisible && input.Opacity == 1 && input.FontSize >= 11,
                        "Visible inputs stay editable and readable");
                    Assert(Hits(window, input, new Point(input.ActualWidth / 2, input.ActualHeight / 2)),
                        "Visible input positions match mouse hit regions");
                }
                foreach (string name in new[] { "SettingHit", "HomeHit", "ScheduleHit", "MinimizeHit", "CloseHit" })
                {
                    var control = (System.Windows.Shapes.Path)window.FindName(name);
                    Rect bounds = control.Data.Bounds;
                    Assert(Hits(window, control, new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2)),
                        "The colored navigation contour remains clickable: " + name);
                    Assert(!control.Data.FillContains(bounds.TopLeft), "Contour corners do not become rectangular targets");
                }
                Assert(reset.Text == "05:30" && idle.Text == "7" && warnings.Text == "20,5" && monday.Text == "21:30-05:00",
                    "Edited values survive page and language switches");
                DpiScale dpi = VisualTreeHelper.GetDpi(window);
                var bitmap = new RenderTargetBitmap((int)Math.Round(root.ActualWidth * dpi.DpiScaleX),
                    (int)Math.Round(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                bitmap.Render(root);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(output, $"{language}-{pageName}.png"));
                encoder.Save(file);
            }
        }
        foreach (var original in originals) original.Key.Text = original.Value;
        Call(window, "SetLanguage", "ja");
        Call(window, "SelectPage", 0);
        window.Hide();
        Console.WriteLine("Compact UI, all 9 localized screens, editable controls, enabled buttons and artwork hit regions: PASS");
    }

    private static void CheckRemainingCountdown(MainWindow window)
    {
        var originalDays = Get<List<DayRule>>(window, "_days");
        double originalUsage = Get<double>(window, "_usedSeconds");
        string originalLanguage = Get<AppSettings>(window, "_settings").Language;
        var remaining = (TextBlock)window.FindName("RemainingText");
        var days = Enum.GetValues<DayOfWeek>()
            .Select(day => new DayRule { Day = day, LimitEnabled = false, BlockedEnabled = true }).ToList();
        days.Single(day => day.Day == DayOfWeek.Monday).Ranges = [new BlockedRange(22 * 60, 7 * 60)];
        DateTime now = new(2026, 10, 19, 20, 30, 0);
        try
        {
            Set(window, "_days", days);
            Set(window, "_usedSeconds", 999999d);
            foreach (var (language, expected) in new[] { ("ja", "1時間30分"), ("en", "1h 30m"), ("zh", "1小时30分钟") })
            {
                Call(window, "SetLanguage", language);
                Call(window, "RefreshDisplay", now);
                Assert(remaining.Text == expected,
                    "Remaining time uses the next blocked start independently of accumulated usage: " + language);
            }
            Call(window, "SetLanguage", "ja");
            Call(window, "RefreshDisplay", now.AddMinutes(1));
            Assert(remaining.Text == "1時間29分", "The displayed countdown updates as time passes");
            Call(window, "RefreshDisplay", now);
            window.Show();
            Call(window, "SelectPage", 0);
            DrainDispatcher();
            var root = (FrameworkElement)window.Content;
            bool HasVisibleText(string text) => Visuals<Control>(root).Any(control => control.IsVisible &&
                control.GetType().Name == "OutlineText" && (string?)control.GetType().GetProperty("Text")!.GetValue(control) == text);
            Assert(HasVisibleText("残り利用時間") && HasVisibleText("1時間30分"),
                "The visible Home screen keeps its original heading and renders the new countdown");
            DpiScale dpi = VisualTreeHelper.GetDpi(window);
            var bitmap = new RenderTargetBitmap((int)Math.Round(root.ActualWidth * dpi.DpiScaleX),
                (int)Math.Round(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(AppContext.BaseDirectory, "compact-ui-screenshots", "remaining-countdown-ja.png")))
                encoder.Save(file);
            Call(window, "RefreshDisplay", now.AddHours(2));
            Assert(remaining.Text == "0時間00分", "Active blocked hours show zero remaining time");
            foreach (DayRule day in days) day.BlockedEnabled = false;
            Call(window, "RefreshDisplay", now);
            Assert(remaining.Text == "制限なし", "An empty enabled schedule shows no limit");
        }
        finally
        {
            Set(window, "_days", originalDays);
            Set(window, "_usedSeconds", originalUsage);
            Call(window, "SetLanguage", originalLanguage);
            Call(window, "RefreshDisplay", DateTime.Now);
            window.Hide();
        }
        Console.WriteLine("Remaining-time countdown, preserved heading, usage independence and 3 languages: PASS");
    }

    private static void CheckClockRollbackPersistence(MainWindow window, DataStore store)
    {
        DateTime now = DateTime.Now;
        DateOnly day = Get<DateOnly>(window, "_usageDay");
        double before = store.GetUsage(day);
        Set(window, "_usedSeconds", before + 10);
        Set(window, "_pendingSeconds", 10d);
        Set(window, "_lastTick", now);
        Set(window, "_lastSave", now.AddHours(1));
        Call(window, "Tick");
        double after = store.GetUsage(day);
        Assert(after >= before + 10 && Get<double>(window, "_pendingSeconds") == 0,
            "Moving the system clock backwards must not postpone usage persistence");
        Assert(Get<DateTime>(window, "_lastSave") < now.AddMinutes(1),
            "The save timestamp is rebased to the corrected clock");
        Set(window, "_lastTick", DateTime.Now);
        Call(window, "Tick");
        Assert(store.GetUsage(day) == after,
            "The next ordinary tick does not persist the same usage twice");
        Console.WriteLine("Clock rollback keeps usage saving active without duplicate writes: PASS");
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
            Assert(timer.IsEnabled, "Production monitoring starts normally");
            timer.Stop();
            var status = (TextBlock)window.FindName("StatusText");
            Assert(status.Text == "今日だけ解除中", "Saved bypass must be visible on initial display");
            CheckCompactUi(window);
            CheckRemainingCountdown(window);
            CheckClockRollbackPersistence(window, store);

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
