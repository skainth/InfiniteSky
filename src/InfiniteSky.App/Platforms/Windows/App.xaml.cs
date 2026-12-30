using InfiniteSky.Core.Services.Security;
using Microsoft.UI.Xaml;

namespace InfiniteSky.App.WinUI;

public partial class App : MauiWinUIApplication
{
    public App()
    {
        this.InitializeComponent();
        this.UnhandledException += (_, e) => LogCrash("WinUI.UnhandledException", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("AppDomain.UnhandledException", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => LogCrash("TaskScheduler.UnobservedTaskException", e.Exception);
    }

    protected override MauiApp CreateMauiApp()
    {
        try
        {
            return MauiProgram.CreateMauiApp();
        }
        catch (Exception ex)
        {
            LogCrash("CreateMauiApp", ex);
            throw;
        }
    }

    private const long MaxCrashLogBytes = 1L * 1024 * 1024;

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InfiniteSky");
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "crash.log");
            var backupPath = Path.Combine(dir, "crash.log.1");

            if (File.Exists(logPath) && new FileInfo(logPath).Length >= MaxCrashLogBytes)
            {
                File.Move(logPath, backupPath, overwrite: true);
            }

            var sanitized = ErrorSanitizer.SanitizeException(ex);
            File.AppendAllText(logPath, $"[{DateTime.Now:O}] {source}:{Environment.NewLine}{sanitized}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { }
    }
}
