using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TrayCapture;

/// <summary>
/// A modal, physical-pixel selection surface. Capture the desktop before constructing this
/// form. The caller owns frozenDesktop and must keep it alive through ShowDialog; this form
/// never disposes it or writes an image. SelectedRegion is in absolute screen coordinates.
/// </summary>
public sealed class SelectionOverlay : Form
{
    private readonly Bitmap _frozenDesktop;
    private readonly Rectangle _virtualBounds;
    private readonly bool _rectangleOnly;
    private readonly TargetResolver? _resolver;
    private readonly Font _hintFont = new("Microsoft YaHei UI", 12F, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font _symbolFont = new("Segoe UI Symbol", 22F, FontStyle.Regular, GraphicsUnit.Pixel);
    private Rectangle? _candidate;
    private Rectangle? _selectedRegion;
    private Rectangle _confirmButton;
    private Rectangle _cancelButton;
    private Point _dragStart;
    private bool _tracking;
    private bool _dragging;
    private bool _resolving;
    private bool _closed;
    private bool _confirmed;
    private int _requestVersion;
    private int _pressedAction;

    public Rectangle? SelectedRegion => _selectedRegion;

    public SelectionOverlay(Bitmap frozenDesktop, Rectangle virtualBounds, bool rectangleOnly = false)
    {
        ArgumentNullException.ThrowIfNull(frozenDesktop);
        if (virtualBounds.Width < 2 || virtualBounds.Height < 2)
            throw new ArgumentOutOfRangeException(nameof(virtualBounds));
        if (frozenDesktop.Width != virtualBounds.Width || frozenDesktop.Height != virtualBounds.Height)
            throw new ArgumentException("The frozen bitmap must match the physical virtual desktop bounds.", nameof(frozenDesktop));

        _frozenDesktop = frozenDesktop;
        _virtualBounds = virtualBounds;
        _rectangleOnly = rectangleOnly;
        // Win32 snapshot only: this runs before the overlay has a visible HWND. UIA is deferred
        // until a click and never uses FromPoint (which would hit this topmost overlay).
        _resolver = rectangleOnly ? null : new TargetResolver(virtualBounds);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        BackColor = Color.Black;
        Bounds = virtualBounds;
        Text = "选择截图区域";
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
            | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void CreateHandle()
    {
        // HWNDs retain the DPI context used at creation. Restore the caller's thread context;
        // Program should still set HighDpiMode.PerMonitorV2 before capturing the desktop.
        IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try { base.CreateHandle(); }
        finally
        {
            if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // Use native physical bounds, including negative monitor origins. No maximize action.
        SetWindowPos(Handle, new IntPtr(-1), _virtualBounds.X, _virtualBounds.Y,
            _virtualBounds.Width, _virtualBounds.Height, 0x0040);
        Activate();
        Invalidate();
    }

    protected override void WndProc(ref Message m)
    {
        // A spanning selection surface must not adopt one monitor's suggested DPI-scaled
        // bounds. All drawing and hit testing stay 1:1 with the supplied frozen bitmap.
        if (m.Msg == 0x02E0) { m.Result = IntPtr.Zero; return; } // WM_DPICHANGED
        base.WndProc(ref m);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right) { CancelSelection(); return; }
        if (e.Button != MouseButtons.Left || _closed) return;
        _requestVersion++;
        _resolving = false;
        _pressedAction = HitAction(e.Location);
        if (_pressedAction != 0)
        {
            Capture = true;
            Invalidate();
            return;
        }
        _dragStart = ToScreenPoint(e.Location);
        _tracking = true;
        _dragging = false;
        Capture = true;
        Cursor = Cursors.Cross;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_tracking)
        {
            Point end = ToScreenPoint(e.Location);
            long dx = (long)end.X - _dragStart.X;
            long dy = (long)end.Y - _dragStart.Y;
            if (!_dragging && dx * dx + dy * dy > 16) _dragging = true;
            if (_dragging)
            {
                _candidate = MakeDragRectangle(_dragStart, end);
                UpdateButtonBounds();
                Invalidate();
            }
        }
        else
        {
            Cursor = HitAction(e.Location) == 0 ? Cursors.Cross : Cursors.Hand;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || _closed) return;
        if (_pressedAction != 0)
        {
            int action = _pressedAction;
            _pressedAction = 0;
            Capture = false;
            if (HitAction(e.Location) == action)
            {
                if (action == 1) ConfirmSelection(); else CancelSelection();
            }
            Invalidate();
            return;
        }
        if (!_tracking) return;
        Point end = ToScreenPoint(e.Location);
        long dx = (long)end.X - _dragStart.X;
        long dy = (long)end.Y - _dragStart.Y;
        bool dragged = _dragging || dx * dx + dy * dy > 16;
        _tracking = false;
        _dragging = false;
        Capture = false;
        if (dragged)
        {
            _candidate = MakeDragRectangle(_dragStart, end);
            UpdateButtonBounds();
            Invalidate();
        }
        else if (!_rectangleOnly)
        {
            ResolveClickAsync(end, _requestVersion);
        }
        else
        {
            // Preset mode never performs automatic window selection on a single click.
            Invalidate();
        }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture)
        {
            _tracking = false;
            _dragging = false;
            _pressedAction = 0;
            if (!_closed) Invalidate();
        }
    }

    private async void ResolveClickAsync(Point screenPoint, int requestVersion)
    {
        if (_resolver is null) return;
        _candidate = null;
        _resolving = true;
        UpdateButtonBounds();
        Invalidate();
        Rectangle? result = null;
        try
        {
            // Resolve itself has a bounded wait; this additional dispatch keeps even that
            // wait off the WinForms UI thread. COM access happens on its dedicated STA.
            result = await Task.Run(() => _resolver.Resolve(screenPoint));
        }
        catch (Exception) { /* A provider failure should leave the form available for dragging. */ }
        if (_closed || IsDisposed || Disposing || requestVersion != _requestVersion) return;
        _resolving = false;
        _candidate = ClipSelection(result);
        UpdateButtonBounds();
        Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { CancelSelection(); return true; }
        if (keyData == Keys.Enter) { ConfirmSelection(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void ConfirmSelection()
    {
        if (_closed || _tracking || _resolving || _candidate is not Rectangle rectangle) return;
        Rectangle? valid = ClipSelection(rectangle);
        if (valid is null) return;
        _selectedRegion = valid;
        _confirmed = true;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void CancelSelection()
    {
        if (_closed) return;
        _selectedRegion = null;
        _requestVersion++;
        DialogResult = DialogResult.Cancel;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _closed = true;
        _requestVersion++;
        if (!_confirmed)
        {
            _selectedRegion = null;
            DialogResult = DialogResult.Cancel;
        }
        base.OnFormClosing(e);
    }

    private Point ToScreenPoint(Point clientPoint)
    {
        int x = (int)Math.Clamp((long)_virtualBounds.Left + clientPoint.X,
            _virtualBounds.Left, (long)_virtualBounds.Right);
        int y = (int)Math.Clamp((long)_virtualBounds.Top + clientPoint.Y,
            _virtualBounds.Top, (long)_virtualBounds.Bottom);
        return new Point(x, y);
    }

    private Rectangle MakeDragRectangle(Point start, Point end)
    {
        int left = Math.Min(start.X, end.X);
        int top = Math.Min(start.Y, end.Y);
        int right = Math.Max(start.X, end.X);
        int bottom = Math.Max(start.Y, end.Y);
        // Thin horizontal/vertical drags are still useful: guarantee a 2x2 minimum while
        // staying entirely inside the physical virtual desktop.
        if (right - left < 2) { left = Math.Min(left, _virtualBounds.Right - 2); right = left + 2; }
        if (bottom - top < 2) { top = Math.Min(top, _virtualBounds.Bottom - 2); bottom = top + 2; }
        return Rectangle.Intersect(Rectangle.FromLTRB(left, top, right, bottom), _virtualBounds);
    }

    private Rectangle? ClipSelection(Rectangle? value)
    {
        if (value is not Rectangle rectangle) return null;
        rectangle = Rectangle.Intersect(rectangle, _virtualBounds);
        return rectangle.Width >= 2 && rectangle.Height >= 2 ? rectangle : null;
    }

    private Rectangle ToClientRectangle(Rectangle rectangle) => new(
        rectangle.X - _virtualBounds.X, rectangle.Y - _virtualBounds.Y, rectangle.Width, rectangle.Height);

    private int HitAction(Point point)
    {
        if (_candidate is null || _tracking || _resolving) return 0;
        if (_confirmButton.Contains(point)) return 1;
        return _cancelButton.Contains(point) ? 2 : 0;
    }

    private void UpdateButtonBounds()
    {
        _confirmButton = Rectangle.Empty;
        _cancelButton = Rectangle.Empty;
        if (_candidate is not Rectangle selection) return;
        Rectangle local = ToClientRectangle(selection);
        const int buttonWidth = 42, gap = 4;
        int height = 34;
        int width = buttonWidth * 2 + gap;
        // A virtual desktop smaller than the toolbar is not normal, but never put a button
        // outside the supplied bounds even in that case.
        width = Math.Min(width, _virtualBounds.Width);
        height = Math.Min(height, _virtualBounds.Height);
        int firstWidth = Math.Max(1, (width - Math.Min(gap, width / 3)) / 2);
        int actualGap = Math.Min(gap, width / 3);
        Rectangle available = ToClientRectangle(Rectangle.Intersect(
            Screen.FromPoint(new Point(selection.Right - 1, selection.Bottom - 1)).Bounds, _virtualBounds));
        if (available.Width < width || available.Height < height)
            available = new Rectangle(0, 0, _virtualBounds.Width, _virtualBounds.Height);
        int x = Math.Clamp(local.Right - width, available.Left, available.Right - width);
        int y = local.Bottom + 8;
        if (y + height > available.Bottom) y = local.Bottom - height - 8;
        y = Math.Clamp(y, available.Top, available.Bottom - height);
        _confirmButton = new Rectangle(x, y, firstWidth, height);
        _cancelButton = new Rectangle(x + firstWidth + actualGap, y, width - firstWidth - actualGap, height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics graphics = e.Graphics;
        graphics.CompositingMode = CompositingMode.SourceCopy;
        graphics.DrawImageUnscaled(_frozenDesktop, 0, 0);
        graphics.CompositingMode = CompositingMode.SourceOver;
        Rectangle canvas = new(0, 0, _virtualBounds.Width, _virtualBounds.Height);
        using (var darkness = new Region(canvas))
        using (var shade = new SolidBrush(Color.FromArgb(155, 0, 0, 0)))
        {
            if (_candidate is Rectangle selection) darkness.Exclude(ToClientRectangle(selection));
            graphics.FillRegion(shade, darkness);
        }
        if (_candidate is Rectangle selected)
        {
            Rectangle local = ToClientRectangle(selected);
            using var border = new Pen(Color.FromArgb(65, 210, 255), 1F);
            graphics.DrawRectangle(border, local.X, local.Y, Math.Max(1, local.Width - 1), Math.Max(1, local.Height - 1));
            DrawSizeHint(graphics, local, selected);
            if (!_tracking)
            {
                DrawButton(graphics, _confirmButton, "✓", Color.FromArgb(20, 130, 80), _pressedAction == 1);
                DrawButton(graphics, _cancelButton, "✕", Color.FromArgb(155, 45, 50), _pressedAction == 2);
            }
        }
        DrawInstructions(graphics);
    }

    private void DrawSizeHint(Graphics graphics, Rectangle local, Rectangle selected)
    {
        string text = $"{selected.Width} × {selected.Height} px";
        Size size = TextRenderer.MeasureText(text, _hintFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        int width = Math.Min(size.Width + 16, _virtualBounds.Width);
        int height = Math.Min(size.Height + 10, _virtualBounds.Height);
        int x = Math.Clamp(local.Left, 0, Math.Max(0, _virtualBounds.Width - width));
        int y = local.Top - height - 5;
        if (y < 0) y = Math.Min(local.Top + 5, _virtualBounds.Height - height);
        DrawLabel(graphics, text, new Rectangle(x, Math.Max(0, y), width, height));
    }

    private void DrawInstructions(Graphics graphics)
    {
        string text = _resolving ? "正在识别窗体 / 面板… · Esc / 右键取消"
            : _rectangleOnly ? "拖动框选 · Enter / ✓ 确认 · Esc / 右键取消 · 可重新拖动"
            : "拖动框选 · 单击选择窗体 / 对话框 / 面板 · Enter / ✓ 确认 · Esc / 右键取消";
        Size size = TextRenderer.MeasureText(text, _hintFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        int width = Math.Min(size.Width + 24, _virtualBounds.Width);
        int height = Math.Min(size.Height + 14, _virtualBounds.Height);
        // Anchor to the monitor under the pointer rather than the far left of a spanning
        // desktop. The popup and every action button are still clamped to virtual bounds.
        Rectangle monitor = Rectangle.Intersect(Screen.FromPoint(Cursor.Position).Bounds, _virtualBounds);
        Rectangle localMonitor = ToClientRectangle(monitor);
        int x = Math.Clamp(localMonitor.Left + (localMonitor.Width - width) / 2,
            0, Math.Max(0, _virtualBounds.Width - width));
        int y = Math.Clamp(localMonitor.Top + 18, 0, Math.Max(0, _virtualBounds.Height - height));
        DrawLabel(graphics, text, new Rectangle(x, y, width, height));
    }

    private void DrawLabel(Graphics graphics, string text, Rectangle bounds)
    {
        using var brush = new SolidBrush(Color.FromArgb(230, 25, 29, 35));
        graphics.FillRectangle(brush, bounds);
        TextRenderer.DrawText(graphics, text, _hintFont, bounds, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }

    private void DrawButton(Graphics graphics, Rectangle bounds, string symbol, Color color, bool pressed)
    {
        using var brush = new SolidBrush(pressed ? ControlPaint.Dark(color) : color);
        graphics.FillRectangle(brush, bounds);
        using var border = new Pen(Color.FromArgb(220, 225, 230));
        graphics.DrawRectangle(border, bounds.X, bounds.Y, Math.Max(0, bounds.Width - 1), Math.Max(0, bounds.Height - 1));
        TextRenderer.DrawText(graphics, symbol, _symbolFont, bounds, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }

    protected override void Dispose(bool disposing)
    {
        _closed = true;
        _requestVersion++;
        if (disposing)
        {
            _hintFont.Dispose();
            _symbolFont.Dispose();
        }
        // Deliberately do not dispose _frozenDesktop: ownership belongs to the caller.
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter,
        int x, int y, int width, int height, uint flags);
}
