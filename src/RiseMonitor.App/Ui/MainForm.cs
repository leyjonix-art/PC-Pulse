using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using QRCoder;
using RiseMonitor.Infrastructure;
using RiseMonitor.Web;

namespace RiseMonitor.Ui;

internal sealed class MainForm : Form
{
    private static readonly Color Ink = Color.FromArgb(10, 14, 23);
    private static readonly Color Muted = Color.FromArgb(135, 151, 172);
    private static readonly Color Mint = Color.FromArgb(98, 239, 198);
    private readonly DashboardServer server;
    private readonly SensorSupervisor supervisor;
    private readonly StartupPreparation? preparation;
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer deviceChange = new() { Interval = 1800 };
    private readonly ChipVisual chip = new();
    private readonly QrVisual qr = new();
    private readonly Label state;
    private readonly Label detail;
    private readonly Label count;
    private readonly Label address;
    private readonly Label qrHelp;
    private readonly float scale;
    private readonly Action? connectionChanged;
    private string? currentAddress = "";
    private int networkRefresh;

    public MainForm(DashboardServer server, SensorSupervisor supervisor, StartupPreparation? preparation = null, Action? connectionChanged = null)
    {
        this.server = server;
        this.supervisor = supervisor;
        this.preparation = preparation;
        this.connectionChanged = connectionChanged;
        Text = "Diviia Monitör";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        BackColor = Ink;
        ForeColor = Color.FromArgb(238, 244, 250);
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        scale = Math.Min(DeviceDpi / 96f, Math.Min((area.Width - 32) / 900f, (area.Height - 32) / 604f));
        ClientSize = new Size(S(900), S(604));
        AccessibleName = "Diviia Monitör başlatıcı";

        AddLabel("DIVIIA", 26, 29, 94, 28, 14, FontStyle.Bold, Mint);
        AddLabel("MONİTÖR", 132, 35, 120, 20, 8, FontStyle.Bold, Muted);
        var minimize = AddButton("Alta al", new(784, 19, 42, 38), LauncherButton.Style.Minimize);
        minimize.Click += (_, _) => WindowState = FormWindowState.Minimized;
        var close = AddButton("Kapat", new(834, 19, 42, 38), LauncherButton.Style.Close);
        close.Click += (_, _) => Close();

        AddLabel("BİLGİSAYARINLA BAĞLANTIDA", 42, 101, 410, 22, 9, FontStyle.Bold, Mint);
        AddLabel("Donanımın.\nHer an yanında.", 39, 139, 420, 108, 29, FontStyle.Bold);
        AddLabel("Bilgisayarının ritmini ikinci ekranına taşı.", 43, 257, 397, 25, 10, color: Muted);
        chip.Bounds = BoundsAt(42, 296, 386, 167);
        chip.BackColor = Ink;
        chip.ScaleFactor = scale;
        Controls.Add(chip);
        count = AddLabel("—", 42, 477, 386, 42, 25, FontStyle.Bold, Mint, ContentAlignment.MiddleCenter);
        AddLabel("OKUNAN SENSÖR", 42, 523, 386, 20, 8, FontStyle.Bold, Muted, ContentAlignment.MiddleCenter);

        AddLabel("Tara. Bağlan. İzle.", 491, 101, 344, 37, 21, FontStyle.Bold, align: ContentAlignment.MiddleCenter);
        qrHelp = AddLabel("Telefonun ve bilgisayarın aynı ağda olsun.", 488, 145, 350, 28, 9, color: Muted, align: ContentAlignment.MiddleCenter);
        qr.Bounds = BoundsAt(530, 191, 266, 266);
        qr.BackColor = Color.White;
        qr.AccessibleName = "Telefon veya tablet ile bağlanmak için QR kodu";
        Controls.Add(qr);
        address = AddLabel("Bağlantı hazırlanıyor…", 484, 469, 358, 27, 9, color: Color.FromArgb(172, 190, 207), align: ContentAlignment.MiddleCenter);
        address.Font.Dispose();
        address.Font = new Font("Consolas", 9 * scale);
        var open = AddButton("Tarayıcıda aç", new(501, 510, 324, 47), LauncherButton.Style.Primary);
        open.BackColor = Color.FromArgb(15, 22, 33);
        open.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(server.LocalUrl) { UseShellExecute = true }); }
            catch (Exception) { detail!.Text = "Tarayıcı açılamadı. Ekrandaki adresi tarayıcınıza yazın."; }
        };
        AcceptButton = open;
        state = AddLabel("Sistem hazırlanıyor…", 45, 570, 249, 22, 9, FontStyle.Bold, Mint);
        detail = AddLabel("", 303, 570, 548, 22, 8, color: Muted, align: ContentAlignment.MiddleRight);

        refresh.Tick += (_, _) =>
        {
            RefreshState();
            if (++networkRefresh % 10 == 0) RefreshNetwork();
        };
        deviceChange.Tick += (_, _) => { deviceChange.Stop(); supervisor.Restart(); };
        refresh.Start();
        RefreshNetwork();
        RefreshState();
        SystemEvents.PowerModeChanged += PowerChanged;
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += NetworkChanged;
    }

    private int S(float value) => (int)Math.Round(value * scale);
    private Rectangle BoundsAt(int x, int y, int width, int height) => new(S(x), S(y), S(width), S(height));
    private Label AddLabel(string text, int x, int y, int width, int height, float size,
        FontStyle style = FontStyle.Regular, Color? color = null, ContentAlignment align = ContentAlignment.TopLeft)
    {
        var label = new Label { Text = text, Bounds = BoundsAt(x, y, width, height), AutoSize = false,
            BackColor = Color.Transparent, ForeColor = color ?? ForeColor, Font = new Font("Segoe UI", size * scale, style),
            TextAlign = align, AutoEllipsis = true, UseMnemonic = false };
        Controls.Add(label);
        if (y < 70) label.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) DragWindow(); };
        return label;
    }
    private LauncherButton AddButton(string text, Rectangle bounds, LauncherButton.Style style)
    {
        var button = new LauncherButton(style) { Text = text, AccessibleName = text,
            Bounds = BoundsAt(bounds.X, bounds.Y, bounds.Width, bounds.Height), Font = new Font("Segoe UI", 11 * scale, FontStyle.Bold),
            BackColor = Ink, Cursor = Cursors.Hand, TabIndex = style == LauncherButton.Style.Primary ? 0 : style == LauncherButton.Style.Minimize ? 1 : 2 };
        Controls.Add(button);
        return button;
    }
    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.Style |= 0x20000 | 0x80000; return p; }
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { int corners = 2, dark = 1; DwmSetWindowAttribute(Handle, 33, ref corners, 4); DwmSetWindowAttribute(Handle, 20, ref dark, 4); }
        catch (DllNotFoundException) { }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(scale, scale);
        using var panel = new LinearGradientBrush(new Rectangle(466, 82, 394, 481), Color.FromArgb(20, 29, 42), Color.FromArgb(14, 21, 32), 70f);
        using var card = LauncherArt.Rounded(new(466, 82, 394, 481), 24);
        g.FillPath(panel, card);
        using var edge = new Pen(Color.FromArgb(35, 49, 64));
        g.DrawPath(edge, card);
        g.DrawLine(edge, 26, 73, 874, 73);
        using var white = new SolidBrush(Color.White);
        using var plate = LauncherArt.Rounded(new(517, 178, 292, 292), 18);
        g.FillPath(white, plate);
        using var dot = new SolidBrush(state.ForeColor);
        g.FillEllipse(dot, 29, 578, 6, 6);
        using var border = new Pen(Color.FromArgb(48, 67, 79));
        using var outline = LauncherArt.Rounded(new(0, 0, 899, 603), 16);
        g.DrawPath(border, outline);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && e.Y < S(74)) DragWindow();
    }
    private void DragWindow() { ReleaseCapture(); SendMessage(Handle, 0xA1, 2, 0); }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x219 && m.WParam.ToInt64() is 0x8000 or 0x8004 or 7 && !IsDisposed)
        { deviceChange.Stop(); deviceChange.Start(); }
        base.WndProc(ref m);
    }
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (chip is not null) chip.Animated = WindowState != FormWindowState.Minimized;
    }
    private void NetworkChanged(object? sender, EventArgs e) => OnUi(RefreshNetwork);
    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) OnUi(() => { supervisor.Restart(retryIsolated: false); RefreshNetwork(); });
    }
    private void OnUi(Action action)
    {
        try { if (IsHandleCreated && !IsDisposed) BeginInvoke(action); }
        catch (InvalidOperationException) { }
    }
    private void RefreshNetwork()
    {
        var choice = DashboardServer.NetworkAddresses().FirstOrDefault();
        var next = choice.Address;
        qrHelp.Text = next is null ? "QR bağlantısı için Wi-Fi veya Ethernet'e bağlan." : "Telefonun ve bilgisayarın aynı ağda olsun.";
        var url = next is null ? null : server.Url(next);
        if (url == currentAddress && qr.HasCode == (url is not null)) return;
        currentAddress = url;
        address.Text = url?.Replace("http://", "", StringComparison.Ordinal) ?? "Bu bilgisayarda tarayıcıdan açabilirsin.";
        qr.SetUrl(url);
        connectionChanged?.Invoke();
    }
    internal void RefreshState()
    {
        var snapshot = supervisor.Snapshot;
        bool simulated = snapshot.Issues.Any(i => i.Code == "simulation");
        var readings = snapshot.Devices.SelectMany(d => d.Sensors).Count(s => s.Value.HasValue);
        count.Text = snapshot.State == "starting" ? "—" : readings.ToString();
        var boot = preparation?.State;
        var color = Mint;
        state.Text = simulated ? "TEST VERİSİ" : boot is { Complete: false } ? "Sistem hazırlanıyor…" : snapshot.State switch
        {
            "live" => "Sistem hazır", "partial" => "Ölçümler aktif", "starting" => "Sensörler taranıyor…",
            "stale" => "Yeniden bağlanıyor…", _ => "Sensörler bekleniyor…"
        };
        detail.Text = simulated ? "Örnek oturum · Canlı donanım ölçümü değildir." : boot is { Complete: false } or { Attention: true }
            ? boot.Message : snapshot.State is "stale" or "unavailable" ? "Bağlantı arka planda otomatik yenileniyor."
            : snapshot.State == "partial" ? "Kullanılabilir sensörler otomatik okunuyor."
            : "Saniyede bir güncellenir";
        if (simulated || boot?.Attention == true || snapshot.State == "stale") color = Color.FromArgb(240, 190, 111);
        state.ForeColor = color;
        chip.Live = !simulated && readings > 0;
        Invalidate(BoundsAt(26, 565, 20, 30));
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            refresh.Dispose(); deviceChange.Dispose();
            SystemEvents.PowerModeChanged -= PowerChanged;
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= NetworkChanged;
        }
        base.Dispose(disposing);
    }
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern nint SendMessage(nint h, int m, nint w, nint l);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint h, int attribute, ref int value, int size);
}

internal sealed class QrVisual : Control
{
    private string? url;
    private Bitmap? bitmap;
    public bool HasCode => url is not null;
    public QrVisual() { DoubleBuffered = true; AccessibleRole = AccessibleRole.Graphic; }
    public void SetUrl(string? url)
    {
        this.url = url;
        Render();
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Render(); }
    private void Render()
    {
        bitmap?.Dispose(); bitmap = null;
        if (url is not null)
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
            using var code = new QRCode(data);
            int pixels = Math.Max(1, Math.Min(Width, Height) / data.ModuleMatrix.Count);
            bitmap = code.GetGraphic(pixels, Color.FromArgb(13, 24, 33), Color.White, drawQuietZones: true);
        }
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.White);
        if (bitmap is not null) e.Graphics.DrawImageUnscaled(bitmap, (Width - bitmap.Width) / 2, (Height - bitmap.Height) / 2);
        else
        {
            using var font = new Font("Segoe UI", Math.Max(9, Width / 23f), FontStyle.Bold);
            TextRenderer.DrawText(e.Graphics, "QR için\nyerel ağa bağlan", font, ClientRectangle, Color.FromArgb(72, 91, 107), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
    protected override void Dispose(bool disposing) { if (disposing) bitmap?.Dispose(); base.Dispose(disposing); }
}
