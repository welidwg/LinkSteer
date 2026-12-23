using System.Windows;
using Wpf.Ui.Appearance;

namespace LinkSteer.App;

public partial class App : Application, IDisposable
{
    private const string MutexName = @"Local\LinkSteer.SingleInstance";
    private const string ShowEventName = @"Local\LinkSteer.ShowWindow";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;

    protected override void OnStartup(StartupEventArgs e)
    {
        _instanceMutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            try
            {
                using var evt = EventWaitHandle.OpenExisting(ShowEventName);
                evt.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                // First instance is still initializing.
            }

            _instanceMutex.Dispose();
            _instanceMutex = null;
            Shutdown();
            return;
        }

        base.OnStartup(e);
        ApplicationThemeManager.ApplySystemTheme();

        bool startMinimized = e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
        var window = new MainWindow();
        MainWindow = window;
        if (!startMinimized)
        {
            window.Show();
        }

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        var listener = new Thread(() =>
        {
            while (_showEvent is not null)
            {
                try
                {
                    if (!_showEvent.WaitOne())
                    {
                        break;
                    }
                    Dispatcher.Invoke(window.ShowFromTray);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
            }
        })
        { IsBackground = true, Name = "LinkSteer.SingleInstanceListener" };
        listener.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Dispose();
        base.OnExit(e);
    }

    public void Dispose()
    {
        _showEvent?.Dispose();
        _showEvent = null;
        _instanceMutex?.Dispose();
        _instanceMutex = null;
        GC.SuppressFinalize(this);
    }
}
