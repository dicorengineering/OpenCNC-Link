using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Json;

namespace OpenCnc.Desktop;
public partial class App : Application
{
    static App() => WheelScrolling.Register();

    private Mutex? instance;
    public static string DataDirectory { get; } = Environment.GetEnvironmentVariable("OPENCNC_DATA_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenCncLink");
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--identify-start-menu-shortcut"])
        {
            try { StartMenuIdentity.IdentifyShortcut(); Shutdown(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { Shutdown(1); }
            return;
        }
        StartMenuIdentity.IdentifyProcess();
        var directoryHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(DataDirectory)).ToUpperInvariant())));
        instance = new Mutex(true, "Local\\OpenCncLink-" + directoryHash, out bool firstInstance);
        bool launchedAtSignIn = e.Args.FirstOrDefault() == "--startup";
        if (!firstInstance)
        {
            if (!launchedAtSignIn) ThemedMessageDialog.ShowNotice(null, "OpenCNC Link is already open", "Switch to the existing window for this workspace.");
            Shutdown();
            return;
        }
        Directory.CreateDirectory(DataDirectory);
        var level = Enum.TryParse<LogEventLevel>(Environment.GetEnvironmentVariable("OPENCNC_LOG_LEVEL"), true, out var configured) && Enum.IsDefined(configured) ? configured : LogEventLevel.Information;
        Log.Logger = new LoggerConfiguration().MinimumLevel.Is(level).WriteTo.File(new JsonFormatter(), Path.Combine(DataDirectory, "logs", "opencnc-.jsonl"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14, fileSizeLimitBytes: 10_000_000, rollOnFileSizeLimit: true).CreateLogger();
        bool reportingFailure = false;
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            if (reportingFailure) return;
            reportingFailure = true;
            Log.Error("Unhandled UI failure: {Type} {Stack}", args.Exception.GetType().Name, args.Exception.StackTrace);
            try
            {
                File.WriteAllText(Path.Combine(DataDirectory, "crash-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".txt"), args.Exception.GetType().FullName + Environment.NewLine + args.Exception.StackTrace);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning("Could not save the crash report: {Type}", ex.GetType().Name);
            }
            const string message = "Unexpected application failure. Active connections will close. Inspect the CNC before restarting. See local logs.";
            try
            {
                if (Resources.Contains("PrimaryButton")) ThemedMessageDialog.ShowNotice(MainWindow, "OpenCNC Link", message, warning: true);
                else MessageBox.Show(message, "OpenCNC Link", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception) { MessageBox.Show(message, "OpenCNC Link", MessageBoxButton.OK, MessageBoxImage.Error); }
            finally { Shutdown(1); }
        };
        MainWindow = new MainWindow(launchedAtSignIn ? null : e.Args.FirstOrDefault()); MainWindow.Show();
    }
    protected override void OnExit(ExitEventArgs e) { instance?.Dispose(); Log.CloseAndFlush(); base.OnExit(e); }
}
