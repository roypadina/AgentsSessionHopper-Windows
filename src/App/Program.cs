using System.Windows;
using System.Windows.Threading;
using PadinaKit;
using SessionHopper.Platform;

namespace SessionHopper.App;

internal static class Program
{
    private const string Name = "AgentsSessionHopper";
    private static int reported;

    /// <summary>The setup watches this start until then and takes an error code as "go back". A message would wait for a click meanwhile.</summary>
    private static long quietUntil;

    [STAThread]
    private static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error) Report(error);
        };
        try { return Run(args); }
        catch (Exception error)
        {
            Report(error);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        var options = StartOptions.Read(args);
        if (StartOptions.Watched(args)) quietUntil = Environment.TickCount64 + 35_000;
        if (RealFolders.Refused() is { } why) return Refuse(why);

        var dispatcher = Dispatcher.CurrentDispatcher;
        Desktop? desktop = null;
        using var instance = SingleInstance.Claim(Name, options.Line, text => dispatcher.BeginInvoke(() => desktop?.Told(StartOptions.Read(text.Split(' ')))));
        // Told the running copy. For a clean-up there must not be one: it would set things up again.
        if (instance is null) return options.Order == StartOptions.Cleanup ? 1 : 0;
        if (options.Order == StartOptions.Quit) return 0;

        var executable = Environment.ProcessPath!;
        var shipped = Path.Combine(Path.GetDirectoryName(executable)!, "sessionhopper.exe");
        var env = HopperEnvironment.Current(shipped);
        env.SelfPath = StandingProgram.At(env.Paths.Root);
        if (options.Order == StartOptions.Cleanup) return Cleanup.Run(env, WindowsDesktop.Starter(executable));
        if (!File.Exists(shipped)) return Refuse("AgentsSessionHopper needs sessionhopper.exe beside its own executable.");

        Cleanup.Forget();
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            instance.StopTaking();
            Report(e.Exception);
            application.Shutdown(1);
        };

        Look.Start(application);
        using (desktop = new Desktop(application, env, executable, shipped, options, instance.StopTaking))
        {
            application.SessionEnding += (_, e) => e.Cancel = !desktop.SessionEnding();
            desktop.Start();
            return application.Run();
        }
    }

    private static int Refuse(string sentence)
    {
        Say(sentence);
        return 1;
    }

    private static void Report(Exception error)
    {
        if (Interlocked.Exchange(ref reported, 1) != 0) return;
        var site = error.TargetSite;
        var place = site is null ? "" : $" in {site.DeclaringType?.Name}.{site.Name}";
        Say(error.GetType().Name + place);
    }

    private static void Say(string text)
    {
        if (Environment.TickCount64 >= quietUntil) MessageBox.Show(text, Name, MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
