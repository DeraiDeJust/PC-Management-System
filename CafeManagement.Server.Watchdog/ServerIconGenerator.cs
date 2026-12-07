using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace CafeManagement.Server.Watchdog;

public enum ServerStatus
{
    Starting,
    Online,
    Warning,
    Offline
}

public static class ServerIconGenerator
{
    public static Icon CreateStatusIcon(ServerStatus status)
    {
        using var bitmap = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color mainColor;
        Color rimColor;

        switch (status)
        {
            case ServerStatus.Online:
                mainColor = Color.FromArgb(34, 197, 94);   // Green (#22C55E)
                rimColor = Color.FromArgb(20, 83, 45);     // Dark Green
                break;
            case ServerStatus.Starting:
            case ServerStatus.Warning:
                mainColor = Color.FromArgb(245, 158, 11);  // Amber (#F59E0B)
                rimColor = Color.FromArgb(120, 53, 15);    // Dark Amber
                break;
            case ServerStatus.Offline:
            default:
                mainColor = Color.FromArgb(239, 68, 68);   // Red (#EF4444)
                rimColor = Color.FromArgb(127, 29, 29);    // Dark Red
                break;
        }

        // Draw modern server stack / rack icon with status glow
        // Background rounded circle
        using (var brush = new SolidBrush(Color.FromArgb(15, 23, 42))) // Dark slate #0F172A
        {
            g.FillEllipse(brush, 1, 1, 30, 30);
        }

        using (var pen = new Pen(rimColor, 1.5f))
        {
            g.DrawEllipse(pen, 1, 1, 30, 30);
        }

        // Server rack bars (3 stacked rounded rectangles)
        using (var barBrush = new SolidBrush(Color.FromArgb(148, 163, 184))) // Slate 400
        {
            g.FillRoundedRectangle(barBrush, 7, 7, 18, 4, 1);
            g.FillRoundedRectangle(barBrush, 7, 13, 18, 4, 1);
            g.FillRoundedRectangle(barBrush, 7, 19, 18, 4, 1);
        }

        // Status indicator LED (small circle at bottom right with glow)
        using (var ledGlowBrush = new SolidBrush(Color.FromArgb(100, mainColor.R, mainColor.G, mainColor.B)))
        {
            g.FillEllipse(ledGlowBrush, 18, 18, 13, 13);
        }

        using (var ledBrush = new SolidBrush(mainColor))
        {
            g.FillEllipse(ledBrush, 20, 20, 9, 9);
        }

        using (var ledPen = new Pen(Color.White, 1f))
        {
            g.DrawEllipse(ledPen, 20, 20, 9, 9);
        }

        return Icon.FromHandle(bitmap.GetHicon());
    }

    private static void FillRoundedRectangle(this Graphics g, Brush brush, int x, int y, int width, int height, int radius)
    {
        using var path = new GraphicsPath();
        path.AddArc(x, y, radius * 2, radius * 2, 180, 90);
        path.AddArc(x + width - 2 * radius, y, radius * 2, radius * 2, 270, 90);
        path.AddArc(x + width - 2 * radius, y + height - 2 * radius, radius * 2, radius * 2, 0, 90);
        path.AddArc(x, y + height - 2 * radius, radius * 2, radius * 2, 90, 90);
        path.CloseFigure();
        g.FillPath(brush, path);
    }
}
