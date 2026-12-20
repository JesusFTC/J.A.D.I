using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace DynamicIsland;

/// <summary>
/// Busca la última release en GitHub y, si es más nueva, descarga JADI.exe,
/// sustituye el ejecutable en marcha (Windows permite renombrar un .exe abierto) y reinicia.
/// </summary>
static class Updater
{
    const string Repo = "JesusFTC/J.A.D.I";
    const string AssetName = "JADI.exe";
    public const string UpdatedArg = "--updated";

    public sealed record Release(Version Version, string Tag, string DownloadUrl);

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("JADI-Updater");
        return c;
    }

    public static Version Current
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    /// <summary>La versión de desarrollo (con DLLs al lado) se actualiza con git, no con esto.</summary>
    public static bool IsDevBuild =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "DynamicIsland.dll"));

    /// <summary>Devuelve la release si es más nueva que la actual; null si estás al día.</summary>
    public static async Task<Release?> CheckAsync()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var res = await Http.SendAsync(req);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var root = doc.RootElement;

        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) return null;
        latest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
        if (latest <= Current) return null;

        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            if (!string.Equals(a.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase)) continue;
            var url = a.GetProperty("browser_download_url").GetString();
            // Solo descargas del propio repositorio en GitHub
            if (url != null && url.StartsWith($"https://github.com/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase))
                return new Release(latest, tag, url);
        }
        return null;
    }

    /// <summary>Descarga, sustituye el .exe y arranca la versión nueva. progress: 0..1.</summary>
    public static async Task InstallAsync(Release r, IProgress<double> progress)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Ruta del ejecutable desconocida");
        var dir = Path.GetDirectoryName(exe)!;
        var tmp = Path.Combine(dir, "JADI.download.tmp");
        var old = exe + ".old";

        using (var res = await Http.GetAsync(r.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            res.EnsureSuccessStatusCode();
            long total = res.Content.Headers.ContentLength ?? -1;
            await using var src = await res.Content.ReadAsStreamAsync();
            await using var dst = File.Create(tmp);
            var buf = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n));
                done += n;
                if (total > 0) progress.Report((double)done / total);
            }
        }

        // Comprobación mínima: tamaño razonable y cabecera "MZ" de un ejecutable
        var info = new FileInfo(tmp);
        using (var fs = File.OpenRead(tmp))
        {
            if (info.Length < 1_000_000 || fs.ReadByte() != 'M' || fs.ReadByte() != 'Z')
            {
                fs.Close();
                File.Delete(tmp);
                throw new InvalidDataException("La descarga no es un ejecutable válido");
            }
        }

        if (File.Exists(old)) File.Delete(old);
        File.Move(exe, old);
        try { File.Move(tmp, exe); }
        catch { File.Move(old, exe); throw; }

        Process.Start(new ProcessStartInfo(exe, UpdatedArg) { UseShellExecute = false, WorkingDirectory = dir });
    }

    /// <summary>Al arrancar: borra el ejecutable anterior que quedó de una actualización.</summary>
    public static void CleanupOld()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe != null && File.Exists(exe + ".old")) File.Delete(exe + ".old");
        }
        catch { /* sigue en uso un momento; se borrará la próxima vez */ }
    }
}
