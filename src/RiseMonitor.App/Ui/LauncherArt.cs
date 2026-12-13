using System.Diagnostics;
using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace RiseMonitor.Ui;

internal static class LauncherArt
{
    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

internal sealed class LauncherButton(LauncherButton.Style style) : Button
{
    public enum Style { Primary, Minimize, Close }
    private bool hovered;
    private bool pressed;
    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        using var path = LauncherArt.Rounded(r, Math.Min(12, Height / 4f));
        var color = style == Style.Primary
            ? pressed ? Color.FromArgb(55, 190, 156) : hovered ? Color.FromArgb(139, 255, 216) : Color.FromArgb(98, 239, 198)
            : hovered ? style == Style.Close ? Color.FromArgb(149, 53, 65) : Color.FromArgb(39, 53, 70) : BackColor;
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
        var foreground = style == Style.Primary ? Color.FromArgb(10, 34, 29) : Color.FromArgb(183, 201, 216);
        using var pen = new Pen(foreground, Math.Max(1.4f, Height / 28f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float cx = Width / 2f, cy = Height / 2f;
        if (style == Style.Close)
        {
            float d = Height / 8f;
            g.DrawLine(pen, cx - d, cy - d, cx + d, cy + d);
            g.DrawLine(pen, cx + d, cy - d, cx - d, cy + d);
        }
        else if (style == Style.Minimize) g.DrawLine(pen, cx - Height / 7f, cy, cx + Height / 7f, cy);
        else
        {
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width - (int)(Height * .5f), Height), foreground,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            float ax = Width - Height * .68f, ay = cy;
            g.DrawLine(pen, ax - 6, ay, ax + 5, ay);
            g.DrawLine(pen, ax, ay - 5, ax + 5, ay);
            g.DrawLine(pen, ax, ay + 5, ax + 5, ay);
        }
        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(style == Style.Primary ? Color.FromArgb(18, 70, 58) : Color.White, 1) { DashStyle = DashStyle.Dot };
            using var ring = LauncherArt.Rounded(new(5, 5, Width - 11, Height - 11), 8);
            g.DrawPath(focus, ring);
        }
    }
}

internal sealed class ChipVisual : Control
{
    private readonly System.Windows.Forms.Timer animation = new() { Interval = 33 };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private bool animated = true;
    private readonly bool motionAllowed = !SystemParametersInfo(0x1042, 0, out var enabled, 0) || enabled;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Live { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal float ScaleFactor { get; set; } = 1;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Animated { get => animated; set { animated = value; UpdateAnimation(); } }
    public ChipVisual()
    {
        DoubleBuffered = true;
        AccessibleRole = AccessibleRole.Graphic;
        AccessibleName = "Animasyonlu işlemci ve devre yolları";
        animation.Tick += (_, _) => Invalidate();
    }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); UpdateAnimation(); }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); UpdateAnimation(); }
    private void UpdateAnimation()
    {
        // Respect Windows' reduced animation preference and stop rendering while minimized.
        animation.Enabled = IsHandleCreated && Visible && animated && motionAllowed;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(ScaleFactor, ScaleFactor);
        float t = motionAllowed ? (float)clock.Elapsed.TotalSeconds : 0;
        using var grid = new SolidBrush(Color.FromArgb(33, 49, 61));
        for (int x = 8; x < 386; x += 18)
            for (int y = 8; y < 167; y += 18) g.FillEllipse(grid, x, y, 1.4f, 1.4f);
        PointF[][] traces =
        [
            [new(140, 57), new(109, 57), new(86, 34), new(13, 34)],
            [new(140, 72), new(75, 72), new(54, 93), new(3, 93)],
            [new(140, 96), new(112, 96), new(76, 132), new(21, 132)],
            [new(140, 111), new(133, 111), new(87, 157), new(53, 157)],
            [new(246, 57), new(278, 57), new(302, 33), new(372, 33)],
            [new(246, 73), new(328, 73), new(353, 98), new(383, 98)],
            [new(246, 98), new(274, 98), new(307, 131), new(368, 131)],
            [new(246, 112), new(259, 112), new(303, 156), new(336, 156)]
        ];
        using var line = new Pen(Color.FromArgb(41, 94, 89), 1.3f);
        using var glow = new SolidBrush(Color.FromArgb(29, 98, 239, 198));
        using var particle = new SolidBrush(Color.FromArgb(109, 248, 210));
        for (int i = 0; i < traces.Length; i++)
        {
            g.DrawLines(line, traces[i]);
            var end = traces[i][^1];
            g.DrawEllipse(line, end.X - 3, end.Y - 3, 6, 6);
            var point = Along(traces[i], (t * .22f + i * .137f) % 1);
            g.FillEllipse(glow, point.X - 6, point.Y - 6, 12, 12);
            g.FillEllipse(particle, point.X - 1.8f, point.Y - 1.8f, 3.6f, 3.6f);
        }
        using var outer = LauncherArt.Rounded(new(128, 19, 130, 130), 24);
        using var aura = new Pen(Color.FromArgb((int)(27 + 13 * Math.Sin(t * 1.8)), 98, 239, 198), 10);
        g.DrawPath(aura, outer);
        using var pins = new Pen(Color.FromArgb(103, 170, 156), 2);
        for (int k = 0; k < 8; k++)
        {
            float p = 150 + k * 12;
            g.DrawLine(pins, p, 29, p, 38); g.DrawLine(pins, p, 130, p, 139);
            float y = 43 + k * 12;
            g.DrawLine(pins, 138, y, 147, y); g.DrawLine(pins, 239, y, 248, y);
        }
        using var chip = LauncherArt.Rounded(new(146, 37, 94, 94), 14);
        using var fill = new LinearGradientBrush(new Rectangle(146, 37, 94, 94), Color.FromArgb(34, 65, 67), Color.FromArgb(15, 30, 40), 55f);
        g.FillPath(fill, chip);
        using var outline = new Pen(Color.FromArgb(105, 210, 185), 1.2f);
        g.DrawPath(outline, chip);
        using var core = LauncherArt.Rounded(new(157, 48, 72, 72), 8);
        using var inner = new Pen(Color.FromArgb(59, 108, 101));
        g.DrawPath(inner, core);
        using var font = new Font("Segoe UI", 20, FontStyle.Bold, GraphicsUnit.Pixel);
        using var sub = new Font("Segoe UI", 8, FontStyle.Bold, GraphicsUnit.Pixel);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var white = new SolidBrush(Color.FromArgb(197, 255, 236));
        g.DrawString("D", font, white, new RectangleF(157, 57, 72, 38), center);
        g.DrawString(Live ? "CONNECTED" : "DIVIIA CORE", sub, particle, new RectangleF(149, 97, 88, 15), center);
    }
    private static PointF Along(PointF[] points, float fraction)
    {
        float Length(PointF a, PointF b) => MathF.Sqrt(MathF.Pow(b.X - a.X, 2) + MathF.Pow(b.Y - a.Y, 2));
        float total = 0;
        for (int i = 1; i < points.Length; i++) total += Length(points[i - 1], points[i]);
        float remaining = total * fraction;
        for (int i = 1; i < points.Length; i++)
        {
            float distance = Length(points[i - 1], points[i]);
            if (remaining <= distance)
            {
                float f = remaining / distance;
                return new(points[i - 1].X + (points[i].X - points[i - 1].X) * f, points[i - 1].Y + (points[i].Y - points[i - 1].Y) * f);
            }
            remaining -= distance;
        }
        return points[^1];
    }
    protected override void Dispose(bool disposing) { if (disposing) animation.Dispose(); base.Dispose(disposing); }
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint parameter, out bool value, uint flags);
}
