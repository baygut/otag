using System.IO;
using System.Reflection;
using System.Windows;

namespace Otag.Win;

public static class Program
{
    [STAThread]
    public static int Main(string[] arguments)
    {
        // The speech model runs in a process of its own; see SpeechServer.
        if (arguments is [SpeechServer.Argument, ..]) return SpeechServer.Run(arguments);
        if (arguments is ["--self-check", ..]) return SelfCheck.Run(arguments.ElementAtOrDefault(1));

        using var only = new Mutex(true, @"Local\Otag.Running", out var isFirst);
        using var again = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Otag.Open");
        if (!isFirst) { again.Set(); return 0; } // Opening it again shows its window.

        Log.Open(Path.Combine(OtagApp.Folder, "Logs"));
        Log.Write($"Otag {Assembly.GetExecutingAssembly().GetName().Version} on {Environment.OSVersion.VersionString}, {Environment.ProcessorCount} threads, {Graphics.Memory:0.#} GB graphics, language {Thread.CurrentThread.CurrentUICulture.Name}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"FATAL: {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("a task", e.Exception); e.SetObserved(); };

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Resources.MergedDictionaries.Add(Theme.Styles);
        // A fault in one window must not end the assistant.
        application.DispatcherUnhandledException += (_, e) => { Log.Error("the main thread", e.Exception); e.Handled = true; };
        OtagApp? app = null;
        application.Startup += (_, _) =>
        {
            try { app = new OtagApp(); app.Begin(); }
            catch (Exception error)
            {
                Log.Error("the start", error);
                MessageBox.Show(Texts.L($"Otag açılamadı: {error.Message}\n\nKayıt: {Log.Path}", $"Otag could not start: {error.Message}\n\nLog: {Log.Path}"), "Otag", MessageBoxButton.OK, MessageBoxImage.Error);
                application.Shutdown(1);
            }
        };
        application.SessionEnding += (_, _) => app?.Save();
        application.Exit += (_, _) => app?.End();
        var waiting = ThreadPool.RegisterWaitForSingleObject(again, (_, _) => application.Dispatcher.BeginInvoke(() => Guard.Run("opening again", () => app?.ShowHome())), null, Timeout.Infinite, false);
        var code = application.Run();
        waiting.Unregister(null);
        only.ReleaseMutex();
        return code;
    }
}
