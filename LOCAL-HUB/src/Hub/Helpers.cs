using System.Drawing.Drawing2D;

namespace LocalAiServer.Hub;

/// <summary>"Start with Windows": an HKCU Run entry (per user, no administrator rights) that starts the hub minimised in the tray.</summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "LocalAIServer";

    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(Name, $"\"{Environment.ProcessPath}\" --minimized");
            else key.DeleteValue(Name, throwOnMissingValue: false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { }
    }
}

/// <summary>The app icon, drawn in code from LANDING-PAGE/assets/miles-mark.svg: one route drawn as an M, from home (the square, your PC)
/// to you (the Signal dot), on a Paper tile.</summary>
internal static class AppIcon
{
    public static Icon Create()
    {
        using var bmp = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var night = Color.FromArgb(0x10, 0x20, 0x2F);
            using (var tile = new GraphicsPath())
            {
                const int r = 12;
                tile.AddArc(0, 0, r * 2, r * 2, 180, 90);
                tile.AddArc(63 - r * 2, 0, r * 2, r * 2, 270, 90);
                tile.AddArc(63 - r * 2, 63 - r * 2, r * 2, r * 2, 0, 90);
                tile.AddArc(0, 63 - r * 2, r * 2, r * 2, 90, 90);
                tile.CloseFigure();
                using var paper = new SolidBrush(Color.FromArgb(0xF6, 0xF2, 0xEA));
                g.FillPath(paper, tile);
            }
            g.ScaleTransform(64f / 48f, 64f / 48f); // the SVG's 48×48 view box
            using var route = new GraphicsPath();
            route.AddLine(11f, 37f, 11f, 18f);
            route.AddBezier(11f, 18f, 11f, 11f, 18.5f, 10f, 21.6f, 15.6f);
            route.AddLine(21.6f, 15.6f, 24f, 22.5f);
            route.AddLine(24f, 22.5f, 26.4f, 15.6f);
            route.AddBezier(26.4f, 15.6f, 29.5f, 10f, 37f, 11f, 37f, 18f);
            route.AddLine(37f, 18f, 37f, 37f);
            using var pen = new Pen(night, 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawPath(pen, route);
            using var nightBrush = new SolidBrush(night);
            g.FillRectangle(nightBrush, 6f, 32.5f, 10f, 10f);
            using var signal = new SolidBrush(Color.FromArgb(0xFF, 0x5B, 0x24));
            g.FillEllipse(signal, 37f - 6.2f, 37f - 6.2f, 12.4f, 12.4f);
            using var dot = new SolidBrush(Color.FromArgb(0xF6, 0xF2, 0xEA));
            g.FillEllipse(dot, 37f - 2.2f, 37f - 2.2f, 4.4f, 4.4f);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
