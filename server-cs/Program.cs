using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace PcHwMonitor;

static class Theme
{
    public static readonly Color WindowBg = Color.FromArgb(18, 19, 22);
    public static readonly Color WindowBorder = Color.FromArgb(44, 46, 51);
    public static readonly Color CardBg = Color.FromArgb(31, 32, 36);
    public static readonly Color CardBorder = Color.FromArgb(46, 48, 54);
    public static readonly Color ButtonBg = Color.FromArgb(38, 40, 45);
    public static readonly Color ButtonHover = Color.FromArgb(52, 55, 62);
    public static readonly Color ButtonBorder = Color.FromArgb(68, 71, 79);
    public static readonly Color TextPrimary = Color.FromArgb(244, 245, 247);
    public static readonly Color TextSecondary = Color.FromArgb(154, 160, 170);
    public static readonly Color AccentGreen = Color.FromArgb(56, 211, 122);
    public static readonly Color AccentAmber = Color.FromArgb(245, 166, 35);
    public static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
    public static readonly Color SwitchOff = Color.FromArgb(59, 62, 69);
    public static readonly Color MenuBg = Color.FromArgb(32, 34, 38);
    public static readonly Color MenuHover = Color.FromArgb(48, 51, 58);
    public static readonly Color MenuBorder = Color.FromArgb(58, 61, 68);
    public static readonly Color MenuSeparator = Color.FromArgb(52, 55, 61);
    public static readonly Color TitleHover = Color.FromArgb(40, 42, 48);
    public static readonly Color CloseHover = Color.FromArgb(196, 43, 28);

    public static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (d <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        using var once = new Mutex(true, "PcHwMonitorServer", out var first);
        if (!first) return;
        ApplicationConfiguration.Initialize();

        var appIcon = LoadAppIcon();
        var server = new Server();
        server.Start();

        var exiting = false;
        var startupEnabled = Task("/query");

        MainForm window = null;
        Action<bool> setStartupAction = _ => { };
        window = new MainForm(server, appIcon, () => startupEnabled, enabled => setStartupAction(enabled));

        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = false,
            AutoSize = true,
            Padding = new Padding(0, 6, 0, 6),
            BackColor = Theme.MenuBg,
            ForeColor = Theme.TextPrimary,
            Font = new Font("Segoe UI", 10f, FontStyle.Regular),
            Renderer = new DarkMenuRenderer(),
        };

        var openItem = new ToolStripMenuItem("Open PC HW Monitor")
        {
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            Padding = new Padding(12, 7, 18, 7),
        };
        var startupItem = new ToolStripMenuItem
        {
            ForeColor = Theme.TextPrimary,
            Padding = new Padding(12, 7, 18, 7),
        };
        var pauseItem = new ToolStripMenuItem
        {
            ForeColor = Theme.TextPrimary,
            Padding = new Padding(12, 7, 18, 7),
        };
        var separator = new ToolStripSeparator
        {
            Margin = new Padding(10, 4, 10, 4),
        };
        var exitItem = new ToolStripMenuItem("Exit")
        {
            ForeColor = Theme.TextPrimary,
            Padding = new Padding(12, 7, 18, 7),
        };

        menu.Items.AddRange(new ToolStripItem[] { openItem, startupItem, pauseItem, separator, exitItem });

        void ShowWindow()
        {
            if (window.IsDisposed) return;
            window.RefreshUi();
            if (!window.Visible) window.Show();
            if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
            window.Activate();
        }

        using var tray = new NotifyIcon
        {
            Icon = appIcon,
            Text = "PC HW Monitor — Sharing",
            ContextMenuStrip = menu,
            Visible = true,
        };

        void SyncMenu()
        {
            startupItem.Text = startupEnabled ? "Start with Windows  \u2713" : "Start with Windows";
            pauseItem.Text = server.Paused ? "Resume sharing" : "Pause sharing";
            tray.Text = server.Paused ? "PC HW Monitor — Paused" : "PC HW Monitor — Sharing";
        }

        void SetStartup(bool enable)
        {
            var ok = enable
                ? Task("/create", "/f", "/sc", "onlogon", "/rl", "highest", "/tr", $"\"{Environment.ProcessPath}\" --tray")
                : Task("/delete", "/f");
            startupEnabled = ok ? enable : Task("/query");
            SyncMenu();
            window.RefreshUi();
        }
        setStartupAction = SetStartup;

        openItem.Click += (_, _) => ShowWindow();
        startupItem.Click += (_, _) => SetStartup(!startupEnabled);
        pauseItem.Click += (_, _) =>
        {
            server.SetPaused(!server.Paused);
            SyncMenu();
            window.RefreshUi();
        };
        exitItem.Click += (_, _) =>
        {
            exiting = true;
            tray.Visible = false;
            server.Stop();
            Application.Exit();
        };

        menu.Opening += (_, _) =>
        {
            startupEnabled = Task("/query");
            SyncMenu();
        };

        menu.Opened += (_, _) =>
        {
            using var path = Theme.RoundedRect(new RectangleF(0, 0, menu.Width, menu.Height), 12);
            menu.Region = new Region(path);
        };

        window.FormClosing += (_, e) =>
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                window.Hide();
            }
        };

        server.StateChanged += () =>
        {
            if (window.IsDisposed || !window.IsHandleCreated) return;
            try
            {
                window.BeginInvoke((Action)(() =>
                {
                    SyncMenu();
                    window.RefreshUi();
                }));
            }
            catch { }
        };

        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

        SyncMenu();
        // Ensure handle is created so background StateChanged marshaling works even before opening.
        _ = window.Handle;
        // Started by hand: show the window. Started with Windows: stay by the clock.
        if (!args.Contains("--tray")) ShowWindow();
        Application.Run();
        server.Stop();
        appIcon.Dispose();
    }

    static Icon LoadAppIcon()
    {
        try
        {
            using var stream = typeof(Program).Assembly.GetManifestResourceStream("app_icon.ico");
            if (stream != null) return new Icon(stream);
        }
        catch { }
        return (Icon)SystemIcons.Application.Clone();
    }

    // A logon task with highest rights starts the sensors without a UAC prompt.
    static bool Task(string verb, params string[] rest)
    {
        try
        {
            var info = new ProcessStartInfo("schtasks") { CreateNoWindow = true, UseShellExecute = false };
            foreach (var a in new[] { verb, "/tn", "PcHwMonitor" }.Concat(rest)) info.ArgumentList.Add(a);
            using var p = Process.Start(info);
            if (p == null) return false;
            p.WaitForExit();
            return p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}

sealed class MainForm : Form
{
    readonly Server server;
    readonly Func<bool> getStartup;
    readonly Action<bool> setStartup;
    readonly ToolTip tips = new();
    readonly Panel content = new();
    readonly StatusCard statusCard;
    readonly PhonesCard phonesCard;
    readonly SettingsCard settingsCard;
    readonly System.Windows.Forms.Timer copyReset = new() { Interval = 1600 };
    readonly System.Windows.Forms.Timer ipRefresh = new() { Interval = 10_000 };
    bool dragging;
    Point dragStart;

    const int WindowWidth = 360;
    const int OuterPad = 14;
    const int CardGap = 10;
    const int TitleHeight = 46;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public MainForm(Server server, Icon icon, Func<bool> getStartup, Action<bool> setStartup)
    {
        this.server = server;
        this.getStartup = getStartup;
        this.setStartup = setStartup;

        Text = "PC HW Monitor";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.WindowBg;
        ForeColor = Theme.TextPrimary;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        Size = new Size(WindowWidth, 430);
        MinimumSize = new Size(WindowWidth, 300);

        var titleBar = new Panel
        {
            Dock = DockStyle.Top,
            Size = new Size(WindowWidth, TitleHeight),
            BackColor = Theme.WindowBg,
            Padding = new Padding(OuterPad, 0, 12, 0),
        };
        titleBar.MouseDown += StartDrag;
        titleBar.MouseMove += DoDrag;
        titleBar.MouseUp += EndDrag;

        var titleLabel = new Label
        {
            Text = "PC HW Monitor",
            AutoSize = true,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.Transparent,
            Location = new Point(OuterPad, 12),
        };
        titleLabel.MouseDown += StartDrag;
        titleLabel.MouseMove += DoDrag;
        titleLabel.MouseUp += EndDrag;

        var closeBtn = new TitleBarButton("\u00D7", Theme.CloseHover)
        {
            Size = new Size(34, 30),
            Location = new Point(Width - 46, 8),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        closeBtn.Click += (_, _) => Hide();

        var minBtn = new TitleBarButton("\u2212", Theme.TitleHover)
        {
            Size = new Size(34, 30),
            Location = new Point(Width - 82, 8),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        minBtn.Click += (_, _) => WindowState = FormWindowState.Minimized;

        titleBar.Controls.Add(titleLabel);
        titleBar.Controls.Add(minBtn);
        titleBar.Controls.Add(closeBtn);

        content.Dock = DockStyle.Fill;
        content.BackColor = Theme.WindowBg;

        statusCard = new StatusCard();
        phonesCard = new PhonesCard(id =>
        {
            server.RemovePhone(id);
            RefreshUi();
        });
        settingsCard = new SettingsCard(
            onToggleStartup: enabled => setStartup(enabled),
            onCopyPin: CopyPin);

        content.Controls.Add(statusCard);
        content.Controls.Add(phonesCard);
        content.Controls.Add(settingsCard);

        Controls.Add(content);
        Controls.Add(titleBar);

        copyReset.Tick += (_, _) =>
        {
            copyReset.Stop();
            settingsCard.SetPinCopied(false);
        };
        ipRefresh.Tick += (_, _) =>
        {
            if (Visible) statusCard.UpdateState(!server.Paused, server.LocalIp);
        };
        ipRefresh.Start();

        RefreshUi();
        ApplyRoundedRegion();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.Style |= 0x00020000 | 0x00080000; // WS_MINIMIZEBOX | WS_SYSMENU
            return p;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            var round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
        }
        catch { }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ApplyRoundedRegion();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 16);
        using var pen = new Pen(Theme.WindowBorder, 1f);
        e.Graphics.DrawPath(pen, path);
    }

    void ApplyRoundedRegion()
    {
        if (Width <= 0 || Height <= 0) return;
        using var path = Theme.RoundedRect(new RectangleF(0, 0, Width, Height), 16);
        Region?.Dispose();
        Region = new Region(path);
    }

    void CopyPin()
    {
        if (string.IsNullOrEmpty(server.Pin)) return;
        try
        {
            Clipboard.SetText(server.Pin);
            settingsCard.SetPinCopied(true);
            copyReset.Stop();
            copyReset.Start();
        }
        catch { }
    }

    public void RefreshUi()
    {
        statusCard.UpdateState(!server.Paused, server.LocalIp);
        var list = server.Phones.Values.OrderBy(p => p.ConnectedSince).ToList();
        phonesCard.UpdatePhones(list);
        settingsCard.UpdateState(getStartup(), server.ShortPin, server.Pin, tips);

        var cardWidth = Width - OuterPad * 2;
        var y = 6;

        statusCard.SetBounds(OuterPad, y, cardWidth, 84);
        y += statusCard.Height + CardGap;

        var phonesHeight = phonesCard.DesiredHeight;
        phonesCard.SetBounds(OuterPad, y, cardWidth, phonesHeight);
        y += phonesCard.Height + CardGap;

        settingsCard.SetBounds(OuterPad, y, cardWidth, 114);
        y += settingsCard.Height + OuterPad;

        var targetHeight = TitleHeight + y;
        if (Height != targetHeight) Height = targetHeight;
    }

    void StartDrag(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        dragging = true;
        dragStart = Cursor.Position;
    }

    void DoDrag(object sender, MouseEventArgs e)
    {
        if (!dragging) return;
        var current = Cursor.Position;
        Location = new Point(Location.X + current.X - dragStart.X, Location.Y + current.Y - dragStart.Y);
        dragStart = current;
    }

    void EndDrag(object sender, MouseEventArgs e) => dragging = false;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            copyReset.Dispose();
            ipRefresh.Dispose();
            tips.Dispose();
        }
        base.Dispose(disposing);
    }
}

class CardPanel : Panel
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float CornerRadius { get; set; } = 16f;

    public CardPanel()
    {
        DoubleBuffered = true;
        BackColor = Theme.WindowBg;
        ResizeRedraw = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        using var path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), CornerRadius);
        using var brush = new SolidBrush(Theme.CardBg);
        using var pen = new Pen(Theme.CardBorder, 1f);
        e.Graphics.FillPath(brush, path);
        e.Graphics.DrawPath(pen, path);
    }
}

sealed class StatusCard : CardPanel
{
    bool sharing = true;
    string ip = "127.0.0.1";

    public void UpdateState(bool isSharing, string localIp)
    {
        if (sharing == isSharing && ip == localIp) return;
        sharing = isSharing;
        ip = localIp;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var dotColor = sharing ? Theme.AccentGreen : Theme.AccentAmber;
        var title = sharing ? "Sharing on your local network" : "Sharing paused";
        var subtitle = sharing ? $"{ip} \u00B7 encrypted" : $"{ip} \u00B7 paused";

        using var dotBrush = new SolidBrush(dotColor);
        g.FillEllipse(dotBrush, 22, 24, 9, 9);

        using var titleFont = new Font("Segoe UI", 12f, FontStyle.Bold);
        using var subFont = new Font("Segoe UI", 10f, FontStyle.Regular);
        using var titleBrush = new SolidBrush(dotColor);
        using var subBrush = new SolidBrush(Theme.TextSecondary);

        g.DrawString(title, titleFont, titleBrush, 38, 17);
        g.DrawString(subtitle, subFont, subBrush, 22, 46);
    }
}

sealed class PhonesCard : CardPanel
{
    readonly Action<Guid> onRemove;
    readonly List<PhoneRow> rows = new();
    bool hasPhones;

    public int DesiredHeight => hasPhones ? 52 + rows.Count * 54 + 10 : 88;

    public PhonesCard(Action<Guid> onRemove)
    {
        this.onRemove = onRemove;
    }

    public void UpdatePhones(List<PhoneInfo> phones)
    {
        var same = hasPhones == (phones.Count > 0) && rows.Count == phones.Count
            && rows.Zip(phones).All(p => p.First.Phone.Id == p.Second.Id && p.First.Phone.Name == p.Second.Name);
        if (same) return;

        foreach (var r in rows)
        {
            Controls.Remove(r);
            r.Dispose();
        }
        rows.Clear();
        hasPhones = phones.Count > 0;

        var y = 48;
        foreach (var phone in phones)
        {
            var row = new PhoneRow(phone, onRemove)
            {
                Location = new Point(16, y),
                Size = new Size(Math.Max(100, Width - 32), 48),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };
            rows.Add(row);
            Controls.Add(row);
            y += 54;
        }
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        foreach (var r in rows) r.Width = Math.Max(100, Width - 32);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        using var headerFont = new Font("Segoe UI", 11.5f, FontStyle.Bold);
        using var headerBrush = new SolidBrush(Theme.TextPrimary);
        g.DrawString("Phones", headerFont, headerBrush, 22, 16);

        if (!hasPhones)
        {
            using var emptyFont = new Font("Segoe UI", 9.75f, FontStyle.Regular);
            using var emptyBrush = new SolidBrush(Theme.TextSecondary);
            g.DrawString("No phone is connected", emptyFont, emptyBrush, 22, 48);
        }
    }
}

sealed class PhoneRow : Panel
{
    public PhoneInfo Phone { get; }

    public PhoneRow(PhoneInfo phone, Action<Guid> onRemove)
    {
        Phone = phone;
        DoubleBuffered = true;
        BackColor = Theme.CardBg;

        var removeBtn = new RoundedButton("Remove")
        {
            Size = new Size(88, 34),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(Width - 94, 6),
        };
        removeBtn.Click += (_, _) => onRemove(phone.Id);
        Controls.Add(removeBtn);

        Resize += (_, _) => removeBtn.Location = new Point(Width - removeBtn.Width - 6, 6);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        using var nameFont = new Font("Segoe UI", 10.5f, FontStyle.Regular);
        using var subFont = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        using var nameBrush = new SolidBrush(Theme.TextPrimary);
        using var subBrush = new SolidBrush(Theme.AccentGreen);

        g.DrawString(Phone.Name, nameFont, nameBrush, 6, 2);
        g.DrawString($"Connected since {Phone.ConnectedSince:HH:mm}", subFont, subBrush, 6, 24);
    }
}

sealed class SettingsCard : CardPanel
{
    readonly PillToggle toggle;
    readonly Label pinLabel;
    string shortPin = "";
    bool copied;
    bool updatingToggle;

    public SettingsCard(Action<bool> onToggleStartup, Action onCopyPin)
    {
        var startupLabel = new Label
        {
            Text = "Start with Windows",
            AutoSize = true,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Regular),
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.CardBg,
            Location = new Point(22, 20),
        };

        toggle = new PillToggle
        {
            Size = new Size(46, 26),
            Location = new Point(Width - 68, 17),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        toggle.CheckedChanged += (_, _) =>
        {
            if (!updatingToggle) onToggleStartup(toggle.Checked);
        };

        var certLabel = new Label
        {
            Text = "Certificate code",
            AutoSize = true,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Regular),
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.CardBg,
            Location = new Point(22, 68),
        };

        pinLabel = new Label
        {
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            BackColor = Theme.CardBg,
            Cursor = Cursors.Hand,
            Size = new Size(150, 26),
            Location = new Point(Width - 172, 65),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        pinLabel.Click += (_, _) => onCopyPin();

        Controls.Add(startupLabel);
        Controls.Add(toggle);
        Controls.Add(certLabel);
        Controls.Add(pinLabel);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (toggle != null) toggle.Location = new Point(Width - toggle.Width - 22, 17);
        if (pinLabel != null) pinLabel.Location = new Point(Width - pinLabel.Width - 22, 65);
    }

    public void UpdateState(bool startupEnabled, string displayPin, string fullPin, ToolTip tips)
    {
        updatingToggle = true;
        toggle.Checked = startupEnabled;
        updatingToggle = false;

        shortPin = displayPin;
        if (!copied) pinLabel.Text = shortPin;
        tips.SetToolTip(pinLabel, $"{fullPin}\nClick to copy full certificate pin");
    }

    public void SetPinCopied(bool isCopied)
    {
        copied = isCopied;
        pinLabel.Text = copied ? "Copied!" : shortPin;
        pinLabel.ForeColor = copied ? Theme.AccentGreen : Theme.TextPrimary;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Theme.CardBorder, 1f);
        e.Graphics.DrawLine(pen, 22, 56, Width - 22, 56);
    }
}

sealed class PillToggle : Control
{
    bool isChecked;
    public event EventHandler CheckedChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => isChecked;
        set
        {
            if (isChecked == value) return;
            isChecked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public PillToggle()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        BackColor = Theme.CardBg;
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Checked = !Checked;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var bg = new SolidBrush(Theme.CardBg);
        g.FillRectangle(bg, ClientRectangle);

        var trackRect = new RectangleF(1, 1, Width - 2, Height - 2);
        using var trackPath = Theme.RoundedRect(trackRect, trackRect.Height / 2f);
        using var trackBrush = new SolidBrush(isChecked ? Theme.AccentBlue : Theme.SwitchOff);
        g.FillPath(trackBrush, trackPath);

        var thumbSize = trackRect.Height - 6f;
        var thumbX = isChecked ? trackRect.Right - thumbSize - 3f : trackRect.Left + 3f;
        using var thumbBrush = new SolidBrush(Color.White);
        g.FillEllipse(thumbBrush, thumbX, trackRect.Top + 3f, thumbSize, thumbSize);
    }
}

sealed class RoundedButton : Control
{
    bool hovering;
    bool pressed;

    public RoundedButton(string text)
    {
        Text = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        ForeColor = Theme.TextPrimary;
        BackColor = Theme.CardBg;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { hovering = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovering = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        using var bg = new SolidBrush(Theme.CardBg);
        g.FillRectangle(bg, ClientRectangle);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var path = Theme.RoundedRect(rect, 9f);
        var fill = pressed ? Theme.MenuBorder : hovering ? Theme.ButtonHover : Theme.ButtonBg;
        using var fillBrush = new SolidBrush(fill);
        using var borderPen = new Pen(Theme.ButtonBorder, 1f);
        g.FillPath(fillBrush, path);
        g.DrawPath(borderPen, path);

        TextRenderer.DrawText(g, Text, Font, ClientRectangle, ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

sealed class TitleBarButton : Control
{
    readonly Color hoverColor;
    bool hovering;

    public TitleBarButton(string glyph, Color hoverColor)
    {
        Text = glyph;
        this.hoverColor = hoverColor;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Font = new Font("Segoe UI", 12f, FontStyle.Regular);
        ForeColor = Theme.TextSecondary;
        BackColor = Theme.WindowBg;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { hovering = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovering = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var bg = new SolidBrush(Theme.WindowBg);
        g.FillRectangle(bg, ClientRectangle);

        if (hovering)
        {
            using var path = Theme.RoundedRect(new RectangleF(1, 1, Width - 2, Height - 2), 6f);
            using var hb = new SolidBrush(hoverColor);
            g.FillPath(hb, path);
        }

        TextRenderer.DrawText(g, Text, Font, ClientRectangle, hovering ? Color.White : ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
{
    public DarkMenuRenderer() : base(new DarkColorTable())
    {
        RoundedEdges = false;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var b = new SolidBrush(Theme.MenuBg);
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, e.AffectedBounds.Width - 1f, e.AffectedBounds.Height - 1f), 12f);
        using var pen = new Pen(Theme.MenuBorder, 1f);
        e.Graphics.DrawPath(pen, path);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(6, 1, e.Item.Width - 12, e.Item.Height - 2);
        using var path = Theme.RoundedRect(rect, 7f);
        using var b = new SolidBrush(Theme.MenuHover);
        e.Graphics.FillPath(b, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = Theme.TextPrimary;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Theme.MenuSeparator, 1f);
        var y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, 12, y, e.Item.Width - 12, y);
    }
}

sealed class DarkColorTable : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground => Theme.MenuBg;
    public override Color MenuBorder => Theme.MenuBorder;
    public override Color MenuItemSelected => Theme.MenuHover;
    public override Color MenuItemBorder => Color.Transparent;
    public override Color SeparatorDark => Theme.MenuSeparator;
    public override Color SeparatorLight => Theme.MenuSeparator;
    public override Color ImageMarginGradientBegin => Theme.MenuBg;
    public override Color ImageMarginGradientMiddle => Theme.MenuBg;
    public override Color ImageMarginGradientEnd => Theme.MenuBg;
}
