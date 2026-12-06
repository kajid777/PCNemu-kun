using System.Threading;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace PCNemuNemu;

public partial class App : Application
{
    private const string ShowWindowEventName = @"Local\PCNemuNemu-ShowWindow";
    private Mutex? _singleInstance;
    private bool _ownsMutex;
    private EventWaitHandle? _showWindowEvent;
    private RegisteredWaitHandle? _showWindowRegistration;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? testDatabase = e.Args.FirstOrDefault(a => a.StartsWith("--database=", StringComparison.Ordinal))?["--database=".Length..];
        string testSuffix = testDatabase is null ? "" : "-Test-" +
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(testDatabase)))[..16];
        string eventName = ShowWindowEventName + testSuffix;
        _singleInstance = new Mutex(true, "Local\\PCNemuNemu-SingleInstance" + testSuffix, out bool created);
        _ownsMutex = created;
        if (!created)
        {
            try
            {
                using var showEvent = EventWaitHandle.OpenExisting(eventName);
                showEvent.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                MessageBox.Show("PCNemu-kunは既に起動しています。通知領域のアイコンをダブルクリックして開いてください。", "PCNemu-kun");
            }
            Shutdown();
            return;
        }

        try
        {
            _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
            _showWindowRegistration = ThreadPool.RegisterWaitForSingleObject(_showWindowEvent, (_, timedOut) =>
            {
                if (!timedOut && !Dispatcher.HasShutdownStarted)
                    Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.ShowFromTray());
            }, null, Timeout.Infinite, false);
            var store = new DataStore(testDatabase);
            store.Initialize();
            var window = new MainWindow(store);
            MainWindow = window;
            if (e.Args.Contains("--minimized")) window.WindowState = WindowState.Minimized;
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"保存データを読み込めませんでした。安全のためロック機能を起動しません。\n\n{ex.Message}\n\n保存先: {DataStore.DatabasePath}", "PCNemu-kun", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showWindowRegistration?.Unregister(null);
        _showWindowEvent?.Dispose();
        if (_singleInstance is not null)
        {
            if (_ownsMutex) _singleInstance.ReleaseMutex();
            _singleInstance.Dispose();
        }
        base.OnExit(e);
    }
}
