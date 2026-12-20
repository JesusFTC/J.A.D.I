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
            Shutdown();
            return;
        }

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
