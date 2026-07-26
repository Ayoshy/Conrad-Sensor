using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ConradSensor;

internal static class TrayIconRenderer
{
    public static Icon Create(double? celsius, ThermalLevel level)
    {
        const int size = 64;
        using var bitmap = new Bitmap(
            size,
            size,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.Transparent);

        var accent = level switch
        {
            ThermalLevel.Hot => Color.FromArgb(255, 123, 114),
            ThermalLevel.Warm => Color.FromArgb(255, 190, 85),
            ThermalLevel.Unavailable => Color.FromArgb(140, 151, 168),
            _ => Color.FromArgb(85, 230, 165)
        };

        using var background = new SolidBrush(Color.FromArgb(255, 20, 25, 32));
        using var border = new Pen(accent, 6);
        graphics.FillEllipse(background, 4, 4, 56, 56);
        graphics.DrawEllipse(border, 7, 7, 50, 50);

        var text = celsius is null ? "–" : Math.Round(celsius.Value).ToString("0");
        using var font = new Font(
            "Segoe UI",
            text.Length >= 3 ? 17 : 20,
            FontStyle.Bold,
            GraphicsUnit.Pixel);
        using var textBrush = new SolidBrush(Color.White);
        var measured = graphics.MeasureString(text, font);
        graphics.DrawString(
            text,
            font,
            textBrush,
            (size - measured.Width) / 2,
            (size - measured.Height) / 2 - 1);

        var handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}
