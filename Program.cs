using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HdrEdgeDimmer;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\HdrEdgeDimmer", out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        try
        {
            DisplayApi.VerifyLayouts();
            using var context = new EdgeContext();
            Application.Run(context);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "HDR Edge Dimmer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}

internal sealed class EdgeContext : ApplicationContext
{
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip menu;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 75 };
    private readonly BrightnessPopup popup = new();
    private string? candidate;
    private long enteredAt, leftAt;
    private bool paused;
    private volatile bool displaysChanged;

    public EdgeContext()
    {
        menu = new ContextMenuStrip();
        var pauseItem = new ToolStripMenuItem("Pausieren") { CheckOnClick = true };
        pauseItem.CheckedChanged += (_, _) => { paused = pauseItem.Checked; candidate = null; if (paused) popup.ClosePanel(); };
        menu.Items.Add(pauseItem);
        menu.Items.Add("Anzeige-Einstellungen öffnen", null, (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:display") { UseShellExecute = true }); }
            catch { MessageBox.Show("Windows-Einstellungen konnten nicht geöffnet werden."); }
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Beenden", null, (_, _) => ExitThread());
        tray = new NotifyIcon { Icon = SystemIcons.Application, Text = "HDR Edge Dimmer", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => { if (!paused) Open(Screen.FromPoint(Cursor.Position)); };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        timer.Tick += (_, _) => Poll();
        timer.Start();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => displaysChanged = true;

    private void Poll()
    {
        if (displaysChanged)
        {
            displaysChanged = false;
            // Do not write a pending value to a potentially obsolete target.
            popup.ClosePanel(false);
            candidate = null;
        }
        if (paused) return;
        var pos = Cursor.Position;
        var screen = Screen.FromPoint(pos);
        var bounds = screen.Bounds;
        int center = bounds.Left + bounds.Width / 2;
        int triggerHalf = Math.Min(95, bounds.Width / 4);
        bool atEdge = pos.Y >= bounds.Top && pos.Y <= bounds.Top + 3 && Math.Abs(pos.X - center) <= triggerHalf;
        long now = Environment.TickCount64;

        if (popup.Visible)
        {
            if (popup.Dragging) { leftAt = 0; return; }
            var corridor = Rectangle.FromLTRB(popup.Left - 10, popup.Top - 15, popup.Right + 10, popup.Bottom + 12);
            if (corridor.Contains(pos) && string.Equals(popup.ScreenName, screen.DeviceName, StringComparison.OrdinalIgnoreCase))
            { leftAt = 0; return; }
            if (leftAt == 0) leftAt = now;
            if (now - leftAt < 450) return;
            popup.ClosePanel();
            candidate = null;
        }
        if (!atEdge) { candidate = null; return; }
        if (candidate != screen.DeviceName) { candidate = screen.DeviceName; enteredAt = now; return; }
        if (now - enteredAt >= 200) Open(screen);
    }

    private void Open(Screen screen)
    {
        candidate = null;
        leftAt = 0;
        if (popup.Visible) popup.ClosePanel();
        popup.OpenPanel(screen);
    }

    protected override void ExitThreadCore()
    {
        timer.Stop();
        popup.ClosePanel();
        tray.Visible = false;
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            timer.Dispose(); tray.Dispose(); menu.Dispose(); popup.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class BrightnessPopup : Form
{
    private readonly EdgeSlider slider = new();
    private readonly System.Windows.Forms.Timer writeTimer = new() { Interval = 110 };
    private DisplayApi.Target? target;
    private int? pending;
    private int lastWritten;
    private string status = "";
    private float scale = 1f;
    internal string? ScreenName { get; private set; }
    internal bool Dragging => slider.Dragging;

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    public BrightnessPopup()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(32, 34, 39);
        DoubleBuffered = true;
        Controls.Add(slider);
        slider.Changed += (_, _) => { pending = slider.Value; Invalidate(); if (!writeTimer.Enabled) writeTimer.Start(); };
        slider.Committed += (_, _) => Flush();
        writeTimer.Tick += (_, _) => Flush();
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x00000080; return cp; } // NOACTIVATE | TOOLWINDOW
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0021) { m.Result = (IntPtr)3; return; } // MA_NOACTIVATE, do not eat the click
        base.WndProc(ref m);
    }

    internal void OpenPanel(Screen screen)
    {
        target = null; pending = null; status = "";
        ScreenName = screen.DeviceName;
        scale = 1f;
        var bounds = screen.Bounds;
        try
        {
            var hmon = MonitorFromPoint(new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2), 2);
            if (GetDpiForMonitor(hmon, 0, out uint dpi, out _) == 0) scale = Math.Clamp(dpi / 96f, 1f, 4f);
        }
        catch (DllNotFoundException) { }
        int width = Math.Min(Px(330), bounds.Width - 8);
        int height = Px(76);
        Bounds = new Rectangle(bounds.Left + (bounds.Width - width) / 2, bounds.Top + 2, width, height);
        slider.Bounds = new Rectangle(Px(15), Px(33), Math.Max(1, width - Px(30)), Px(29));
        slider.ScaleFactor = scale;
        try
        {
            var state = DisplayApi.Read(screen.DeviceName);
            target = state.Target;
            lastWritten = state.Percent;
            slider.SetValue(state.Percent);
            slider.Enabled = true;
        }
        catch (Exception ex) { status = ex.Message; slider.Enabled = false; slider.SetValue(0); }
        slider.Visible = target.HasValue;
        Show();
        Invalidate();
    }

    internal void ClosePanel(bool commit = true)
    {
        if (commit) Flush(); else { pending = null; writeTimer.Stop(); }
        slider.CancelDrag();
        Hide(); target = null; ScreenName = null;
    }

    private void Flush()
    {
        writeTimer.Stop();
        if (pending is not int value || target is not DisplayApi.Target selected) return;
        pending = null;
        if (value == lastWritten) return;
        try
        {
            // Resolve the GDI display again before writing, guarding against a hotplug / changed HDR mode.
            if (ScreenName is null || DisplayApi.Read(ScreenName).Target != selected)
                throw new InvalidOperationException("Monitorzuordnung hat sich geändert.");
            DisplayApi.Write(selected, value);
            lastWritten = value;
            status = "";
        }
        catch (Exception ex)
        {
            status = ex.Message;
            slider.CancelDrag(); slider.SetValue(lastWritten); slider.Enabled = false;
        }
        Invalidate();
    }

    private int Px(int value) => (int)Math.Round(value * scale);

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        using var font = new Font("Segoe UI", 10f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        using var titleFont = new Font("Segoe UI", 13f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        using var border = new Pen(Color.FromArgb(80, 83, 92));
        g.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        TextRenderer.DrawText(g, "SDR-Helligkeit · HDR", titleFont, new Rectangle(Px(14), Px(8), ClientSize.Width - Px(95), Px(23)), Color.WhiteSmoke, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (target.HasValue && status.Length == 0)
            TextRenderer.DrawText(g, $"{slider.Value}%", titleFont, new Rectangle(ClientSize.Width - Px(76), Px(8), Px(61), Px(23)), Color.WhiteSmoke, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        if (status.Length > 0)
            TextRenderer.DrawText(g, status, font, new Rectangle(Px(14), target.HasValue ? Px(57) : Px(32), ClientSize.Width - Px(28), target.HasValue ? Px(17) : Px(35)), Color.FromArgb(255, 195, 138), TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
    }

    protected override void Dispose(bool disposing) { if (disposing) writeTimer.Dispose(); base.Dispose(disposing); }
}

internal sealed class EdgeSlider : Control
{
    internal int Value { get; private set; }
    internal bool Dragging { get; private set; }
    internal float ScaleFactor { get; set; } = 1f;
    internal event EventHandler? Changed;
    internal event EventHandler? Committed;
    private int Inset => (int)Math.Round(9 * ScaleFactor);
    private int Span => Math.Max(1, Width - 2 * Inset);

    internal EdgeSlider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Cursor = Cursors.Hand;
        AccessibleName = "SDR-Helligkeit";
        AccessibleRole = AccessibleRole.Slider;
    }
    internal void SetValue(int value) { Value = Math.Clamp(value, 0, 100); Invalidate(); }
    internal void CancelDrag() { Dragging = false; Capture = false; }
    private void UpdateAt(int x)
    {
        int next = Math.Clamp((int)Math.Round((x - Inset) * 100.0 / Span), 0, 100);
        if (next == Value) return;
        SetValue(next); Changed?.Invoke(this, EventArgs.Empty);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !Enabled) return;
        Dragging = true; Capture = true; UpdateAt(e.X);
    }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (Dragging && Enabled) UpdateAt(e.X); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !Dragging) return;
        UpdateAt(e.X); CancelDrag(); Committed?.Invoke(this, EventArgs.Empty);
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && Dragging) { Dragging = false; Committed?.Invoke(this, EventArgs.Empty); }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Color.FromArgb(32, 34, 39));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float centerY = Height / 2f;
        float knobX = Inset + Span * Value / 100f;
        float radius = 7 * ScaleFactor;
        using var track = new Pen(Color.FromArgb(85, 90, 101), 4 * ScaleFactor) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var fill = new Pen(Color.FromArgb(95, 173, 255), 4 * ScaleFactor) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var knob = new SolidBrush(Enabled ? Color.FromArgb(225, 238, 255) : Color.Gray);
        g.DrawLine(track, Inset, centerY, Inset + Span, centerY);
        if (Value > 0) g.DrawLine(fill, Inset, centerY, knobX, centerY);
        g.FillEllipse(knob, knobX - radius, centerY - radius, radius * 2, radius * 2);
    }
}
