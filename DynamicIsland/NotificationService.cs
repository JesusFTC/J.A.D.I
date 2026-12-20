using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;

namespace DynamicIsland;

public sealed record IslandNotification(string AppId, string Title, string Body, string? Attribution, BitmapSource? Image, string? ProtocolLaunch);

/// <summary>
/// Detecta las notificaciones nuevas de Windows (WhatsApp, Discord, navegadores...).
/// La API oficial (UserNotificationListener) solo funciona en apps empaquetadas, así que
/// se lee en modo solo lectura la base de datos donde Windows guarda las notificaciones
/// del usuario. No se envía nada fuera del equipo.
/// </summary>
public sealed class NotificationService : IDisposable
{
    static readonly string DbPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        @"Microsoft\Windows\Notifications\wpndatabase.db");

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };

    readonly Dispatcher _ui;
    readonly CancellationTokenSource _cts = new();
    long _last = -1;

    public event Action<IslandNotification>? Received;

    public NotificationService(Dispatcher ui) => _ui = ui;

    public void Start() => Task.Run(() => LoopAsync(_cts.Token));

    async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await PollAsync(); }
            catch (Exception ex) { Log.Write(ex); }
            try { await Task.Delay(1000, ct); }
            catch { break; }
        }
    }

    async Task PollAsync()
    {
        if (!File.Exists(DbPath)) return;
        var found = new List<(string app, string payload, long arrival)>();

        using (var con = new SqliteConnection($"Data Source={DbPath};Mode=ReadOnly"))
        {
            con.Open();
            if (_last < 0)
            {
                // Al arrancar no mostramos las antiguas
                using var first = con.CreateCommand();
                first.CommandText = "SELECT IFNULL(MAX([Order]), 0) FROM Notification";
                _last = Convert.ToInt64(first.ExecuteScalar());
                return;
            }

            using var cmd = con.CreateCommand();
            cmd.CommandText =
                "SELECT n.[Order], h.PrimaryId, n.Payload, n.ArrivalTime FROM Notification n " +
                "JOIN NotificationHandler h ON h.RecordId = n.HandlerId " +
                "WHERE n.[Order] > $last AND n.Type = 'toast' ORDER BY n.[Order]";
            cmd.Parameters.AddWithValue("$last", _last);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                _last = Math.Max(_last, r.GetInt64(0));
                var raw = r.IsDBNull(2) ? null : r.GetValue(2);
                string payload = raw switch
                {
                    byte[] b => Encoding.UTF8.GetString(b),
                    string s => s,
                    _ => "",
                };
                found.Add((r.GetString(1), payload, r.IsDBNull(3) ? 0 : r.GetInt64(3)));
            }
        }

        foreach (var (app, payload, arrival) in found)
        {
            // Ignorar las que se re-guardan tarde (actualizaciones de notificaciones viejas)
            if (arrival > 0 && (DateTime.UtcNow - DateTime.FromFileTimeUtc(arrival)).TotalSeconds > 60) continue;

            var parsed = Parse(payload);
            if (parsed == null) continue;
            var (title, body, img, attribution, launch) = parsed.Value;
            if (title.Length == 0 && body.Length == 0) continue;

            var image = await LoadImageAsync(img);
            var n = new IslandNotification(app, title, body, attribution, image, launch);
            _ = _ui.InvokeAsync(() => Received?.Invoke(n));
        }
    }

    static (string title, string body, string? image, string? attribution, string? launch)? Parse(string xml)
    {
        try
        {
            var doc = XDocument.Parse(xml);
            var binding = doc.Descendants("binding")
                              .FirstOrDefault(b => (string?)b.Attribute("template") == "ToastGeneric")
                          ?? doc.Descendants("binding").FirstOrDefault();
            if (binding == null) return null;

            var texts = binding.Descendants("text").ToList();
            var attribution = texts.FirstOrDefault(t => (string?)t.Attribute("placement") == "attribution")?.Value.Trim();
            var main = texts.Where(t => t.Attribute("placement") == null)
                            .Select(t => t.Value.Trim())
                            .Where(s => s.Length > 0)
                            .ToList();

            string title = main.ElementAtOrDefault(0) ?? "";
            string body = string.Join(" · ", main.Skip(1));

            var image = binding.Descendants("image")
                .OrderByDescending(i => (string?)i.Attribute("placement") == "appLogoOverride")
                .Select(i => (string?)i.Attribute("src"))
                .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));

            // Enlace directo (p. ej. whatsapp://...) cuando la notificación se activa por protocolo
            var root = doc.Root;
            string? launch = null;
            if ((string?)root?.Attribute("activationType") == "protocol")
                launch = ((string?)root.Attribute("launch"))?.Trim();

            return (title, body, image, string.IsNullOrWhiteSpace(attribution) ? null : attribution, launch);
        }
        catch
        {
            return null;
        }
    }

    static async Task<BitmapSource?> LoadImageAsync(string? src)
    {
        if (string.IsNullOrWhiteSpace(src)) return null;
        try
        {
            byte[]? data = null;
            if (src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                src.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                data = await Http.GetByteArrayAsync(src);
            }
            else
            {
                string path = src;
                if (Uri.TryCreate(src, UriKind.Absolute, out var uri))
                {
                    if (!uri.IsFile) return null; // ms-appx:, ms-appdata:... no accesibles
                    path = uri.LocalPath;
                }
                if (File.Exists(path)) data = await File.ReadAllBytesAsync(path);
            }
            if (data == null || data.Length == 0) return null;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 96;
            bmp.StreamSource = new MemoryStream(data);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose() => _cts.Cancel();
}
