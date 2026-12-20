using System.Windows;

namespace DynamicIsland;

public partial class App : Application
{
    Mutex? _mutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Una sola instancia
        _mutex = new Mutex(true, "DynamicIsland.SingleInstance.v1", out bool created);
        if (!created)
        {
            // Tras una actualización, la versión anterior tarda un momento en cerrarse
            bool updated = e.Args.Contains(Updater.UpdatedArg);
            try { created = updated && _mutex.WaitOne(TimeSpan.FromSeconds(15)); }
            catch (AbandonedMutexException) { created = true; }
            if (!created)
            {
                Shutdown();
                return;
            }
        }
        Updater.CleanupOld();

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write(args.Exception);
            args.Handled = true;
        };

        base.OnStartup(e);
        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mutex?.Dispose();
        base.OnExit(e);
    }
}

static class Log
{
    static readonly string PathFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DynamicIsland.log");

    public static void Write(object msg)
    {
        try { System.IO.File.AppendAllText(PathFile, $"[{DateTime.Now:HH:mm:ss}] {msg}{Environment.NewLine}"); }
        catch { /* ignorar */ }
    }
}
