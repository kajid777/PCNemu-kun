using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using MessageBox = System.Windows.MessageBox;

namespace PCNemuNemu;

public partial class MainWindow : Window
{
    private const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupName = "PCNemu-kun";
    private const string PreviousStartupName = "PCNemuNemu";
    private readonly DataStore _store;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Forms.NotifyIcon _tray;
    private readonly System.Drawing.Icon? _applicationIcon;
    private readonly ObservableCollection<ScheduleRow> _rows = [];
    private System.Windows.Controls.CheckBox[] _scheduleChecks = [];
    private System.Windows.Controls.TextBox[] _scheduleRanges = [];
    private readonly WarningTracker _warningsShown = new();
    private AppSettings _settings;
    private List<DayRule> _days;
    private DateOnly _usageDay;
    private double _usedSeconds;
    private double _pendingSeconds;
    private DateTime _lastTick;
    private DateTime _lastSave;
    private bool _bypass;
    private bool _sessionLocked;
    private bool _exiting;
    private bool _restrictionHandled;
    private bool _emergencyDialogOpen;
    private bool _monitoringFailed;
    internal bool FrameRegionInstalled { get; private set; }
    private RestrictionKind _currentRestriction;
    private DateTime? _graceUntil;
    private NoticeWindow? _graceWindow;
    private NoticeWindow? _warningWindow;

    public MainWindow(DataStore store)
    {
        InitializeComponent();
        SettingHit.Data = Geometry.Parse(WindowArtwork.SettingPath);
        HomeHit.Data = Geometry.Parse(WindowArtwork.HomePath);
        ScheduleHit.Data = Geometry.Parse(WindowArtwork.SchedulePath);
        MinimizeHit.Data = Geometry.Parse(WindowArtwork.MinimizePath);
        CloseHit.Data = Geometry.Parse(WindowArtwork.ClosePath);
        _store = store;
        (_settings, _days) = _store.LoadConfiguration();
        foreach (DayRule day in _days) day.LimitEnabled = false;
        _usageDay = TimeRules.UsageDay(DateTime.Now, _settings.ResetMinute);
        _usedSeconds = _store.GetUsage(_usageDay);
        _bypass = _store.HasBypass(_usageDay);
        _currentRestriction = TimeRules.Evaluate(DateTime.Now, _days, _settings.ResetMinute, _usedSeconds, _bypass);
        _lastTick = _lastSave = DateTime.Now;
        foreach (DayRule day in _days.OrderBy(d => ((int)d.Day + 6) % 7))
            _rows.Add(ScheduleRow.FromRule(day));
        _scheduleChecks = [MondayCheck, TuesdayCheck, WednesdayCheck, ThursdayCheck, FridayCheck, SaturdayCheck, SundayCheck];
        _scheduleRanges = [MondayRanges, TuesdayRanges, WednesdayRanges, ThursdayRanges, FridayRanges, SaturdayRanges, SundayRanges];
        for (int i = 0; i < _rows.Count; i++)
        {
            _scheduleChecks[i].IsChecked = _rows[i].BlockedEnabled;
            _scheduleRanges[i].Text = _rows[i].Ranges;
        }
        ResetTimeBox.Text = ScheduleRow.FormatMinute(_settings.ResetMinute);
        IdleMinutesBox.Text = _settings.IdleThresholdMinutes.ToString(CultureInfo.InvariantCulture);
        WarningMinutesBox.Text = string.Join(",", _settings.WarningMinutes);
        TestModeCheck.IsChecked = _settings.TestMode;
        AutoStartCheck.IsChecked = _settings.AutoStart;
        _applicationIcon = Environment.ProcessPath is string processPath
            ? System.Drawing.Icon.ExtractAssociatedIcon(processPath)
            : null;
        _tray = new Forms.NotifyIcon
        {
            Icon = _applicationIcon ?? System.Drawing.SystemIcons.Application,
            Text = "PCNemu-kun",
            Visible = true,
            ContextMenuStrip = new Forms.ContextMenuStrip()
        };
        _tray.ContextMenuStrip.Items.Add("開く", null, (_, _) => Dispatcher.BeginInvoke(OpenFromTray));
        _tray.ContextMenuStrip.Items.Add("終了", null, (_, _) => Dispatcher.BeginInvoke(QuitFromButton));
        _tray.DoubleClick += (_, _) => Dispatcher.BeginInvoke(OpenFromTray);
        _timer.Tick += (_, _) => Tick();
        SystemEvents.SessionSwitch += SessionChanged;
        SystemEvents.PowerModeChanged += PowerChanged;
        _timer.Start();
        ApplyLanguage();
    }

    private string Localized(string japanese, string english, string chinese) => _settings.Language switch
    {
        "en" => english,
        "zh" => chinese,
        _ => japanese
    };

    private static ImageSource Artwork(string fileName) =>
        new BitmapImage(new Uri($"pack://application:,,,/Assets/{fileName}", UriKind.Absolute));

    private void ApplyLanguage()
    {
        string suffix = _settings.Language switch { "en" => "En", "zh" => "Zh", _ => "" };
        HomeArtwork.Source = Artwork($"HomeScreen{suffix}.png");
        ScheduleArtwork.Source = Artwork($"ScheduleScreen{suffix}.png");
        SettingArtwork.Source = Artwork(suffix.Length == 0 ? "SettingScreenJaFlags.png" : $"SettingScreen{suffix}.png");
        System.Windows.Media.FontFamily valueFont = new(_settings.Language == "zh" ? "SimHei" : "ＭＳ ゴシック");
        StatusText.FontFamily = TodayUsageText.FontFamily = RemainingText.FontFamily = valueFont;
        _tray.ContextMenuStrip!.Items[0].Text = Localized("開く", "Open", "打开");
        _tray.ContextMenuStrip.Items[1].Text = Localized("終了", "Quit", "退出");
        RefreshDisplay(DateTime.Now);
    }

    private void SetLanguage(string language)
    {
        ButtonSound.Play();
        if (_settings.Language == language) return;
        try
        {
            _store.SaveLanguage(language);
            _settings.Language = language;
            ApplyLanguage();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "PCNemu-kun", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void JapaneseLanguageButton_Click(object sender, RoutedEventArgs e) => SetLanguage("ja");
    private void ChineseLanguageButton_Click(object sender, RoutedEventArgs e) => SetLanguage("zh");
    private void EnglishLanguageButton_Click(object sender, RoutedEventArgs e) => SetLanguage("en");

    private void Tick()
    {
        try
        {
            DateTime now = DateTime.Now;
            double delta = (now - _lastTick).TotalSeconds;
            _lastTick = now;
            DateOnly day = TimeRules.UsageDay(now, _settings.ResetMinute);
            if (day != _usageDay)
            {
                FlushUsage();
                double usedSeconds = _store.GetUsage(day);
                bool bypass = _store.HasBypass(day);
                _usageDay = day;
                _usedSeconds = usedSeconds;
                _bypass = bypass;
                _warningsShown.Clear();
                _restrictionHandled = false;
                _currentRestriction = RestrictionKind.None;
                CloseGrace();
            }
            if (delta > 0 && delta <= 3 && !_sessionLocked && Native.IdleSeconds() < _settings.IdleThresholdMinutes * 60)
            {
                _usedSeconds += delta;
                _pendingSeconds += delta;
            }
            if ((now - _lastSave).TotalSeconds >= 5)
            {
                FlushUsage();
                _lastSave = now;
            }
            HandleRestriction(now);
            RefreshDisplay(now);
        }
        catch (Exception ex)
        {
            StopMonitoring();
            MessageBox.Show(this, Localized(
                    $"監視を停止しました。安全のためロックは行いません。\n問題を解消して「設定を保存」すると監視を再開します。\n\n{ex.Message}",
                    $"Monitoring stopped. Windows will not be locked for safety.\nResolve the issue and save settings to resume monitoring.\n\n{ex.Message}",
                    $"监控已停止。为安全起见，不会锁定 Windows。\n解决问题后，保存设置即可恢复监控。\n\n{ex.Message}"),
                "PCNemu-kun", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void StopMonitoring()
    {
        _monitoringFailed = true;
        _timer.Stop();
        CloseGrace();
        _warningWindow?.Close();
        _warningWindow = null;
        RefreshDisplay(DateTime.Now);
    }

    private void HandleRestriction(DateTime now)
    {
        RestrictionKind kind = TimeRules.Evaluate(now, _days, _settings.ResetMinute, _usedSeconds, _bypass);
        if (kind != _currentRestriction)
        {
            CloseGrace();
            _restrictionHandled = false;
            _currentRestriction = kind;
        }
        if (kind is RestrictionKind.None or RestrictionKind.EmergencyBypass)
        {
            if (kind == RestrictionKind.None && !_sessionLocked) HandleWarning(now);
            return;
        }
        if (_emergencyDialogOpen) return;
        _warningWindow?.Close();
        _warningWindow = null;
        if (_sessionLocked) return;
        if (!_restrictionHandled && _graceUntil is null)
        {
            _graceUntil = now.AddSeconds(60);
            string reason = kind == RestrictionKind.Scheduled
                ? Localized("使用禁止時間帯になりました。", "Blocked hours have begun.", "禁用时段已开始。")
                : Localized("今日の利用上限に達しました。", "Today's usage limit has been reached.", "已达到今日使用上限。");
            string grace = Localized("保存の猶予は60秒です。", "You have 60 seconds to save your work.", "您有60秒保存工作。");
            _graceWindow = new NoticeWindow(
                Localized("そろそろ、おしまいです", "Time to stop", "即将结束"),
                $"{reason}\n{grace}", true, OpenEmergency, _settings.Language);
            _graceWindow.Show();
        }
        if (_graceUntil is not null)
        {
            int remain = Math.Max(0, (int)Math.Ceiling((_graceUntil.Value - now).TotalSeconds));
            _graceWindow?.UpdateMessage(Localized(
                $"作業を保存してください。\nあと {remain} 秒で{(_settings.TestMode ? "ロックの模擬実行" : "Windowsをロック")}します。",
                $"Save your work.\n{(_settings.TestMode ? "Test mode will simulate a lock" : "Windows will lock")} in {remain} seconds.",
                $"请保存工作。\n{remain}秒后{(_settings.TestMode ? "模拟锁定" : "锁定 Windows")}。"));
            if (remain == 0)
            {
                CloseGrace();
                _restrictionHandled = true;
                if (_settings.TestMode)
                {
                    _tray.ShowBalloonTip(5000, "PCNemu-kun", Localized(
                        "テストモード: Windowsはロックしませんでした。",
                        "Test mode: Windows was not locked.",
                        "测试模式：Windows 未被锁定。"), Forms.ToolTipIcon.Info);
                }
                else
                {
                    bool started = Native.LockWorkStation();
                    if (!started)
                    {
                        StopMonitoring();
                        MessageBox.Show(this, Localized(
                            "Windowsをロックできなかったため監視を停止しました。Windowsの状態を確認し、「設定を保存」で再開してください。",
                            "Monitoring stopped because Windows could not be locked. Check Windows and save settings to resume.",
                            "无法锁定 Windows，监控已停止。请检查 Windows 状态，保存设置后恢复。"), "PCNemu-kun");
                    }
                }
            }
        }
    }

    private void HandleWarning(DateTime now)
    {
        var warning = TimeRules.NextWarning(now, _days, _settings.ResetMinute, _usedSeconds);
        if (!_warningsShown.TryMark(_usageDay, warning, _settings.WarningMinutes, out int threshold)) return;
        string at = warning.Time?.ToString("HH:mm") ?? Localized("まもなく", "soon", "即将");
        string warningReason = warning.Reason == "使用禁止時間帯"
            ? Localized("使用禁止時間帯", "blocked hours", "禁用时段")
            : Localized("利用上限", "the usage limit", "使用上限");
        string body = Localized(
            $"{warning.Reason}まで約{threshold}分です。\nロック予定: {at}",
            $"About {threshold} minutes until {warningReason}.\nScheduled lock: {at}",
            $"距离{warningReason}约{threshold}分钟。\n预计锁定：{at}");
        _tray.ShowBalloonTip(8000, "PCNemu-kun", body, Forms.ToolTipIcon.Info);
        _warningWindow?.Close();
        _warningWindow = new NoticeWindow(
            Localized("もうすぐ終了です", "Ending soon", "即将结束"),
            body, false, OpenEmergency, _settings.Language);
        _warningWindow.Show();
        var autoClose = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        NoticeWindow shown = _warningWindow;
        autoClose.Tick += (_, _) =>
        {
            autoClose.Stop();
            if (shown.IsVisible) shown.Close();
            if (_warningWindow == shown) _warningWindow = null;
        };
        autoClose.Start();
    }

    private void RefreshDisplay(DateTime now)
    {
        DayRule rule = _days.Single(d => d.Day == _usageDay.DayOfWeek);
        TimeSpan used = TimeSpan.FromSeconds(Math.Max(0, _usedSeconds));
        TodayUsageText.Text = Localized(
            $"{(int)used.TotalHours}時間{used.Minutes:00}分",
            $"{(int)used.TotalHours}h {used.Minutes:00}m",
            $"{(int)used.TotalHours}小时{used.Minutes:00}分钟");
        int remainingMinutes = Math.Max(0, (int)Math.Ceiling((rule.LimitMinutes * 60.0 - _usedSeconds) / 60.0));
        RemainingText.Text = rule.LimitEnabled
            ? Localized($"{remainingMinutes}分", $"{remainingMinutes} min", $"{remainingMinutes}分钟")
            : Localized("制限なし", "No limit", "无限制");
        StatusText.Text = _monitoringFailed
            ? Localized("監視停止中・設定保存で再開", "Stopped: save to resume", "监控停止·保存设置以恢复")
            : _sessionLocked ? Localized("Windowsがロック中", "Windows locked", "Windows已锁定") : _currentRestriction switch
        {
            RestrictionKind.EmergencyBypass => Localized("今日だけ解除中", "Paused today", "今日已暂停"),
            RestrictionKind.Scheduled => _graceUntil is null
                ? Localized("使用禁止時間帯", "Blocked hours", "禁用时段")
                : Localized("保存猶予中", "Save your work", "请保存工作"),
            RestrictionKind.DailyLimit => _graceUntil is null
                ? Localized("利用上限に到達", "Limit reached", "已达上限")
                : Localized("保存猶予中", "Save your work", "请保存工作"),
            _ => Native.IdleSeconds() >= _settings.IdleThresholdMinutes * 60
                ? Localized("アイドル中（計測停止）", "Idle", "空闲中")
                : Localized("利用中", "In use", "使用中")
        };
    }

    private void FlushUsage()
    {
        if (_pendingSeconds <= 0) return;
        _store.AddUsage(_usageDay, _pendingSeconds);
        _pendingSeconds = 0;
    }

    private void CloseGrace()
    {
        _graceUntil = null;
        if (_graceWindow is not null)
        {
            _graceWindow.Close();
            _graceWindow = null;
        }
    }

    private void OpenEmergency()
    {
        ButtonSound.Play();
        if (_bypass)
        {
            MessageBox.Show(this, Localized(
                "今日はすでに緊急解除しています。",
                "Emergency pause has already been used today.",
                "今天已经使用过紧急暂停。"), "PCNemu-kun");
            return;
        }
        bool hadGrace = _graceUntil is not null;
        double graceRemaining = hadGrace ? Math.Max(0, (_graceUntil!.Value - DateTime.Now).TotalSeconds) : 0;
        var dialog = new EmergencyDialog(_graceWindow is null ? this : _graceWindow, _settings.Language);
        bool approved;
        _emergencyDialogOpen = true;
        try { approved = dialog.ShowDialog() == true; }
        finally
        {
            _emergencyDialogOpen = false;
            _lastTick = DateTime.Now;
            if (hadGrace && _graceUntil is not null)
                _graceUntil = DateTime.Now.AddSeconds(Math.Max(15, graceRemaining));
        }
        if (!approved) return;
        try
        {
            _store.AddBypass(_usageDay, dialog.Reason);
            _bypass = true;
            CloseGrace();
            _warningWindow?.Close();
            _warningWindow = null;
            _currentRestriction = RestrictionKind.EmergencyBypass;
            RefreshDisplay(DateTime.Now);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Localized(
                    $"緊急解除を保存できませんでした。\n{ex.Message}",
                    $"Emergency pause could not be saved.\n{ex.Message}",
                    $"无法保存紧急暂停。\n{ex.Message}"),
                Localized("エラー", "Error", "错误"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BypassButton_Click(object sender, RoutedEventArgs e) => OpenEmergency();
    private void CheckBox_Click(object sender, RoutedEventArgs e) => ButtonSound.Play();

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        ButtonSound.Play();
        try
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].LimitEnabled = false;
                _rows[i].BlockedEnabled = _scheduleChecks[i].IsChecked == true;
                _rows[i].Ranges = _scheduleRanges[i].Text;
            }
            if (!ScheduleRow.TryMinute(ResetTimeBox.Text.Trim(), out int reset))
                throw new FormatException(Localized(
                    "利用日の切り替わり時刻は HH:mm 形式で入力してください。",
                    "Enter the day rollover time in HH:mm format.",
                    "请按 HH:mm 格式输入每日切换时间。"));
            if (!int.TryParse(IdleMinutesBox.Text, out int idle) || idle is < 1 or > 120)
                throw new FormatException(Localized(
                    "アイドル判定時間は1〜120分で入力してください。",
                    "Enter an idle threshold from 1 to 120 minutes.",
                    "空闲判定时间须为1至120分钟。"));
            int[] warnings = WarningMinutesBox.Text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(x => int.TryParse(x, out int n) ? n : -1).ToArray();
            if (warnings.Length is < 1 or > 10 || warnings.Any(x => x is < 1 or > 1440) || warnings.Distinct().Count() != warnings.Length)
                throw new FormatException(Localized(
                    "通知タイミングは1〜1440分の数値を、重複なしでカンマ区切りで入力してください。",
                    "Enter distinct alert times from 1 to 1440 minutes, separated by commas.",
                    "通知时间须为1至1440分钟，使用逗号分隔且不能重复。"));
            var days = _rows.Select(r => r.ToRule()).ToList();
            var settings = new AppSettings
            {
                ResetMinute = reset,
                IdleThresholdMinutes = idle,
                WarningMinutes = warnings,
                TestMode = TestModeCheck.IsChecked == true,
                AutoStart = AutoStartCheck.IsChecked == true,
                Language = _settings.Language
            };
            if (_settings.TestMode && !settings.TestMode && MessageBox.Show(this,
                    Localized("実際のWindowsロックを有効にします。現在のスケジュールを確認しましたか？",
                        "This will enable actual Windows locking. Have you checked the schedule?",
                        "这将启用真正的 Windows 锁定。您确认过日程设置了吗？"),
                    Localized("ロック機能を有効にする", "Enable Windows locking", "启用 Windows 锁定"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            FlushUsage();
            DateOnly day = TimeRules.UsageDay(DateTime.Now, reset);
            double usedSeconds = day == _usageDay ? _usedSeconds : _store.GetUsage(day);
            bool bypass = day == _usageDay ? _bypass : _store.HasBypass(day);
            SaveConfigurationWithAutoStart(settings, days);
            ApplySavedConfiguration(settings, days, day, usedSeconds, bypass);
            MessageBox.Show(this, Localized("設定を保存しました。", "Settings saved.", "设置已保存。"), "PCNemu-kun");
        }
        catch (Exception ex)
        {
            string message = ex is FormatException && ex.Message.StartsWith("禁止時間帯", StringComparison.Ordinal)
                ? Localized(ex.Message,
                    "Invalid blocked hours. Use HH:mm-HH:mm, separating multiple ranges with semicolons.",
                    "禁用时段格式无效。请使用 HH:mm-HH:mm，多个时段用分号分隔。")
                : ex.Message;
            MessageBox.Show(this, message,
                Localized("設定を保存できませんでした", "Could not save settings", "无法保存设置"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ApplySavedConfiguration(AppSettings settings, List<DayRule> days,
        DateOnly day, double usedSeconds, bool bypass)
    {
        _settings = settings;
        _days = days;
        if (day != _usageDay)
        {
            _usageDay = day;
            _usedSeconds = usedSeconds;
            _bypass = bypass;
        }
        _restrictionHandled = false;
        _warningsShown.Clear();
        CloseGrace();
        _warningWindow?.Close();
        _warningWindow = null;
        _currentRestriction = TimeRules.Evaluate(DateTime.Now, _days, settings.ResetMinute, _usedSeconds, _bypass);
        _monitoringFailed = false;
        _lastTick = _lastSave = DateTime.Now;
        _timer.Start();
        RefreshDisplay(DateTime.Now);
    }

    private void SaveConfigurationWithAutoStart(AppSettings settings, List<DayRule> days)
    {
        using var key = Registry.CurrentUser.CreateSubKey(StartupKey, true)
            ?? throw new InvalidOperationException("自動起動の設定を開けませんでした。");
        var snapshots = new[] { StartupName, PreviousStartupName }.Select(name =>
        {
            object? value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            return (Name: name, Value: value, Kind: value is null ? RegistryValueKind.String : key.GetValueKind(name));
        }).ToArray();
        bool startupTouched = false;
        try
        {
            _store.SaveConfiguration(settings, days, () =>
            {
                startupTouched = true;
                SetAutoStart(key, settings.AutoStart);
            });
        }
        catch (Exception saveError)
        {
            if (startupTouched)
            {
                try
                {
                    foreach (var snapshot in snapshots)
                    {
                        if (snapshot.Value is null) key.DeleteValue(snapshot.Name, false);
                        else key.SetValue(snapshot.Name, snapshot.Value, snapshot.Kind);
                    }
                }
                catch (Exception restoreError)
                {
                    throw new AggregateException(Localized(
                        "設定を保存できず、自動起動の復元にも失敗しました。自動起動設定を確認してください。",
                        "Settings could not be saved or startup settings restored. Check automatic startup.",
                        "无法保存设置或恢复自动启动设置。请检查自动启动。"), saveError, restoreError);
                }
            }
            throw;
        }
    }

    private static void SetAutoStart(RegistryKey key, bool enabled)
    {
        if (enabled)
        {
            string path = Environment.ProcessPath ?? throw new InvalidOperationException("実行ファイルの場所が不明です。");
            key.SetValue(StartupName, $"\"{path}\" --minimized");
        }
        else key.DeleteValue(StartupName, false);
        key.DeleteValue(PreviousStartupName, false);
    }

    private void SessionChanged(object? sender, SessionSwitchEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _lastTick = DateTime.Now;
            if (e.Reason == SessionSwitchReason.SessionLock)
            {
                _sessionLocked = true;
                CloseGrace();
                _restrictionHandled = true;
            }
            else if (e.Reason == SessionSwitchReason.SessionUnlock)
            {
                _sessionLocked = false;
                _restrictionHandled = false;
            }
        });
    }

    private void PowerChanged(object? sender, PowerModeChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _lastTick = DateTime.Now;
            if (e.Mode is PowerModes.Suspend or PowerModes.Resume)
            {
                CloseGrace();
                _warningWindow?.Close();
                _warningWindow = null;
                _restrictionHandled = false;
            }
        });
    }

    private void OpenFromTray()
    {
        ButtonSound.Play();
        ShowFromTray();
    }

    internal void ShowFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitApplication()
    {
        _exiting = true;
        _timer.Stop();
        try { FlushUsage(); } catch { /* Ending the process must remain possible. */ }
        SystemEvents.SessionSwitch -= SessionChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
        CloseGrace();
        _warningWindow?.Close();
        _tray.Visible = false;
        _tray.Dispose();
        _applicationIcon?.Dispose();
        System.Windows.Application.Current.Shutdown();
    }

    private void QuitFromButton()
    {
        ButtonSound.Play(finishBeforeExit: true);
        ExitApplication();
    }

    private void ExitButton_Click(object sender, RoutedEventArgs e) => QuitFromButton();

    internal void SelectPage(int index)
    {
        HomePage.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        SchedulePage.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        SettingPage.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HomeHit_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ButtonSound.Play();
        SelectPage(0);
        e.Handled = true;
    }

    private void ScheduleHit_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ButtonSound.Play();
        SelectPage(1);
        e.Handled = true;
    }

    private void SettingHit_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ButtonSound.Play();
        SelectPage(2);
        e.Handled = true;
    }

    private void MinimizeHit_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ButtonSound.Play();
        WindowState = WindowState.Minimized;
        e.Handled = true;
    }

    private void CloseHit_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ButtonSound.Play();
        Close();
        e.Handled = true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativePoint(int x, int y)
    {
        public readonly int X = x;
        public readonly int Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreatePolygonRgn(NativePoint[] points, int count, int fillMode);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetClientRect(IntPtr window, out NativeRect rectangle);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr handle);

    private void Window_SourceInitialized(object sender, EventArgs e)
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowMessageHook);
    }

    private IntPtr WindowMessageHook(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmDpiChanged = 0x02E0;
        if (message == WmDpiChanged)
            Dispatcher.BeginInvoke(ApplyFrameOutline, DispatcherPriority.Loaded);
        return IntPtr.Zero;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e) => ApplyFrameOutline();

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsLoaded) Dispatcher.BeginInvoke(ApplyFrameOutline, DispatcherPriority.Loaded);
    }

    private void ApplyFrameOutline()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || !GetClientRect(handle, out NativeRect client)) return;
        int pixelWidth = client.Right - client.Left;
        int pixelHeight = client.Bottom - client.Top;
        if (pixelWidth <= 0 || pixelHeight <= 0) return;
        NativePoint[] points = WindowArtwork.Outline.Select(point => new NativePoint(
            (int)Math.Round(point.X * (double)pixelWidth / WindowArtwork.SourceWidth),
            (int)Math.Round(point.Y * (double)pixelHeight / WindowArtwork.SourceHeight))).ToArray();
        IntPtr region = CreatePolygonRgn(points, points.Length, 2);
        if (region == IntPtr.Zero) return;
        FrameRegionInstalled = SetWindowRgn(handle, region, true) != 0;
        if (!FrameRegionInstalled) DeleteObject(region);
    }
    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is System.Windows.Controls.Image)
            DragMove();
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (_exiting) return;
        e.Cancel = true;
        WindowState = WindowState.Minimized;
        ShowInTaskbar = true;
    }
}
