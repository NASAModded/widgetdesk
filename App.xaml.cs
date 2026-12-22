using System.Threading;
using Microsoft.UI.Xaml;
using WidgetDesk.Services;

namespace WidgetDesk;

public partial class App : Application
{
    private const string MutexName = @"Local\WidgetDesk.SingleInstance";
    private Mutex? _instanceMutex;
    private WidgetShell? _shell;

    public App()
    {
        InitializeComponent();

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Write("unhandled: " + e.ExceptionObject);

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Write("unobserved: " + e.Exception.Message);
            e.SetObserved();
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _instanceMutex = new Mutex(true, MutexName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            // Another copy already owns the desktop; do not spawn a duplicate.
            Exit();
            return;
        }

        var commandLine = Environment.GetCommandLineArgs();
        var fromStartup = commandLine.Any(a => string.Equals(a, "--startup", StringComparison.OrdinalIgnoreCase));
        var openSettings = commandLine.Any(a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase));

        _shell = new WidgetShell();
        _shell.Start(fromStartup, openSettings);
    }
}
