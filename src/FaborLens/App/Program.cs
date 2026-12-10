using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace FaborLens;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Report(e.ExceptionObject as Exception, false);

        // Only one copy may run, otherwise the two would fight over the hotkeys.
        using var single = new Mutex(true, "FaborLens.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            System.Windows.MessageBox.Show(AppInfo.Name + " is already running. Look for its icon in the system tray.",
                AppInfo.Name, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return;
        }

        // Starting takes a second or two (the .NET runtime, then the Windows text readers), so
        // show a splash straight away. Not when started with Windows, which should be silent.
        bool minimised = args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        // Developer tool: "--render-screens <folder>" saves pictures of every page, then exits.
        int renderAt = Array.IndexOf(args, "--render-screens");
        string? renderFolder = renderAt >= 0 && renderAt + 1 < args.Length ? args[renderAt + 1] : null;
        _quiet = renderFolder != null;

        // Developer tool: "--model-digests <file>" writes the on-device models' versions and checksums.
        int digestsAt = Array.IndexOf(args, "--model-digests");
        if (digestsAt >= 0 && digestsAt + 1 < args.Length)
        {
            File.WriteAllText(args[digestsAt + 1], ModelStore.DescribeAllAsync().GetAwaiter().GetResult());
            return;
        }

        System.Windows.SplashScreen? splash = minimised || renderFolder != null ? null : ShowSplash();

        try
        {
            var app = new System.Windows.Application
            {
                ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown
            };
            app.DispatcherUnhandledException += (_, e) =>
            {
                Report(e.Exception, true);
                e.Handled = true;
            };

            using var controller = new Controller(app);
            bool started = controller.Start(minimised || renderFolder != null);
            if (started && renderFolder != null)
            {
                controller.RenderScreens(renderFolder);
                return;
            }
            CloseSplash(splash, started ? SplashFade : TimeSpan.Zero);
            if (started) app.Run();
        }
        catch (Exception ex)
        {
            CloseSplash(splash, TimeSpan.Zero);
            Report(ex, true);
        }
    }

    /// <summary>True when running unattended, where a message box would wait for ever.</summary>
    private static bool _quiet;

    private static readonly TimeSpan SplashFade = TimeSpan.FromMilliseconds(250);

    private static System.Windows.SplashScreen? ShowSplash()
    {
        try
        {
            // Loading the settings takes a few milliseconds and lets the splash match the theme.
            bool dark = Theme.IsDark(Settings.Load().Theme);
            var splash = new System.Windows.SplashScreen(dark ? "splash.png" : "splash-light.png");
            // Not topmost, so a start-up message box is never hidden behind it.
            splash.Show(false, false);
            return splash;
        }
        catch (Exception)
        {
            // The splash is decoration; the app starts fine without it.
            return null;
        }
    }

    private static void CloseSplash(System.Windows.SplashScreen? splash, TimeSpan fade)
    {
        try
        {
            splash?.Close(fade);
        }
        catch (Exception)
        {
            // As above.
        }
    }

    private const long MaxLogBytes = 256 * 1024;

    /// <summary>Writes the error to crash.log in the app's data folder and, when possible, shows it.</summary>
    private static void Report(Exception? ex, bool show)
    {
        string text = DateTime.Now.ToString("s") + Environment.NewLine + (ex?.ToString() ?? "Unknown error") + Environment.NewLine + Environment.NewLine;
        try
        {
            string log = Path.Combine(Settings.DataFolder, "crash.log");
            // Start the log again once it is large, so it cannot grow without limit.
            if (File.Exists(log) && new FileInfo(log).Length > MaxLogBytes) File.Delete(log);
            File.AppendAllText(log, text);
        }
        catch
        {
            // Reporting an error must never raise another one.
        }
        Console.Error.WriteLine(text);
        if (!show || _quiet) return;
        try
        {
            System.Windows.MessageBox.Show(text, AppInfo.Name + " error",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
        catch
        {
            // No desktop to show it on; the log has it.
        }
    }
}
