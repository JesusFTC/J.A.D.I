using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace DynamicIsland;

/// <summary>Clima actual con Open-Meteo (gratis, sin clave ni cuenta). Solo se envía la ciudad o sus coordenadas.</summary>
static class Weather
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    static Weather() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("JADI-Weather");

    public sealed record Place(string Name, double Lat, double Lon);
    public sealed record Now(double Temp, int Code, bool IsDay);

    public static async Task<Place?> FindAsync(string city)
    {
        var url = "https://geocoding-api.open-meteo.com/v1/search?count=1&language=es&format=json&name=" + Uri.EscapeDataString(city.Trim());
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) return null;
        var r = results[0];
        var name = r.GetProperty("name").GetString() ?? city;
        if (r.TryGetProperty("country", out var c) && c.GetString() is { Length: > 0 } country) name += ", " + country;
        return new Place(name, r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble());
    }

    public static async Task<Now?> CurrentAsync(double lat, double lon)
    {
        var inv = CultureInfo.InvariantCulture;
        var url = $"https://api.open-meteo.com/v1/forecast?latitude={lat.ToString(inv)}&longitude={lon.ToString(inv)}&current=temperature_2m,weather_code,is_day";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        var cur = doc.RootElement.GetProperty("current");
        return new Now(cur.GetProperty("temperature_2m").GetDouble(), cur.GetProperty("weather_code").GetInt32(),
            cur.GetProperty("is_day").GetInt32() == 1);
    }

    /// <summary>Símbolo y descripción para un código WMO.</summary>
    public static (string symbol, string text) Describe(int code, bool day) => code switch
    {
        0 => (day ? "☀" : "☾", "Despejado"),
        1 or 2 => (day ? "⛅" : "☾", "Parcialmente nublado"),
        3 => ("☁", "Nublado"),
        45 or 48 => ("≋", "Niebla"),
        >= 51 and <= 57 => ("☂", "Llovizna"),
        >= 61 and <= 67 or >= 80 and <= 82 => ("☂", "Lluvia"),
        >= 71 and <= 77 or 85 or 86 => ("❄", "Nieve"),
        >= 95 => ("⚡", "Tormenta"),
        _ => ("☁", "Nublado"),
    };
}
