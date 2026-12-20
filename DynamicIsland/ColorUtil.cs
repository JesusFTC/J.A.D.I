using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland;

static class ColorUtil
{
    /// <summary>Color dominante y saturado de la portada (para barras, progreso y brillo).</summary>
    public static Color ExtractAccent(BitmapSource src)
    {
        try
        {
            var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            var scaled = new TransformedBitmap(conv, new ScaleTransform(16.0 / conv.PixelWidth, 16.0 / conv.PixelHeight));
            int w = scaled.PixelWidth, h = scaled.PixelHeight;
            var px = new byte[w * h * 4];
            scaled.CopyPixels(px, w * 4, 0);

            double r = 0, g = 0, b = 0, total = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double pb = px[i], pg = px[i + 1], pr = px[i + 2];
                double max = Math.Max(pr, Math.Max(pg, pb)), min = Math.Min(pr, Math.Min(pg, pb));
                double sat = max <= 0 ? 0 : (max - min) / max;
                double val = max / 255.0;
                double weight = sat * sat * val + 0.002;
                r += pr * weight; g += pg * weight; b += pb * weight; total += weight;
            }
            var (hh, s, v) = ToHsv(r / total, g / total, b / total);
            if (s < 0.08) return Color.FromRgb(235, 235, 235); // portada en blanco y negro
            s = Math.Clamp(s * 1.15, 0.45, 0.9);
            v = Math.Max(v, 0.88);
            return FromHsv(hh, s, v);
        }
        catch
        {
            return Colors.White;
        }
    }

    static (double h, double s, double v) ToHsv(double r, double g, double b)
    {
        r /= 255; g /= 255; b /= 255;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    static Color FromHsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    public static Color Lerp(Color a, Color b, double t) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    public static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
