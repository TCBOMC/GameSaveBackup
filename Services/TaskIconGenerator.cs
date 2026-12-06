using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;

namespace GameSaveBackup.Services;

/// <summary>按统一模板生成任务图标：随机底色 + 中心首字 + 右下角白描边软盘角标。</summary>
public static class TaskIconGenerator
{
    private const int CanvasSize = 256;
    private static readonly Random Random = new Random();

    // 背景色候选：饱和但不刺眼，保证白色首字清晰
    private static readonly int[] BackgroundHues = { 210, 220, 265, 285, 330, 350, 15, 30, 45, 160, 175, 195 };

    /// <summary>生成图标 PNG 并返回其路径；任务名为空时用默认字符。</summary>
    public static string Generate(string taskName, string iconsDirectory, string existingPath = null)
    {
        Directory.CreateDirectory(iconsDirectory);
        char initial = GetInitial(taskName);
        int bgHue = BackgroundHues[Random.Next(BackgroundHues.Length)];
        int diskHue = PickDifferentHue(bgHue);

        string path = !string.IsNullOrEmpty(existingPath) && File.Exists(existingPath)
            ? existingPath
            : Path.Combine(iconsDirectory, "generated_" + Guid.NewGuid().ToString("N") + ".png");

        using Bitmap bitmap = new Bitmap(CanvasSize, CanvasSize);
        using Graphics g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        Color background = ColorFromHsl(bgHue, 0.62, 0.42);
        using (SolidBrush bgBrush = new SolidBrush(background)) g.FillRectangle(bgBrush, 0, 0, CanvasSize, CanvasSize);

        DrawInitial(g, initial);
        DrawFloppy(g, ColorFromHsl(diskHue, 0.68, 0.52));

        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        AppLogger.Write("已生成任务图标: " + path);
        return path;
    }

    public static string GeneratedPrefix => "generated_";

    public static bool IsGenerated(string path) =>
        !string.IsNullOrEmpty(path) && Path.GetFileName(path).StartsWith(GeneratedPrefix, StringComparison.OrdinalIgnoreCase);

    public static char GetInitial(string taskName)
    {
        if (string.IsNullOrWhiteSpace(taskName)) return '?';
        string text = taskName.Trim();
        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c);
        }
        return char.ToUpperInvariant(text[0]);
    }

    /// <summary>选取与背景色相距离足够大的软盘色相，保证二者不同色。</summary>
    private static int PickDifferentHue(int bgHue)
    {
        for (int attempt = 0; attempt < 32; attempt++)
        {
            int hue = Random.Next(360);
            int diff = Math.Abs(hue - bgHue);
            if (diff > 180) diff = 360 - diff;
            if (diff >= 60) return hue;
        }
        return (bgHue + 180) % 360;
    }

    private static void DrawInitial(Graphics g, char initial)
    {
        string text = initial.ToString();
        string fontName = IsCjk(initial) ? "Microsoft YaHei" : "Segoe UI";
        using Font font = new Font(fontName, 132, FontStyle.Bold, GraphicsUnit.Pixel);
        StringFormat format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using SolidBrush brush = new SolidBrush(Color.FromArgb(235, 255, 255, 255));
        g.DrawString(text, font, brush, new RectangleF(0, -8, CanvasSize, CanvasSize), format);
    }

    private static bool IsCjk(char c) => c >= 0x2E80;

    /// <summary>右下角角标：主图标同款真实比例软盘 + 白描边，占绿盾原来的位置与大小。</summary>
    private static void DrawFloppy(Graphics g, Color diskColor)
    {
        const float sw = 44f, sh = 51.6f; // 原绿盾 bbox，限定角标最大尺寸
        const float fx = 19.8f, fy = 18f, fw = 80.4f, fh = 84f; // 主图标软盘 bbox
        const float chamfer = 10f, radius = 4f;
        const float edge = 12f; // 白色描边宽度（像素）
        float scale = CanvasSize / 120f;
        float fit = Math.Min(sw / fw, sh / fh) * 0.82f; // 角标略缩小
        float limit = 120f - 2.4f - edge / scale / 2f; // 描边外缘距右下各 2%（2.4 设计单位）
        float tx = limit - fw * fit, ty = limit - fh * fit;
        float X(float v) => (tx + (v - fx) * fit) * scale;
        float Y(float v) => (ty + (v - fy) * fit) * scale;
        RectangleF Box(float x0, float y0, float x1, float y1) => new RectangleF(X(x0), Y(y0), X(x1) - X(x0), Y(y1) - Y(y0));

        using GraphicsPath body = new GraphicsPath();
        body.AddLine(new PointF(X(fx), Y(fy)), new PointF(X(fx + fw - chamfer), Y(fy)));
        body.AddLine(new PointF(X(fx + fw - chamfer), Y(fy)), new PointF(X(fx + fw), Y(fy + chamfer)));
        body.AddLine(new PointF(X(fx + fw), Y(fy + chamfer)), new PointF(X(fx + fw), Y(fy + fh - radius)));
        body.AddArc(Box(fx + fw - 2 * radius, fy + fh - 2 * radius, fx + fw, fy + fh), 0, 90);
        body.AddLine(new PointF(X(fx + fw - radius), Y(fy + fh)), new PointF(X(fx + radius), Y(fy + fh)));
        body.AddArc(Box(fx, fy + fh - 2 * radius, fx + 2 * radius, fy + fh), 90, 90);
        body.CloseFigure();

        using (Pen pen = new Pen(Color.White, edge) { LineJoin = LineJoin.Round }) g.DrawPath(pen, body);
        using (SolidBrush disk = new SolidBrush(diskColor)) g.FillPath(disk, body);

        using SolidBrush shutter = new SolidBrush(Color.FromArgb(240, 240, 245, 252));
        using SolidBrush shade = new SolidBrush(Color.FromArgb(120, diskColor.R, diskColor.G, diskColor.B));
        using SolidBrush label = new SolidBrush(Color.White);
        g.FillRectangle(shutter, Box(fx + fw * 0.30f, fy, fx + fw * 0.71f, fy + fh * 0.40f));
        g.FillRectangle(shade, Box(fx + fw * 0.375f, fy, fx + fw * 0.575f, fy + fh * 0.32f));
        g.FillRectangle(shutter, Box(fx + fw * 0.30f, fy + fh * 0.44f, fx + fw * 0.71f, fy + fh * 0.47f));

        float lx = fx + fw * 0.127f, ly = fy + fh * 0.537f, lw = fw * 0.73f, lh = fh * 0.365f;
        g.FillRectangle(label, Box(lx, ly, lx + lw, ly + lh));
        for (int i = 0; i < 3; i++)
        {
            float yy = 0.24f + i * 0.26f;
            float frac = i == 0 ? 0.96f : (i == 1 ? 0.73f : 0.86f);
            g.FillRectangle(shade, Box(lx + lw * 0.10f, ly + lh * yy, lx + lw * frac, ly + lh * yy + 2f));
        }
    }

    private static Color ColorFromHsl(int hue, double saturation, double lightness)
    {
        double c = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        double x = c * (1 - Math.Abs((hue / 60.0) % 2 - 1));
        double m = lightness - c / 2;
        double r, gg, b;
        if (hue < 60) { r = c; gg = x; b = 0; }
        else if (hue < 120) { r = x; gg = c; b = 0; }
        else if (hue < 180) { r = 0; gg = c; b = x; }
        else if (hue < 240) { r = 0; gg = x; b = c; }
        else if (hue < 300) { r = x; gg = 0; b = c; }
        else { r = c; gg = 0; b = x; }
        return Color.FromArgb(255, ToByte(r + m), ToByte(gg + m), ToByte(b + m));
    }

    private static int ToByte(double value) => (int)Math.Round(Math.Max(0, Math.Min(1, value)) * 255);
}
