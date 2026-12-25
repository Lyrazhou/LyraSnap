using System;
using System.Drawing;
using System.Windows.Forms;

namespace TrayCapture;

internal sealed class SaveToast : Form
{
    private readonly Timer _timer = new();
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x00000080; return cp; }
    }
    internal SaveToast(string title, string text, bool error, int seconds, Screen screen)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = Color.FromArgb(248, 250, 252);
        Padding = new Padding(18, 14, 18, 14);
        int width = Math.Min(480, Math.Max(260, screen.WorkingArea.Width - 32));
        ClientSize = new Size(width, 172);
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 32));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var heading = new Label { Text = title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold), ForeColor = error ? Color.FromArgb(185, 28, 28) : Color.FromArgb(17, 94, 89), AutoEllipsis = false };
        var close = new Button { Text = "×", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, TabStop = false, AccessibleName = "关闭通知" };
        close.FlatAppearance.BorderSize = 0;
        close.Click += (_, _) => Close();
        var path = new TextBox { Text = text, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = BackColor, ForeColor = Color.FromArgb(51, 65, 85), Dock = DockStyle.Fill, WordWrap = true, TabStop = false, AccessibleName = "截图保存路径" };
        table.Controls.Add(heading, 0, 0);
        table.Controls.Add(close, 1, 0);
        table.Controls.Add(path, 0, 1);
        table.SetColumnSpan(path, 2);
        Controls.Add(table);
        _timer.Interval = Math.Clamp(seconds, 2, 20) * 1000;
        _timer.Tick += (_, _) => Close();
        Shown += (_, _) =>
        {
            Rectangle area = screen.WorkingArea;
            Location = new Point(area.Right - Width - 16, area.Bottom - Height - 16);
            Platform.SetWindowDisplayAffinity(Handle, 0x11);
            _timer.Start();
        };
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.FromArgb(203, 213, 225));
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }
    protected override void Dispose(bool disposing) { if (disposing) _timer.Dispose(); base.Dispose(disposing); }
}
