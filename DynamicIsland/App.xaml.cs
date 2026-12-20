using System.Runtime.InteropServices;
using System.Windows;

namespace DynamicIsland;

public partial class App : Application
{
    Mutex? _mutex;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string? title);

    protected override void OnStartup(StartupEventArgs e)
    {
        bool autostart = e.Args.Contains(AutoStart.Arg);
        Log.Write($"Inicio v{Updater.Current}{(autostart ? " (con Windows)" : "")}");

        // Errores fuera del hilo de la interfaz: que queden en el log
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Write("Fatal: " + a.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Write(a.Exception); a.SetObserved(); };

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
                Log.Write("Ya había otra isla abierta: se cierra esta");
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
        if (autostart) WaitForDesktop();
        try
        {
            MainWindow = new MainWindow();
            MainWindow.Show();
        }
        catch (Exception ex)
        {
            // Al iniciar sesión algún servicio de Windows puede no estar listo: reintentar una vez
            Log.Write(ex);
            Thread.Sleep(5000);
            MainWindow = new MainWindow();
            MainWindow.Show();
        }
    }

    /// <summary>Con Windows: esperar a que la barra de tareas exista y darle unos segundos al escritorio.</summary>
    static void WaitForDesktop()
    {
        var until = DateTime.Now.AddSeconds(60);
        while (FindWindow("Shell_TrayWnd", null) == IntPtr.Zero && DateTime.Now < until) Thread.Sleep(500);
        Thread.Sleep(3000);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Write($"Salida (código {e.ApplicationExitCode})");
        _mutex?.Dispose();
        base.OnExit(e);
    }
}

static class Log
{
    static readonly string PathFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DynamicIsland.log");

    public static void Write(object msg)
    {
        try
        {
            var info = new System.IO.FileInfo(PathFile);
            if (info.Exists && info.Length > 512 * 1024) info.Delete();
        }
        catch { }
        try { System.IO.File.AppendAllText(PathFile, $"[{DateTime.Now:HH:mm:ss}] {msg}{Environment.NewLine}"); }
        catch { /* ignorar */ }
    }
}
