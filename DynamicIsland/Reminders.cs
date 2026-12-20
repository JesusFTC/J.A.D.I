using System.Globalization;
using System.Text.RegularExpressions;

namespace DynamicIsland;

sealed record Reminder(DateTime When, string Text);

/// <summary>Recordatorios escritos en lenguaje natural: "llamar a mamá en 20 min", "pagar a las 18:30".</summary>
static class Reminders
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    const string Num = @"(\d+(?:[.,]\d+)?|un|una|uno|dos|tres|cuatro|cinco|diez|quince|veinte|treinta)";

    static readonly Regex Relative = new(
        @"\b(?:en|dentro\s+de)\s+(?:(media)\s+hora|" + Num + @"\s*(h|hr|hrs|horas?)(?:\s*(?:y\s*)?(\d+)\s*(?:m|min|mins|minutos?))?(?:\s+y\s+media)?|"
        + Num + @"\s*(m|min|mins|minutos?)|" + Num + @"\s*(s|seg|segs|segundos?))\b", O);

    static readonly Regex Clock = new(
        @"\b(?:(mañana|pasado\s+mañana|hoy)\s+)?a\s+las?\s+(\d{1,2})(?:[:.](\d{2}))?(?:\s*(am|pm|a\.\s?m\.|p\.\s?m\.|de\s+la\s+mañana|de\s+la\s+tarde|de\s+la\s+noche))?(?:\s+(?:de\s+)?(mañana|pasado\s+mañana))?", O);

    static double Number(string s) => s.ToLowerInvariant() switch
    {
        "un" or "una" or "uno" => 1, "dos" => 2, "tres" => 3, "cuatro" => 4, "cinco" => 5,
        "diez" => 10, "quince" => 15, "veinte" => 20, "treinta" => 30,
        _ => double.Parse(s.Replace(',', '.'), CultureInfo.InvariantCulture),
    };

    public static Reminder? Parse(string input, DateTime now)
    {
        input = input.Trim();
        if (input.Length == 0) return null;
        DateTime? when = null;
        Match m = Relative.Match(input);
        if (m.Success)
        {
            TimeSpan span;
            if (m.Groups[1].Success) span = TimeSpan.FromMinutes(30);
            else if (m.Groups[2].Success)
            {
                span = TimeSpan.FromHours(Number(m.Groups[2].Value));
                if (m.Groups[4].Success) span += TimeSpan.FromMinutes(int.Parse(m.Groups[4].Value));
                if (m.Value.EndsWith("media", StringComparison.OrdinalIgnoreCase)) span += TimeSpan.FromMinutes(30);
            }
            else if (m.Groups[5].Success) span = TimeSpan.FromMinutes(Number(m.Groups[5].Value));
            else span = TimeSpan.FromSeconds(Number(m.Groups[7].Value));
            if (span <= TimeSpan.Zero || span > TimeSpan.FromDays(7)) return null;
            when = now + span;
        }
        else
        {
            m = Clock.Match(input);
            if (!m.Success) return null;
            int h = int.Parse(m.Groups[2].Value);
            int min = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
            if (h > 23 || min > 59) return null;
            var mer = m.Groups[4].Value.ToLowerInvariant().Replace(" ", "").Replace(".", "");
            bool pm = mer is "pm" || mer.Contains("tarde") || mer.Contains("noche");
            bool am = mer is "am" || mer.Contains("delamañana");
            if (pm && h < 12) h += 12;
            if (am && h == 12) h = 0;
            var dayWord = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[5].Value).ToLowerInvariant();
            int days = dayWord.StartsWith("pasado") ? 2 : dayWord == "mañana" ? 1 : 0;
            var t = now.Date.AddDays(days).AddHours(h).AddMinutes(min);
            if (days == 0 && t <= now)
            {
                // "a las 6" a las 15:00 → las 18:00; si no, mañana
                if (!am && !pm && h < 12 && t.AddHours(12) > now) t = t.AddHours(12);
                else t = t.AddDays(1);
            }
            when = t;
        }
        var text = (input[..m.Index] + " " + input[(m.Index + m.Length)..]).Trim();
        text = Regex.Replace(text, @"\s{2,}", " ").Trim(' ', ',', '.', ';', ':', '-');
        text = Regex.Replace(text, @"^(recu[eé]rdame|av[ií]same|recordar)\s+(que\s+|de\s+)?", "", O).Trim();
        if (text.Length == 0) text = "Recordatorio";
        else text = char.ToUpper(text[0]) + text[1..];
        return new Reminder(when.Value, text);
    }

    public static List<Reminder> Load() =>
        Settings.Reminders.Select(s =>
        {
            var i = s.IndexOf('|');
            return i > 0 && long.TryParse(s[..i], out var ticks) ? new Reminder(new DateTime(ticks), s[(i + 1)..]) : null;
        }).OfType<Reminder>().OrderBy(r => r.When).ToList();

    public static void Save(IEnumerable<Reminder> list)
    {
        Settings.Reminders = list.OrderBy(r => r.When).Select(r => r.When.Ticks + "|" + r.Text).ToList();
        Settings.Save();
    }

    public static string When(DateTime t, DateTime now)
    {
        var span = t - now;
        if (span.TotalSeconds < 60) return $"en {Math.Max(1, (int)Math.Ceiling(span.TotalSeconds))} s";
        if (span.TotalMinutes < 60) return $"en {(int)Math.Ceiling(span.TotalMinutes)} min";
        var day = t.Date == now.Date ? "" : t.Date == now.Date.AddDays(1) ? "mañana " : t.ToString("ddd d ", new CultureInfo("es-ES"));
        return $"{day}a las {t:HH:mm}";
    }
}
